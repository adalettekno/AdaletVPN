using System.Security.Cryptography;
using System.Security.Cryptography.X509Certificates;
using System.Text.RegularExpressions;

namespace AdaletVPN.Core;

public enum ConnectionState { Disconnected, Scanning, Authenticating, Connecting, Connected, Disconnecting, Error, CleanupRequired, CheckingServer, PreparingCard }

public sealed class VpnException(string code) : Exception(Messages.For(code))
{
    public string Code { get; } = code;
}

public static class Messages
{
    public static string For(string code) => code switch
    {
        "server_unreachable" => "UYAP VPN sunucusuna erişilemiyor. İnternet bağlantınızı kontrol ediniz. UYAP sistemlerinde geçici kesinti veya bakım çalışması olabilir.",
        "card_cleanup" => "AKİS kart oturumunun güvenli biçimde kapandığı doğrulanamadı. AdaletVPN'i kapatın, e-imza işlemlerini sonlandırın ve kartı yeniden takın. Yeniden denemeden önce sorunun giderildiğinden emin olun.",
        "native_missing" => "OpenConnect Windows bileşenleri eksik. Hazırlık ayrıntılarını kontrol edin.",
        "native_load" => "OpenConnect yüklenemedi. 64 bit DLL dosyalarını ve bağımlılıklarını kontrol edin.",
        "system_keys" => "Bu OpenConnect derlemesinde Windows sertifika deposu desteği yok.",
        "certificate" => "Seçilen sertifika kullanılamıyor. Kartı takıp sertifikaları yenileyin.",
        "credentials" => "Sicil ab ile başlamalı, ardından rakam gelmeli. PIN ve bilgisayar şifresi gereklidir.",
        "pin_rejected" => "E-imza PIN'i reddedildi. Otomatik tekrar yapılmadı; PIN'i kontrol edin.",
        "pin_warning" => "Kartın kalan PIN deneme hakkı az. İşlem durduruldu; kart sağlayıcısının aracından kontrol edin.",
        "pin_locked" => "E-imza PIN'i kilitli. Kart sağlayıcısının kilit açma işlemi gereklidir.",
        "pin_change_required" => "Kartın PIN'i değiştirilmeli. Kart sağlayıcısının aracını kullanın.",
        "pin_protected_path" => "Bu kart PIN'i kendi güvenli giriş aygıtından istiyor; uygulama içi PIN girişi desteklenmiyor.",
        "akis_missing" => "AKİS 64 bit sürücüsü bulunamadı. Windows e-imza sürücüsünü kurun.",
        "akis_load" => "AKİS PKCS#11 sürücüsü başlatılamadı. 64 bit sürücü kurulumunu kontrol edin.",
        "card_scan" => "AKİS kartı okunamadı. Kartı ve okuyucuyu kontrol edip yeniden deneyin.",
        "card_certificate" => "Seçilen sertifika takılı AKİS kartında bulunamadı veya tekil olarak eşleştirilemedi.",
        "card_key" => "Karttaki sertifikaya ait imzalama anahtarı bulunamadı.",
        "card_sign" => "E-imza kartında imzalama tamamlanamadı. Kartı ve AKİS sürücüsünü kontrol edin.",
        "card_removed" => "E-imza kartı işlem sırasında çıkarıldı veya okuyucu bağlantısı kesildi.",
        "card_always_auth" => "Bu kart her imza için ayrı PIN doğrulaması istiyor. Tek girişli PIN akışı desteklenmiyor.",
        "sign_algorithm" => "Sertifikanın veya kartın imzalama yöntemi bu sürümde desteklenmiyor.",
        "pkcs11_bridge" => "AKİS imzalama adaptörü başlatılamadı. Uygulama bileşenlerini kontrol edin.",
        "login_rejected" => "Sicil veya bilgisayar şifresi reddedildi.",
        "unsupported_form" => "Sunucunun istediği kimlik doğrulama biçimi desteklenmiyor.",
        "untrusted_server" => "Sunucu sertifikası doğrulanamadı. Bağlantı durduruldu.",
        "unexpected_server" => "Beklenmeyen VPN adresi nedeniyle işlem durduruldu.",
        "auth_failed" => "E-imza ile kimlik doğrulama tamamlanamadı. Kartı, sürücüyü ve bilgilerinizi kontrol edin.",
        "windows_certificate_load" => "Windows sertifikası OpenConnect tarafından okunamadı. Kartı takıp sertifikaları yenileyin.",
        "windows_key_access" => "Windows e-imza sağlayıcısı özel anahtarı açamadı. Kartı ve sürücü kurulumunu kontrol edin.",
        "tls_handshake" => "UYAP ile güvenli bağlantı kurulamadı. Kart sürücüsü ile TLS uyumu veya ağ bağlantısı kontrol edilmeli.",
        "network_connect" => "UYAP VPN sunucusuna ulaşılamadı. İnternet bağlantısını ve DNS erişimini kontrol edin.",
        "tunnel_failed" => "VPN tüneli kurulamadı. OpenConnect sürücüsünü ve yönetici iznini kontrol edin.",
        "connection_lost" => "VPN bağlantısı beklenmedik şekilde kesildi.",
        "ipc" => "Bağlantı yardımcısıyla güvenli iletişim kurulamadı.",
        "timeout" => "İşlem zaman aşımına uğradı.",
        "elevation_cancelled" => "Windows yönetici izni verilmedi.",
        "cleanup" => "Tünelin kapandığı doğrulanamadı. Uygulamayı kapatmadan bağlantıyı kesmeyi tekrar deneyin.",
        "vault" => "Windows şifre kasasına erişilemedi.",
        _ => "İşlem tamamlanamadı. Hazırlık durumunu kontrol edip tekrar deneyin."
    };
}

public sealed class Credentials : IDisposable
{
    public string Username { get; set; } = "";
    public string Password { get; set; } = "";
    public string Pin { get; set; } = "";
    public void Validate()
    {
        if (!Regex.IsMatch(Username, @"\Aab[0-9]+\z", RegexOptions.CultureInvariant) ||
            string.IsNullOrEmpty(Password) || string.IsNullOrEmpty(Pin) ||
            new[] { Username, Password, Pin }.Any(s => s.Length > 1024 || s.Any(char.IsControl)))
            throw new VpnException("credentials");
    }
    public void Dispose() { Username = ""; Password = ""; Pin = ""; }
    public override string ToString() => "[Kimlik bilgileri]";
}

public sealed record CertificateInfo(string Thumbprint, string Name, string Issuer,
    DateTime NotBefore, DateTime NotAfter, string Problem, string SystemKeyId)
{
    [System.Text.Json.Serialization.JsonIgnore]
    public string CertificateUri => Regex.IsMatch(SystemKeyId, @"\A(?:[0-9a-fA-F]{2}){1,128}\z", RegexOptions.CultureInvariant)
        ? "system:win:id=" + SystemKeyId.ToLowerInvariant()
        : throw new VpnException("windows_certificate_load");
}

public static class CertificateCatalog
{
    public static IReadOnlyList<CertificateInfo> Read()
    {
        using var store = new X509Store(StoreName.My, StoreLocation.CurrentUser);
        store.Open(OpenFlags.ReadOnly | OpenFlags.OpenExistingOnly);
        var result = new List<CertificateInfo>();
        foreach (var cert in store.Certificates)
        {
            using (cert)
            {
                if (!cert.HasPrivateKey) continue;
                var constraints = cert.Extensions.OfType<X509BasicConstraintsExtension>().FirstOrDefault();
                if (constraints?.CertificateAuthority == true) continue;
                var problem = SigningProblem(cert);
                string keyId;
                try { keyId = WindowsCertificateKey.ReadIdentifier(cert); }
                catch (CryptographicException) { keyId = ""; problem = "Windows sertifika anahtar kimliği okunamadı."; }
                result.Add(new(cert.Thumbprint, cert.GetNameInfo(X509NameType.SimpleName, false),
                    cert.Issuer, cert.NotBefore, cert.NotAfter, problem, keyId));
            }
        }
        return result.DistinctBy(c => c.Thumbprint).OrderBy(c => c.Problem.Length != 0).ThenBy(c => c.Name).ToArray();
    }

    public static string SigningProblem(X509Certificate2 certificate)
    {
        if (certificate.Extensions.OfType<X509BasicConstraintsExtension>().Any(x => x.CertificateAuthority))
            return "Sertifika bir sertifika otoritesine ait.";
        if (DateTime.Now < certificate.NotBefore || DateTime.Now > certificate.NotAfter)
            return "Sertifika geçerlilik tarihleri dışında.";
        var usage = certificate.Extensions.OfType<X509KeyUsageExtension>().FirstOrDefault();
        if (usage is not null && !usage.KeyUsages.HasFlag(X509KeyUsageFlags.DigitalSignature))
            return "Sertifika imzalamaya izin vermiyor.";
        var eku = certificate.Extensions.OfType<X509EnhancedKeyUsageExtension>().FirstOrDefault();
        if (eku is not null && !eku.EnhancedKeyUsages.Cast<Oid>().Any(o => o.Value is "1.3.6.1.5.5.7.3.2" or "2.5.29.37.0"))
            return "Sertifika istemci kimlik doğrulamasına izin vermiyor.";
        return "";
    }

    public static CertificateInfo Require(string thumbprint)
    {
        if (!Regex.IsMatch(thumbprint, @"\A[0-9A-Fa-f]{40}\z")) throw new VpnException("certificate");
        var cert = Read().SingleOrDefault(c => c.Thumbprint.Equals(thumbprint, StringComparison.OrdinalIgnoreCase));
        if (cert is null || cert.Problem.Length != 0) throw new VpnException("certificate");
        return cert;
    }
}

public sealed class VpnSession
{
    public string Cookie { get; set; } = "";
    public string Gateway { get; set; } = "";
    public string Fingerprint { get; set; } = "";
    public void Validate()
    {
        if (!EndpointPolicy.IsAllowed(Gateway) || Cookie.Length is 0 or > 16384 || Cookie.Any(char.IsControl))
            throw new VpnException("unexpected_server");
        const string prefix = "pin-sha256:";
        try
        {
            if (!Fingerprint.StartsWith(prefix, StringComparison.Ordinal)) throw new FormatException();
            var bytes = Convert.FromBase64String(Fingerprint[prefix.Length..]);
            if (bytes.Length != 32 || Convert.ToBase64String(bytes) != Fingerprint[prefix.Length..]) throw new FormatException();
        }
        catch (FormatException) { throw new VpnException("untrusted_server"); }
    }
    public void Clear() { Cookie = ""; Gateway = ""; Fingerprint = ""; }
    public override string ToString() => "[VPN oturumu]";
}

public static class EndpointPolicy
{
    public const string Gateway = "https://vpn.uyap.gov.tr/";
    public static bool IsAllowedHost(string host, int port) => port == 443 &&
        host is "vpn.uyap.gov.tr" or "vpn1.uyap.gov.tr" or "vpn2.uyap.gov.tr";
    public static bool IsAllowed(string address)
    {
        if (address.Length > 4096 || address.Any(c => char.IsWhiteSpace(c) || char.IsControl(c)) || address.Contains('\\')) return false;
        if (!Uri.TryCreate(address, UriKind.Absolute, out var uri) || uri.Scheme != "https" ||
            uri.UserInfo.Length != 0 || uri.Query.Length != 0 || uri.Fragment.Length != 0 ||
            !IsAllowedHost(uri.Host, uri.Port)) return false;
        var path = Uri.UnescapeDataString(uri.AbsolutePath);
        return !path.StartsWith("//", StringComparison.Ordinal) && !path.Contains('\\') && !path.Any(char.IsControl);
    }
}
