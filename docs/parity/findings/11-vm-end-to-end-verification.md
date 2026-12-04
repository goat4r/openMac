# Native Windows 10 VM End-to-End Verification

**Date:** 2026-12-03  
**Guest environment:** Windows 10 Enterprise Evaluation 22H2 (Build 19041/19045 x64) running natively under QEMU 10.2.0 with Windows Hypervisor Platform (`-machine q35,accel=whpx -cpu Haswell-noTSX,hv_relaxed,hv_vapic,hv_spinlocks=0x1fff,hv_time`), `.NET Framework 4.8.1` (`Release = 533325`), interactive Administrator desktop session (`SessionId = 1`), and two `Intel(R) PRO/1000 MT Network Connection` NICs (`Ethernet` for control, `Ethernet 2` `52-54-00-AA-BB-CC` for isolated live mutations).  
**Final verified artifacts:**
- `OpenMAC.exe` SHA-256: `4AA7C2D1B1BCEB0981EBFC07A0C22C2323F270CD604221DEF96799F7F05EDF17`
- `OpenMAC.Installer.msi` SHA-256: `2CEF26BB2876DCC4334C351733C6594445CEBCDA251CD82828797C40A7730A97`
- `OpenMAC.Setup.exe` SHA-256: `AB5BA55131E94BF19E0C1273D2008758811300F0DC13488FE4A79D7961088730`

## 1. Original TMAC 6.0.7 vs OpenMAC File-Menu Text Report

Original `TMACv6.0.7_Setup.exe` installed cleanly (`/default`, exit 0) inside the VM and launched natively. Exporting via `File -> Export Text Report` produced a 3,323-byte report (`tmac-report.txt`, and TMAC automatically opened the saved file in Notepad). OpenMAC exported a 3,326-byte report (`openmac-report.txt`) on the same live three-adapter VM (`Ethernet (Kernel Debugger)`, `Ethernet`, `Ethernet 2`).

Direct line-by-line comparison exposed concrete remaining format differences:
- **Adapter ordering:** TMAC lists `Ethernet (Kernel Debugger)` as Interface #1 followed by `Ethernet` and `Ethernet 2`; OpenMAC appends the Kernel Debugger entry last.
- **Hardware ID:** TMAC writes the PnP hardware ID without the instance suffix (`PCI\VEN_8086&DEV_100E&SUBSYS_11001AF4&REV_03`, `root\kdnic`); OpenMAC writes the full instance ID (`...\3&11583659&0&10`, `ROOT\KDNIC\0000`).
- **Kernel Debugger fields:** TMAC writes uppercase `{2C003F53-...}`, `00-00-00-00-00-00`, `XEROX CORPORATION`, and `DHCPv4 Enabled: True`; OpenMAC writes lowercase `{2c003f53-...}`, blank MAC/vendor, and `DHCPv4 Enabled: False`.
- **IPv6 formatting:** TMAC writes uncompressed uppercase 8-group IPv6 addresses with `%scopeId` on link-local addresses (`FE80:0000:0000:0000:392A:2BF2:B838:9FDA%5/64`), uppercase compressed gateway (`FE80::2 (256)`), and omits the slirp RDNSS `fec0::3`; OpenMAC writes lowercase compressed IPv6 addresses/gateways and includes `IPv6 DNS Server: fec0::3`.

## 2. Live Notification Area (System Tray) Comparison

With both `TMAC.exe` and `OpenMAC.exe` running concurrently in the VM desktop:
- Single left-clicking the tray icon toggled window visibility identically for both apps (`False -> True -> False`).
- Right-clicking the tray icon opened identical 11-slot popup menus (including separators): `Show Window`, `Check For Software Updates`, `Technitium Blog`, `Technitium Website`, `Help Topics`, `About ...`, and `Exit`.

## 3. Interactive Installation, Shortcuts, Live `.tpf` Shell Open, and Removal

- **Interactive `OpenMAC.Setup.exe` install:** Stepped through Welcome, License Agreement, Install Directory, Shortcut Options, and Finish via UI Automation. Installed all 5 files (`OpenMAC.exe`, `OpenMAC.exe.config`, `help.html`, `Read Me.txt`, `LICENSE.txt`) under `C:\Program Files (x86)\OpenMAC`, created all **7** described shortcuts across Public Desktop, Common Start Menu, and `Programs\OpenMAC`, and registered the Add/Remove Programs entry (`OpenMAC 1.2.0.0`).
- **Live `.tpf` file association & Windows ShellExecute:** Using `File -> Associate with Preset Files (.tpf)` registered `HKCU\Software\Classes\.tpf` -> `dzmac.TpfPreset` (`"C:\Program Files (x86)\OpenMAC\OpenMAC.exe" -o "%1"`). Invoking Windows ShellExecute directly on `C:\TestLab\Prøfile & sample — live.tpf` launched the installed `OpenMAC.exe` with the complete quoted filename. Shell-opening a second `.tpf` (`Second & Live Preset.tpf`) reused the single running process (`Count = 1`, same PID).
- **Clean uninstallation:** Running `msiexec.exe /x {6968FD39-687F-4A03-96E9-CBF13E71435F} /qn` exited `0` and removed all 5 MSI-installed files, all 7 shortcuts, and the ARP registry entry (leaving only the runtime-generated 327-byte `default.tpf` in the folder, standard MSI behavior for user-created data files).

## 4. Live Adapter Mutations & Four Bugs Fixed from VM Testing

Testing live mutations on `Ethernet 2` (`Intel(R) PRO/1000 MT Network Connection #2`, `52-54-00-AA-BB-CC`) exposed **four real-world bugs** that were fixed, rebuilt, verified with all 204 host Release tests + 32 MSI costing sessions, and re-verified live inside the VM:
1. **Numbered adapter registry lookup (`AdapterCollaborators.TryValidateAdapterDescription`):** Windows appends ` #2` to `NetworkInterface.Description` for duplicate NIC models while registry `DriverDesc` omits ` #2`, causing `Adapter not found in registry` on every MAC write/restore. Fixed by matching `DriverDesc`/`AdapterModel` with or without trailing ` #\d+`.
2. **Non-persistent MAC revert (`NetworkAdapter.ClearRegistryMacOverride` + `MacRotationService`):** `-nm` left `NetworkAddress` in the registry after re-enabling. Fixed to delete `NetworkAddress` immediately after live verification when `persistOriginalRecord == false`.
3. **Re-enabling disabled adapters via CLI (`CliHandler.TryEnableDisabledAdapterByName`):** `-en` failed after `-di` because disabled adapters disappear from `NetworkInterface.GetAllNetworkInterfaces()`. Fixed with WMI `Win32_NetworkAdapter.Enable()` fallback.
4. **Automatic gateway metric `0` in `.tpf` presets (`NetworkAdapter.TrySetIPv4Gateways`):** Applying TMAC's authentic `Default.tpf` `"Sample Network"` preset (`GatewayMetric = 0`) failed in WMI `SetGateways`. Fixed to omit `GatewayCostMetric` when all metrics are `<= 0`.

Verified live transitions on `Ethernet 2` after fixes:
- `-m 021122334455 -s`: exit `0`, live MAC `02-11-22-33-44-55`, persisted across `-di` (`Status=Disabled`) -> `-en` (`Status=Up`) -> `-re` (`Status=Up`).
- `-ro -s`: exit `0`, restored live MAC to `52-54-00-AA-BB-CC`.
- `-r02 -s` -> `-ro -s`: exit `0`, applied `02-AE-9C-23-46-11` and restored to `52-54-00-AA-BB-CC`.
- `-nm 02AABBCCDDEE -s`: exit `0`, applied `02-AA-BB-CC-DD-EE` in RAM; subsequent native Windows `Disable-NetAdapter` + `Enable-NetAdapter` automatically reverted to `52-54-00-AA-BB-CC`.
- `-i 10.0.3.77/255.255.255.0 -g 10.0.3.2/25 -d 1.1.1.1 -s`: exit `0`, verified `IPv4=10.0.3.77`, `NextHop=10.0.3.2`, `RouteMetric=25`, `DNS=1.1.1.1`.
- `-h -s`, `-rl -s`, `-rn -s`: all exit `0`, verified DHCP enable (`10.0.3.15`), lease release (`[]`), and renew (`10.0.3.15`).
- `-i6 fd00:1234::77/64 -g6 fe80::2/256 -d6 2606:4700:4700::1111 -s` & `-h6 -s`: both exit `0`, verified live IPv6 address and DNS written.
- `-pxy 127.0.0.1:8888 -s` (with `-n "Ethernet 2"`): exit `0`, verified `HKCU\...\Internet Settings` `ProxyEnable=1`, `ProxyServer='127.0.0.1:8888'`.
- `-f RefDefault.tpf -p "Sample Network" -s`: exit `0`, verified `IPv4=192.168.1.2`, `GW=192.168.1.1`, `DNS=192.168.1.1`.

## 5. Live HTTPS Update Check in Installed OpenMAC

With a VM-local HTTPS server (`https://127.0.0.1:18443/release.json`) advertising version `1.2.1.0` and `OpenMAC.Setup.exe`, triggering `Help -> Check for OpenMAC updates...` in the installed OpenMAC GUI queried `/release.json` over TLS and displayed the prompt: `OpenMAC 1.2.1.0 is available. Open the setup download in your browser?` (`Yes` / `No`).
