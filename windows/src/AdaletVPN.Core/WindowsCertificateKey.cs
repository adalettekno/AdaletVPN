using System.Runtime.InteropServices;
using System.Security.Cryptography;
using System.Security.Cryptography.X509Certificates;

namespace AdaletVPN.Core;

public static class WindowsCertificateKey
{
    private const uint KeyIdentifierProperty = 20; // CERT_KEY_IDENTIFIER_PROP_ID

    // GnuTLS system:win:id uses the Windows key identifier, NOT the SHA-1
    // certificate thumbprint. Read the same property as GnuTLS, including the
    // Windows fallback for certificates without a Subject Key Identifier extension.
    // This reads public certificate metadata; it never acquires or signs with a key.
    public static string ReadIdentifier(X509Certificate2 certificate)
    {
        uint size = 0;
        if (!CertGetCertificateContextProperty(certificate.Handle, KeyIdentifierProperty, null, ref size) || size is 0 or > 128)
            throw new CryptographicException("Windows certificate key identifier is unavailable.");
        var bytes = new byte[size];
        if (!CertGetCertificateContextProperty(certificate.Handle, KeyIdentifierProperty, bytes, ref size) || size is 0 or > 128)
            throw new CryptographicException("Windows certificate key identifier could not be read.");
        GC.KeepAlive(certificate);
        return Convert.ToHexString(bytes.AsSpan(0, checked((int)size))).ToLowerInvariant();
    }

    [DllImport("crypt32.dll", SetLastError = true)]
    [return: MarshalAs(UnmanagedType.Bool)]
    private static extern bool CertGetCertificateContextProperty(IntPtr context, uint property,
        [Out] byte[]? data, ref uint size);
}
