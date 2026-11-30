using System.Reflection;
using System.Runtime.InteropServices;
using uniffi.quince_mobile;

namespace Skykeep.Interop;

internal static class SkykeepSdk
{
    private static readonly string ExpectedVersion = typeof(SkykeepSdk).Assembly
        .GetCustomAttributes<AssemblyMetadataAttribute>()
        .Single(attribute => attribute.Key == "SkykeepUpstreamVersion").Value!;
    private static readonly WindowsSecretStore Secrets = new();
    private static readonly Lazy<bool> Started = new(() =>
    {
        GetVersion();
        QuinceMobileMethods.Start(Secrets);
        return true;
    });

    internal static string GetVersion()
    {
        if (!OperatingSystem.IsWindows() || RuntimeInformation.ProcessArchitecture != Architecture.X64)
            throw new PlatformNotSupportedException("Skykeep SDK requires a Windows x64 process.");

        string version = QuinceMobileMethods.EngineVersion();
        if (version != ExpectedVersion)
            throw new InvalidOperationException($"Expected Skykeep {ExpectedVersion}, found {version}.");
        return version;
    }

    internal static void Start() => _ = Started.Value;

    internal static void VerifySecretStore()
    {
        string name = Guid.NewGuid().ToString("N");
        const string service = "offline-smoke";
        string value = $"测试🔐-{Guid.NewGuid():N}";
        if (Secrets.Get(service, name) is not null)
            throw new InvalidOperationException("The smoke credential already exists.");

        try
        {
            Secrets.Set(service, name, value);
            if (Secrets.Get(service, name) != value)
                throw new InvalidOperationException("The smoke credential did not round-trip.");

            Secrets.Set(service, name, string.Empty);
            if (Secrets.Get(service, name) != string.Empty)
                throw new InvalidOperationException("The empty smoke credential did not round-trip.");
        }
        finally
        {
            Secrets.Delete(service, name);
        }

        if (Secrets.Get(service, name) is not null)
            throw new InvalidOperationException("The smoke credential was not deleted.");
    }
}
