# 05 — Interop static pass (parse-only, no execution)

**Date:** 2026-11-29  
**Verification scope:** Offline file parsing, source review and Release build. The TMAC and DZMAC applications were not launched during this pass.

## Harnesses (targets only)

| Script | Output |
|--------|--------|
| Isolated .NET harness compiled against the fork's `TpfSerializer.cs`, model and validators | `captures/samples/default-tpf-source-report.json` |
| `captures/analyze_oui_db.py` | `captures/samples/oui-db-survey.json` |

The original Python approximation recovered two records. Its report is superseded by the test of the C# source, which recovered all three. Neither harness applied a preset.

---

## Default.tpf vs fork serializer

**Input:** `captures/samples/Default.tpf` (327 B, install tree copy).

| Field | TMAC file | Fork parser |
|-------|-----------|-------------|
| Native file header and first record version | `01 03 00` followed by record version `01` | **Recognized** by the native layout check |
| Preset 0 name + MAC mode | `Random MAC Address`, mode `0x01` | **Recognized** |
| Preset 0 IPv4 block | `include=0` (no IPv4 payload) | **Recognized** (null) |
| Preset 1 | `Original MAC Address`, starts at `0x4B` | Name and mode recovered. This record has no IPv4 configuration. |
| Preset 2 | `Sample Network`, starts at `0x97` | Name, mode and static IPv4 configuration recovered. |
| Bytes outside the fork's preset model | `0x33–0x4A`, `0x7F–0x96`, and `0x135–0x146` are the remainders after the fields projected from each record. | The native writer keeps the ranges of records that remain after renaming or deleting. Changes to modeled settings can require writing the supported subset after a GUI warning. |
| IPv6 and proxy sections | Form fields and include controls documented in finding `01` | The fork model has no IPv6 or proxy section. Exact byte assignments require fixtures with independently varied options. |

Finding `06` corrects the interpretation of byte `0x03`. It is the first record version in native TMAC files. The fork reads all three presets and leaves the original 327 bytes intact during either an unchanged or selection-only save. Naming edits and deletions are verified byte for byte against the native wire layout. Opening the edited files in TMAC remains unverified.

---

## `.cpf`

| Evidence | Location |
|----------|----------|
| Import filter `*.cpf` | `installer-utf16-strings.txt`, `01` |
| Class `ObsoletePresetFormats` | `pe_5_off4612926-strings.txt` |
| On-disk sample | A v5 Release 3 installer yielded a 506-byte fixture with four version-1 records. |

Finding `06` records the fixture, the byte layout and a read-only parser. A factory version-0 fixture remains open.

---

## `oui.db` (offline)

| Observation | Detail |
|-------------|--------|
| Size | 1,940,389 B (`Program Files (x86)\Technitium\TMACv6.0\oui.db`) |
| Header | Version byte `1`, little-endian 64-bit floating-point timestamp (consistent with an OLE Automation Date), and little-endian 32-bit record count |
| Record | Little-endian 32-bit numeric key and three strings. Each string is prefixed by a little-endian 16-bit byte length. The observed strings are valid UTF-8 and represent the formatted prefix, vendor name and postal address. |
| Validation | The parser consumed all 1,940,389 bytes across 21,362 records. The 1,678 differing numeric keys match sign extension of a 16-bit value. The display strings contain 21,359 unique prefixes. |
| TMAC code refs (**SI**) | `NICVendor.LoadDB`, `SaveDB`, `ParseOUI`, `Database file version not supported.` (`01`) |
| Fork (**IS**) | `VendorList.cs` → `%LocalAppData%\Dzmac.Core\oui.db` from HTTPS `oui.txt`. Earlier `oui.csv` caches remain readable. |

The OpenMAC Release build read the installed version 1 database as an offline fallback and loaded 21,359 unique prefixes. Prefix `00000C` resolved to Cisco Systems, Inc. The installed database retained its SHA-256 checksum. The adapter panel rendered the expected vendor address and the active MAC’s `(Original)` marker using an installed vendor record.

OpenMAC parsed 40,603 base-16 rows from an IEEE snapshot and reloaded 40,600 unique prefixes from the native cache it wrote. An independent parser consumed the entire generated file and checked the keys, field lengths, UTF-8 data, and record count. A separate live refresh verified that IEEE’s UTC `Last-Modified` value survived closing and reopening the cache. A later conditional request returned HTTP 304 and left the file SHA-256 unchanged. [IEEE MA-L registry](https://standards-oui.ieee.org/oui/oui.txt)

The original TMAC binary reported `TMACv6` error 6, `Overflow`, in a scratch launch using the 40,600-record cache. The native reader at `0x462EB6` reads a four-byte count. The vendor lookup at `0x463234` takes the same array’s upper bound and calls VB6 `__vbaI2I4` at `0x463238`, which narrows that bound to a signed 16-bit integer. The loop also increments a signed 16-bit index at `0x463290`. A second scratch copy with 32,767 records exited without a visible error dialog while the installed copy was open. The trial did not reach an observable vendor detail, so a positive vendor lookup in original TMAC remains unverified. OpenMAC retains the complete IEEE list.

---

## Tray, traffic, updater (static component map)

| Feature | TMAC static components | Fork (`dzmac-ref`) |
|---------|------------------------|---------------------|
| **Tray** | `frmTray` at `0x15400`, `mnuTray` at `0x15C20`, `mnuTrayAnimation` at `0x15C28`, and `Shell_NotifyIcon` at `0x1F65C`. Separate `SystemTrayIcon` and `SystemTrayIconAnimation` names at `0x436A0` and `0x436B0`. | WinForms `NotifyIcon`, hide/restore/exit commands, independent visibility and activity preferences, and receive/send icon states from the existing sampler. |
| **Traffic** | `GetIfEntry` at `0x15800`, `NetworkTrafficTimer` at `0x18864`, `NetworkTrafficChartRows` at `0x18A90` | Existing `MainForm.PerformanceTimer_Tick` samples received and sent bytes from the selected interface. `PerformanceGraphPanel_Paint` renders both histories. The sampling and chart behavior were checked in source. |
| **Updater** | `CheckForUpdates`, `mnuCheckUpdates`, `mnuAutoUpdatesEnabled`, URL `http://go.technitium.com/fwlink/?id=11` (**SI** `installer-utf16-strings.txt`); `application/octet-stream` / version strings in `01` | `CheckUpdateItem` hidden, `NotImplemented()` (**IS** `MainForm.cs`) |

The TMAC runtime and updater endpoint were outside these checks.

An isolated .NET Framework 4.8.1 test compiled and ran the fork's `NotificationArea.cs` against a WinForms window. It verified toggling icon visibility and activity, three activity states, return to the idle icon, hiding and restoring the window, reusing cached icons, restoring a normally minimized window, and exiting. The full elevated DZMAC application and TMAC tray behavior were outside this test.

---

## Claims corrected (no tested / exhaustive RE)

| Prior claim | Correction |
|-------------|------------|
| “Core TMAC-equivalent” / high % parity in `03` / `PARITY` | **Source-level** overlap only; not interoperability-tested |
| “Parity achieved” (NIC, MAC, OUI, random) | Live NIC inventory and OpenMAC native OUI read/write are verified. The original TMAC runtime and elevated MAC workflows have remaining checks. |
| “RE complete” | **Static/string** coverage for v6.0.7 surface map; **not** exhaustive VB6 decompilation |
| Elevated run / MAC apply | **Not proven** this engagement |

---

## Blockers (fixtures / scope needed)

1. **TMAC `.tpf` inter-preset and trailing data** — byte ranges are identified. Assigning the fields requires additional TMAC exports with independently varied IPv4, IPv6 and proxy settings.
2. **`.cpf` version-0 fixture and GUI import** — the offline parser verified the factory version-1 sample.
3. **`oui.db`** — additional file versions and runtime import behavior remain unverified.
4. **Non-persistent MAC / disable revert** — elevated behavioral test (out of scope).
5. **Tray / traffic / updater** — exact TMAC event behavior and the updater installer flow remain unverified. No matching updater was added.

## Artifacts added this pass

- `captures/analyze_oui_db.py`
- `captures/samples/default-tpf-source-report.json`
- `captures/samples/oui-db-survey.json`


## Tray and traffic follow-up

The installed v6.0.7 `frmTray` record contains four 318-byte ICO streams after OLE picture headers at `0x238A5`, `0x23A1D`, `0x23B95`, and `0x23D0D`. The `Picture1` control indexes are 0, 1, 2, and 3 in file order. Index 3 shows the full stationary mark. The setter selects it at VA `0x4A4BF1`. Both `Timer2` and `Timer3` specify 500 ms. The animation handler at VA `0x4A5701`–`0x4A5747` changes direction when the next index exceeds either endpoint and holds that endpoint for one extra tick. The shell callback at VA `0x4A407C` handles left and right button release and checks whether the owner window is enabled.

The OpenMAC Release tray harness counted 68, 102, 136, 136, 102, 68, 28, 28, 68, and 102 white pixels on ten successive WinForms timer events over 5.03 seconds. Single left release, right release, disabled-owner handling, restoration, and the 11 menu positions including separators matched the compiled reference behavior. A live Explorer recording of the original icon remains outstanding.

The traffic check reproduced the four counter and speed strings shown in the vendor screenshot, confirmed each string fit its row, and read live interface counters. The fixture used the displayed byte totals and sample sizes. [Vendor screenshot](https://technitium.com/tmac/ScreenShot1.png)

### Traffic sampling and history

The adapter’s traffic monitor starts a timer with `0x3E8` milliseconds at `0x457A6A`. Its callback reads `MIB_IFROW` through `GetIfEntry` at `0x457BA6` and widens the unsigned input and output octet values at `0x457BCC` and `0x457BFB`. It subtracts the previous count independently for each direction, skipping subtraction when the previous count is zero. The chart conversion multiplies each per-tick delta by eight and divides by 1,000 at `0x457E64`–`0x457E98`. Values below 0.01 kbps become zero in the plotted data. The adapter initializer at `0x44E878` passes `0x78` to the chart-row setter at `0x458210`. [Windows MIB_IFROW documentation](https://learn.microsoft.com/en-us/windows/win32/api/ifmib/ns-ifmib-mib_ifrow)

The Release WinForms check used the native counter reader in 32-bit and 64-bit processes and checked that both results fell between independent Windows readings. Direct input samples reproduced the reference send and receive rates, retained the newest 120 samples, and displayed 8 bps while plotting zero. OpenMAC starts a new baseline for a counter that decreases. MSChart’s exact axis rounding remains unverified.

### Chart and readout palette

The published screenshot shows red `#FF0000` and green `#0A800A` traces, a gray `#646464` baseline, and `#C00000` and `#008000` readouts against `#F8F8F8`. The Release render matched all six colors and the 229-pixel continuous baseline at the compact window size. The graph and label rows are adjacent. [Vendor screenshot](https://technitium.com/tmac/ScreenShot1.png)

The packed chart state is a 16,486-byte stream following the little-endian length at file offset `0x29F55` in the verified payload. The stream begins with `0x12344321`. Windows identified the registered control as Microsoft Chart Control 6.0. A test of that installed control in a separate WinForms host returned a runtime license error before any data could be measured. Its autoscaling remains unverified. [Microsoft AxHost documentation](https://learn.microsoft.com/en-us/dotnet/api/system.windows.forms.axhost?view=netframework-4.8.1)
