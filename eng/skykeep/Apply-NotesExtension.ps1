param([Parameter(Mandatory)][string] $UpstreamDirectory)

$ErrorActionPreference = 'Stop'
$source = Join-Path $UpstreamDirectory 'crates/quince-mobile/src/notes.rs'
$notes = [IO.File]::ReadAllText($source).Replace([string][char]13 + [char]10, [string][char]10)
$lf = [char]10

function Replace-Once([string] $text, [string] $before, [string] $after) {
    $b = $before.Replace([string][char]13 + [char]10, [string][char]10)
    $a = $after.Replace([string][char]13 + [char]10, [string][char]10)
    if ([regex]::Matches($text, [regex]::Escape($b)).Count -ne 1) {
        throw "Unexpected upstream Notes source near '$b'."
    }
    $text.Replace($b, $a)
}

# 1. Extend quince-mobile/src/notes.rs structs & mappers for Windows SDK 0.2.1-win.1
$notes = Replace-Once $notes @'
pub struct NFolder {
    pub guid: String,
    pub title: String,
    pub parent_guid: Option<String>,
    pub count: u32,
    /// Recently Deleted: notes waiting to be purged, shown on their own.
    pub trash: bool,
}
'@ @'
pub struct NFolder {
    pub guid: String,
    pub title: String,
    pub parent_guid: Option<String>,
    pub count: u32,
    /// Recently Deleted: notes waiting to be purged, shown on their own.
    pub trash: bool,
    pub shared_by: Option<String>,
}
'@

$notes = Replace-Once $notes @'
pub struct NItem {
    pub guid: String,
    pub folder_guid: Option<String>,
    pub title: String,
    pub snippet: Option<String>,
    /// Unix seconds.
    pub modified_at: Option<i64>,
    pub pinned: bool,
    pub locked: bool,
}
'@ @'
pub struct NItem {
    pub guid: String,
    pub folder_guid: Option<String>,
    pub title: String,
    pub snippet: Option<String>,
    /// Unix seconds.
    pub modified_at: Option<i64>,
    pub pinned: bool,
    pub locked: bool,
    pub created_at: Option<i64>,
    pub shared_by: Option<String>,
}
'@

$notes = Replace-Once $notes "#[derive(uniffi::Record)]$($lf)pub struct NSpan" "#[derive(uniffi::Record, PartialEq)]$($lf)pub struct NSpan"
$notes = Replace-Once $notes "    pub emphasis: Option<u32>,$($lf)}" "    pub emphasis: Option<u32>,$($lf)    pub list_start: Option<u32>,$($lf)}"

$notes = Replace-Once $notes @'
pub struct NDoc {
    pub guid: String,
    pub folder_guid: Option<String>,
    pub title: String,
    pub text: String,
    pub spans: Vec<NSpan>,
    pub pinned: bool,
    pub locked: bool,
    /// False for a note this app can show but not yet change safely; shown read only.
    pub editable: bool,
    /// When it last changed (Unix seconds), shown above it.
    pub modified_at: Option<i64>,
}
'@ @'
pub struct NDoc {
    pub guid: String,
    pub folder_guid: Option<String>,
    pub title: String,
    pub text: String,
    pub spans: Vec<NSpan>,
    pub pinned: bool,
    pub locked: bool,
    /// False for a note this app can show but not yet change safely; shown read only.
    pub editable: bool,
    /// When it last changed (Unix seconds), shown above it.
    pub modified_at: Option<i64>,
    pub created_at: Option<i64>,
    pub shared_by: Option<String>,
}
'@

$notes = Replace-Once $notes '                emphasis: r.emphasis.map(count),' "                emphasis: r.emphasis.map(count),$($lf)                list_start: r.start.map(count),"

$notes = Replace-Once $notes @'
fn item(n: quince_core::notes::Note) -> NItem {
    NItem {
        guid: n.guid,
        folder_guid: n.folder_guid,
        title: n.title,
        snippet: n.snippet,
        modified_at: n.modified_at,
        pinned: n.pinned,
        locked: n.locked,
    }
}
'@ @'
fn item(n: quince_core::notes::Note) -> NItem {
    NItem {
        guid: n.guid,
        folder_guid: n.folder_guid,
        title: n.title,
        snippet: n.snippet,
        modified_at: n.modified_at,
        pinned: n.pinned,
        locked: n.locked,
        created_at: n.created_at,
        shared_by: n.shared_by,
    }
}
'@

$notes = Replace-Once $notes @'
    /// A link's web address (`http` or `https`), opened in the phone's browser.
    pub url: Option<String>,
}
'@ @'
    /// A link's web address (`http` or `https`), opened in the phone's browser.
    pub url: Option<String>,
    pub width: Option<i64>,
    pub height: Option<i64>,
}
'@

$notes = Replace-Once $notes @'
            title: text("title").map(str::to_string),
            url: text("url").map(str::to_string),
            id,
        })
'@ @'
            title: text("title").map(str::to_string),
            url: text("url").map(str::to_string),
            width: info.get("width").and_then(serde_json::Value::as_i64),
            height: info.get("height").and_then(serde_json::Value::as_i64),
            id,
        })
'@

$notes = Replace-Once $notes @'
                    trash: f.is_trash(),
                    guid: f.guid,
                    title: f.title,
                    parent_guid: f.parent_guid,
                })
'@ @'
                    trash: f.is_trash(),
                    guid: f.guid,
                    title: f.title,
                    parent_guid: f.parent_guid,
                    shared_by: f.shared_by,
                })
'@

$notes = Replace-Once $notes @'
                locked: n.locked,
                editable: n.editable && !n.locked,
                modified_at: n.modified_at,
            })
'@ @'
                locked: n.locked,
                editable: n.editable && !n.locked,
                modified_at: n.modified_at,
                created_at: n.created_at,
                shared_by: n.shared_by,
            })
'@

$notes = Replace-Once $notes @'
                locked: true,
                editable: false,
                modified_at: n.modified_at,
            },
        })
'@ @'
                locked: true,
                editable: false,
                modified_at: n.modified_at,
                created_at: n.created_at,
                shared_by: n.shared_by,
            },
        })
'@

$notes = Replace-Once $notes "#[cfg(test)]$($lf)mod tests {" ('include!("windows_notes.rs");' + $lf + $lf + "#[cfg(test)]$($lf)mod tests {")
[IO.File]::WriteAllText($source, $notes, [Text.UTF8Encoding]::new($false))
Copy-Item -LiteralPath (Join-Path $PSScriptRoot 'windows_notes.rs') -Destination (Join-Path (Split-Path $source) 'windows_notes.rs')

# 2. Patch quince-icloud/src/notes.rs (v0.2.1 Read / read_records / store_read) for locked notes & tombstones
$cloudNotes = Join-Path $UpstreamDirectory 'crates/quince-icloud/src/notes.rs'
$cloud = [IO.File]::ReadAllText($cloudNotes).Replace([string][char]13 + [char]10, [string][char]10)

$cloud = Replace-Once $cloud @'
    /// Apple names this record type outright, so locking is something we read rather than
    /// guess.
    locked_notes: std::collections::HashSet<String>,
    /// Tables found in this pass: id and Apple's data for it (None when gone).
    tables: Vec<(String, Option<String>)>,
    /// Whom what this pass read reaches (sharing.rs).
    sharing: SharingRead,
}
'@ @'
    /// Apple names this record type outright, so locking is something we read rather than
    /// guess.
    locked_notes: std::collections::HashSet<String>,
    tombstone_targets: std::collections::HashSet<String>,
    /// Tables found in this pass: id and Apple's data for it (None when gone).
    tables: Vec<(String, Option<String>)>,
    /// Whom what this pass read reaches (sharing.rs).
    sharing: SharingRead,
}
'@

$cloud = Replace-Once $cloud @'
fn read_records(records: &[Value]) -> Read {
    let mut out = Read::default();
    for record in records {
        let removed = record
            .get("deleted")
            .and_then(Value::as_bool)
            .unwrap_or(false)
            || field::flag(record, "Deleted");

        let Some(kind) = field::record_type(record) else {
            // A tombstone has a name and nothing else. Skipping them left notes deleted
            // elsewhere on screen here, and saving one of those wrote it back to Apple —
            // which is exactly how a deleted note reappears.
            if removed {
                if let Some(name) = field::record_name(record) {
                    // A tombstone does not say what it was: a folder's name is tried as a
                    // folder too — removing one this library does not have does nothing — or
                    // a folder deleted on a phone stayed in the sidebar here for good.
                    out.gone_folders.push(name.clone());
                    out.sharing.gone.push(name.clone());
                    out.gone.push(name);
                }
            }
            continue;
        };

        match kind.as_str() {
            // A locked note is a record of its own type, not a `Note` (icloud.com reads both).
            // Only `Note` was read, so a locked note never reached the library, on the phone
            // or here: it showed up only once its lock was taken off.
            "Note" | LOCKED_NOTE => {
                let Some(name) = field::record_name(record) else {
                    continue;
                };
                if removed {
                    out.gone.push(name);
                } else if kind == LOCKED_NOTE {
                    // Listed by its title, locked: its body is sealed with the note's own
                    // password, opened only when it is typed (`notes_locked`), never read,
                    // fetched or written here.
                    if let Some(mut note) = note_from_record(record) {
                        note.body = None;
                        note.runs = None;
                        note.editable = false;
                        out.locked_notes.insert(note.guid.clone());
                        out.sharing
                            .notes
                            .push((note.guid.clone(), share::kept(record)));
                        out.notes.push(note);
                    }
                } else {
                    // A document Apple wrote is worth keeping the shape of. A note created
                    // here is built from it, because one built from nothing shows on a phone
                    // as an empty note. Noticed during sync rather than fetched on demand:
                    // notes sit far enough into the zone walk that the first page of a hundred
                    // and thirty-nine records held none of them.
                    if out.template.is_none()
                        && record.pointer(&format!("/fields/{FROM_ASSET}")).is_none()
                    {
                        out.template = record
                            .pointer("/fields/TextDataEncrypted/value")
                            .and_then(Value::as_str)
                            .filter(|d| crate::ckdocument::has_merge_records(d))
                            .map(ToString::to_string);
                    }
                    if let Some(note) = note_from_record(record) {
                        out.sharing
                            .notes
                            .push((note.guid.clone(), share::kept(record)));
                        out.notes.push(note);
                    }
                }
            }
'@ @'
fn read_records(records: &[Value]) -> Read {
    let mut out = Read::default();
    for record in records {
        let flag_set = |name: &str| {
            field::flag(record, name)
                || record
                    .pointer(&format!("/fields/{name}/value"))
                    .and_then(Value::as_bool)
                    .unwrap_or(false)
        };
        let removed = record
            .get("deleted")
            .and_then(Value::as_bool)
            .unwrap_or(false)
            || flag_set("Deleted")
            || flag_set("MarkedForDeletion");

        let Some(kind) = field::record_type(record) else {
            // A tombstone has a name and nothing else. Skipping them left notes deleted
            // elsewhere on screen here, and saving one of those wrote it back to Apple —
            // which is exactly how a deleted note reappears.
            if removed {
                if let Some(name) = field::record_name(record) {
                    if let Some(target) = tombstone_note_target(&name) {
                        out.tombstone_targets.insert(target);
                    }
                    // A tombstone does not say what it was: a folder's name is tried as a
                    // folder too — removing one this library does not have does nothing — or
                    // a folder deleted on a phone stayed in the sidebar here for good.
                    out.gone_folders.push(name.clone());
                    out.sharing.gone.push(name.clone());
                    out.gone.push(name);
                }
            }
            continue;
        };

        match kind.as_str() {
            "Note" | LOCKED_NOTE => {
                let Some(name) = field::record_name(record) else {
                    continue;
                };
                if removed {
                    out.gone.push(name);
                } else {
                    let sealed = kind == LOCKED_NOTE
                        || locked::is_sealed(record);
                    if sealed {
                        out.locked_notes.insert(name.clone());
                    }
                    if !sealed
                        && out.template.is_none()
                        && record.pointer(&format!("/fields/{FROM_ASSET}")).is_none()
                    {
                        out.template = record
                            .pointer("/fields/TextDataEncrypted/value")
                            .and_then(Value::as_str)
                            .filter(|d| crate::ckdocument::has_merge_records(d))
                            .map(ToString::to_string);
                    }
                    if let Some(mut note) = note_from_record(record) {
                        if sealed {
                            note.body = None;
                            note.runs = None;
                            note.locked = true;
                            note.editable = false;
                        }
                        out.sharing
                            .notes
                            .push((note.guid.clone(), share::kept(record)));
                        out.notes.push(note);
                    }
                }
            }
'@

$cloud = Replace-Once $cloud @'
            "Note_UserSpecific" | "PasswordProtectedNote_UserSpecific" => {
                if let Some(target) = field::reference(record, "Note") {
'@ @'
            "Note_UserSpecific" | "PasswordProtectedNote_UserSpecific" => {
                if let Some(target) = field::reference(record, "Note")
                    .or_else(|| field::reference(record, "PasswordProtectedNote"))
                {
'@

$cloud = Replace-Once $cloud @'
        pins,
        locked_notes,
        tables,
        sharing: _,
    } = read;
'@ @'
        pins,
        locked_notes,
        tombstone_targets,
        tables,
        sharing: _,
    } = read;
'@

$cloud = Replace-Once $cloud '    let in_pass: std::collections::HashSet<String> = notes.iter().map(|n| n.guid.clone()).collect();' @'
    let in_pass: std::collections::HashSet<String> = notes.iter().map(|n| n.guid.clone()).collect();
    for target in tombstone_targets {
        if !in_pass.contains(&target) {
            gone.push(target);
        }
    }
'@

$cloud = Replace-Once $cloud '.filter(|r| r["recordType"] == "Note")' '.filter(|r| matches!(r["recordType"].as_str(), Some("Note" | "PasswordProtectedNote")))'
$cloud += $lf + 'include!("windows_checklist_sync.rs");' + $lf
[IO.File]::WriteAllText($cloudNotes, $cloud, [Text.UTF8Encoding]::new($false))
Copy-Item -LiteralPath (Join-Path $PSScriptRoot 'windows_checklist_sync.rs') -Destination (Join-Path (Split-Path $cloudNotes) 'windows_checklist_sync.rs')

# 3. Patch quince-icloud/src/notes_locked.rs: parse CryptoIterationCount across CloudKit encodings, support 12/16-byte IV, and emit safe diagnostics
$lockedNotes = Join-Path $UpstreamDirectory 'crates/quince-icloud/src/notes_locked.rs'
$locked = [IO.File]::ReadAllText($lockedNotes).Replace([string][char]13 + [char]10, [string][char]10)

$locked = Replace-Once $locked @'
fn number_of(record: &Value, name: &str) -> Option<i64> {
    [format!("{name}Encrypted"), name.to_string()]
        .iter()
        .find_map(|k| record.pointer(&format!("/fields/{k}/value"))?.as_i64())
}
'@ @'
fn parse_number_value(v: &Value) -> Option<i64> {
    if let Some(n) = v.as_i64() {
        return Some(n);
    }
    if let Some(n) = v.as_u64() {
        return i64::try_from(n).ok();
    }
    if let Some(f) = v.as_f64() {
        if f.is_finite() && f.fract() == 0.0 && f >= 0.0 && f <= i64::MAX as f64 {
            return Some(f as i64);
        }
    }
    if let Some(s) = v.as_str() {
        let trimmed = s.trim();
        if let Ok(n) = trimmed.parse::<i64>() {
            return Some(n);
        }
        if let Ok(bytes) = B64.decode(trimmed) {
            if let Ok(text) = std::str::from_utf8(&bytes) {
                if let Ok(n) = text.trim().parse::<i64>() {
                    return Some(n);
                }
            }
            if bytes.len() == 4 {
                let le = i64::from(u32::from_le_bytes(bytes[..4].try_into().ok()?));
                let be = i64::from(u32::from_be_bytes(bytes[..4].try_into().ok()?));
                if (1..=i64::from(MOST_ITERATIONS)).contains(&be) {
                    return Some(be);
                }
                if (1..=i64::from(MOST_ITERATIONS)).contains(&le) {
                    return Some(le);
                }
            }
            if bytes.len() == 8 {
                let le = u64::from_le_bytes(bytes[..8].try_into().ok()?);
                let be = u64::from_be_bytes(bytes[..8].try_into().ok()?);
                if (1..=u64::from(MOST_ITERATIONS)).contains(&be) {
                    return i64::try_from(be).ok();
                }
                if (1..=u64::from(MOST_ITERATIONS)).contains(&le) {
                    return i64::try_from(le).ok();
                }
            }
        }
    }
    None
}

fn number_of(record: &Value, name: &str) -> Option<i64> {
    [format!("{name}Encrypted"), name.to_string()]
        .iter()
        .find_map(|k| {
            let val = record.pointer(&format!("/fields/{k}/value"))?;
            parse_number_value(val)
        })
}

fn field_shape(record: &Value, name: &str) -> String {
    for key in [format!("{name}Encrypted"), name.to_string()] {
        if let Some(field) = record.pointer(&format!("/fields/{key}")) {
            let ftype = field.get("type").and_then(Value::as_str).unwrap_or("?");
            let vkind = match field.get("value") {
                Some(Value::Number(n)) => format!("number({n})"),
                Some(Value::String(s)) => {
                    if let Ok(b) = B64.decode(s.trim()) {
                        format!("string(len={},b64_bytes={})", s.len(), b.len())
                    } else {
                        format!("string(len={})", s.len())
                    }
                }
                Some(Value::Null) => "null".to_string(),
                Some(Value::Bool(b)) => format!("bool({b})"),
                Some(Value::Array(a)) => format!("array(len={})", a.len()),
                Some(Value::Object(_)) => "object".to_string(),
                None => "absent".to_string(),
            };
            return format!("{key}[type={ftype},value={vkind}]");
        }
    }
    format!("{name}[absent]")
}
'@

$locked = Replace-Once $locked @'
pub fn sealed(record: &Value) -> Result<Sealed> {
    let not_here = || {
        Error::Refused(
            "This note is locked in a way Skykeep can’t open — open it on an Apple device.".into(),
        )
    };
    if record.pointer(&format!("/fields/{BODY}")).is_none()
        && record.pointer("/fields/TextDataAsset").is_some()
    {
        return Err(Error::Refused(
            "This locked note is too long for Skykeep to open yet.".into(),
        ));
    }
    let iterations = number_of(record, ITERATIONS)
        .and_then(|n| u32::try_from(n).ok())
        .filter(|n| (1..=MOST_ITERATIONS).contains(n))
        .ok_or_else(not_here)?;
    Ok(Sealed {
        salt: bytes_of(record, SALT).ok_or_else(not_here)?,
        iterations,
        wrapped_key: bytes_of(record, WRAPPED_KEY).ok_or_else(not_here)?,
        iv: bytes_of(record, IV).ok_or_else(not_here)?,
        tag: bytes_of(record, TAG).ok_or_else(not_here)?,
        ciphertext: record
            .pointer(&format!("/fields/{BODY}/value"))
            .and_then(Value::as_str)
            .and_then(|v| B64.decode(v.trim()).ok())
            .ok_or_else(not_here)?,
    })
}
'@ @'
pub fn sealed(record: &Value) -> Result<Sealed> {
    let not_here = |missing: &str| {
        let mut keys: Vec<&str> = record
            .get("fields")
            .and_then(Value::as_object)
            .map(|m| m.keys().map(String::as_str).collect())
            .unwrap_or_default();
        keys.sort_unstable();
        let shape = field_shape(record, missing);
        Error::Refused(format!(
            "This note is locked in a way Skykeep can’t open — open it on an Apple device. (missing {missing}: {shape}; fields: {})",
            keys.join(", ")
        ))
    };
    if record.pointer(&format!("/fields/{BODY}")).is_none()
        && record.pointer("/fields/TextDataAsset").is_some()
    {
        return Err(Error::Refused(
            "This locked note is too long for Skykeep to open yet.".into(),
        ));
    }
    let iterations = number_of(record, ITERATIONS)
        .and_then(|n| u32::try_from(n).ok())
        .filter(|n| (1..=MOST_ITERATIONS).contains(n))
        .ok_or_else(|| not_here(ITERATIONS))?;
    Ok(Sealed {
        salt: bytes_of(record, SALT).ok_or_else(|| not_here(SALT))?,
        iterations,
        wrapped_key: bytes_of(record, WRAPPED_KEY).ok_or_else(|| not_here(WRAPPED_KEY))?,
        iv: bytes_of(record, IV).ok_or_else(|| not_here(IV))?,
        tag: bytes_of(record, TAG).ok_or_else(|| not_here(TAG))?,
        ciphertext: record
            .pointer(&format!("/fields/{BODY}/value"))
            .and_then(Value::as_str)
            .and_then(|v| B64.decode(v.trim()).ok())
            .ok_or_else(|| not_here(BODY))?,
    })
}
'@

$locked = Replace-Once $locked @'
pub fn decrypt(sealed: &Sealed, password: &str) -> Result<Vec<u8>> {
    use aes_gcm::aead::consts::U16;
    use aes_gcm::aead::{generic_array::GenericArray, AeadInPlace, KeyInit};
    if sealed.iv.len() != 16 || sealed.tag.len() != 16 {
        return Err(Error::Protocol(format!(
            "a locked note's IV/tag were {}/{} bytes, not 16/16",
            sealed.iv.len(),
            sealed.tag.len()
        )));
    }
    let mut key = note_key(sealed, password)?;
    let nonce = GenericArray::from_slice(&sealed.iv);
    let tag = GenericArray::from_slice(&sealed.tag);
    let mut buffer = sealed.ciphertext.clone();
    let opened = match key.len() {
        16 => aes_gcm::AesGcm::<aes::Aes128, U16>::new_from_slice(&key)
            .map_err(|_| wrong_password())?
            .decrypt_in_place_detached(nonce, b"", &mut buffer, tag),
        _ => aes_gcm::AesGcm::<aes::Aes256, U16>::new_from_slice(&key)
            .map_err(|_| wrong_password())?
            .decrypt_in_place_detached(nonce, b"", &mut buffer, tag),
    };
    key.fill(0);
    opened.map_err(|_| wrong_password())?;
    Ok(buffer)
}
'@ @'
pub fn decrypt(sealed: &Sealed, password: &str) -> Result<Vec<u8>> {
    use aes_gcm::aead::consts::{U12, U16};
    use aes_gcm::aead::{generic_array::GenericArray, AeadInPlace, KeyInit};
    if !matches!(sealed.iv.len(), 12 | 16) || sealed.tag.len() != 16 {
        return Err(Error::Protocol(format!(
            "a locked note's IV/tag were {}/{} bytes, not 12|16/16",
            sealed.iv.len(),
            sealed.tag.len()
        )));
    }
    let mut key = note_key(sealed, password)?;
    let tag = GenericArray::from_slice(&sealed.tag);
    let mut buffer = sealed.ciphertext.clone();
    let opened = match (key.len(), sealed.iv.len()) {
        (16, 12) => aes_gcm::AesGcm::<aes::Aes128, U12>::new_from_slice(&key)
            .map_err(|_| wrong_password())?
            .decrypt_in_place_detached(GenericArray::from_slice(&sealed.iv), b"", &mut buffer, tag),
        (16, 16) => aes_gcm::AesGcm::<aes::Aes128, U16>::new_from_slice(&key)
            .map_err(|_| wrong_password())?
            .decrypt_in_place_detached(GenericArray::from_slice(&sealed.iv), b"", &mut buffer, tag),
        (_, 12) => aes_gcm::AesGcm::<aes::Aes256, U12>::new_from_slice(&key)
            .map_err(|_| wrong_password())?
            .decrypt_in_place_detached(GenericArray::from_slice(&sealed.iv), b"", &mut buffer, tag),
        (_, 16) => aes_gcm::AesGcm::<aes::Aes256, U16>::new_from_slice(&key)
            .map_err(|_| wrong_password())?
            .decrypt_in_place_detached(GenericArray::from_slice(&sealed.iv), b"", &mut buffer, tag),
        _ => unreachable!(),
    };
    key.fill(0);
    opened.map_err(|_| wrong_password())?;
    Ok(buffer)
}
'@

[IO.File]::WriteAllText($lockedNotes, $locked, [Text.UTF8Encoding]::new($false))
