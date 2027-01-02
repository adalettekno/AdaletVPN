using System.Reflection;
using System.Runtime.InteropServices;
using AdaletVPN.Core;

namespace AdaletVPN.Worker;

internal static class NativeMethods
{
    private const string Library = "adaletvpn-openconnect";
    private const string TlsLibrary = "adaletvpn-gnutls";
    private static readonly IntPtr Handle;
    private static readonly IntPtr TlsHandle;
    [UnmanagedFunctionPointer(CallingConvention.Cdecl)] private delegate IntPtr Allocate(nuint size);
    [UnmanagedFunctionPointer(CallingConvention.Cdecl)] private delegate void Release(IntPtr pointer);
    private static readonly Allocate TlsAllocate;
    private static readonly Release TlsRelease;
    static NativeMethods()
    {
        if (!File.Exists(NativeFiles.LibraryPath)) throw new VpnException("native_missing");
        // Search dependent DLLs beside the selected library and in safe Windows locations.
        Handle = LoadLibraryEx(NativeFiles.LibraryPath, IntPtr.Zero, 0x00000100 | 0x00001000);
        if (Handle == IntPtr.Zero) throw new VpnException("native_load");
        TlsHandle = LoadLibraryEx(Path.Combine(NativeFiles.DirectoryPath, "libgnutls-30.dll"), IntPtr.Zero, 0x00000100 | 0x00001000);
        if (TlsHandle == IntPtr.Zero) throw new VpnException("native_load");
        NativeLibrary.SetDllImportResolver(typeof(NativeMethods).Assembly,
            (name, _, _) => name == Library ? Handle : name == TlsLibrary ? TlsHandle : IntPtr.Zero);
        TlsAllocate = Marshal.GetDelegateForFunctionPointer<Allocate>(Marshal.ReadIntPtr(NativeLibrary.GetExport(TlsHandle, "gnutls_malloc")));
        TlsRelease = Marshal.GetDelegateForFunctionPointer<Release>(Marshal.ReadIntPtr(NativeLibrary.GetExport(TlsHandle, "gnutls_free")));
        var winsockData = Marshal.AllocHGlobal(512);
        try { if (WSAStartup(0x0202, winsockData) != 0) throw new VpnException("native_load"); }
        finally { Marshal.FreeHGlobal(winsockData); }
    }
    public static string Text(IntPtr value) => Marshal.PtrToStringUTF8(value) ?? "";
    public static IntPtr AllocateTls(nuint size) => TlsAllocate(size);
    public static void FreeTls(IntPtr pointer) => TlsRelease(pointer);
    [UnmanagedFunctionPointer(CallingConvention.Cdecl)] public delegate int Validate(IntPtr data, IntPtr reason);
    [UnmanagedFunctionPointer(CallingConvention.Cdecl)] public delegate int FormCallback(IntPtr data, IntPtr form);
    [UnmanagedFunctionPointer(CallingConvention.Cdecl)] public delegate void Progress(IntPtr data, int level, IntPtr format);

    [StructLayout(LayoutKind.Sequential)] public struct Form
    { public IntPtr Banner, Message, Error, AuthId, Method, Action, Options, AuthGroup; public int Selection; }
    [StructLayout(LayoutKind.Sequential)] public struct Option
    { public IntPtr Next; public int Type; public IntPtr Name, Label, Value; public uint Flags; public IntPtr Reserved; }
    [StructLayout(LayoutKind.Sequential)] public struct Datum { public IntPtr Data; public uint Size; }
    [StructLayout(LayoutKind.Sequential)] public struct CustomUrl
    { public IntPtr Name; public uint NameSize; public IntPtr ImportKey, ImportCertificate, ImportPublicKey, GetIssuer, Future1, Future2; }
    [UnmanagedFunctionPointer(CallingConvention.Cdecl)] public delegate int ImportUrl(IntPtr item, IntPtr url, uint flags);
    [UnmanagedFunctionPointer(CallingConvention.Cdecl)] public delegate int RawIssuer(IntPtr url, IntPtr certificate, IntPtr issuer, uint flags);
    [UnmanagedFunctionPointer(CallingConvention.Cdecl)] public delegate int SignHash(IntPtr key, int algorithm, IntPtr data, uint flags, IntPtr hash, IntPtr signature);
    [UnmanagedFunctionPointer(CallingConvention.Cdecl)] public delegate int KeyInfo(IntPtr key, uint flags, IntPtr data);

    [DllImport("kernel32.dll", EntryPoint = "LoadLibraryExW", CharSet = CharSet.Unicode, SetLastError = true)]
    private static extern IntPtr LoadLibraryEx(string path, IntPtr file, uint flags);
    [DllImport("ws2_32.dll", CallingConvention = CallingConvention.StdCall)]
    public static extern int send(nuint socket, byte[] buffer, int length, int flags);
    [DllImport("ws2_32.dll", CallingConvention = CallingConvention.StdCall)]
    private static extern int WSAStartup(ushort version, IntPtr data);

    [DllImport(TlsLibrary, CallingConvention = CallingConvention.Cdecl)] public static extern int gnutls_x509_crt_init(out IntPtr certificate);
    [DllImport(TlsLibrary, CallingConvention = CallingConvention.Cdecl)] public static extern int gnutls_x509_crt_import_url(IntPtr certificate, [MarshalAs(UnmanagedType.LPUTF8Str)] string uri, uint flags);
    [DllImport(TlsLibrary, CallingConvention = CallingConvention.Cdecl)] public static extern int gnutls_x509_crt_export(IntPtr certificate, int format, [Out] byte[]? output, ref nuint size);
    [DllImport(TlsLibrary, CallingConvention = CallingConvention.Cdecl)] public static extern void gnutls_x509_crt_deinit(IntPtr certificate);
    [DllImport(TlsLibrary, CallingConvention = CallingConvention.Cdecl)] public static extern int gnutls_x509_crt_import(IntPtr certificate, ref Datum data, int format);
    [DllImport(TlsLibrary, CallingConvention = CallingConvention.Cdecl)] public static extern int gnutls_register_custom_url(IntPtr definition);
    [DllImport(TlsLibrary, CallingConvention = CallingConvention.Cdecl)] public static extern int gnutls_url_is_supported([MarshalAs(UnmanagedType.LPUTF8Str)] string url);
    [DllImport(TlsLibrary, CallingConvention = CallingConvention.Cdecl)] public static extern int gnutls_privkey_import_ext4(IntPtr key, IntPtr data, IntPtr signData, SignHash signHash, IntPtr decrypt, IntPtr deinit, KeyInfo info, uint flags);
    [DllImport(TlsLibrary, CallingConvention = CallingConvention.Cdecl)] public static extern int gnutls_privkey_init(out IntPtr key);
    [DllImport(TlsLibrary, CallingConvention = CallingConvention.Cdecl)] public static extern void gnutls_privkey_deinit(IntPtr key);
    [DllImport(TlsLibrary, CallingConvention = CallingConvention.Cdecl)] public static extern int gnutls_privkey_import_url(IntPtr key, [MarshalAs(UnmanagedType.LPUTF8Str)] string url, uint flags);
    [DllImport(TlsLibrary, CallingConvention = CallingConvention.Cdecl)] public static extern int gnutls_privkey_sign_hash2(IntPtr key, int algorithm, uint flags, ref Datum hash, out Datum signature);

    [DllImport(Library, CallingConvention = CallingConvention.Cdecl)] public static extern int openconnect_init_ssl();
    [DllImport(Library, CallingConvention = CallingConvention.Cdecl)] public static extern IntPtr openconnect_get_version();
    [DllImport(Library, CallingConvention = CallingConvention.Cdecl)] public static extern int openconnect_has_system_key_support();
    [DllImport(Library, CallingConvention = CallingConvention.Cdecl)] public static extern int openconnect_has_pkcs11_support();
    [DllImport(Library, CallingConvention = CallingConvention.Cdecl)] public static extern IntPtr openconnect_vpninfo_new(
        [MarshalAs(UnmanagedType.LPUTF8Str)] string agent, Validate validate, IntPtr config, FormCallback form, Progress progress, IntPtr data);
    [DllImport(Library, CallingConvention = CallingConvention.Cdecl)] public static extern void openconnect_vpninfo_free(IntPtr info);
    [DllImport(Library, CallingConvention = CallingConvention.Cdecl)] public static extern nuint openconnect_setup_cmd_pipe(IntPtr info);
    [DllImport(Library, CallingConvention = CallingConvention.Cdecl)] public static extern int openconnect_set_protocol(IntPtr info, [MarshalAs(UnmanagedType.LPUTF8Str)] string protocol);
    [DllImport(Library, CallingConvention = CallingConvention.Cdecl)] public static extern int openconnect_set_client_cert(IntPtr info, [MarshalAs(UnmanagedType.LPUTF8Str)] string cert, IntPtr key);
    [DllImport(Library, CallingConvention = CallingConvention.Cdecl)] public static extern int openconnect_parse_url(IntPtr info, [MarshalAs(UnmanagedType.LPUTF8Str)] string url);
    [DllImport(Library, CallingConvention = CallingConvention.Cdecl)] public static extern int openconnect_obtain_cookie(IntPtr info);
    [DllImport(Library, CallingConvention = CallingConvention.Cdecl)] public static extern IntPtr openconnect_get_cookie(IntPtr info);
    [DllImport(Library, CallingConvention = CallingConvention.Cdecl)] public static extern IntPtr openconnect_get_dnsname(IntPtr info);
    [DllImport(Library, CallingConvention = CallingConvention.Cdecl)] public static extern IntPtr openconnect_get_urlpath(IntPtr info);
    [DllImport(Library, CallingConvention = CallingConvention.Cdecl)] public static extern int openconnect_get_port(IntPtr info);
    [DllImport(Library, CallingConvention = CallingConvention.Cdecl)] public static extern IntPtr openconnect_get_peer_cert_hash(IntPtr info);
    [DllImport(Library, CallingConvention = CallingConvention.Cdecl)] public static extern int openconnect_check_peer_cert_hash(IntPtr info, [MarshalAs(UnmanagedType.LPUTF8Str)] string hash);
    [DllImport(Library, CallingConvention = CallingConvention.Cdecl)] public static extern int openconnect_set_option_value(IntPtr option, [MarshalAs(UnmanagedType.LPUTF8Str)] string value);
    [DllImport(Library, CallingConvention = CallingConvention.Cdecl)] public static extern int openconnect_set_cookie(IntPtr info, [MarshalAs(UnmanagedType.LPUTF8Str)] string cookie);
    [DllImport(Library, CallingConvention = CallingConvention.Cdecl)] public static extern int openconnect_make_cstp_connection(IntPtr info);
    [DllImport(Library, CallingConvention = CallingConvention.Cdecl)] public static extern int openconnect_setup_tun_device(IntPtr info, [MarshalAs(UnmanagedType.LPUTF8Str)] string script, [MarshalAs(UnmanagedType.LPUTF8Str)] string name);
    [DllImport(Library, CallingConvention = CallingConvention.Cdecl)] public static extern int openconnect_setup_dtls(IntPtr info, int period);
    [DllImport(Library, CallingConvention = CallingConvention.Cdecl)] public static extern int openconnect_mainloop(IntPtr info, int reconnectTimeout, int reconnectInterval);
}
