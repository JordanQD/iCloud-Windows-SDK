param([Parameter(Mandatory)][string] $UpstreamDirectory)

$ErrorActionPreference = 'Stop'
$source = Join-Path $UpstreamDirectory 'crates/quince-mobile/src/notes.rs'
$notes = [IO.File]::ReadAllText($source).Replace([string][char]13 + [char]10, [string][char]10)
$lf = [char]10

function Replace-Once([string] $text, [string] $before, [string] $after) {
    if ([regex]::Matches($text, [regex]::Escape($before)).Count -ne 1) {
        throw "Unexpected upstream Notes source near '$before'."
    }
    $text.Replace($before, $after)
}

$notes = Replace-Once $notes "#[derive(uniffi::Record)]$($lf)pub struct NSpan" "#[derive(uniffi::Record, PartialEq)]$($lf)pub struct NSpan"
$notes = Replace-Once $notes "    pub emphasis: Option<u32>,$($lf)}" "    pub emphasis: Option<u32>,$($lf)    pub list_start: Option<u32>,$($lf)}"
$notes = Replace-Once $notes '                emphasis: r.emphasis.map(count),' "                emphasis: r.emphasis.map(count),$($lf)                list_start: r.start.map(count),"
$notes = Replace-Once $notes "#[cfg(test)]$($lf)mod tests {" ('include!("windows_notes.rs");' + $lf + $lf + "#[cfg(test)]$($lf)mod tests {")
[IO.File]::WriteAllText($source, $notes, [Text.UTF8Encoding]::new($false))
Copy-Item -LiteralPath (Join-Path $PSScriptRoot 'windows_notes.rs') -Destination (Join-Path (Split-Path $source) 'windows_notes.rs')

$cloudNotes = Join-Path $UpstreamDirectory 'crates/quince-icloud/src/notes.rs'
$cloud = [IO.File]::ReadAllText($cloudNotes).Replace([string][char]13 + [char]10, [string][char]10)
$cloud = Replace-Once $cloud @'
    // Apple names this record type outright, so locking is something we read rather than guess.
    let mut locked_notes: std::collections::HashSet<String> = std::collections::HashSet::new();

    // Tables found in this pass: id and cells (None when gone or unreadable).
    let mut tables: Vec<(String, Option<Vec<Vec<String>>>)> = Vec::new();
    for record in &records {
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
                    gone_folders.push(name.clone());
                    gone.push(name);
                }
            }
            continue;
        };
'@.Replace([string][char]13 + [char]10, [string][char]10) @'
    // Apple names this record type outright, so locking is something we read rather than guess.
    let mut locked_notes: std::collections::HashSet<String> = std::collections::HashSet::new();
    let mut tombstone_targets: std::collections::HashSet<String> = std::collections::HashSet::new();

    // Tables found in this pass: id and cells (None when gone or unreadable).
    let mut tables: Vec<(String, Option<Vec<Vec<String>>>)> = Vec::new();
    for record in &records {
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
                        tombstone_targets.insert(target);
                    }
                    // A tombstone does not say what it was: a folder's name is tried as a
                    // folder too — removing one this library does not have does nothing — or
                    // a folder deleted on a phone stayed in the sidebar here for good.
                    gone_folders.push(name.clone());
                    gone.push(name);
                }
            }
            continue;
        };
'@.Replace([string][char]13 + [char]10, [string][char]10)
$cloud = Replace-Once $cloud @'
            "Note" => {
                let Some(name) = field::record_name(record) else {
                    continue;
                };
                if removed {
                    gone.push(name);
                } else {
                    // A document Apple wrote is worth keeping the shape of. A note created
                    // here is built from it, because one built from nothing shows on a phone
                    // as an empty note. Noticed during sync rather than fetched on demand:
                    // notes sit far enough into the zone walk that the first page of a hundred
                    // and thirty-nine records held none of them.
                    if template.is_none()
                        && record.pointer(&format!("/fields/{FROM_ASSET}")).is_none()
                    {
                        template = record
                            .pointer("/fields/TextDataEncrypted/value")
                            .and_then(Value::as_str)
                            .filter(|d| crate::ckdocument::has_merge_records(d))
                            .map(ToString::to_string);
                    }
                    notes.extend(note_from_record(record));
                }
            }
'@.Replace([string][char]13 + [char]10, [string][char]10) @'
            "Note" | "PasswordProtectedNote" => {
                let Some(name) = field::record_name(record) else {
                    continue;
                };
                if removed {
                    gone.push(name);
                } else {
                    let sealed = kind == "PasswordProtectedNote"
                        || locked::is_sealed(record);
                    if sealed {
                        locked_notes.insert(name.clone());
                    }
                    // A document Apple wrote is worth keeping the shape of. A note created
                    // here is built from it, because one built from nothing shows on a phone
                    // as an empty note. Noticed during sync rather than fetched on demand:
                    // notes sit far enough into the zone walk that the first page of a hundred
                    // and thirty-nine records held none of them.
                    if !sealed
                        && template.is_none()
                        && record.pointer(&format!("/fields/{FROM_ASSET}")).is_none()
                    {
                        template = record
                            .pointer("/fields/TextDataEncrypted/value")
                            .and_then(Value::as_str)
                            .filter(|d| crate::ckdocument::has_merge_records(d))
                            .map(ToString::to_string);
                    }
                    if let Some(mut note) = note_from_record(record) {
                        if sealed {
                            note.locked = true;
                            note.editable = false;
                        }
                        notes.push(note);
                    }
                }
            }
'@.Replace([string][char]13 + [char]10, [string][char]10)
$cloud = Replace-Once $cloud @'
            "Note_UserSpecific" | "PasswordProtectedNote_UserSpecific" => {
                if let Some(target) = field::reference(record, "Note") {
'@.Replace([string][char]13 + [char]10, [string][char]10) @'
            "Note_UserSpecific" | "PasswordProtectedNote_UserSpecific" => {
                if let Some(target) = field::reference(record, "Note")
                    .or_else(|| field::reference(record, "PasswordProtectedNote"))
                {
'@.Replace([string][char]13 + [char]10, [string][char]10)
$cloud = Replace-Once $cloud '    let in_pass: std::collections::HashSet<String> = notes.iter().map(|n| n.guid.clone()).collect();' @'
    let in_pass: std::collections::HashSet<String> = notes.iter().map(|n| n.guid.clone()).collect();
    for target in tombstone_targets {
        if !in_pass.contains(&target) {
            gone.push(target);
        }
    }
'@.Replace([string][char]13 + [char]10, [string][char]10)
$cloud = Replace-Once $cloud '.filter(|r| r["recordType"] == "Note")' '.filter(|r| matches!(r["recordType"].as_str(), Some("Note" | "PasswordProtectedNote")))'
$cloud += $lf + 'include!("windows_checklist_sync.rs");' + $lf
[IO.File]::WriteAllText($cloudNotes, $cloud, [Text.UTF8Encoding]::new($false))
Copy-Item -LiteralPath (Join-Path $PSScriptRoot 'windows_checklist_sync.rs') -Destination (Join-Path (Split-Path $cloudNotes) 'windows_checklist_sync.rs')

$lockedNotes = Join-Path $UpstreamDirectory 'crates/quince-icloud/src/notes_locked.rs'
$locked = [IO.File]::ReadAllText($lockedNotes).Replace([string][char]13 + [char]10, [string][char]10)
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
'@.Replace([string][char]13 + [char]10, [string][char]10) @'
pub fn sealed(record: &Value) -> Result<Sealed> {
    let not_here = |missing: &str| {
        let mut keys: Vec<&str> = record
            .get("fields")
            .and_then(Value::as_object)
            .map(|m| m.keys().map(String::as_str).collect())
            .unwrap_or_default();
        keys.sort_unstable();
        Error::Refused(format!(
            "This note is locked in a way Skykeep can’t open — open it on an Apple device. (missing {missing}; fields: {})",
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
'@.Replace([string][char]13 + [char]10, [string][char]10)
[IO.File]::WriteAllText($lockedNotes, $locked, [Text.UTF8Encoding]::new($false))
