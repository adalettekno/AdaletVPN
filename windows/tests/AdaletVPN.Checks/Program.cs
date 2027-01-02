using System.Buffers.Binary;
using System.Security.Cryptography;
using System.Security.Cryptography.X509Certificates;
using System.Formats.Asn1;
using System.IO.Pipes;
using System.Net.Sockets;
using System.Security.AccessControl;
using System.Security.Principal;
using AdaletVPN.Core;

var tests = new List<(string Name, Func<Task> Run)>();
void Test(string name, Action run) => tests.Add((name, () => { run(); return Task.CompletedTask; }));
void AsyncTest(string name, Func<Task> run) => tests.Add((name, run));
void Assert(bool condition) { if (!condition) throw new Exception("Assertion failed"); }
void Reject(string code, Action action)
{
    try { action(); } catch (VpnException error) when (error.Code == code) { return; }
    throw new Exception("Expected rejection: " + code);
}
Credentials Credentials() => new() { Username = "ab123", Password = "test-password", Pin = "test-pin" };
VpnSession Session() => new() { Gateway = EndpointPolicy.Gateway, Cookie = "test-session", Fingerprint = "pin-sha256:" + Convert.ToBase64String(new byte[32]) };

Test("Card reads are allowed only when the VPN is idle or has failed cleanly", () =>
{
    foreach (var state in Enum.GetValues<ConnectionState>())
        Assert(CardAccessCoordinator.AllowsRead(state) == (state is ConnectionState.Disconnected or ConnectionState.Error));
});
AsyncTest("Connection waits for active card scan cleanup and blocks all further reads", async () =>
{
    var gate = new CardAccessCoordinator();
    var release = new TaskCompletionSource(TaskCreationOptions.RunContinuationsAsynchronously);
    var scan = gate.TryRunAsync(() => release.Task);
    var drain = gate.PauseAndDrainAsync();
    Assert(gate.IsPaused && !drain.IsCompleted);
    Assert(!await gate.TryRunAsync(() => throw new Exception("Overlapping card read")));
    release.SetResult();
    Assert(await scan);
    await drain;
    // Connected: periodic, manual and readiness-triggered reads all use the gate.
    for (var i = 0; i < 3; i++) Assert(!await gate.TryRunAsync(() => throw new Exception("Card read while VPN connected")));
    gate.Resume();
    Assert(await gate.TryRunAsync(() => Task.CompletedTask));
});
AsyncTest("Concurrent manual and periodic reads cannot overlap", async () =>
{
    var gate = new CardAccessCoordinator();
    var release = new TaskCompletionSource(TaskCreationOptions.RunContinuationsAsynchronously);
    var readiness = gate.TryRunAsync(() => release.Task);
    Assert(!await gate.TryRunAsync(() => throw new Exception("Second worker")));
    release.SetResult();
    Assert(await readiness);
    Assert(await gate.TryRunAsync(() => Task.CompletedTask));
});
AsyncTest("Cancelling connection does not prematurely reopen the card gate", async () =>
{
    var gate = new CardAccessCoordinator();
    var release = new TaskCompletionSource(TaskCreationOptions.RunContinuationsAsynchronously);
    using var cancel = new CancellationTokenSource();
    var scan = gate.TryRunAsync(() => release.Task);
    var drain = gate.PauseAndDrainAsync();
    cancel.Cancel();
    Assert(!drain.IsCompleted && gate.IsPaused);
    Assert(!await gate.TryRunAsync(() => throw new Exception("Read during cancelled drain")));
    release.SetResult(); Assert(await scan); await drain;
    Assert(cancel.IsCancellationRequested && gate.IsPaused);
    gate.Resume();
    Assert(await gate.TryRunAsync(() => Task.CompletedTask));
});
AsyncTest("Unverified card cleanup fails closed and blocks the next authentication", async () =>
{
    var gate = new CardAccessCoordinator();
    var release = new TaskCompletionSource(TaskCreationOptions.RunContinuationsAsynchronously);
    var scan = gate.TryRunAsync(() => release.Task);
    var drain = gate.PauseAndDrainAsync();
    release.SetException(new VpnException("card_cleanup"));
    try { await scan; throw new Exception("Expected cleanup error"); }
    catch (VpnException error) when (error.Code == "card_cleanup") { }
    try { await drain; throw new Exception("Expected blocked authentication"); }
    catch (VpnException error) when (error.Code == "card_cleanup") { }
    gate.Resume();
    Assert(gate.IsFaulted && gate.IsPaused && !await gate.TryRunAsync(() => throw new Exception("Access after uncertain cleanup")));
});
AsyncTest("A normal missing-card error does not permanently block another scan", async () =>
{
    var gate = new CardAccessCoordinator();
    try { await gate.TryRunAsync(() => Task.FromException(new VpnException("card_scan"))); }
    catch (VpnException error) when (error.Code == "card_scan") { }
    Assert(!gate.IsFaulted && await gate.TryRunAsync(() => Task.CompletedTask));
});
Test("Unclean card helper exit is distinct from tunnel cleanup and cannot look successful", () =>
{
    foreach (var code in new[] { 0, 1, 2 }) WorkerConnection.ValidateExitCode(code, false, true);
    foreach (var code in new[] { 3, -1, 255 }) Reject("card_cleanup", () => WorkerConnection.ValidateExitCode(code, false, true));
    Reject("cleanup", () => WorkerConnection.ValidateExitCode(3, true, false));
});

AsyncTest("Server preflight uses only the fixed UYAP HTTPS endpoint and five-second budget", async () =>
{
    Assert(GatewayPreflight.Timeout == TimeSpan.FromSeconds(5));
    var calls = 0;
    await GatewayPreflight.CheckAsync((host, port, token) =>
    {
        Assert(host == "vpn.uyap.gov.tr" && port == 443 && token.CanBeCanceled);
        calls++;
        return Task.CompletedTask;
    }, GatewayPreflight.Timeout, CancellationToken.None);
    Assert(calls == 1);
});
AsyncTest("DNS and TCP errors return only the fixed server-access message", async () =>
{
    foreach (var error in new[] { SocketError.HostNotFound, SocketError.ConnectionRefused, SocketError.NetworkUnreachable })
    {
        try
        {
            await GatewayPreflight.CheckAsync((_, _, _) => Task.FromException(new SocketException((int)error)),
                GatewayPreflight.Timeout, CancellationToken.None);
        }
        catch (VpnException failure) when (failure.Code == "server_unreachable")
        {
            Assert(failure.Message == "UYAP VPN sunucusuna erişilemiyor. İnternet bağlantınızı kontrol ediniz. UYAP sistemlerinde geçici kesinti veya bakım çalışması olabilir.");
            continue;
        }
        throw new Exception("Expected server_unreachable");
    }
});
AsyncTest("Server preflight deadline cancels the pending probe", async () =>
{
    CancellationToken observed = default;
    try
    {
        await GatewayPreflight.CheckAsync((_, _, token) =>
        {
            observed = token;
            return Task.Delay(System.Threading.Timeout.InfiniteTimeSpan, token);
        }, TimeSpan.FromMilliseconds(30), CancellationToken.None);
    }
    catch (VpnException failure) when (failure.Code == "server_unreachable")
    { Assert(observed.IsCancellationRequested); return; }
    throw new Exception("Expected server timeout");
});
AsyncTest("Server preflight cancellation is not misreported as server failure", async () =>
{
    using var cancel = new CancellationTokenSource();
    try
    {
        await GatewayPreflight.CheckAsync((_, _, token) =>
        {
            cancel.Cancel();
            return Task.Delay(System.Threading.Timeout.InfiniteTimeSpan, token);
        }, GatewayPreflight.Timeout, cancel.Token);
    }
    catch (OperationCanceledException) when (cancel.IsCancellationRequested) { return; }
    throw new Exception("Expected caller cancellation");
});
AsyncTest("Unreachable server prevents authentication, helper startup and tunnel cleanup", async () =>
{
    using var credentials = Credentials();
    var certificate = new CertificateInfo(new string('A', 40), "Test", "Test", DateTime.Now, DateTime.Now.AddDays(1), "", "");
    var states = new List<ConnectionState>();
    var client = new VpnClient(_ => Task.FromException(new VpnException("server_unreachable")), () => true);
    try { await client.ConnectAsync(certificate, credentials, states.Add, CancellationToken.None); }
    catch (VpnException failure) when (failure.Code == "server_unreachable")
    { Assert(states.SequenceEqual(new[] { ConnectionState.CheckingServer }) && !client.NeedsCleanup); return; }
    throw new Exception("Expected failed preflight");
});
AsyncTest("Successful preflight precedes authentication; cancel before starting worker", async () =>
{
    using var credentials = Credentials();
    using var cancel = new CancellationTokenSource();
    var certificate = new CertificateInfo(new string('A', 40), "Test", "Test", DateTime.Now, DateTime.Now.AddDays(1), "", "");
    var states = new List<ConnectionState>();
    var client = new VpnClient(_ =>
    {
        Assert(states.SequenceEqual(new[] { ConnectionState.CheckingServer }));
        return Task.CompletedTask;
    }, () => true);
    try
    {
        await client.ConnectAsync(certificate, credentials, state =>
        {
            states.Add(state);
            if (state == ConnectionState.Authenticating) cancel.Cancel();
        }, cancel.Token);
    }
    catch (OperationCanceledException) when (cancel.IsCancellationRequested)
    { Assert(states.SequenceEqual(new[] { ConnectionState.CheckingServer, ConnectionState.Authenticating }) && !client.NeedsCleanup); return; }
    throw new Exception("Expected cancellation before authentication worker");
});

Test("UYAP endpoints accepted", () =>
{
    foreach (var host in new[] { "vpn.uyap.gov.tr", "vpn1.uyap.gov.tr", "vpn2.uyap.gov.tr" })
        Assert(EndpointPolicy.IsAllowed("https://" + host + "/session"));
});
Test("Foreign endpoints and credentials in URL rejected", () =>
{
    foreach (var address in new[] { "http://vpn.uyap.gov.tr", "https://vpn.uyap.gov.tr.attacker.example", "https://vpn3.uyap.gov.tr",
        "https://vpn.uyap.gov.tr:444", "https://user@vpn.uyap.gov.tr", "https://vpn.uyap.gov.tr/?x=y", "https://vpn.uyap.gov.tr/#x",
        "https://vpn.uyap.gov.tr/%0d%0a", "https://vpn.uyap.gov.tr/%5cfoo", "https://vpn.uyap.gov.tr//other", "https://vpn.uyap.gov.tr/\n" })
        Assert(!EndpointPolicy.IsAllowed(address));
});
Test("Valid session accepted", () => Session().Validate());
Test("Malformed fingerprints rejected", () =>
{
    foreach (var fingerprint in new[] { "sha1:abcd", "pin-sha256:abcd", "pin-sha256:" + Convert.ToBase64String(new byte[31]), "pin-sha256:" + Convert.ToBase64String(new byte[32]) + "\n" })
    { var session = Session(); session.Fingerprint = fingerprint; Reject("untrusted_server", session.Validate); }
});
Test("Session cookie control characters rejected", () =>
{ var session = Session(); session.Cookie = "cookie\r\n"; Reject("unexpected_server", session.Validate); });
Test("Session cookie oversized rejected", () =>
{ var session = Session(); session.Cookie = new string('x', 16385); Reject("unexpected_server", session.Validate); });
Test("Credentials format and controls rejected", () =>
{
    using var credentials = Credentials();
    credentials.Username = "ab123\n"; Reject("credentials", credentials.Validate);
    credentials.Username = "ab"; Reject("credentials", credentials.Validate);
    credentials.Username = "ab123"; credentials.Pin = ""; Reject("credentials", credentials.Validate);
    credentials.Pin = "1234"; credentials.Password = "bad\0pass"; Reject("credentials", credentials.Validate);
});
Test("Credentials references cleared", () =>
{ var credentials = Credentials(); credentials.Dispose(); Assert(credentials.Username == "" && credentials.Password == "" && credentials.Pin == ""); });
Test("Secret objects do not stringify values", () =>
{ Assert(!Credentials().ToString().Contains("test-password")); Assert(!Session().ToString().Contains("test-session")); });
Test("PIN submitted once", () =>
{
    var policy = new AuthFormPolicy(); using var credentials = Credentials();
    var answer = policy.Answer("pkcs11_pin", false, "", [("pkcs11_pin", 2)], credentials);
    Assert(answer["pkcs11_pin"] == credentials.Pin);
    Reject("pin_rejected", () => policy.Answer("pkcs11_pin", false, "", [("pkcs11_pin", 2)], credentials));
});
Test("Low PIN attempts stop before submission", () =>
{
    var policy = new AuthFormPolicy(); using var credentials = Credentials();
    Reject("pin_warning", () => policy.Answer("pkcs11_pin", false, "Only a few tries left before locking!", [("pkcs11_pin", 2)], credentials));
});
Test("Rejected PIN never resubmitted", () =>
{ using var credentials = Credentials(); Reject("pin_rejected", () => new AuthFormPolicy().Answer("pkcs11_pin", true, "", [("pkcs11_pin", 2)], credentials)); });
Test("Unexpected PIN form rejected", () =>
{ using var credentials = Credentials(); Reject("unsupported_form", () => new AuthFormPolicy().Answer("pkcs11_pin", false, "", [("other", 2)], credentials)); });
Test("Login credentials submitted once", () =>
{
    var policy = new AuthFormPolicy(); using var credentials = Credentials();
    var answer = policy.Answer("main", false, "", [("password", 2), ("username", 1)], credentials);
    Assert(answer["username"] == credentials.Username && answer["password"] == credentials.Password);
    Reject("login_rejected", () => policy.Answer("main", false, "", [("username", 1), ("password", 2)], credentials));
});
Test("Unsupported authentication does not receive credentials", () =>
{ using var credentials = Credentials(); Reject("unsupported_form", () => new AuthFormPolicy().Answer("main", false, "", [("token", 2)], credentials)); });
Test("Duplicate fields rejected", () =>
{ using var credentials = Credentials(); Reject("unsupported_form", () => new AuthFormPolicy().Answer("main", false, "", [("username", 1), ("username", 1)], credentials)); });
Test("Malformed certificate identifier rejected before store access", () => Reject("certificate", () => CertificateCatalog.Require("../../other")));
Test("Remember preferences require explicit opt-in", () => Assert(!new Preferences().Remember && !new Preferences().RememberPin));
Test("OpenConnect URI uses Windows key identifier instead of certificate thumbprint", () =>
{
    using var rsa = RSA.Create(2048);
    var request = new CertificateRequest("CN=AdaletVPN offline test", rsa, HashAlgorithmName.SHA256, RSASignaturePadding.Pkcs1);
    var expectedId = new string('a', 40);
    request.CertificateExtensions.Add(new X509SubjectKeyIdentifierExtension(expectedId, false));
    using var certificate = request.CreateSelfSigned(DateTimeOffset.UtcNow.AddDays(-1), DateTimeOffset.UtcNow.AddDays(1));
    var actualId = WindowsCertificateKey.ReadIdentifier(certificate);
    Assert(actualId == expectedId);
    Assert(!actualId.Equals(certificate.Thumbprint, StringComparison.OrdinalIgnoreCase));
    var info = new CertificateInfo(certificate.Thumbprint, "Test", "Test", certificate.NotBefore, certificate.NotAfter, "", actualId);
    Assert(info.CertificateUri == "system:win:id=" + expectedId);
    Assert(info.Thumbprint == certificate.Thumbprint);
});
Test("Windows key identifier fallback works without SKI extension", () =>
{
    using var rsa = RSA.Create(2048);
    var request = new CertificateRequest("CN=AdaletVPN offline test without SKI", rsa, HashAlgorithmName.SHA256, RSASignaturePadding.Pkcs1);
    using var certificate = request.CreateSelfSigned(DateTimeOffset.UtcNow.AddDays(-1), DateTimeOffset.UtcNow.AddDays(1));
    var id = WindowsCertificateKey.ReadIdentifier(certificate);
    Assert(id.Length == 40 && !id.Equals(certificate.Thumbprint, StringComparison.OrdinalIgnoreCase));
});
Test("Missing Windows key identifier never falls back to thumbprint", () =>
{
    var info = new CertificateInfo(new string('b', 40), "Test", "Test", DateTime.UtcNow, DateTime.UtcNow.AddDays(1), "", "");
    Reject("windows_certificate_load", () => _ = info.CertificateUri);
});
Test("Native certificate loading error remains distinct from TLS failure", () =>
{
    var hints = new NativeFailureHints();
    hints.Observe("Error loading system certificate: %s\n");
    hints.Observe("SSL connection failure: %s\n");
    Assert(hints.Code == "windows_certificate_load");
});
Test("Native key, TLS and network errors have fixed public codes", () =>
{
    foreach (var (format, code) in new[] { ("Error importing system key %s: %s\n", "windows_key_access"),
        ("SSL connection failure: %s\n", "tls_handshake"), ("Failed to connect to %s\n", "network_connect") })
    { var hints = new NativeFailureHints(); hints.Observe(format); Assert(hints.Code == code); }
    var ignored = new NativeFailureHints(); ignored.Observe("unrecognized data test-pin test-password test-session"); Assert(ignored.Code is null);
});
AsyncTest("IPC session roundtrip", async () =>
{
    using var stream = new MemoryStream();
    await Wire.WriteAsync(stream, new WorkerReply { Kind = "session", Session = Session() });
    stream.Position = 0; var reply = await Wire.ReadAsync<WorkerReply>(stream);
    Assert(reply.Kind == "session"); reply.Session!.Validate();
});
Test("PKCS11 PIN is attempted only once", () =>
{
    var policy = new TokenPinPolicy(); policy.Begin(false, false, false, false, false);
    Reject("pin_rejected", () => policy.Begin(false, false, false, false, false));
});
Test("PKCS11 low remaining attempts and locked PIN stop before login", () =>
{
    Reject("pin_warning", () => new TokenPinPolicy().Begin(true, false, false, false, false));
    Reject("pin_warning", () => new TokenPinPolicy().Begin(false, true, false, false, false));
    Reject("pin_locked", () => new TokenPinPolicy().Begin(false, false, true, false, false));
    Reject("pin_change_required", () => new TokenPinPolicy().Begin(false, false, false, true, false));
    Reject("pin_protected_path", () => new TokenPinPolicy().Begin(false, false, false, false, true));
});
Test("RSA card input is correct SHA256 DigestInfo", () =>
{
    var hash = SHA256.HashData("AdaletVPN offline digest test"u8);
    var encoded = TokenSigningPolicy.PrepareRsaDigestInfo(6, hash);
    var reader = new AsnReader(encoded, AsnEncodingRules.DER);
    var sequence = reader.ReadSequence(); var algorithm = sequence.ReadSequence();
    Assert(algorithm.ReadObjectIdentifier() == "2.16.840.1.101.3.4.2.1"); algorithm.ReadNull(); algorithm.ThrowIfNotEmpty();
    Assert(sequence.ReadOctetString().AsSpan().SequenceEqual(hash)); sequence.ThrowIfNotEmpty(); reader.ThrowIfNotEmpty();
    Reject("sign_algorithm", () => TokenSigningPolicy.PrepareRsaDigestInfo(6, new byte[31]));
});
Test("EC card signature conversion verifies with real software public key", () =>
{
    using var key = ECDsa.Create(ECCurve.NamedCurves.nistP256);
    var hash = SHA256.HashData("AdaletVPN offline EC signature test"u8);
    var raw = key.SignHash(hash, DSASignatureFormat.IeeeP1363FixedFieldConcatenation);
    var der = TokenSigningPolicy.EncodeEcSignature(raw);
    Assert(key.VerifyHash(hash, der, DSASignatureFormat.Rfc3279DerSequence));
});
Test("Unsupported card signature algorithms are not advertised", () =>
{
    Assert(TokenSigningPolicy.Supports(1, 2048, 6)); Assert(!TokenSigningPolicy.Supports(1, 2048, 40));
    Assert(TokenSigningPolicy.Supports(4, 256, 37)); Assert(!TokenSigningPolicy.Supports(4, 256, 38));
    Reject("sign_algorithm", () => TokenSigningPolicy.ValidateEcHash(14, 31));
});
AsyncTest("IPC rejects oversized input before allocation", async () =>
{
    using var stream = new MemoryStream(); var header = new byte[4]; BinaryPrimitives.WriteInt32LittleEndian(header, int.MaxValue); stream.Write(header); stream.Position = 0;
    try { await Wire.ReadAsync<WorkerRequest>(stream); } catch (VpnException error) when (error.Code == "ipc") { return; }
    throw new Exception("Expected IPC rejection");
});
AsyncTest("IPC rejects truncated frames", async () =>
{
    using var stream = new MemoryStream(new byte[] { 10, 0, 0, 0, 123 });
    try { await Wire.ReadAsync<WorkerRequest>(stream); } catch (EndOfStreamException) { return; }
    throw new Exception("Expected EOF");
});
AsyncTest("IPC rejects malformed JSON", async () =>
{
    using var stream = new MemoryStream(new byte[] { 1, 0, 0, 0, 123 });
    try { await Wire.ReadAsync<WorkerRequest>(stream); } catch (VpnException error) when (error.Code == "ipc") { return; }
    throw new Exception("Expected JSON rejection");
});

AsyncTest("Card certificates can cross the private pipe without a Windows key ID", async () =>
{
    using var stream = new MemoryStream();
    var card = new CertificateInfo(new string('A', 40), "Test", "Test issuer",
        new DateTime(2025, 1, 1), new DateTime(2030, 1, 1), "", "");
    await Wire.WriteAsync(stream, new WorkerReply { Kind = "ready", Certificates = [card] });
    stream.Position = 0;
    var reply = await Wire.ReadAsync<WorkerReply>(stream);
    Assert(reply.Certificates is [var restored] && restored == card);
});

if (args.Contains("--integration"))
{
    AsyncTest("GnuTLS custom URL bridge signs and verifies RSA and EC offline", async () =>
    {
        using var timeout = new CancellationTokenSource(TimeSpan.FromSeconds(20));
        await using var worker = await WorkerConnection.StartAsync(new() { Operation = "bridge-self-test" }, false, timeout.Token);
        var reply = await worker.ReadAsync(timeout.Token);
        if (reply.Kind != "ready") throw new VpnException(reply.Code);
    });
    Test("Private pipe ACL grants only the current user SID", () =>
    {
        using var pipe = PrivatePipe.CreateServer("AdaletVPN-" + Guid.NewGuid().ToString("N"));
        using var identity = WindowsIdentity.GetCurrent();
        var security = pipe.GetAccessControl();
        Assert(identity.User!.Equals(security.GetOwner(typeof(SecurityIdentifier))));
        var rules = security.GetAccessRules(true, false, typeof(SecurityIdentifier));
        Assert(rules.Count == 1);
        Assert(rules.Cast<PipeAccessRule>().All(rule => rule.IdentityReference.Equals(identity.User) && rule.AccessControlType == AccessControlType.Allow));
    });
    AsyncTest("Native worker probe over private pipe", async () =>
    {
        using var timeout = new CancellationTokenSource(TimeSpan.FromSeconds(20));
        await using var worker = await WorkerConnection.StartAsync(new() { Operation = "probe" }, false, timeout.Token);
        var reply = await worker.ReadAsync(timeout.Token);
        Assert(reply.Kind == "ready" && !string.IsNullOrWhiteSpace(reply.Version));
    });
    AsyncTest("Worker rejects unsupported operation", async () =>
    {
        using var timeout = new CancellationTokenSource(TimeSpan.FromSeconds(10));
        await using var worker = await WorkerConnection.StartAsync(new() { Operation = "unknown" }, false, timeout.Token);
        var reply = await worker.ReadAsync(timeout.Token);
        Assert(reply.Kind == "error" && reply.Code == "ipc");
    });
    AsyncTest("Native context cancellation and disposal without network", async () =>
    {
        using var timeout = new CancellationTokenSource(TimeSpan.FromSeconds(10));
        await using var worker = await WorkerConnection.StartAsync(new() { Operation = "self-test" }, false, timeout.Token);
        var reply = await worker.ReadAsync(timeout.Token);
        Assert(reply.Kind == "ready");
    });
    AsyncTest("Worker rejects bad credentials without network access", async () =>
    {
        using var timeout = new CancellationTokenSource(TimeSpan.FromSeconds(10));
        await using var worker = await WorkerConnection.StartAsync(new() { Operation = "authenticate", Credentials = new() }, false, timeout.Token);
        var reply = await worker.ReadAsync(timeout.Token);
        Assert(reply.Kind == "error" && reply.Code == "credentials");
    });
}
if (args.Contains("--elevated"))
{
    AsyncTest("Elevated helper private pipe and native context without network", async () =>
    {
        using var timeout = new CancellationTokenSource(TimeSpan.FromSeconds(45));
        await using var worker = await WorkerConnection.StartAsync(new() { Operation = "self-test" }, true, timeout.Token);
        var reply = await worker.ReadAsync(timeout.Token);
        Assert(reply.Kind == "ready");
    });
}
if (args.Contains("--certificate"))
{
    AsyncTest("GnuTLS loads installed public certificates using Windows key IDs without PIN", async () =>
    {
        var certificates = CertificateCatalog.Read().Where(c => c.Problem.Length == 0).ToArray();
        Assert(certificates.Length > 0);
        foreach (var certificate in certificates)
        {
            using var timeout = new CancellationTokenSource(TimeSpan.FromSeconds(15));
            await using var worker = await WorkerConnection.StartAsync(new() { Operation = "check-certificate", Thumbprint = certificate.Thumbprint }, false, timeout.Token);
            var reply = await worker.ReadAsync(timeout.Token);
            if (reply.Kind != "ready") throw new VpnException(reply.Code);
        }
    });
}
if (args.Contains("--akis"))
{
    AsyncTest("AKIS public certificate and GnuTLS adapter load without PIN", async () =>
    {
        using var timeout = new CancellationTokenSource(TimeSpan.FromSeconds(25));
        WorkerReply list;
        await using (var scanner = await WorkerConnection.StartAsync(new() { Operation = "list-akis" }, false, timeout.Token))
            list = await scanner.ReadAsync(timeout.Token);
        if (list.Kind != "ready") throw new VpnException(list.Code);
        var certificate = list.Certificates?.FirstOrDefault(c => c.Problem.Length == 0) ?? throw new VpnException("certificate");
        await using var worker = await WorkerConnection.StartAsync(new() { Operation = "check-akis", Thumbprint = certificate.Thumbprint }, false, timeout.Token);
        var reply = await worker.ReadAsync(timeout.Token);
        if (reply.Kind != "ready") throw new VpnException(reply.Code);
    });
}
if (args.Contains("--no-card"))
{
    AsyncTest("No inserted AKIS card yields an empty certificate list despite the Windows store", async () =>
    {
        using var timeout = new CancellationTokenSource(TimeSpan.FromSeconds(20));
        await using var worker = await WorkerConnection.StartAsync(new() { Operation = "list-akis" }, false, timeout.Token);
        var reply = await worker.ReadAsync(timeout.Token);
        if (reply.Kind != "ready") throw new VpnException(reply.Code);
        Assert(reply.Certificates is { Length: 0 });
    });
}
if (args.Contains("--vault"))
{
    Test("Windows vault save, PIN removal and deletion (isolated test key)", () =>
    {
        var key = Convert.ToHexString(RandomNumberGenerator.GetBytes(20));
        var vault = new CredentialVault(); using var credentials = Credentials();
        try
        {
            vault.Save(key, credentials, false);
            Assert(vault.IsLocallyPersisted(key));
            using (var saved = vault.Read(key)) Assert(saved is { Pin: "", Username: "ab123", Password: "test-password" });
            vault.Save(key, credentials, true);
            using (var saved = vault.Read(key)) Assert(saved?.Pin == credentials.Pin);
            vault.Save(key, credentials, false);
            using (var saved = vault.Read(key)) Assert(saved?.Pin == "" && saved.Password == credentials.Password);
            vault.Delete(key); Assert(vault.Read(key) is null);
        }
        finally { vault.Delete(key); }
    });
}

var failed = 0;
if (args.Contains("--capabilities"))
{
    using var timeout = new CancellationTokenSource(TimeSpan.FromSeconds(15));
    await using var worker = await WorkerConnection.StartAsync(new() { Operation = "probe" }, false, timeout.Token);
    var capabilities = await worker.ReadAsync(timeout.Token);
    Console.WriteLine($"OpenConnect ready={capabilities.Kind == "ready"}; PKCS11={capabilities.SupportsPkcs11}");
}
foreach (var (name, run) in tests)
{
    try { await run(); Console.WriteLine("PASS " + name); }
    catch (Exception error) { failed++; Console.WriteLine("FAIL " + name + " (" + error.GetType().Name + (error is VpnException vpn ? ": " + vpn.Code : "") + ")"); }
}
Console.WriteLine($"{tests.Count - failed}/{tests.Count} checks passed.");
return failed == 0 ? 0 : 1;
