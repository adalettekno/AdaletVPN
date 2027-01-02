using System.Security.Cryptography;
using System.Security.Cryptography.X509Certificates;
using System.Text;
using AdaletVPN.Core;
using Net.Pkcs11Interop.Common;
using Net.Pkcs11Interop.HighLevelAPI;

namespace AdaletVPN.Worker;

internal interface ICardSigner : IDisposable
{
    byte[] CertificateDer { get; }
    int KeyAlgorithm { get; }
    int KeyBits { get; }
    byte[] SignHash(int algorithm, byte[] hash);
}

internal sealed class AkisCardSigner : ICardSigner
{
    private readonly IPkcs11Library library;
    private readonly Pkcs11InteropFactories factories = new();
    private readonly ISlot slot;
    private readonly ISession session;
    private readonly byte[] objectId;
    private readonly TokenPinPolicy pinPolicy = new();
    private readonly CancellationToken token;
    private readonly Func<bool> allowedEndpoint;
    private string pin;
    private IObjectHandle? key;
    private bool loggedIn, disposed;
    public byte[] CertificateDer { get; }
    public int KeyAlgorithm { get; }
    public int KeyBits { get; }

    public static CertificateInfo[] ReadCertificates()
    {
        var factories = new Pkcs11InteropFactories();
        var library = LoadLibrary(factories);
        var found = new List<CertificateInfo>();
        try
        {
            foreach (var slot in library.GetSlotList(SlotsType.WithTokenPresent))
            {
                try
                {
                    var session = slot.OpenSession(SessionType.ReadOnly);
                    try
                    {
                        foreach (var (der, _) in ReadPublicCertificates(factories, session))
                        {
                            using var certificate = X509CertificateLoader.LoadCertificate(der);
                            if (certificate.Extensions.OfType<X509BasicConstraintsExtension>().Any(x => x.CertificateAuthority))
                                continue;
                            var problem = CertificateCatalog.SigningProblem(certificate);
                            found.Add(new(certificate.Thumbprint, certificate.GetNameInfo(X509NameType.SimpleName, false),
                                certificate.Issuer, certificate.NotBefore, certificate.NotAfter, problem, ""));
                        }
                    }
                    finally { EnsureReleased(session.Dispose, CKR.CKR_SESSION_CLOSED, CKR.CKR_SESSION_HANDLE_INVALID); }
                }
                catch (Pkcs11Exception error) when (CardWasRemoved(error))
                {
                    // A card can be removed between enumeration and opening its session.
                    throw new VpnException("card_removed");
                }
            }
        }
        catch (Pkcs11Exception) { throw new VpnException("card_scan"); }
        catch (CryptographicException) { throw new VpnException("card_scan"); }
        finally { EnsureReleased(library.Dispose, CKR.CKR_CRYPTOKI_NOT_INITIALIZED); }

        return found.GroupBy(c => c.Thumbprint, StringComparer.OrdinalIgnoreCase)
            .Select(group => group.Skip(1).Any() ? group.First() with { Problem = Messages.For("card_certificate") } : group.First())
            .OrderBy(c => c.Problem.Length != 0).ThenBy(c => c.Name).ToArray();
    }

    private static IPkcs11Library LoadLibrary(Pkcs11InteropFactories factories)
    {
        var module = NativeFiles.AkisModulePath;
        if (!File.Exists(module)) throw new VpnException("akis_missing");
        try { return factories.Pkcs11LibraryFactory.LoadPkcs11Library(factories, module, AppType.MultiThreaded); }
        catch { throw new VpnException("akis_load"); }
    }

    private static IEnumerable<(byte[] Der, byte[] Id)> ReadPublicCertificates(Pkcs11InteropFactories factories, ISession session)
    {
        using var certificateClass = factories.ObjectAttributeFactory.Create(CKA.CKA_CLASS, CKO.CKO_CERTIFICATE);
        using var certificateType = factories.ObjectAttributeFactory.Create(CKA.CKA_CERTIFICATE_TYPE, CKC.CKC_X_509);
        foreach (var handle in session.FindAllObjects(new List<IObjectAttribute> { certificateClass, certificateType }))
        {
            var values = session.GetAttributeValue(handle, new List<CKA> { CKA.CKA_VALUE, CKA.CKA_ID });
            try
            {
                if (values.Any(a => a.CannotBeRead)) continue;
                var der = values[0].GetValueAsByteArray();
                var id = values[1].GetValueAsByteArray();
                if (der.Length is > 0 and <= 65536 && id.Length is > 0 and <= 128)
                    yield return (der, id);
            }
            finally { foreach (var value in values) value.Dispose(); }
        }
    }

    private static bool CardWasRemoved(Pkcs11Exception error) =>
        error.RV is CKR.CKR_TOKEN_NOT_PRESENT or CKR.CKR_DEVICE_REMOVED;

    private static bool TryRelease(Action release, params CKR[] alreadyReleased)
    {
        try { release(); return true; }
        catch (Pkcs11Exception error) { return CardWasRemoved(error) || alreadyReleased.Contains(error.RV); }
        catch { return false; }
    }

    private static void EnsureReleased(Action release, params CKR[] alreadyReleased)
    {
        if (!TryRelease(release, alreadyReleased)) throw new VpnException("card_cleanup");
    }

    public AkisCardSigner(string thumbprint, string pin, Func<bool> allowedEndpoint, CancellationToken token)
    {
        this.pin = pin; this.allowedEndpoint = allowedEndpoint; this.token = token;
        if (thumbprint.Length != 40 || !thumbprint.All(Uri.IsHexDigit)) throw new VpnException("certificate");
        library = LoadLibrary(factories);
        ISession? matchedSession = null;
        ISlot? matchedSlot = null;
        byte[]? matchedDer = null, matchedId = null;
        try
        {
            foreach (var candidateSlot in library.GetSlotList(SlotsType.WithTokenPresent))
            {
                token.ThrowIfCancellationRequested();
                var candidateSession = candidateSlot.OpenSession(SessionType.ReadOnly);
                var keep = false;
                try
                {
                    foreach (var (der, id) in ReadPublicCertificates(factories, candidateSession))
                    {
                        token.ThrowIfCancellationRequested();
                        if (!Convert.ToHexString(SHA1.HashData(der)).Equals(thumbprint, StringComparison.OrdinalIgnoreCase)) continue;
                        if (matchedDer is not null) throw new VpnException("card_certificate");
                        matchedSession = candidateSession; matchedSlot = candidateSlot; matchedDer = der; matchedId = id; keep = true;
                    }
                }
                finally { if (!keep) EnsureReleased(candidateSession.Dispose, CKR.CKR_SESSION_CLOSED, CKR.CKR_SESSION_HANDLE_INVALID); }
            }
            if (matchedSession is null || matchedSlot is null || matchedDer is null || matchedId is null) throw new VpnException("card_certificate");
            session = matchedSession; slot = matchedSlot; CertificateDer = matchedDer; objectId = matchedId;
            using var certificate = X509CertificateLoader.LoadCertificate(CertificateDer);
            if (CertificateCatalog.SigningProblem(certificate).Length != 0) throw new VpnException("certificate");
            using var rsa = certificate.GetRSAPublicKey();
            using var ec = certificate.GetECDsaPublicKey();
            KeyAlgorithm = rsa is not null ? 1 : ec is not null ? 4 : throw new VpnException("sign_algorithm");
            KeyBits = rsa?.KeySize ?? ec!.KeySize;
            var requiredMechanism = KeyAlgorithm == 1 ? CKM.CKM_RSA_PKCS : CKM.CKM_ECDSA;
            if (!slot.GetMechanismList().Contains(requiredMechanism)) throw new VpnException("sign_algorithm");
        }
        catch (Exception error)
        {
            var released = matchedSession is null || TryRelease(matchedSession.Dispose, CKR.CKR_SESSION_CLOSED, CKR.CKR_SESSION_HANDLE_INVALID);
            released &= TryRelease(library.Dispose, CKR.CKR_CRYPTOKI_NOT_INITIALIZED);
            this.pin = "";
            if (!released) throw new VpnException("card_cleanup");
            if (error is Pkcs11Exception native) throw Map(native);
            throw;
        }
    }

    private void Login()
    {
        if (key is not null) return;
        token.ThrowIfCancellationRequested();
        if (!allowedEndpoint()) throw new VpnException("unexpected_server");
        var flags = slot.GetTokenInfo().TokenFlags;
        pinPolicy.Begin(flags.UserPinCountLow, flags.UserPinFinalTry, flags.UserPinLocked, flags.UserPinToBeChanged, flags.ProtectedAuthenticationPath);
        var bytes = Encoding.UTF8.GetBytes(pin);
        try
        {
            session.Login(CKU.CKU_USER, bytes);
            loggedIn = true;
        }
        catch (Pkcs11Exception error) when (error.RV == CKR.CKR_USER_ALREADY_LOGGED_IN) { }
        finally { CryptographicOperations.ZeroMemory(bytes); pin = ""; }
        var attributes = new List<IObjectAttribute>
        {
            factories.ObjectAttributeFactory.Create(CKA.CKA_CLASS, CKO.CKO_PRIVATE_KEY),
            factories.ObjectAttributeFactory.Create(CKA.CKA_ID, objectId),
            factories.ObjectAttributeFactory.Create(CKA.CKA_SIGN, true)
        };
        var matches = session.FindAllObjects(attributes);
        if (matches.Count != 1) throw new VpnException("card_key");
        key = matches[0];
        // Cards requiring a fresh contextual login for every signature need a
        // different flow. Never trigger an implicit second PIN request.
        var alwaysAuth = session.GetAttributeValue(key, new List<CKA> { CKA.CKA_ALWAYS_AUTHENTICATE });
        try
        {
            if (!alwaysAuth[0].CannotBeRead && alwaysAuth[0].GetValueAsBool()) throw new VpnException("card_always_auth");
        }
        finally { foreach (var value in alwaysAuth) value.Dispose(); }
    }

    public byte[] SignHash(int algorithm, byte[] hash)
    {
        if (!TokenSigningPolicy.Supports(KeyAlgorithm, KeyBits, algorithm)) throw new VpnException("sign_algorithm");
        token.ThrowIfCancellationRequested();
        if (!allowedEndpoint()) throw new VpnException("unexpected_server");
        try
        {
            Login();
            var input = KeyAlgorithm == 1 ? TokenSigningPolicy.PrepareRsaDigestInfo(algorithm, hash) : hash;
            if (KeyAlgorithm == 4) TokenSigningPolicy.ValidateEcHash(algorithm, hash.Length);
            using var mechanism = factories.MechanismFactory.Create(KeyAlgorithm == 1 ? CKM.CKM_RSA_PKCS : CKM.CKM_ECDSA);
            var signature = session.Sign(mechanism, key!, input);
            return KeyAlgorithm == 4 ? TokenSigningPolicy.EncodeEcSignature(signature) : signature;
        }
        catch (Pkcs11Exception error) { throw Map(error); }
    }

    private static VpnException Map(Pkcs11Exception error) => new(error.RV switch
    {
        CKR.CKR_PIN_INCORRECT or CKR.CKR_PIN_INVALID or CKR.CKR_PIN_LEN_RANGE => "pin_rejected",
        CKR.CKR_PIN_LOCKED => "pin_locked",
        CKR.CKR_PIN_EXPIRED => "pin_change_required",
        CKR.CKR_TOKEN_NOT_PRESENT or CKR.CKR_DEVICE_REMOVED => "card_removed",
        CKR.CKR_MECHANISM_INVALID or CKR.CKR_MECHANISM_PARAM_INVALID => "sign_algorithm",
        _ => "card_sign"
    });

    public void Dispose()
    {
        if (disposed) return;
        disposed = true; pin = "";
        // Only log out a login performed by this signer. Always attempt each
        // release, even if a preceding one failed. Do not report cleanup as
        // successful when the driver failed to close an existing session.
        var released = !loggedIn || TryRelease(session.Logout, CKR.CKR_USER_NOT_LOGGED_IN, CKR.CKR_SESSION_CLOSED, CKR.CKR_SESSION_HANDLE_INVALID);
        released &= TryRelease(session.Dispose, CKR.CKR_SESSION_CLOSED, CKR.CKR_SESSION_HANDLE_INVALID);
        released &= TryRelease(library.Dispose, CKR.CKR_CRYPTOKI_NOT_INITIALIZED);
        if (!released) throw new VpnException("card_cleanup");
    }
}
