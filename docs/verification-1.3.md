# OpenMAC 1.3.0 preview verification

December 14, 2026 · Windows 10 Enterprise evaluation VM · .NET Framework 4.8.1

**Local preview only.** The installer and portable ZIP are unsigned. Nothing was pushed, tagged, submitted for signing or published.

## Build and installation

| Check | Result |
|---|---|
| Release rebuild | Desktop app, console, x86 helper and tests built successfully |
| Automated suite | 326 passed, 0 failed, 0 skipped |
| Windows setup | Exit 0. The machine PATH resolved the installed console. A second installation preserved the edited preset collection byte for byte |
| Console matrix | 65 cases passed in the VM, plus a separate rename and read-back using a fresh seed file |
| Offline files | Four initial presets, 40,677 vendor assignments, local guide and command reference |
| Portable archive | Extracted into an empty directory. Version, preset list, vendor status, hotspot status and settings worked. The desktop, console and x86 helper matched the installed executables by SHA-256 |
| Metadata | Both file digests matched. WinGet validated the YAML and the Scoop JSON contained the correct ZIP digest |
| Desktop | Verified the classic menus, inspection clipboard, history, network status, support export and normal exit. Changing both switches from the desktop updated the console settings |
| VM shutdown | QEMU accepted the power-down request, exited with code 0 and the overlay passed its disk check |

The matrix checks JSON, exit codes, read operations, expected failures, dry runs and local file writes. It verifies that editing a preset retains untouched IPv6 settings, clearing DNS produces an empty list, the installed preset file stays intact and the support file omits the tested identifiers. A VM check exposed disabled menu items when the backing Windows Forms dropdown was closed. The fix checks each item's own availability. A regression test covers checked, disabled and hidden commands.

## Live checks

- On the secondary Ethernet interface in the disposable VM, the installed console applied two IPv4 addresses, IPv6 and ordered DNS from an edited preset. It added and removed individual IPv4 and IPv6 addresses and a gateway, reordered DNS, sampled traffic and restored DHCP. The management connection was separate.
- A delayed simulated link loss during a 12-second observation window triggered the expected `rolled_back` result and exit code 1. History recorded a successful rollback. The test used the adapter's own factory address. After the simulated link was reconnected, the adapter reported its original address, no override, an operational link and its DHCP address.
- The host Wi-Fi check was read-only. The Intel Wi-Fi 7 BE201 reported current and factory addresses. Windows reported Mobile Hotspot off. The isolated Ethernet VM returned unavailable. Automated tests cover on, off, transition, unknown and the Wi-Fi Direct fallback.
- An earlier preview also passed an upgrade from 1.2.5, recovery of a missing preset seed, live GitHub release lookup, clipboard command, history and adapter detail checks.

## Limits

- Recovery checks the selected link, a usable IP address and a previously responsive IPv4 gateway when available. It cannot establish internet reachability or guarantee a working driver. The simulation did not test switching to a different hardware address.
- Active tethering, Wi-Fi configuration changes, USB removal, registry cleanup, VPN drivers, unattended UAC and a real upgrade to a newer public version were not exercised. No host network configuration was changed.
- WiX reports ICE61 because same-version replacement is enabled. GitHub Actions, signing, WinGet installation and Scoop installation were not run. Package URLs point to a future release and hashes must be regenerated after signing.
- The preview excludes per-network identity rules, scheduled identity rotation and reapplication, a logon agent, linked computer-name or DHCP identifier changes, and hotspot address cloning. Tray actions cover history, restore and support. The clipboard shortcut copies an inspection command. Preset editing from the console supports IP, gateway, DNS and proxy fields plus original or excluded address mode. Full desktop automation remains incomplete.

## Using the files

Setup installs the desktop app, console and 32-bit file dialog helper. Extract the complete portable ZIP before launching it. Compare `Get-FileHash .\OpenMAC.Setup.exe -Algorithm SHA256` with the matching line in SHA256SUMS.txt. A hash checks file integrity. It does not establish the publisher's identity.
