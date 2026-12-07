param([Parameter(Mandatory)][string] $UpstreamDirectory)

$ErrorActionPreference = 'Stop'
$source = Join-Path $UpstreamDirectory 'crates/quince-mobile/src/reminders.rs'
$reminders = [IO.File]::ReadAllText($source).Replace([string][char]13 + [char]10, [string][char]10)
$lf = [char]10

function Replace-Once([string] $text, [string] $before, [string] $after) {
    $b = $before.Replace([string][char]13 + [char]10, [string][char]10)
    $a = $after.Replace([string][char]13 + [char]10, [string][char]10)
    if ([regex]::Matches($text, [regex]::Escape($b)).Count -ne 1) {
        throw "Unexpected upstream Reminders source near '$b'."
    }
    $text.Replace($b, $a)
}

$reminders = Replace-Once $reminders @'
pub struct RList {
    pub guid: String,
    pub title: String,
    /// `#rrggbb`, or none for Apple's default.
    pub colour: Option<String>,
    pub open: u32,
}
'@ @'
pub struct RList {
    pub guid: String,
    pub title: String,
    /// `#rrggbb`, or none for Apple's default.
    pub colour: Option<String>,
    pub open: u32,
    pub emblem: Option<String>,
    pub group_guid: Option<String>,
    pub pinned: bool,
    pub pinned_at: Option<i64>,
    pub sorting: Option<String>,
}
'@

$reminders = Replace-Once $reminders @'
    pub parent_guid: Option<String>,
    pub repeats: bool,
}
'@ @'
    pub parent_guid: Option<String>,
    pub repeats: bool,
    pub recur_frequency: Option<i64>,
    pub recur_interval: Option<i64>,
    pub timezone: Option<String>,
    pub section_guid: Option<String>,
    pub created_at: Option<i64>,
}
'@

$reminders = Replace-Once $reminders @'
    pub priority: Option<i64>,
    pub list_guid: Option<String>,
}
'@ @'
    pub priority: Option<i64>,
    pub list_guid: Option<String>,
    pub parent_guid: Option<String>,
    pub clear_parent: bool,
}
'@

$reminders = Replace-Once $reminders @'
        parent_guid: r.parent_guid,
        repeats,
    }
'@ @'
        parent_guid: r.parent_guid,
        repeats,
        recur_frequency: r.recur_frequency,
        recur_interval: r.recur_interval,
        timezone: r.timezone,
        section_guid: r.section_guid,
        created_at: r.created_at,
    }
'@

$reminders = Replace-Once $reminders @'
                    guid: list.guid,
                    title: list.title,
                    colour: list.colour,
                })
'@ @'
                    guid: list.guid,
                    title: list.title,
                    colour: list.colour,
                    emblem: list.emblem,
                    group_guid: list.group_guid,
                    pinned: list.pinned,
                    pinned_at: list.pinned_at,
                    sorting: list.sorting,
                })
'@

$reminders = Replace-Once $reminders @'
            priority: edit.priority,
            list_guid: edit.list_guid,
            ..Default::default()
'@ @'
            priority: edit.priority,
            list_guid: edit.list_guid,
            parent_guid: if edit.clear_parent {
                Some(None)
            } else {
                edit.parent_guid.map(Some)
            },
            ..Default::default()
'@

$reminders += $lf + 'include!("windows_reminders.rs");' + $lf
[IO.File]::WriteAllText($source, $reminders, [Text.UTF8Encoding]::new($false))
Copy-Item -LiteralPath (Join-Path $PSScriptRoot 'windows_reminders.rs') -Destination (Join-Path (Split-Path $source) 'windows_reminders.rs')
