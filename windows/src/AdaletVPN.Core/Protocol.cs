using System.Buffers.Binary;
using System.Text.Json;

namespace AdaletVPN.Core;

public sealed class WorkerRequest
{
    public string Operation { get; set; } = "";
    public string Thumbprint { get; set; } = "";
    public Credentials? Credentials { get; set; }
    public VpnSession? Session { get; set; }
}

public sealed class WorkerReply
{
    public string Kind { get; set; } = "";
    public string Code { get; set; } = "";
    public VpnSession? Session { get; set; }
    public string Version { get; set; } = "";
    public bool SupportsPkcs11 { get; set; }
    public CertificateInfo[]? Certificates { get; set; }
}

// Bounded, length-prefixed UTF-8 messages. No secrets in argv, environment or log output.
public static class Wire
{
    private const int MaximumBytes = 32768;
    public static async Task WriteAsync<T>(Stream stream, T value, CancellationToken token = default)
    {
        var bytes = JsonSerializer.SerializeToUtf8Bytes(value);
        try
        {
            if (bytes.Length > MaximumBytes) throw new VpnException("ipc");
            var header = new byte[4];
            BinaryPrimitives.WriteInt32LittleEndian(header, bytes.Length);
            await stream.WriteAsync(header, token);
            await stream.WriteAsync(bytes, token);
            await stream.FlushAsync(token);
        }
        finally { System.Security.Cryptography.CryptographicOperations.ZeroMemory(bytes); }
    }

    public static async Task<T> ReadAsync<T>(Stream stream, CancellationToken token = default)
    {
        var header = new byte[4];
        await stream.ReadExactlyAsync(header, token);
        var size = BinaryPrimitives.ReadInt32LittleEndian(header);
        if (size is <= 0 or > MaximumBytes) throw new VpnException("ipc");
        var bytes = new byte[size];
        try
        {
            await stream.ReadExactlyAsync(bytes, token);
            return JsonSerializer.Deserialize<T>(bytes) ?? throw new VpnException("ipc");
        }
        catch (JsonException) { throw new VpnException("ipc"); }
        finally { System.Security.Cryptography.CryptographicOperations.ZeroMemory(bytes); }
    }
}
