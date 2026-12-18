# Run in the isolated two-adapter Windows lab VM as an administrator or SYSTEM (for example from a one-off scheduled
# task, because it takes about 15 minutes). It removes any installed OpenMAC, installs setup A to the default folder,
# exercises the background agent, schedules and privacy tools on the spare adapter only, upgrades to setup B while the
# agent runs, removes OpenMAC and installs B again. Progress goes to -Log. The management adapter must never change.
param(
    [string]$SetupA = 'C:\TestLab\agentrun\A.exe',
    [string]$SetupB = 'C:\TestLab\agentrun\B.exe',
    [string]$Spare = 'Ethernet 2',
    [string]$Management = 'Ethernet 3',
    [string]$Log = 'C:\TestLab\agentrun\agent-test.log'
)
$ErrorActionPreference = 'Continue'
Set-Content -Path $Log -Value ("start {0} as {1}" -f (Get-Date -Format s), [Security.Principal.WindowsIdentity]::GetCurrent().Name)
$script:passed = 0
function Say([string]$m) { Add-Content -Path $Log -Value ("{0}  {1}" -f (Get-Date -Format 'HH:mm:ss'), $m) }
function Fail([string]$m) { Say "FAIL $m"; throw $m }
function Pass([string]$m) { $script:passed++; Say "PASS $m" }

function Run([string]$exe, [string[]]$a) {
    $psi = New-Object Diagnostics.ProcessStartInfo $exe
    $psi.Arguments = ($a | ForEach-Object { if ($_ -match '[\s"]') { '"' + ($_ -replace '"', '\"') + '"' } else { $_ } }) -join ' '
    $psi.UseShellExecute = $false; $psi.RedirectStandardOutput = $true; $psi.RedirectStandardError = $true; $psi.CreateNoWindow = $true
    $p = [Diagnostics.Process]::Start($psi)
    $o = $p.StandardOutput.ReadToEndAsync(); $e = $p.StandardError.ReadToEnd(); $p.WaitForExit()
    [pscustomobject]@{ Code = $p.ExitCode; Out = $o.Result; Err = $e }
}

function Omac([string[]]$a, [int]$expect = 0) {
    $r = Run $script:omac ($a + '--json')
    if ($r.Code -ne $expect) { Fail ("omac {0} exit {1} (expected {2}): {3} {4}" -f ($a -join ' '), $r.Code, $expect, $r.Out.Trim(), $r.Err.Trim()) }
    if ($r.Out.Trim()) { return ($r.Out | ConvertFrom-Json) }
}

function WaitFor([scriptblock]$condition, [int]$seconds, [string]$what) {
    $sw = [Diagnostics.Stopwatch]::StartNew()
    while ($sw.Elapsed.TotalSeconds -lt $seconds) {
        try { if (& $condition) { return [int]$sw.Elapsed.TotalSeconds } } catch { }
        Start-Sleep -Seconds 2
    }
    Fail "timed out after $seconds s: $what"
}

function Products {
    @(Get-ItemProperty 'HKLM:\Software\Microsoft\Windows\CurrentVersion\Uninstall\*', 'HKLM:\Software\WOW6432Node\Microsoft\Windows\CurrentVersion\Uninstall\*' -ErrorAction SilentlyContinue |
        Where-Object { $_.DisplayName -match 'OpenMAC|Technitium' -and $_.WindowsInstaller -eq 1 -and $_.PSChildName -match '^\{[0-9A-Fa-f-]+\}$' })
}

function TaskExists([string]$name) { & schtasks.exe /Query /TN $name *> $null; $LASTEXITCODE -eq 0 }
function AgentPid { @(Get-CimInstance Win32_Process -Filter "Name='omac.exe'" | Where-Object { $_.CommandLine -match 'agent run' } | ForEach-Object { $_.ProcessId }) }
function Live { ((Get-NetAdapter -Name $Spare -ErrorAction Stop).MacAddress -replace '-', '').ToUpperInvariant() }
function Override {
    $key = Get-ChildItem 'HKLM:\SYSTEM\CurrentControlSet\Control\Class\{4D36E972-E325-11CE-BFC1-08002BE10318}' -ErrorAction SilentlyContinue |
        Where-Object { (Get-ItemProperty $_.PSPath -Name NetCfgInstanceId -ErrorAction SilentlyContinue).NetCfgInstanceId -eq $script:guid } | Select-Object -First 1
    if ($key) { (Get-ItemProperty $key.PSPath -Name NetworkAddress -ErrorAction SilentlyContinue).NetworkAddress }
}
function GatewayMac {
    # The default gateway, or on a network without one the DHCP server (as the agent does), found independently.
    $gw = (Get-NetIPConfiguration -InterfaceAlias $Spare -ErrorAction Stop).IPv4DefaultGateway.NextHop
    if (-not $gw) {
        $index = (Get-NetAdapter -Name $Spare).ifIndex
        $gw = (Get-CimInstance Win32_NetworkAdapterConfiguration -Filter "InterfaceIndex=$index").DHCPServer
    }
    if (-not $gw) { return $null }
    $null = Test-Connection -ComputerName $gw -Count 1 -Quiet -ErrorAction SilentlyContinue
    $n = Get-NetNeighbor -InterfaceAlias $Spare -IPAddress $gw -ErrorAction SilentlyContinue | Select-Object -First 1
    if ($n -and $n.LinkLayerAddress -and $n.LinkLayerAddress -ne '00-00-00-00-00-00') { $n.LinkLayerAddress.ToUpperInvariant() }
}
function StableFor([string]$network) {
    $secret = [IO.File]::ReadAllBytes("$env:ProgramData\OpenMAC\secret.key")
    $hmac = New-Object System.Security.Cryptography.HMACSHA256 -ArgumentList (, $secret)
    $b = $hmac.ComputeHash([Text.Encoding]::UTF8.GetBytes($script:guid.ToLowerInvariant() + "`n" + $network))
    '{0:X2}{1:X2}{2:X2}{3:X2}{4:X2}{5:X2}' -f (($b[0] -band 0xFC) -bor 0x02), $b[1], $b[2], $b[3], $b[4], $b[5]
}
function RuleEntries([string]$action) {
    $j = Omac @('history', '--count', '5000')
    @($j.entries | Where-Object { $_.configId -eq $script:guid -and $_.source -eq 'rule' -and (-not $action -or $_.action -eq $action) }).Count
}
function Mgmt { $a = Get-NetAdapter -Name $Management; "$($a.MacAddress)|$($a.Status)" }
function CheckMgmt([string]$step) { $now = Mgmt; if ($now -ne $script:mgmt0) { Fail "management adapter changed at ${step}: $($script:mgmt0) -> $now" } }
function Install([string]$setup) {
    $x = Start-Process $setup -ArgumentList '/allusers' -Wait -PassThru
    if ($x.ExitCode -ne 0) { Fail "setup $setup exit $($x.ExitCode)" }
    $p = Products | Where-Object { $_.DisplayVersion -like '1.3.*' } | Select-Object -First 1
    if (-not $p -or -not $p.InstallLocation) { Fail 'installed product not found' }
    $script:root = $p.InstallLocation.TrimEnd('\')
    $script:omac = Join-Path $script:root 'omac.exe'
    $p
}

try {
    $script:mgmt0 = Mgmt
    foreach ($p in Products) {
        $x = Start-Process msiexec.exe -ArgumentList "/x $($p.PSChildName) /qn /norestart" -Wait -PassThru
        Say "removed $($p.DisplayName) $($p.DisplayVersion) $($p.PSChildName): msiexec $($x.ExitCode)"
    }

    $product = Install $SetupA
    Pass "setup A installed in $($script:root) ($($product.PSChildName))"
    if (TaskExists 'OpenMAC Agent') { Fail 'an agent task exists before it was requested' }
    Pass 'installing OpenMAC does not install the agent'

    $na = Get-NetAdapter -Name $Spare
    $script:guid = $na.InterfaceGuid
    $factory = ($na.PermanentAddress -replace '-', '').ToUpperInvariant()
    Say "spare $Spare $($script:guid) factory $factory live $(Live) override $(Override); management $($script:mgmt0)"
    foreach ($r in @((Omac @('rule', 'list')).rules)) { if ($r) { Omac @('rule', 'remove', $r.name) | Out-Null } }
    foreach ($s in @((Omac @('schedule', 'list')).schedules)) { if ($s) { Omac @('schedule', 'remove', $s.name) | Out-Null } }
    if ((Live) -ne $factory -or (Override)) { Omac @('restore', $script:guid) | Out-Null }
    if ((Live) -ne $factory) { Fail "the spare adapter did not start on its factory address: $(Live)" }
    Pass "clean start: no rules or schedules, factory address $factory"

    # 1. The agent is never installed from a place an ordinary user can change.
    $neg = 'C:\TestLab\agent-neg'
    Remove-Item $neg -Recurse -Force -ErrorAction SilentlyContinue
    New-Item -ItemType Directory $neg | Out-Null
    Copy-Item (Join-Path $script:root 'omac.exe'), (Join-Path $script:root 'omac.exe.config') $neg
    $r = Run "$neg\omac.exe" @('agent', 'install', '--yes', '--json')
    if ($r.Code -ne 1 -or $r.Out -notmatch 'ordinary users|owned by a user') { Fail "unsafe install accepted: $($r.Code) $($r.Out) $($r.Err)" }
    if (TaskExists 'OpenMAC Agent') { Fail 'task created from an unsafe location' }
    Remove-Item $neg -Recurse -Force
    Pass "agent install refused from C:\TestLab: $(($r.Out | ConvertFrom-Json).message)"

    # 2. Stable address per network.
    Omac @('rule', 'add', 'spare', '--adapter', $script:guid, '--any', '--stable') | Out-Null
    Omac @('agent', 'install', '--yes') | Out-Null
    $st = $null
    WaitFor { $script:st = Omac @('agent', 'status'); $script:st.installed -and $script:st.running -and $script:st.logonTaskInstalled } 30 'agent running' | Out-Null
    Pass "agent installed and running: $($script:st.program)"
    $secretAcl = Get-Acl "$env:ProgramData\OpenMAC\secret.key"
    if ($secretAcl.Access | Where-Object { $_.IdentityReference -match 'Users|Everyone|Authenticated' }) { Fail 'secret.key is readable by users' }
    $folderAcl = Get-Acl "$env:ProgramData\OpenMAC"
    if ($folderAcl.Access | Where-Object { $_.IdentityReference -match 'Users|Everyone|Authenticated' -and $_.FileSystemRights -match 'Write|Modify|FullControl|Delete|AppendData|CreateFiles' }) { Fail 'the data folder is writable by users' }
    Pass "data folder and machine key are closed to users (owner $($folderAcl.Owner))"
    $gw = $null
    WaitFor { $script:gw = GatewayMac; [bool]$script:gw } 60 'gateway hardware address' | Out-Null
    $expected = StableFor ('gw:' + $script:gw)
    $secs = WaitFor { (Live) -eq $expected } 180 "stable address $expected"
    if ((Override) -ne $expected) { Fail "override $(Override) is not $expected" }
    CheckMgmt 'stable'
    Pass "stable rule applied $expected (router $($script:gw)) in $secs s, matching an independent HMAC"
    $plan = Omac @('rule', 'test', $script:guid)
    if ($plan.network -ne ('gw:' + $script:gw) -or $plan.decision -ne 'none' -or $plan.rule -ne 'spare') { Fail "rule test: $($plan | ConvertTo-Json -Compress)" }
    Pass "rule test agrees: $($plan.network), $($plan.reason)"
    $n1 = RuleEntries $null
    Start-Sleep -Seconds 75
    $n2 = RuleEntries $null
    if ($n2 -ne $n1 -or (Live) -ne $expected) { Fail "changes kept coming: $n1 -> $n2, live $(Live)" }
    Pass "no further changes in 75 s ($n1 rule entries)"
    Omac @('restart', $script:guid) | Out-Null
    WaitFor { (Get-NetAdapter -Name $Spare).Status -eq 'Up' } 60 'spare up after restart' | Out-Null
    Start-Sleep -Seconds 60
    if ((Live) -ne $expected -or (RuleEntries $null) -ne $n2) { Fail "after a reconnect: live $(Live), entries $(RuleEntries $null)" }
    CheckMgmt 'reconnect'
    Pass 'a reconnect keeps the stable address with no new change'

    # 3. A new random address for each connection, once.
    Omac @('rule', 'remove', 'spare') | Out-Null
    Omac @('rule', 'add', 'spare', '--adapter', $script:guid, '--any', '--random') | Out-Null
    $r0 = RuleEntries 'random'
    Start-Sleep -Seconds 40
    if ((RuleEntries 'random') -ne $r0) { Fail 'the random rule changed the address without a new connection' }
    Omac @('restart', $script:guid) | Out-Null
    $secs = WaitFor { (RuleEntries 'random') -ge $r0 + 1 } 150 'a random change after the reconnect'
    $rnd = Live
    if ($rnd -eq $expected -or $rnd -eq $factory -or $rnd.Substring(1, 1) -notmatch '[26AE]') { Fail "random address $rnd" }
    Start-Sleep -Seconds 75
    if ((RuleEntries 'random') -ne $r0 + 1) { Fail "the random rule looped: $(RuleEntries 'random') entries" }
    CheckMgmt 'random'
    Pass "random rule: one new locally administered address $rnd for the new connection ($secs s), none while connected"

    # 4. Factory rule.
    Omac @('rule', 'remove', 'spare') | Out-Null
    Omac @('rule', 'add', 'spare', '--adapter', $script:guid, '--any', '--factory') | Out-Null
    $secs = WaitFor { (Live) -eq $factory -and -not (Override) } 150 'factory rule restore'
    Pass "factory rule restored $factory in $secs s"
    Omac @('rule', 'remove', 'spare') | Out-Null

    # 5. Schedule run on demand.
    Omac @('schedule', 'add', 'spare-sched', '--adapter', $script:guid, '--on', 'every:24h') | Out-Null
    $j = Omac @('schedule', 'run', 'spare-sched', '--yes')
    $s = Live
    if ($s -eq $factory -or $s.Substring(1, 1) -notmatch '[26AE]' -or $j.changes -ne 1) { Fail "schedule run: live $s, changes $($j.changes)" }
    Pass "schedule run changed the address to $s"
    Omac @('schedule', 'remove', 'spare-sched') | Out-Null
    Omac @('restore', $script:guid) | Out-Null
    if ((Live) -ne $factory) { Fail 'restore after the schedule' }
    CheckMgmt 'schedule'
    Pass 'restored the factory address after the schedule'

    # 6. Privacy tools.
    $d0 = (Omac @('privacy', 'duid', 'show')).dhcpv6Duid
    if ($d0) {
        Omac @('privacy', 'duid', 'reset', '--yes') | Out-Null
        if (Get-ItemProperty 'HKLM:\SYSTEM\CurrentControlSet\Services\Tcpip6\Parameters' -Name Dhcpv6DUID -ErrorAction SilentlyContinue) { Fail 'the DUID is still stored after reset' }
        Omac @('privacy', 'duid', 'restore', '--yes') | Out-Null
        $d1 = (Omac @('privacy', 'duid', 'show')).dhcpv6Duid
        if ($d1 -ne $d0) { Fail "DUID restore: $d0 -> $d1" }
        Pass "DHCPv6 DUID reset and restored ($($d0.Length / 2) bytes)"
    }
    else { Say 'SKIP no DHCPv6 DUID stored in this guest' }
    $pendingKey = 'HKLM:\SYSTEM\CurrentControlSet\Control\ComputerName\ComputerName'
    $h0 = (Get-ItemProperty $pendingKey).ComputerName
    $j = Omac @('privacy', 'hostname', 'random', '--yes')
    $pending = (Get-ItemProperty $pendingKey).ComputerName
    if ($pending -ne $j.newName.ToUpperInvariant()) { Fail "pending name $pending, expected $($j.newName)" }
    Omac @('privacy', 'hostname', 'restore', '--yes') | Out-Null
    $pending = (Get-ItemProperty $pendingKey).ComputerName
    if ($pending -ne $h0) { Fail "computer name after restore: $pending, expected $h0" }
    Omac @('privacy', 'hostname', 'restore', '--yes') 2 | Out-Null
    Pass "computer name change to $($j.newName) staged and restored to $h0"
    Omac @('privacy', 'ipv6', 'harden', '--yes') | Out-Null
    Pass "IPv6 privacy hardening ran: $((Omac @('privacy', 'ipv6')).status)"
    Omac @('hotspot', 'sync', $script:guid, '--yes') 1 | Out-Null
    Omac @('hotspot', 'unsync', '--yes') | Out-Null
    Pass 'hotspot sync reports the missing Wi-Fi Direct adapter; unsync has nothing to undo'

    # 7. Agent removal and reinstall from the command line.
    Omac @('agent', 'uninstall', '--yes') | Out-Null
    if ((TaskExists 'OpenMAC Agent') -or (TaskExists 'OpenMAC Agent Logon')) { Fail 'tasks left after agent uninstall' }
    WaitFor { (AgentPid).Count -eq 0 } 30 'the agent process to end' | Out-Null
    Omac @('agent', 'install', '--yes') | Out-Null
    WaitFor { (AgentPid).Count -eq 1 } 30 'the agent process to start' | Out-Null
    Pass 'agent uninstall and install from the command line'

    # 8. Upgrade while the agent runs: the installer stops it before replacing omac.exe and starts it again.
    $before = (AgentPid)[0]
    $oldHash = (Get-FileHash $script:omac).Hash
    $productB = Install $SetupB
    $after = @()
    WaitFor { $script:after = @(AgentPid); $script:after.Count -eq 1 -and $script:after[0] -ne $before } 60 'the agent to run again after the upgrade' | Out-Null
    if ($productB.PSChildName -eq $product.PSChildName) { Fail 'setup B has the same product code as A' }
    Pass ("upgrade to B while the agent ran: exit 0, agent restarted ({0} -> {1}), omac.exe {2} -> {3}" -f $before, $script:after[0], $oldHash.Substring(0, 8), (Get-FileHash $script:omac).Hash.Substring(0, 8))

    # 9. Removing OpenMAC removes the agent and keeps the user's rules and key.
    $x = Start-Process msiexec.exe -ArgumentList "/x $($productB.PSChildName) /qn /norestart" -Wait -PassThru
    if ($x.ExitCode -ne 0) { Fail "removal exit $($x.ExitCode)" }
    if ((TaskExists 'OpenMAC Agent') -or (TaskExists 'OpenMAC Agent Logon')) { Fail 'agent tasks left after removal' }
    if ((AgentPid).Count -ne 0) { Fail 'the agent still runs after removal' }
    if (-not (Test-Path "$env:ProgramData\OpenMAC\automation.json") -or -not (Test-Path "$env:ProgramData\OpenMAC\secret.key")) { Fail 'removal deleted the rules or the key' }
    Pass "removal (exit 0) deleted both agent tasks and kept automation.json and secret.key"
    $null = Install $SetupB
    if (TaskExists 'OpenMAC Agent') { Fail 'reinstalling put the agent back without being asked' }
    CheckMgmt 'end'
    if ((Live) -ne $factory) { Fail "the spare adapter ends on $(Live)" }
    Pass "setup B reinstalled in $($script:root); spare on its factory address; management unchanged"
    Say "DONE passed=$($script:passed)"
}
catch {
    Say ("ABORTED after {0} passes: {1}" -f $script:passed, $_.Exception.Message)
    try {
        if ($script:omac -and (Test-Path $script:omac)) {
            Run $script:omac @('agent', 'uninstall', '--yes') | Out-Null
            foreach ($r in @((Omac @('rule', 'list')).rules)) { if ($r) { Run $script:omac @('rule', 'remove', $r.name) | Out-Null } }
            foreach ($s in @((Omac @('schedule', 'list')).schedules)) { if ($s) { Run $script:omac @('schedule', 'remove', $s.name) | Out-Null } }
            if ($script:guid) { Run $script:omac @('restore', $script:guid) | Out-Null }
        }
    }
    catch { Say "cleanup: $($_.Exception.Message)" }
    Say 'END'
}
