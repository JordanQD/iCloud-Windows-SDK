#if SKYKEEP_REMINDERS_EXTENDED
using uniffi.quince_mobile;

namespace Skykeep.Sdk;

public sealed record ReminderGroup(string Id, string Title, long SortOrder);
public sealed record ReminderSection(string Id, string ListId, string Title, long? CreatedAtUnixSeconds);
public sealed record ReminderEarlyAlert(string Id, long Count, long Unit);
public sealed record ReminderDetail(string Id, IReadOnlyList<string> Tags, string? Url,
    IReadOnlyList<ReminderEarlyAlert> EarlyAlerts, uint OtherAttachments, IReadOnlyList<string> Images);
public sealed record ReminderTagCount(string Name, uint Open);
public sealed record ReminderSmartList(string Id, string Kind, string? Title, string? Colour,
    string? Emblem, bool Pinned, string? Sorting);
public sealed record ReminderSmartListContents(IReadOnlyList<ReminderItem> Reminders,
    IReadOnlyList<string> UnknownFilters);
public sealed record ReminderExtras(IReadOnlyDictionary<string, IReadOnlyList<string>> TagsByReminder,
    IReadOnlyDictionary<string, uint> CustomSmartListCounts);
public sealed record ReminderRepeatRule(long Frequency, long Interval, long? EndAtUnixSeconds,
    long OccurrenceCount, IReadOnlyList<long> DaysOfWeek, IReadOnlyList<string> OtherFields);
public sealed record ReminderPlaceAlarm(string? Title, string? Proximity, string Kind);
public sealed record ReminderMessagingPerson(string? Name, IReadOnlyList<string> Handles);
public sealed record ReminderMore(string Id, ReminderRepeatRule? Repeat, string? TimeZone, bool? Urgent,
    ReminderPlaceAlarm? Location, ReminderMessagingPerson? Messaging);
public sealed record ReminderMarks(string Id, IReadOnlyList<long> DaysOfWeek, bool Urgent,
    ReminderPlaceAlarm? Location, string? Messaging, string? Url);
public sealed record ReminderCreateOptions(string ListId, string Title, long? DueUnixSeconds = null,
    bool AllDay = false, bool Flagged = false, long? Priority = null, string? Notes = null,
    string? ParentId = null);
public sealed record ReminderDueAlarm(string Key, string ReminderId, string ListId, string Title,
    string? Notes, string? ListTitle, long FiresAtUnixSeconds);

public sealed partial class RemindersService
{
    public Task<IReadOnlyList<ReminderGroup>> GetGroupsAsync() => client.ReadAsync<IReadOnlyList<ReminderGroup>>(
        account => Array.AsReadOnly(Array.ConvertAll(account.ReminderGroups(),
            group => new ReminderGroup(group.Guid, group.Title, group.SortOrder))));

    public Task<IReadOnlyList<ReminderSection>> GetSectionsAsync(string listId)
    {
        ArgumentException.ThrowIfNullOrWhiteSpace(listId);
        return client.ReadAsync<IReadOnlyList<ReminderSection>>(account =>
            Array.AsReadOnly(Array.ConvertAll(account.ReminderSections(listId), MapSection)));
    }

    public Task<IReadOnlyList<ReminderItem>> SearchAsync(string query)
    {
        ArgumentNullException.ThrowIfNull(query);
        return client.ReadAsync<IReadOnlyList<ReminderItem>>(account =>
            Array.AsReadOnly(Array.ConvertAll(account.RemindersSearch(query), MapItem)));
    }

    /// <summary>Returns IDs of repeating reminders whose next tick ends their series.</summary>
    public Task<IReadOnlyList<string>> GetEndingRepeatingIdsAsync() => client.ReadAsync<IReadOnlyList<string>>(
        account => Array.AsReadOnly(account.RemindersEnding()));

    public Task<ReminderDetail> GetDetailAsync(string id)
    {
        ArgumentException.ThrowIfNullOrWhiteSpace(id);
        return client.ReadAsync(account =>
        {
            var detail = account.ReminderDetail(id);
            return new ReminderDetail(
                detail.Guid,
                Array.AsReadOnly(detail.Tags),
                detail.Url,
                Array.AsReadOnly(Array.ConvertAll(detail.EarlyAlerts,
                    alert => new ReminderEarlyAlert(alert.Id, alert.Count, alert.Unit))),
                detail.OtherAttachments,
                Array.AsReadOnly(detail.Images));
        });
    }

    public Task<ReminderMore> GetMoreAsync(string id, bool fetchUrgent = false)
    {
        ArgumentException.ThrowIfNullOrWhiteSpace(id);
        return client.ReadAsync(account =>
        {
            var more = account.ReminderMore(id, fetchUrgent);
            return new ReminderMore(
                more.Guid,
                more.Repeat is { } rule ? new ReminderRepeatRule(
                    rule.Frequency, rule.Interval, rule.EndAt, rule.OccurrenceCount,
                    Array.AsReadOnly(rule.DaysOfWeek), Array.AsReadOnly(rule.Other)) : null,
                more.TimeZone,
                more.Urgent,
                more.Location is { } place ? new ReminderPlaceAlarm(place.Title, place.Proximity, place.Kind) : null,
                more.Messaging is { } person ? new ReminderMessagingPerson(person.Name, Array.AsReadOnly(person.Handles)) : null);
        });
    }

    public Task<IReadOnlyList<ReminderMarks>> GetMarksAsync(IReadOnlyList<string> ids)
    {
        ArgumentNullException.ThrowIfNull(ids);
        var list = ids.ToArray();
        return client.ReadAsync<IReadOnlyList<ReminderMarks>>(account => Array.AsReadOnly(Array.ConvertAll(
            account.ReminderMarks(list),
            mark => new ReminderMarks(
                mark.Guid,
                Array.AsReadOnly(mark.DaysOfWeek),
                mark.Urgent,
                mark.Location is { } place ? new ReminderPlaceAlarm(place.Title, place.Proximity, place.Kind) : null,
                mark.Messaging,
                mark.Url))));
    }

    public Task<IReadOnlyList<ReminderTagCount>> GetTagsAsync() => client.ReadAsync<IReadOnlyList<ReminderTagCount>>(
        account => Array.AsReadOnly(Array.ConvertAll(account.ReminderTags(),
            tag => new ReminderTagCount(tag.Name, tag.Open))));

    public Task<IReadOnlyList<ReminderItem>> GetRemindersByTagAsync(string tagName)
    {
        ArgumentException.ThrowIfNullOrWhiteSpace(tagName);
        return client.ReadAsync<IReadOnlyList<ReminderItem>>(account =>
            Array.AsReadOnly(Array.ConvertAll(account.RemindersTagged(tagName), MapItem)));
    }

    public Task<ReminderExtras> GetExtrasAsync() => client.ReadAsync(account =>
    {
        var extras = account.ReminderExtras();
        var tags = extras.TagsByReminder.ToDictionary(
            entry => entry.ReminderGuid,
            entry => (IReadOnlyList<string>)Array.AsReadOnly(entry.Tags),
            StringComparer.Ordinal);
        var counts = extras.CustomCounts.ToDictionary(
            entry => entry.ListGuid,
            entry => entry.Count,
            StringComparer.Ordinal);
        return new ReminderExtras(tags, counts);
    });

    public Task<IReadOnlyList<ReminderSmartList>> GetSmartListsAsync() => client.ReadAsync<IReadOnlyList<ReminderSmartList>>(
        account => Array.AsReadOnly(Array.ConvertAll(account.ReminderSmartLists(),
            smart => new ReminderSmartList(smart.Guid, smart.Kind, smart.Title, smart.Colour,
                smart.Emblem, smart.Pinned, smart.Sorting))));

    public Task<ReminderSmartListContents> GetSmartListRemindersAsync(string smartListId)
    {
        ArgumentException.ThrowIfNullOrWhiteSpace(smartListId);
        return client.ReadAsync(account =>
        {
            var contents = account.RemindersInSmartList(smartListId);
            return new ReminderSmartListContents(
                Array.AsReadOnly(Array.ConvertAll(contents.Reminders, MapItem)),
                Array.AsReadOnly(contents.Unknown));
        });
    }

    /// <summary>Downloads a reminder image attachment from iCloud to <paramref name="destinationPath"/>.</summary>
    public Task<bool> DownloadAttachmentAsync(string attachmentId, string destinationPath)
    {
        ArgumentException.ThrowIfNullOrWhiteSpace(attachmentId);
        ArgumentException.ThrowIfNullOrWhiteSpace(destinationPath);
        string fullPath = Path.GetFullPath(destinationPath);
        return client.ReadAsync(account => account.ReminderDownloadAttachment(attachmentId, fullPath));
    }

    /// <summary>Creates a reminder with optional flag, priority, notes, and parent subtask atomically.</summary>
    public Task<string> CreateReminderAsync(ReminderCreateOptions options)
    {
        ArgumentNullException.ThrowIfNull(options);
        ArgumentException.ThrowIfNullOrWhiteSpace(options.ListId);
        ArgumentException.ThrowIfNullOrWhiteSpace(options.Title);
        if (options.ParentId is not null)
            ArgumentException.ThrowIfNullOrWhiteSpace(options.ParentId);
        return client.WriteAsync(account => account.ReminderCreateWithOptions(new RCreateOptions(
            options.ListId, options.Title, options.DueUnixSeconds, options.AllDay, options.Flagged,
            options.Priority, options.Notes, options.ParentId)));
    }

    /// <summary>Sets or clears a reminder's repeat rule directly in iCloud and refreshes the local cache.</summary>
    public Task SetRepeatAsync(string id, long? frequency, long? interval = null,
        long? endAtUnixSeconds = null, IReadOnlyList<long>? daysOfWeek = null)
    {
        ArgumentException.ThrowIfNullOrWhiteSpace(id);
        long[] days = daysOfWeek is null ? [] : daysOfWeek.ToArray();
        return client.WriteAsync(account =>
            account.ReminderSetRepeat(id, frequency, interval, endAtUnixSeconds, days));
    }

    /// <summary>Moves a reminder before <paramref name="beforeReminderId"/> (or to the end when null) in manual order.</summary>
    public Task ReorderReminderAsync(string listId, string id, string? beforeReminderId = null)
    {
        ArgumentException.ThrowIfNullOrWhiteSpace(listId);
        ArgumentException.ThrowIfNullOrWhiteSpace(id);
        if (beforeReminderId is not null)
            ArgumentException.ThrowIfNullOrWhiteSpace(beforeReminderId);
        return client.WriteAsync(account => account.ReminderReorder(listId, id, beforeReminderId));
    }

    public Task AddTagAsync(string id, string tagName)
    {
        ArgumentException.ThrowIfNullOrWhiteSpace(id);
        ArgumentException.ThrowIfNullOrWhiteSpace(tagName);
        return client.WriteAsync(account => account.ReminderTagAdd(id, tagName));
    }

    public Task RemoveTagAsync(string id, string tagName)
    {
        ArgumentException.ThrowIfNullOrWhiteSpace(id);
        ArgumentException.ThrowIfNullOrWhiteSpace(tagName);
        return client.WriteAsync(account => account.ReminderTagRemove(id, tagName));
    }

    public Task SetUrlAsync(string id, string? url)
    {
        ArgumentException.ThrowIfNullOrWhiteSpace(id);
        return client.WriteAsync(account => account.ReminderUrlSet(id, url));
    }

    /// <summary>Sets or clears an early alert (unit: 0 min, 1 hr, 2 days, 3 weeks, 4 months).</summary>
    public Task SetEarlyAlertAsync(string id, long? count, long? unit = null)
    {
        ArgumentException.ThrowIfNullOrWhiteSpace(id);
        return client.WriteAsync(account => account.ReminderEarlyAlertSet(id, count, unit));
    }

    public Task<ReminderSection> CreateSectionAsync(string listId, string title)
    {
        ArgumentException.ThrowIfNullOrWhiteSpace(listId);
        ArgumentException.ThrowIfNullOrWhiteSpace(title);
        return client.WriteAsync(account => MapSection(account.ReminderSectionCreate(listId, title)));
    }

    public Task RenameSectionAsync(string sectionId, string title)
    {
        ArgumentException.ThrowIfNullOrWhiteSpace(sectionId);
        ArgumentException.ThrowIfNullOrWhiteSpace(title);
        return client.WriteAsync(account => account.ReminderSectionRename(sectionId, title));
    }

    public Task MoveToSectionAsync(string listId, string id, string? sectionId)
    {
        ArgumentException.ThrowIfNullOrWhiteSpace(listId);
        ArgumentException.ThrowIfNullOrWhiteSpace(id);
        if (sectionId is not null)
            ArgumentException.ThrowIfNullOrWhiteSpace(sectionId);
        return client.WriteAsync(account => account.ReminderSectionMove(listId, id, sectionId));
    }

    /// <summary>Deletes a section in iCloud (along with its reminders and subtasks) and refreshes the local cache.</summary>
    public Task DeleteSectionAsync(string listId, string sectionId)
    {
        ArgumentException.ThrowIfNullOrWhiteSpace(listId);
        ArgumentException.ThrowIfNullOrWhiteSpace(sectionId);
        return client.WriteAsync(account => account.ReminderSectionDelete(listId, sectionId));
    }

    /// <summary>Reorders sections in a list in iCloud and updates local section positions.</summary>
    public Task ReorderSectionsAsync(string listId, IReadOnlyList<string> orderedSectionIds)
    {
        ArgumentException.ThrowIfNullOrWhiteSpace(listId);
        ArgumentNullException.ThrowIfNull(orderedSectionIds);
        string[] ordered = orderedSectionIds.ToArray();
        return client.WriteAsync(account => account.ReminderSectionsReorder(listId, ordered));
    }

    /// <summary>Updates a list's Sort By order locally and queues write-back to iCloud.</summary>
    public Task SetListSortingAsync(string listId, string sorting)
    {
        ArgumentException.ThrowIfNullOrWhiteSpace(listId);
        ArgumentException.ThrowIfNullOrWhiteSpace(sorting);
        return client.WriteAsync(account => account.ReminderListSetSorting(listId, sorting));
    }

    /// <summary>Counts completed reminders in a list (uncapped), optionally completed before <paramref name="beforeUnixSeconds"/>.</summary>
    public Task<uint> CountCompletedAsync(string listId, long? beforeUnixSeconds = null)
    {
        ArgumentException.ThrowIfNullOrWhiteSpace(listId);
        return client.ReadAsync(account => account.ReminderCountCompleted(listId, beforeUnixSeconds));
    }

    /// <summary>Atomically clears completed reminders in a list (uncapped) and queues deletions for iCloud.</summary>
    public Task<uint> ClearCompletedAsync(string listId, long? beforeUnixSeconds = null)
    {
        ArgumentException.ThrowIfNullOrWhiteSpace(listId);
        return client.WriteAsync(account => account.ReminderClearCompleted(listId, beforeUnixSeconds));
    }

    /// <summary>Queues deletion of a reminder (and its subtasks) and returns an undo token for <see cref="RestoreDeletedReminderAsync"/>.</summary>
    public Task<string> DeleteReminderWithUndoAsync(string id)
    {
        ArgumentException.ThrowIfNullOrWhiteSpace(id);
        return client.WriteAsync(account => account.ReminderDeleteWithUndo(id));
    }

    /// <summary>Restores a previously deleted reminder (and its subtasks) using an undo token.</summary>
    public Task RestoreDeletedReminderAsync(string undoToken)
    {
        ArgumentException.ThrowIfNullOrWhiteSpace(undoToken);
        return client.WriteAsync(account => account.ReminderRestoreDeleted(undoToken));
    }

    /// <summary>Returns local alarms due at or before <paramref name="nowUnixSeconds"/>.</summary>
    public Task<IReadOnlyList<ReminderDueAlarm>> GetDueAlarmsAsync(long nowUnixSeconds) =>
        client.ReadAsync<IReadOnlyList<ReminderDueAlarm>>(account => Array.AsReadOnly(Array.ConvertAll(
            account.ReminderDueAlarms(nowUnixSeconds),
            alarm => new ReminderDueAlarm(alarm.Key, alarm.ReminderGuid, alarm.ListGuid, alarm.Title,
                alarm.Notes, alarm.ListTitle, alarm.FiresAt))));

    /// <summary>Returns the next local alarm fire timestamp strictly after <paramref name="nowUnixSeconds"/>.</summary>
    public Task<long?> GetNextAlarmAfterAsync(long nowUnixSeconds) =>
        client.ReadAsync(account => account.ReminderNextAlarmAfter(nowUnixSeconds));

    /// <summary>Records that an alarm has fired so it will not ring again for the same fire moment.</summary>
    public Task MarkAlarmFiredAsync(string key, long firesAtUnixSeconds, long nowUnixSeconds)
    {
        ArgumentException.ThrowIfNullOrWhiteSpace(key);
        return client.WriteAsync(account => account.ReminderMarkAlarmFired(key, firesAtUnixSeconds, nowUnixSeconds));
    }

    /// <summary>Snoozes a reminder locally until <paramref name="untilUnixSeconds"/>.</summary>
    public Task SnoozeReminderAsync(string id, long untilUnixSeconds)
    {
        ArgumentException.ThrowIfNullOrWhiteSpace(id);
        return client.WriteAsync(account => account.ReminderSnooze(id, untilUnixSeconds));
    }

    private static ReminderSection MapSection(RSection section) =>
        new(section.Guid, section.ListGuid, section.Title, section.CreatedAt);
}
#endif
