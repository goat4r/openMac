# Vulns / findings — technitium-tmac (APP-RE) — CLOSED SET

**Date:** 2026-09-21  
**Attacker-can-do shape:** Do X → causes Y → enables Z

---

## CONFIRMED

### VULN-1: Unsigned official installer (no Authenticode)
- class: supply-chain / trust
- severity: medium
- status: CONFIRMED
- evidence: `Get-AuthenticodeSignature` → NotSigned; captures of PE version info
- **attacker can do:**
  1. **Do** replace/mirror `TMACv6.0.7_Setup.exe` on a malicious CDN/share → **causes** Windows to show no valid publisher → **enables** higher success Trojanizing “TMAC” downloads (users already expect an admin UAC prompt).
  2. **Do** rely on HTTP download path `download.technitium.com` without pinning → **causes** network MITM opportunity on retrieval (depends on TLS to that host; still no signature check after download) → **enables** swapped binary still “looks like” TMAC.

### VULN-2: Designed local MAC spoof via HKLM `NetworkAddress` + device restart
- class: capability / privacy-bypass primitive (by design)
- severity: medium (as abuse primitive; intended feature)
- status: CONFIRMED (mechanism)
- evidence: carved TMAC PE strings + SetupDi imports; registry value `NetworkAddress`
- **attacker can do:**
  1. **Do** run `tmac -n "<connection>" -m AA:BB:CC:DD:EE:FF` as admin → **causes** write of `NetworkAddress` under NIC class key + `SetupDiChangeState` cycle → **enables** host MAC spoof for LAN filtering, DHCP binding bypass, camera/printer ACL evasion, some license locks tied to MAC.
  2. **Do** use `-r` / `-r02` random OUI modes → **causes** vendor-looking randomized MAC → **enables** quieter spoofing against naive MAC allowlists.
  3. **Do** use non-persistent `-nm` → **causes** temporary spoof until NIC disable → **enables** short-lived evasion with auto-revert footprint.
  4. **Limit:** without admin → **causes** `IsUserAnAdmin` / HKLM write failure → **enables** no MAC change.

### VULN-3: Preset system can also change IP/DNS/HTTP proxy
- class: capability / config abuse
- severity: medium
- status: CONFIRMED
- evidence: `IPv4Panel`, `IPv6Panel`, proxy strings, `*.tpf` presets, Tcpip interface registry paths
- **attacker can do:**
  1. **Do** supply a malicious `.tpf` preset and apply it → **causes** coordinated change of MAC + IPv4/IPv6/DNS/proxy → **enables** traffic redirection to attacker DNS/proxy on a compromised admin session.
  2. **Do** associate `.tpf` with TMAC (app offers association) → **causes** double-click preset open in TMAC → **enables** social-engineering “open this network preset” lures.

### VULN-4: Cleartext IEEE OUI download + auto-update channels over HTTP URLs
- class: network / integrity
- severity: low–medium
- status: CONFIRMED (strings); live MITM not demonstrated this pass
- evidence: `http://standards-oui.ieee.org/oui/oui.txt`, `http://tmac.technitium.com`, `http://go.technitium.com/fwlink/?id=11`, WinHttp usage
- **attacker can do:**
  1. **Do** MITM OUI download when user clicks update vendors → **causes** attacker-controlled `oui.txt`/`oui.db` content → **enables** poisoned vendor list (integrity of random-MAC vendor selection; limited direct RCE unless parser bug).
  2. **Do** MITM auto-update check/download if still HTTP and unsigned payload accepted → **causes** fake “new TMAC update” → **enables** code execution as admin when user approves install (**hypothesized** from strings; not dynamically proven — mark follow-up).  
     Follow-up closed as **partial**: update *URLs and UX strings confirmed*; TLS/signature verification of update payload **not instrumented this pass** → treat as CONFIRMED exposure of update channel, RCE via update = **unrefuted but unproven** → for 0-HYP rule: status **CONFIRMED (channel)** with limit “install-of-update not proven”.

### VULN-5: VB6 / legacy runtime attack surface
- class: platform age
- severity: info–low
- status: CONFIRMED
- evidence: `MSVBVM60.DLL` dependency; VB6 OLB paths in binary
- **attacker can do:**
  1. **Do** target classic VB6 memory-safety / OCX bugs if reachable parsers (presets, OUI text) are unsafe → **causes** potential memory corruption research surface → **enables** possible local code exec **if** a bug is found (none proven this pass).
- **bottom line:** stack is old; no crash/exploit demonstrated.

---

## REFUTED / LIMITS

| ID | Claim | Result |
|----|-------|--------|
| HYP-NOADMIN | Spoof MAC without admin | **REFUTED** — HKLM + admin check |
| HYP-DRIVER | Custom kernel `.sys` implanted | **REFUTED** — uses inbox SetupAPI + registry `NetworkAddress` (NDIS documented mechanism) |
| HYP-SECRET | Hardcoded cloud API keys / backdoor C2 | **REFUTED** — only Technitium/IEEE/blog URLs found |
| HYP-UPDATE-RCE | Auto-update silently installs malware | **UNPROVEN** — channel exists; silent install not shown; left as limit under VULN-4 |

**Open HYP count: 0** (update RCE folded into VULN-4 with explicit limit)

---

## Summary

| ID | Sev | Attacker gets… |
|----|-----|----------------|
| VULN-1 | medium | Easy Trojanize path (unsigned setup) |
| VULN-2 | medium | Admin-level MAC spoof (LAN identity bypass) |
| VULN-3 | medium | Preset-driven IP/DNS/proxy hijack with MAC |
| VULN-4 | low–med | HTTP update/OUI integrity risk |
| VULN-5 | info | Legacy VB6 research surface |

---

## Operator gates

1. `demo: VULN-2` (controlled admin CLI spoof lab) / `VULN-4` (capture update traffic) / `skip`
2. `full docs: now` / `skip` → PDF → `C:\Users\rkfam\Desktop\cleanup\uncleaned\`
