param([Parameter(Mandatory)][string] $UpstreamDirectory)

$ErrorActionPreference = 'Stop'
$source = Join-Path $UpstreamDirectory 'crates/quince-mobile/src/outbox.rs'
$outbox = [IO.File]::ReadAllText($source).Replace([string][char]13 + [char]10, [string][char]10)
$lf = [char]10

$outbox += $lf + 'include!("windows_sync.rs");' + $lf
[IO.File]::WriteAllText($source, $outbox, [Text.UTF8Encoding]::new($false))
Copy-Item -LiteralPath (Join-Path $PSScriptRoot 'windows_sync.rs') -Destination (Join-Path (Split-Path $source) 'windows_sync.rs')
