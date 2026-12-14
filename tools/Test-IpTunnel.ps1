# Run in the isolated two-NIC lab. Only the tunnel created here is removed.
[CmdletBinding()]
param([Parameter(Mandatory)][string]$Root)
$ErrorActionPreference = 'Stop'
$exe = Join-Path $Root 'omac.exe'
if ($env:COMPUTERNAME -ne 'OPENMAC-VM' -or
    !(Get-NetIPAddress -InterfaceAlias 'Ethernet 4' -IPAddress '10.0.3.15' -ErrorAction SilentlyContinue)) {
    throw 'Expected the isolated lab spare'
}
function Invoke-Inspection {
    $result = & $exe @args --json | ConvertFrom-Json
    if ($LASTEXITCODE -or !$result.ok) { throw "$args failed $($result.message)" }
    return $result
}
$name = 'OpenMAC-' + [guid]::NewGuid().ToString('N').Substring(0, 8)
$before = (Invoke-Inspection list).adapters
netsh.exe interface ipv6 add v6v4tunnel $name 10.0.3.15 192.0.2.2
if ($LASTEXITCODE) { throw 'Tunnel creation failed' }
try {
    for ($attempt = 0; $attempt -lt 12; $attempt++) {
        Start-Sleep -Milliseconds 500
        $row = (Invoke-Inspection list --all).adapters | Where-Object name -eq $name
        if ($row.enabled) { break }
    }
    if (!$row.enabled -or !$row.inspectionOnly -or $row.physical -or $row.currentMac -or $row.originalMac) {
        throw "Unexpected tunnel row $row"
    }
    $after = (Invoke-Inspection list).adapters
    if (($after.configId -join ',') -ne ($before.configId -join ',') -or
        (Invoke-Inspection list --physical).adapters.name -contains $name) { throw 'Regular adapter list changed' }
    $details = (Invoke-Inspection show $row.configId).adapter
    if ($details.name -ne $name -or !$details.ipv6 -or !$details.enabled) { throw 'Tunnel details' }
    if (!(Invoke-Inspection ip $name --ipv6).ip) { throw 'No tunnel IPv6' }
    if ((Invoke-Inspection traffic $name --count 1).samples.Count -ne 1) { throw 'Missing sample' }
    foreach ($verb in 'disable','restart','enable','cleanup') {
        $result = & $exe $verb $row.configId --dry-run --json | ConvertFrom-Json
        if ($LASTEXITCODE -ne 2 -or $result.ok -or $result.message -notmatch 'inspection only') {
            throw "Unexpected $verb response $result"
        }
    }
} finally {
    netsh.exe interface ipv6 delete interface $name
    if ($LASTEXITCODE) { throw "Could not remove lab tunnel $name" }
}
if ((Invoke-Inspection list --all).adapters.name -contains $name) { throw 'Stale tunnel' }
'PASS live tunnel discovery, status, filters, IPv6, traffic, write guards and removal'
