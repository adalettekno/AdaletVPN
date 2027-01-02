# Offline measurement of the real WPF XAML. This does not create the application's
# code-behind, tray icon, card worker, credential vault or VPN connection.
$ErrorActionPreference = 'Stop'
Add-Type -AssemblyName PresentationFramework,PresentationCore,WindowsBase
$src = Join-Path (Split-Path -Parent $PSScriptRoot) 'src\AdaletVPN.Desktop'
$xamlNS = 'http://schemas.microsoft.com/winfx/2006/xaml'
$presentationNS = 'http://schemas.microsoft.com/winfx/2006/xaml/presentation'
$app = New-Object System.Windows.Application

[xml]$appMarkup = [IO.File]::ReadAllText((Join-Path $src 'App.xaml'))
$dictionary = $appMarkup.SelectSingleNode("//*[local-name()='Application.Resources']/*[local-name()='ResourceDictionary']")
$dictionary.SetAttribute('xmlns', $presentationNS)
$dictionary.SetAttribute('xmlns:x', $xamlNS)
$merged = $dictionary.SelectSingleNode("*[local-name()='ResourceDictionary.MergedDictionaries']")
if ($merged) { [void]$dictionary.RemoveChild($merged) }
$app.Resources = [Windows.Markup.XamlReader]::Parse($dictionary.OuterXml)
$logo = [Windows.Markup.XamlReader]::Parse([IO.File]::ReadAllText((Join-Path $src 'HeaderLogo.xaml')))
$app.Resources.MergedDictionaries.Add($logo)

[xml]$markup = [IO.File]::ReadAllText((Join-Path $src 'MainWindow.xaml'))
$markup.DocumentElement.RemoveAttribute('Class', $xamlNS)
$markup.DocumentElement.RemoveAttribute('Icon')
$events = @('Loaded','Closing','StateChanged','SourceInitialized','PreviewKeyDown','Click','TextChanged','GotKeyboardFocus','PasswordChanged')
foreach ($element in $markup.SelectNodes('//*')) {
    foreach ($name in $events) { $element.RemoveAttribute($name) }
}
$powerNode = $markup.SelectSingleNode("//*[local-name()='Button'][@TabIndex='13']")
$statusNode = $markup.SelectSingleNode("//*[local-name()='TextBlock'][@Text='{Binding StatusLabel}']")
$actionNode = $markup.SelectSingleNode("//*[local-name()='TextBlock'][@Text='{Binding ActionText}']")
$powerNode.SetAttribute('Name', $xamlNS, 'LayoutTestPower')
$statusNode.SetAttribute('Name', $xamlNS, 'LayoutTestStatus')
$actionNode.SetAttribute('Name', $xamlNS, 'LayoutTestAction')
$statusNode.ParentNode.ParentNode.SetAttribute('Name', $xamlNS, 'LayoutTestBadge')
$window = [Windows.Markup.XamlReader]::Parse($markup.OuterXml)
$root = $window.Content
$power = $window.FindName('LayoutTestPower')
$status = $window.FindName('LayoutTestStatus')
$action = $window.FindName('LayoutTestAction')
$badge = $window.FindName('LayoutTestBadge')
$errorButton = $window.FindName('ErrorButton')
$username = $window.FindName('UsernameBox')
$password = $window.FindName('PasswordBox')
$pin = $window.FindName('PinBox')

function Get-Bounds($element) {
    $point = $element.TransformToAncestor($root).Transform([Windows.Point]::new(0,0))
    @( $point.X, $point.Y, $element.ActualWidth, $element.ActualHeight )
}
function Assert-SameBounds($first, $second, $name) {
    for ($i=0; $i -lt 4; $i++) {
        if ([Math]::Abs($first[$i] - $second[$i]) -gt 0.1) { throw "$name moved when the connection state changed" }
    }
}

$cases = @(
    @('Bağlı değil','Bağlan'), @("Sertifikalar`ntaranıyor",'Bağlan'),
    @('Kart bekleniyor','İptal'), @("Sunucu kontrol`nediliyor",'İptal'), @("Kimlik`ndoğrulanıyor",'İptal'),
    @('Bağlanıyor','İptal'), @('Bağlı','Kes'), @("Bağlantı`nkesiliyor",'Kes'),
    @('Hata','Bağlan'), @('Kesmeyi deneyin','Kes')
)
foreach ($font in @(@('Segoe UI',12.0),@('Arial',14.0),@('Tahoma',16.0))) {
    $window.Resources[[Windows.SystemFonts]::MessageFontFamilyKey] = [Windows.Media.FontFamily]::new($font[0])
    $window.Resources[[Windows.SystemFonts]::MessageFontSizeKey] = [double]$font[1]
    $baseline = $null
    foreach ($case in $cases) {
        $status.Text = $case[0]; $action.Text = $case[1]
        $badge.Visibility = if ($case[0] -eq 'Hata') { 'Collapsed' } else { 'Visible' }
        $errorButton.Visibility = if ($case[0] -eq 'Hata') { 'Visible' } else { 'Collapsed' }
        $root.Measure([Windows.Size]::new(560,300))
        $root.Arrange([Windows.Rect]::new(0,0,560,300))
        $root.UpdateLayout()
        if ($power.ActualWidth -lt 65 -or $power.ActualHeight -lt 65) { throw 'Power button size incorrect' }
        if ($username.ActualWidth -le 0 -or $username.ActualHeight -lt 39) { throw 'Username field layout did not measure' }
        if ($username.FontFamily.Source -ne $font[0] -or [Math]::Abs($username.FontSize-$font[1]) -gt 0.1) { throw 'System font resource was not inherited' }
        if ($badge.Visibility -eq 'Visible' -and $status.ActualHeight + 0.1 -lt $status.DesiredSize.Height) { throw 'Status text is vertically clipped' }
        $bounds = @{ Power=(Get-Bounds $power); Username=(Get-Bounds $username); Password=(Get-Bounds $password); Pin=(Get-Bounds $pin) }
        if (!$baseline) { $baseline = $bounds }
        else { foreach ($key in $baseline.Keys) { Assert-SameBounds $baseline[$key] $bounds[$key] $key } }
    }
    Write-Host "PASS $($font[0]) $($font[1]): 10 states; button and form fields remain aligned"
}
Write-Host '30/30 offline layout checks passed; application was not started.'
