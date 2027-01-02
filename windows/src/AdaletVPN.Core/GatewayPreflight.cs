using System.Net.Sockets;

namespace AdaletVPN.Core;

public static class GatewayPreflight
{
    public static readonly TimeSpan Timeout = TimeSpan.FromSeconds(5);

    public static Task CheckAsync(CancellationToken token) => CheckAsync(ConnectTcpAsync, Timeout, token);

    internal static async Task CheckAsync(Func<string, int, CancellationToken, Task> probe,
        TimeSpan timeout, CancellationToken token)
    {
        token.ThrowIfCancellationRequested();
        var gateway = new Uri(EndpointPolicy.Gateway);
        using var deadline = CancellationTokenSource.CreateLinkedTokenSource(token);
        deadline.CancelAfter(timeout);
        try
        {
            // A single deadline covers DNS resolution and TCP connection. No TLS,
            // certificate, PIN or password is sent by this reachability check.
            await probe(gateway.Host, gateway.Port, deadline.Token).WaitAsync(deadline.Token);
            token.ThrowIfCancellationRequested();
            deadline.Token.ThrowIfCancellationRequested();
        }
        catch (OperationCanceledException) when (!token.IsCancellationRequested)
        {
            throw new VpnException("server_unreachable");
        }
        catch (Exception error) when (error is SocketException or IOException)
        {
            token.ThrowIfCancellationRequested();
            throw new VpnException("server_unreachable");
        }
    }

    private static async Task ConnectTcpAsync(string host, int port, CancellationToken token)
    {
        using var tcp = new TcpClient();
        await tcp.ConnectAsync(host, port, token);
    }
}
