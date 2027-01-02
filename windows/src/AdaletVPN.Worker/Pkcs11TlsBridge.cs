using System.Runtime.InteropServices;
using System.Security.Cryptography.X509Certificates;
using AdaletVPN.Core;
using static AdaletVPN.Worker.NativeMethods;

namespace AdaletVPN.Worker;

// GnuTLS's supported custom-URL API connects OpenConnect to our direct PKCS#11
// signer. There is no CNG/CAPI key import and therefore no Windows PIN dialog.
internal sealed class Pkcs11TlsBridge
{
    private static readonly List<Pkcs11TlsBridge> ProcessRoots = [];
    private readonly ICardSigner signer;
    private readonly ImportUrl importKey, importCertificate;
    private readonly RawIssuer getIssuer;
    private readonly NativeMethods.SignHash signHash;
    private readonly KeyInfo keyInfo;
    private readonly IntPtr definition, scheme;
    private readonly IReadOnlyList<byte[]> chain;
    public string Uri { get; }
    public string? FailureCode { get; private set; }

    public Pkcs11TlsBridge(ICardSigner signer)
    {
        this.signer = signer;
        chain = BuildPublicChain(signer.CertificateDer);
        importCertificate = ImportCertificate;
        importKey = ImportKey;
        getIssuer = GetIssuer;
        signHash = Sign;
        keyInfo = KeyInformation;
        var prefix = "adaletpkcs11" + Guid.NewGuid().ToString("N") + ":";
        Uri = prefix + "key";
        scheme = Marshal.StringToCoTaskMemUTF8(prefix);
        var data = new CustomUrl
        {
            Name = scheme, NameSize = checked((uint)System.Text.Encoding.UTF8.GetByteCount(prefix)),
            ImportKey = Marshal.GetFunctionPointerForDelegate(importKey),
            ImportCertificate = Marshal.GetFunctionPointerForDelegate(importCertificate),
            GetIssuer = Marshal.GetFunctionPointerForDelegate(getIssuer)
        };
        definition = Marshal.AllocHGlobal(Marshal.SizeOf<CustomUrl>());
        Marshal.StructureToPtr(data, definition, false);
        // One bridge per short-lived worker; registrations and delegate pointers
        // must remain valid until process exit, including native context disposal.
        ProcessRoots.Add(this);
        if (gnutls_register_custom_url(definition) < 0 || gnutls_url_is_supported(Uri) == 0)
            throw new VpnException("pkcs11_bridge");
    }

    private bool IsOwnUrl(IntPtr url) => Text(url) == Uri;

    private int ImportCertificate(IntPtr certificate, IntPtr url, uint flags)
    {
        try
        {
            if (!IsOwnUrl(url)) return -50;
            var pinned = GCHandle.Alloc(signer.CertificateDer, GCHandleType.Pinned);
            try
            {
                var data = new Datum { Data = pinned.AddrOfPinnedObject(), Size = checked((uint)signer.CertificateDer.Length) };
                return gnutls_x509_crt_import(certificate, ref data, 0);
            }
            finally { pinned.Free(); }
        }
        catch { FailureCode = "card_certificate"; return -50; }
    }

    private int ImportKey(IntPtr key, IntPtr url, uint flags)
    {
        try
        {
            if (!IsOwnUrl(url)) return -50;
            return gnutls_privkey_import_ext4(key, IntPtr.Zero, IntPtr.Zero, signHash, IntPtr.Zero, IntPtr.Zero, keyInfo, 0);
        }
        catch { FailureCode = "pkcs11_bridge"; return -50; }
    }

    private int KeyInformation(IntPtr key, uint flags, IntPtr data)
    {
        if ((flags & 1) != 0) return signer.KeyAlgorithm;
        if ((flags & 8) != 0) return signer.KeyBits;
        if ((flags & 4) != 0) return TokenSigningPolicy.Supports(signer.KeyAlgorithm, signer.KeyBits, checked((int)(flags >> 20))) ? 1 : 0;
        if ((flags & 2) != 0) return signer.KeyAlgorithm == 1 ? 6 : signer.KeyBits <= 256 ? 14 : signer.KeyBits <= 384 ? 15 : 16;
        return -1;
    }

    private int Sign(IntPtr key, int algorithm, IntPtr data, uint flags, IntPtr hashPointer, IntPtr signaturePointer)
    {
        // OpenConnect probes RSA-PSS before negotiating TLS. An unsupported
        // algorithm is a capability answer, not a failed PIN/signature attempt.
        // Do not poison the session or touch the card for that probe.
        if (!TokenSigningPolicy.Supports(signer.KeyAlgorithm, signer.KeyBits, algorithm)) return -50;
        try
        {
            if (FailureCode is not null) return -46;
            var hash = Marshal.PtrToStructure<Datum>(hashPointer);
            if (hash.Data == IntPtr.Zero || hash.Size is 0 or > 128) throw new VpnException("sign_algorithm");
            var bytes = new byte[hash.Size]; Marshal.Copy(hash.Data, bytes, 0, bytes.Length);
            var signature = signer.SignHash(algorithm, bytes);
            if (signature.Length is 0 or > 2048) throw new VpnException("card_sign");
            WriteDatum(signaturePointer, signature);
            return 0;
        }
        catch (VpnException error) { FailureCode = error.Code; return -46; }
        catch (OperationCanceledException) { FailureCode = "cancelled"; return -46; }
        catch { FailureCode = "card_sign"; return -46; }
    }

    private int GetIssuer(IntPtr url, IntPtr certificate, IntPtr output, uint flags)
    {
        try
        {
            if (!IsOwnUrl(url)) return -56;
            var current = ExportDer(certificate);
            for (var i = 0; i + 1 < chain.Count; i++)
                if (chain[i].AsSpan().SequenceEqual(current)) { WriteDatum(output, chain[i + 1]); return 0; }
            return -56;
        }
        catch { return -56; }
    }

    internal static byte[] ExportDer(IntPtr certificate)
    {
        nuint size = 0; _ = gnutls_x509_crt_export(certificate, 0, null, ref size);
        if (size is 0 or > 65536) throw new VpnException("card_certificate");
        var der = new byte[checked((int)size)];
        if (gnutls_x509_crt_export(certificate, 0, der, ref size) < 0 || size > (nuint)der.Length) throw new VpnException("card_certificate");
        return der.AsSpan(0, checked((int)size)).ToArray();
    }

    private static void WriteDatum(IntPtr target, byte[] bytes)
    {
        var buffer = AllocateTls(checked((nuint)bytes.Length));
        if (buffer == IntPtr.Zero) throw new VpnException("pkcs11_bridge");
        try
        {
            Marshal.Copy(bytes, 0, buffer, bytes.Length);
            Marshal.StructureToPtr(new Datum { Data = buffer, Size = checked((uint)bytes.Length) }, target, false);
        }
        catch { FreeTls(buffer); throw; }
    }

    private static IReadOnlyList<byte[]> BuildPublicChain(byte[] der)
    {
        using var leaf = X509CertificateLoader.LoadCertificate(der);
        using var chain = new X509Chain();
        chain.ChainPolicy.RevocationMode = X509RevocationMode.NoCheck;
        chain.ChainPolicy.DisableCertificateDownloads = true;
        chain.ChainPolicy.VerificationFlags = X509VerificationFlags.AllowUnknownCertificateAuthority;
        _ = chain.Build(leaf);
        return chain.ChainElements.Cast<X509ChainElement>().Select(e => e.Certificate.RawData).ToArray();
    }
}
