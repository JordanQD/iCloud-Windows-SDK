use quince_icloud::{cloudkit::ZoneClient, notes, table};

#[derive(uniffi::Record)]
pub struct NOpenedNote {
    pub text: String,
    pub spans: Vec<NSpan>,
}

#[derive(uniffi::Record)]
pub struct NAddedAttachment {
    pub id: String,
    pub uti: String,
    pub offset: u64,
}

#[derive(uniffi::Record, Debug, Clone, PartialEq, Eq)]
pub struct NFirstPicture {
    pub note_guid: String,
    pub attachment_id: String,
}

#[derive(uniffi::Enum)]
pub enum NTableChange {
    SetCell { row: u32, column: u32, text: String },
    InsertLine { column: bool, index: u32 },
    RemoveLine { column: bool, index: u32 },
}

fn notes_input(message: &str) -> quince_core::Error {
    quince_core::Error::Io(std::io::Error::new(std::io::ErrorKind::InvalidInput, message))
}

fn rich_runs(text: &str, spans: Vec<NSpan>) -> quince_core::Result<Vec<Run>> {
    // The editor's ranges cover the whole UTF-16 string. Reject gaps and split surrogate pairs.
    let utf16: Vec<_> = text.encode_utf16().collect();
    let mut at = 0;
    let mut runs = Vec::with_capacity(spans.len());
    for span in spans {
        let end = at + span.length as usize;
        if span.start as usize != at || span.length == 0 || end > utf16.len()
            || utf16.get(end).is_some_and(|unit| (0xdc00..=0xdfff).contains(unit))
        {
            return Err(notes_input("Formatting must cover complete UTF-16 characters without gaps."));
        }
        at = end;
        runs.push(Run {
            length: span.length.into(),
            style: span.style.map(u64::from),
            indent: span.indent.into(),
            checked: span.checked,
            start: span.list_start.map(u64::from),
            bold: span.bold,
            italic: span.italic,
            underline: span.underline,
            strike: span.strike,
            link: span.link,
            attachment: span.attachment,
            quote: span.quote,
            emphasis: span.emphasis.map(u64::from),
        });
    }
    if at != utf16.len() || text.contains('\r') {
        return Err(notes_input("Formatting must cover all text, using LF line breaks."));
    }
    Ok(runs)
}

fn attachment_ids(runs: &[Run]) -> Vec<&str> {
    runs.iter().filter_map(|run| run.attachment.as_deref()).collect()
}

fn without_note_attachment(
    mut text: String, mut runs: Vec<Run>, id: &str,
) -> quince_core::Result<(String, Vec<Run>)> {
    let mut matches = runs.iter().enumerate()
        .filter(|(_, run)| run.attachment.as_deref() == Some(id));
    let (index, run) = matches.next()
        .ok_or_else(|| notes_input("The attachment is no longer in this note."))?;
    if run.length != 1 || matches.next().is_some() {
        return Err(notes_input("The attachment appears in an unsupported format."));
    }
    let offset: u64 = runs[..index].iter().map(|run| run.length).sum();
    let mut pos = 0;
    let byte = text.char_indices().find_map(|(byte, ch)| {
        let current = pos;
        pos += ch.len_utf16() as u64;
        (offset == current && ch == '\u{fffc}').then_some(byte)
    }).ok_or_else(|| notes_input("The cached attachment position is invalid."))?;
    text.remove(byte);
    runs.remove(index);
    Ok((text, runs))
}

fn lay_attached_in_library(
    library: &mut quince_core::Library,
    guid: &str,
    body: &str,
    runs: &[Run],
) -> quince_core::Result<()> {
    let (title, snippet) = notes::title_and_snippet(body);
    let now = std::time::SystemTime::now()
        .duration_since(std::time::UNIX_EPOCH)
        .map_or(0, |d| i64::try_from(d.as_secs()).unwrap_or(0));
    library.atomically(|l| {
        l.set_note_text(
            guid,
            body,
            &title,
            Some(snippet.as_str()).filter(|s| !s.is_empty()),
        )?;
        if !runs.is_empty() {
            let json = serde_json::to_string(runs)
                .map_err(|e| quince_core::Error::Io(std::io::Error::other(e.to_string())))?;
            l.set_note_runs(guid, &json)?;
        }
        l.touch_note(guid, now)?;
        shared::replay(l)
    })
}

#[uniffi::export]
impl Account {
    /// Queue note creation and its initial formatting as one local transaction.
    pub fn note_create_formatted(
        &self, folder: Option<String>, text: String, formatting: Vec<NSpan>,
    ) -> Result<String, EngineError> {
        let runs = rich_runs(&text, formatting).map_err(failed)?;
        if text.trim().is_empty() || text.contains('\u{fffc}') || !attachment_ids(&runs).is_empty() {
            return Err(failed("A new formatted note requires text and cannot contain attachment references."));
        }
        self.with_notes(|l| l.atomically(|l| {
            let guid = shared::record_note_create(l, folder, &text)?;
            shared::record_note_save(l, &guid, &text, Some(text.clone()), Some(runs), None)?;
            Ok(guid)
        }))
    }

    /// Save a formatted document using the current cached document as the merge base.
    pub fn note_save_formatted(
        &self,
        guid: String,
        expected_text: String,
        expected_spans: Vec<NSpan>,
        expected_modified: Option<i64>,
        text: String,
        formatting: Vec<NSpan>,
    ) -> Result<(), EngineError> {
        let runs = rich_runs(&text, formatting).map_err(failed)?;
        self.with_notes(|l| {
            let note = l.note(&guid)?.ok_or_else(gone)?;
            let base = l.note_body(&guid)?.ok_or_else(gone)?;
            let base_runs = l.note_runs(&guid)?
                .map(|json| serde_json::from_str::<Vec<Run>>(&json)
                    .map_err(|_| notes_input("The stored note formatting could not be read.")))
                .transpose()?;
            let old_runs = base_runs.as_deref().unwrap_or_default();
            if note.locked || !note.editable {
                return Err(notes_input("This note cannot be rewritten safely."));
            }
            if base != expected_text || note.modified_at != expected_modified
                || spans(old_runs) != expected_spans
            {
                return Err(notes_input("The cached note changed. Reload it before saving."));
            }
            // Media insertion writes its own CloudKit records. The text editor cannot create,
            // remove or move these references by changing the object replacement characters.
            let carried = carry_runs(&base, old_runs, &text);
            let positions = |rs: &[Run]| {
                spans(rs).into_iter().filter_map(|r| r.attachment.map(|id| (r.start, r.length, id)))
                    .collect::<Vec<_>>()
            };
            if attachment_ids(old_runs) != attachment_ids(&runs)
                || positions(&carried) != positions(&runs)
                || base.matches('\u{fffc}').count() != text.matches('\u{fffc}').count()
            {
                return Err(notes_input("A formatted save must preserve the existing attachments."));
            }
            shared::record_note_save(l, &guid, &text, Some(base), Some(runs), base_runs)
        })
    }

    /// Returns cached table cells or retrieves, caches raw Apple payload, and decodes the table record.
    pub fn note_table_cells(&self, id: String) -> Result<Option<Vec<Vec<String>>>, EngineError> {
        if let Some(cells) = self.with_notes(|l| Ok(table::stored(l, &id)))? {
            return Ok(Some(cells));
        }
        let (http, root, params) = self.notes_context()?;
        let record = runtime().block_on(async {
            ZoneClient::new(&http, &root, "com.apple.notes", params)
                .lookup_record("Notes", &id).await
        }).map_err(failed)?;
        let raw = record.as_ref()
            .and_then(|r| r.pointer("/fields/MergeableDataEncrypted/value"))
            .and_then(serde_json::Value::as_str);
        let cells = raw.and_then(table::cells_from_base64);
        if let (Some(raw), Some(_)) = (raw, &cells) {
            self.cache_table_raw(&id, raw)?;
        }
        Ok(cells)
    }

    /// Writes an existing table directly to iCloud, caches Apple's raw payload, and returns the resulting cells.
    pub fn note_table_write(&self, id: String, change: NTableChange) -> Result<Vec<Vec<String>>, EngineError> {
        let (http, root, params) = self.notes_context()?;
        let raw = runtime().block_on(async {
            match change {
                NTableChange::SetCell { row, column, text } =>
                    notes::set_table_cell_cloudkit_raw(
                        &http, &root, params, &id, row as usize, column as usize, &text
                    ).await,
                NTableChange::InsertLine { column, index } =>
                    notes::add_table_line_cloudkit_raw(&http, &root, params, &id, column, index as usize).await,
                NTableChange::RemoveLine { column, index } =>
                    notes::remove_table_line_cloudkit_raw(&http, &root, params, &id, column, index as usize).await,
            }
        }).map_err(failed)?;
        let _ = self.cache_table_raw(&id, &raw);
        table::cells_from_base64(&raw)
            .ok_or_else(|| failed("Apple's updated table could not be read."))
    }

    /// Upload a file and insert its reference into an existing iCloud note, updating local SQLite immediately.
    pub fn note_add_file(
        &self, guid: String, path: String, base: String, at: u32,
    ) -> Result<NAddedAttachment, EngineError> {
        self.with_notes(|l| {
            let note = l.note(&guid)?.ok_or_else(gone)?;
            let current = l.note_body(&guid)?.ok_or_else(gone)?;
            if note.locked || !note.editable || current != base {
                return Err(notes_input("The note changed or is read-only. Reload it before adding a file."));
            }
            if !l.outbox_waiting(shared::NOTES, &guid, "save")?.is_empty()
                || !l.outbox_waiting(shared::NOTES, &guid, "create")?.is_empty()
            {
                return Err(notes_input("Sync the pending note changes before adding an attachment."));
            }
            Ok(())
        })?;
        let (http, root, params) = self.notes_context()?;
        let uploads = self.client().uploads().clone();
        let added = runtime().block_on(notes::attach::attach_file_cloudkit(
            &http, &uploads, &root, params, &guid, std::path::Path::new(&path), Some(&base), at.into(),
        )).map_err(failed)?;
        // Lay the updated text and formatting into SQLite immediately instead of blocking on a full Notes pass.
        let _ = self.with_notes(|l| lay_attached_in_library(l, &guid, &added.body, &added.runs));
        Ok(NAddedAttachment { id: added.attachment, uti: added.uti, offset: added.offset })
    }

    /// Remove a single attachment reference using the same durable queue as formatted edits.
    pub fn note_remove_attachment(
        &self, guid: String, id: String, expected_text: String, expected_spans: Vec<NSpan>,
        expected_modified: Option<i64>,
    ) -> Result<(), EngineError> {
        self.with_notes(|l| {
            let note = l.note(&guid)?.ok_or_else(gone)?;
            let body = l.note_body(&guid)?.ok_or_else(gone)?;
            let base_runs = stored_runs(l, &guid)?.unwrap_or_default();
            if note.locked || !note.editable {
                return Err(notes_input("This note cannot be rewritten safely."));
            }
            if body != expected_text || note.modified_at != expected_modified
                || spans(&base_runs) != expected_spans
            {
                return Err(notes_input("The cached note changed. Reload it before saving."));
            }
            let (text, runs) = without_note_attachment(body.clone(), base_runs.clone(), &id)?;
            shared::record_note_save(l, &guid, &text, Some(body), Some(runs), Some(base_runs))
        })
    }

    /// Batch-indexed first picture/drawing/document-preview attachment ID for every note that has one.
    pub fn note_first_pictures(&self) -> Result<Vec<NFirstPicture>, EngineError> {
        self.with_notes(|l| {
            Ok(l.note_first_pictures()?
                .into_iter()
                .map(|(note_guid, attachment_id)| NFirstPicture { note_guid, attachment_id })
                .collect())
        })
    }

    /// Render a downloaded Apple Notes drawing PNG into transparent light- or dark-theme ink PNG.
    pub fn note_render_drawing_ink(
        &self,
        source_path: String,
        dest_path: String,
        dark: bool,
    ) -> Result<(), EngineError> {
        let bytes = std::fs::read(&source_path).map_err(failed)?;
        let rendered = quince_media::drawing_ink(&bytes, dark).map_err(failed)?;
        let target = std::path::PathBuf::from(&dest_path);
        if let Some(parent) = target.parent() {
            if !parent.as_os_str().is_empty() {
                std::fs::create_dir_all(parent).map_err(failed)?;
            }
        }
        let partial = target.with_extension("part");
        std::fs::write(&partial, &rendered).map_err(failed)?;
        std::fs::rename(&partial, &target).map_err(failed)
    }

    /// Export a cached note as Markdown. The result is a display/export representation.
    pub fn note_export_markdown(&self, guid: String) -> Result<String, EngineError> {
        self.with_notes(|l| {
            let note = l.note(&guid)?.ok_or_else(gone)?;
            if note.locked {
                return Err(notes_input("This note is locked."));
            }
            let body = l.note_body(&guid)?.ok_or_else(gone)?;
            let runs = stored_runs(l, &guid)?.unwrap_or_default();
            Ok(quince_icloud::markdown::note_to_markdown(&body, &runs))
        })
    }

    /// Re-read one note without waiting for it to occur in the Notes change feed.
    pub fn note_refresh_from_icloud(&self, guid: String) -> Result<bool, EngineError> {
        let local = self.with_notes(|library| library.note(&guid)?.ok_or_else(gone))?;
        if local.locked || self.note_has_pending_edits(&guid)? {
            return Ok(false);
        }
        let (http, root, params) = self.notes_context()?;
        let mut remote = runtime().block_on(notes::fetch_selected_note(&http, &root, params, &guid))
            .map_err(failed)?;
        self.with_notes(|library| {
            if library.outbox_pending(shared::NOTES)?.iter().any(|item| item.record == guid) {
                return Ok(false);
            }
            // A lookup reads the Note record. Folder, pinned and locked state are kept by the
            // ordinary Notes pass, which also reads the per-user records.
            remote.folder_guid = local.folder_guid;
            remote.pinned = local.pinned;
            remote.locked = local.locked;
            library.put_notes(&[remote])?;
            Ok(true)
        })
    }

    /// Change one checklist paragraph, using the same cloud command as the desktop client.
    pub fn note_check_in_icloud(
        &self, guid: String, start: u32, checked: bool, expected_line: String,
    ) -> Result<(), EngineError> {
        let note = self.with_notes(|library| library.note(&guid)?.ok_or_else(gone))?;
        if note.locked || !note.editable || self.note_has_pending_edits(&guid)? {
            return Err(failed("Sync this note's pending edits before changing its checklist."));
        }
        let (http, root, params) = self.notes_context()?;
        runtime().block_on(notes::set_paragraph_cloudkit(
            &http, &root, params, &note, start.into(),
            quince_icloud::ckdocument::ParagraphChange::Checked(checked), Some(&expected_line),
        )).map_err(failed)?;
        self.note_refresh_from_icloud(guid)?;
        Ok(())
    }

    pub fn note_password_hint(&self, guid: String) -> Result<Option<String>, EngineError> {
        let (http, root, params) = self.notes_context()?;
        match runtime().block_on(notes::locked::hint_cloudkit(&http, &root, params, &guid)) {
            Ok(hint) => Ok(hint),
            Err(error) => {
                if error.to_string().contains("Apple no longer has that note") {
                    let _ = self.with_notes(|l| l.forget_notes(&[guid.clone()]));
                }
                Err(failed(error))
            }
        }
    }

    /// Decrypted content is returned to the caller without updating the local library.
    pub fn note_open_locked(&self, guid: String, password: String) -> Result<NOpenedNote, EngineError> {
        let (http, root, params) = self.notes_context()?;
        let opened = match runtime().block_on(notes::locked::unlock_cloudkit(
            &http, &root, params, &guid, &password,
        )) {
            Ok(opened) => opened,
            Err(error) => {
                if error.to_string().contains("Apple no longer has that note") {
                    let _ = self.with_notes(|l| l.forget_notes(&[guid.clone()]));
                }
                return Err(failed(error));
            }
        };
        Ok(NOpenedNote { text: opened.body, spans: spans(&opened.runs) })
    }

    pub fn note_create_subfolder(&self, parent: String, title: String) -> Result<(), EngineError> {
        let (http, root, params) = self.notes_context()?;
        runtime().block_on(notes::create_folder_cloudkit(
            &http, &root, params, &title, Some(&parent),
        )).map_err(failed)?;
        self.notes_reread()
    }

    /// Upload queued local Notes changes to iCloud without running a full cloud pull.
    pub fn notes_drain_outbox(&self) -> Result<NSync, EngineError> {
        let apple = self.apple("notes")?;
        let lock = self.library_of(&apple)?;
        runtime().block_on(async {
            let waits = apple.waiting.contains(&shared::NOTES);
            let report = match apple.cloudkit.as_deref() {
                Some(root) if !waits => {
                    quince_sync::queue::drain_as(&lock, shared::NOTES, &PASS, &apple.account, |p| {
                        shared::send(&lock, &apple.http, root, apple.params.clone(), p)
                    })
                    .await
                }
                _ => quince_sync::queue::Report {
                    outcome: quince_sync::queue::Outcome::Later,
                    sent: false,
                    refused: Vec::new(),
                },
            };
            let l = lock.lock().await;
            let (all, _) = l.note_counts().map_err(failed)?;
            let folders = l
                .note_folders()
                .map_err(failed)?
                .into_iter()
                .filter(|f| !f.is_trash())
                .count();
            let waiting = l.outbox_pending(shared::NOTES).map_err(failed)?.len();
            Ok(NSync {
                folders: count(folders),
                notes: count(all),
                waiting: count(waiting),
                refused: report.refused.into_iter().map(|(_, why)| why).collect(),
                paused: waits,
            })
        })
    }

    /// Pull incremental Notes changes from iCloud and replay any pending local edits on top.
    pub fn notes_pull_only(&self) -> Result<NSync, EngineError> {
        let apple = self.apple("notes")?;
        let lock = self.library_of(&apple)?;
        runtime().block_on(async {
            let pass = self
                .pass(quince_sync::pass::NOTES, &apple, &lock, &PASS)
                .await;
            let paused =
                crate::pass::settled(&pass, "Apple hasn't offered Notes for this account.")?;
            let l = lock.lock().await;
            let (all, _) = l.note_counts().map_err(failed)?;
            let folders = l
                .note_folders()
                .map_err(failed)?
                .into_iter()
                .filter(|f| !f.is_trash())
                .count();
            let waiting = l.outbox_pending(shared::NOTES).map_err(failed)?.len();
            Ok(NSync {
                folders: count(folders),
                notes: count(all),
                waiting: count(waiting),
                refused: Vec::new(),
                paused,
            })
        })
    }

    /// Upload pending Notes edits and run a full zone reconciliation against iCloud so any
    /// missed deletions (including locked note tombstones) are pruned immediately.
    pub fn notes_reconcile(&self) -> Result<NSync, EngineError> {
        let apple = self.apple("notes")?;
        let lock = self.library_of(&apple)?;
        runtime().block_on(async {
            let waits = apple.waiting.contains(&shared::NOTES);
            let report = match apple.cloudkit.as_deref() {
                Some(root) if !waits => {
                    quince_sync::queue::drain_as(&lock, shared::NOTES, &PASS, &apple.account, |p| {
                        shared::send(&lock, &apple.http, root, apple.params.clone(), p)
                    })
                    .await
                }
                _ => quince_sync::queue::Report {
                    outcome: quince_sync::queue::Outcome::Later,
                    sent: false,
                    refused: Vec::new(),
                },
            };
            if !waits && apple.cloudkit.is_some() {
                let l = lock.lock().await;
                let _ = l.conn().execute(
                    "UPDATE sync_state SET last_full_at = NULL WHERE service = 'notes'",
                    [],
                );
            }
            let pass = self
                .pass(quince_sync::pass::NOTES, &apple, &lock, &PASS)
                .await;
            let paused =
                crate::pass::settled(&pass, "Apple hasn't offered Notes for this account.")?;
            let l = lock.lock().await;
            let (all, _) = l.note_counts().map_err(failed)?;
            let folders = l
                .note_folders()
                .map_err(failed)?
                .into_iter()
                .filter(|f| !f.is_trash())
                .count();
            let waiting = l.outbox_pending(shared::NOTES).map_err(failed)?.len();
            Ok(NSync {
                folders: count(folders),
                notes: count(all),
                waiting: count(waiting),
                refused: report.refused.into_iter().map(|(_, why)| why).collect(),
                paused,
            })
        })
    }
}

impl Account {
    fn note_has_pending_edits(&self, guid: &str) -> Result<bool, EngineError> {
        self.with_notes(|library| Ok(library.outbox_pending(shared::NOTES)?
            .iter().any(|item| item.record == guid)))
    }

    fn cache_table_raw(&self, id: &str, raw_base64: &str) -> Result<(), EngineError> {
        self.with_notes(|l| l.set_state(&table::state_key(id), raw_base64))
    }
}

#[cfg(test)]
mod windows_notes_tests {
    use super::*;

    #[test]
    fn attachment_removal_keeps_the_other_reference_after_an_emoji() {
        let runs = vec![
            Run { length: 2, ..Run::default() },
            Run { length: 1, attachment: Some("first".into()), ..Run::default() },
            Run { length: 1, attachment: Some("second".into()), ..Run::default() },
        ];
        let (text, runs) = without_note_attachment("😀\u{fffc}\u{fffc}".into(), runs, "first").unwrap();
        assert_eq!(text, "😀\u{fffc}");
        assert_eq!(attachment_ids(&runs), vec!["second"]);
    }

    #[test]
    fn rich_ranges_preserve_unicode_and_ordered_list_start() {
        let runs = vec![
            Run { length: 2, bold: true, ..Run::default() },
            Run { length: 2, style: Some(102), start: Some(7), ..Run::default() },
        ];
        assert_eq!(rich_runs("😀字\n", spans(&runs)).unwrap(), runs);
    }

    #[test]
    fn rich_ranges_reject_split_surrogates_and_missing_coverage() {
        let split = [Run { length: 1, ..Run::default() }, Run { length: 1, ..Run::default() }];
        assert!(rich_runs("😀", spans(&split)).is_err());
        assert!(rich_runs("Hello", Vec::new()).is_err());
    }

    #[test]
    fn rich_ranges_reject_noncontiguous_ranges_and_crlf() {
        let mut gap = spans(&[Run { length: 1, ..Run::default() }]);
        gap[0].start = 1;
        assert!(rich_runs("x", gap).is_err());
        let line = [Run { length: 3, ..Run::default() }];
        assert!(rich_runs("x\r\n", spans(&line)).is_err());
    }

    #[test]
    fn lay_attached_updates_body_runs_and_first_picture_index_immediately() {
        let mut lib = quince_core::Library::in_memory().unwrap();
        lib.put_notes(&[quince_core::notes::Note {
            guid: "N1".into(),
            folder_guid: None,
            title: "Trip".into(),
            snippet: None,
            body: Some("Trip\n".into()),
            locked: false,
            pinned: false,
            created_at: Some(1_700_000_000),
            modified_at: Some(1_700_000_000),
            editable: true,
            etag: None,
            runs: None,
            shared_by: None,
        }]).unwrap();
        lib.set_state(
            "notes.attachment.ATT1",
            r#"{"id":"ATT1","uti":"public.jpeg","kind":"image","hasPreview":false}"#,
        ).unwrap();
        let runs = vec![
            Run { length: 5, ..Run::default() },
            Run { length: 1, attachment: Some("ATT1".into()), ..Run::default() },
        ];
        lay_attached_in_library(&mut lib, "N1", "Trip\n\u{fffc}", &runs).unwrap();
        assert_eq!(lib.note_body("N1").unwrap().as_deref(), Some("Trip\n\u{fffc}"));
        assert_eq!(lib.note_first_pictures().unwrap(), vec![("N1".into(), "ATT1".into())]);
    }
}
