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
$hook = [IO.File]::ReadAllText((Join-Path $PSScriptRoot 'windows_checklist_hook.rs.txt')).Replace([string][char]13 + [char]10, [string][char]10)
$anchor = "        let Some((target, rewritten)) =$($lf)            rewrite_for_save(encoded, &theirs, base, body, runs, base_runs)?"
$cloud = Replace-Once $cloud $anchor ($hook + $anchor)
$cloud += $lf + 'include!("windows_checklist_sync.rs");' + $lf
[IO.File]::WriteAllText($cloudNotes, $cloud, [Text.UTF8Encoding]::new($false))
Copy-Item -LiteralPath (Join-Path $PSScriptRoot 'windows_checklist_sync.rs') -Destination (Join-Path (Split-Path $cloudNotes) 'windows_checklist_sync.rs')
