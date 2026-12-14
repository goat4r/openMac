[CmdletBinding()]
param(
    [string]$OutputRoot = (Join-Path $PSScriptRoot '..\artifacts\live-reference'),
    # GitHub "owner/name". Support, about, update and issues links and the release check derive from it.
    [string]$GitHubRepository = 'goat4r/openMac'
)

$ErrorActionPreference = 'Stop'
if ($GitHubRepository -notmatch '^[A-Za-z0-9][A-Za-z0-9-]{0,38}/[A-Za-z0-9._-]{1,100}$' -or $GitHubRepository -match '/\.\.?$') {
    throw 'GitHubRepository must be a GitHub owner/name such as goat4r/openMac.'
}
$output = [IO.Path]::GetFullPath($OutputRoot).TrimEnd([IO.Path]::DirectorySeparatorChar) + [IO.Path]::DirectorySeparatorChar
$installer = Join-Path $PSScriptRoot 'OpenMAC.Installer.wixproj'
$bootstrapper = Join-Path $PSScriptRoot 'Bootstrapper\OpenMAC.Setup.csproj'

$app = Join-Path $PSScriptRoot '..\src\DZMAC\DZMAC.csproj'
$appFiles = Join-Path $output 'Release\net481'

dotnet build $app -c Release "-p:BaseOutputPath=$output"
if ($LASTEXITCODE -ne 0) {
    throw 'Building OpenMAC failed.'
}

$appConfigPath = Join-Path $appFiles 'OpenMAC.exe.config'
$appConfig = [System.Xml.XmlDocument]::new()
$appConfig.PreserveWhitespace = $true
$appConfig.XmlResolver = $null
$appConfig.Load($appConfigPath)
$repositorySetting = $appConfig.SelectSingleNode('/configuration/appSettings/add[@key="OpenMAC.GitHubRepository"]')
if (!$repositorySetting) {
    throw 'OpenMAC.exe.config is missing the GitHub repository setting.'
}
if ($repositorySetting.GetAttribute('value') -cne $GitHubRepository) {
    $repositorySetting.SetAttribute('value', $GitHubRepository)
    $appConfig.Save($appConfigPath)
}

dotnet build $installer -c Release "-p:BaseOutputPath=$output" "-p:OpenMacAppDirectory=$appFiles" "-p:OpenMacGitHubRepository=$GitHubRepository"
if ($LASTEXITCODE -ne 0) {
    throw 'Building the Windows Installer package failed.'
}

$payloads = Join-Path $output 'Release'
$localizedMsi = Join-Path $payloads 'en-US\OpenMAC.Installer.msi'
Copy-Item -LiteralPath $localizedMsi -Destination (Join-Path $payloads 'OpenMAC.Installer.msi') -Force
$applicationVersion = (Get-Item -LiteralPath (Join-Path $appFiles 'OpenMAC.exe')).VersionInfo.FileVersion
dotnet build $bootstrapper -c Release "-p:BaseOutputPath=$output" "-p:SetupPayloadDirectory=$payloads" "-p:Version=$applicationVersion"
if ($LASTEXITCODE -ne 0) {
    throw 'Building the OpenMAC setup executable failed.'
}

# Release assets: the setup, a portable zip of the application folder, and SHA256SUMS.txt (sha256sum format), which
# OpenMAC's updater checks before it runs a downloaded setup.
$dist = Join-Path $payloads 'dist'
if (Test-Path -LiteralPath $dist) { Remove-Item -LiteralPath $dist -Recurse -Force }
New-Item -ItemType Directory -Path $dist | Out-Null
$setupExe = Join-Path $payloads 'net481\OpenMAC.Setup.exe'
Copy-Item -LiteralPath $setupExe -Destination $dist
$versionText = ([Version]$applicationVersion).ToString(3)
$portableName = "OpenMAC-$versionText-portable.zip"
$staging = Join-Path $output 'portable-staging'
if (Test-Path -LiteralPath $staging) { Remove-Item -LiteralPath $staging -Recurse -Force }
New-Item -ItemType Directory -Path (Join-Path $staging 'x86') | Out-Null
$portableFiles = 'OpenMAC.exe', 'OpenMAC.exe.config', 'omac.exe', 'omac.exe.config', 'oui.db', 'Default.tpf', 'help.html', 'CLIHelp.txt', 'Read Me.txt'
foreach ($name in $portableFiles) {
    $source = Join-Path $appFiles $name
    if (Test-Path -LiteralPath $source) { Copy-Item -LiteralPath $source -Destination $staging }
}
Copy-Item -LiteralPath (Join-Path $appFiles 'x86\OpenMAC.exe') -Destination (Join-Path $staging 'x86')
if (!(Test-Path -LiteralPath (Join-Path $staging 'Default.tpf'))) {
    Copy-Item -LiteralPath (Join-Path $PSScriptRoot '..\assets\Default.tpf') -Destination $staging
}
Copy-Item -LiteralPath (Join-Path $PSScriptRoot '..\LICENSE') -Destination (Join-Path $staging 'LICENSE.txt')
Add-Type -AssemblyName System.IO.Compression.FileSystem
[System.IO.Compression.ZipFile]::CreateFromDirectory($staging, (Join-Path $dist $portableName), [System.IO.Compression.CompressionLevel]::Optimal, $false)
Remove-Item -LiteralPath $staging -Recurse -Force

$sums = Get-ChildItem -LiteralPath $dist -File | Sort-Object Name | ForEach-Object {
    '{0}  {1}' -f (Get-FileHash -LiteralPath $_.FullName -Algorithm SHA256).Hash.ToLowerInvariant(), $_.Name
}
[IO.File]::WriteAllText((Join-Path $dist 'SHA256SUMS.txt'), (($sums -join "`n") + "`n"), [Text.UTF8Encoding]::new($false))
Write-Host "Release assets in $dist"
Get-Content -LiteralPath (Join-Path $dist 'SHA256SUMS.txt') | Write-Host