# OpenMAC changelog

## 1.3.0

**Unsigned Windows release.** Windows may show an unknown publisher warning. Download only from this repository. Compare the SHA-256 of your download with `SHA256SUMS.txt` before opening it. Matching hashes check file integrity and do not establish publisher identity.

### What's new

- The adapter list follows devices when Windows adds, removes, disables or re-enables them. Link speed refreshes after reconnection.
- The desktop adds light and dark themes, saved addresses, change history, preset previews and an optional start-at-sign-in setting.
- The optional automation agent supports rules, schedules and pause controls. Installing OpenMAC leaves the agent off by default.
- The console supports JSON output, previews of proposed changes, connection reports and network presets.
- The installer removes matching startup entries from loaded Windows profiles on full removal. It preserves startup commands for other copies.

### Installation

Use `OpenMAC.Setup.exe` to install on Windows with .NET Framework 4.8.1, or extract the entire portable ZIP before starting OpenMAC. Setup adds `omac` to PATH for newly opened terminals.

### Known limits

- Adapter changes can interrupt networking. Avoid changing the connection used for remote access. Driver support varies. Some Wi-Fi drivers ignore address changes, and hotspot synchronization requires a compatible virtual adapter.
- Physical USB removal, additional Wi-Fi chipsets and some VPN configurations still need hardware testing. Sign-in cleanup does not mount logged-out profiles.
- The WinGet and Scoop manifests are supplied as release assets. They do not indicate acceptance into either community catalog.
