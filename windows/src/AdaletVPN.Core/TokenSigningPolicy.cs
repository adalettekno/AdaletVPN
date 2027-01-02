using System.Formats.Asn1;

namespace AdaletVPN.Core;

public static class TokenSigningPolicy
{
    // GnuTLS signature algorithm identifiers from gnutls.h. RSA-PSS is not
    // advertised by this adapter: RSA cards use their supported PKCS#1 mode.
    public static bool Supports(int keyAlgorithm, int bits, int signatureAlgorithm) => keyAlgorithm switch
    {
        1 => signatureAlgorithm is 1 or 6 or 7 or 8 or 9 or 36,
        4 => signatureAlgorithm is 12 or 13 or 14 or 15 or 16 ||
            (bits == 256 && signatureAlgorithm == 37) || (bits == 384 && signatureAlgorithm == 38) || (bits == 521 && signatureAlgorithm == 39),
        _ => false
    };

    public static byte[] PrepareRsaDigestInfo(int algorithm, ReadOnlySpan<byte> hash)
    {
        var (prefix, length) = algorithm switch
        {
            1 => ("3021300906052B0E03021A05000414", 20),
            6 => ("3031300D060960864801650304020105000420", 32),
            7 => ("3041300D060960864801650304020205000430", 48),
            8 => ("3051300D060960864801650304020305000440", 64),
            9 => ("302D300D06096086480165030402040500041C", 28),
            // GnuTLS supplies DigestInfo (or the TLS 1.0 combined digest) for RAW.
            36 when hash.Length is >= 20 and <= 128 => ("", hash.Length),
            _ => throw new VpnException("sign_algorithm")
        };
        if (hash.Length != length) throw new VpnException("sign_algorithm");
        return [.. Convert.FromHexString(prefix), .. hash];
    }

    public static void ValidateEcHash(int algorithm, int size)
    {
        var expected = algorithm switch { 12 => 20, 13 => 28, 14 or 37 => 32, 15 or 38 => 48, 16 or 39 => 64, _ => 0 };
        if (size != expected || expected == 0) throw new VpnException("sign_algorithm");
    }

    public static byte[] EncodeEcSignature(ReadOnlySpan<byte> raw)
    {
        if (raw.Length is < 2 or > 132 || raw.Length % 2 != 0) throw new VpnException("card_sign");
        var writer = new AsnWriter(AsnEncodingRules.DER);
        writer.PushSequence();
        writer.WriteIntegerUnsigned(raw[..(raw.Length / 2)]);
        writer.WriteIntegerUnsigned(raw[(raw.Length / 2)..]);
        writer.PopSequence();
        return writer.Encode();
    }
}

public sealed class TokenPinPolicy
{
    private bool attempted;
    public void Begin(bool low, bool final, bool locked, bool mustChange, bool protectedPath)
    {
        if (locked) throw new VpnException("pin_locked");
        if (low || final) throw new VpnException("pin_warning");
        if (mustChange) throw new VpnException("pin_change_required");
        if (protectedPath) throw new VpnException("pin_protected_path");
        if (attempted) throw new VpnException("pin_rejected");
        attempted = true;
    }
}
