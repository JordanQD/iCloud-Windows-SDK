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

# The pinned crate ships these implementations without declaring them in the crate root.
$icloudSource = Join-Path $UpstreamDirectory 'crates/quince-icloud/src'
foreach ($module in @('notes_attach.rs', 'notes_locked.rs')) {
    if (-not (Test-Path -LiteralPath (Join-Path $icloudSource $module) -PathType Leaf)) {
        throw "Missing upstream module '$module'."
    }
}
$notesRoot = Join-Path $icloudSource 'notes.rs'
$icloudNotes = [IO.File]::ReadAllText($notesRoot)
$icloudNotes += $lf + $lf + '#[path = "notes_attach.rs"]' + $lf + 'pub mod attachments;' + $lf +
    '#[path = "notes_locked.rs"]' + $lf + 'pub mod locked;' + $lf
[IO.File]::WriteAllText($notesRoot, $icloudNotes, [Text.UTF8Encoding]::new($false))
