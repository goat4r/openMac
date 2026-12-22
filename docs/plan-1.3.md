# OpenMAC 1.3.0 plan (public edition)

**December 18 checkpoint.** The local preview builds. The numbered items below record the original scope. Some features are excluded from this build. See [verification and remaining gaps](verification-1.3.md) for the current status. The public release is pending owner approval.

Branch `release-1.3` (worktree `lab/openmac-1.3`), cut from public `main` at `acedbec`.
Ships as one release, 1.3.0, after VM testing. Nothing is pushed or released without the owner's go-ahead.

Decisions from the owner (December 14, 2026):
- Port the TMAC 6.0.7 look from the private edition, but keep the **OpenMAC** name, title, splash, About art and icons.
  No Technitium name, artwork or icons in the public repo.
- Build everything on one branch and release once as 1.3.0.
- Everything the GUI can do must also be scriptable from the command line.

Ground rules:
- Keep the public edition's behaviour improvements (live-address verification, `-re` check, Wi-Fi first-octet hint,
  console CLI, event-log diagnostics, GitHub updater, DHCPv6 menu, physical-adapter filter, `.cpf` preview).
- Do **not** copy TMAC's bugs (E(9) before the help window, finding-13 preset defects, E(13)/E(424), overflow past
  32,767 vendors, plain-HTTP vendor download, message-box-only CLI with exit code 0).
- One service layer (`Dzmac.Core.Automation`) does the work; the GUI and the CLI both call it.

## Phase B: TMAC look with OpenMAC branding

Source: private `private-parity` (`0c08b05`). Take the UI layer, rewire it to the public core.

- Bring over: `Forms/Tmac*.cs` (dialog base, list/tab painters, focus, picture forms, file dialog, traffic readout),
  `Controls/TmacCheckList.cs`, `Controls/TmacIpAddressBox.cs`, `MacTextBox` changes, `MainForm.TmacLayout.cs`,
  `MainForm.ReferenceLayout.cs`, `PresetEditorDialog.TmacLayout.cs`, `RemoveIpDialog.cs`, `IpEntryDialog.cs`,
  `WindowsProxyDialog.cs`, `PresetSelectionDialog.cs`, `NotificationArea.cs`, `AppIconProvider.cs`,
  `OpenMAC.FileDialog` x86 helper, ObjectListView patch target, PE subsystem 4.0 / no visual styles.
- Replace: window title "OpenMAC v1.3", own splash and About art (drawn at runtime, original design), OpenMAC icons.
- Keep OpenMAC menu items TMAC lacks (Enable/Disable Adapter, DHCPv6, Show All Adapters, Update OUI List,
  Import TMAC settings, legacy `.cpf` preview) in TMAC-styled menus.
- Change/Restore keep `MacRotationService` + `LinkAddressVerification`.

## Phase A: code fixes

1. CI: `pr-tests.yml` runs on `main`; README badges and links point to goat4r/openMac.
2. Adapter restart timeout (no endless "busy"); crash-during-change marker shown on next launch.
3. Original MAC = permanent hardware address (`MSFT_NetAdapter.PermanentAddress`, fallback
   `OID_802_3_PERMANENT_ADDRESS`); show factory / configured / live.
4. Release assets: setup, portable zip, `SHA256SUMS.txt`; updater downloads, verifies SHA-256, then runs setup.
5. Blanket catches in `MainForm` / `NetworkAdapter` replaced with logged, specific handling.
6. Vendor pick uses the crypto RNG. Admin manifest stays; start-with-Windows uses a scheduled task.

## Phase C: features

1. Per-network rules (SSID or Ethernet gateway MAC → fixed / random per connect / stable per network / factory),
   applied by the background agent (`OpenMAC.exe --agent`, scheduled task at logon, highest privileges).
2. "Keep this address?" countdown with automatic rollback if connectivity is lost (GUI and `--rollback`).
3. Driver capability probe per adapter (Ndi\params NetworkAddress, known Intel Wi-Fi block, WWAN, virtual).
   Cause-specific failure messages.
4. Scheduled randomizing (boot, logon, interval) and re-apply when a driver update dropped the override.
5. Tray quick actions (Randomize now, Restore all, active rule) and notifications.
6. Change history (`%ProgramData%\OpenMAC\history.jsonl`) and Restore All.
7. CLI: `--json`, documented exit codes, `--version`, "Copy as command" in the GUI.
8. Privacy pack: random computer name, DHCPv6 DUID reset, IPv6 privacy check.
9. Realistic random: keep vendor, random real vendor, common device brands.
10. Distribution: portable zip, checksums, winget/Scoop manifests, signing workflow (SignPath; needs owner's account).
11. Copy support info (adapter, driver, Ndi params, recent events) to a text file.
12. Mobile Hotspot detection: warn, optionally give the virtual adapter the same address.

Also from the research backlog: pick the operational physical adapter by default and label adapter types;
registry-robustness tests; post-change recovery (DHCP renew, gateway ARP, connectivity check).

## Phase D: full command line

Console-subsystem `omac.exe` (asInvoker; read-only commands work without admin, changes need an elevated console)
alongside `OpenMAC.exe`. TMAC-style flags keep working. Verb commands, all with `--json`:
`list`, `show`, `set-mac`, `randomize`, `restore`, `restore-all`, `enable`, `disable`, `restart`, `ip`, `dns`,
`gateway`, `dhcp`, `proxy`, `preset …`, `rule …`, `schedule …`, `history`, `vendor …`, `report`, `settings …`,
`privacy …`, `hotspot …`, `support-info`, `update …`, `agent`. Options: `--dry-run`, `--yes`, `--rollback`,
`--timeout`. Exit codes documented in CLIHelp.txt.

## Phase E: release

Unit tests, VM matrix (GUI + CLI + agent), docs (README, CLIHelp.txt, help.html, PARITY.md section), version 1.3.0,
installer build, then ask the owner before pushing to `main` and publishing v1.3.0.

## Progress log

- 2026-12-14: branch and plan created.
- 2026-12-14: Phase B done (look port, original splash/About art and icons; help page and default files still to replace in Phase E). Phase A done: CI on main, 30 s adapter state timeout with SetupAPI fallback, original MAC from the permanent address (driver IOCTL, MSFT_NetAdapter), MacOperations service with change history and interrupted-change notice, verified updater (SHA256SUMS.txt), portable zip and checksums in Build-Setup, logged catches, SecureRandom. 307 tests pass.
- 2026-12-14, b3c6fcb. Started the verb CLI. This checkpoint had an ObjectListView resource failure and a malformed XML comment in the console manifest.
- 2026-12-14, local preview. Restored the resource props and console project, connected the installer and PATH, replaced the help assets, generated the default presets and IEEE database, and updated the packaging and draft workflow. Added CLI network administration, settings, presets, reports, diagnostics and update commands. Added Tools, connection recovery, restore-all, tray and history controls. Rebuilt and passed 317 tests. The Windows 10 VM passed 50 CLI cases and shut down cleanly. See [verification](verification-1.3.md) for scope and limits.

- 2026-12-17/18, a8f6b5a and later. Added rules, schedules, the agent and privacy tools (core, console, tests). Data folder and secret are admin-only; the agent refuses to install from a user-writable location. Setup stops the agent before replacing omac.exe, restarts it after an upgrade and deletes its tasks on removal. Fixed agent status reading task actions, a DateTimeStyles misuse, ACL checks counting inherit-only rules, and sequencing error 2613 found in the VM. Networks without a gateway are identified by their DHCP server. 374 tests; the VM agent test passed 22 checks.

## Current preview scope

The December 21 build passed 534 automated tests and 88 installed console cases. Notifications, undo, the preset preview, saved addresses, the change history window and the tray's random address were added on December 20. Tools → Automation manages rules, schedules, pause and the agent. The Information tab can save a stable rule. The desktop has a persistent light/dark switch. Separate VM checks covered disabled adapters, IP-only tunnels, link recovery and cached WinGet and Scoop packages. The console can now create and edit network presets, manage individual IP addresses, gateways and DNS entries, sample traffic, and share the adapter filter and connection preferences with the desktop. The support export includes recent Windows event metadata. The hotspot check consults the Windows tethering API before using Wi-Fi Direct as a fallback. Recovery waits for the requested interval and verifies the live address after undo.

| Original request | Preview behavior |
|---|---|
| Reliability and packaging | Bounded restart waits, operation history, interrupted-change notice, factory and live address display, HTTPS vendor refresh, verified updater, original help, installer, portable archive and draft package manifests |
| Network recovery | Keep or Undo in the desktop app and a timed check in the console. The check measures the local link, usable IP and a previously responsive IPv4 gateway |
| User interface and scripting | Classic desktop, tray history, restore and support, a console with JSON results, and an inspection command on the clipboard |
| Diagnostics | Driver and address information, event metadata, IPv6 privacy status and Mobile Hotspot status |
| Automation | Per-network rules (Wi-Fi name, router or any network; fixed, stable per network, random per connection or factory), schedules (boot, sign-in, every 15 minutes to 365 days) and an opt-in SYSTEM agent with recovery, backoff and a change cap. Computer name and DHCPv6 identifier changes with restore, IPv6 privacy hardening and experimental hotspot address sync |
| Exclusions | No option to start with Windows. The desktop offers no choice of random style outside rules and schedules. Hotspot sync is unverified on real Wi-Fi hardware |
| Distribution | Unsigned local preview. Signing needs owner configuration. Publishing requires approval |

See [the verification record](verification-1.3.md) for test details and limitations.
