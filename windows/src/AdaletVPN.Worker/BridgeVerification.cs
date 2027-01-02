using System.Runtime.InteropServices;
using System.Security.Cryptography;
using System.Security.Cryptography.X509Certificates;
using System.Formats.Asn1;
using AdaletVPN.Core;
using static AdaletVPN.Worker.NativeMethods;

namespace AdaletVPN.Worker;

// Offline integration checks exercise the exact GnuTLS callback ABI using local
// disposable software keys. No card PIN or network connection is involved.
internal static class BridgeVerification
{
    public static void Software()
    {
        NativeEngine.Probe();
        VerifySoftware(false);
        VerifySoftware(true);
    }

    private static void VerifySoftware(bool elliptic)
    {
        using var signer = new SoftwareSigner(elliptic);
        var bridge = new Pkcs11TlsBridge(signer);
        VerifyPublicCertificate(bridge, signer.CertificateDer);
        if (gnutls_privkey_init(out var key) < 0) throw new VpnException("pkcs11_bridge");
        try
        {
            if (gnutls_privkey_import_url(key, bridge.Uri, 0) < 0) throw new VpnException("pkcs11_bridge");
            var hash = SHA256.HashData("AdaletVPN offline custom URL bridge check"u8);
            var pinned = GCHandle.Alloc(hash, GCHandleType.Pinned);
            try
            {
                var data = new Datum { Data = pinned.AddrOfPinnedObject(), Size = checked((uint)hash.Length) };
                if (!elliptic)
                {
                    var probe = gnutls_privkey_sign_hash2(key, 40, 0, ref data, out var unsupported);
                    if (unsupported.Data != IntPtr.Zero) FreeTls(unsupported.Data);
                    if (probe >= 0 || bridge.FailureCode is not null) throw new VpnException("pkcs11_bridge");
                }
                if (gnutls_privkey_sign_hash2(key, elliptic ? 14 : 6, 0, ref data, out var signature) < 0)
                    throw new VpnException(bridge.FailureCode ?? "pkcs11_bridge");
                try
                {
                    if (signature.Size is 0 or > 2048) throw new VpnException("pkcs11_bridge");
                    var bytes = new byte[signature.Size]; Marshal.Copy(signature.Data, bytes, 0, bytes.Length);
                    if (!signer.Verify(hash, bytes)) throw new VpnException("pkcs11_bridge");
                }
                finally { FreeTls(signature.Data); }
            }
            finally { pinned.Free(); }
        }
        finally { gnutls_privkey_deinit(key); }
    }

    public static void ReadOnlyAkis(string thumbprint)
    {
        NativeEngine.Probe();
        using var signer = new AkisCardSigner(thumbprint, "", () => false, CancellationToken.None);
        var bridge = new Pkcs11TlsBridge(signer);
        VerifyPublicCertificate(bridge, signer.CertificateDer);
        if (gnutls_privkey_init(out var key) < 0) throw new VpnException("pkcs11_bridge");
        try
        {
            // Imports our external callbacks only. Login/sign are deliberately not
            // called, so even a cached PIN or a previously unlocked card is unused.
            if (gnutls_privkey_import_url(key, bridge.Uri, 0) < 0) throw new VpnException("pkcs11_bridge");
        }
        finally { gnutls_privkey_deinit(key); }
    }

    private static void VerifyPublicCertificate(Pkcs11TlsBridge bridge, byte[] expectedDer)
    {
        if (gnutls_x509_crt_init(out var certificate) < 0) throw new VpnException("pkcs11_bridge");
        try
        {
            if (gnutls_x509_crt_import_url(certificate, bridge.Uri, 0) < 0 ||
                !Pkcs11TlsBridge.ExportDer(certificate).AsSpan().SequenceEqual(expectedDer)) throw new VpnException("pkcs11_bridge");
        }
        finally { gnutls_x509_crt_deinit(certificate); }
    }

    private sealed class SoftwareSigner : ICardSigner
    {
        private readonly RSA? rsa;
        private readonly ECDsa? ec;
        public byte[] CertificateDer { get; }
        public int KeyAlgorithm => rsa is not null ? 1 : 4;
        public int KeyBits => rsa?.KeySize ?? ec!.KeySize;
        public SoftwareSigner(bool elliptic)
        {
            CertificateRequest request;
            if (elliptic)
            {
                ec = ECDsa.Create(ECCurve.NamedCurves.nistP256);
                request = new("CN=AdaletVPN offline EC bridge test", ec, HashAlgorithmName.SHA256);
            }
            else
            {
                rsa = RSA.Create(2048);
                request = new("CN=AdaletVPN offline RSA bridge test", rsa, HashAlgorithmName.SHA256, RSASignaturePadding.Pkcs1);
            }
            using var certificate = request.CreateSelfSigned(DateTimeOffset.UtcNow.AddDays(-1), DateTimeOffset.UtcNow.AddDays(1));
            CertificateDer = certificate.RawData;
        }
        public byte[] SignHash(int algorithm, byte[] hash)
        {
            if (algorithm == 6 && rsa is not null) return rsa.SignHash(hash, HashAlgorithmName.SHA256, RSASignaturePadding.Pkcs1);
            if (algorithm == 36 && rsa is not null)
            {
                // GnuTLS may normalize RSA PKCS#1 requests to RAW DigestInfo,
                // exactly as it does for a token's CKM_RSA_PKCS mechanism.
                var reader = new AsnReader(hash, AsnEncodingRules.DER);
                var sequence = reader.ReadSequence(); var identifier = sequence.ReadSequence();
                var oid = identifier.ReadObjectIdentifier(); identifier.ReadNull(); identifier.ThrowIfNotEmpty();
                var digest = sequence.ReadOctetString(); sequence.ThrowIfNotEmpty(); reader.ThrowIfNotEmpty();
                var name = oid switch
                {
                    "2.16.840.1.101.3.4.2.1" => HashAlgorithmName.SHA256,
                    "2.16.840.1.101.3.4.2.2" => HashAlgorithmName.SHA384,
                    "2.16.840.1.101.3.4.2.3" => HashAlgorithmName.SHA512,
                    _ => throw new VpnException("sign_algorithm")
                };
                return rsa.SignHash(digest, name, RSASignaturePadding.Pkcs1);
            }
            if (algorithm == 14 && ec is not null)
                return TokenSigningPolicy.EncodeEcSignature(ec.SignHash(hash, DSASignatureFormat.IeeeP1363FixedFieldConcatenation));
            throw new VpnException("sign_algorithm");
        }
        public bool Verify(byte[] hash, byte[] signature) => rsa is not null
            ? rsa.VerifyHash(hash, signature, HashAlgorithmName.SHA256, RSASignaturePadding.Pkcs1)
            : ec!.VerifyHash(hash, signature, DSASignatureFormat.Rfc3279DerSequence);
        public void Dispose() { rsa?.Dispose(); ec?.Dispose(); }
    }
}
