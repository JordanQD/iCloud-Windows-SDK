using uniffi.quince_mobile;

namespace Skykeep.Sdk;

public sealed partial class RemindersService
{
    private readonly ICloudClient client;

    internal RemindersService(ICloudClient client) => this.client = client;

    public SyncStatus SyncStatus => client.Sync.RemindersStatus;

    /// <summary>Waiting reminder edits as of the latest sync, when a report exists.</summary>
    public uint? WaitingAtLastSync => SyncStatus.Result?.Waiting;

    /// <summary>The SDK's current cross-service total, including refused changes.</summary>
    public Task<uint> GetUnsentChangesAsync() => client.ReadAsync(account => account.UnsentChanges());

    public Task<SyncResult> SyncAsync() => client.Sync.SyncRemindersAsync();

    public Task<SyncResult> SyncAsync(bool uploadPendingChanges) =>
        client.Sync.SyncRemindersAsync(uploadPendingChanges);

    public Task<IReadOnlyList<ReminderList>> GetListsAsync() => client.ReadAsync<IReadOnlyList<ReminderList>>(
        account => Array.AsReadOnly(Array.ConvertAll(account.ReminderLists(), MapList)));

    public Task<ReminderCounts> GetCountsAsync() => client.ReadAsync(account =>
    {
        var counts = account.ReminderCounts();
        return new ReminderCounts(counts.Today, counts.Scheduled, counts.Flagged, counts.All, counts.Completed);
    });

    public Task<IReadOnlyList<ReminderItem>> GetAllRemindersAsync() =>
        client.ReadAsync<IReadOnlyList<ReminderItem>>(account => Array.AsReadOnly(
            account.Reminders(new RView.All()).Concat(account.Reminders(new RView.CompletedOnly()))
                .Select(MapItem).ToArray()));

    public Task<IReadOnlyList<ReminderItem>> GetRemindersAsync(ReminderView view = ReminderView.All) =>
        GetByViewAsync(view switch
        {
            ReminderView.All => new RView.All(),
            ReminderView.Today => new RView.Today(),
            ReminderView.Scheduled => new RView.Scheduled(),
            ReminderView.Flagged => new RView.Flagged(),
            ReminderView.Completed => new RView.CompletedOnly(),
            _ => throw new ArgumentOutOfRangeException(nameof(view))
        });

    public Task<IReadOnlyList<ReminderItem>> GetListRemindersAsync(string listId, bool includeCompleted = false)
    {
        ArgumentException.ThrowIfNullOrWhiteSpace(listId);
        return GetByViewAsync(new RView.List(listId, includeCompleted));
    }

    /// <summary>Returns open reminders due between <paramref name="fromUnixSeconds"/> and <paramref name="toUnixSeconds"/>.</summary>
    public Task<IReadOnlyList<ReminderItem>> GetRemindersDueBetweenAsync(long fromUnixSeconds, long toUnixSeconds) =>
        client.ReadAsync<IReadOnlyList<ReminderItem>>(account =>
            Array.AsReadOnly(Array.ConvertAll(account.RemindersDueBetween(fromUnixSeconds, toUnixSeconds), MapItem)));

    public Task<ReminderItem?> FindReminderAsync(string id, string? listId = null)
    {
        ArgumentException.ThrowIfNullOrWhiteSpace(id);
        return client.ReadAsync(account =>
        {
            RItem? found = listId is not null
                ? Array.Find(account.Reminders(new RView.List(listId, true)), item => item.Guid == id)
                : Array.Find(account.Reminders(new RView.All()), item => item.Guid == id)
                    ?? Array.Find(account.Reminders(new RView.CompletedOnly()), item => item.Guid == id);
            return found is null ? null : MapItem(found);
        });
    }

    /// <summary>Creates a reminder locally and queues it for upload.</summary>
    public Task<string> CreateReminderAsync(string listId, string title, long? dueUnixSeconds = null, bool allDay = false)
    {
        ArgumentException.ThrowIfNullOrWhiteSpace(listId);
        ArgumentException.ThrowIfNullOrWhiteSpace(title);
        return client.ReadAsync(account => account.ReminderCreate(listId, title, dueUnixSeconds, allDay));
    }

    /// <summary>Queues changes to the provided fields. Unix seconds use the same representation as ReminderItem.</summary>
    public Task UpdateReminderAsync(string id, ReminderUpdate update)
    {
        ArgumentException.ThrowIfNullOrWhiteSpace(id);
        ArgumentNullException.ThrowIfNull(update);
        if (update.Title is not null)
            ArgumentException.ThrowIfNullOrWhiteSpace(update.Title);
        if (update.ListId is not null)
            ArgumentException.ThrowIfNullOrWhiteSpace(update.ListId);
        if (update.ParentId is not null)
            ArgumentException.ThrowIfNullOrWhiteSpace(update.ParentId);
        if ((update.ClearNotes && update.Notes is not null) ||
            (update.ClearDue && (update.DueUnixSeconds is not null || update.AllDay is not null)) ||
            (update.ClearParent && update.ParentId is not null))
            throw new ArgumentException("A field cannot be cleared and set in the same update.", nameof(update));
#if SKYKEEP_REMINDERS_EXTENDED
        return client.WriteAsync(account => account.ReminderEdit(id, new REdit(update.Title, update.Notes,
            update.ClearNotes, update.DueUnixSeconds, update.AllDay, update.ClearDue, update.Flagged,
            update.Priority, update.ListId, update.ParentId, update.ClearParent)));
#else
        if (update.ParentId is not null || update.ClearParent)
            throw new NotSupportedException("Subtask parent updates require the extended Windows Reminders SDK build.");
        return client.WriteAsync(account => account.ReminderEdit(id, new REdit(update.Title, update.Notes,
            update.ClearNotes, update.DueUnixSeconds, update.AllDay, update.ClearDue, update.Flagged,
            update.Priority, update.ListId)));
#endif
    }

    public Task SetCompletedAsync(string id, bool completed)
    {
        ArgumentException.ThrowIfNullOrWhiteSpace(id);
        return client.WriteAsync(account => account.ReminderTick(id, completed));
    }

    /// <summary>Queues deletion of the reminder and its subtasks.</summary>
    public Task DeleteReminderAsync(string id)
    {
        ArgumentException.ThrowIfNullOrWhiteSpace(id);
        return client.WriteAsync(account => account.ReminderDelete(id));
    }

    /// <summary>Creates a list directly in iCloud and refreshes the cache.</summary>
    public Task CreateListAsync(string title)
    {
        ArgumentException.ThrowIfNullOrWhiteSpace(title);
        return client.WriteAsync(account => account.ReminderListCreate(title));
    }

    public Task RenameListAsync(string id, string title)
    {
        ArgumentException.ThrowIfNullOrWhiteSpace(id);
        ArgumentException.ThrowIfNullOrWhiteSpace(title);
        return client.WriteAsync(account => account.ReminderListRename(id, title));
    }

    public Task SetListColourAsync(string id, string colour)
    {
        ArgumentException.ThrowIfNullOrWhiteSpace(id);
        ArgumentException.ThrowIfNullOrWhiteSpace(colour);
        return client.WriteAsync(account => account.ReminderListColour(id, colour));
    }

    /// <summary>Queues deletion of the iCloud list and its reminders (removed locally immediately and sent on next sync).</summary>
    public Task DeleteListAsync(string id)
    {
        ArgumentException.ThrowIfNullOrWhiteSpace(id);
        return client.WriteAsync(account => account.ReminderListDelete(id));
    }

    private Task<IReadOnlyList<ReminderItem>> GetByViewAsync(RView view) =>
        client.ReadAsync<IReadOnlyList<ReminderItem>>(account =>
            Array.AsReadOnly(Array.ConvertAll(account.Reminders(view), MapItem)));

    private static ReminderList MapList(RList list) =>
#if SKYKEEP_REMINDERS_EXTENDED
        new(list.Guid, list.Title, list.Colour, list.Open)
        {
            Emblem = list.Emblem,
            GroupId = list.GroupGuid,
            Pinned = list.Pinned,
            PinnedAtUnixMilliseconds = list.PinnedAt,
            Sorting = list.Sorting,
        };
#else
        new(list.Guid, list.Title, list.Colour, list.Open);
#endif

    private static ReminderItem MapItem(RItem item) =>
#if SKYKEEP_REMINDERS_EXTENDED
        new(item.Guid, item.ListGuid, item.Title, item.Notes, item.DueAt, item.AllDay, item.Flagged,
            item.Priority, item.CompletedAt, item.ParentGuid, item.Repeats)
        {
            RecurFrequency = item.RecurFrequency,
            RecurInterval = item.RecurInterval,
            TimeZone = item.Timezone,
            SectionId = item.SectionGuid,
        };
#else
        new(item.Guid, item.ListGuid, item.Title, item.Notes, item.DueAt, item.AllDay, item.Flagged,
            item.Priority, item.CompletedAt, item.ParentGuid, item.Repeats);
#endif
}
