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
