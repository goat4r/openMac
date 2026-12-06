# OpenMAC handoff

The current release is OpenMAC 1.2.5 in two editions. The public edition is on `goat4r/openMac` (branch `master`, tag `v1.2.5`). The TMAC-parity edition is on `goat4r/openmac-private` (branch `private-parity`, its own tag `v1.2.5`, built from the 1.2.3 source); see PARITY.md section 18. Push `master` to `openmac` and `private-parity` to `private`. The GUI and the CLI after `-re` report the live address outcome, including for simulated Wi-Fi drivers that ignore or reject an address. It passed 294 tests. Its evidence is in [PARITY.md](<C:/Users/rkfam/Desktop/web-re/lab/tmac-clone/PARITY.md>), sections 16 and 17. Earlier releases are in sections 9 to 15.

The Windows 10 guest is stopped. `Ethernet 2` is enabled, on its hardware address `52-54-00-AA-BB-CC`, with no override and the dashed original-address record. The public 1.2.5 edition is installed at `C:\TestLab\claudelive3\OpenMAC` (upgraded in place December 5). `install-edition.ps1` installs any setup over it, and the host-side `matrix.ps1 -Edition parity|public|tmac` runs the full matrix. `C:\TestLab\claudelive3\rst.ps1` runs the GUI restore and change checks. `cli-wifi.ps1` runs CLI checks. `wifi-name.ps1 -Mode on|off` renames the test connection to and from `Wi-Fi` and builds `FakeWifiDriver.exe`. [Shutdown receipt](<C:/Users/rkfam/Documents/Codex/2026-11-29/can-2/work/claude-cli-live-3/shutdown-receipt.json>)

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
| Application | `net481\OpenMAC.exe` | `85240FDD13D42BA3F09A0AEA231884007ED9CD082A86D477C72A9913AAE8A058` |
| Setup | `net481\OpenMAC.Setup.exe` | `00B104BF659E897D7405C0442AA17E1A5430600EBF4A23B1D035A9A94FB4B006` |
| MSI | `OpenMAC.Installer.msi` | `2338B236C946980DD00C9EF026CF87C2A30A30AF00A069B5D276C0EFAC9ECF9D` |

Current as of the third December 4 run: 280/280 tests. Receipts and scripts are in `C:\Users\rkfam\Documents\Codex\2026-11-29\can-2\work\claude-cli-live-3\`. `host-run.ps1` copies every guest receipt back to the host after each call. The scripts are:
- `di.ps1`: disable and re-enable matrix, plus `-re`.
- `ona.ps1`: original-address record cases. TMAC exits through File > Exit because its close box hides it to the tray. OpenMAC answers the association prompt with No and uses File > Exit.
- `inst.ps1`: install and removal steps.
- `wiz.ps1`, `hdr.ps1` and `header-pixels.py`: wizard clicks and header measurement.
- `dlg.ps1` and `menu.ps1`: app dialogs and menus.

The guest copy is `C:\TestLab\claudelive3`, which holds the TMAC copy and the installed package. The fixtures stay in `C:\TestLab\claudelive2`. Earlier receipts remain in `claude-cli-live-2` (`B9359F79…`) and `claude-cli-live`.

## Open rows

1. ~~**Traffic failed read.**~~ Closed December 4: OpenMAC skips the update like TMAC.
2. ~~**Named-preset CLI.**~~ Closed December 4: Custom, Use Random and Random-02 presets matched TMAC's stored override and original-address record. TMAC ignores `-f` paths that contain a hyphen (recorded in finding 13).
3. ~~**Non-persistent random CLI.**~~ Closed December 4: `-nr` and `-nr02` reverted to the hardware MAC on disable/enable in both apps.

New follow-ups found during those runs:

4. ~~**Persistent CLI timing.**~~ Closed December 4. TMAC's `-m`, `-r`, `-r02`, bare `-m` and MAC presets consistently store the override and change the address only on restart or with `-re`, matching its help. OpenMAC now does the same.
5. ~~**OriginalNetworkAddress writes.**~~ Closed December 4. When a command names a connection, TMAC writes any missing record for each listed connection from its live address, in dashed form. This happens even when the command fails. It never replaces an existing record except with `-ro`, which rewrites it after restoring. OpenMAC now follows the same rule. TMAC's acceptance of an invalid `-m` address is recorded as a reference defect.
6. ~~**Hyphen-path reruns.**~~ Closed December 4. From hyphen-free paths, TMAC applied Original MAC, network-only (including `-re`, `-di` and `-en`) and proxy presets exactly as OpenMAC does. The earlier reference-defect entries were withdrawn from finding 13.

7. ~~**`-di` re-enable difference.**~~ Closed December 4. TMAC disables at global scope (`ConfigFlags` 0x1). OpenMAC used WMI, which disables in the current profile only (`CSConfigFlags` 0x1), and `Enable-NetAdapter` and TMAC `-en` cannot undo that. OpenMAC now uses the same `SetupDiChangeState` call. All five re-enable paths work after either app's `-di`, and `-en` and `-re` match. TMAC's `-en` fails on a profile-disabled connection; this is recorded in finding 13.
8. ~~**Record at GUI startup.**~~ Closed December 4. TMAC writes missing or empty records, from the live address, when its main window opens. OpenMAC now does the same.
9. ~~**Record for disabled connections.**~~ Closed December 4. Neither app writes a record for a disabled connection, either at GUI startup or from the CLI.

Still open:
- **Non-present adapters.** The only non-present adapter belongs to a different device, so it was not changed.
- **Installer:**
  - Same-version upgrade installs alongside the old product. Bump the version for releases.
  - The header is 497 × 57 where TMAC's is 497 × 56.
  - The setup bootstrapper shows an empty console window.
  - The header was not measured at 120 or 144 DPI.
- **Updater:**
  - A manual check with no network shows "A task was canceled." instead of "up to date".
  - The GitHub 404 path has not been tested live.

Installer branding and support links now point to `github.com/goat4r/openMac`, and updates come from its GitHub Releases. Live updates need that repository public with a release that has the `OpenMAC.Setup.exe` asset. Cross-account removal remains an unverified caveat in the tracker. [Open rows and evidence](<C:/Users/rkfam/Desktop/web-re/lab/tmac-clone/PARITY.md>)
