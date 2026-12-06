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
                        || crate::notes_locked::is_sealed(record);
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
$cloud = Replace-Once $cloud '.filter(|r| r["recordType"] == "Note")' '.filter(|r| matches!(r["recordType"].as_str(), Some("Note" | "PasswordProtectedNote")))'
$cloud += $lf + 'include!("windows_checklist_sync.rs");' + $lf
[IO.File]::WriteAllText($cloudNotes, $cloud, [Text.UTF8Encoding]::new($false))
Copy-Item -LiteralPath (Join-Path $PSScriptRoot 'windows_checklist_sync.rs') -Destination (Join-Path (Split-Path $cloudNotes) 'windows_checklist_sync.rs')
