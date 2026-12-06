using uniffi.quince_mobile;

namespace Skykeep.Sdk;

public sealed class PushService
{
    private readonly ICloudClient client;

    internal PushService(ICloudClient client) => this.client = client;

#if SKYKEEP_SYNC_EXTENDED
    /// <summary>
    /// Opens a real-time CloudKit Web Push + lightweight fallback polling watcher for the given containers
    /// (e.g. "com.apple.notes", "com.apple.reminders").
    /// </summary>
    public Task<CloudPushWatcher> OpenWatcherAsync(IReadOnlyList<string> containers)
    {
        ArgumentNullException.ThrowIfNull(containers);
        string[] list = containers.ToArray();
        return client.ReadAsync(account => new CloudPushWatcher(account.OpenPushWatcher(list)));
    }
#endif
}

#if SKYKEEP_SYNC_EXTENDED
public sealed class CloudPushWatcher : IAsyncDisposable
{
    private readonly PushWatcher inner;
    private int disposed;

    internal CloudPushWatcher(PushWatcher inner) => this.inner = inner;

    /// <summary>Waits up to <paramref name="timeoutMs"/> milliseconds for the next push or polling event.</summary>
    public Task<PushNotification> NextEventAsync(int timeoutMs = 5_000, CancellationToken cancellationToken = default)
    {
        if (Volatile.Read(ref disposed) != 0 || cancellationToken.IsCancellationRequested)
            return Task.FromResult(new PushNotification(PushEventKind.Stopped));

        uint ms = (uint)Math.Clamp(timeoutMs, 50, 30_000);
        return Task.Run(() =>
        {
            if (Volatile.Read(ref disposed) != 0)
                return new PushNotification(PushEventKind.Stopped);
            PushEvent ev = inner.NextEvent(ms);
            return ev switch
            {
                PushEvent.Changed changed => new PushNotification(PushEventKind.Changed, Service: changed.Service),
                PushEvent.ChannelUp => new PushNotification(PushEventKind.ChannelUp),
                PushEvent.ChannelDown down => new PushNotification(PushEventKind.ChannelDown, Reason: down.Reason),
                PushEvent.ReauthRequired => new PushNotification(PushEventKind.ReauthRequired),
                PushEvent.Timeout => new PushNotification(PushEventKind.Timeout),
                _ => new PushNotification(PushEventKind.Stopped),
            };
        }, CancellationToken.None);
    }

    /// <summary>Updates the window presence so fallback polling adapts its cadence (5s / 15s / 60s).</summary>
    public void SetPresence(PushWindowPresence presence)
    {
        if (Volatile.Read(ref disposed) != 0)
            return;
        WindowPresence mapped = presence switch
        {
            PushWindowPresence.Focused => WindowPresence.Focused,
            PushWindowPresence.Open => WindowPresence.Open,
            _ => WindowPresence.Hidden,
        };
        inner.SetPresence(mapped);
    }

    /// <summary>Wakes the push reconnect / fallback poller immediately (e.g. window focused or network online).</summary>
    public void Wake()
    {
        if (Volatile.Read(ref disposed) == 0)
            inner.Wake();
    }

    /// <summary>Stops the background push channel and unblocks any waiting <see cref="NextEventAsync"/> call.</summary>
    public void Stop()
    {
        if (Volatile.Read(ref disposed) == 0)
            inner.Stop();
    }

    public async ValueTask DisposeAsync()
    {
        if (Interlocked.Exchange(ref disposed, 1) != 0)
            return;
        await Task.Run(() =>
        {
            inner.Stop();
            inner.Dispose();
        }).ConfigureAwait(false);
    }
}
#endif
