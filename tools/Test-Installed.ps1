# Run in a Windows lab VM with two adapters and an installed preset collection.
# This matrix never applies network configuration. It writes local reports to a fresh temporary directory.
param([Parameter(Mandatory)][string]$Root)
$ErrorActionPreference='Stop'

$dir=Join-Path ([IO.Path]::GetTempPath()) ('OpenMAC-tests-'+[Guid]::NewGuid().ToString('N'))
New-Item -ItemType Directory -Path $dir | Out-Null
$oldPath=$env:Path
Push-Location
try {
$env:Path=[Environment]::GetEnvironmentVariable('Path','Machine')+';'+[Environment]::GetEnvironmentVariable('Path','User')
if ((Get-Command omac.exe).Source -ne "$root\omac.exe"){throw 'PATH'}
'PATH OK'
Set-Location $dir
$original=(Get-FileHash "$root\Default.tpf").Hash
$results=@{Passed=0}
function Test-Verb([string]$line,[int]$expected=0){
    $a=$line.Split(' ')
    $out=& omac.exe @a --json
    $code=$LASTEXITCODE
    $j=($out | ConvertFrom-Json)
    if ($code -ne $expected -or $j.ok -ne ($expected -eq 0)){throw "$line returned $code $out"}
    $results.Passed++
    "OK $line $code $($j.code)"
}
foreach($line in 'dhcp 1 disable --dry-run','dhcp 1 disable --ipv6 --dry-run','preset associate --dry-run','restart 1 --timeout 10 --dry-run','version','--version','help','list','list --physical','show 1','dhcp 1','ip 1','gateway 1','dns 1','ip 1 --ipv6','dhcp 1 --ipv6','gateway 1 --ipv6','dns 1 --ipv6','proxy show','settings show','settings export preferences.set','settings import preferences.set --dry-run','preset list','preset export copy.tpf','preset list --file copy.tpf','vendor status','vendor lookup 00000C','vendor search Nokia --count 3','vendor update --dry-run','history --count 1','history clear --dry-run','support-info --output support.txt','report --output report.txt','hotspot status','privacy status','update check --dry-run','ip 1 192.0.2.3/255.255.255.0 --dry-run','dns 1 192.0.2.1 --dry-run','gateway 1 192.0.2.1/1 --dry-run','dhcp 1 renew --dry-run','proxy set 192.0.2.1:8080 --dry-run','restore-all --dry-run','restart 1 --dry-run'){Test-Verb $line}
foreach($line in @(
    'help preset', 'traffic 1 --count 2', 'list --all', 'cleanup', 'gui --dry-run', 'gui copy.tpf --dry-run',
    'help gui', 'support-info', 'update download --dry-run', 'update install --dry-run',
    'settings set start-with-windows true --dry-run', 'settings set start-with-windows false --dry-run',
    'agent status', 'rule list', 'schedule list', 'settings set dark-mode true --dry-run',
    'agent pause 1h --dry-run', 'agent pause restart --dry-run', 'agent pause indefinite --dry-run',
    'agent resume --dry-run',
    'settings set all-adapters false --dry-run', 'settings set check-connection true --dry-run',
    'preset create Lab --ip4 192.0.2.4/24 --ip6 2001:db8::1/64 --dns4 192.0.2.2,192.0.2.3 --output lab.tpf',
    'preset edit Lab --file lab.tpf --ip4 dhcp --dns4 clear --output edited.tpf',
    'preset show Lab --file edited.tpf', 'preset apply Lab 1 --file edited.tpf --dry-run',
    'preset remove Lab --file lab.tpf --output removed.tpf --dry-run'
)){Test-Verb $line}
Test-Verb 'gui missing.tpf --dry-run' 1
Test-Verb 'gui report.txt --dry-run' 2
Test-Verb 'list --all --physical' 2
Test-Verb 'update install' 2
Test-Verb 'settings set start-with-windows invalid --dry-run' 2
Test-Verb 'agent pause invalid --dry-run' 2
Test-Verb 'preset create Bad --ip4 0.1.2.3/24 --output bad.tpf' 2
Test-Verb 'preset create Bad --ip4 192.0.2.5/0 --output bad.tpf' 2
Test-Verb 'preset create Bad --ip6 2001:db8::1/0 --output bad.tpf' 2
if (Test-Path bad.tpf) {throw 'Invalid address created a preset file'}
Test-Verb 'ip 1 add 192.0.2.1/33 --dry-run' 2
Test-Verb 'gateway 1 up 192.0.2.1 --dry-run' 2
Test-Verb 'dns 1 add invalid --dry-run' 2
Test-Verb 'traffic 1 --count 0' 2
Test-Verb 'cleanup 1 --dry-run' 2
Test-Verb 'preset create Lab --ip4 dhcp --output lab.tpf' 1
$fields=(& omac.exe preset show Lab --file edited.tpf --json | ConvertFrom-Json).fields
if ($fields.ip4 -ne 'dhcp' -or $fields.ip6 -notcontains '2001:db8::1/64' -or $null -eq $fields.dns4 -or $fields.dns4.Count -ne 0) {throw 'Incorrect edited preset'}
if (Test-Path removed.tpf) {throw 'Dry run created a file'}
$hotspot=& omac.exe hotspot status --json | ConvertFrom-Json
if ($hotspot.state -notin 'on','off','transition','unavailable') {throw 'Missing hotspot state'}
Test-Verb 'show nonexistent123' 3
Test-Verb 'ip 1 bad --dry-run' 2
Test-Verb 'history clear' 2
Test-Verb 'disable 1 --timeout 0 --dry-run' 2
Test-Verb 'preset import copy.tpf --output duplicate.tpf' 2
Test-Verb 'preset rename missing new --output new.tpf' 2
Test-Verb 'report --output report.txt' 1
if ((Get-FileHash "$root\Default.tpf").Hash -ne $original) {throw 'preset changed'}
$support=Get-Content support.txt -Raw
if ($support -match '52[-:]54[-:]00|Ethernet \d+|10\.0\.[23]\.15'){throw 'unexpected identifier'}
if ($support -notmatch 'Recent OpenMAC application events'){throw 'missing event summary'}
if ((Get-Content report.txt -Raw) -notmatch 'OpenMAC'){throw 'empty report'}
"PASSED $($results.Passed) commands, preset and support checks"
$seed=& omac.exe preset defaults seed.tpf --json | ConvertFrom-Json
if (!$seed.ok) {throw 'defaults'}
$a=& omac.exe preset rename 'Automatic IPv4' 'Lab DHCP' --file seed.tpf --output new.tpf --json | ConvertFrom-Json
if (!$a.ok){throw 'rename'}
$b=& omac.exe preset show 'Lab DHCP' --file new.tpf --json | ConvertFrom-Json
if (!$b.ipv4){throw 'missing dhcp'}
'Preset rename and show OK'
} finally {
    Pop-Location
    $env:Path=$oldPath
    Write-Host "Test files saved in $dir"
}
