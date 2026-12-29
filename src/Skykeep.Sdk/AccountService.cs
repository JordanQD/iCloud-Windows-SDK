using Skykeep.Interop;
using uniffi.quince_mobile;

namespace Skykeep.Sdk;

public sealed class AccountService
{
    private readonly ICloudClient client;

    internal AccountService(ICloudClient client) => this.client = client;

    public Task<string> GetSdkVersionAsync() => client.RunAsync(SkykeepSdk.GetVersion);
    public Task InitializeAsync() => client.InitializeAsync();

    public Task<bool> CheckAppleReachabilityAsync() =>
        client.RunAsync(() =>
        {
            SkykeepSdk.GetVersion();
            return QuinceMobileMethods.AppleReachable();
        });

    public Task<SessionRoute> SignInAsync(string appleId, string password, bool rememberPassword = true)
    {
        ArgumentException.ThrowIfNullOrWhiteSpace(appleId);
        ArgumentException.ThrowIfNullOrEmpty(password);
        return client.WithAccountAsync(account =>
        {
            client.Route(SessionRoute.SignIn);
            return client.Route(account.SignIn(appleId, password, rememberPassword) == SignIn.NeedsCode
                ? SessionRoute.VerificationCode : SessionRoute.Library);
        }, hideEngineReason: true);
    }

    public Task<SessionRoute> RestoreSessionAsync() => client.WithAccountAsync(account =>
    {
        client.Route(SessionRoute.SignIn);
        return client.Route(account.Reopen() switch
        {
            Reopened.Library => SessionRoute.Library,
            Reopened.Code => SessionRoute.VerificationCode,
            _ => SessionRoute.SignIn
        });
    }, hideEngineReason: true);

    /// <summary>SDK session hint. Read after initialization in a new process to check saved state.</summary>
    public Task<bool> HasSessionAsync() => client.WithAccountAsync(account => account.HasSession());

    /// <summary>Attempts to resume a previously saved session without prompting for sign-in.</summary>
    public Task<bool> ResumeSessionAsync() => client.WithAccountAsync(account =>
    {
        bool resumed = account.Resume();
        if (resumed)
            client.Route(SessionRoute.Library);
        return resumed;
    }, hideEngineReason: true);

    /// <summary>Returns the signed-in account's display name, email, and Me contact card ID.</summary>
    public Task<AccountProfileInfo> GetProfileAsync() => client.ReadAsync(account =>
    {
        var profile = account.AccountProfile();
        return new AccountProfileInfo(profile.Name, profile.Email, profile.MeCard);
    });

    /// <summary>
    /// Downloads the signed-in account's avatar from the iCloud Contacts Me card (if set),
    /// cropped to a square image of <paramref name="size"/> pixels. Returns <see langword="null"/>
    /// when no Me card or contact photo is configured.
    /// </summary>
    public Task<byte[]?> GetAvatarAsync(uint size = 128) => client.WithAccountAsync<byte[]?>(account =>
    {
        if (size == 0)
            size = 128;

        var profile = account.AccountProfile();
        var read = account.ContactsRead(true);
        if (read is not BookRead.Read bookRead)
            return null;

        string? meId = !string.IsNullOrWhiteSpace(bookRead.Book.Me)
            ? bookRead.Book.Me
            : profile.MeCard;
        if (string.IsNullOrWhiteSpace(meId))
            return null;

        Person? me = Array.Find(bookRead.Book.People, person =>
            string.Equals(person.Guid, meId, StringComparison.OrdinalIgnoreCase));
        if (me?.Photo is null)
            return null;

        byte[] bytes = account.ContactPhoto(me.Photo, size);
        return bytes.Length > 0 ? bytes : null;
    }, hideEngineReason: true);

    public Task<VerificationOptions> GetVerificationOptionsAsync() => client.WithAccountAsync(account =>
    {
        var options = account.CodeOptions();
        return new VerificationOptions(options.TrustedDevices,
            Array.AsReadOnly(Array.ConvertAll(options.Phones, phone => new TrustedPhone(phone.Id, phone.MaskedNumber))),
            options.TooManyCodesSent, options.SecurityKey);
    }, hideEngineReason: true);

    public Task ResendToTrustedDevicesAsync() => client.WithAccountAsync(account =>
    {
        account.ResendToDevices();
        return true;
    }, hideEngineReason: true);

    public Task SendSmsAsync(ulong phoneId) => client.WithAccountAsync(account =>
    {
        account.SendSms(phoneId);
        return true;
    }, hideEngineReason: true);

    public Task SubmitTrustedDeviceCodeAsync(string code) => SubmitCodeAsync(null, code);
    public Task SubmitSmsCodeAsync(ulong phoneId, string code) => SubmitCodeAsync(phoneId, code);

    private Task SubmitCodeAsync(ulong? phoneId, string code)
    {
        ArgumentException.ThrowIfNullOrEmpty(code);
        if (code.Length != 6 || !code.All(char.IsAsciiDigit))
            throw new ArgumentException("验证码应为六位数字。", nameof(code));

        return client.WithAccountAsync(account =>
        {
            if (phoneId is ulong id)
                account.SubmitSmsCode(id, code);
            else
                account.SubmitCode(code);
            return client.Route(SessionRoute.Library);
        }, hideEngineReason: true);
    }

    public Task<ReadAccess> GetReadAccessAsync() =>
        client.ReadAsync(account => MapAccess(account.DataAccessStanding()));

    public Task<ReadAccess> RequestReadAccessAsync() =>
        client.ReadAsync(account => MapAccess(account.DataAccessAsk()));

    public Task<ReadAccess> FollowReadAccessAsync() =>
        client.ReadAsync(account => MapAccess(account.DataAccessFollow()));

    private static ReadAccess MapAccess(DataAccessNow access) => new(access.State switch
    {
        DataState.Open => ReadAccessState.Open,
        DataState.Waiting => ReadAccessState.Waiting,
        _ => ReadAccessState.Needed
    }, Array.AsReadOnly(access.Services), access.Problem);

    public Task SignOutAsync() => client.WithAccountAsync(account =>
    {
        client.Route(SessionRoute.SignIn);
        account.SignOut();
        return true;
    }, hideEngineReason: true);

    /// <summary>Removes the current account's local SQLite cache directory from disk.</summary>
    public Task ForgetLocalAccountAsync() => client.WithAccountAsync(account =>
    {
        account.ForgetAccount();
        return true;
    });

    /// <summary>Checks and silently renews the Apple web session when needed.</summary>
    public Task<SessionHealth> EnsureSessionAsync() => client.WithAccountAsync(account => account.EnsureSession() switch
    {
        SessionState.Alive => SessionHealth.Alive,
        SessionState.Away => SessionHealth.Away,
        SessionState.Code => SessionHealth.Code,
        SessionState.SignIn => SessionHealth.SignIn,
        _ => SessionHealth.SignedOut,
    });

#if SKYKEEP_SYNC_EXTENDED
    /// <summary>Returns the signed-in Apple Account identity, server region, and standing.</summary>
    public Task<AccountInfo> GetAccountInfoAsync() => client.ReadAsync(account =>
    {
        var info = account.AccountInfo();
        SessionStanding standing = info.Standing switch
        {
            "open" => SessionStanding.Open,
            "webaccessoff" => SessionStanding.WebAccessOff,
            "terms" => SessionStanding.Terms,
            "repair" => SessionStanding.Repair,
            _ => SessionStanding.Unknown,
        };
        return new AccountInfo(info.AppleId, info.AccountName, info.AccountEmail,
            info.AccountTag, info.WebOrigin, info.IsRegional, standing);
    });
#endif

    /// <summary>Uses only a disposable, dummy Windows credential. It does not contact Apple.</summary>
    public Task VerifySecretStoreAsync() => client.RunAsync(() =>
    {
        SkykeepSdk.VerifySecretStore();
        return true;
    });
}
