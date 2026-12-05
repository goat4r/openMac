# Working-behavior acceptance for OpenMAC

Acceptance covers working behavior in Technitium MAC Address Changer 6.0.7. A reproduced reference failure calls for a successful OpenMAC outcome for the same task. Evidence for an exception needs both the original failure and an OpenMAC check. A missing reference sample, an incidental test-environment limit, or an unexplained difference remains open.

## IPv6 gateway preset save

TMAC showed VB6 error 13 while saving an IPv6 gateway-only preset with gateway `2001:db8:1::1` and metric 256. It also failed to save or export a draft that combined a gateway with other IPv6 and proxy fields. Both failures occurred in the native Windows 10 guest. Finding 12 records the source files and control cases.

The packaged OpenMAC executable opened the 533-byte original TPF, added the same gateway-only record through its preset editor, saved the file and reopened it in a fresh form. Editing and saving again preserved all 623 bytes, including the five existing original records. The new file had SHA-256 `88A6E8FF8DE74F02BBBA5CB6ED24936ECE31D76DF9B617A8762AEBFA6EEA47BF`. The preset stayed as file data throughout the test. Reproduction evidence is in `work/gateway-editor-exception`.

## Vendor database size

Earlier Windows tests recorded a VB6 overflow when original TMAC opened the current 40,600-prefix cache. OpenMAC read and saved that cache and preserved it through a successful HTTP 304 refresh. Earlier OpenMAC packages depended on an existing database or cache for offline display.

The new package includes the 1,940,389-byte factory `oui.db`. Its SHA-256 is `EB13AFF91A8EE50DFDF7B2CBF10E0E975F6D6111298737AB051539A4B9156944`. It matches the installed original and the unique bytes found at offset 2,668,799 in the publisher-verified setup. Portable and MSI payload checks matched the enclosed file. With the system reference application and both test cache paths unavailable, the OpenMAC inventory and report displayed a Cisco vendor name and postal address from the bundled data. An explicit user cache entry took precedence on the same prefix. The dedicated lookup serves informational displays. Random selection uses its existing configured sources. [Publisher archive and checksum](https://technitium.com/tmac/)

## Update transport

The original settings contain `http://go.technitium.com/fwlink/?id=11`. On December 4, a read-only request to the HTTPS form of that link returned 302 to an HTTP destination. The direct HTTPS form of the public file returned 200. OpenMAC requires HTTPS for its own manifest and supplied links. The current public vendor application reference remains version 6.0.7. [Vendor release page](https://technitium.com/tmac/) · [Vendor update endpoint](https://go.technitium.com/fwlink/?id=11)

A Windows 10 test installed OpenMAC 1.2.0.0, started an HTTPS manifest for a scratch 1.2.1.0 build, and used the installed application's update menu. OpenMAC rejected a manifest with a nonstandard setup filename. With the expected filename and a locally trusted certificate valid for the loopback address, accepting the prompt opened Edge. Edge requested the setup and received the same bytes as the locally built installer. The offline guest could not complete Edge's cloud reputation check. A separate download used the same trusted HTTPS origin and matched the SHA-256 before installation. The upgrade exited 0, replaced the old product registration with 1.2.1.0, matched the expected new executable, and retained the 533-byte preset. The 1.2.1.0 package is a test build. Evidence is in `work/win10-vm/parity-update-898e5a60/upgrade-result.json`. [Microsoft loopback certificate example](https://learn.microsoft.com/en-us/powershell/module/pki/new-selfsignedcertificate?view=windowsserver2019-ps)

## Version-1 settings comparison

The test used a synthetic 104-byte version-1 file built from a mixed four-flag header and the original installed updater record. Both applications disabled automatic updates, enabled the tray icon, disabled tray animation, disabled the association check and defaulted the speed display to kilobytes. Turning the speed option off produced the same 105-byte version-2 file in both apps. The SHA-256 was `3B26E8D90AB90C4271D3D72D5E764CD327AB5426FA9216A79F0F79597A75FADD`. This directly verifies the current TMAC reader and writer on the same input OpenMAC uses. Evidence is in `work/settings-v1-interchange` and `work/win10-vm/parity-update-898e5a60`.

## Documented standalone proxy forms

The publisher's help shows a standalone proxy command with an endpoint to enable the setting and a bare flag to disable it. Both commands produced an error in TMAC 6.0.7 and left the WinINet state unchanged. Silent mode hid the error. The same binary succeeded in both cases when the local Windows connection was named. The packaged OpenMAC executable performed the intended operation in all six cases. The guest used a loopback endpoint and restored the starting Windows settings after each test. [Publisher help](https://technitium.com/tmac/help.html) · [TMAC receipt](<C:/Users/rkfam/Documents/Codex/2026-11-29/can-2/work/win10-vm/parity-update-898e5a60/proxy-full-reference.json>) · [OpenMAC receipt](<C:/Users/rkfam/Documents/Codex/2026-11-29/can-2/work/win10-vm/parity-update-898e5a60/proxy-full-openmac.json>)

## IPv6 CLI readback

With the named test interface, TMAC returned 0 after the standalone address and gateway commands yet Windows contained neither requested value. The same Windows readback after running packaged OpenMAC showed the requested /64 address. The link-local default gateway and metric appeared in both active and persistent route stores. Both apps stored the same ordered DNS servers. [Standalone Windows receipt](<C:/Users/rkfam/Documents/Codex/2026-11-29/can-2/work/win10-vm/parity-update-898e5a60/ipv6-standalone-commands.json>)

The isolated DHCPv6 server issued a real lease. Both apps released it and renewed it. Starting with router discovery disabled, the original saved an enable setting but did not start live discovery. The packaged OpenMAC command enabled router discovery in both Windows policy stores. Windows then acquired the lease and DNS setting when it renewed. [TMAC receipt](<C:/Users/rkfam/Documents/Codex/2026-11-29/can-2/work/win10-vm/parity-update-898e5a60/dhcp6-reference-and-partial.json>) · [OpenMAC active configuration receipt](<C:/Users/rkfam/Documents/Codex/2026-11-29/can-2/work/win10-vm/parity-update-898e5a60/dhcp6-active-candidate.json>)

## Network-only and proxy named presets (withdrawn)

An earlier entry recorded that TMAC returned 0 without applying a network-only preset and stayed disabled after a preset restart. Section 2 also recorded that TMAC ignored the proxy-only preset. Those runs loaded presets from hyphenated folders, which TMAC ignores (see below). On December 4 the same fixtures were rerun from `C:\TestLab\claudelive2`. TMAC applied the network-only preset alone and over conflicting manual IPv4 and IPv6 flags in either order. It also applied the preset with `-re` and restarted to Up, with `-di`, and with `-en` on a disabled connection. It applied the proxy-only preset alone and over a conflicting `-pxy` in either order. It also applied Original MAC Address from the explicit factory file. These are working TMAC behaviors, and OpenMAC matched each one. They are no longer reference defects. [Hyphen-free TMAC receipt](<C:/Users/rkfam/Documents/Codex/2026-11-29/can-2/work/claude-cli-live-2/TMAC-receipt.json>) · [OpenMAC receipt](<C:/Users/rkfam/Documents/Codex/2026-11-29/can-2/work/claude-cli-live-2/OpenMAC-b935-receipt.json>) · [Earlier hyphenated TMAC receipt](<C:/Users/rkfam/Documents/Codex/2026-11-29/can-2/work/named-preset-cli/native-tmac.json>)

## Original v4.5 preset filename

The authenticated Technitium v4.5 installer ships a 118-byte version-0 preset as `presets.tpf`. TMAC 6.0.7 displayed VB6 error 424 on that exact file. The same bytes imported successfully with a `.cpf` filename. Packaged OpenMAC accepted the original filename, displayed the same DHCP-only profile and saved the same 433-byte TPF as TMAC. The ordinary modern TPF import still used its existing picker. [Reference error](<C:/Users/rkfam/Documents/Codex/2026-11-29/can-2/work/win10-vm/parity-update-898e5a60/tmac45-original-suffix-ready.png>) · [Release output comparison](<C:/Users/rkfam/Documents/Codex/2026-11-29/can-2/work/legacy-cpf-v0/provenance/release-2074c920a2f9/comparisons.json>)

## Uninstallation with an edited default preset

On December 4, released TMAC 6.0.7 showed a startup warning, welcome screen, confirmation on Cancel, progress and a Finish page. It reported that its directories could not be deleted. Normal removal deleted the executable, vendor database and the 515-byte `Default.tpf` that TMAC had rewritten after a real import. It kept the settings file byte for byte and left the registered shell command pointing to its removed executable. OpenMAC treats the edited preset as user data and clears its own obsolete command when the exact owned registration is eligible. [TMAC completion screen](<C:/Users/rkfam/Documents/Codex/2026-11-29/can-2/work/win10-vm/parity-update-898e5a60/original-removal-complete.png>) · [TMAC removal receipt](<C:/Users/rkfam/Documents/Codex/2026-11-29/can-2/work/win10-vm/parity-update-898e5a60/original-removal-after.json>)

## Earlier OpenMAC uninstall correction

The earlier OpenMAC installer left four per-user values pointing to the removed executable. The corrected installer clears those values after successful full removal when they still describe the exact uninstalled command and icon. The tests covered 14 private registry cases, including altered handlers, protected Windows choices and an executable that is still present. Seven MSI conditions cover the action's scheduling.

The exact six-file package installed and removed product `{F56E0262-3689-437D-82CD-F68919BBCF41}` in Windows 10. It matched all six file hashes and seven shortcuts, removed the bundled database, cleared the four verified stale values and preserved all other captured association values and presets. The guest receipt is in `work/installer-dialog-audit/guest-package-bf2a4a301b51`.

| Earlier six-file package artifact | SHA-256 |
|---|---|
| `OpenMAC.exe` | `5E5C079C0BEEC95DF66CB2363770489DC133FB07C44766B135C8F71DC2A00B18` |
| `OpenMAC.Setup.exe` | `968A3DE2D6AE936F93892E4A81812B13D981480AF79AC2133A0A41B76380116D` |
| `OpenMAC.Installer.msi` | `4A4E4C54814A8750A033EBD89FD9D0CEC1D48F45177B6860E698E86B67501B89` |

The exact packaged executable passed 206 tests. Both chart replays again matched 1,350,184 comparable RGB pixels per architecture. The six-file MSI passed all 32 costing cases. Its folder page reported 2811 KB of required space.

## Hyphenated preset file path

TMAC 6.0.7 splits its command line at hyphens, including inside quoted values. On December 4, `-n "Ethernet 2" -f "<path>" -p "<name>" -s` exited 0 and left the Windows guest adapter unchanged whenever the path contained a hyphen. It behaved the same as its missing-preset control. The same file and preset name applied a stored custom address from `C:\TestLab\claudecli`, and from TMAC's own default file without `-f`. A hyphenated path without spaces also failed, and a hyphen-free path with spaces worked. The packaged OpenMAC executable `B814F77B…6C2F0D` applied the custom, random and `02` random selections from the hyphenated path in the same guest. Evidence is in `work/claude-cli-live/TMAC-receipt.json` and `work/claude-cli-live/OpenMAC-b814-receipt.json`. The earlier network-only and proxy preset entries were caused by this defect and have been withdrawn above.

## Invalid persistent MAC address

On December 4, `-n "Ethernet 2" -m ZZ:11:22:33:44:55 -s` exited 0 and stored `ZZ1122334455` as the adapter's `NetworkAddress`. After a Windows disable and enable, the driver came up as `00-11-22-33-44-55`. The help gives the format `00:01:02:03:04:05`, so TMAC wrote an unintended address instead of rejecting the input. The final OpenMAC package `B9359F79…AB3CFD` exited 2, left no override and kept the hardware address. It wrote the original-address record, as TMAC does on every command that names a connection. [TMAC receipt](<C:/Users/rkfam/Documents/Codex/2026-11-29/can-2/work/claude-cli-live-2/TMAC-receipt.json>) · [OpenMAC receipt](<C:/Users/rkfam/Documents/Codex/2026-11-29/can-2/work/claude-cli-live-2/OpenMAC-b935-receipt.json>)

## Silent mode on -ro and unknown connections

With `-s`, TMAC's `-ro` completed its restore but left a "Command was executed successfully." window open, and the process did not exit. An unknown connection name left an error window naming the missing connection. The help says `-s` "Disables popup message box display even when an error is encountered." OpenMAC completed `-ro` with exit 0 and reported the unknown connection on the console with exit 1. Both apps produced the same adapter and record state.

## -en on a connection disabled in the current hardware profile

TMAC's `-di` and `-en` call `SetupDiChangeState` with the global scope. On December 4 in the Windows 10 guest, `-di` set `CONFIGFLAG_DISABLED` (`ConfigFlags` 0x1) on isolated `Ethernet 2`, and Windows reported problem code 22. Windows can also disable a device only in the current hardware profile. `Win32_NetworkAdapter.Disable` and a config-specific `SetupDiChangeState` both do this by setting `CSConfigFlags` 0x1. Windows reports the same problem code 22. After either of those disables, `TMAC -n "Ethernet 2" -en -s` exited 0 but the connection stayed disabled. `Enable-NetAdapter` also left it disabled. pnputil `/enable-device` and WMI `Enable` brought it back. The help says `-en` "Enables network connection", so TMAC fails that task for a connection disabled this way. OpenMAC's `-en` uses WMI `Enable`, which clears both scopes. It enabled the connection after TMAC's disable and after the profile-specific disable. OpenMAC's `-di` now uses TMAC's global scope, so `Enable-NetAdapter`, pnputil and TMAC's `-en` all undo it. [Disable and enable matrix](<C:/Users/rkfam/Documents/Codex/2026-11-29/can-2/work/claude-cli-live-3/di-receipt.json>)

## Persistent CLI timing (intended behavior, not a defect)

TMAC's persistent `-m`, `-r`, `-r02` and MAC presets store the override and change the live address only when the connection restarts. This includes the `-re` option, which the help describes as "Resets network connection to apply changes". The behavior was consistent in every tested form and matches the documentation, including the publisher's "Applying MAC Address & Restart NIC" example that adds `-re`. It is therefore TMAC's intended behavior. OpenMAC now matches it. Earlier OpenMAC packages restarted the adapter themselves.

## Success reported for an address the driver ignored

Wi-Fi users reported TMAC changes that said they succeeded but never took effect. In the Windows 10 guest, `FakeWifiDriver` made the e1000 test connection, renamed `Wi-Fi`, behave like a Wi-Fi driver. It either dropped every address override, or dropped every override that was not locally administered. TMAC 6.0.7 reported "Command was executed successfully." and exited 0 for `-r -re` and `-nr` under both policies, while the connection stayed on `52-54-00-AA-BB-CC`. OpenMAC 1.2.4's `-nr` failed correctly, but its `-r -re` also exited 0 with nothing printed. OpenMAC now checks the live address after `-re`. It exits 1 and names the address actually in use, and suggests `-r02` when the requested address isn't locally administered. Parity section 17 has the receipts. [TMAC](<C:/Users/rkfam/Documents/Codex/2026-11-29/can-2/work/claude-cli-live-3/cli-tmac-exit-ignore-r-re.json>) · [OpenMAC 1.2.4](<C:/Users/rkfam/Documents/Codex/2026-11-29/can-2/work/claude-cli-live-3/cli-124-ignore-r-re.json>) · [Fixed OpenMAC](<C:/Users/rkfam/Documents/Codex/2026-11-29/can-2/work/claude-cli-live-3/cli-fix-ignore-r-re.json>)
