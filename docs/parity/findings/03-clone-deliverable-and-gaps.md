# 03 — TMAC clone deliverable and gaps

**Date:** 2026-11-29  
**Track:** APP-RE  
**Goal:** TMAC-equivalent runnable app on paneer's machine

## Deliverable

| Item | Path |
|------|------|
| **Application (GUI + CLI)** | `C:\Users\rkfam\Desktop\web-re\lab\dzmac-ref\src\dzmac\bin\Release\net481\dzmac.exe` |
| **Orchestration / parity** | `C:\Users\rkfam\Desktop\web-re\lab\tmac-clone\` |
| **Build notes** | `lab\dzmac-ref\BUILD-RUN.md` |
| **Upstream reference** | DeltaZulu [DZMAC](https://github.com/DeltaZulu-OU/dzmac) + local fork patches under `lab\dzmac-ref` |

**Relation to Technitium TMAC v6.0.7:** C# fork with source-level coverage of core adapter-management workflows and its own interface. TMAC and DZMAC use different Windows APIs for adapter reset. Equivalent runtime behavior was not tested. See `01-tmac-feature-inventory.md`, `02-dynamic-recon.md` and `05-interop-static-pass.md`.

### Objective checklist (this machine)

| Requirement | Status | Evidence |
|-------------|--------|----------|
| RE TMAC v6.0.7 | Partial | Static inventory, prior limited dynamic observations and offline format checks in findings `01`, `02` and `05` |
| GUI: list NICs | Done | DZMAC MainForm, physical-first + show all |
| CLI: list NICs | Source only | `CliHandler -list` (fork); **not runtime-tested this checkpoint** |
| Change/restore MAC (`NetworkAddress`) | Done | `MacRotationService`, CLI + GUI |
| Random OUI / `-r02` | Done | `VendorList`, CLI flags |
| Presets / OUI | Partial | All three stock presets read by the fork serializer. Renaming, deleting or editing supported IPv4 fields preserves unrelated native record data. The GUI warns before writes that would discard unsupported data. The fork uses its own OUI store. |
| Notification area | Component smoke-tested | **File → Move to notification area**, restoration and exit, saved display preferences and receive/send indicators |
| Live traffic graph | Present in source | Managed timer and receive/send graph in `MainForm.cs` |
| Builds on machine | Done | `BUILD-RUN.md`, `Directory.Build.props` |
| Runs (elevated) | Manifest only | `app.manifest` `requireAdministrator` — **not** a successful runtime proof; see `04-checkpoint-coverage.md` |
| Gaps documented | Done | this file, `04-checkpoint-coverage.md`, `lab/tmac-clone/PARITY.md` |

## Paneer fork deltas (vs upstream DZMAC)

1. **`src/Directory.Build.props`** — `dotnet msbuild` resource fix for ObjectListView.
2. **CLI ` -list`** — tab-separated adapter listing without `-n`.
3. **CLI non-persistent `-nm`/`-nr`/`-nr02`** — `persistOriginalRecord: false` + `MacRotationService` apply path (matches TMAC `OriginalNetworkAddress` behavior).
4. **Help text** — documents non-persistent semantics.
5. **Notification area** — provides an explicit move action and a visible icon with restoration and exit actions.

## Known gaps vs full TMAC v6.0.7

Full matrix: `lab/tmac-clone/PARITY.md`. Summary:

- **Open functionality:** IPv6/DHCPv6 configuration, IE proxy `-pxy`, auto-updater, CLI `-p`/`-f`, `.cpf` import and the full TMAC preset format. Exact TMAC tray timing remains unverified.
- **Intentional hardening:** DZMAC uses HTTPS OUI fetch + optional manifest (TMAC uses cleartext HTTP).

## Run

```powershell
# List adapters (elevated)
Start-Process "...\dzmac.exe" -Verb RunAs -ArgumentList '-list'

# GUI
Start-Process "...\dzmac.exe" -Verb RunAs
```

Or: `lab\tmac-clone\run.ps1`

## Closure

The Release build succeeded. The parity tracker records remaining differences and unverified runtime behavior.
