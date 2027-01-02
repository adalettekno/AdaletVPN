using System.ComponentModel;
using System.Runtime.InteropServices;
using System.Security.Cryptography;
using System.Text;
using System.Text.Json;

namespace AdaletVPN.Core;

public sealed class CredentialVault
{
    private const string Prefix = "AdaletVPN/Windows/";
    private const uint PersistForLocalUser = 2; // CRED_PERSIST_LOCAL_MACHINE
    private static string Target(string thumbprint) => Prefix + Convert.ToHexString(SHA256.HashData(Encoding.UTF8.GetBytes(thumbprint.ToUpperInvariant())));

    public void Save(string thumbprint, Credentials credentials, bool rememberPin)
    {
        var record = new Credentials { Username = credentials.Username, Password = credentials.Password, Pin = rememberPin ? credentials.Pin : "" };
        var bytes = JsonSerializer.SerializeToUtf8Bytes(record);
        record.Dispose();
        if (bytes.Length > 2560) { CryptographicOperations.ZeroMemory(bytes); throw new VpnException("vault"); }
        var pointer = Marshal.AllocHGlobal(bytes.Length);
        try
        {
            Marshal.Copy(bytes, 0, pointer, bytes.Length);
            var native = new NativeCredential { Type = 1, TargetName = Target(thumbprint), CredentialBlob = pointer,
                CredentialBlobSize = (uint)bytes.Length, Persist = PersistForLocalUser, UserName = "AdaletVPN" };
            if (!CredWrite(ref native, 0)) throw new VpnException("vault");
        }
        finally
        {
            Marshal.Copy(new byte[bytes.Length], 0, pointer, bytes.Length);
            Marshal.FreeHGlobal(pointer);
            CryptographicOperations.ZeroMemory(bytes);
        }
    }

    public Credentials? Read(string thumbprint)
    {
        if (!CredRead(Target(thumbprint), 1, 0, out var pointer))
        {
            if (Marshal.GetLastWin32Error() == 1168) return null;
            throw new VpnException("vault");
        }
        try
        {
            var native = Marshal.PtrToStructure<NativeCredential>(pointer);
            if (native.CredentialBlobSize is 0 or > 2560) throw new VpnException("vault");
            var bytes = new byte[native.CredentialBlobSize];
            try
            {
                Marshal.Copy(native.CredentialBlob, bytes, 0, bytes.Length);
                return JsonSerializer.Deserialize<Credentials>(bytes) ?? throw new VpnException("vault");
            }
            catch (JsonException) { throw new VpnException("vault"); }
            finally { CryptographicOperations.ZeroMemory(bytes); }
        }
        finally { CredFree(pointer); }
    }

    internal bool IsLocallyPersisted(string thumbprint)
    {
        if (!CredRead(Target(thumbprint), 1, 0, out var pointer)) throw new VpnException("vault");
        try { return Marshal.PtrToStructure<NativeCredential>(pointer).Persist == PersistForLocalUser; }
        finally { CredFree(pointer); }
    }

    public void Delete(string thumbprint)
    {
        if (!CredDelete(Target(thumbprint), 1, 0) && Marshal.GetLastWin32Error() != 1168) throw new VpnException("vault");
    }

    public void ForgetAll()
    {
        if (!CredEnumerate(Prefix + "*", 0, out var count, out var pointer))
        {
            if (Marshal.GetLastWin32Error() == 1168) return;
            throw new VpnException("vault");
        }
        try
        {
            for (int i = 0; i < count; i++)
            {
                var entry = Marshal.ReadIntPtr(pointer, i * IntPtr.Size);
                var credential = Marshal.PtrToStructure<NativeCredential>(entry);
                if (credential.TargetName?.StartsWith(Prefix, StringComparison.Ordinal) == true &&
                    !CredDelete(credential.TargetName, 1, 0) && Marshal.GetLastWin32Error() != 1168)
                    throw new VpnException("vault");
            }
        }
        finally { CredFree(pointer); }
        if (CredEnumerate(Prefix + "*", 0, out _, out var remaining))
        {
            CredFree(remaining);
            throw new VpnException("vault");
        }
        if (Marshal.GetLastWin32Error() != 1168) throw new VpnException("vault");
    }

    [StructLayout(LayoutKind.Sequential, CharSet = CharSet.Unicode)]
    private struct NativeCredential
    {
        public uint Flags, Type;
        [MarshalAs(UnmanagedType.LPWStr)] public string? TargetName;
        [MarshalAs(UnmanagedType.LPWStr)] public string? Comment;
        public System.Runtime.InteropServices.ComTypes.FILETIME LastWritten;
        public uint CredentialBlobSize;
        public IntPtr CredentialBlob;
        public uint Persist, AttributeCount;
        public IntPtr Attributes;
        [MarshalAs(UnmanagedType.LPWStr)] public string? TargetAlias;
        [MarshalAs(UnmanagedType.LPWStr)] public string? UserName;
    }
    [DllImport("advapi32.dll", EntryPoint = "CredWriteW", CharSet = CharSet.Unicode, SetLastError = true)]
    [return: MarshalAs(UnmanagedType.Bool)] private static extern bool CredWrite(ref NativeCredential credential, uint flags);
    [DllImport("advapi32.dll", EntryPoint = "CredReadW", CharSet = CharSet.Unicode, SetLastError = true)]
    [return: MarshalAs(UnmanagedType.Bool)] private static extern bool CredRead(string target, uint type, uint flags, out IntPtr credential);
    [DllImport("advapi32.dll", EntryPoint = "CredDeleteW", CharSet = CharSet.Unicode, SetLastError = true)]
    [return: MarshalAs(UnmanagedType.Bool)] private static extern bool CredDelete(string target, uint type, uint flags);
    [DllImport("advapi32.dll", EntryPoint = "CredEnumerateW", CharSet = CharSet.Unicode, SetLastError = true)]
    [return: MarshalAs(UnmanagedType.Bool)] private static extern bool CredEnumerate(string filter, uint flags, out int count, out IntPtr credentials);
    [DllImport("advapi32.dll")] private static extern void CredFree(IntPtr pointer);
}
