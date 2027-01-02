namespace AdaletVPN.Core;

// Inspect only native printf templates, never printf arguments or formatted logs.
// Keep a fixed public error code; certificate identities, passwords, PINs and
// session cookies are never retained or displayed as diagnostic output.
public sealed class NativeFailureHints
{
    private int priority;
    public string? Code { get; private set; }

    public void Observe(string template)
    {
        var (code, rank) = template switch
        {
            var t when t.StartsWith("Error loading certificate from system store", StringComparison.Ordinal)
                || t.StartsWith("Error loading system certificate", StringComparison.Ordinal)
                || t.StartsWith("Loading certificate failed", StringComparison.Ordinal) => ("windows_certificate_load", 3),
            var t when t.StartsWith("Error importing system key", StringComparison.Ordinal)
                || t.StartsWith("Error initialising private key", StringComparison.Ordinal) => ("windows_key_access", 3),
            var t when t.StartsWith("SSL connection failure", StringComparison.Ordinal)
                || t.StartsWith("SSL negotiation with", StringComparison.Ordinal) => ("tls_handshake", 2),
            var t when t.StartsWith("Failed to connect to", StringComparison.Ordinal)
                || t.StartsWith("getaddrinfo failed", StringComparison.Ordinal) => ("network_connect", 1),
            _ => ((string?)null, 0)
        };
        if (code is not null && rank > priority) { Code = code; priority = rank; }
    }
}
