using Skykeep.Interop;
using uniffi.quince_mobile;

namespace Skykeep.Sdk;

/// <summary>Owns one native account. Use one client per state directory and await disposal.</summary>
public sealed class ICloudClient : IAsyncDisposable
{
    private readonly SemaphoreSlim gate = new(1);
    private Account? nativeAccount;
    private bool disposed;
    private bool libraryOpen;

    public ICloudClient(string? stateDirectory = null)
    {
        StateDirectory = Path.GetFullPath(stateDirectory ?? Path.Combine(
            Environment.GetFolderPath(Environment.SpecialFolder.LocalApplicationData),
            "Skykeep.Windows.SDK"));
        Account = new AccountService(this);
        Notes = new NotesService(this);
        Reminders = new RemindersService(this);
        Sync = new SyncService(this);
    }

    public string StateDirectory { get; }
    public AccountService Account { get; }
    public NotesService Notes { get; }
    public RemindersService Reminders { get; }
    public SyncService Sync { get; }

    internal Task InitializeAsync() => RunAsync(() =>
    {
        SkykeepSdk.Start();
        nativeAccount ??= new Account(StateDirectory);
        return true;
    });

    internal async Task<T> RunAsync<T>(Func<T> action, bool hideEngineReason = false)
    {
        await gate.WaitAsync().ConfigureAwait(false);
        try
        {
            ObjectDisposedException.ThrowIf(disposed, this);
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
        finally
        {
            gate.Release();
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
        RunAsync(() => action(GetAccount()), hideEngineReason);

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
        await gate.WaitAsync().ConfigureAwait(false);
        try
        {
            if (disposed)
                return;
            disposed = true;
            await Task.Run(() => nativeAccount?.Dispose()).ConfigureAwait(false);
            nativeAccount = null;
        }
        finally
        {
            gate.Release();
        }
    }
}
