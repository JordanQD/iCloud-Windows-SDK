using uniffi.quince_mobile;

namespace Skykeep.Sdk;

public sealed class RemindersService
{
    private readonly ICloudClient client;

    internal RemindersService(ICloudClient client) => this.client = client;

    public SyncStatus SyncStatus => client.Sync.RemindersStatus;

    /// <summary>Waiting reminder edits as of the latest sync, when a report exists.</summary>
    public uint? WaitingAtLastSync => SyncStatus.Result?.Waiting;

    /// <summary>The SDK's current cross-service total, including refused changes.</summary>
    public Task<uint> GetUnsentChangesAsync() => client.ReadAsync(account => account.UnsentChanges());

    public Task<SyncResult> SyncAsync() => client.Sync.SyncRemindersAsync();

    public Task<IReadOnlyList<ReminderList>> GetListsAsync() => client.ReadAsync<IReadOnlyList<ReminderList>>(
        account => Array.AsReadOnly(Array.ConvertAll(account.ReminderLists(),
            list => new ReminderList(list.Guid, list.Title, list.Colour, list.Open))));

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

    private Task<IReadOnlyList<ReminderItem>> GetByViewAsync(RView view) =>
        client.ReadAsync<IReadOnlyList<ReminderItem>>(account =>
            Array.AsReadOnly(Array.ConvertAll(account.Reminders(view), MapItem)));

    private static ReminderItem MapItem(RItem item) => new(item.Guid, item.ListGuid, item.Title,
        item.Notes, item.DueAt, item.AllDay, item.Flagged, item.Priority, item.CompletedAt,
        item.ParentGuid, item.Repeats);
}
