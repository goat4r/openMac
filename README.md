# OpenMAC

[![PR Tests](https://github.com/DeltaZulu-OU/dzmac/actions/workflows/pr-tests.yml/badge.svg)](https://github.com/DeltaZulu-OU/dzmac/actions/workflows/pr-tests.yml)
[![Dependabot Updates](https://github.com/DeltaZulu-OU/dzmac/actions/workflows/dependabot/dependabot-updates/badge.svg)](https://github.com/DeltaZulu-OU/dzmac/actions/workflows/dependabot/dependabot-updates)
[![CodeQL](https://github.com/DeltaZulu-OU/dzmac/actions/workflows/github-code-scanning/codeql/badge.svg)](https://github.com/DeltaZulu-OU/dzmac/actions/workflows/github-code-scanning/codeql)

## Overview

OpenMAC is this workspace's Windows fork of DZMAC. The local Release build is `OpenMAC.exe`, and `OpenMAC.Setup.exe` contains the Windows Installer package. See [BUILD-RUN.md](BUILD-RUN.md) for build and launch instructions.

DZMAC is a Windows desktop application to spoof MAC address. It is a reimplementation of [Technitium MAC Address Changer (TMAC)](https://technitium.com/tmac/), not a reverse-engineering product, but does **not** aim for feature parity.

The goal is to provide a focused, predictable, and maintainable application centered on core adapter management workflows.

## Status

This project is in **production/stable** stage for personal-use FOSS.

DZMAC is a from-scratch reimplementation of [TMAC](https://technitium.com/tmac/). The project has completed its alpha/beta roadmap gates and is now maintained as a stable release stream focused on reliability for the current feature scope.

TMAC has existed for more than a decade and has been widely used. DZMAC tries to preserve the familiar core experience where it makes sense, but it deliberately does not aim for full feature parity. Some TMAC features are excluded or redesigned to keep DZMAC smaller, clearer, and easier to maintain.

## Usage

OpenMAC shows Windows network connections by default, including virtual connections. Clear **Options → Show All Adapters** to show likely physical adapters.

The adapter checkbox opens the confirmation dialog for enabling or disabling that connection.

**File → Export Text Report** exports exactly what is currently visible in the adapter list. To export all adapters, enable **Show All Adapters** first.

Presets are managed from the **Presets** tab. DZMAC supports `.tpf` preset files for the currently supported preset fields. You can open, save, save as, import, and export presets from the **File** menu. Launching OpenMAC with a `.tpf` path opens that preset file directly:

```powershell
OpenMAC.exe "C:\path\to\presets.tpf"
```

OpenMAC reads native TMAC .tpf files. Saving supported edits or exporting native records preserves the native format. Round-tripping edited files in the original TMAC application is still unverified.

See the [wiki](https://github.com/zbalkan/DZMAC/wiki/Help) for help.

![Main window showing Information Details](assets/main-info.png)
![Main window showing IP Addresses](assets/main-ip.png)
![Main window showing Presets](assets/main-presets.png)
![CLI showing help text](assets/cli.png)

## How DZMAC differs from TMAC

DZMAC is inspired by TMAC, but it makes different product and UX decisions. The main differences are listed below.

### Physical adapters first

DZMAC uses Windows adapter metadata to decide whether an adapter is physical or virtual/logical.

The preferred source is `MSFT_NetAdapter`. On older paths, DZMAC falls back to `Win32_NetworkAdapter.PhysicalAdapter`. If explicit adapter-type metadata is unavailable, DZMAC uses `PNPDeviceID` prefix inference such as `PCI\\`, `USB\\`, and `ACPI\\` as a best-effort fallback.

This classification is intentionally conservative. Some real hardware may still appear as non-physical depending on driver metadata. Use **Options → Show All Adapters** when you need the full adapter list.

### Adapter state changes are menu-driven

The Enabled checkbox in the adapter list is read-only. It is a status indicator, not an action control.

Adapter state changes are performed through **Action → Enable Adapter** and **Action → Disable Adapter**. This keeps confirmation dialogs, status-bar feedback, diagnostics, and error handling in one consistent workflow.

### Preset support is limited to the supported DZMAC model

DZMAC supports `.tpf` preset workflows, including:

- creating a default `default.tpf` file on first launch when one does not exist
- creating, editing, deleting, and applying presets from the Presets tab
- opening, saving, importing, and exporting preset files from the File menu
- opening a preset file directly at startup
- optional current-user `.tpf` association through **File → Associate with Preset Files (.tpf)**. Opening an associated file restores an existing OpenMAC window and opens the preset there.

The parser is resilient by design. It reads the supported preset subset and ignores unsupported or unparseable residual data where possible.

OpenMAC saves the selected index in its own files. A selection change leaves native TMAC files byte-identical. Native edits preserve unrelated record data, including explicit empty collections. If a save or export would discard unsupported data, OpenMAC asks before converting it.

Choose **New** or **Edit** on the Presets tab to open the three-tab editor. Select the included settings with the IPv4, IPv6, DHCP, DNS, and proxy checkboxes. Right-click a list to add, remove, or copy an entry, or change DNS priority. Choose **File → Save Preset** or **Save Preset As** to write the file. For a preset with **Include MAC Address** cleared, **Apply** reviews the network groups before applying them.

Use **File → Open Preset** to preview a legacy TMAC `.cpf` file. The preview shows the file version, preset names, stored fields and how the TMAC v6 importer reads the IPv4 and proxy flags. It leaves the current preset list and source file intact. Legacy text uses the Windows system code page.

Use **File → Import Presets** to add editable network settings from a `.cpf` file. OpenMAC converts IPv4 and HTTP proxy fields into native TPF records. Legacy network imports use OpenMAC's **Use Original** MAC mode. Saving a mixture of supported OpenMAC presets and native TMAC presets produces one native TPF file.

### Notification area

Enable **System Tray Icon** under **Options**. Click the OpenMAC tray icon once to hide or restore the main window, or right-click it and choose **Hide Window** or **Show Window**. The tray menu also provides updates, help, about, and exit.

Under **Options**, **System Tray Icon** keeps the icon visible while the window is open. **System Tray Animation** cycles through the four original tray frames. **Options → Import TMAC settings** also imports speed units, startup file-association checks, and the automatic-updates preference. OpenMAC saves these preferences in `%LocalAppData%\OpenMAC\tmacv6.set`.

### Event logs are used for diagnostics

DZMAC writes diagnostic events to Windows Event Log under, `Event Viewer → Windows Logs → Application`. The logs have `Source` set as DZMAC.

See the [Event Log Catalog](https://github.com/DeltaZulu-OU/dzmac/wiki/Event-Log-Catalog) for event details.

### Portable by design

OpenMAC ships as a portable .NET Framework 4.8.1 application and as a Windows installer. Both builds include the offline Help Topics and Read Me.

### Windows network settings

**Help → Update OUI List** downloads the IEEE vendor list and saves a version 1 `oui.db` cache in `%LocalAppData%\Dzmac.Core`. It uses the saved `Last-Modified` timestamp for later requests to IEEE and keeps the cache when the list is current. OpenMAC also reads existing CSV caches and can use the vendor database from a standard TMAC v6 installation for offline lookups. The adapter details show the vendor’s postal address when available.

On **IP Address**, right-click an IPv4 or IPv6 list to add or remove an address, gateway, or DNS server. DNS lists also provide **Move Up** and **Move Down**. Address and gateway removal applies to manually configured entries. Changes to DNS order are saved as manual settings for that adapter and IP version.

Select an adapter and a native preset, then choose **Apply IPv6**. Static mode adds missing addresses and default routes. Automatic mode enables router discovery and DHCPv6 addressing. An included DNS group updates IPv6 DNS servers. The **Action → DHCPv6** menu controls DHCPv6 mode and renews or releases a lease on the selected adapter.

Use **Options → Internet Explorer HTTP Proxy** for manual proxy settings or **Apply proxy** to review the proxy values from a native preset. Saving updates the default connection for the current Windows account and preserves automatic detection, setup scripts, and bypass settings. Windows policy can make the editor read-only.

### Release check

**Help → Check For Software Updates** compares the installed version with the latest GitHub release of the configured repository (`goat4r/openMac` by default). When a newer version is available, the user can open its setup download or release page. See [BUILD-RUN.md](BUILD-RUN.md) for the repository setting.

## Development setup

`ObjectListView2022` is now maintained in a separate repository and consumed as a Git submodule at `src/ObjectListView`:

- Submodule repository: `https://github.com/DeltaZulu-OU/ObjectListView`
- Submodule path in this repo: `src/ObjectListView`

Clone with submodules enabled so restore/build steps can resolve the project reference:

```bash
git clone --recurse-submodules https://github.com/DeltaZulu-OU/dzmac.git
```

If you already cloned the repository, run:

```bash
git submodule update --init --recursive
```

## Acknowledgements

First and foremost, I'd like to thank [Shreyas Zare](https://github.com/ShreyasZare) for [Technitium MAC Address Changer](https://technitium.com/tmac/) and other amazing contributions for the community.

Also, thanks to the following projects and resources:

- [MACAddressTool](https://github.com/sietseringers/MACAddressTool) for internals and implementation ideas.
- The [ObjectListView](https://objectlistview.sourceforge.net/cs/index.html) project for list-view handling, now maintained in https://github.com/DeltaZulu-OU/ObjectListView.
- [MAC-Address-Text-Box-and-Class article on CodeProject (archived)](https://web.archive.org/web/20161025183601/http://www.codeproject.com/Articles/15117/MAC-Address-Text-Box-and-Class) for MAC address textbox implementation reference.

## License

This project is licensed under GPL v3 License.

The ObjectListView component is licensed under GPL v3 as well. The changes including migrating from .NET 2.0 to 4.8.1 can be fund under project directory.
