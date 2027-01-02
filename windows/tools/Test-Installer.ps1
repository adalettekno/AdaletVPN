[CmdletBinding()]
param([ValidatePattern('^\d+\.\d+\.\d+$')][string]$Version = '0.3.3')
$ErrorActionPreference = 'Stop'
$projectRoot = Split-Path -Parent $PSScriptRoot
$repositoryRoot = Split-Path -Parent $projectRoot
$installer = Join-Path $projectRoot "artifacts\AdaletVPN-$Version-Kurulum.exe"
$manifestPath = Join-Path $projectRoot "artifacts\AdaletVPN-$Version-Kurulum-manifest.json"
$uninstallKey = 'Software\Microsoft\Windows\CurrentVersion\Uninstall\{B07A9C53-DB85-4548-B76D-512122FC9D61}_is1'
foreach ($hive in @('HKCU','HKLM')) {
    if (Test-Path "${hive}:\$uninstallKey") { throw 'An existing installation was found; isolated installer test stopped.' }
}
$testDirectory = [IO.Path]::GetFullPath((Join-Path $repositoryRoot ('.tools\installer-smoke-' + [Guid]::NewGuid().ToString('N'))))
if (!$testDirectory.StartsWith($repositoryRoot + '\.tools\installer-smoke-', [StringComparison]::OrdinalIgnoreCase)) { throw 'Unexpected test path' }
$preferences = Join-Path $env:LOCALAPPDATA 'AdaletVPN\preferences.json'
$preferencesHash = if (Test-Path -LiteralPath $preferences) { (Get-FileHash -LiteralPath $preferences).Hash } else { '' }
[void](New-Item -ItemType Directory -Path (Join-Path $repositoryRoot '.tools\installer-build') -Force)
$install = Start-Process -FilePath $installer -ArgumentList '/VERYSILENT','/SUPPRESSMSGBOXES','/NORESTART','/CURRENTUSER','/NOICONS','/TASKS=',"/DIR=$testDirectory",("/LOG=" + (Join-Path $repositoryRoot '.tools\installer-build\install-test.log')) -WindowStyle Hidden -Wait -PassThru
if ($install.ExitCode -ne 0) { throw "Installer exited $($install.ExitCode)" }
$entry = Get-ItemProperty -LiteralPath "HKCU:\$uninstallKey"
if ($entry.DisplayName -ne 'AdaletVPN' -or $entry.DisplayVersion -ne $Version) { throw 'Uninstall list name or version mismatch' }
Write-Host "PASS uninstall list: $($entry.DisplayName), version $($entry.DisplayVersion)"
$manifest = Get-Content -LiteralPath $manifestPath -Raw | ConvertFrom-Json
foreach ($entry in $manifest) {
    $installed = Join-Path $testDirectory $entry.File
    if (!(Test-Path -LiteralPath $installed) -or (Get-FileHash -LiteralPath $installed).Hash -ne $entry.SHA256) { throw "Installed file mismatch: $($entry.File)" }
}
if (Get-ChildItem -LiteralPath $testDirectory -Recurse -File | Where-Object { $_.Name -match '(?i)preferences|credential|cookie|session' }) { throw 'Unexpected user data file installed' }
Write-Host "PASS installer file integrity: $($manifest.Count) files"
$uninstall = Start-Process -FilePath (Join-Path $testDirectory 'unins000.exe') -ArgumentList '/VERYSILENT','/SUPPRESSMSGBOXES','/NORESTART' -WindowStyle Hidden -Wait -PassThru
if ($uninstall.ExitCode -ne 0) { throw "Uninstaller exited $($uninstall.ExitCode)" }
$deadline = [DateTime]::UtcNow.AddSeconds(20)
while ((Test-Path -LiteralPath (Join-Path $testDirectory 'AdaletVPN.exe')) -and [DateTime]::UtcNow -lt $deadline) { Start-Sleep -Milliseconds 100 }
if (Test-Path -LiteralPath (Join-Path $testDirectory 'AdaletVPN.exe')) { throw 'Uninstaller left application executable behind' }
if (Test-Path "HKCU:\$uninstallKey") { throw 'Uninstaller left registry entry behind' }
$afterHash = if (Test-Path -LiteralPath $preferences) { (Get-FileHash -LiteralPath $preferences).Hash } else { '' }
if ($afterHash -ne $preferencesHash) { throw 'User preferences changed during test' }
Write-Host 'PASS isolated uninstall; user preferences unchanged; application not launched'
