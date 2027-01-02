using System.Runtime.InteropServices;
using AdaletVPN.Core;
using static AdaletVPN.Worker.NativeMethods;

namespace AdaletVPN.Worker;

internal sealed class NativeEngine : IDisposable
{
    private readonly IntPtr info;
    private readonly nuint commandSocket;
    private readonly CancellationToken token;
    private readonly CancellationTokenRegistration cancellation;
    private readonly Validate validate;
    private readonly FormCallback form;
    private readonly Progress progress;
    private string failure = "auth_failed";
    private Credentials? credentials;
    private string? expectedFingerprint;
    private readonly AuthFormPolicy policy = new();
    private readonly NativeFailureHints hints = new();
    private ICardSigner? cardSigner;
    private Pkcs11TlsBridge? cardBridge;
    private bool disposing, cleanupFailed, disposed;

    public static string Probe()
    {
        if (openconnect_init_ssl() != 0) throw new VpnException("native_load");
        if (openconnect_has_system_key_support() == 0) throw new VpnException("system_keys");
        return Text(openconnect_get_version());
    }
    public static bool SupportsPkcs11 => openconnect_has_pkcs11_support() != 0;

    public NativeEngine(CancellationToken token)
    {
        this.token = token;
        Probe();
        validate = ValidatePeer;
        form = AnswerForm;
        // Do not format or retain native printf output. An error during teardown
        // still prevents a false claim that network cleanup succeeded.
        progress = (_, level, template) =>
        {
            if (disposing && level == 0) cleanupFailed = true;
            else if (level == 0) hints.Observe(Text(template));
        };
        info = openconnect_vpninfo_new("AdaletVPN", validate, IntPtr.Zero, form, progress, IntPtr.Zero);
        if (info == IntPtr.Zero) throw new VpnException("native_load");
        commandSocket = openconnect_setup_cmd_pipe(info);
        if (commandSocket == nuint.MaxValue)
        { openconnect_vpninfo_free(info); throw new VpnException("native_load"); }
        cancellation = token.Register(() => send(commandSocket, [(byte)'x'], 1, 0));
        try { Check(openconnect_set_protocol(info, "anyconnect")); }
        catch { Dispose(); throw; }
    }

    public static void CheckCertificate(CertificateInfo certificate)
    {
        Probe();
        if (gnutls_x509_crt_init(out var context) < 0) throw new VpnException("native_load");
        try
        {
            // Only import the public certificate. Do not import the private key,
            // request login, contact a server or invoke a card signing operation.
            if (gnutls_x509_crt_import_url(context, certificate.CertificateUri, 0) < 0)
                throw new VpnException("windows_certificate_load");
            nuint size = 0;
            _ = gnutls_x509_crt_export(context, 0, null, ref size); // DER output, size query.
            if (size is 0 or > 65536) throw new VpnException("windows_certificate_load");
            var der = new byte[checked((int)size)];
            if (gnutls_x509_crt_export(context, 0, der, ref size) < 0 || size > (nuint)der.Length)
                throw new VpnException("windows_certificate_load");
            var thumbprint = Convert.ToHexString(System.Security.Cryptography.SHA1.HashData(der.AsSpan(0, checked((int)size))));
            if (!thumbprint.Equals(certificate.Thumbprint, StringComparison.OrdinalIgnoreCase))
                throw new VpnException("windows_certificate_load");
        }
        finally { gnutls_x509_crt_deinit(context); }
    }

    public VpnSession Authenticate(string thumbprint, Credentials supplied)
    {
        credentials = supplied;
        try
        {
            cardSigner = new AkisCardSigner(thumbprint, supplied.Pin,
                () => EndpointPolicy.IsAllowedHost(Text(openconnect_get_dnsname(info)), openconnect_get_port(info)), token);
            cardBridge = new Pkcs11TlsBridge(cardSigner);
            Check(openconnect_set_client_cert(info, cardBridge.Uri, IntPtr.Zero));
            Check(openconnect_parse_url(info, EndpointPolicy.Gateway));
            Check(openconnect_obtain_cookie(info));
            RequireEndpoint();
            // Card signatures are supplied directly through PKCS#11. Windows key
            // providers and their PIN dialogs are never used by this auth process.
            var session = new VpnSession
            {
                Cookie = Text(openconnect_get_cookie(info)),
                Gateway = "https://" + Text(openconnect_get_dnsname(info)) + "/" + Text(openconnect_get_urlpath(info)).TrimStart('/'),
                Fingerprint = Text(openconnect_get_peer_cert_hash(info))
            };
            session.Validate();
            return session;
        }
        finally { credentials = null; }
    }

    public void Tunnel(VpnSession session, Action connected)
    {
        failure = "tunnel_failed";
        session.Validate();
        expectedFingerprint = session.Fingerprint;
        Check(openconnect_parse_url(info, session.Gateway));
        Check(openconnect_set_cookie(info, session.Cookie));
        session.Clear();
        Check(openconnect_make_cstp_connection(info));
        RequireEndpoint();
        // Enforce the exact certificate from the independently authenticated session,
        // even when the new connection's certificate passes the system trust checks.
        if (openconnect_check_peer_cert_hash(info, expectedFingerprint) != 0) throw new VpnException("untrusted_server");
        if (!File.Exists(NativeFiles.ScriptPath)) throw new VpnException("native_missing");
        // OpenConnect invokes cscript itself and quotes the path. A private name
        // prevents reuse of another VPN client's existing network adapter.
        Check(openconnect_setup_tun_device(info, NativeFiles.ScriptPath, "AdaletVPN-" + Environment.ProcessId));
        _ = openconnect_setup_dtls(info, 60); // TLS remains available if UDP is blocked.
        token.ThrowIfCancellationRequested();
        connected();
        var result = openconnect_mainloop(info, 0, 1);
        if (!token.IsCancellationRequested) throw new VpnException(result == 0 ? "connection_lost" : "tunnel_failed");
    }

    private int ValidatePeer(IntPtr _, IntPtr reason)
    {
        // A tunnel may accept only the exact peer authenticated earlier; the auth
        // process always rejects certificates that fail normal TLS verification.
        if (expectedFingerprint is not null && openconnect_check_peer_cert_hash(info, expectedFingerprint) == 0) return 0;
        failure = "untrusted_server";
        return -1;
    }

    private void RequireEndpoint()
    {
        if (!EndpointPolicy.IsAllowedHost(Text(openconnect_get_dnsname(info)), openconnect_get_port(info)))
            throw new VpnException("unexpected_server");
    }

    private int AnswerForm(IntPtr _, IntPtr pointer)
    {
        try
        {
            token.ThrowIfCancellationRequested();
            RequireEndpoint();
            if (credentials is null) throw new VpnException("unsupported_form");
            var data = Marshal.PtrToStructure<Form>(pointer);
            var options = new List<(string Name, int Type, IntPtr Pointer)>();
            var current = data.Options;
            var visited = new HashSet<IntPtr>();
            while (current != IntPtr.Zero)
            {
                if (!visited.Add(current) || visited.Count > 32) throw new VpnException("unsupported_form");
                var option = Marshal.PtrToStructure<Option>(current);
                if ((option.Flags & 1) == 0 && option.Type != 4) options.Add((Text(option.Name), option.Type, current));
                current = option.Next;
            }
            var answers = policy.Answer(Text(data.AuthId), Text(data.Error).Length > 0,
                Text(data.Banner), options.Select(o => (o.Name, o.Type)).ToArray(), credentials);
            foreach (var option in options)
                Check(openconnect_set_option_value(option.Pointer, answers[option.Name]));
            return 0;
        }
        catch (VpnException error) { failure = error.Code; return -1; }
        catch (OperationCanceledException) { return 1; }
        catch { failure = "unsupported_form"; return -1; }
    }

    private void Check(int result)
    {
        token.ThrowIfCancellationRequested();
        if (result != 0)
        {
            if (failure == "auth_failed" && cardBridge?.FailureCode is { } code) throw new VpnException(code);
            throw new VpnException(failure == "auth_failed" ? hints.Code ?? failure : failure);
        }
    }

    public void Dispose()
    {
        if (disposed) return;
        disposed = true;
        cancellation.Dispose();
        disposing = true;
        try { openconnect_vpninfo_free(info); }
        finally { cardSigner?.Dispose(); }
        GC.KeepAlive(validate); GC.KeepAlive(form); GC.KeepAlive(progress);
        if (cleanupFailed) throw new VpnException("cleanup");
    }
}
