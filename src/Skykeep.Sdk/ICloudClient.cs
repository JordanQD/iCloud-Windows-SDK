using Skykeep.Interop;
using uniffi.quince_mobile;

namespace Skykeep.Sdk;

/// <summary>Owns one native account. Use one client per state directory and await disposal.</summary>
public sealed class ICloudClient : IAsyncDisposable
{
    private readonly SemaphoreSlim lifecycleGate = new(1);
    private readonly SemaphoreSlim notesSyncGate = new(1);
    private readonly SemaphoreSlim remindersSyncGate = new(1);
    private Account? nativeAccount;
    private volatile bool disposed;
    private volatile bool libraryOpen;

    public ICloudClient(string? stateDirectory = null)
    {
        StateDirectory = Path.GetFullPath(stateDirectory ?? Path.Combine(
            Environment.GetFolderPath(Environment.SpecialFolder.LocalApplicationData),
            "Skykeep.Windows.SDK"));
        Account = new AccountService(this);
        Notes = new NotesService(this);
        Reminders = new RemindersService(this);
        Sync = new SyncService(this);
        Push = new PushService(this);
    }

    public string StateDirectory { get; }
    public AccountService Account { get; }
    public NotesService Notes { get; }
    public RemindersService Reminders { get; }
    public SyncService Sync { get; }
    public PushService Push { get; }

    internal Task InitializeAsync() => RunLifecycleAsync(() =>
    {
        SkykeepSdk.Start();
        nativeAccount ??= new Account(StateDirectory);
        return true;
    });

    internal async Task<T> RunLifecycleAsync<T>(Func<T> action, bool hideEngineReason = false)
    {
        await lifecycleGate.WaitAsync().ConfigureAwait(false);
        try
        {
            ObjectDisposedException.ThrowIf(disposed, this);
            return await ExecuteNativeAsync(action, hideEngineReason).ConfigureAwait(false);
        }
        finally
        {
            lifecycleGate.Release();
        }
    }

    internal Task<T> RunAsync<T>(Func<T> action, bool hideEngineReason = false)
    {
        ObjectDisposedException.ThrowIf(disposed, this);
        return ExecuteNativeAsync(action, hideEngineReason);
    }

    internal async Task<T> RunSyncAsync<T>(bool notes, Func<T> action, bool hideEngineReason = false)
    {
        SemaphoreSlim gate = notes ? notesSyncGate : remindersSyncGate;
        await gate.WaitAsync().ConfigureAwait(false);
        try
        {
            ObjectDisposedException.ThrowIf(disposed, this);
            return await ExecuteNativeAsync(action, hideEngineReason).ConfigureAwait(false);
        }
        finally
        {
            gate.Release();
        }
    }

    private static async Task<T> ExecuteNativeAsync<T>(Func<T> action, bool hideEngineReason)
    {
        try
        {
            return await Task.Run(action).ConfigureAwait(false);
        }
        catch (EngineException.Failed error)
        {
            throw new SkykeepException(hideEngineReason
                ? AuthenticationMessage(error.reason)
                : error.reason);
        }
        catch (UniffiException)
        {
            throw new SkykeepException("Skykeep 原生接口调用失败。请检查 DLL 与 Bindings 是否配套。");
        }
    }

    private static string AuthenticationMessage(string reason) => reason switch
    {
        "Apple didn't accept that Apple Account or password. Use your Apple Account password itself: an app-specific password can't sign in here."
            => "Apple 未接受此账户或密码。请使用 Apple 账户密码。",
        "That code didn't match. Check your iPhone and try again."
            => "验证码不匹配。请核对当前验证码。",
        "Apple has locked this Apple Account for security. Unlock it at iforgot.apple.com, then sign in here again."
            => "Apple 已锁定此账户。请先在 iforgot.apple.com 解锁。",
        "Apple keeps this Apple Account on your region's iCloud servers, and has sent a new code for them. Enter the new code."
            => "Apple 已为区域服务器发送新验证码。请提交新验证码。",
        _ => "Apple 认证或本地会话操作失败。请检查网络、认证选项和 Windows 凭据管理器。"
    };

    internal Task<T> WithAccountAsync<T>(Func<Account, T> action, bool hideEngineReason = false) =>
        RunLifecycleAsync(() => action(GetAccount()), hideEngineReason);

    /// <summary>
    /// Runs a local or read-only engine call without blocking behind long-running sync passes.
    /// Rust's native Account synchronizes its own short-lived SQLite and session mutexes.
    /// </summary>
    internal Task<T> ReadAsync<T>(Func<Account, T> action) =>
        RunAsync(() => action(GetLibraryAccount()));

    internal Task<T> WriteAsync<T>(Func<Account, T> action) =>
        RunAsync(() => action(GetLibraryAccount()));

    internal Task WriteAsync(Action<Account> action) => RunAsync(() =>
    {
        action(GetLibraryAccount());
        return true;
    });

    internal SessionRoute Route(SessionRoute route)
    {
        libraryOpen = route == SessionRoute.Library;
        Sync.Reset();
        return route;
    }

    private Account GetAccount() =>
        nativeAccount ?? throw new InvalidOperationException("请先初始化后端。");

    internal Account GetLibraryAccount()
    {
        var account = GetAccount();
        if (!libraryOpen || account.AccountTag() is null)
            throw new InvalidOperationException("请先登录或恢复会话，并完成所需的双重认证。");
        return account;
    }

    public async ValueTask DisposeAsync()
    {
        await lifecycleGate.WaitAsync().ConfigureAwait(false);
        await notesSyncGate.WaitAsync().ConfigureAwait(false);
        await remindersSyncGate.WaitAsync().ConfigureAwait(false);
        try
        {
            if (disposed)
                return;
            disposed = true;
            libraryOpen = false;
            await Task.Run(() => nativeAccount?.Dispose()).ConfigureAwait(false);
            nativeAccount = null;
        }
        finally
        {
            remindersSyncGate.Release();
            notesSyncGate.Release();
            lifecycleGate.Release();
        }
    }
}
