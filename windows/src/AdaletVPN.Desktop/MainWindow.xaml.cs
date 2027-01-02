using System.ComponentModel;
using System.Globalization;
using System.IO;
using System.Runtime.InteropServices;
using System.Windows;
using System.Windows.Input;
using System.Windows.Interop;
using System.Windows.Media;
using System.Windows.Threading;
using AdaletVPN.Core;
using KeyEventArgs = System.Windows.Input.KeyEventArgs;
using MessageBox = System.Windows.MessageBox;

namespace AdaletVPN.Desktop;

public partial class MainWindow : Window
{
    private readonly MainViewModel model = new();
    private readonly VpnClient client = new();
    private readonly CredentialVault vault = new();
    private readonly TrayIcon tray;
    private readonly DispatcherTimer cardTimer = new() { Interval = TimeSpan.FromSeconds(3) };
    private readonly CardAccessCoordinator cardAccess = new();
    private CancellationTokenSource? operation;
    private Task? activeTask;
    private Task? forgetTask;
    private bool closing, allowClose, loadingFields, passwordVisible, pinVisible, forgetting;
    private int fieldGeneration;
    private System.Windows.Media.FontFamily? lastUsernameFont;
    private double lastUsernameSize, lastUsernameDpi;

    public MainWindow()
    {
        InitializeComponent();
        ContentRendered += FirstContentRendered;
        UpdateSecretHints();
        DataContext = model;
        RememberBox.IsChecked = model.Preferences.Remember;
        RememberPinBox.IsChecked = model.Preferences.Remember && model.Preferences.RememberPin;
        ApplyRememberEnabled();
        model.CertificateChanged += LoadSelectedCredentials;
        DpiChanged += (_, _) => PositionUsernameHint();
        // Inherited system font resources can change without editing the field.
        // Recalculate on layout, but only when the effective font or DPI changes.
        UsernameBox.LayoutUpdated += (_, _) => PositionUsernameHint();
        client.ConnectionLost += () => Dispatcher.BeginInvoke(async () =>
        {
            if (closing) return;
            model.State = ConnectionState.Disconnecting;
            try
            {
                await client.DisconnectAsync();
                model.State = ConnectionState.Error; model.Feedback = Messages.For("connection_lost");
                ResumeCardReadsIfOffline();
            }
            catch { model.State = ConnectionState.CleanupRequired; model.Feedback = Messages.For("cleanup"); }
        });
        tray = new TrayIcon
        {
            Icon = new System.Drawing.Icon(Path.Combine(AppContext.BaseDirectory, "adaletvpn.ico")),
            Text = "AdaletVPN · Sertifikalar taranıyor", Visible = true
        };
        var menu = new System.Windows.Forms.ContextMenuStrip();
        menu.Items.Add("AdaletVPN'i aç", null, (_, _) => RestoreWindow());
        menu.Items.Add("Çıkış", null, (_, _) => Dispatcher.Invoke(Close));
        tray.ContextMenuStrip = menu;
        tray.OpenRequested += (_, _) => RestoreWindow();
        cardTimer.Tick += async (_, _) => { if (IsVisible && model.CanPollCard) await ScanCardsAsync(); };
        IsVisibleChanged += (_, _) => UpdateCardPolling();
        model.PropertyChanged += (_, e) =>
        {
            if (!closing && e.PropertyName == nameof(model.State)) tray.Text = TrimTray("AdaletVPN · " + model.Status);
            if (e.PropertyName == nameof(model.State)) UpdateCardPolling();
            if (e.PropertyName == nameof(model.Username)) PositionUsernameHint();
            if (e.PropertyName == nameof(model.CanEdit)) ApplyRememberEnabled();
            if (e.PropertyName == nameof(model.HasError))
                Dispatcher.BeginInvoke(() => { if (!closing) ErrorPopup.IsOpen = IsVisible && model.HasError; });
            if (e.PropertyName == nameof(model.HasNotice))
                Dispatcher.BeginInvoke(() => { if (!closing && !model.HasNotice) NoticePopup.IsOpen = false; });
        };
    }

    private async void WindowLoaded(object sender, RoutedEventArgs e)
    {
        PositionUsernameHint();
        await ScanCardsAsync(manual: true, initial: true);
        UpdateCardPolling();
    }

    private void FirstContentRendered(object? sender, EventArgs e)
    {
        ContentRendered -= FirstContentRendered;
        if (!closing && IsVisible) BringToForeground();
    }

    private void BringToForeground()
    {
        // Raise once, then return to the normal window order. Never keep the
        // application permanently above the user's other programs.
        Topmost = true;
        Activate();
        Topmost = false;
        Focus();
    }

    private async void RefreshClick(object sender, RoutedEventArgs e)
    {
        if (model.CanScan) await ScanCardsAsync(manual: true);
    }

    private void UpdateCardPolling()
    {
        if (IsLoaded && IsVisible && !closing && !forgetting && operation is null &&
            !client.NeedsCleanup && !cardAccess.IsPaused && model.CanPollCard)
            cardTimer.Start();
        else cardTimer.Stop();
    }

    private void ResumeCardReadsIfOffline()
    {
        if (!closing && !client.NeedsCleanup && CardAccessCoordinator.AllowsRead(model.State) && cardAccess.IsPaused)
            cardAccess.Resume();
        UpdateCardPolling();
    }

    private void MarkCardCleanupFailure()
    {
        cardAccess.FailClosed();
        model.BlockCardAccess();
        model.Feedback = Messages.For("card_cleanup");
        cardTimer.Stop();
    }

    private async Task ScanCardsAsync(bool manual = false, bool initial = false)
    {
        if (closing || forgetting || operation is not null || client.NeedsCleanup || cardAccess.IsPaused ||
            (!model.CanScan && !(initial && model.State == ConnectionState.Scanning))) return;
        try
        {
            // The scan has its own deadline; do not interrupt its card cleanup
            // just because the user requested a VPN connection or exit.
            await cardAccess.TryRunAsync(() => model.ScanAsync(CancellationToken.None, manual));
        }
        catch (VpnException error) when (error.Code == "card_cleanup") { MarkCardCleanupFailure(); }
        finally { UpdateCardPolling(); }
    }
    private void FieldChanged(object sender, System.Windows.Controls.TextChangedEventArgs e) { if (!loadingFields) fieldGeneration++; }
    private void SecretChanged(object sender, RoutedEventArgs e) { if (!loadingFields) fieldGeneration++; UpdateSecretHints(); }
    private void PlainChanged(object sender, System.Windows.Controls.TextChangedEventArgs e) { if (!loadingFields) fieldGeneration++; UpdateSecretHints(); }

    private void UpdateSecretHints()
    {
        if (PasswordHint is null || PinHint is null) return;
        PasswordHint.Visibility = (passwordVisible ? PasswordPlain.Text.Length : PasswordBox.Password.Length) == 0 ? Visibility.Visible : Visibility.Collapsed;
        PinHint.Visibility = (pinVisible ? PinPlain.Text.Length : PinBox.Password.Length) == 0 ? Visibility.Visible : Visibility.Collapsed;
    }
    private void UsernameFocused(object sender, RoutedEventArgs e) { if (UsernameBox.Text == "ab") UsernameBox.CaretIndex = UsernameBox.Text.Length; }

    private void PositionUsernameHint()
    {
        if (!IsLoaded) return;
        var size = UsernameBox.FontSize;
        if (double.IsNaN(size) || size <= 0) size = 14;
        var font = UsernameBox.FontFamily;
        var dpi = VisualTreeHelper.GetDpi(this).PixelsPerDip;
        if (Equals(lastUsernameFont, font) && lastUsernameSize == size && lastUsernameDpi == dpi) return;
        lastUsernameFont = font; lastUsernameSize = size; lastUsernameDpi = dpi;
        var text = new FormattedText("ab", CultureInfo.CurrentUICulture, System.Windows.FlowDirection.LeftToRight,
            new Typeface(font, UsernameBox.FontStyle, UsernameBox.FontWeight, UsernameBox.FontStretch),
            size, System.Windows.Media.Brushes.Black, dpi);
        UsernameHint.Margin = new Thickness(UsernameBox.Padding.Left + text.Width + 6, 0, 0, 0);
    }

    private async void LoadSelectedCredentials()
    {
        var selected = model.Selected;
        var generation = ++fieldGeneration;
        loadingFields = true;
        HideReveals();
        PasswordBox.Clear(); PinBox.Clear(); model.Username = "ab";
        loadingFields = false;
        if (selected is not { Problem.Length: 0 } || forgetting || model.State == ConnectionState.Connected) return;
        try
        {
            using var stored = await Task.Run(() => vault.Read(selected.Thumbprint));
            if (stored is null) return;
            if (closing || generation != fieldGeneration || selected != model.Selected || !model.Preferences.Remember || operation is not null) return;
            loadingFields = true;
            model.Username = stored.Username; PasswordBox.Password = stored.Password;
            if (model.Preferences.RememberPin) PinBox.Password = stored.Pin;
            loadingFields = false;
        }
        catch (VpnException error) { if (generation == fieldGeneration) model.Feedback = error.Message; }
        finally { loadingFields = false; }
    }

    private async void PowerClick(object sender, RoutedEventArgs e)
    {
        if (closing || forgetting || model.State is ConnectionState.Scanning or ConnectionState.Disconnecting) return;
        if (operation is not null) { operation.Cancel(); return; }
        if (client.NeedsCleanup) { await DisconnectAsync(); return; }
        if (!model.CanConnect)
        {
            model.Feedback = !NativeFiles.Ready ? Messages.For("native_missing") : model.Selected?.Problem.Length > 0 ? model.Selected.Problem : "Bağlanmak için kullanılabilir bir sertifika seçin.";
            return;
        }
        operation = new();
        cardTimer.Stop();
        fieldGeneration++;
        var pending = ConnectAsync(operation.Token);
        activeTask = pending;
        try { await pending; }
        finally { operation.Dispose(); operation = null; activeTask = null; UpdateCardPolling(); }
    }

    private async Task ConnectAsync(CancellationToken token)
    {
        CommitReveals();
        var certificate = model.Selected!;
        using var credentials = new Credentials { Username = model.Username.Trim(), Password = PasswordBox.Password, Pin = PinBox.Password };
        var keepPassword = false;
        var keepPin = false;
        try
        {
            credentials.Validate(); model.Feedback = ""; model.Notice = "";
            model.State = ConnectionState.PreparingCard;
            await cardAccess.PauseAndDrainAsync();
            token.ThrowIfCancellationRequested();
            await client.ConnectAsync(certificate, credentials, state => model.State = state, token);
            model.State = ConnectionState.Connected;
            model.Detail = "UYAP VPN bağlantısı etkin. Pencereyi sistem tepsisine küçültebilirsiniz.";
            if (model.Preferences.Remember)
            {
                try { await Task.Run(() => vault.Save(certificate.Thumbprint, credentials, model.Preferences.RememberPin)); }
                catch (VpnException) { model.Feedback = "VPN bağlı. Bilgiler Windows şifre kasasına kaydedilemedi."; }
            }
            keepPassword = model.Preferences.Remember;
            keepPin = model.Preferences.Remember && model.Preferences.RememberPin;
        }
        catch (OperationCanceledException)
        {
            model.State = client.NeedsCleanup ? ConnectionState.CleanupRequired : ConnectionState.Disconnected;
            if (token.IsCancellationRequested)
            {
                model.Feedback = "";
                model.Notice = "Bağlantı işlemi iptal edildi.";
                model.Detail = model.Notice;
            }
            else
            {
                model.Notice = "";
                model.Feedback = Messages.For("timeout");
                model.Detail = model.Feedback;
            }
        }
        catch (Exception error)
        {
            model.State = client.NeedsCleanup ? ConnectionState.CleanupRequired : ConnectionState.Error;
            model.Feedback = error is VpnException vpn ? vpn.Message : Messages.For("ipc");
            if (error is VpnException { Code: "card_cleanup" }) MarkCardCleanupFailure();
            if (error is VpnException { Code: "pin_rejected" or "pin_locked" })
            {
                keepPassword = true;
                model.Preferences.RememberPin = false; RememberPinBox.IsChecked = false;
                ApplyRememberEnabled();
                try
                {
                    using var stored = vault.Read(certificate.Thumbprint);
                    if (stored is not null) vault.Save(certificate.Thumbprint, stored, false);
                    model.Preferences.Save();
                }
                catch { model.Feedback += " Kayıtlı PIN kaldırılamadı; Kayıtlı bilgileri sil seçeneğini kullanın."; }
            }
            else if (error is VpnException { Code: "login_rejected" })
            {
                model.Preferences.Remember = model.Preferences.RememberPin = false;
                RememberBox.IsChecked = RememberPinBox.IsChecked = false;
                ApplyRememberEnabled();
                try { vault.Delete(certificate.Thumbprint); model.Preferences.Save(); }
                catch { model.Feedback += " Kasa kaydı silinemedi."; }
            }
        }
        finally
        {
            loadingFields = true;
            HideReveals();
            if (!keepPassword) PasswordBox.Clear();
            if (!keepPin) PinBox.Clear();
            loadingFields = false;
            ResumeCardReadsIfOffline();
        }
    }

    private async Task DisconnectAsync()
    {
        model.State = ConnectionState.Disconnecting;
        try
        {
            await client.DisconnectAsync();
            model.State = ConnectionState.Disconnected; model.Feedback = ""; model.Notice = "";
            ResumeCardReadsIfOffline();
            model.Detail = "Bağlantı kapatıldı. Yeniden bağlanmak için bilgilerinizi girin.";
        }
        catch { model.State = ConnectionState.CleanupRequired; model.Feedback = Messages.For("cleanup"); }
    }

    private void RememberChanged(object sender, RoutedEventArgs e)
    {
        var remember = RememberBox.IsChecked == true;
        if (!remember) RememberPinBox.IsChecked = false;
        ApplyRememberEnabled();
        model.Preferences.Remember = remember;
        model.Preferences.RememberPin = remember && RememberPinBox.IsChecked == true;
        try
        {
            model.Preferences.Save();
            if (!model.Preferences.RememberPin && model.Selected is { } cert)
            {
                using var stored = vault.Read(cert.Thumbprint);
                if (stored?.Pin.Length > 0) vault.Save(cert.Thumbprint, stored, false);
            }
        }
        catch { model.Feedback = "Hatırlama tercihi veya kayıtlı PIN güncellenemedi."; }
    }

    private void ApplyRememberEnabled()
    {
        RememberBox.IsEnabled = model.CanEdit;
        RememberPinBox.IsEnabled = model.CanEdit && RememberBox.IsChecked == true;
        RememberPinBox.ToolTip = RememberBox.IsChecked == true ? "E-imza şifresini hatırla" : "Öncelikle bilgisayar şifresi kaydedilmelidir!";
    }

    private async void ForgetClick(object sender, RoutedEventArgs e)
    {
        if (!model.CanEdit || forgetting) return;
        forgetting = true;
        cardTimer.Stop();
        fieldGeneration++;
        var pending = ForgetCredentialsAsync();
        forgetTask = pending;
        try { await pending; }
        finally { forgetTask = null; forgetting = false; UpdateCardPolling(); }
    }

    private async Task ForgetCredentialsAsync()
    {
        try
        {
            await cardAccess.WaitForIdleAsync();
            await Task.Run(vault.ForgetAll);
            model.Preferences.Remember = false; model.Preferences.RememberPin = false;
            RememberBox.IsChecked = false; RememberPinBox.IsChecked = false;
            ApplyRememberEnabled();
            model.Preferences.Save();
            loadingFields = true;
            HideReveals();
            PasswordBox.Clear(); PinBox.Clear(); model.Username = "ab";
            loadingFields = false;
            model.Feedback = "";
            model.Notice = "Windows kasasındaki tüm AdaletVPN kayıtları silindi.";
            if (!closing && IsVisible) NoticePopup.IsOpen = true;
        }
        catch { model.Feedback = "Kayıtların tamamen silindiği doğrulanamadı. Tekrar deneyin."; }
        finally { loadingFields = false; }
    }

    private async void ReadinessClick(object sender, RoutedEventArgs e)
    {
        var lines = NativeFiles.Check().Select(item => $"{(item.Available ? "✓" : "—")} {item.Label}").ToList();
        if (closing) return;
        if (forgetting || operation is not null || !model.CanScan || cardAccess.IsPaused || client.NeedsCleanup)
            lines.Add("VPN bağlantısı veya başka bir işlem sürerken e-imza kartı yeniden okunmaz.");
        else if (File.Exists(NativeFiles.LibraryPath))
        {
            try
            {
                var ran = await cardAccess.TryRunAsync(async () =>
                {
                    using var timeout = new CancellationTokenSource(TimeSpan.FromSeconds(15));
                    WorkerReply reply;
                    await using (var worker = await WorkerConnection.StartAsync(new() { Operation = "probe" }, false, timeout.Token))
                        reply = await worker.ReadAsync(timeout.Token);
                    lines.Add(reply.Kind == "ready" ? $"✓ OpenConnect {reply.Version} · AKİS imzalama adaptörü" : Messages.For(reply.Code));
                    // A VPN request may have closed the gate during the probe.
                    if (!cardAccess.IsPaused && reply.Kind == "ready" && model.Selected is { Problem.Length: 0 } selected)
                    {
                        await using var certificateWorker = await WorkerConnection.StartAsync(new() { Operation = "check-akis", Thumbprint = selected.Thumbprint }, false, timeout.Token);
                        var certificateReply = await certificateWorker.ReadAsync(timeout.Token);
                        if (certificateReply.Code == "card_cleanup") throw new VpnException("card_cleanup");
                        lines.Add(certificateReply.Kind == "ready" ? "✓ Seçili sertifika AKİS kartından okunabiliyor" : Messages.For(certificateReply.Code));
                    }
                });
                if (!ran) lines.Add("Kart taraması sürüyor; hazır olunca yeniden deneyin.");
            }
            catch (VpnException error) when (error.Code == "card_cleanup") { MarkCardCleanupFailure(); lines.Add(error.Message); }
            catch { lines.Add("OpenConnect başlatılamadı; DLL bağımlılıklarını kontrol edin."); }
        }
        lines.Add($"\nBulunan sertifika: {model.Certificates.Count}");
        lines.Add("Sürücü ve gerçek UYAP bağlantısı ayrıca sınanmalıdır.");
        if (!closing && operation is null) MessageBox.Show(this, string.Join("\n", lines), "AdaletVPN · Hazırlık durumu", MessageBoxButton.OK, MessageBoxImage.Information);
    }

    private void ShowInfo(object sender, RoutedEventArgs e) => InfoPopup.IsOpen = true;
    private void ShowError(object sender, RoutedEventArgs e) => ErrorPopup.IsOpen = true;
    private void ShowNotice(object sender, RoutedEventArgs e) => NoticePopup.IsOpen = true;
    private void CloseError(object sender, RoutedEventArgs e) => ErrorPopup.IsOpen = false;
    private void CloseNotice(object sender, RoutedEventArgs e) => NoticePopup.IsOpen = false;
    private void TitleMinimize(object sender, RoutedEventArgs e) => MinimizeToTray();
    private void TitleMaximize(object sender, RoutedEventArgs e) => WindowState = WindowState == WindowState.Maximized ? WindowState.Normal : WindowState.Maximized;
    private void TitleClose(object sender, RoutedEventArgs e) => Close();

    private void TogglePassword(object sender, RoutedEventArgs e) => ToggleReveal(PasswordBox, PasswordPlain, PasswordEyeOpen, PasswordEyeClosed, PasswordEye, ref passwordVisible, "Şifreyi göster", "Şifreyi gizle");
    private void TogglePin(object sender, RoutedEventArgs e) => ToggleReveal(PinBox, PinPlain, PinEyeOpen, PinEyeClosed, PinEye, ref pinVisible, "PIN'i göster", "PIN'i gizle");

    private void ToggleReveal(System.Windows.Controls.PasswordBox secret, System.Windows.Controls.TextBox plain, UIElement openIcon, UIElement closedIcon, System.Windows.Controls.Button eye, ref bool visible, string showTip, string hideTip)
    {
        loadingFields = true;
        if (!visible)
        {
            plain.Text = secret.Password;
            secret.Visibility = Visibility.Collapsed;
            plain.Visibility = Visibility.Visible;
            openIcon.Visibility = Visibility.Collapsed;
            closedIcon.Visibility = Visibility.Visible;
            visible = true;
            eye.ToolTip = hideTip;
            UpdateSecretHints();
            loadingFields = false;
            plain.Focus();
            plain.CaretIndex = plain.Text.Length;
            return;
        }
        secret.Password = plain.Text;
        plain.Text = "";
        plain.Visibility = Visibility.Collapsed;
        secret.Visibility = Visibility.Visible;
        closedIcon.Visibility = Visibility.Collapsed;
        openIcon.Visibility = Visibility.Visible;
        visible = false;
        eye.ToolTip = showTip;
        UpdateSecretHints();
        loadingFields = false;
        secret.Focus();
    }

    private void CommitReveals()
    {
        loadingFields = true;
        if (passwordVisible) PasswordBox.Password = PasswordPlain.Text;
        if (pinVisible) PinBox.Password = PinPlain.Text;
        HideReveals();
        loadingFields = false;
    }

    private void HideReveals()
    {
        passwordVisible = pinVisible = false;
        PasswordPlain.Text = PinPlain.Text = "";
        PasswordPlain.Visibility = PinPlain.Visibility = Visibility.Collapsed;
        PasswordBox.Visibility = PinBox.Visibility = Visibility.Visible;
        PasswordEyeClosed.Visibility = PinEyeClosed.Visibility = Visibility.Collapsed;
        PasswordEyeOpen.Visibility = PinEyeOpen.Visibility = Visibility.Visible;
        PasswordEye.ToolTip = "Şifreyi göster";
        PinEye.ToolTip = "PIN'i göster";
        UpdateSecretHints();
    }

    private void PinKeyDown(object sender, KeyEventArgs e)
    {
        if (e.Key != Key.Enter) return;
        e.Handled = true;
        PowerClick(sender, e);
    }

    private void WindowStateChanged(object? sender, EventArgs e)
    {
        if (WindowState == WindowState.Minimized) MinimizeToTray();
        var maximized = WindowState == WindowState.Maximized;
        MaximizeIcon.Visibility = maximized ? Visibility.Collapsed : Visibility.Visible;
        RestoreIcon.Visibility = maximized ? Visibility.Visible : Visibility.Collapsed;
        MaximizeButton.ToolTip = maximized ? "Önceki boyuta dön" : "Ekranı kapla";
        MaximizeButton.SetValue(System.Windows.Automation.AutomationProperties.NameProperty, maximized ? "Önceki boyuta dön" : "Ekranı kapla");
    }

    private void MinimizeToTray()
    {
        if (closing || !IsVisible) return;
        tray.Visible = true;
        if (!tray.Visible)
        {
            if (WindowState == WindowState.Minimized) WindowState = WindowState.Normal;
            model.Feedback = "Windows bildirim simgesi oluşturulamadı. Pencere açık bırakıldı.";
            return;
        }
        InfoPopup.IsOpen = ErrorPopup.IsOpen = NoticePopup.IsOpen = false;
        Hide();
    }

    private void RestoreWindow() => Dispatcher.Invoke(() =>
    {
        if (closing) return;
        var wasHidden = !IsVisible;
        Show();
        if (WindowState == WindowState.Minimized) WindowState = WindowState.Normal;
        BringToForeground();
        if (wasHidden && model.CanPollCard) _ = ScanCardsAsync();
    });

    private void WindowKeyDown(object sender, KeyEventArgs e)
    {
        if (e.Key != Key.Escape) return;
        if (operation is not null) { e.Handled = true; operation.Cancel(); return; }
        if (ErrorPopup.IsOpen || InfoPopup.IsOpen || NoticePopup.IsOpen)
        {
            ErrorPopup.IsOpen = InfoPopup.IsOpen = NoticePopup.IsOpen = false;
            e.Handled = true;
        }
    }

    private void WindowSourceInitialized(object? sender, EventArgs e)
    {
        if (PresentationSource.FromVisual(this) is HwndSource source) source.AddHook(ClampToWorkArea);
    }

    private IntPtr ClampToWorkArea(IntPtr hwnd, int msg, IntPtr wParam, IntPtr lParam, ref bool handled)
    {
        if (msg == 0x0112 && (wParam.ToInt64() & 0xfff0) == 0xf020)
        {
            handled = true;
            MinimizeToTray();
            return IntPtr.Zero;
        }
        const int WM_GETMINMAXINFO = 0x0024;
        if (msg != WM_GETMINMAXINFO) return IntPtr.Zero;
        var info = Marshal.PtrToStructure<MinMaxInfo>(lParam);
        var monitor = MonitorFromWindow(hwnd, 2);
        var monitorInfo = new MonitorInfo { cbSize = Marshal.SizeOf<MonitorInfo>() };
        if (!GetMonitorInfo(monitor, ref monitorInfo)) return IntPtr.Zero;
        var work = monitorInfo.rcWork;
        var area = monitorInfo.rcMonitor;
        info.ptMaxPosition.x = work.Left - area.Left;
        info.ptMaxPosition.y = work.Top - area.Top;
        info.ptMaxSize.x = work.Right - work.Left;
        info.ptMaxSize.y = work.Bottom - work.Top;
        Marshal.StructureToPtr(info, lParam, true);
        handled = true;
        return IntPtr.Zero;
    }

    private static string TrimTray(string text) => text.Length <= 63 ? text : text[..63];

    private async void WindowClosing(object? sender, CancelEventArgs e)
    {
        if (allowClose) return;
        e.Cancel = true;
        if (closing) return;
        closing = true; IsEnabled = false;
        fieldGeneration++;
        cardTimer.Stop();
        InfoPopup.IsOpen = ErrorPopup.IsOpen = NoticePopup.IsOpen = false;
        tray.Text = "AdaletVPN · Kapanıyor, bağlantı temizleniyor";
        // Respond immediately. The process and tray icon stay alive until the
        // elevated helper confirms network cleanup; never kill that helper.
        Hide();
        operation?.Cancel();
        if (activeTask is not null) await activeTask;
        if (forgetTask is not null) await forgetTask;
        try { await cardAccess.PauseAndDrainAsync(); }
        catch (VpnException error) when (error.Code == "card_cleanup") { MarkCardCleanupFailure(); }
        if (client.NeedsCleanup) await DisconnectAsync();
        if (client.NeedsCleanup)
        {
            closing = false; IsEnabled = true; RestoreWindow();
            tray.Text = TrimTray("AdaletVPN · " + model.Status);
            MessageBox.Show(this, Messages.For("cleanup"), "AdaletVPN", MessageBoxButton.OK, MessageBoxImage.Warning);
            return;
        }
        cardTimer.Stop();
        tray.Visible = false; tray.ContextMenuStrip?.Dispose(); tray.Icon?.Dispose(); tray.Dispose();
        allowClose = true;
        await Dispatcher.InvokeAsync(Close);
    }

    [StructLayout(LayoutKind.Sequential)]
    private struct WinPoint { public int x, y; }

    [StructLayout(LayoutKind.Sequential)]
    private struct MinMaxInfo
    {
        public WinPoint ptReserved, ptMaxSize, ptMaxPosition, ptMinTrackSize, ptMaxTrackSize;
    }

    [StructLayout(LayoutKind.Sequential)]
    private struct WinRect { public int Left, Top, Right, Bottom; }

    [StructLayout(LayoutKind.Sequential)]
    private struct MonitorInfo
    {
        public int cbSize;
        public WinRect rcMonitor;
        public WinRect rcWork;
        public int dwFlags;
    }

    [DllImport("user32.dll")]
    private static extern IntPtr MonitorFromWindow(IntPtr hwnd, uint flags);

    [DllImport("user32.dll", CharSet = CharSet.Auto)]
    private static extern bool GetMonitorInfo(IntPtr monitor, ref MonitorInfo info);
}
