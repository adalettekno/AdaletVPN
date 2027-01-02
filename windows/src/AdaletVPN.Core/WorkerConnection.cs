using System.ComponentModel;
using System.Diagnostics;
using System.IO.Pipes;
using System.Runtime.InteropServices;
using Microsoft.Win32.SafeHandles;

namespace AdaletVPN.Core;

public sealed class WorkerConnection : IAsyncDisposable
{
    private readonly NamedPipeServerStream pipe;
    private readonly Process process;
    private readonly bool elevated;
    private readonly SemaphoreSlim writes = new(1);
    private bool cardRequestMayHaveStarted;
    private bool disposed;
    public bool HasExited => process.HasExited;

    private WorkerConnection(NamedPipeServerStream pipe, Process process, bool elevated)
    { this.pipe = pipe; this.process = process; this.elevated = elevated; }

    public static async Task<WorkerConnection> StartAsync(WorkerRequest request, bool elevated, CancellationToken token)
    {
        var name = "AdaletVPN-" + Guid.NewGuid().ToString("N");
        var pipe = PrivatePipe.CreateServer(name);
        Process? process = null;
        WorkerConnection? connection = null;
        try
        {
            var info = new ProcessStartInfo(NativeFiles.WorkerPath)
            {
                UseShellExecute = elevated, CreateNoWindow = !elevated,
                WorkingDirectory = AppContext.BaseDirectory, WindowStyle = ProcessWindowStyle.Hidden
            };
            if (elevated) info.Verb = "runas";
            info.ArgumentList.Add("--pipe"); info.ArgumentList.Add(name);
            info.ArgumentList.Add("--parent"); info.ArgumentList.Add(Environment.ProcessId.ToString());
            process = Process.Start(info) ?? throw new VpnException("ipc");
            connection = new(pipe, process, elevated);
            using var timeout = CancellationTokenSource.CreateLinkedTokenSource(token);
            timeout.CancelAfter(TimeSpan.FromSeconds(45));
            await pipe.WaitForConnectionAsync(timeout.Token);
            if (!GetNamedPipeClientProcessId(pipe.SafePipeHandle, out var peer) || peer != process.Id)
                throw new VpnException("ipc");
            // A complete request fits in the pipe buffer. Once identity has been
            // verified, do not cancel halfway through handing ownership to a helper.
            token.ThrowIfCancellationRequested();
            connection.cardRequestMayHaveStarted = request.Operation is "list-akis" or "check-akis" or "authenticate";
            await connection.SendAsync(request);
            return connection;
        }
        catch (Win32Exception error) when (error.NativeErrorCode == 1223)
        {
            pipe.Dispose(); process?.Dispose(); throw new VpnException("elevation_cancelled");
        }
        catch
        {
            // No request has been accepted before identity verification. Closing the pipe
            // makes a late helper exit without touching the network.
            pipe.Dispose();
            if (connection is not null) await connection.DisposeAsync();
            else process?.Dispose();
            throw;
        }
    }

    public Task<WorkerReply> ReadAsync(CancellationToken token = default) => Wire.ReadAsync<WorkerReply>(pipe, token);
    public async Task SendAsync(WorkerRequest request, CancellationToken token = default)
    {
        await writes.WaitAsync(token);
        try { await Wire.WriteAsync(pipe, request, token); }
        finally { writes.Release(); }
    }

    public async Task StopAsync()
    {
        if (process.HasExited) { CheckExit(); return; }
        try
        {
            using var sendTimeout = new CancellationTokenSource(TimeSpan.FromSeconds(3));
            await SendAsync(new() { Operation = "cancel" }, sendTimeout.Token);
        }
        catch (Exception error) when (error is IOException or ObjectDisposedException or OperationCanceledException) { }
        using var timeout = new CancellationTokenSource(TimeSpan.FromSeconds(20));
        try { await process.WaitForExitAsync(timeout.Token); }
        catch (OperationCanceledException)
        {
            if (elevated) throw new VpnException("cleanup");
            process.Kill(entireProcessTree: true);
            await process.WaitForExitAsync();
            if (cardRequestMayHaveStarted) throw new VpnException("card_cleanup");
        }
        CheckExit();
    }

    private void CheckExit()
    {
        // 0 = success, 1 = handled error after native disposal, 2 = rejected before
        // native work. A crash or an explicit cleanup failure must never look clean.
        ValidateExitCode(process.ExitCode, elevated, cardRequestMayHaveStarted);
    }

    internal static void ValidateExitCode(int code, bool elevated, bool cardAccess)
    {
        if (cardAccess && code is not (0 or 1 or 2)) throw new VpnException("card_cleanup");
        if (elevated && code is not (0 or 1 or 2)) throw new VpnException("cleanup");
    }

    public async ValueTask DisposeAsync()
    {
        if (disposed) return;
        // Keep the handle usable if an elevated helper cannot confirm cleanup.
        try { await StopAsync(); }
        catch when (cardRequestMayHaveStarted && !elevated)
        {
            // A failed/forced stop must never permit a subsequent card login.
            disposed = true;
            pipe.Dispose(); process.Dispose(); writes.Dispose();
            throw new VpnException("card_cleanup");
        }
        disposed = true;
        pipe.Dispose(); process.Dispose(); writes.Dispose();
    }

    [DllImport("kernel32.dll", SetLastError = true)]
    [return: MarshalAs(UnmanagedType.Bool)]
    private static extern bool GetNamedPipeClientProcessId(SafePipeHandle pipe, out int processId);
}

public sealed class VpnClient
{
    private readonly Func<CancellationToken, Task> checkServer;
    private readonly Func<bool> nativeReady;

    public VpnClient() : this(GatewayPreflight.CheckAsync, () => NativeFiles.Ready) { }

    internal VpnClient(Func<CancellationToken, Task> checkServer, Func<bool> nativeReady)
    {
        this.checkServer = checkServer;
        this.nativeReady = nativeReady;
    }

    private WorkerConnection? tunnel;
    public bool NeedsCleanup => tunnel is not null;
    public event Action? ConnectionLost;
    private Task? monitor;
    private bool stopping;
    private readonly SemaphoreSlim disconnectLock = new(1);

    public async Task ConnectAsync(CertificateInfo certificate, Credentials credentials,
        Action<ConnectionState> stateChanged, CancellationToken token)
    {
        if (tunnel is not null) throw new VpnException("cleanup");
        credentials.Validate();
        if (!nativeReady()) throw new VpnException("native_missing");
        stateChanged(ConnectionState.CheckingServer);
        await checkServer(token);
        token.ThrowIfCancellationRequested();
        // The worker revalidates the selected card before using the PIN. Do not
        // start it (or its authentication timer) until the TCP probe succeeds.
        stateChanged(ConnectionState.Authenticating);
        token.ThrowIfCancellationRequested();
        VpnSession? session = null;
        using var authTimeout = CancellationTokenSource.CreateLinkedTokenSource(token);
        authTimeout.CancelAfter(TimeSpan.FromSeconds(120));
        try
        {
            await using (var auth = await WorkerConnection.StartAsync(new()
            { Operation = "authenticate", Thumbprint = certificate.Thumbprint, Credentials = credentials }, false, authTimeout.Token))
            {
                var reply = await auth.ReadAsync(authTimeout.Token);
                if (reply.Kind != "session" || reply.Session is null) throw new VpnException(reply.Code);
                session = reply.Session;
                session.Validate();
            }
            token.ThrowIfCancellationRequested();
            stateChanged(ConnectionState.Connecting);
            using var tunnelTimeout = CancellationTokenSource.CreateLinkedTokenSource(token);
            tunnelTimeout.CancelAfter(TimeSpan.FromSeconds(90));
            tunnel = await WorkerConnection.StartAsync(new() { Operation = "tunnel", Session = session }, true, tunnelTimeout.Token);
            var ready = await tunnel.ReadAsync(tunnelTimeout.Token);
            if (ready.Kind != "connected") throw new VpnException(ready.Code);
            stopping = false;
            monitor = MonitorAsync(tunnel);
        }
        catch
        {
            if (tunnel is not null) await DisconnectAsync();
            throw;
        }
        finally { session?.Clear(); }
    }

    private async Task MonitorAsync(WorkerConnection connection)
    {
        try { await connection.ReadAsync(); }
        catch (Exception error) when (error is IOException or VpnException or ObjectDisposedException) { }
        if (!stopping) ConnectionLost?.Invoke();
    }

    public async Task DisconnectAsync()
    {
        await disconnectLock.WaitAsync();
        try
        {
            stopping = true;
            if (tunnel is null) return;
            await tunnel.DisposeAsync();
            if (monitor is not null) await monitor;
            monitor = null;
            tunnel = null;
        }
        finally { disconnectLock.Release(); }
    }
}
