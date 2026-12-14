# Disruptive integration test for the disposable two-NIC Windows test VM.
# The management NIC must remain separate from the spare.
[CmdletBinding()]
param([Parameter(Mandatory)][string]$Root)
$ErrorActionPreference = 'Stop'
$exe = Join-Path $Root 'omac.exe'
$nic = 'Ethernet 4'
function Invoke-TestConsole {
    $response = & $exe @args --json | ConvertFrom-Json
    if ($LASTEXITCODE -ne 0 -or !$response.ok) { throw "Failed $args $($response.message)" }
    return $response
}
$before = (Invoke-TestConsole show $nic).adapter
if ($env:COMPUTERNAME -ne 'OPENMAC-VM' -or $before.currentMac -ne '52-54-00-AA-BB-CC' -or
    $before.changed -or !$before.dhcpEnabled -or $before.linkStatus -ne 'Up, Operational' -or
    $before.ipv4 -notcontains '10.0.3.15/255.255.255.0' -or
    (Get-NetAdapter -Name 'Ethernet 5').Status -ne 'Up') { throw 'Not the lab spare adapter' }
$id = $before.configId
try {
    $null = Invoke-TestConsole disable $id --timeout 30
    Start-Sleep -Seconds 2
    if ((Get-NetAdapter -Name $nic).Status -ne 'Disabled') { throw 'Device did not disable' }
    $offline = (Invoke-TestConsole show $id).adapter
    if ($offline.enabled -or $offline.name -ne $nic) { throw 'Disabled row incorrect' }
    $rows = (Invoke-TestConsole list --physical).adapters
    if ($rows.configId -notcontains $id) { throw 'Missing disabled physical row' }
    $cleanup = & $exe cleanup $id --dry-run --json | ConvertFrom-Json
    if ($cleanup.ok) { throw 'Disabled adapter eligible for cleanup' }
    $null = Invoke-TestConsole enable $id --timeout 30
    Start-Sleep -Seconds 4
    $online = (Invoke-TestConsole show $id).adapter
    if (!$online.enabled -or $online.linkStatus -ne 'Up, Operational' -or !$online.dhcpEnabled -or
        $online.currentMac -ne $before.currentMac) { throw 'Re-enable failed' }
    'PASS disabled device discovery, physical filter, cleanup guard and re-enable'
}
finally {
    if ((Get-NetAdapter -Name $nic).Status -eq 'Disabled') { Enable-NetAdapter -Name $nic -Confirm:$false }
}
