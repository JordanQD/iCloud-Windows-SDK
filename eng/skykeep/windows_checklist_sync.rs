use crate::ckdocument;

type ChecklistChange<'a> = (u64, &'a str, bool);

fn checklist_changes<'a>(
    text: &'a str, before: &[ckdocument::Run], after: &[ckdocument::Run],
) -> Option<Vec<ChecklistChange<'a>>> {
    let without_ticks = |runs: &[ckdocument::Run]| {
        let mut runs = runs.to_vec();
        for run in &mut runs {
            run.checked = None;
        }
        runs
    };
    if !same_formatting(text, &without_ticks(before), &without_ticks(after)) {
        return None;
    }
    let before = checklist_rows(text, before)?;
    let after = checklist_rows(text, after)?;
    Some(before.into_iter().zip(after)
        .filter_map(|((_, _, old), new)| (old != new.2).then_some(new)).collect())
}

fn checklist_rows<'a>(text: &'a str, runs: &[ckdocument::Run]) -> Option<Vec<ChecklistChange<'a>>> {
    let mut ranges = runs.iter().scan(0u64, |end, run| {
        *end += run.length;
        Some((*end, run))
    }).peekable();
    let mut rows = Vec::new();
    let mut start = 0u64;
    for line in text.split_inclusive('\n') {
        let end = start + line.encode_utf16().count() as u64;
        while ranges.peek().is_some_and(|(limit, _)| *limit < end) {
            ranges.next();
        }
        let (_, end_run) = ranges.peek()?;
        if end_run.style == Some(103) {
            rows.push((start, line.trim_end_matches('\n'), end_run.checked.unwrap_or(false)));
        }
        start = end;
    }
    Some(rows)
}

fn checklist_matches(text: &str, runs: &[ckdocument::Run], changes: &[ChecklistChange<'_>]) -> bool {
    checklist_rows(text, runs).is_some_and(|rows| changes.iter().all(|change| rows.contains(change)))
}

fn apply_checklist_changes(encoded: &str, changes: &[ChecklistChange<'_>]) -> Result<String> {
    let mut edited = encoded.to_owned();
    for &(offset, line, checked) in changes {
        edited = ckdocument::set_paragraph_in_base64(&edited, offset,
            ckdocument::ParagraphChange::Checked(checked), Some(line))
            .ok_or_else(|| Error::Refused(
                "Apple's checklist no longer matches the one that was edited. No checklist changes were sent.".into()
            ))?;
    }
    fits_inline(&edited)?;
    if !ckdocument::attachments_sound_in_base64(encoded, &edited) {
        return Err(Error::Refused(ATTACHMENTS_UNSOUND.into()));
    }
    Ok(edited)
}

async fn update_checklist_only(
    client: &ZoneClient<'_>, note: &Note, current: &Value, encoded: &str,
    text: &str, changes: &[ChecklistChange<'_>],
) -> Result<()> {
    if checklist_matches(text, &ckdocument::runs_from_base64(encoded), changes) {
        return Ok(());
    }
    let edited = apply_checklist_changes(encoded, changes)?;
    if !checklist_matches(text, &ckdocument::runs_from_base64(&edited), changes) {
        return Err(Error::Refused("The checklist could not be encoded safely.".into()));
    }
    let tag = current.get("recordChangeTag").and_then(Value::as_str).ok_or(Error::Conflict)?;
    client.update_record_exact(ZONE, &note.guid, "Note", tag, serde_json::json!({
        "TextDataEncrypted": { "type": "ENCRYPTED_BYTES", "value": edited },
        "ModificationDate": { "type": "TIMESTAMP", "value": now_millis() },
    })).await?;
    let confirmed = client.lookup_record(ZONE, &note.guid).await?
        .and_then(|record| record.pointer("/fields/TextDataEncrypted/value")
            .and_then(Value::as_str).map(str::to_owned));
    if confirmed.is_some_and(|encoded| {
        ckdocument::shown_text_from_base64(&encoded).is_some_and(|confirmed_text| {
            confirmed_text == text
                && checklist_matches(&confirmed_text, &ckdocument::shown_runs_from_base64(&encoded), changes)
        })
    }) {
        Ok(())
    } else {
        // Acknowledge only a confirmed CloudKit record. A later attempt can check again.
        Err(Error::Busy(None))
    }
}

#[cfg(test)]
mod windows_checklist_tests {
    use super::*;
    use crate::ckdocument::Run;

    fn line(value: &str, checked: bool) -> Run {
        Run { length: value.encode_utf16().count() as u64, style: Some(103),
            checked: Some(checked), ..Run::default() }
    }

    #[test]
    fn patches_only_the_changed_checklist_paragraph_and_reads_it_back() {
        let text = "😀 one\nsecond\n";
        let before = vec![line("😀 one\n", false), line("second\n", true)];
        let mut after = before.clone();
        after[1].checked = Some(false);
        let initial = ckdocument::replace_rich_in_base64(&ckdocument::text_to_base64(text), text, &before).unwrap();
        let changes = checklist_changes(text, &before, &after).unwrap();
        assert_eq!(changes, vec![(7, "second", false)]);
        assert!(!checklist_matches(text, &ckdocument::shown_runs_from_base64(&initial), &changes));
        let updated = apply_checklist_changes(&initial, &changes).unwrap();
        assert!(same_formatting(text, &ckdocument::shown_runs_from_base64(&updated), &after));
    }

    #[test]
    fn ignores_ordinary_formatting_changes_and_refuses_a_moved_line() {
        let before = [line("one\n", false)];
        let mut after = before.clone();
        after[0].bold = true;
        assert!(checklist_changes("one\n", &before, &after).is_none());
        let initial = ckdocument::replace_rich_in_base64(
            &ckdocument::text_to_base64("one\n"), "one\n", &before).unwrap();
        assert!(apply_checklist_changes(&initial, &[(0, "changed", true)]).is_err());
    }
}
