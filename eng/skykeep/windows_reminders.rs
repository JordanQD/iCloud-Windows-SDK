use quince_core::alarms::DueAlarm;
use quince_core::reminders::{
    EarlyAlert, MessagingPerson, PlaceAlarm, ReminderDetail, ReminderGroup, ReminderSection,
    ReminderSmartList, RepeatRule, TagCount,
};
use quince_icloud::reminders::{details, is_list_sorting, more, ReminderEdit, Repeat};

#[derive(uniffi::Record)]
pub struct RGroup {
    pub guid: String,
    pub title: String,
    pub sort_order: i64,
}

#[derive(uniffi::Record)]
pub struct RSection {
    pub guid: String,
    pub list_guid: String,
    pub title: String,
    pub created_at: Option<i64>,
}

#[derive(uniffi::Record)]
pub struct REarlyAlert {
    pub id: String,
    pub count: i64,
    pub unit: i64,
}

#[derive(uniffi::Record)]
pub struct RDetail {
    pub guid: String,
    pub tags: Vec<String>,
    pub url: Option<String>,
    pub early_alerts: Vec<REarlyAlert>,
    pub other_attachments: u32,
    pub images: Vec<String>,
}

#[derive(uniffi::Record)]
pub struct RTagCount {
    pub name: String,
    pub open: u32,
}

#[derive(uniffi::Record)]
pub struct RSmartList {
    pub guid: String,
    pub kind: String,
    pub title: Option<String>,
    pub colour: Option<String>,
    pub emblem: Option<String>,
    pub pinned: bool,
    pub sorting: Option<String>,
}

#[derive(uniffi::Record)]
pub struct RSmartListContents {
    pub reminders: Vec<RItem>,
    pub unknown: Vec<String>,
}

#[derive(uniffi::Record)]
pub struct RTagEntry {
    pub reminder_guid: String,
    pub tags: Vec<String>,
}

#[derive(uniffi::Record)]
pub struct RCustomCount {
    pub list_guid: String,
    pub count: u32,
}

#[derive(uniffi::Record)]
pub struct RExtras {
    pub tags_by_reminder: Vec<RTagEntry>,
    pub custom_counts: Vec<RCustomCount>,
}

#[derive(uniffi::Record)]
pub struct RRepeatRule {
    pub frequency: i64,
    pub interval: i64,
    pub end_at: Option<i64>,
    pub occurrence_count: i64,
    pub days_of_week: Vec<i64>,
    pub other: Vec<String>,
}

#[derive(uniffi::Record)]
pub struct RPlaceAlarm {
    pub title: Option<String>,
    pub proximity: Option<String>,
    pub kind: String,
}

#[derive(uniffi::Record)]
pub struct RMessagingPerson {
    pub name: Option<String>,
    pub handles: Vec<String>,
}

#[derive(uniffi::Record)]
pub struct RMore {
    pub guid: String,
    pub repeat: Option<RRepeatRule>,
    pub time_zone: Option<String>,
    pub urgent: Option<bool>,
    pub location: Option<RPlaceAlarm>,
    pub messaging: Option<RMessagingPerson>,
}

#[derive(uniffi::Record)]
pub struct RMarks {
    pub guid: String,
    pub days_of_week: Vec<i64>,
    pub urgent: bool,
    pub location: Option<RPlaceAlarm>,
    pub messaging: Option<String>,
    pub url: Option<String>,
}

#[derive(uniffi::Record)]
pub struct RCreateOptions {
    pub list_guid: String,
    pub title: String,
    pub due_at: Option<i64>,
    pub all_day: bool,
    pub flagged: bool,
    pub priority: Option<i64>,
    pub notes: Option<String>,
    pub parent_guid: Option<String>,
}

#[derive(uniffi::Record, Debug, Clone, PartialEq, Eq)]
pub struct RDueAlarm {
    pub key: String,
    pub reminder_guid: String,
    pub list_guid: String,
    pub title: String,
    pub notes: Option<String>,
    pub list_title: Option<String>,
    pub fires_at: i64,
}

fn reminders_input(message: &str) -> quince_core::Error {
    quince_core::Error::Io(std::io::Error::new(std::io::ErrorKind::InvalidInput, message))
}

fn map_group(g: ReminderGroup) -> RGroup {
    RGroup {
        guid: g.guid,
        title: g.title,
        sort_order: g.sort_order,
    }
}

fn map_section(s: ReminderSection) -> RSection {
    RSection {
        guid: s.guid,
        list_guid: s.list_guid,
        title: s.title,
        created_at: s.created_at,
    }
}

fn map_early_alert(a: EarlyAlert) -> REarlyAlert {
    REarlyAlert {
        id: a.id,
        count: a.count,
        unit: a.unit,
    }
}

fn map_detail(d: ReminderDetail) -> RDetail {
    RDetail {
        guid: d.guid,
        tags: d.tags,
        url: d.url,
        early_alerts: d.early_alerts.into_iter().map(map_early_alert).collect(),
        other_attachments: count(d.other_attachments),
        images: d.images,
    }
}

fn map_tag_count(t: TagCount) -> RTagCount {
    RTagCount {
        name: t.name,
        open: count(t.open),
    }
}

fn map_smart_list(s: ReminderSmartList) -> RSmartList {
    RSmartList {
        guid: s.guid,
        kind: s.kind,
        title: s.title,
        colour: s.colour,
        emblem: s.emblem,
        pinned: s.pinned,
        sorting: s.sorting,
    }
}

fn map_repeat_rule(r: RepeatRule) -> RRepeatRule {
    RRepeatRule {
        frequency: r.frequency,
        interval: r.interval,
        end_at: r.end_at,
        occurrence_count: r.occurrence_count,
        days_of_week: r.days_of_week,
        other: r.other,
    }
}

fn map_place_alarm(p: PlaceAlarm) -> RPlaceAlarm {
    RPlaceAlarm {
        title: p.title,
        proximity: p.proximity,
        kind: p.kind,
    }
}

fn map_messaging_person(m: MessagingPerson) -> RMessagingPerson {
    RMessagingPerson {
        name: m.name,
        handles: m.handles,
    }
}

fn map_due_alarm(a: DueAlarm) -> RDueAlarm {
    RDueAlarm {
        key: a.key,
        reminder_guid: a.reminder_guid,
        list_guid: a.list_guid,
        title: a.title,
        notes: a.notes,
        list_title: a.list_title,
        fires_at: a.fires_at,
    }
}

fn parse_repeat_request(
    frequency: Option<i64>,
    interval: Option<i64>,
    end_at: Option<i64>,
    days_of_week: &[i64],
) -> quince_core::Result<(Option<Repeat>, Option<i64>, Vec<i64>)> {
    let Some(freq) = frequency else {
        return Ok((None, None, Vec::new()));
    };
    if !(0..=4).contains(&freq) {
        return Err(reminders_input(
            "Repeat frequency must be 0 (daily), 1 (weekly), 2 (monthly), 3 (yearly), or 4 (hourly).",
        ));
    }
    let step = interval.unwrap_or(1);
    if !(1..=1_000).contains(&step) {
        return Err(reminders_input("Repeat interval must be between 1 and 1000."));
    }
    if days_of_week.iter().any(|day| !(1..=7).contains(day)) {
        return Err(reminders_input("Days of week must be between 1 (Sunday) and 7 (Saturday)."));
    }
    let days = if freq == 1 {
        days_of_week.to_vec()
    } else {
        Vec::new()
    };
    Ok((Some(Repeat { frequency: freq, interval: step }), end_at, days))
}

fn create_reminder_with_options_in_library(
    l: &mut quince_core::Library,
    options: RCreateOptions,
) -> quince_core::Result<String> {
    if options.list_guid.trim().is_empty() || options.title.trim().is_empty() {
        return Err(reminders_input("List id and title are required."));
    }
    let parent_guid = options
        .parent_guid
        .map(|p| p.trim().to_string())
        .filter(|p| !p.is_empty());
    if let Some(ref parent) = parent_guid {
        let found = l.reminder(parent)?.ok_or_else(|| {
            reminders_input("The parent reminder does not exist in the local library.")
        })?;
        if found.list_guid != options.list_guid {
            return Err(reminders_input(
                "A subtask must be created in the same list as its parent reminder.",
            ));
        }
    }
    let notes = options
        .notes
        .map(|n| n.trim().to_string())
        .filter(|n| !n.is_empty());
    let priority = options.priority.filter(|&p| p != 0);
    let due_at = if options.all_day {
        options
            .due_at
            .map(|at| day_at_apple(at, &jiff::tz::TimeZone::system()))
    } else {
        options.due_at
    };
    let create = shared::Create {
        list_guid: options.list_guid,
        title: options.title,
        notes: notes.clone(),
        priority,
        due_at,
        all_day: due_at.map(|_| options.all_day),
        flagged: options.flagged.then_some(true),
    };
    l.atomically(|l| {
        let guid = shared::record_reminder_create(l, &create)?;
        if parent_guid.is_some() {
            let created = Account::stored(l, &guid)?;
            let follow = ReminderEdit {
                parent_guid: parent_guid.clone().map(Some),
                ..Default::default()
            };
            shared::record_reminder_edit(l, &created, &follow)?;
        }
        Ok(guid)
    })
}

#[uniffi::export]
impl Account {
    /// Sidebar list groups (folders of reminder lists), in Apple's order.
    pub fn reminder_groups(&self) -> Result<Vec<RGroup>, EngineError> {
        self.with_library(|l| Ok(l.reminder_groups()?.into_iter().map(map_group).collect()))
    }

    /// Sections inside a reminder list.
    pub fn reminder_sections(&self, list_guid: String) -> Result<Vec<RSection>, EngineError> {
        self.with_library(|l| {
            Ok(l.reminder_sections(&list_guid)?
                .into_iter()
                .map(map_section)
                .collect())
        })
    }

    /// Full-text search across all reminders in the local library.
    pub fn reminders_search(&self, query: String) -> Result<Vec<RItem>, EngineError> {
        self.with_library(|l| Ok(l.search_reminders(&query)?.into_iter().map(item).collect()))
    }

    /// Repeating reminders whose next tick ends their series (End Repeat On Date).
    pub fn reminders_ending(&self) -> Result<Vec<String>, EngineError> {
        let at = now();
        self.with_library(|l| {
            let mut out = Vec::new();
            for (guid, end) in l.reminder_repeat_ends()? {
                if let Some(r) = l.reminder(&guid)? {
                    let days = l.reminder_repeat_days(&guid)?;
                    if r.tick_ends_series_on(Some(end), &days, at) {
                        out.push(guid);
                    }
                }
            }
            Ok(out)
        })
    }

    /// One reminder's tags, link, early alerts, and image attachment IDs.
    pub fn reminder_detail(&self, guid: String) -> Result<RDetail, EngineError> {
        self.with_library(|l| Ok(map_detail(l.reminder_detail(&guid)?)))
    }

    /// Detailed repeat rule, time zone, location trigger, messaging person, and Urgent alarm state.
    pub fn reminder_more(&self, guid: String, fetch_urgent: bool) -> Result<RMore, EngineError> {
        let (mut found, urgent_unread) = self.with_library(|l| {
            let reminder = l.reminder(&guid)?;
            let raw = l.reminder_raw(&guid)?;
            let parts = l.reminder_parts(&guid)?;
            let mut info = more::more_from(
                &guid,
                raw.as_deref(),
                reminder.as_ref().and_then(|r| r.timezone.as_deref()),
                &parts,
            );
            if let Some(person) = info.messaging.as_mut() {
                person.name = l.contact_name_for(&person.handles)?;
            }
            info.urgent = more::urgent_known(raw.as_deref());
            let unread = info.urgent.is_none() && raw.is_some();
            Ok((info, unread))
        })?;
        if fetch_urgent && urgent_unread {
            if let Ok((http, root, params)) = self.reminders_context() {
                found.urgent = runtime()
                    .block_on(more::urgent_cloudkit(&http, &root, params, &guid))
                    .ok()
                    .flatten();
            }
        }
        Ok(RMore {
            guid: found.guid,
            repeat: found.repeat.map(map_repeat_rule),
            time_zone: found.time_zone,
            urgent: found.urgent,
            location: found.location.map(map_place_alarm),
            messaging: found.messaging.map(map_messaging_person),
        })
    }

    /// Fast local-only row metadata chips (repeat weekdays, cached Urgent, place, messaging, URL).
    pub fn reminder_marks(&self, guids: Vec<String>) -> Result<Vec<RMarks>, EngineError> {
        self.with_library(|l| {
            let mut out = Vec::new();
            for guid in guids.iter().take(2_000) {
                let raw = l.reminder_raw(guid)?;
                let parts = l.reminder_parts(guid)?;
                let found = more::more_from(guid, raw.as_deref(), None, &parts);
                let messaging = match found.messaging {
                    Some(person) => l
                        .contact_name_for(&person.handles)?
                        .or_else(|| person.handles.first().cloned()),
                    None => None,
                };
                let url = l.reminder_detail(guid)?.url;
                let urgent = more::urgent_known(raw.as_deref()).unwrap_or(false);
                let days_of_week = found.repeat.map(|r| r.days_of_week).unwrap_or_default();
                if urgent
                    || !days_of_week.is_empty()
                    || found.location.is_some()
                    || messaging.is_some()
                    || url.is_some()
                {
                    out.push(RMarks {
                        guid: guid.clone(),
                        days_of_week,
                        urgent,
                        location: found.location.map(map_place_alarm),
                        messaging,
                        url,
                    });
                }
            }
            Ok(out)
        })
    }

    /// Every tag on the account with open reminder counts.
    pub fn reminder_tags(&self) -> Result<Vec<RTagCount>, EngineError> {
        self.with_library(|l| Ok(l.reminder_tags()?.into_iter().map(map_tag_count).collect()))
    }

    /// Open reminders carrying a specific tag.
    pub fn reminders_tagged(&self, name: String) -> Result<Vec<RItem>, EngineError> {
        self.with_library(|l| Ok(l.reminders_tagged(&name)?.into_iter().map(item).collect()))
    }

    /// Tags per open reminder and item counts for custom smart lists in a single read.
    pub fn reminder_extras(&self) -> Result<RExtras, EngineError> {
        let at = now();
        self.with_library(|l| {
            let extras = l.reminder_extras(at)?;
            let mut tags_by_reminder: Vec<RTagEntry> = extras
                .tags_by_reminder
                .into_iter()
                .map(|(reminder_guid, tags)| RTagEntry { reminder_guid, tags })
                .collect();
            tags_by_reminder.sort_by(|a, b| a.reminder_guid.cmp(&b.reminder_guid));
            let mut custom_counts: Vec<RCustomCount> = extras
                .custom_counts
                .into_iter()
                .map(|(list_guid, n)| RCustomCount {
                    list_guid,
                    count: count(n),
                })
                .collect();
            custom_counts.sort_by(|a, b| a.list_guid.cmp(&b.list_guid));
            Ok(RExtras {
                tags_by_reminder,
                custom_counts,
            })
        })
    }

    /// Built-in and custom smart lists stored on the account.
    pub fn reminder_smart_lists(&self) -> Result<Vec<RSmartList>, EngineError> {
        self.with_library(|l| {
            Ok(l.reminder_smart_lists()?
                .into_iter()
                .map(map_smart_list)
                .collect())
        })
    }

    /// Reminders matching a custom smart list, plus any unrecognised filter clauses.
    pub fn reminders_in_smart_list(&self, guid: String) -> Result<RSmartListContents, EngineError> {
        let at = now();
        self.with_library(|l| {
            let contents = l.reminders_in_smart_list(&guid, at)?;
            Ok(RSmartListContents {
                reminders: contents.reminders.into_iter().map(item).collect(),
                unknown: contents.unknown,
            })
        })
    }

    /// Download a reminder image attachment from iCloud to a local destination path.
    pub fn reminder_download_attachment(
        &self,
        attachment_id: String,
        destination: String,
    ) -> Result<bool, EngineError> {
        let (http, root, params) = self.reminders_context()?;
        let bytes = runtime()
            .block_on(more::attachment_file(&http, &root, params, &attachment_id))
            .map_err(failed)?;
        let Some(bytes) = bytes else {
            return Ok(false);
        };
        let path = std::path::Path::new(&destination);
        if let Some(parent) = path.parent() {
            if !parent.as_os_str().is_empty() {
                std::fs::create_dir_all(parent).map_err(failed)?;
            }
        }
        std::fs::write(path, bytes).map_err(failed)?;
        Ok(true)
    }

    /// Create a reminder with optional flag, priority, notes, and parent subtask atomically.
    pub fn reminder_create_with_options(
        &self,
        options: RCreateOptions,
    ) -> Result<String, EngineError> {
        self.with_library(|l| create_reminder_with_options_in_library(l, options))
    }

    /// Set or clear a reminder's repeat rule (frequency, interval, optional end date & weekdays) in iCloud.
    pub fn reminder_set_repeat(
        &self,
        guid: String,
        frequency: Option<i64>,
        interval: Option<i64>,
        end_at: Option<i64>,
        days_of_week: Vec<i64>,
    ) -> Result<(), EngineError> {
        let (repeat, end_at, days) =
            parse_repeat_request(frequency, interval, end_at, &days_of_week).map_err(failed)?;
        let reminder = self.with_library(|l| Self::stored(l, &guid))?;
        let (http, root, params) = self.reminders_context()?;
        runtime()
            .block_on(quince_icloud::reminders::set_repeat_until_cloudkit(
                &http,
                &root,
                params,
                &reminder,
                repeat,
                end_at,
                &days,
            ))
            .map_err(failed)?;
        self.reminders_reread()
    }

    /// Move a reminder before another reminder (or to the end when `before` is None) in manual order.
    pub fn reminder_reorder(
        &self,
        list_guid: String,
        guid: String,
        before: Option<String>,
    ) -> Result<(), EngineError> {
        let (http, root, params) = self.reminders_context()?;
        runtime()
            .block_on(quince_icloud::reminders::reorder_cloudkit(
                &http,
                &root,
                params,
                &list_guid,
                &guid,
                before.as_deref(),
            ))
            .map_err(failed)?;
        self.reminders_reread()
    }

    /// Add a hashtag to a reminder in iCloud and refresh the local library.
    pub fn reminder_tag_add(&self, guid: String, name: String) -> Result<(), EngineError> {
        let (http, root, params) = self.reminders_context()?;
        runtime()
            .block_on(details::add_tag_cloudkit(&http, &root, params, &guid, &name))
            .map_err(failed)?;
        self.reminders_reread()
    }

    /// Remove a hashtag from a reminder in iCloud and refresh the local library.
    pub fn reminder_tag_remove(&self, guid: String, name: String) -> Result<(), EngineError> {
        let (http, root, params) = self.reminders_context()?;
        runtime()
            .block_on(details::remove_tag_cloudkit(&http, &root, params, &guid, &name))
            .map_err(failed)?;
        self.reminders_reread()
    }

    /// Set or clear a reminder's URL link in iCloud and refresh the local library.
    pub fn reminder_url_set(&self, guid: String, url: Option<String>) -> Result<(), EngineError> {
        let (http, root, params) = self.reminders_context()?;
        let cleaned = url
            .map(|u| u.trim().to_string())
            .filter(|u| !u.is_empty());
        runtime()
            .block_on(details::set_url_cloudkit(
                &http,
                &root,
                params,
                &guid,
                cleaned.as_deref(),
            ))
            .map_err(failed)?;
        self.reminders_reread()
    }

    /// Set or clear a reminder's early alert (unit: 0 min, 1 hr, 2 days, 3 weeks, 4 months).
    pub fn reminder_early_alert_set(
        &self,
        guid: String,
        count: Option<i64>,
        unit: Option<i64>,
    ) -> Result<(), EngineError> {
        let account = self.with_library(|l| l.early_alert_account())?;
        let (http, root, params) = self.reminders_context()?;
        let alert = count.map(|c| (c, unit.unwrap_or(0)));
        runtime()
            .block_on(details::set_early_alert_cloudkit(
                &http,
                &root,
                params,
                &guid,
                alert,
                account.as_deref(),
            ))
            .map_err(failed)?;
        self.reminders_reread()
    }

    /// Create a section inside a reminder list in iCloud and store it locally.
    pub fn reminder_section_create(
        &self,
        list_guid: String,
        title: String,
    ) -> Result<RSection, EngineError> {
        let (http, root, params) = self.reminders_context()?;
        let made = runtime()
            .block_on(details::create_section_cloudkit(
                &http, &root, params, &list_guid, &title,
            ))
            .map_err(failed)?;
        let _ = self.with_library(|l| l.put_reminder_section_local(&made));
        let _ = self.reminders_reread();
        Ok(map_section(made))
    }

    /// Rename a section in iCloud and refresh the local library.
    pub fn reminder_section_rename(&self, guid: String, title: String) -> Result<(), EngineError> {
        let (http, root, params) = self.reminders_context()?;
        runtime()
            .block_on(details::rename_section_cloudkit(
                &http, &root, params, &guid, &title,
            ))
            .map_err(failed)?;
        self.reminders_reread()
    }

    /// Move a reminder into a section of its list (or out of all sections when `section` is None).
    pub fn reminder_section_move(
        &self,
        list_guid: String,
        guid: String,
        section: Option<String>,
    ) -> Result<(), EngineError> {
        let cleaned = section
            .map(|s| s.trim().to_string())
            .filter(|s| !s.is_empty());
        self.with_library(|l| l.set_reminder_section(&guid, cleaned.as_deref()))?;
        let (http, root, params) = self.reminders_context()?;
        let result = runtime().block_on(details::move_to_section_cloudkit(
            &http,
            &root,
            params,
            &list_guid,
            &guid,
            cleaned.as_deref(),
        ));
        let _ = self.reminders_reread();
        result.map_err(failed)
    }

    /// Delete a section in iCloud (together with its reminders and subtasks) and update the local library.
    pub fn reminder_section_delete(
        &self,
        list_guid: String,
        guid: String,
    ) -> Result<(), EngineError> {
        let known = self.with_library(|l| l.reminder_guids_in_section(&guid))?;
        let (http, root, params) = self.reminders_context()?;
        runtime()
            .block_on(details::delete_section_cloudkit(
                &http, &root, params, &list_guid, &guid, &known,
            ))
            .map_err(failed)?;
        self.with_library(|l| l.forget_reminder_section(&guid))?;
        let _ = self.reminders_reread();
        Ok(())
    }

    /// Reorder sections in a reminder list in iCloud and update local section positions.
    pub fn reminder_sections_reorder(
        &self,
        list_guid: String,
        ordered_section_guids: Vec<String>,
    ) -> Result<(), EngineError> {
        let (http, root, params) = self.reminders_context()?;
        runtime()
            .block_on(details::order_sections_cloudkit(
                &http,
                &root,
                params,
                &list_guid,
                &ordered_section_guids,
            ))
            .map_err(failed)?;
        self.with_library(|l| l.set_section_order(&list_guid, &ordered_section_guids))?;
        let _ = self.reminders_reread();
        Ok(())
    }

    /// Upload queued local Reminders changes to iCloud without running a full cloud pull.
    pub fn reminders_drain_outbox(&self) -> Result<RSync, EngineError> {
        let apple = self.apple("reminders")?;
        let lock = self.library_of(&apple)?;
        runtime().block_on(async {
            let waits = apple.waiting.contains(&shared::REMINDERS);
            let report = match apple.cloudkit.as_deref() {
                Some(root) if !waits => {
                    quince_sync::queue::drain_as(
                        &lock,
                        shared::REMINDERS,
                        &PASS,
                        &apple.account,
                        |p| shared::send(&lock, &apple.http, root, apple.params.clone(), p),
                    )
                    .await
                }
                _ => quince_sync::queue::Report {
                    outcome: quince_sync::queue::Outcome::Later,
                    sent: false,
                    refused: Vec::new(),
                },
            };
            let l = lock.lock().await;
            let lists = l
                .reminder_lists()
                .map_err(failed)?
                .into_iter()
                .filter(|x| x.enabled)
                .count();
            let open = l.reminder_counts(end_of_today()).map_err(failed)?.all;
            let waiting = l.outbox_pending(shared::REMINDERS).map_err(failed)?.len();
            Ok(RSync {
                lists: count(lists),
                reminders: count(open),
                waiting: count(waiting),
                refused: report.refused.into_iter().map(|(_, why)| why).collect(),
                paused: waits,
            })
        })
    }

    /// Pull incremental Reminders changes from iCloud and replay any pending local edits on top.
    pub fn reminders_pull_only(&self) -> Result<RSync, EngineError> {
        let apple = self.apple("reminders")?;
        let lock = self.library_of(&apple)?;
        runtime().block_on(async {
            let pass = self
                .pass(quince_sync::pass::REMINDERS, &apple, &lock, &PASS)
                .await;
            let paused =
                crate::pass::settled(&pass, "Apple hasn't offered Reminders for this account.")?;
            let l = lock.lock().await;
            let lists = l
                .reminder_lists()
                .map_err(failed)?
                .into_iter()
                .filter(|x| x.enabled)
                .count();
            let open = l.reminder_counts(end_of_today()).map_err(failed)?.all;
            let waiting = l.outbox_pending(shared::REMINDERS).map_err(failed)?.len();
            Ok(RSync {
                lists: count(lists),
                reminders: count(open),
                waiting: count(waiting),
                refused: Vec::new(),
                paused,
            })
        })
    }

    /// Persist a reminder list's Sort By order locally and queue write-back to iCloud.
    pub fn reminder_list_set_sorting(
        &self,
        list_guid: String,
        sorting: String,
    ) -> Result<(), EngineError> {
        let cleaned = sorting.trim();
        if !is_list_sorting(cleaned) {
            return Err(failed(format!(
                "\"{cleaned}\" is not a supported iCloud Reminders sort order."
            )));
        }
        self.with_library(|l| shared::record_list_sort(l, &list_guid, cleaned))
    }

    /// Count completed reminders in a list (uncapped), optionally completed before `before` (Unix seconds).
    pub fn reminder_count_completed(
        &self,
        list_guid: String,
        before: Option<i64>,
    ) -> Result<u32, EngineError> {
        self.with_library(|l| Ok(count(l.completed_in(&list_guid, before)?.len())))
    }

    /// Atomically clear completed reminders in a list (uncapped) and queue deletions for iCloud.
    pub fn reminder_clear_completed(
        &self,
        list_guid: String,
        before: Option<i64>,
    ) -> Result<u32, EngineError> {
        self.with_library(|l| Ok(count(shared::record_clear_completed(l, &list_guid, before)?)))
    }

    /// Queue deletion of a reminder (and its subtasks) and return a JSON undo token for restore.
    pub fn reminder_delete_with_undo(&self, guid: String) -> Result<String, EngineError> {
        let deleted = self.with_library(|l| {
            let stored = Self::stored(l, &guid)?;
            shared::record_reminder_delete_kept(l, &stored)
        })?;
        serde_json::to_string(&deleted).map_err(failed)
    }

    /// Restore a previously deleted reminder (and its subtasks) using the token returned by `reminder_delete_with_undo`.
    pub fn reminder_restore_deleted(&self, undo_token: String) -> Result<(), EngineError> {
        let deleted: shared::Delete = serde_json::from_str(&undo_token)
            .map_err(|_| failed("Invalid reminder undo token."))?;
        self.with_library(|l| shared::record_reminder_restore(l, &deleted))
    }

    /// Local alarms due at or before `at` (Unix seconds), including repeating, early, snoozed, and all-day 9:00 AM alerts.
    pub fn reminder_due_alarms(&self, at: i64) -> Result<Vec<RDueAlarm>, EngineError> {
        self.with_library(|l| Ok(l.due_alarms(at)?.into_iter().map(map_due_alarm).collect()))
    }

    /// Next alarm fire timestamp strictly after `at` (Unix seconds), for single-timer wake scheduling.
    pub fn reminder_next_alarm_after(&self, at: i64) -> Result<Option<i64>, EngineError> {
        self.with_library(|l| l.next_alarm_after(at))
    }

    /// Record that an alarm has fired so it will not ring again for the same fire moment.
    pub fn reminder_mark_alarm_fired(
        &self,
        key: String,
        fires_at: i64,
        at: i64,
    ) -> Result<(), EngineError> {
        self.with_library(|l| l.mark_alarm_fired(&key, fires_at, at))
    }

    /// Snooze a reminder locally until `until` (Unix seconds).
    pub fn reminder_snooze(&self, guid: String, until: i64) -> Result<(), EngineError> {
        self.with_library(|l| l.snooze_reminder(&guid, until))
    }
}

#[cfg(test)]
mod windows_reminders_tests {
    use super::*;
    use quince_core::reminders::ReminderList;
    use quince_core::Library;

    fn sample_library() -> Library {
        let mut lib = Library::in_memory().unwrap();
        lib.put_reminder_lists(&[
            ReminderList {
                guid: "List/A".into(),
                title: "Work".into(),
                enabled: true,
                emblem: Some("briefcase".into()),
                pinned: true,
                pinned_at: Some(1_700_000_000_000),
                sorting: Some("manual".into()),
                ..Default::default()
            },
            ReminderList {
                guid: "List/B".into(),
                title: "Personal".into(),
                enabled: true,
                ..Default::default()
            },
        ])
        .unwrap();
        lib
    }

    #[test]
    fn create_with_options_records_subtask_priority_notes_and_flag_atomically() {
        let mut lib = sample_library();
        let parent_id = create_reminder_with_options_in_library(
            &mut lib,
            RCreateOptions {
                list_guid: "List/A".into(),
                title: "Parent".into(),
                due_at: None,
                all_day: false,
                flagged: true,
                priority: Some(1),
                notes: Some("Parent note".into()),
                parent_guid: None,
            },
        )
        .unwrap();

        let child_id = create_reminder_with_options_in_library(
            &mut lib,
            RCreateOptions {
                list_guid: "List/A".into(),
                title: "Child".into(),
                due_at: Some(1_700_000_000),
                all_day: true,
                flagged: false,
                priority: Some(5),
                notes: Some("Subtask detail".into()),
                parent_guid: Some(parent_id.clone()),
            },
        )
        .unwrap();

        let child = lib.reminder(&child_id).unwrap().unwrap();
        assert_eq!(child.parent_guid.as_deref(), Some(parent_id.as_str()));
        assert_eq!(child.priority, 5);
        assert_eq!(child.notes.as_deref(), Some("Subtask detail"));
        assert_eq!(
            child.due_at,
            Some(day_at_apple(1_700_000_000, &jiff::tz::TimeZone::system()))
        );
        assert!(child.all_day);
        assert_eq!(lib.subtasks_of(&parent_id).unwrap().len(), 1);
    }

    #[test]
    fn create_with_options_rejects_parent_in_different_list() {
        let mut lib = sample_library();
        let parent_id = create_reminder_with_options_in_library(
            &mut lib,
            RCreateOptions {
                list_guid: "List/A".into(),
                title: "Parent".into(),
                due_at: None,
                all_day: false,
                flagged: false,
                priority: None,
                notes: None,
                parent_guid: None,
            },
        )
        .unwrap();

        let err = create_reminder_with_options_in_library(
            &mut lib,
            RCreateOptions {
                list_guid: "List/B".into(),
                title: "Wrong list child".into(),
                due_at: None,
                all_day: false,
                flagged: false,
                priority: None,
                notes: None,
                parent_guid: Some(parent_id),
            },
        )
        .unwrap_err();
        assert!(err.to_string().contains("same list"));
    }

    #[test]
    fn parse_repeat_request_validates_bounds_and_clears_days_for_non_weekly() {
        assert_eq!(parse_repeat_request(None, Some(2), Some(100), &[2, 3]).unwrap(), (None, None, vec![]));
        let (rule, end, days) = parse_repeat_request(Some(1), Some(2), Some(9_999), &[2, 3, 4, 5, 6]).unwrap();
        assert_eq!(rule, Some(Repeat { frequency: 1, interval: 2 }));
        assert_eq!(end, Some(9_999));
        assert_eq!(days, vec![2, 3, 4, 5, 6]);

        let (_, _, non_weekly_days) = parse_repeat_request(Some(0), Some(1), None, &[2, 3]).unwrap();
        assert!(non_weekly_days.is_empty());

        assert!(parse_repeat_request(Some(9), Some(1), None, &[]).is_err());
        assert!(parse_repeat_request(Some(1), Some(0), None, &[]).is_err());
        assert!(parse_repeat_request(Some(1), Some(1), None, &[0]).is_err());
    }

    #[test]
    fn edit_parent_guid_indents_and_outdents_subtask() {
        let mut lib = sample_library();
        let parent_id = shared::record_reminder_create(
            &mut lib,
            &shared::Create {
                list_guid: "List/A".into(),
                title: "Parent".into(),
                notes: None,
                priority: None,
                due_at: None,
                all_day: None,
                flagged: None,
            },
        )
        .unwrap();
        let item_id = shared::record_reminder_create(
            &mut lib,
            &shared::Create {
                list_guid: "List/A".into(),
                title: "Item".into(),
                notes: None,
                priority: None,
                due_at: None,
                all_day: None,
                flagged: None,
            },
        )
        .unwrap();

        let stored = lib.reminder(&item_id).unwrap().unwrap();
        shared::record_reminder_edit(
            &mut lib,
            &stored,
            &ReminderEdit {
                parent_guid: Some(Some(parent_id.clone())),
                ..Default::default()
            },
        )
        .unwrap();
        assert_eq!(
            lib.reminder(&item_id).unwrap().unwrap().parent_guid.as_deref(),
            Some(parent_id.as_str())
        );

        let stored = lib.reminder(&item_id).unwrap().unwrap();
        shared::record_reminder_edit(
            &mut lib,
            &stored,
            &ReminderEdit {
                parent_guid: Some(None),
                ..Default::default()
            },
        )
        .unwrap();
        assert_eq!(lib.reminder(&item_id).unwrap().unwrap().parent_guid, None);
    }

    #[test]
    fn list_sort_clear_completed_delete_undo_and_alarms_work_offline() {
        let mut lib = sample_library();
        shared::record_list_sort(&mut lib, "List/A", "displayDate_asc").unwrap();
        let list_a = lib
            .reminder_lists()
            .unwrap()
            .into_iter()
            .find(|l| l.guid == "List/A")
            .unwrap();
        assert_eq!(list_a.sorting.as_deref(), Some("displayDate_asc"));
        assert!(is_list_sorting("displayDate_asc"));
        assert!(!is_list_sorting("dueDate_asc"));

        let r1 = create_reminder_with_options_in_library(
            &mut lib,
            RCreateOptions {
                list_guid: "List/A".into(),
                title: "Call dentist".into(),
                due_at: Some(2_000_000),
                all_day: false,
                flagged: false,
                priority: None,
                notes: None,
                parent_guid: None,
            },
        )
        .unwrap();
        let stored_r1 = lib.reminder(&r1).unwrap().unwrap();
        let deleted = shared::record_reminder_delete_kept(&mut lib, &stored_r1).unwrap();
        assert!(lib.reminder(&r1).unwrap().is_none());
        let token = serde_json::to_string(&deleted).unwrap();
        let parsed: shared::Delete = serde_json::from_str(&token).unwrap();
        shared::record_reminder_restore(&mut lib, &parsed).unwrap();
        assert!(lib.reminder(&r1).unwrap().is_some());

        lib.set_reminder_completed(&r1, Some(1_000)).unwrap();
        assert_eq!(lib.completed_in("List/A", None).unwrap().len(), 1);
        let cleared = shared::record_clear_completed(&mut lib, "List/A", None).unwrap();
        assert_eq!(cleared, 1);
        assert!(lib.completed_in("List/A", None).unwrap().is_empty());

        let r2 = create_reminder_with_options_in_library(
            &mut lib,
            RCreateOptions {
                list_guid: "List/A".into(),
                title: "Take medicine".into(),
                due_at: Some(5_000),
                all_day: false,
                flagged: false,
                priority: None,
                notes: None,
                parent_guid: None,
            },
        )
        .unwrap();
        lib.snooze_reminder(&r2, 5_600).unwrap();
        assert_eq!(lib.next_alarm_after(5_000).unwrap(), Some(5_600));
        let due = lib.due_alarms(5_600).unwrap();
        assert_eq!(due.len(), 1);
        assert_eq!(due[0].reminder_guid, r2);
        lib.mark_alarm_fired(&due[0].key, due[0].fires_at, 5_600)
            .unwrap();
        assert!(lib.due_alarms(5_600).unwrap().is_empty());
    }
}
