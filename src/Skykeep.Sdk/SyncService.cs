using uniffi.quince_mobile;

namespace Skykeep.Sdk;

public sealed class SyncService
{
    private readonly ICloudClient client;
    private volatile SyncStatus notesStatus = new(SyncPhase.Idle);
    private volatile SyncStatus remindersStatus = new(SyncPhase.Idle);

    internal SyncService(ICloudClient client) => this.client = client;

    public SyncStatus NotesStatus => notesStatus;
    public SyncStatus RemindersStatus => remindersStatus;

    public Task<SyncResult> SyncNotesAsync() => SyncNotesAsync(uploadPendingChanges: false);

    /// <summary>Synchronizes Notes. Enable uploads to send queued Notes edits to iCloud.</summary>
    public Task<SyncResult> SyncNotesAsync(bool uploadPendingChanges) => RunAsync(notes: true, uploadPendingChanges, account =>
    {
        var result = account.NotesSync();
        return new SyncResult(result.Folders, result.Notes, result.Waiting,
            Array.AsReadOnly(result.Refused), result.Paused);
    });

    public Task<SyncResult> SyncRemindersAsync() => SyncRemindersAsync(uploadPendingChanges: false);

    /// <summary>Synchronizes Reminders. Enable uploads to send queued Reminders edits to iCloud.</summary>
    public Task<SyncResult> SyncRemindersAsync(bool uploadPendingChanges) => RunAsync(notes: false, uploadPendingChanges, account =>
    {
        var result = account.RemindersSync();
        return new SyncResult(result.Lists, result.Reminders, result.Waiting,
            Array.AsReadOnly(result.Refused), result.Paused);
    });

#if SKYKEEP_SYNC_EXTENDED
    /// <summary>Uploads queued local Notes edits to iCloud without running a full cloud pull.</summary>
    public Task<SyncResult> DrainNotesOutboxAsync() => RunAsync(notes: true, uploadPendingChanges: true, account =>
    {
        var result = account.NotesDrainOutbox();
        return new SyncResult(result.Folders, result.Notes, result.Waiting,
            Array.AsReadOnly(result.Refused), result.Paused);
    });

    /// <summary>Pulls incremental Notes changes from iCloud and replays any pending local edits on top.</summary>
    public Task<SyncResult> PullNotesIncrementalAsync() => RunAsync(notes: true, uploadPendingChanges: true, account =>
    {
        var result = account.NotesPullOnly();
        return new SyncResult(result.Folders, result.Notes, result.Waiting,
            Array.AsReadOnly(result.Refused), result.Paused);
    });

    /// <summary>Uploads queued Notes edits and runs a full zone reconciliation against iCloud.</summary>
    public Task<SyncResult> ReconcileNotesAsync(bool uploadPendingChanges = true) => RunAsync(notes: true, uploadPendingChanges, account =>
    {
        var result = account.NotesReconcile();
        return new SyncResult(result.Folders, result.Notes, result.Waiting,
            Array.AsReadOnly(result.Refused), result.Paused);
    });
#endif

#if SKYKEEP_SYNC_EXTENDED
    /// <summary>Uploads queued local Reminders edits to iCloud without running a full cloud pull.</summary>
    public Task<SyncResult> DrainRemindersOutboxAsync() => RunAsync(notes: false, uploadPendingChanges: true, account =>
    {
        var result = account.RemindersDrainOutbox();
        return new SyncResult(result.Lists, result.Reminders, result.Waiting,
            Array.AsReadOnly(result.Refused), result.Paused);
    });

    /// <summary>Pulls incremental Reminders changes from iCloud and replays any pending local edits on top.</summary>
    public Task<SyncResult> PullRemindersIncrementalAsync() => RunAsync(notes: false, uploadPendingChanges: true, account =>
    {
        var result = account.RemindersPullOnly();
        return new SyncResult(result.Lists, result.Reminders, result.Waiting,
            Array.AsReadOnly(result.Refused), result.Paused);
    });
#endif

#if SKYKEEP_SYNC_EXTENDED
    /// <summary>Returns the count of pending local outbox changes for one service ("notes" / "reminders"), or all services when null.</summary>
    public Task<uint> GetPendingCountAsync(string? service = null) =>
        client.ReadAsync(account => account.OutboxPendingCount(service));

    /// <summary>Returns detailed pending local outbox changes for one service ("notes" / "reminders"), or all services when null.</summary>
    public Task<IReadOnlyList<PendingChange>> GetPendingChangesAsync(string? service = null) =>
        client.ReadAsync<IReadOnlyList<PendingChange>>(account => Array.AsReadOnly(
            Array.ConvertAll(account.OutboxPendingItems(service), item =>
                new PendingChange(item.Id, item.Service, item.Record, item.Kind, item.What, item.Tries))));
#endif

    /// <summary>Returns all changes refused by iCloud across services, oldest first.</summary>
    public Task<IReadOnlyList<RefusedChange>> GetRefusedChangesAsync() => client.ReadAsync<IReadOnlyList<RefusedChange>>(
        account => Array.AsReadOnly(Array.ConvertAll(account.OutboxRefused(),
            item => new RefusedChange(item.Id, item.Service, item.Kind, item.What, item.Reason, item.MadeAt))));

    /// <summary>Re-queues a refused change for the next sync of its service. Returns the service name if found.</summary>
    public Task<string?> ResendRefusedChangeAsync(long changeId) =>
        client.WriteAsync(account => account.OutboxResend(changeId));

    /// <summary>Discards a refused change so Apple's server copy stands.</summary>
    public Task DiscardRefusedChangeAsync(long changeId) =>
        client.WriteAsync(account => account.OutboxDiscard(changeId));

    internal void Reset()
    {
        notesStatus = new(SyncPhase.Idle);
        remindersStatus = new(SyncPhase.Idle);
    }

    private Task<SyncResult> RunAsync(bool notes, bool uploadPendingChanges, Func<Account, SyncResult> sync) =>
        client.RunSyncAsync(notes, () =>
        {
            SetStatus(notes, new SyncStatus(SyncPhase.Running));
            try
            {
                var account = client.GetLibraryAccount();
                uint unsent = account.UnsentChanges();
                if (!uploadPendingChanges && unsent != 0)
                    throw new InvalidOperationException($"SDK 本地队列含 {unsent} 项未发送变更，已阻止同步。");

                SyncResult result = sync(account);
                SetStatus(notes, new SyncStatus(result.Paused ? SyncPhase.Paused : SyncPhase.Completed,
                    DateTimeOffset.UtcNow, result));
                return result;
            }
            catch (Exception error)
            {
                string message = error switch
                {
                    EngineException.Failed failed => failed.reason,
                    InvalidOperationException => error.Message,
                    _ => "同步调用失败。"
                };
                SetStatus(notes, new SyncStatus(SyncPhase.Failed, DateTimeOffset.UtcNow, Error: message));
                throw;
            }
        });

    private void SetStatus(bool notes, SyncStatus status)
    {
        if (notes)
            notesStatus = status;
        else
            remindersStatus = status;
    }
}
