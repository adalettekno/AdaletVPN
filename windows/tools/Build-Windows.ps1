[CmdletBinding()]
param(
    [switch]$FrameworkDependent,
    [switch]$SkipChecks,
    [switch]$SkipArchive,
    [ValidatePattern('^[A-Za-z0-9][A-Za-z0-9._-]{0,63}$')]
    [string]$OutputName = 'AdaletVPN'
)
$ErrorActionPreference = 'Stop'
$projectRoot = Split-Path -Parent $PSScriptRoot
$repositoryRoot = $projectRoot
while ($true) {
    if (Test-Path -LiteralPath (Join-Path $repositoryRoot '.tools\dotnet\dotnet.exe')) { break }
    $parent = Split-Path -Parent $repositoryRoot
    if ([string]::IsNullOrEmpty($parent) -or $parent -eq $repositoryRoot) { break }
    $repositoryRoot = $parent
}
$localSdk = Join-Path $repositoryRoot '.tools\dotnet\dotnet.exe'
$sdk = if (Test-Path -LiteralPath $localSdk) { $localSdk } else { (Get-Command dotnet -ErrorAction Stop).Source }
$env:DOTNET_CLI_TELEMETRY_OPTOUT = '1'
$env:DOTNET_GENERATE_ASPNET_CERTIFICATE = 'false'
$env:DOTNET_CLI_HOME = Join-Path $repositoryRoot '.tools\cli'
$env:NUGET_PACKAGES = Join-Path $repositoryRoot '.tools\nuget'
$output = Join-Path (Join-Path $projectRoot 'artifacts') $OutputName
$selfContained = if ($FrameworkDependent) { 'false' } else { 'true' }
Push-Location $projectRoot
try {
    & $sdk build AdaletVPN.slnx -c Release --nologo -m:1
    if ($LASTEXITCODE -ne 0) { throw 'Windows derlemesi başarısız.' }
    if (-not $SkipChecks) {
        & $sdk 'tests\AdaletVPN.Checks\bin\Release\net10.0-windows\win-x64\AdaletVPN.Checks.dll'
        if ($LASTEXITCODE -ne 0) { throw 'Otomatik kontroller başarısız.' }
    }
    & $sdk publish src/AdaletVPN.Desktop/AdaletVPN.Desktop.csproj -c Release -r win-x64 --self-contained $selfContained -o $output --nologo -m:1
    if ($LASTEXITCODE -ne 0) { throw 'Arayüz yayın paketi oluşturulamadı.' }
    & $sdk publish src/AdaletVPN.Worker/AdaletVPN.Worker.csproj -c Release -r win-x64 --self-contained $selfContained -o $output --nologo -m:1
    if ($LASTEXITCODE -ne 0) { throw 'Bağlantı yardımcısı yayınlanamadı.' }
    $interopSource = Join-Path $env:NUGET_PACKAGES 'pkcs11interop\5.3.0'
    $interopNotices = Join-Path $output 'native\win-x64\licenses\Pkcs11Interop'
    New-Item -ItemType Directory -Path $interopNotices -Force | Out-Null
    foreach ($notice in @('LICENSE.txt', 'NOTICE.txt')) {
        Copy-Item -LiteralPath (Join-Path $interopSource $notice) -Destination $interopNotices -Force
    }
    Copy-Item -LiteralPath (Join-Path $projectRoot 'README.md') -Destination (Join-Path $output 'README-Windows.md') -Force
    $noticeDir = Join-Path $projectRoot 'third-party'
    $noticeOutput = Join-Path $output 'third-party'
    if (!(Test-Path -LiteralPath (Join-Path $noticeDir 'NOTICE.md'))) { throw 'Missing third-party distribution notices.' }
    New-Item -ItemType Directory -Path $noticeOutput -Force | Out-Null
    Get-ChildItem -LiteralPath $noticeDir -File | Copy-Item -Destination $noticeOutput -Force
    Write-Host "Uygulama: $(Join-Path $output 'AdaletVPN.exe')"
    if (!$SkipArchive) {
        $archive = Join-Path (Join-Path $projectRoot 'artifacts') ($OutputName + '-Windows-x64.zip')
        Compress-Archive -LiteralPath $output -DestinationPath $archive -Force
        Write-Host "Paket: $archive"
    }
}
finally { Pop-Location }
