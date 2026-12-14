[CmdletBinding()]
param(
    [Parameter(Mandatory)][string]$Dist,
    [Parameter(Mandatory)][version]$Version,
    [string]$Repository = 'goat4r/openMac'
)
$ErrorActionPreference = 'Stop'
$release = $Version.ToString(3)
if ($Repository -notmatch '^[A-Za-z0-9_.-]+/[A-Za-z0-9_.-]+$') { throw 'Expected owner/repository.' }
$base = "https://github.com/$Repository"
$url = "$base/releases/download/v$release"
$zip = "OpenMAC-$release-portable.zip"
$setupHash = (Get-FileHash -LiteralPath (Join-Path $Dist OpenMAC.Setup.exe) -Algorithm SHA256).Hash
$zipHash = (Get-FileHash -LiteralPath (Join-Path $Dist $zip) -Algorithm SHA256).Hash.ToLowerInvariant()
$encoding = [Text.UTF8Encoding]::new($false)
$metadata = Join-Path $Dist 'manifests'
New-Item -ItemType Directory -Path $metadata -Force | Out-Null
$manifest = @"
PackageIdentifier: goat4r.OpenMAC
PackageVersion: $release
PackageLocale: en-US
Publisher: OpenMAC
PackageName: OpenMAC
PackageUrl: $base
License: GPL-3.0
LicenseUrl: $base/blob/main/LICENSE
ShortDescription: Manage Windows network adapters, IP configuration and presets.
InstallerType: exe
Scope: machine
InstallerSwitches:
  Silent: /default
  SilentWithProgress: /default
Installers:
  - Architecture: neutral
    InstallerUrl: $url/OpenMAC.Setup.exe
    InstallerSha256: $setupHash
ManifestType: singleton
ManifestVersion: 1.6.0
"@
[IO.File]::WriteAllText((Join-Path $metadata 'goat4r.OpenMAC.yaml'),$manifest,$encoding)
$scoop = [ordered]@{
    version = $release
    description = 'Manage Windows network adapters, IP configuration and presets.'
    homepage = $base
    license = 'GPL-3.0-only'
    url = "$url/$zip"
    hash = $zipHash
    bin = 'omac.exe'
    shortcuts = ,@('OpenMAC.exe', 'OpenMAC')
} | ConvertTo-Json -Depth 4
[IO.File]::WriteAllText((Join-Path $metadata 'openmac.json'),$scoop,$encoding)
$lines = "$zipHash  $zip", "$($setupHash.ToLowerInvariant())  OpenMAC.Setup.exe"
[IO.File]::WriteAllText((Join-Path $Dist 'SHA256SUMS.txt'),(($lines -join "`n") + "`n"),$encoding)
