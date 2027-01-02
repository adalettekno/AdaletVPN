using System.IO.Pipes;
using System.Runtime.InteropServices;
using System.Security.Principal;
using System.Text.RegularExpressions;
using AdaletVPN.Core;
using AdaletVPN.Worker;
using Microsoft.Win32.SafeHandles;

// This process never writes credentials, native progress output or errors to logs.
if (args.Length != 4 || args[0] != "--pipe" || args[2] != "--parent" ||
    !Regex.IsMatch(args[1], @"\AAdaletVPN-[0-9a-f]{32}\z") || !int.TryParse(args[3], out var parent)) return 2;

using var pipe = new NamedPipeClientStream(".", args[1], PipeDirection.InOut, PipeOptions.Asynchronous,
    TokenImpersonationLevel.Identification);
using var stop = new CancellationTokenSource();
try
{
    await pipe.ConnectAsync(30000);
    PrivatePipe.ValidateServerUser(pipe);
    if (!PipeIdentity.GetNamedPipeServerProcessId(pipe.SafePipeHandle, out var server) || server != parent) return 2;
    using var inputTimeout = new CancellationTokenSource(TimeSpan.FromSeconds(15));
    var request = await Wire.ReadAsync<WorkerRequest>(pipe, inputTimeout.Token);
    if (request.Operation == "probe")
    {
        await Wire.WriteAsync(pipe, new WorkerReply { Kind = "ready", Version = NativeEngine.Probe(), SupportsPkcs11 = NativeEngine.SupportsPkcs11 });
        return 0;
    }
    if (request.Operation == "self-test")
    {
        using (var engine = new NativeEngine(stop.Token)) { await stop.CancelAsync(); }
        await Wire.WriteAsync(pipe, new WorkerReply { Kind = "ready" });
        return 0;
    }
    if (request.Operation == "check-certificate")
    {
        NativeEngine.CheckCertificate(CertificateCatalog.Require(request.Thumbprint));
        await Wire.WriteAsync(pipe, new WorkerReply { Kind = "ready" });
        return 0;
    }
    if (request.Operation == "check-akis")
    {
        BridgeVerification.ReadOnlyAkis(request.Thumbprint);
        await Wire.WriteAsync(pipe, new WorkerReply { Kind = "ready" });
        return 0;
    }
    if (request.Operation == "list-akis")
    {
        var certificates = AkisCardSigner.ReadCertificates();
        await Wire.WriteAsync(pipe, new WorkerReply { Kind = "ready", Certificates = certificates });
        return 0;
    }
    if (request.Operation == "bridge-self-test")
    {
        BridgeVerification.Software();
        await Wire.WriteAsync(pipe, new WorkerReply { Kind = "ready" });
        return 0;
    }
    if (request.Operation is not ("authenticate" or "tunnel")) throw new VpnException("ipc");
    if (request.Operation == "authenticate")
    {
        if (request.Credentials is null || request.Session is not null) throw new VpnException("ipc");
        request.Credentials.Validate();
    }
    if (request.Operation == "tunnel")
    {
        using var identity = WindowsIdentity.GetCurrent();
        if (!new WindowsPrincipal(identity).IsInRole(WindowsBuiltInRole.Administrator)) throw new VpnException("tunnel_failed");
        request.Session?.Validate();
        if (request.Session is null || request.Credentials is not null) throw new VpnException("ipc");
    }
    using (var engine = new NativeEngine(stop.Token))
    {
        // EOF means the UI disappeared: stop the native operation and restore the network.
        var listen = ListenAsync(pipe, stop);
        try
        {
            if (request.Operation == "authenticate")
            {
                var session = await Task.Run(() => engine.Authenticate(request.Thumbprint, request.Credentials!));
                try { await Wire.WriteAsync(pipe, new WorkerReply { Kind = "session", Session = session }); }
                finally { session.Clear(); }
            }
            else
            {
                await Task.Run(() => engine.Tunnel(request.Session!, () =>
                    Wire.WriteAsync(pipe, new WorkerReply { Kind = "connected" }).GetAwaiter().GetResult()));
            }
        }
        finally
        {
            request.Credentials?.Dispose(); request.Session?.Clear();
            await stop.CancelAsync();
            try { await listen; } catch (OperationCanceledException) { }
        }
    }
    if (request.Operation == "tunnel") await Wire.WriteAsync(pipe, new WorkerReply { Kind = "disconnected" });
    return 0;
}
catch (Exception error)
{
    while (error is TypeInitializationException && error.InnerException is not null) error = error.InnerException;
    var code = error switch
    {
        VpnException vpn => vpn.Code,
        DllNotFoundException or BadImageFormatException or EntryPointNotFoundException => "native_load",
        OperationCanceledException => "timeout",
        _ => "auth_failed"
    };
    try
    {
        using var timeout = new CancellationTokenSource(TimeSpan.FromSeconds(2));
        await Wire.WriteAsync(pipe, new WorkerReply { Kind = "error", Code = code }, timeout.Token);
    }
    catch (Exception writeError) when (writeError is IOException or OperationCanceledException or InvalidOperationException) { }
    return code is "cleanup" or "card_cleanup" ? 3 : 1;
}

static async Task ListenAsync(Stream pipe, CancellationTokenSource stop)
{
    try
    {
        var command = await Wire.ReadAsync<WorkerRequest>(pipe, stop.Token);
        if (command.Operation != "cancel") throw new VpnException("ipc");
    }
    catch (Exception error) when (error is IOException or VpnException or OperationCanceledException) { }
    finally { await stop.CancelAsync(); }
}

internal static class PipeIdentity
{
    [DllImport("kernel32.dll", SetLastError = true)]
    [return: MarshalAs(UnmanagedType.Bool)]
    internal static extern bool GetNamedPipeServerProcessId(SafePipeHandle pipe, out int processId);
}
