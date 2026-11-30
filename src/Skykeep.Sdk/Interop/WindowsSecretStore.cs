using System.Runtime.InteropServices;
using System.Security.Cryptography;
using System.Text;
using uniffi.quince_mobile;

namespace Skykeep.Interop;

internal sealed class WindowsSecretStore : SecretStore
{
    private const uint Generic = 1;
    private const uint LocalMachine = 2;
    private const int NotFound = 1168;
    private const int MaximumBlobBytes = 2560;

    public string? Get(string service, string name)
    {
        if (!CredRead(Target(service, name), Generic, 0, out var pointer))
        {
            int error = Marshal.GetLastPInvokeError();
            return error == NotFound ? null : throw Failure("read", error);
        }

        try
        {
            var credential = Marshal.PtrToStructure<Credential>(pointer);
            return credential.BlobSize == 0
                ? string.Empty
                : Marshal.PtrToStringUni(credential.Blob, credential.BlobSize / sizeof(char));
        }
        finally
        {
            CredFree(pointer);
        }
    }

    public void Set(string service, string name, string value)
    {
        if (value.Length > MaximumBlobBytes / sizeof(char))
            throw new EngineException.Failed("Credential exceeds the Windows Credential Manager entry limit.");

        var blob = Marshal.StringToCoTaskMemUni(value);
        try
        {
            var credential = new Credential
            {
                Type = Generic,
                TargetName = Target(service, name),
                BlobSize = value.Length * sizeof(char),
                Blob = blob,
                Persist = LocalMachine,
                UserName = "Skykeep.Windows.SDK"
            };
            if (!CredWrite(ref credential, 0))
                throw Failure("write", Marshal.GetLastPInvokeError());
        }
        finally
        {
            Marshal.ZeroFreeCoTaskMemUnicode(blob);
        }
    }

    public void Delete(string service, string name)
    {
        if (CredDelete(Target(service, name), Generic, 0))
            return;
        int error = Marshal.GetLastPInvokeError();
        if (error != NotFound)
            throw Failure("delete", error);
    }

    private static string Target(string service, string name) =>
        "Skykeep.Windows.SDK/" + Convert.ToHexString(SHA256.HashData(Encoding.UTF8.GetBytes(
            FormattableString.Invariant($"{service.Length}:{service}{name}"))));

    private static EngineException.Failed Failure(string operation, int error) =>
        new($"Windows Credential Manager could not {operation} the entry (Win32 {error}).");

    [StructLayout(LayoutKind.Sequential, CharSet = CharSet.Unicode)]
    private struct Credential
    {
        public uint Flags;
        public uint Type;
        public string TargetName;
        public string? Comment;
        public System.Runtime.InteropServices.ComTypes.FILETIME LastWritten;
        public int BlobSize;
        public IntPtr Blob;
        public uint Persist;
        public uint AttributeCount;
        public IntPtr Attributes;
        public string? TargetAlias;
        public string UserName;
    }

    [DllImport("advapi32.dll", EntryPoint = "CredReadW", CharSet = CharSet.Unicode, SetLastError = true)]
    [return: MarshalAs(UnmanagedType.Bool)]
    private static extern bool CredRead(string target, uint type, uint flags, out IntPtr credential);

    [DllImport("advapi32.dll", EntryPoint = "CredWriteW", CharSet = CharSet.Unicode, SetLastError = true)]
    [return: MarshalAs(UnmanagedType.Bool)]
    private static extern bool CredWrite(ref Credential credential, uint flags);

    [DllImport("advapi32.dll", EntryPoint = "CredDeleteW", CharSet = CharSet.Unicode, SetLastError = true)]
    [return: MarshalAs(UnmanagedType.Bool)]
    private static extern bool CredDelete(string target, uint type, uint flags);

    [DllImport("advapi32.dll")]
    private static extern void CredFree(IntPtr buffer);
}
