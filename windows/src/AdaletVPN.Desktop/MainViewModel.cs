using System.Collections.ObjectModel;
using System.ComponentModel;
using System.IO;
using System.Runtime.CompilerServices;
using System.Text.RegularExpressions;
using AdaletVPN.Core;

namespace AdaletVPN.Desktop;

public sealed class MainViewModel : INotifyPropertyChanged
{
    private static readonly Regex CommonNamePattern = new(@"(?:^|,\s*)CN=""?([^"",]+)""?", RegexOptions.IgnoreCase | RegexOptions.CultureInvariant | RegexOptions.Compiled);
    private static readonly System.Windows.Media.SolidColorBrush Accent = Solid(0x28, 0x7D, 0xD1);
    private static readonly System.Windows.Media.SolidColorBrush Success = Solid(0x2E, 0xC2, 0x7E);
    private static readonly System.Windows.Media.SolidColorBrush SuccessText = Solid(0x1A, 0x7F, 0x4B);
    private static readonly System.Windows.Media.SolidColorBrush Neutral = Solid(0x77, 0x77, 0x77);
    private static readonly System.Windows.Media.SolidColorBrush Danger = Solid(0xC0, 0x1C, 0x28);
    private static readonly System.Windows.Media.SolidColorBrush BadgeOff = Solid(0xE6, 0xE6, 0xE6);
    private static readonly System.Windows.Media.SolidColorBrush BadgeOn = Solid(0xE3, 0xF6, 0xEA);
    private static readonly System.Windows.Media.SolidColorBrush BadgeWork = Solid(0xE5, 0xF1, 0xFB);
    private static readonly System.Windows.Media.SolidColorBrush BadgeError = Solid(0xF8, 0xE4, 0xE6);
    private static readonly System.Windows.Media.SolidColorBrush PowerIdle = Solid(0xE4, 0xE4, 0xE4);
    private static readonly System.Windows.Media.SolidColorBrush Glyph = Solid(0xFF, 0xFF, 0xFF);
    private static readonly System.Windows.Media.SolidColorBrush GlyphIdle = Solid(0x8A, 0x8A, 0x8A);

    private ConnectionState state = ConnectionState.Scanning;
    private string feedback = "", notice = "", detail = "E-imza kartınızı takın ve sertifikanızı seçin.";
    private CertificateInfo? selected;
    private string username = "ab";

    public MainViewModel() => Certificates.CollectionChanged += (_, _) =>
    {
        Changed(nameof(HasCertificates));
        Changed(nameof(CanPickCertificate));
    };

    public ObservableCollection<CertificateInfo> Certificates { get; } = [];
    public Preferences Preferences { get; } = Preferences.Load();
    public event PropertyChangedEventHandler? PropertyChanged;
    public event Action? CertificateChanged;
    public string Username { get => username; set { username = value; Changed(); } }
    public bool HasCertificates => Certificates.Count > 0;
    public bool CanPickCertificate => HasCertificates && CanEdit;
    public string EmptyCertificateText => State == ConnectionState.Scanning ? "Kart aranıyor…" : "E-imza sertifikası bulunamadı";
    public bool HasCertificate => selected is not null;
    public bool CertificateOk => selected is { Problem.Length: 0 };
    public bool HasCertificateProblem => selected is { Problem.Length: > 0 };
    public string CertificateOwner => selected?.Name ?? "";
    public string CertificateProblem => selected?.Problem ?? "";
    public string CertificateNotBefore => selected is null ? "" : selected.NotBefore.ToString("dd.MM.yyyy HH:mm");
    public string CertificateNotAfter => selected is null ? "" : selected.NotAfter.ToString("dd.MM.yyyy HH:mm");
    public string CertificateStatusTip => selected is null ? "" : selected.Problem.Length > 0 ? selected.Problem : "Geçerli — bağlantı için uygun";
    public string CertificateIssuer => selected is null ? "" : CommonName(selected.Issuer);

    public CertificateInfo? Selected
    {
        get => selected;
        set
        {
            if (selected == value) return;
            selected = value;
            Changed();
            foreach (var name in new[]
            {
                nameof(CanConnect), nameof(CanUsePower), nameof(PowerBrush), nameof(PowerGlyph),
                nameof(HasCertificate), nameof(CertificateOk), nameof(HasCertificateProblem),
                nameof(CertificateOwner), nameof(CertificateIssuer), nameof(CertificateNotBefore), nameof(CertificateNotAfter),
                nameof(CertificateProblem), nameof(CertificateStatusTip)
            }) Changed(name);
            CertificateChanged?.Invoke();
        }
    }

    public string Feedback { get => feedback; set { feedback = value; Changed(); Changed(nameof(HasError)); } }
    public string Notice { get => notice; set { notice = value; Changed(); Changed(nameof(HasNotice)); } }
    public bool HasError => feedback.Length > 0;
    public bool HasNotice => notice.Length > 0;
    public string Detail { get => detail; set { detail = value; Changed(); } }
    public ConnectionState State
    {
        get => state;
        set
        {
            state = value;
            foreach (var name in new[]
            {
                nameof(State), nameof(Status), nameof(StatusLabel), nameof(CanEdit), nameof(CanConnect), nameof(CanPickCertificate), nameof(EmptyCertificateText),
                nameof(CanUsePower), nameof(ActionText), nameof(PowerBrush), nameof(PowerGlyph), nameof(BadgeBackground), nameof(StatusForeground), nameof(CanScan), nameof(CanPollCard)
            }) Changed(name);
        }
    }

    public bool CanEdit => state is ConnectionState.Disconnected or ConnectionState.Error;
    private bool cardAccessBlocked;
    public void BlockCardAccess()
    {
        cardAccessBlocked = true;
        foreach (var name in new[] { nameof(CanScan), nameof(CanPollCard), nameof(CanConnect), nameof(CanUsePower), nameof(PowerBrush), nameof(PowerGlyph) }) Changed(name);
    }
    public bool CanScan => CardAccessCoordinator.AllowsRead(state) && !cardAccessBlocked;
    public bool CanPollCard => CanScan;
    public bool CanUsePower => CanConnect || state is ConnectionState.PreparingCard or ConnectionState.CheckingServer or ConnectionState.Authenticating or ConnectionState.Connecting
        or ConnectionState.Connected or ConnectionState.CleanupRequired;
    public bool CanConnect => CanScan && Selected is { Problem.Length: 0 } && NativeFiles.Ready;
    public string Status => state switch
    {
        ConnectionState.Scanning => "Sertifikalar taranıyor",
        ConnectionState.PreparingCard => "Kart bekleniyor",
        ConnectionState.CheckingServer => "Sunucu kontrol ediliyor",
        ConnectionState.Authenticating => "Kimlik doğrulanıyor",
        ConnectionState.Connecting => "Bağlanıyor",
        ConnectionState.Connected => "Bağlı",
        ConnectionState.Disconnecting => "Bağlantı kesiliyor",
        ConnectionState.Error => "Hata",
        ConnectionState.CleanupRequired => "Kesmeyi deneyin",
        _ => "Bağlı değil"
    };
    public string StatusLabel => state switch
    {
        ConnectionState.Scanning => "Sertifikalar\ntaranıyor",
        ConnectionState.CheckingServer => "Sunucu kontrol\nediliyor",
        ConnectionState.Authenticating => "Kimlik\ndoğrulanıyor",
        ConnectionState.Disconnecting => "Bağlantı\nkesiliyor",
        _ => Status
    };
    public string ActionText => state switch
    {
        ConnectionState.Connected or ConnectionState.CleanupRequired => "Kes",
        ConnectionState.PreparingCard or ConnectionState.CheckingServer or ConnectionState.Authenticating or ConnectionState.Connecting => "İptal",
        ConnectionState.Disconnecting => "Kes",
        _ => "Bağlan"
    };
    public System.Windows.Media.Brush PowerBrush => state switch
    {
        ConnectionState.Connected => Success,
        _ when !CanUsePower => PowerIdle,
        _ => Accent
    };
    public System.Windows.Media.Brush PowerGlyph => CanUsePower ? Glyph : GlyphIdle;
    public System.Windows.Media.Brush BadgeBackground => state switch
    {
        ConnectionState.Connected => BadgeOn,
        ConnectionState.Scanning or ConnectionState.PreparingCard or ConnectionState.CheckingServer or ConnectionState.Authenticating or ConnectionState.Connecting or ConnectionState.Disconnecting => BadgeWork,
        ConnectionState.Error or ConnectionState.CleanupRequired => BadgeError,
        _ => BadgeOff
    };
    public System.Windows.Media.Brush StatusForeground => state switch
    {
        ConnectionState.Connected => SuccessText,
        ConnectionState.Error or ConnectionState.CleanupRequired => Danger,
        ConnectionState.Disconnected => Neutral,
        _ => Accent
    };

    public async Task ScanAsync(CancellationToken token, bool manual = false)
    {
        var originalState = State;
        if (manual) State = ConnectionState.Scanning;
        var previous = Selected?.Thumbprint;
        using var timeout = CancellationTokenSource.CreateLinkedTokenSource(token);
        timeout.CancelAfter(TimeSpan.FromSeconds(5));
        try
        {
            if (!File.Exists(NativeFiles.WorkerPath)) throw new VpnException("native_missing");
            if (!File.Exists(NativeFiles.AkisModulePath)) throw new VpnException("akis_missing");
            WorkerReply reply;
            await using (var worker = await WorkerConnection.StartAsync(new() { Operation = "list-akis" }, false, timeout.Token))
                reply = await worker.ReadAsync(timeout.Token);
            if (reply is not { Kind: "ready", Certificates: { } items }) throw new VpnException(reply.Code);
            if (token.IsCancellationRequested || (!manual && !CanPollCard) || (manual && State != ConnectionState.Scanning)) return;
            SetCertificates(items, previous);
            var message = items.Length == 0 ? "E-imza kartı bulunamadı. Kartınızı takın." :
                !NativeFiles.Ready ? Messages.For("native_missing") : "";
            if (Notice != message) Notice = message;
        }
        catch (VpnException error) when (error.Code == "card_cleanup") { throw; }
        catch (Exception error)
        {
            if (token.IsCancellationRequested || (!manual && !CanPollCard)) return;
            SetCertificates([], previous);
            var message = Messages.For(error is VpnException vpn ? vpn.Code : "card_scan");
            if (Notice != message) Notice = message;
        }
        finally
        {
            if (State == ConnectionState.Scanning && !token.IsCancellationRequested)
                State = originalState == ConnectionState.Error ? ConnectionState.Error : ConnectionState.Disconnected;
            Changed(nameof(CanUsePower));
            Changed(nameof(PowerBrush));
            Changed(nameof(PowerGlyph));
        }
    }

    private void SetCertificates(CertificateInfo[] items, string? previous)
    {
        if (Certificates.Count == items.Length && items.All(Certificates.Contains)) return;
        // Update in place so a card that remains selected keeps its edited fields.
        var next = items.FirstOrDefault(c => c.Thumbprint == previous)
            ?? items.FirstOrDefault(c => c.Problem.Length == 0) ?? items.FirstOrDefault();
        foreach (var item in items)
            if (!Certificates.Contains(item)) Certificates.Add(item);
        Selected = Certificates.FirstOrDefault(c => c == next);
        foreach (var item in Certificates.Where(c => !items.Contains(c)).ToArray())
            Certificates.Remove(item);
    }

    private static string CommonName(string issuer)
    {
        var match = CommonNamePattern.Match(issuer);
        return match.Success ? match.Groups[1].Value.Trim() : issuer;
    }

    private static System.Windows.Media.SolidColorBrush Solid(byte r, byte g, byte b)
    {
        var brush = new System.Windows.Media.SolidColorBrush(System.Windows.Media.Color.FromRgb(r, g, b));
        brush.Freeze();
        return brush;
    }

    private void Changed([CallerMemberName] string? name = null) => PropertyChanged?.Invoke(this, new(name));
}
