# Run in a Windows lab VM with two adapters and the standard 1.3 presets.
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
$pass=0
function Test-Verb([string]$line,[int]$expected=0){
    $a=$line.Split(' ')
    $out=& omac.exe @a --json
    $code=$LASTEXITCODE
    $j=($out | ConvertFrom-Json)
    if ($code -ne $expected -or $j.ok -ne ($expected -eq 0)){throw "$line returned $code $out"}
    $script:pass++
    "OK $line $code $($j.code)"
}
foreach($line in 'dhcp 1 disable --dry-run','dhcp 1 disable --ipv6 --dry-run','preset associate --dry-run','restart 1 --timeout 10 --dry-run','version','--version','help','list','list --physical','show 1','dhcp 1','ip 1','gateway 1','dns 1','ip 1 --ipv6','dhcp 1 --ipv6','gateway 1 --ipv6','dns 1 --ipv6','proxy show','settings show','settings export preferences.set','settings import preferences.set --dry-run','preset list','preset export copy.tpf','preset list --file copy.tpf','vendor status','vendor lookup 00000C','vendor search Nokia --count 3','vendor update --dry-run','history --count 1','history clear --dry-run','support-info --output support.txt','report --output report.txt','hotspot status','privacy status','update check --dry-run','ip 1 192.0.2.3/255.255.255.0 --dry-run','dns 1 192.0.2.1 --dry-run','gateway 1 192.0.2.1/1 --dry-run','dhcp 1 renew --dry-run','proxy set 192.0.2.1:8080 --dry-run','restore-all --dry-run','restart 1 --dry-run'){Test-Verb $line}
Test-Verb 'show nonexistent123' 3
Test-Verb 'ip 1 bad --dry-run' 2
Test-Verb 'history clear' 2
Test-Verb 'disable 1 --timeout 0 --dry-run' 2
Test-Verb 'preset import copy.tpf --output duplicate.tpf' 2
Test-Verb 'preset rename missing new --output new.tpf' 2
Test-Verb 'report --output report.txt' 1
if ((Get-FileHash "$root\Default.tpf").Hash -ne $original) {throw 'preset changed'}
if ((Get-Content support.txt -Raw) -match '52-54-00|Ethernet 3|10\.0\.2\.15'){throw 'unexpected identifier'}
if ((Get-Content report.txt -Raw) -notmatch 'OpenMAC'){throw 'empty report'}
"PASSED $pass commands, preset and support checks"
$a=& omac.exe preset rename 'Automatic IPv4' 'Lab DHCP' --output new.tpf --json | ConvertFrom-Json
if (!$a.ok){throw 'rename'}
$b=& omac.exe preset show 'Lab DHCP' --file new.tpf --json | ConvertFrom-Json
if (!$b.ipv4){throw 'missing dhcp'}
'Preset rename and show OK'
} finally {
    Pop-Location
    $env:Path=$oldPath
    Write-Host "Test files saved in $dir"
}
