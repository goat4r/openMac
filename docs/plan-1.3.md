# OpenMAC 1.3.0 plan (public edition)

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
- 2026-12-14 (WIP, build currently FAILS): Phase D started. Added Cli/Commands (CommandArgs, CliContext, AdapterSelector, CommandRouter, AdapterCommands: list/show/set/random/restore/restore-all/enable/disable/restart, MiscCommands: history/version), Core/MacGenerator (laa/vendor/keep-vendor/brand modes), Core/AdapterCapabilities (feature 3 probe), src/OpenMAC.Cli (omac.exe console project, not yet wired into DZMAC.csproj). Version set to 1.3.0.0. BLOCKER: ObjectListView2022 now fails with MSB3823/MSB3822 (non-string resources) after the omac project build/restore; try deleting src/ObjectListView/src/ObjectListView2022/obj and rebuilding, then re-add the omac ProjectReference + CopyConsoleCommandLine target. Remaining: network/preset/vendor/report/settings/update/support commands, features 1,2,4,5,6(GUI),8,10,11,12, GUI menus for new features, help page + Default.tpf/oui.db replacement, README/CLIHelp docs, installer (omac.exe + PATH), VM test matrix.
