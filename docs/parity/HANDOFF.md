# OpenMAC handoff

The current release passed 260 tests. Its evidence is in [PARITY.md](<C:/Users/rkfam/Desktop/web-re/lab/tmac-clone/PARITY.md>). The Windows 10 guest is stopped, with `Ethernet 2` restored to its hardware address and no override. [Shutdown receipt](<C:/Users/rkfam/Documents/Codex/2026-11-29/can-2/work/claude-cli-live-2/shutdown-receipt.json>)

## Windows 10 harness

The prepared guest boots with automatic sign-in. The local credentials are in the `AutoLogon` section of [autounattend.xml](<C:/Users/rkfam/Documents/Codex/2026-11-29/can-2/work/win10-vm/staging/autounattend.xml>). Keep the credentials in that file.

Boot the existing test overlay from PowerShell. QMP listens on `127.0.0.1:4444` and the guest agent is forwarded on `127.0.0.1:15980`. The second NIC is on a separate restricted subnet. Keep both networks restricted and both listeners on loopback.

```powershell
$vm = 'C:\Users\rkfam\Documents\Codex\2026-11-29\can-2\work\win10-vm'
$lab = Join-Path $vm 'parity-update-898e5a60'
$image = Join-Path $lab 'session.qcow2'
$qemuArgs = @(
    '-machine', 'q35,accel=whpx',
    '-cpu', 'Haswell-noTSX,hv_relaxed,hv_vapic,hv_spinlocks=0x1fff,hv_time',
    '-smp', '2', '-m', '3072', '-drive', "file=$image,format=qcow2",
    '-netdev', 'user,id=mgmt,restrict=on,hostfwd=tcp:127.0.0.1:15980-:15980',
    '-device', 'e1000e,netdev=mgmt,mac=52:54:00:12:34:56',
    '-netdev', 'user,id=spare,restrict=on,net=10.0.3.0/24',
    '-device', 'e1000,netdev=spare,mac=52:54:00:AA:BB:CC',
    '-qmp', 'tcp:127.0.0.1:4444,server=on,wait=off', '-display', 'none', '-no-reboot'
)
$qemu = Start-Process "$vm\qemu10\qemu-system-x86_64.exe" -ArgumentList $qemuArgs `
    -WorkingDirectory $lab -WindowStyle Hidden -PassThru
$env:PYTHONPATH = $vm
python "$vm\vmctl.py" ping
```

[vmctl.py](<C:/Users/rkfam/Documents/Codex/2026-11-29/can-2/work/win10-vm/vmctl.py>) drives the guest. If `ping` times out after Windows reaches the desktop, run [guest-run-box.py](<C:/Users/rkfam/Documents/Codex/2026-11-29/can-2/work/win10-vm/parity-update-898e5a60/guest-run-box.py>) to start the installed task, then retry. A successful ping identifies `OPENMAC-VM` and reports both lab adapters.

```powershell
python "$lab\guest-run-box.py" 'schtasks /run /tn OpenMACTestAgent'
python "$vm\vmctl.py" ping
python "$vm\vmctl.py" screendump "$lab\handoff-screen.png"
$release = 'C:\Users\rkfam\Desktop\web-re\lab\dzmac-ref\artifacts\live-reference\Release'
python "$vm\vmctl.py" upload "$release\net481\OpenMAC.Setup.exe" 'C:\TestLab\handoff\OpenMAC.Setup.exe'
python "$vm\vmctl.py" exec --file 'C:\path\to\local-test.ps1'
python "$vm\vmctl.py" download 'C:\TestLab\handoff\result.json' "$lab\handoff-result.json"
```

Uploads use host path first. Downloads use guest path first. Use a fresh `C:\TestLab` subfolder for each run and keep adapter tests on the isolated Ethernet 2 adapter. Ethernet 3 carries the task agent. For graceful shutdown, run `python "$vm\vmctl.py" qmp system_powerdown` and wait for the QEMU process to exit.

## Release build

```powershell
Set-Location 'C:\Users\rkfam\Desktop\web-re\lab\dzmac-ref'
.\installer\Build-Setup.ps1
```

Release directory `C:\Users\rkfam\Desktop\web-re\lab\dzmac-ref\artifacts\live-reference\Release`.

| Artifact | Path under Release | SHA-256 |
|---|---|---|
| Application | `net481\OpenMAC.exe` | `B9359F79ABE87A6C247B34971791AFDC7D1B9DAD959817C07952474FEAAB3CFD` |
| Setup | `net481\OpenMAC.Setup.exe` | `B659B45C6A35744EF955E6C8BC8FC3E9A2299F8CFAACDA98591BADBB919A7D82` |
| MSI | `OpenMAC.Installer.msi` | `ABD207D992C1CE562234A9E335C95BA13E3B36FD08077542EF344F8A1408D2B6` |

Current as of the second December 4 run: 260/260 tests. Receipts for rows 4 to 6 are in `C:\Users\rkfam\Documents\Codex\2026-11-29\can-2\work\claude-cli-live-2\`. The guest copy of that run is `C:\TestLab\claudelive2`. It has no hyphens, contains the TMAC copy and the four fixtures, and has the final package installed under `OpenMAC`. The previous package `B814F77B…6C2F0D` and its receipts remain in `claude-cli-live`.

## Open rows

1. ~~**Traffic failed read.**~~ Closed December 4: OpenMAC skips the update like TMAC.
2. ~~**Named-preset CLI.**~~ Closed December 4: Custom, Use Random and Random-02 presets matched TMAC's stored override and original-address record. TMAC ignores `-f` paths that contain a hyphen (recorded in finding 13).
3. ~~**Non-persistent random CLI.**~~ Closed December 4: `-nr` and `-nr02` reverted to the hardware MAC on disable/enable in both apps.

New follow-ups found during those runs:

4. ~~**Persistent CLI timing.**~~ Closed December 4. TMAC's `-m`, `-r`, `-r02`, bare `-m` and MAC presets consistently store the override and change the address only on restart or with `-re`, matching its help. OpenMAC now does the same.
5. ~~**OriginalNetworkAddress writes.**~~ Closed December 4. When a command names a connection, TMAC writes any missing record for each listed connection from its live address, in dashed form. This happens even when the command fails. It never replaces an existing record except with `-ro`, which rewrites it after restoring. OpenMAC now follows the same rule. TMAC's acceptance of an invalid `-m` address is recorded as a reference defect.
6. ~~**Hyphen-path reruns.**~~ Closed December 4. From hyphen-free paths, TMAC applied Original MAC, network-only (including `-re`, `-di` and `-en`) and proxy presets exactly as OpenMAC does. The earlier reference-defect entries were withdrawn from finding 13.

Not covered: whether TMAC's GUI writes the record on startup, and TMAC's handling of disabled or non-present connections when writing it. OpenMAC's CLI skips connections with no live address. After OpenMAC's `-di`, the harness had to re-enable the device through WMI because `Enable-NetAdapter` did not work. TMAC's `-di` left the same Windows problem code (22), and `Enable-NetAdapter` worked afterward. The cause is unexplained.

Installer branding and support URLs, plus the hosted OpenMAC update feed, are waiting on the user's decision. Cross-account removal remains an unverified caveat in the tracker. [Open rows and evidence](<C:/Users/rkfam/Desktop/web-re/lab/tmac-clone/PARITY.md>)
