# OpenMAC 1.3.1

[![PR Tests](https://github.com/goat4r/openMac/actions/workflows/pr-tests.yml/badge.svg)](https://github.com/goat4r/openMac/actions/workflows/pr-tests.yml)

OpenMAC is a Windows network adapter utility based on DZMAC. Use the desktop app or the console to inspect connections, manage addressing, apply network presets and diagnose connectivity problems.

## Start here

**OpenMAC 1.3.1 is unsigned.** Download from [GitHub releases](https://github.com/goat4r/openMac/releases) and compare the file hash with `SHA256SUMS.txt`. The checksum verifies integrity, not publisher identity. See the [changelog](CHANGELOG.md) for changes and known limits. The [TMAC feature comparison](docs/parity/1.3.1.md) separates current tests from earlier Windows checks.

Install .NET Framework 4.8.1. Setup adds the console to the machine PATH. Open a new terminal after installation. For portable use, extract all files together and run `./omac.exe` in that directory.

```powershell
omac version --json
omac list --physical
omac list --all --json
omac show 1 --json
omac traffic 1 --count 3 --json
omac preset create Office --ip4 dhcp --output Office.tpf
omac preset show Office --file Office.tpf --json
omac gui Office.tpf --dry-run
omac help preset
omac report --output network.txt
```

The desktop app requests administrator rights. The console runs as the current user. Use an elevated terminal for adapter changes. A restart can end a remote session. Save a report and work locally before changing a live connection.

## Desktop controls

Action → Random address style picks what the Random MAC Address button and Ctrl+R draw: any vendor, the adapter's own vendor, a private address or a brand.

Choose **Options → Start with Windows** to open the desktop at sign-in for the current account. The default is off. Windows may ask for administrator approval at sign-in. This setting is independent of the automation agent. Use `omac settings set start-with-windows true` to enable it from the console. Use `false` to turn it off before moving a portable copy.

Use the crescent beside the tabs to switch to dark mode, or press Ctrl+Shift+L. The sun switches back. If Windows itself is themed with dark colours, light mode still shows light colours. Windows high contrast takes precedence. You can also close the app and run `omac settings set dark-mode true`.

Open **Tools → Automation** to add rules, preview their effect, edit schedules or manage the optional agent. Select a connected physical adapter on the Information tab and choose **Use a private address on this network** to save a stable rule for that adapter and network. Confirm the details before saving. An active agent can restart the connection.

Choose **Pause automation** in the window or tray for one hour, until Windows restarts or until you resume. This also blocks **Run now**. An operation already in progress can finish or roll back. In a terminal, use `omac agent pause 1h`, `omac agent pause restart`, `omac agent pause indefinite`, `omac agent status` and `omac agent resume`.

The Information tab shows a one-line **driver verdict** for the selected adapter, with the full explanation in a tooltip, and a **Saved…** link for named addresses you reuse (up to 50, kept per user in `%AppData%\OpenMAC\saved-addresses.json`). Right-click an adapter to copy its current or factory address or a ready-made `omac set` command, open it in Automation or see its details. When a rule or schedule exists, a **Rule / next change** column shows what controls each adapter, and a `!` means the driver is still using a different address than the one configured.

Ctrl+R puts a new random address in the address boxes, like the Random button. Ctrl+Shift+R restores the original address after a confirmation. **Tools → Undo last change** (Ctrl+Z) puts the previous address back once it has checked that the adapter and its address are still what the history says. If a Wi-Fi adapter refuses an address that does not start with 02, 06, 0A or 0E, the result window offers one retry with the 02 form of that address. Applying a preset first shows **What will change**; Cancel changes nothing.

The tray icon lists each adapter's address (rule-controlled ones are marked), offers **New random address** for each adapter after asking, and **Undo last change**. It shows a balloon when the background agent changes an address, undoes a change that lost the connection or meets a refusal. Choose **Options → Notifications** for Off, Errors only (the default) or All, and click a balloon to open **Change history**. That window can filter by adapter and source, show only problems, search, reuse a recorded address and export what it shows to CSV.

## What's in the preview

- The desktop and console can find a disabled device after a refresh and re-enable it. IP-only tunnels appear in Show All Adapters and `omac list --all` for inspection.
- Tools → Adapter details distinguishes the driver-reported factory address, the configured override and the live address. Driver support is an estimate.
- The Tools and tray menus offer history, restore all and a support summary. History is stored in `%ProgramData%\OpenMAC\history.jsonl`. Review files before sharing. Reports include device identifiers.
- The connection check offers Keep or Undo after a direct change with automatic restart. When the timer expires, a previously working connection that still appears down triggers recovery. The check measures local connectivity. Internet service can still be unavailable.
- Mobile Hotspot status uses Windows tethering information for the current profile. When that is unavailable, the Wi-Fi Direct warning can also indicate casting. The privacy command reads Windows IPv6 settings.
- Use Tools → Save support info to file to export driver details and recent event IDs without the raw event messages. The console equivalent is `omac support-info --output support.txt`.
- The console can add or remove individual addresses and gateways, reorder DNS servers and sample traffic. Use `omac help settings` for shared preferences. Restart the desktop app after changing them from the console.
- Create and edit presets in new files with `omac preset create` and `omac preset edit`. Presets support IPv4, IPv6 and Windows proxy settings. Sample Network contains static addresses that might conflict with an existing network. New installations include an Automatic IPv4 profile. Upgrades can retain the old presets.
- Address rules per network: `omac rule add home --adapter kind:wifi --ssid "Home Net" --stable` gives that network its own private address, the same each time you return and different everywhere else. Rules can also use a fixed address, a new random address on each connection or the factory address, and can match a router instead of a Wi-Fi name. `omac rule test Wi-Fi` shows what a rule would do without changing anything.
- Scheduled random addresses at boot, at sign-in or every 15 minutes to 365 days: `omac schedule add daily --adapter kind:physical --on every:24h`.
- Rules and schedules are applied by an optional background agent. Install it from the Agent tab or from an elevated terminal with `omac agent install --yes`, which adds two scheduled tasks that run as SYSTEM. It undoes a change that loses the connection, backs off after failures and leaves Wi-Fi alone while Mobile Hotspot is on. `omac agent uninstall --yes` removes it, and so does removing OpenMAC.
- What still identifies the computer after a MAC change: `omac privacy status` shows the computer name and the DHCPv6 identifier, and `omac privacy hostname random --yes` and `omac privacy duid reset --yes` change them (both can be restored). `omac hotspot sync Wi-Fi --yes` copies the Wi-Fi address to the Mobile Hotspot adapters (experimental).
- The offline vendor list comes from the [IEEE MA-L CSV](https://standards-oui.ieee.org/oui/oui.csv). Rebuild it with `python tools/Build-Oui.py path/to/oui.csv`. The app refreshes vendor data over HTTPS.

Read the [offline guide](installer/help.html), [command reference](installer/CLIHelp.txt) and [release checklist](docs/plan-1.3.md). File bugs in the [issue tracker](https://github.com/goat4r/openMac/issues).

## Build and test

Use Windows, Git, the .NET 8 SDK and the .NET Framework 4.8.1 targeting pack. The build applies the tracked ObjectListView layout patch, so a modified submodule is expected.

```powershell
git clone --recurse-submodules https://github.com/goat4r/openMac.git
Set-Location openMac
dotnet build src/DZMAC.Tests/DZMAC.Tests.csproj -c Release
& ./src/DZMAC.Tests/bin/Release/net481/DZMAC.Tests.exe
./installer/Build-Setup.ps1 -OutputRoot ./artifacts/release
```

The files and candidate package manifests go into `artifacts/release/Release/dist`. Validate with `winget validate --manifest artifacts/release/Release/dist/manifests/goat4r.OpenMAC.yaml`. Manifests require matching assets on the corresponding GitHub release.

The manual workflow prepares a draft. Optional SignPath signing requires a project and policy, repository variables `SIGNPATH_ORGANIZATION_ID`, `SIGNPATH_PROJECT` and `SIGNPATH_POLICY`, and the `SIGNPATH_API_TOKEN` Actions secret. Configure signing for the setup and the executables inside the portable ZIP. The workflow checks signatures and regenerates hashes and manifests after signing. No package index submission is automatic.

## Acknowledgements

First and foremost, I'd like to thank [Shreyas Zare](https://github.com/ShreyasZare) for [Technitium MAC Address Changer](https://technitium.com/tmac/) and other amazing contributions for the community.

Also, thanks to the following projects and resources:

- [MACAddressTool](https://github.com/sietseringers/MACAddressTool) for internals and implementation ideas.
- The [ObjectListView](https://objectlistview.sourceforge.net/cs/index.html) project for list-view handling, now maintained in https://github.com/DeltaZulu-OU/ObjectListView.
- [MAC-Address-Text-Box-and-Class article on CodeProject (archived)](https://web.archive.org/web/20161025183601/http://www.codeproject.com/Articles/15117/MAC-Address-Text-Box-and-Class) for MAC address textbox implementation reference.

## License

This project is licensed under GPL v3 License.

The ObjectListView component is licensed under GPL v3 as well. The changes including migrating from .NET 2.0 to 4.8.1 can be found under project directory.
