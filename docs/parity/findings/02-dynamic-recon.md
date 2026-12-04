# 02 — Dynamic recon | Technitium MAC Address Changer v6.0.7

**Date:** 2026-11-29  
**Track:** APP-RE  
**Image:** `bin/payload/pe_5_off4612926.exe` (carved TMAC.exe)  
**Installer (not launched):** `bin/extracted/TMACv6.0.7_Setup.exe`

This pass did not run the setup executable, did not write registry values, and did not pass any MAC, IP, proxy, or adapter-reset switch.

## Result

| Question | Result |
|----------|--------|
| Standalone exe runs | **Yes.** GUI process starts unelevated. |
| CLI help captured on stdout/stderr | **No.** |
| Production install touched | **No.** Pre-existing `Program Files (x86)\Technitium\TMACv6.0` timestamps did not change. |

Capture file: `captures/dynamic-cli-help.txt` (empty stdout/stderr). Detail: `captures/pe5-pe-inspect.txt`, `captures/dynamic-cli-help-retry.txt`.

## PE inspect

`sigcheck` and `dumpbin` are not on PATH. `vswhere` is absent. Signature check used `Get-AuthenticodeSignature`.

| Field | Value |
|-------|--------|
| Size | 729,088 bytes |
| SHA256 | `6C3D76C9A4D1652CE25AE8C2BA1907167CFAA0054B8E1325F370C52EAFA74C97` |
| Authenticode | NotSigned |
| Machine | `IMAGE_FILE_MACHINE_I386` — **32-bit PE32** |
| Subsystem | 2 — `IMAGE_SUBSYSTEM_WINDOWS_GUI` |
| Characteristics | `0x10F` — executable, 32-bit, not a DLL |
| ImageBase | `0x400000` |
| Entry | `0x4108` |
| SizeOfImage | `0xC0000` |
| DllCharacteristics | `0x0` (no NX, no ASLR) |
| TimeDateStamp | `0x564DA455` — 2015-11-19 03:28:37Z |
| Sections | `.text`, `.data`, `.rsrc` |
| Version | FileVersion / ProductVersion `6.00.0007` |
| OriginalFilename | `TMAC.exe` (InternalName `TMAC`) |
| Company | Technitium — Technitium MAC Address Changer by Shreyas Zare |
| Copyright | (c) 2015 |
| Manifest `requestedExecutionLevel` | not present in ASCII or UTF-16 |

Same SHA256 as the already-installed `C:\Program Files (x86)\Technitium\TMACv6.0\TMAC.exe`. The carve is the real v6.0.7 image, not a truncated stub.

Runtime support present for a 32-bit process: `SysWOW64\msvbvm60.dll`, `MSCOMCTL.OCX`, `MSCHRT20.OCX`, `COMDLG32.OCX`, `TABCTL32.OCX`. `System32\msvbvm60.dll` is absent, which is normal on 64-bit Windows.

### Imports

**Static import table:** `MSVBVM60.DLL` only. Includes `DllFunctionCall` (VB6 `Declare` thunk) plus the usual VBA runtime names and ordinals.  
**Delay-load directory:** empty.

`SETUPAPI`, `ADVAPI32`, and `WINHTTP` are **not** IAT entries. They are ASCII `Declare` targets resolved through `DllFunctionCall`.

| DLL string in pe_5 | API names beside it |
|--------------------|---------------------|
| `setupapi.dll` | `SetupDiGetClassDevsA`, `SetupDiEnumDeviceInfo`, `SetupDiGetDeviceRegistryPropertyA`, `SetupDiDestroyDeviceInfoList`, `SetupDiSetClassInstallParamsA`, `SetupDiChangeState` |
| `advapi32.dll` | `RegOpenKeyExA`, `RegCloseKey`, `RegCreateKeyA` |
| `C:\WINDOWS\system32\WINHTTP.dll` | `WinHttp` prefix (update / OUI download path). No `WinHttpOpen` string in that cluster. |

`RegSetValueExA` is a separate ASCII hit in the same image (one occurrence). Other late-bind strings: `iphlpapi.dll` (`IpReleaseAddress`, `IpRenewAddress`), `wsock32.dll` (`inet_addr`, `inet_ntoa`), `Shell32.dll` (`SHGetSpecialFolderLocation`), `kernel32` (`GetWindowsDirectoryW`, `GetTempPathW`, `GetSystemDirectoryW`), plus `IsUserAnAdmin`. Nearby kernel/user strings in the SetupAPI cluster (`FormatMessageA`, `RtlMoveMemory`, `Sleep`, `ShellExecuteA`, `lstrcpyA`, `lstrlenA`) are separate declares, not SetupAPI exports.

## Dynamic CLI

Isolated cwd: `captures/dynamic-isolated/`. The payload was copied there and launched with `UseShellExecute=false` (no elevation UI) and stdout/stderr redirected. Timeout then `taskkill /F /T`. Arguments were only `/?` and `-help`.

| Run | Image | Args | Started | Window title | stdout | stderr |
|-----|--------|------|---------|--------------|--------|--------|
| 1 | `pe_5_off4612926.exe` | `/?` | pid 75028, still up at 4s, killed ~13s | Technitium MAC Address Changer | empty | empty |
| 2 | `pe_5_off4612926.exe` | `-help` | pid 31008, same | Technitium MAC Address Changer | empty | empty |
| 3 | copy named `TMAC.exe`, `CLIHelp.txt` beside it | `-help` | pid 71628, killed at 5s | Technitium MAC Address Changer | empty | empty |

Exit code 1 is from the kill, not a clean CLI exit. The GUI subsystem process does not print the usage text. `Usage: tmac` is **not** inside pe_5 (ASCII and UTF-16 counts are 0). pe_5 references the sidecar name `CLIHelp.txt` once in UTF-16. That file is shipped by the installer and holds the usage text, including the `-help` switch. Placing it next to the exe still did not produce console output.

No `tmacv6.set` or other new file appeared in the isolated directory. The only files there are the copies this probe made (`pe_5_off4612926.exe`, `TMAC.exe`, `CLIHelp.txt`).

## Install layout (from strings)

The setup image does not hardcode `C:\Program Files\Technitium\...`. It stores the relative directory `Technitium\TMACv6.0` and a `%app%` placeholder. `SHGetSpecialFolderLocation` is how the 32-bit installer resolves the Program Files folder. The only literal `Program Files` paths in either binary are VB6 compile-time paths:

- `C:\Program Files\Microsoft Visual Studio\VB98\VB6.OLB`
- `C:\Program Files\Microsoft Visual Studio\VB98\VBA6.dll`

### Files under `%app%` (`Technitium\TMACv6.0`)

From the installer string table:

- `TMAC.exe`
- `Installer.exe`
- `CLIHelp.txt`
- `Default.tpf`
- `EULA.txt`
- `help.html`
- `index.css`
- `logo.gif`
- `normal_back_blue_w800.jpg`
- `normal_footer_back_h30.jpg`
- `normal_logo_back.jpg`
- `oui.db`
- `Read Me.txt`

Shortcut targets in the same table: `%app%\TMAC.EXE`, `%app%\help.html`, `%app%\Read Me.txt`, `%app%\EULA.txt`, `%app%\Installer.exe` (uninstall). Desktop-shortcut create/fail strings are in the installer.

### Files under `%sys%`

- `MSCOMCTL.OCX`
- `COMDLG32.OCX`
- `MSCHRT20.OCX`
- `TABCTL32.OCX`

### Uninstall registry (string table)

Key: `SOFTWARE\Microsoft\Windows\CurrentVersion\Uninstall\TMACv6.0`  
Values named in the installer: `NoModify`, `NoRepair`, `DisplayName` (`Technitium MAC Address Changer v6.0`), `DisplayIcon` (`%app%\Installer.exe`), `DisplayVersion`, `HelpLink` (`https://technitium.com`), `InstallLocation`, `Publisher` (`Technitium`), `UninstallString` (`%app%\Installer.exe`), `URLInfoAbout` / `URLUpdateInfo` (`https://technitium.com/tmac`).

A 32-bit installer on 64-bit Windows is redirected to `HKLM\SOFTWARE\WOW6432Node\Microsoft\Windows\CurrentVersion\Uninstall\TMACv6.0`. That key already existed on this machine (read-only query). `InstallLocation` is `C:\Program Files (x86)\Technitium\TMACv6.0`. This pass did not create or modify it.

### Runtime registry strings inside pe_5 (not written)

UTF-16 paths in the app image, listed so the layout is documented. No values were written.

- `SYSTEM\CurrentControlSet\Control\Class\` + value `NetworkAddress` (and `OriginalNetworkAddress`)
- `SYSTEM\CurrentControlSet\Control\Network\{4D36E972-E325-11CE-BFC1-08002BE10318}\`
- `SYSTEM\CurrentControlSet\Control\Nsi\{eb004a01-9b1a-11d4-9123-0050047759bc}\7`
- `SYSTEM\CurrentControlSet\Control\Nsi\{eb004a01-9b1a-11d4-9123-0050047759bc}\10`
- `SYSTEM\CurrentControlSet\Control\Nsi\{eb004a01-9b1a-11d4-9123-0050047759bc}\16`
- `SYSTEM\CurrentControlSet\Services\Tcpip\Linkage`
- `SYSTEM\CurrentControlSet\Services\Tcpip\Parameters\Interfaces\`
- `SYSTEM\CurrentControlSet\services\TCPIP6\Linkage`
- `SYSTEM\CurrentControlSet\services\TCPIP6\Parameters\Interfaces\`
- `SYSTEM\CurrentControlSet\Services\` (Dhcp, IPAddress, SubnetMask, DefaultGateway)

## File paths created

Created by the application: **none observed.**

`bin\payload` file set unchanged. `C:\Program Files\Technitium` does not exist. `C:\Program Files (x86)\Technitium\TMACv6.0` was already installed (files dated 2026-09-16, `tmacv6.set` dated 2026-09-17) and those timestamps were the same after the runs.

Read-only registry snapshot unchanged for:

- `HKLM\SOFTWARE\Microsoft\Windows\CurrentVersion\Uninstall\TMACv6.0`
- `HKLM\SOFTWARE\WOW6432Node\Microsoft\Windows\CurrentVersion\Uninstall\TMACv6.0`
- `HKCU\SOFTWARE\Microsoft\Windows\CurrentVersion\Uninstall\TMACv6.0`
- `HKCU\Software\Technitium`
- `HKLM\Software\Technitium`
- `HKLM\Software\WOW6432Node\Technitium`
- `HKCU\Software\Classes\.tpf`
- NIC class `NetworkAddress` / `OriginalNetworkAddress` values

Probe files written under the target tree:

- `captures/pe5-inspect.ps1`
- `captures/pe5-pe-inspect.txt`
- `captures/pe5-help-retry.ps1`
- `captures/dynamic-cli-help.txt`
- `captures/dynamic-cli-help-retry.txt`
- `captures/dynamic-isolated/pe_5_off4612926.exe`
- `captures/dynamic-isolated/TMAC.exe`
- `captures/dynamic-isolated/CLIHelp.txt` (copy of the existing sidecar, used only for the third launch)
- `findings/02-dynamic-recon.md`

## Attacker can do

No new confirmed finding this pass. Open HYP stays 0.

Do launch carved `pe_5 /?` or `-help` unelevated → GUI main window comes up, stdout stays empty, observed registry and Program Files copies stay as they were → enables nothing beyond a short-lived UI process.
