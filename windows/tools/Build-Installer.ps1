[CmdletBinding()]
param(
    [string]$Compiler = '',
    [ValidatePattern('^[A-Za-z0-9][A-Za-z0-9._-]{0,63}$')]
    [string]$PayloadName = 'AdaletVPN-0.3.3'
)
$ErrorActionPreference = 'Stop'
$projectRoot = Split-Path -Parent $PSScriptRoot
if ([string]::IsNullOrWhiteSpace($Compiler)) {
    $command = Get-Command ISCC.exe -ErrorAction SilentlyContinue
    $candidates = @(
        $(if ($command) { $command.Source }),
        (Join-Path $projectRoot '..\.tools\inno-6.7.4\ISCC.exe'),
        $(if (${env:ProgramFiles(x86)}) { Join-Path ${env:ProgramFiles(x86)} 'Inno Setup 6\ISCC.exe' }),
        $(if ($env:ProgramFiles) { Join-Path $env:ProgramFiles 'Inno Setup 6\ISCC.exe' })
    )
    $Compiler = $candidates | Where-Object { $_ -and (Test-Path -LiteralPath $_ -PathType Leaf) } | Select-Object -First 1
    if (!$Compiler) { throw 'Inno Setup 6 is required; specify -Compiler with the path to ISCC.exe.' }
}
$payload = Join-Path $projectRoot "artifacts\$PayloadName"
[xml]$properties = Get-Content -LiteralPath (Join-Path $projectRoot 'Directory.Build.props') -Raw
$version = [string]$properties.Project.PropertyGroup.Version
if ($version -notmatch '^\d+\.\d+\.\d+$') { throw 'Unexpected version' }
$binaryVersion = (Get-Item -LiteralPath (Join-Path $payload 'AdaletVPN.exe')).VersionInfo.FileVersion
if ($binaryVersion -ne "$version.0") { throw "Payload version mismatch: $binaryVersion" }
$setupName = "AdaletVPN-$version-Kurulum"
$output = Join-Path $projectRoot 'artifacts'
$staging = Join-Path $projectRoot ('artifacts\installer-staging-' + [Guid]::NewGuid().ToString('N'))
New-Item -ItemType Directory -Path $staging | Out-Null
$allowedJson = @('AdaletVPN.deps.json','AdaletVPN.runtimeconfig.json','AdaletVPN.Worker.deps.json','AdaletVPN.Worker.runtimeconfig.json','sources.json')
$manifest = @()
foreach ($file in Get-ChildItem -LiteralPath $payload -File -Recurse) {
    $relative = $file.FullName.Substring($payload.Length + 1)
    if ($file.Extension -eq '.pdb') { continue }
    if ($file.Extension -notin '.dll','.exe','.ico','.json','.js','.txt','.md') { throw "Unexpected payload file: $relative" }
    if ($file.Extension -eq '.json' -and $file.Name -notin $allowedJson) { throw "Unexpected JSON: $relative" }
    if ($relative -match '(?i)preferences|credential|cookie|session|\.pfx$|\.p12$|\.pem$|\.key$') { throw "Personal data file rejected: $relative" }
    $destination = Join-Path $staging $relative
    New-Item -ItemType Directory -Path (Split-Path -Parent $destination) -Force | Out-Null
    Copy-Item -LiteralPath $file.FullName -Destination $destination
    $manifest += [pscustomobject]@{ File=$relative; Bytes=$file.Length; SHA256=(Get-FileHash -LiteralPath $destination -Algorithm SHA256).Hash }
}
foreach ($required in @('AdaletVPN.exe','AdaletVPN.Worker.exe','AdaletVPN.dll','Pkcs11Interop.dll','wintun.dll','native\win-x64\akisp11.dll')) {
    if ($required -eq 'native\win-x64\akisp11.dll') {
        if (Test-Path -LiteralPath (Join-Path $staging $required)) { throw 'AKIS driver should not be bundled' }
    } elseif (!(Test-Path -LiteralPath (Join-Path $staging $required))) { throw "Missing: $required" }
}
& $Compiler /Qp "/DPayloadDir=$staging" "/DSetupOutputDir=$output" "/DAppBuildVersion=$version" (Join-Path $projectRoot 'packaging\AdaletVPN.iss')
if ($LASTEXITCODE -ne 0) { throw 'Installer compilation failed' }
$setup = Get-Item -LiteralPath (Join-Path $output "$setupName.exe")
$manifest | ConvertTo-Json -Depth 3 | Set-Content -LiteralPath (Join-Path $output "$setupName-manifest.json") -Encoding utf8
$hash = (Get-FileHash -LiteralPath $setup.FullName -Algorithm SHA256).Hash
"$hash  $($setup.Name)" | Set-Content -LiteralPath ($setup.FullName + '.sha256') -Encoding ascii
Write-Host ('Installer: {0}; {1:N2} MB; installed files: {2:N2} MB; {3} files' -f $setup.FullName,($setup.Length/1MB),(($manifest | Measure-Object Bytes -Sum).Sum/1MB),$manifest.Count)
