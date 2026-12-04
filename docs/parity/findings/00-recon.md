# 00 — Recon | Technitium MAC Address Changer v6.0.7

**Date:** 2026-09-21  
**Track:** APP-RE

## Artifacts

| File | Notes |
|------|--------|
| Download | https://download.technitium.com/tmac/TMACv6.0.7_Setup.zip |
| Installer | `TMACv6.0.7_Setup.exe` (5,347,164 bytes) |
| SHA256 | `a453b3ea8d8133531fad26b18701c694c324cc201e3069d07e99f0e100908c1a` |
| MD5 | `a7c8cf1d50ebe630a7d0c47686a0abbf` |
| Signature | **Not digitally signed** |
| Installer product | Technitium Installer v4.4 (VB6 / `MSVBVM60.DLL`) |
| Main app (carved) | `bin/payload/pe_5_off4612926.exe` ≈ TMAC VB6 app (`TMAC.exe` / `TMACv6`) |

## Stack

- Language: **Visual Basic 6** runtime
- UI: VB6 forms + common controls (bundled OCX/DLLs inside installer)
- Privilege: checks `IsUserAnAdmin`; installer warns admin required
- Network: `WINHTTP.dll` for OUI download + automatic updates

## How MAC change works (mechanism)

1. Resolve NIC via SetupAPI: `SetupDiGetClassDevsA` / `SetupDiEnumDeviceInfo` / `SetupDiGetDeviceRegistryPropertyA`
2. Write spoofed MAC to driver registry value **`NetworkAddress`** under  
   `HKLM\SYSTEM\CurrentControlSet\Control\Class\` (+ related Network/Nsi/Tcpip keys)
3. Persist original as `OriginalNetworkAddress` (restore path)
4. Apply by toggling device state: `SetupDiSetClassInstallParamsA` + **`SetupDiChangeState`** (disable/enable NIC)
5. Non-persistent mode: MAC reverts when adapter disabled (documented in CLI help)

## CLI (from embedded help strings)

```
Usage: tmac -n network_connection_name [options]
  -m / -nm     persistent / non-persistent MAC
  -r / -nr     random vendor MAC persistent / non-persistent
  -r02 / -nr02 random with 0x02 first octet (Wi‑Fi workaround)
  restore original / fix original-record options also present
```

## Extra surfaces beyond MAC

- IPv4/IPv6 address, gateway, DNS panels
- HTTP proxy settings in presets
- Preset files `*.tpf` / import `*.cpf`
- OUI vendor DB `oui.db` — download from IEEE HTTP URL
- Auto-update check (strings reference `http://tmac.technitium.com`, `http://go.technitium.com/fwlink/?id=11`, blog/site)

## Captures

`targets/technitium-tmac/captures/` · carved PEs in `bin/payload/`

**Feature inventory (TMAC vs DZMAC):** `findings/01-tmac-feature-inventory.md`  
**Dynamic recon (pe_5 launch, no reg/MAC):** `findings/02-dynamic-recon.md`  
**Checkpoint coverage table:** `findings/04-checkpoint-coverage.md`

## Closure

Open HYP: **0** — see `vulns.md`
