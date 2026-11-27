using System.ComponentModel;
using System.Runtime.InteropServices;
using System.Security.Cryptography;
using System.Text;

namespace RoleCrew.Vault;

public sealed class WindowsCredentialVault
{
    private const int Generic = 1, LocalMachine = 2, NotFound = 1168, MaxBytes = 2560;
    private readonly string prefix;

    public WindowsCredentialVault(string profilePath)
    {
        ArgumentException.ThrowIfNullOrWhiteSpace(profilePath);
        var canonical = Path.TrimEndingDirectorySeparator(Path.GetFullPath(profilePath)).ToUpperInvariant();
        prefix = "RoleCrewAI/profile/" + Hash(canonical) + "/";
    }

    private static string Hash(string value) => Convert.ToHexString(SHA256.HashData(Encoding.UTF8.GetBytes(value)));
    private string Target(string connectionId)
    {
        if (!OperatingSystem.IsWindows()) throw new PlatformNotSupportedException("Windows Credential Manager is required.");
        ArgumentException.ThrowIfNullOrWhiteSpace(connectionId);
        return prefix + Hash(connectionId);
    }

    [StructLayout(LayoutKind.Sequential, CharSet = CharSet.Unicode)]
    private struct Credential
    {
        public uint Flags, Type;
        public string TargetName;
        public IntPtr Comment;
        public System.Runtime.InteropServices.ComTypes.FILETIME LastWritten;
        public int BlobSize;
        public IntPtr Blob;
        public uint Persist, AttributeCount;
        public IntPtr Attributes, TargetAlias, UserName;
    }

    [DllImport("advapi32.dll", CharSet = CharSet.Unicode, SetLastError = true, ExactSpelling = true)]
    private static extern bool CredWriteW(ref Credential credential, uint flags);
    [DllImport("advapi32.dll", CharSet = CharSet.Unicode, SetLastError = true, ExactSpelling = true)]
    private static extern bool CredReadW(string target, uint type, uint flags, out IntPtr credential);
    [DllImport("advapi32.dll", CharSet = CharSet.Unicode, SetLastError = true, ExactSpelling = true)]
    private static extern bool CredDeleteW(string target, uint type, uint flags);
    [DllImport("advapi32.dll", CharSet = CharSet.Unicode, SetLastError = true, ExactSpelling = true)]
    private static extern bool CredEnumerateW(string filter, uint flags, out int count, out IntPtr credentials);
    [DllImport("advapi32.dll", ExactSpelling = true)]
    private static extern void CredFree(IntPtr buffer);

    public void Write(string connectionId, string secret)
    {
        var target = Target(connectionId);
        ArgumentException.ThrowIfNullOrWhiteSpace(secret);
        if (secret.Length > MaxBytes / 2 || secret.Contains('\0'))
            throw new ArgumentException("The provider key exceeds the supported format.", nameof(secret));
        var blob = Marshal.StringToHGlobalUni(secret);
        try
        {
            var credential = new Credential { Type = Generic, TargetName = target, Blob = blob, BlobSize = secret.Length * 2, Persist = LocalMachine };
            if (!CredWriteW(ref credential, 0)) throw new Win32Exception(Marshal.GetLastPInvokeError());
        }
        finally { Marshal.ZeroFreeGlobalAllocUnicode(blob); }
    }

    public string? Read(string connectionId)
    {
        if (!CredReadW(Target(connectionId), Generic, 0, out var pointer))
        {
            var error = Marshal.GetLastPInvokeError();
            return error == NotFound ? null : throw new Win32Exception(error);
        }
        try { return Decode(pointer); }
        finally { CredFree(pointer); }
    }

    private static string Decode(IntPtr pointer)
    {
        var credential = Marshal.PtrToStructure<Credential>(pointer);
        if (credential.BlobSize <= 0 || credential.BlobSize > MaxBytes || credential.BlobSize % 2 != 0 || credential.Blob == IntPtr.Zero)
            throw new InvalidDataException("Invalid RoleCrew credential.");
        return Marshal.PtrToStringUni(credential.Blob, credential.BlobSize / 2)!;
    }

    public void Delete(string connectionId)
    {
        if (!CredDeleteW(Target(connectionId), Generic, 0))
        {
            var error = Marshal.GetLastPInvokeError();
            if (error != NotFound) throw new Win32Exception(error);
        }
    }

    public string Scrub(string text)
    {
        foreach (var key in SnapshotSecrets().OrderByDescending(key => key.Length))
            text = text.Replace(key, "[REDACTED]", StringComparison.Ordinal);
        return text;
    }

    // Core-only consumers snapshot once per operation so streaming redaction remains stable.
    public IReadOnlyList<string> SnapshotSecrets()
    {
        if (!OperatingSystem.IsWindows()) throw new PlatformNotSupportedException("Windows Credential Manager is required.");
        if (!CredEnumerateW(prefix + "*", 0, out var count, out var pointers))
        {
            var error = Marshal.GetLastPInvokeError();
            return error == NotFound ? [] : throw new Win32Exception(error);
        }
        try
        {
            var keys = new List<string>(count);
            for (var i = 0; i < count; i++)
            {
                var pointer = Marshal.ReadIntPtr(pointers, i * IntPtr.Size);
                var entry = Marshal.PtrToStructure<Credential>(pointer);
                if (entry.Type == Generic && entry.TargetName.StartsWith(prefix, StringComparison.OrdinalIgnoreCase))
                    keys.Add(Decode(pointer));
            }
            return keys.ToArray();
        }
        finally { CredFree(pointers); }
    }
}

