[CmdletBinding()]
param()
$ErrorActionPreference = 'Stop'
$projectRoot = Split-Path -Parent $PSScriptRoot
$cachePath = Join-Path $projectRoot '.tools\msys2'
$databasePath = Join-Path $cachePath 'database'
$stagePath = Join-Path $cachePath 'stage'
$nativePath = Join-Path $projectRoot 'native\win-x64'
foreach ($folder in @($cachePath, $databasePath, $stagePath, $nativePath)) {
    New-Item -ItemType Directory -Path $folder -Force | Out-Null
}
$repositoryUrl = 'https://repo.msys2.org/mingw/mingw64'
$databaseArchive = Join-Path $cachePath 'mingw64.db'
Invoke-WebRequest -Uri "$repositoryUrl/mingw64.db" -OutFile $databaseArchive
& tar -xf $databaseArchive -C $databasePath
if ($LASTEXITCODE -ne 0) { throw 'MSYS2 paket dizini açılamadı.' }

$packages = @{}
foreach ($description in Get-ChildItem -LiteralPath $databasePath -Filter desc -Recurse) {
    $fields = @{}
    $key = $null
    foreach ($line in [IO.File]::ReadAllLines($description.FullName)) {
        if ($line -match '^%(.+)%$') { $key = $Matches[1]; $fields[$key] = @() }
        elseif ($line.Length -gt 0 -and $null -ne $key) { $fields[$key] += $line }
    }
    if ($fields.ContainsKey('NAME')) { $packages[$fields['NAME'][0]] = $fields }
}
$queue = [Collections.Generic.Queue[string]]::new()
# Use the MSYS2 archive tool only to extract the official OpenConnect NSIS
# package. The installer is never executed and no registry entries are created.
$queue.Enqueue('mingw-w64-x86_64-7zip')
$seen = [Collections.Generic.HashSet[string]]::new()
$manifest = @()
while ($queue.Count -gt 0) {
    $packageName = $queue.Dequeue()
    if (-not $seen.Add($packageName)) { continue }
    $package = $packages[$packageName]
    if ($null -eq $package) { throw "MSYS2 bağımlılığı bulunamadı: $packageName" }
    foreach ($dependency in $package['DEPENDS']) {
        $dependencyName = ($dependency -split '[<>=]')[0]
        if ($dependencyName.StartsWith('mingw-w64-x86_64-')) { $queue.Enqueue($dependencyName) }
        else { throw "Desteklenmeyen MSYS bağımlılığı: $dependencyName" }
    }
    $fileName = $package['FILENAME'][0]
    if ([IO.Path]::GetFileName($fileName) -ne $fileName) { throw 'Geçersiz paket dosyası adı.' }
    $archive = Join-Path $cachePath $fileName
    $expected = $package['SHA256SUM'][0]
    if (-not (Test-Path -LiteralPath $archive) -or (Get-FileHash -LiteralPath $archive -Algorithm SHA256).Hash -ne $expected) {
        Write-Host "İndiriliyor: $packageName"
        Invoke-WebRequest -Uri "$repositoryUrl/$fileName" -OutFile $archive
    }
    if ((Get-FileHash -LiteralPath $archive -Algorithm SHA256).Hash -ne $expected) { throw "Paket özeti uyuşmuyor: $fileName" }
    $entries = & tar -tf $archive
    if ($LASTEXITCODE -ne 0) { throw "Paket okunamadı: $fileName" }
    foreach ($entry in $entries) {
        if ($entry -match '(^[/\\]|^[A-Za-z]:|(^|[/\\])\.\.([/\\]|$))') { throw 'Güvenli olmayan arşiv yolu.' }
    }
    & tar -xf $archive -C $stagePath
    if ($LASTEXITCODE -ne 0) { throw "Paket açılamadı: $fileName" }
    $manifest += [ordered]@{ name = $packageName; version = $package['VERSION'][0]; file = $fileName; sha256 = $expected; source = "$repositoryUrl/$fileName" }
}
$sevenZip = Get-ChildItem -LiteralPath $stagePath -Recurse -File | Where-Object { $_.Name -in @('7z.exe', '7zz.exe') } | Select-Object -First 1
if ($null -eq $sevenZip) { throw 'Arşiv çıkarma aracı bulunamadı.' }
$openConnectUri = 'https://gitlab.com/openconnect/openconnect/-/jobs/artifacts/v9.21/raw/openconnect-installer-MinGW64-GnuTLS.exe?job=persist-windows-builds-for-tagged-releases'
$installerPath = Join-Path $cachePath 'openconnect-9.21-win-x64.exe'
$installerHash = '6EE9E8EB9BC59EF70BB0717DF7F99703F8A2CCD11D8E45D58A61F9A2E6EF7D00'
if (-not (Test-Path -LiteralPath $installerPath) -or (Get-FileHash -LiteralPath $installerPath -Algorithm SHA256).Hash -ne $installerHash) {
    Invoke-WebRequest -Uri $openConnectUri -OutFile $installerPath
}
if ((Get-FileHash -LiteralPath $installerPath -Algorithm SHA256).Hash -ne $installerHash) { throw 'OpenConnect paket özeti sabitlenen sürümle uyuşmuyor.' }
$extractPath = Join-Path $cachePath 'openconnect-9.21'
& $sevenZip.FullName x $installerPath "-o$extractPath" -y | Out-Null
if ($LASTEXITCODE -ne 0) { throw 'Resmi OpenConnect paketi açılamadı.' }
$library = Get-ChildItem -LiteralPath $extractPath -Recurse -Filter 'libopenconnect-5.dll' | Select-Object -First 1
if ($null -eq $library) { throw 'Resmi pakette OpenConnect DLL bulunamadı.' }
Get-ChildItem -LiteralPath $library.DirectoryName -Filter '*.dll' | Copy-Item -Destination $nativePath -Force
$script = Get-ChildItem -LiteralPath $extractPath -Recurse -Filter 'vpnc-script-win.js' | Select-Object -First 1
if ($null -eq $script) { throw 'Resmi pakette ağ betiği bulunamadı.' }
Copy-Item -LiteralPath $script.FullName -Destination (Join-Path $nativePath 'vpnc-script-win.js') -Force
$manifest += [ordered]@{ name = 'OpenConnect'; version = '9.21'; source = $openConnectUri; sha256 = (Get-FileHash -LiteralPath $installerPath -Algorithm SHA256).Hash }
$licensePath = Join-Path $nativePath 'licenses'
New-Item -ItemType Directory -Path $licensePath -Force | Out-Null
Get-ChildItem -LiteralPath $extractPath -Recurse -File | Where-Object { $_.Name -match '^(COPYING|LICENSE|copyright)' } | Copy-Item -Destination $licensePath -Force

$wintunUri = 'https://www.wintun.net/builds/wintun-0.14.1.zip'
$wintunArchive = Join-Path $cachePath 'wintun-0.14.1.zip'
Invoke-WebRequest -Uri $wintunUri -OutFile $wintunArchive
if ((Get-FileHash -LiteralPath $wintunArchive -Algorithm SHA256).Hash -ne '07C256185D6EE3652E09FA55C0B673E2624B565E02C4B9091C79CA7D2F24EF51') { throw 'Wintun paket özeti uyuşmuyor.' }
$wintunPath = Join-Path $cachePath 'wintun'
Expand-Archive -LiteralPath $wintunArchive -DestinationPath $wintunPath -Force
$wintunDll = Join-Path $wintunPath 'wintun\bin\amd64\wintun.dll'
if ((Get-AuthenticodeSignature -LiteralPath $wintunDll).Status -ne 'Valid') { throw 'Wintun dijital imzası doğrulanamadı.' }
Copy-Item -LiteralPath $wintunDll -Destination $nativePath -Force
Copy-Item -LiteralPath (Join-Path $wintunPath 'wintun\LICENSE.txt') -Destination (Join-Path $licensePath 'Wintun-LICENSE.txt') -Force
$manifest += [ordered]@{ name = 'Wintun'; version = '0.14.1'; source = $wintunUri; sha256 = (Get-FileHash -LiteralPath $wintunArchive -Algorithm SHA256).Hash }
$manifest | ConvertTo-Json -Depth 4 | Set-Content -LiteralPath (Join-Path $nativePath 'sources.json') -Encoding utf8
if (-not (Test-Path -LiteralPath (Join-Path $nativePath 'libopenconnect-5.dll'))) { throw 'OpenConnect DLL bulunamadı.' }
Write-Host "OpenConnect bileşenleri hazır: $nativePath"
Write-Host 'İmzalı Wintun DLL hazır. Bu betik sürücü kurmaz ve VPN bağlantısı başlatmaz.'
