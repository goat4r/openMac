# 04 — Checkpoint coverage table (static / offline)

**Date:** 2026-11-29  
**Deliverable:** `lab/dzmac-ref` (paneer fork)  
**Scope this checkpoint:** reconcile `01`–`03`, `PARITY.md`, fork **source only** — no process launch, no registry/NIC mutation, no updater fetch.

### Evidence codes

| Code | Meaning |
|------|---------|
| **DO** | Directly observed (prior dynamic pass in `02-dynamic-recon.md`; not re-run this checkpoint) |
| **SI** | Static inference (PE/strings/installer/`01-tmac-feature-inventory.md`) |
| **IS** | Implemented in fork source (`lab/dzmac-ref/src/DZMAC/`) |
| **UG** | Unresolved gap / not verified |

### Offline artifacts (preset / OUI)

| Artifact | In repo? | On disk (install tree) | Notes |
|----------|----------|------------------------|-------|
| `.tpf` | **Yes** — `captures/samples/Default.tpf` (copied 2026-11-29, SHA256 `29106FA8…FEEB`, 327 B) | `C:\Program Files (x86)\Technitium\TMACv6.0\Default.tpf` | Header `01 03 00 01` + UTF-16LE name `Random MAC Address` matches DZMAC `TpfSerializer` 4-byte header; **full preset tail / IPv6+proxy blocks not field-verified** |
| `.cpf` | `captures/samples/presets-v5r3.cpf` | Extracted from the archived v5 Release 3 installer | All 506 bytes and four version-1 records parsed offline in finding `06`. |
| `oui.db` | **No copy** (1.94 MB) | `…\TMACv6.0\oui.db` | Version 1 layout validated across every record in finding `05`. DZMAC uses `oui.csv`. |
| `CLIHelp.txt` | `captures/dynamic-isolated/CLIHelp.txt` | Install tree | **SI** CLI flag text; pe_5 has no `Usage: tmac` string (**01**) |

---

## Coverage matrix

| Surface | TMAC v6.0.7 | Fork (`dzmac-ref`) | Evidence |
|---------|-------------|-------------------|----------|
| **GUI — NIC list** | Adapter list + status, enable/disable in UI | `MainForm` + `NetworkAdapterFactory`, physical-first filter | TMAC **SI** forms/menus in `01`; fork **IS** |
| **GUI — MAC change/restore** | `NetworkAddress` + `OriginalNetworkAddress`, `SetupDiChangeState` (**SI** declares) | `MacRotationService`, `NetworkAdapter` registry + adapter cycle | TMAC mechanism **SI** + **DO** process-only (`02` no MAC write); fork **IS**; **UG** byte-identical apply path vs SetupAPI |
| **CLI — help** | `CLIHelp.txt` / installer; pe_5 opens GUI on `/?` | `-help` → `CommandLineHelpContent` | TMAC **DO** empty stdout, GUI window (`02`); fork **IS** |
| **CLI — list NICs** | Not documented as `-list` in TMAC help (**SI** connection picker in GUI) | `-list` in `CliHandler.ListAdapters` | TMAC **UG** dedicated list flag; fork **IS** (extension, not TMAC parity) |
| **CLI — `-n`, `-m`, `-r`, `-r02`, `-ro`, IPv4 flags** | Documented in `CLIHelp.txt` (**SI**) | `CliHandler` supported paths | TMAC **SI**; fork **IS** |
| **CLI — `-nm`/`-nr`/`-nr02`** | Non-persistent semantics in help (**SI**) | `MacOperation.IsNonPersistent` + `persistOriginalRecord` | TMAC **SI**; fork **IS** in source; **UG** disable-time revert behavior (not tested) |
| **CLI — `-p`/`-f`** | Load preset / `Default.tpf` (**SI**) | Added to `UnsupportedOptions` | TMAC **SI**; fork **IS** reject; **UG** implement |
| **CLI — `*6`, `-pxy`** | IPv6 + IE proxy (**SI**) | Rejected unsupported | TMAC **SI**; fork **IS** reject |
| **Presets `.tpf`** | MAC/IPv4/IPv6/proxy sections (**SI** checkboxes) | `TpfSerializer` partial; GUI import/export | All three stock presets read by the actual serializer. Unchanged saves preserve all bytes. Saving edited records can discard unsupported settings. See finding `05`. |
| **Presets `.cpf`** | Legacy import and two record versions identified in native code | Offline parser and a GUI preview under **File → Open Preset**. Adding legacy entries to the editable list remains open. | See finding `06`. |
| **IPv4/DNS** | GUI + CLI (**SI**) | GUI + CLI **IS** | TMAC **SI**; fork **IS** |
| **IPv6/DHCPv6** | Registry paths + `dhcpcsvc6` (**SI**) | Read-only IPv6 display; CLI `*6` rejected | TMAC **SI**; fork **IS** display-only; **UG** write path |
| **Proxy (IE/WinINET)** | `ProxyEnable`/`ProxyServer`, `-pxy` (**SI**) | Not implemented | **UG** |
| **Tray** | `frmTray`, animation, separate icon and animation settings (**SI** binary strings) | Notification-area commands, saved preferences and traffic indicators | Fork component verified in a WinForms smoke test. Exact TMAC animation and runtime comparison remain open. |
| **Traffic chart** | `GetIfEntry`, `NetworkTrafficTimer` (**SI**) | Existing receive/send chart and sampling timer in `MainForm` | Source confirmed. Visual and timing equivalence remain unverified. |
| **OUI** | HTTP `oui.txt` → `oui.db` (**SI**) | HTTPS → `oui.csv` (**IS** `VendorList`, `Downloader`) | TMAC **SI** + on-disk `oui.db`; fork different store/format |
| **Updater** | `go.technitium.com/fwlink/?id=11` (**SI**) | `CheckUpdateItem` hidden, `NotImplemented()` | TMAC **SI**; fork **IS** stub; **UG** |
| **Admin / elevation** | `IsUserAnAdmin` (**SI**); PE has **no** embedded UAC manifest (`02`) | `app.manifest` `requireAdministrator` (**IS**) | Manifest = **requirement SI/IS**, **not** proof of successful elevated operation this checkpoint |
| **Build** | N/A (VB6 binary) | `BUILD-RUN.md`, `Directory.Build.props` | Prior build **DO** (out of scope this pass); source **IS** |

---

## Doc reconciliation notes

- **`03-clone-deliverable-and-gaps.md`:** “Runs (elevated)” overstated — treat as **manifest requirement** until a controlled elevated runtime pass is recorded.
- **`PARITY.md`:** Secondary CLI table was stale (`-nm` mapped to `-m`); corrected in this checkpoint (see `PARITY.md` § Checkpoint).
- **`01` vs offline `.tpf`:** DZMAC header/parser model aligns with shipped `Default.tpf` bytes; TMAC-specific trailing sections remain **UG**.

## Remaining unknowns (ordered)

1. Non-persistent MAC **runtime** revert on adapter disable (TMAC help claim vs fork `MacRotationService`).
2. `.cpf` version-0 fixture and full GUI import.
3. TMAC `.tpf` bytes after MAC-mode byte for IPv6/proxy inclusion flags.
4. `oui.db` formats beyond the verified version 1 fixture.
5. Updater download/install handler behavior (strings only).
6. Elevated **fork** CLI/GUI MAC apply on a live NIC (explicitly out of scope this checkpoint).
