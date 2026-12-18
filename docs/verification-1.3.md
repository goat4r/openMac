# OpenMAC 1.3.0 preview verification

December 14, 2026 · Windows 10 Enterprise evaluation VM · .NET Framework 4.8.1

**Local, unsigned preview.** Nothing was pushed, tagged, submitted for signing or published.

## Final build

| Check | Result |
|---|---|
| Release build | Desktop, console, x86 file dialog helper and tests built with zero errors. WiX reported ICE61 because the installer permits same-version replacement. |
| Automated suite | 333 passed, 0 failed, 0 skipped. |
| Installed console | 76 cases passed, plus a separate preset rename and read-back. Machine PATH resolved the installed console. |
| WinGet | Manifest validation, removal and reinstall passed. The edited preset collection survived byte for byte. The two apps, x86 helper, guides and vendor database matched the ZIP by SHA-256. |
| Scoop | Installed the cached ZIP, checked the hash, created a shortcut and ran version and vendor status via the shim. Five payload hashes matched. Uninstall removed the shortcut and shim. |
| Package integrity | Both SHA-256 entries matched the files and the corresponding package manifests. The offline database reported 40,677 assignments. |
| Desktop | The console opened a preset file with spaces in its name. The desktop showed the saved DHCP preset and disabled Apply for the IP-only tunnel. Refresh removed the selected tunnel after Windows removed it. |
| Shutdown | QEMU accepted the power-down request and exited with code 0. The disk check found no errors. |

Both package managers used their real clients and unmodified manifests with locally cached files. The VM was isolated. WinGet could not refresh its source and used the cached catalog. Windows SmartScreen could not reach its service and prompted before running the unsigned setup. This run does not establish unattended installation or public download availability.

## Network checks

- The installed console applied two IPv4 addresses, IPv6 and ordered DNS on the spare adapter. It added and removed individual addresses and a gateway, reordered DNS, sampled traffic and restored DHCP. The VM management connection was separate.
- A delayed simulated link loss during a 12-second observation window produced the expected `rolled_back` result and exit code 1. History recorded successful recovery. After reconnecting, the original address was in use with no override and the spare had its DHCP address again. Both adapters reported 1 Gbps. The test used the spare's factory address throughout.
- A disabled adapter remained discoverable by GUID and in the physical filter. Cleanup refused both the disabled and the active device. Re-enabling restored service. A desktop check during this run reproduced a stale 0 bps display and verified that the refresh fix showed 1 Gbps after link negotiation.
- A native IPv6-in-IPv4 tunnel exposed two bugs. Windows supplied an eight-byte identifier and no ordinary device record. OpenMAC now shows the tunnel as IP only and reads its administrative state from Windows. The installed test checked discovery, regular list numbering, IPv6, traffic, four rejected write previews and removal. The host Tailscale tunnel also appeared as operational and inspection only.
- Host checks were read-only. Windows reported Mobile Hotspot off on the host and unavailable in the Ethernet VM. No host network configuration was changed.
- Simulated updater responses covered verified downloads, conflicting or missing checksums, truncated content, wrong digests, redirects and cancellation.

The prior preview also passed an upgrade from 1.2.5, seed recovery, release lookup, clipboard, history, support export, menu and settings checks. The console matrix covers JSON, exit codes, dry runs, preset field preservation and selected identifiers in the support export.

## Rules, schedules and the agent (December 18)

`tools/Test-Agent.ps1` ran as SYSTEM in the Windows 10 VM against two builds of the final installer (A `1782A5BBB957CAAA…`, B `3C4E137F6E5A31B8…`, different product codes). It changed only the spare adapter (Ethernet 2, e1000, factory `52-54-00-AA-BB-CC`). The management adapter kept its address and link throughout. 22 of 22 checks passed:

| Check | Result |
|---|---|
| Install | Setup A installed to `C:\Program Files (x86)\OpenMAC` and did not install the agent |
| Unsafe location | `agent install` from a copy in `C:\TestLab` was refused (exit 1) and created no task |
| Agent install | Both tasks installed, the agent ran. `%ProgramData%\OpenMAC` is owned by SYSTEM and closed to users; `secret.key` is readable by administrators only |
| Stable rule | `4A-64-14-39-C7-FF` applied for the network's DHCP server `52-55-0A-00-03-02` (the lab network has no gateway). It matched an HMAC computed independently from the key. `rule test` agreed |
| No churn | No further change over 75 s while connected, and none after a reconnect |
| Random rule | No change while connected; one new locally administered address within 7 s of a reconnect; no second change |
| Factory rule | Restored `52-54-00-AA-BB-CC` and removed the override within 5 s |
| Schedule | `schedule run` changed the address once; `restore` brought the factory address back |
| Privacy | DHCPv6 DUID reset and restored byte for byte; a random computer name was staged and the original restored; IPv6 hardening ran |
| Hotspot | `hotspot sync` reported the missing Wi-Fi Direct adapter (exit 1); `unsync` had nothing to undo |
| Agent lifecycle | `agent uninstall` removed both tasks and stopped the process; `agent install` started it again |
| Upgrade | Setup B upgraded A with exit 0 while the agent ran; the agent was stopped before `omac.exe` was replaced and running again afterwards |
| Removal | `msiexec /x` exited 0, removed both tasks and the process, and kept `automation.json` and `secret.key`. Reinstalling did not bring the agent back |

Earlier runs in this session found and fixed four defects: `agent status` crashed reading the task's program (late-bound `Item` is a property), a damaged `DateTimeStyles` combination broke loading saved rules, the ACL check counted inherit-only entries on `C:\`, and the upgrade failed with Windows Installer error 2613 because a deferred action ran before RemoveExistingProducts. The VM run ran as SYSTEM. An upgrade started without elevation relies on the old version's removal stopping the agent, which only versions with this change do. Real Wi-Fi (SSID rules, Intel and other drivers, Mobile Hotspot sync) is untested: the VM has wired adapters only.

## Repeating the VM checks

Use `tools/Test-Installed.ps1`, `tools/Test-DisabledAdapter.ps1` and `tools/Test-IpTunnel.ps1` with `-Root` pointing to the installed application directory. The latter two require the isolated two-adapter lab and change the guest network temporarily. `tools/Test-Agent.ps1` installs two setups itself (`-SetupA`, `-SetupB`); run it as SYSTEM from a one-off scheduled task because it takes about six minutes.

## Remaining limits

- The emulated USB device loaded as a serial port. USB network adapter removal and actual deletion of a removed adapter's registry records remain unverified. No registry cleanup was performed.
- Active tethering, physical Wi-Fi changes, VPN reconfiguration, switching to a different hardware address, unattended UAC and a newer public upgrade were not exercised. Recovery checks local link and IP state and a previously responsive gateway where available. Internet availability can still vary.
- GitHub Actions and signing were not run. Release URLs are prospective. Regenerate hashes and manifests after signing. Owner approval is required before publishing.
- The preview excludes per-network identity rules, scheduled rotation or reapplication, a logon agent, linked computer-name or DHCP identifier changes and hotspot address cloning. Tray actions cover history, restore and support. The clipboard shortcut copies an inspection command. Console preset editing covers IP, gateway, DNS and proxy fields plus original or excluded address mode. Desktop automation is partial.

## Using the files

Extract the full ZIP before launching the portable build. Compare `Get-FileHash .\OpenMAC.Setup.exe -Algorithm SHA256` with the setup entry in SHA256SUMS.txt. The digest checks file integrity. It does not establish the publisher's identity.
