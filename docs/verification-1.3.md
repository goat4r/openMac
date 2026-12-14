# OpenMAC 1.3.0 preview verification

December 14, 2026 · Windows 10 Enterprise evaluation VM · .NET Framework 4.8.1

**Local preview only.** The installer and portable ZIP are unsigned. No tag, push, release, signing request or package submission was made.

## Results

| Check | Result |
|---|---|
| Release rebuild from the test project | GUI, console, x86 helper and tests built successfully |
| Automated suite | 317 passed, 0 failed, 0 skipped |
| Upgrade from the earlier 1.2.5 VM installation | Setup returned 0 |
| Same-version reinstall | Setup returned 0. PATH resolved the installed console |
| Preset ownership | Missing seed recreated with four entries. A renamed test preset survived a second reinstall with an identical SHA-256 digest |
| Installed console | 50 command cases passed, plus preset rename and read-back |
| Windows desktop | Splash, main window, active physical selection, Tools, adapter details, history, clipboard command and normal exit checked during the run |
| Secondary Ethernet restart | The adapter returned to Up, Operational with its previous address |
| Portable archive | Extracted and exercised version, preset list, vendor status and live release check. GUI and console hashes matched the VM installation |
| Offline data | Both machines reported 40,677 vendor assignments. A regression test covers user cache precedence |
| Package metadata | WinGet validation passed. Scoop JSON parsed and its ZIP hash matched. Both workflows parsed as YAML |
| Shutdown | QEMU accepted system_powerdown and the VM process exited |

The 50 cases cover text-independent JSON results and exit codes for read operations, dry runs, and expected failures. Additional checks verified that the report contained the expected header and the support summary omitted the tested adapter identifiers. No automatic report submission occurs.

## What remains unverified

- The VM had two Ethernet adapters. Wi-Fi, Mobile Hotspot, VPN and physical USB driver behavior remain unverified. The hotspot warning uses active Wi-Fi Direct interfaces and can also appear for casting.
- The keep/undo decision has unit coverage. End-to-end loss of connectivity, live address changes and recovery were not tested. The check uses link state, a usable IP address and a previously responsive IPv4 gateway when available. It cannot establish internet reachability or guarantee recovery.
- Most network writes used dry runs. The secondary adapter restart was live. No host adapter configuration was changed. Unattended UAC behavior and a real upgrade to a newer published version were not tested.
- WiX reports ICE61 because this project permits reinstalling the same version. The VM reinstall succeeded. GitHub Actions, SignPath, WinGet installation and Scoop installation have not been run. The manifest URLs refer to a future release.
- The preview has no per-network identity rules, automatic address rotation service, scheduled reapplication, linked computer-name or DHCP identifier changes, or hotspot cloning. The tray covers history, restore and support. The clipboard shortcut copies an inspection command. Some GUI actions, including the complete preset editor, remain GUI-only.

## Files

The setup file installs the GUI, console and 32-bit file dialog helper. Extract the full portable ZIP before launching it. Checksums cover the EXE and ZIP. The command reference ships in both packages. Compare the file hash before use, for example with `Get-FileHash .\OpenMAC.Setup.exe -Algorithm SHA256`. Integrity checks alone do not establish publisher identity.
