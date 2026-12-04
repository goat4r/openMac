# 01 — TMAC v6.0.7 feature inventory (static)

**Date:** 2026-11-29  
**Payload:** `bin/payload/pe_5_off4612926.exe` (729,088 bytes, PE32)  
**Version resource (UTF-16 in pe_5):** FileVersion `6.00.0007`, OriginalFilename `TMAC.exe`, ProductName `Technitium MAC Address Changer by Shreyas Zare`, copyright `(c) 2015`  
**Compared with:** `lab/dzmac-ref/README.md` and `lab/dzmac-ref/src/DZMAC/` (CLI + preset model)

pe_5’s import table is only `MSVBVM60.DLL`. SetupAPI, IP Helper, dhcpcsvc6, advapi32, shell32, and WinHTTP are VB6 `Declare` strings, resolved at runtime. They are not IAT entries.

String sources:

- Payload ASCII declares and form/method names: `pe_5_off4612926.exe`
- Payload UTF-16 registry paths, URLs, dialog text: same file (offsets below are file offsets)
- CLI flag spellings: installer-embedded help, `captures/installer-strings.txt` around the `Usage: tmac` block (also copied into the bundled HTML help). pe_5 references `CLIHelp.txt` at UTF-16 `0x1fa94` and does **not** contain the literal `Usage: tmac` / `-pxy` / `-nr02` strings. Treat flag names as packaged-help evidence, and the matching panels as payload-symbol evidence. **Dynamic:** `/?` and `-help` launch the GUI with empty stdout — see `findings/02-dynamic-recon.md`; ship `CLIHelp.txt` beside the exe for text help.

## CLI flags

`Usage: tmac -n network_connection_name [options]`

The raw help header is `MAC Address Options [-m/nm/r/nr/r02/nr02]`. The HTML help header is stale (`[-m/nm/r/nr]`) but the HTML body still documents `-r02` and `-nr02`.

| Flag | Help text (packaged CLI help) | Payload evidence | DZMAC |
|---|---|---|---|
| `-n <name>` | Select connection | `CommandLine`, `frmCLIHelp`, `mnuCLIHelp` | Implemented |
| `-m [mac]` | Persistent MAC. Blank restores original. Format `00:01:02:03:04:05` | `ChangeNetworkAddress`, `chkPersistentMAC` | Implemented |
| `-nm [mac]` | Non-persistent. Restores when the connection is disabled. Blank restores original | same + `OriginalNetworkAddress` | Parsed, but applied with the same path as `-m` |
| `-r` | Random persistent MAC from the vendor list | `GetRandomMACAddress` | Implemented (persistent) |
| `-nr` | Random non-persistent MAC from the vendor list | same | Parsed; not a distinct non-persistent path |
| `-r02` | Random persistent, first octet `0x02` | `optRandom02`, `chk02MAC` | Implemented |
| `-nr02` | Random non-persistent, first octet `0x02` | same | Parsed; not a distinct non-persistent path |
| `-i ip/mask[,ip/mask...]` | Set IPv4 addresses | `IPv4Address.AddIPInRegistry` | Implemented |
| `-g gw/metric[,gw/metric...]` | Set IPv4 gateways | `IPv4Gateway.AddGatewayInRegistry` | Implemented |
| `-d dns[,dns...]` | Set IPv4 DNS | `IPv4NameServers.WriteNameServers` | Implemented |
| `-h` | Enable DHCPv4 | `AdapterInfo.EnableDHCPv4`, `mnuEnableDHCPv4` | Implemented |
| `-rl` | Release DHCPv4 | `IpReleaseAddress`, `mnuReleaseIPv4` | Implemented |
| `-rn` | Renew DHCPv4 | `IpRenewAddress`, `mnuRenewIPv4` | Implemented |
| `-i6 ip/prefix[,...]` | Set IPv6 addresses | `IPv6Address.AddIPInRegistry`, `chkIPv6Address` | Rejected (`Unsupported option`) |
| `-g6 gw/metric[,...]` | Set IPv6 gateways | `IPv6Gateway.AddGatewayInRegistry` | Rejected |
| `-d6 dns[,...]` | Set IPv6 DNS | `IPv6NameServers.WriteNameServers` | Rejected |
| `-h6` | Enable DHCPv6 | `AdapterInfo.EnableDHCPv6`, `mnuEnableDHCPv6` | Rejected |
| `-rl6` | Release DHCPv6 | `mnuReleaseIPv6`, `ipconfig /release6` | Rejected |
| `-rn6` | Renew DHCPv6 | `mnuRenewIPv6`, `ipconfig /renew6` | Rejected |
| `-pxy [ipv4:port]` | Set IE HTTP proxy. Bare `-pxy` disables it (HTML examples) | `IEProxy.SetProxySettings`, `chkEnableProxy` | Rejected |
| `-f [preset_file]` | Load a `.tpf`. Omitted path loads `Default.tpf` | `LoadPreset`, `Default.tpf` at UTF-16 `0x16704` | Rejected |
| `-p <preset_name>` | Apply that preset; overrides MAC/IPv4/IPv6 flags above | `SetPreset`, `vApplyPreset` | Rejected |
| `-s` | Silent. Suppresses popup message boxes on error | `CommandLine` only. No `Silent mode` string inside pe_5 | Ignored. Source comment calls it “statistics”; help text says silent |
| `-re` | Disable+enable the connection | `SetupDiChangeState` | Implemented |
| `-di` | Disable | same | Implemented |
| `-en` | Enable | same | Implemented |
| `-ro` | Rewrite the original-MAC record, then restore that MAC | `ResetOriginalNetworkAddress` | Implemented |
| `-help` | Print help | `CLIHelp.txt`, `mnuCLIHelp` | Implemented |

Packaged examples:

```
tmac -n Local -m 00:01:02:03:04:05 -re
tmac -n Local Area Connection -nr -re
tmac -n Local Area Connection -p my net config -re
tmac -pxy 192.168.1.1:8080
tmac -pxy
```

File association launches the app as `" -o %1` (UTF-16 `0x1feec`) plus DDE (`RecvDDE` / `SendDDE`, `frmDDE`). That is a separate open-file switch from the table above.

### Installer switches (setup exe, not pe_5)

From the bundled HTML help:

| Switch | Meaning |
|---|---|
| `/default` | Default install. Must be the only switch |
| `/desktop` | Desktop shortcut |
| `/startmenu` | Start Menu shortcut |
| `/programmenu` | Programs-folder shortcut |
| `/allusers` | Shortcuts for all users (default is current user) |
| `/path "<dir>"` | Install directory |

DZMAC ships as a portable executable and has no installer.

## Registry keys

All of these are UTF-16 literals in pe_5. Hive is not stored on the key path; writes go through `RegCreateKeyA` / `RegSetValueExA` / `RegDeleteValueA` / `RegDeleteKeyA` (`advapi32.dll` declares at file `0x19f3c`). `DeleteKeyTree` is the recursive delete used by `AdapterInfo.DeleteAdapter` / `mnuDeleteNetworkAdapter`.

| Path or value | File offset | Role |
|---|---|---|
| `SYSTEM\CurrentControlSet\Control\Class\` | `0x19ec4` | NIC class key parent. Help text names `{4D36E972-E325-11CE-BFC1-08002BE10318}\<instance>` |
| `NetworkAddress` | `0x19f18` | Spoofed MAC. Written by `AdapterInfo.ChangeNetworkAddress` |
| `OriginalNetworkAddress` | `0x1a5c0` | TMAC’s saved original. `AdapterInfo.ResetOriginalNetworkAddress` |
| `SYSTEM\CurrentControlSet\Control\Network\{4D36E972-E325-11CE-BFC1-08002BE10318}\` | `0x1ae48` | Connection GUID lookup |
| `\Connection` | `0x1aef0` | Connection-name subkey |
| `NetCfgInstanceId` | `0x1c86c` | Bind class instance to Tcpip interface |
| `SYSTEM\CurrentControlSet\Services\Tcpip\Parameters\Interfaces\` | `0x1b0c8` | IPv4 interface parameters |
| `IPAddress`, `SubnetMask` | `0x1ac30`, `0x1ac48` | Static IPv4 |
| `DefaultGateway`, `DefaultGatewayMetric` | `0x1ac84`, `0x1aca8` | IPv4 gateways |
| `NameServer`, `DhcpNameServer` | `0x1ab88`, `0x1ad18` | Static vs DHCP DNS |
| `EnableDHCP` | `0x1ad60` | DHCPv4 toggle |
| `InterfaceMetric` | `0x1ad3c` | Interface metric |
| `LeaseObtainedTime`, `LeaseTerminatesTime` | `0x1ad7c`, `0x1adb4` | Lease display |
| `SYSTEM\CurrentControlSet\Services\Tcpip\Parameters\Adapters\` | `0x1b5b4` | Adapter-to-interface linkage |
| `SYSTEM\CurrentControlSet\Services\Tcpip\Linkage` | `0x1af1c` | Bind list |
| `\Device\` | `0x1af90` | Device-path suffix on linkage |
| `\DEVICE\TCPIP_` | `0x1a4a8` | Tcpip device prefix |
| `SYSTEM\CurrentControlSet\Services\Tcpip\Parameters\PersistentRoutes` | `0x1c07c` | Persistent IPv4 routes. Default route shape `0.0.0.0,0.0.0.0,` at `0x1c108`. Method `IPv4Gateway.DeletePersistentRoute` |
| `SYSTEM\CurrentControlSet\services\TCPIP6\Parameters\Interfaces\` | `0x1ab04` | IPv6 DNS (`NameServer`, `Dhcpv6NameServer`) |
| `SYSTEM\CurrentControlSet\services\TCPIP6\Linkage` | `0x1afa8` | IPv6 bind list |
| `System\CurrentControlSet\Control\Nsi\{eb004a01-9b1a-11d4-9123-0050047759bc}\7` | `0x1a720` | NSI store. Sits in the refresh / original-MAC cluster. Index meaning not recovered |
| `...\Nsi\{eb004a01-9b1a-11d4-9123-0050047759bc}\10` | `0x1a7c0` | Same GUID, index 10 |
| `...\Nsi\{eb004a01-...}\16` | `0x1a930` | Immediately before `AdapterInfo.GetIPv6InfoFromRegistry` |
| `Software\Microsoft\Windows\CurrentVersion\Internet Settings` | `0x1e890` | IE proxy hive (HKCU in normal WinINet use; hive not spelled in the string) |
| `ProxyEnable` | `0x1e90c` | `IEProxy.IsProxyEnabled` |
| `ProxyServer` | `0x1e968` | `IEProxy.GetProxySettings` / `SetProxySettings` |
| `SYSTEM\CurrentControlSet\Control\TimeZoneInformation` + `ActiveTimeBias` | `0x1c798`, `0x1c81c` | Bias for HTTP date formatting next to `If-Modified-Since` |

The native routines confirm the current-user hive. The reads at `0x48F565` and `0x48F6F1` pass the current-user root and the enable and server value names to the registry helpers. The writes at `0x48F7FC` and `0x48F909` use the same scope. The OpenMAC dialog uses the documented WinINet default-connection options and preserves the existing automatic settings. [Microsoft WinINet documentation](https://learn.microsoft.com/en-us/windows/win32/wininet/setting-and-retrieving-internet-options)

Uninstall registration `SOFTWARE\Microsoft\Windows\CurrentVersion\Uninstall\TMACv6.0` and `Technitium\TMACv6.0` are installer strings only. They are not in pe_5.

Local files named in pe_5, not registry: `tmacv6.set` (`0x163ac`, `Settings.ReadFrom`, error `Settings version not supported or invalid settings file.`), `oui.db`, `Default.tpf`.

## SetupAPI and related calls

### setupapi.dll declares (file `0x16a90`)

| API | Present |
|---|---|
| `SetupDiGetClassDevsA` | yes |
| `SetupDiEnumDeviceInfo` | yes |
| `SetupDiGetDeviceRegistryPropertyA` | yes |
| `SetupDiDestroyDeviceInfoList` | yes |
| `SetupDiSetClassInstallParamsA` | yes |
| `SetupDiChangeState` | yes |
| `SetupDiCallClassInstaller` | no |
| `SetupDiSetDeviceRegistryPropertyA` | no |
| `CM_Disable_DevNode` / `CM_Enable_DevNode` | no |
| `DeviceIoControl` | no |

State change is `GetDeviceState` / `SetDeviceState` methods over `SetupDiSetClassInstallParamsA` + `SetupDiChangeState`. No custom `.sys`.

Admin gate: `IsUserAnAdmin` (`shell32`, file `0x16804`).

### iphlpapi.dll / wsock32 (file `0x15844` and neighbors)

`GetInterfaceInfo`, `GetAdaptersInfo`, `GetAdaptersAddresses`, `GetAdapterIndex`, `GetIfEntry`, `GetIpForwardTable`, `GetIpForwardTable2`, `AddIPAddress`, `DeleteIPAddress`, `CreateIpForwardEntry`, `DeleteIpForwardEntry`, `InitializeIpForwardEntry`, `CreateIpForwardEntry2`, `DeleteIpForwardEntry2`, `InitializeUnicastIpAddressEntry`, `CreateUnicastIpAddressEntry`, `DeleteUnicastIpAddressEntry`, `GetUnicastIpAddressTable`, `FreeMibTable`, `ConvertInterfaceIndexToLuid`, `IpReleaseAddress`, `IpRenewAddress`. `inet_addr` / `inet_ntoa` come from `wsock32.dll`.

`GetIfEntry`, `NetworkTraffic`, `NetworkTrafficTimer` and `NetworkTrafficChartRows` support the static chart inventory. `IfIndex`, `LinkSpeed`, `LinkStatus`, `AdminStatus`, `OperationalStatus` are the row fields. `mnuShowSpeedInKBPS` identifies a unit control. DZMAC has its own traffic sampling timer and receive/send chart. See finding `05` for the source locations.

### dhcpcsvc6 (file `0x183ac`)

`Dhcpv6RequestParams`, `Dhcpv6RequestPrefix`, `Dhcpv6RenewPrefix`, `Dhcpv6ReleasePrefix`.

DHCPv6 release/renew also shells out: UTF-16 `ipconfig /release6` (`0x1b1b4`) and `ipconfig /renew6` (`0x1b3ec`) via `ExecPipe` → `CreateProcessW`, `CreatePipe`, `ReadFile`, `PeekNamedPipe`, `WaitForSingleObject`. Dialogs say the UI freezes until the call returns or times out. DHCPv4 release/renew uses `IpReleaseAddress` / `IpRenewAddress` instead of `ipconfig`.

IPv6 read path has two methods: `GetIPv6InfoFromAPI` (Vista+ unicast/forward tables) and `GetIPv6InfoFromAPIWinXP`. Address literals are rejected unless they are the 39-character colon form (`Invalid IPv6 address string format. String length must be 39 bytes.`).

`IPv6RouterDiscovery` and `IPv6RouterAdvertisement` are display fields. Status strings distinguish Stateless, Stateful, DHCPv6, and Manual.

### Bridge refusal

UTF-16 `ms_bridgemp` at `0x19e60`, next to `AdapterInfo.ChangeNetworkAddress`. Message: the Windows Network Bridge MAC cannot be changed; the bridge keeps the first member’s burned-in MAC with the first octet forced to `0x02`. `FFFFFFFFFFFF` is rejected as an invalid MAC.

## Preset format hints

Not a reconstructed parser. These are the on-disk names and the editor checkboxes.

| Item | Evidence |
|---|---|
| Primary extension | `Technitium Preset File (*.tpf)\|*.tpf` |
| Legacy import | same dialog plus `Configuration Preset File (*.cpf)\|*.cpf`. Class `ObsoletePresetFormats`. Errors: `File format not supported.`, `Invalid preset file format.`, `Invalid preset format.` |
| Default file | `Default.tpf`, auto-loaded when `-f` has no path |
| MAC choices | `optCustom`, `optOriginal`, `optRandom`, `optRandom02`. Display strings: `Use Custom:`, `Use Original`, `Use Random`, `Use Random (with 0x02 as first octet)` |
| Include gates | `chkIncludeMACAddress`, `chkIncludeIPv4`, `chkIncludeIPv6`, `chkIncludeProxy` |
| IPv4 body | `chkDHCPv4`, `chkIPv4Address`, `chkIPv4Gateway`, `chkIPv4DNS` |
| IPv6 body | `chkDHCPv6`, `chkIPv6Address`, `chkIPv6Gateway`, `chkIPv6DNS` |
| Proxy body | `Enable HTTP Proxy`, `HTTP Proxy Server`, `HTTP Proxy Port`. Tab caption bytes render as `MAC Address && HTTP Proxy` |
| Apply | `vApplyPreset` / `cmdApplyPreset`. Help: preset overrides the MAC and IP flags |
| Association | `\shell\open\command`, `\DefaultIcon`, command tail `" -o %1` |

DZMAC's own preset files use a four-byte header that stores the selected index. The native TMAC envelope uses a three-byte header followed by a format byte at the start of each record. The fork distinguishes the native layout and preserves it when the record contents have not changed. See finding `06` for populated IPv4 and legacy fixture evidence.

**Offline sample (checkpoint 04):** Shipped `Default.tpf` (327 B, archived at `captures/samples/Default.tpf`) begins `01 03 00 01` then UTF-16LE `Random MAC Address` and mode byte `0x01` — consistent with DZMAC parser. Bytes after the IPv4 subset for proxy/IPv6 inclusion remain unverified.

`tmacv6.set` is a separate settings file (`AutomaticUpdatesEnabled` is a symbol next to `LoadSettings` / `SaveSettings`), not a preset.

## Update and OUI URLs

| URL or token | Offset | Use |
|---|---|---|
| `http://standards-oui.ieee.org/oui/oui.txt` | UTF-16 `0x158f8`. ASCII symbol `HttpOUIFileURL` | Live OUI download. Help also mentions the older `http://standards.ieee.org/develop/regauth/oui/oui.txt` |
| `oui.db` | `0x166f0` | Local vendor DB. `NICVendor.LoadDB` / `SaveDB` / `ParseOUI`. `Database file version not supported.` |
| ` (http://tmac.technitium.com)` | `0x1c234` | User-Agent suffix. Full UA product token is not a separate literal |
| `If-Modified-Since`, `Last-Modified` | `0x1c274`, `0x1c320` | Conditional OUI GET. Date picture `ddd, dd mmm yyyy HH:nn:ss` |
| `Content-Type` / `text/plain` | `0x1c2e4` / `0x1c304` | OUI body check. `Invalid content type:` |
| `http://go.technitium.com/fwlink/?id=11` | `0x1eae8` | Update check. Class `AutomaticUpdates` |
| `application/octet-stream` | `0x1eb3c` | Update body type |
| `Update protocol version not supported.` | installer UTF-16 and pe_5 update cluster | Response schema gate |
| `http://blog.technitium.com/2011/05/tmac-issue-with-wireless-network.html` | `0x1d5d0` | Wi-Fi `0x02` workaround |
| `http://www.technitium.com`, `http://blog.technitium.com` | `0x1911c`, `0x190e0` | Menu links |
| `https://technitium.com/tmac` | installer metadata only | Not in pe_5 |

WinHTTP: the only tokens are `C:\WINDOWS\system32\WINHTTP.dll` and `WinHttp` (file `0x16264` / `0x16270`). There is no `WinHttpOpen`, `WinHttpConnect`, `WinHttpSendRequest`, `WinHttpReceiveResponse`, or `InternetOpen`. Kernel32 declares next to this (`GetWindowsDirectoryW`, `GetTempPathW`) use explicit export names with length prefixes. WinHTTP does not. Download behavior is inferred from `OnlineUpdateDBAsync`, `CheckForUpdates`, and the header strings above, not from a listed WinHTTP export.

OUI “already current” text (`No Vendor List (OUI) Update Necessary`) matches the `If-Modified-Since` pair. Update UX strings: `Current Version`, `New Version`, `Download URL`, `Download Size`, `Do you wish to download and install the update now?`. Menu bits: `mnuCheckUpdates`, `mnuAutoUpdatesEnabled`.

## Gaps versus the DZMAC README

README “Narrower feature scope” table, checked against pe_5:

| README row | TMAC evidence | Still absent in DZMAC code |
|---|---|---|
| DHCPv6 | `-h6/-rl6/-rn6`, dhcpcsvc6, `ipconfig /release6\|/renew6` | Yes. CLI returns unsupported |
| Proxy management | `-pxy`, `ProxyEnable`/`ProxyServer`, preset `chkIncludeProxy` | Yes |
| Auto-updater | `fwlink/?id=11`, `AutomaticUpdates` | Yes. OUI download exists; app self-update does not |
| System tray mode | `SysTray`, `frmTray`, `mnuTray`, `SystemTrayIcon`, `&Hide Window`, `&Show Window` | Fork has a visible icon, show/hide commands and a saved visibility preference. |
| Tray animation | `mnuTrayAnimation`, `Animation`, `SystemTrayIconAnimation` | Fork has optional receive and send activity indicators. TMAC timing is unverified. |

README does not mention these extra TMAC surfaces. DZMAC code also lacks them:

| Surface | TMAC | DZMAC |
|---|---|---|
| Non-persistent MAC (`-nm/-nr/-nr02` revert on disable) | Help text + `chkPersistentMAC` | Same code path as persistent `-m/-r/-r02` |
| IPv6 static address / gateway / DNS | `-i6/-g6/-d6`, NSI + unicast/forward2 | CLI rejected. Preset editor IPv6 page is a placeholder |
| CLI preset apply | `-f`, `-p`, `Default.tpf` | GUI `.tpf` only. Those flags are unsupported |
| Live traffic chart | `GetIfEntry` + `NetworkTrafficChartRows` | Managed sampling timer and receive/send graph |
| `oui.db` + conditional GET | `If-Modified-Since`, `text/plain`, local DB version | HTTPS GET of `oui.txt` (default `https://standards-oui.ieee.org/oui/oui.txt`), no `oui.db` |
| Legacy `.cpf` | Import filter + `ObsoletePresetFormats` | `.tpf` only |
| Persistent IPv4 routes | `PersistentRoutes`, `CreateIpForwardEntry` | No `PersistentRoutes` string |
| Bridge MAC refusal | `ms_bridgemp` message | No bridge special case |
| Silent `-s` | Help: suppress error popups | Flag ignored; comment says “statistics” |
| Settings file | `tmacv6.set` | .NET `Settings.settings` (`ShowSpeedInKBytesPerSec` and similar) |
| DDE open | `RecvDDE`/`SendDDE`, `-o %1` | Startup path argument only |
| Multi-DNS priority | Move Up / Move Down on IPv4 and IPv6 DNS lists | Preset model keeps a single primary IPv4 DNS |
| Installer | `/default` `/desktop` `/startmenu` `/programmenu` `/allusers` `/path` | Portable exe (README) |

Shared, not gaps: `NetworkAddress` + `OriginalNetworkAddress`, `-ro`, `-re/-di/-en`, IPv4 `-i/-g/-d/-h/-rl/-rn`, vendor-random MAC, `0x02` first octet, `.tpf` GUI, file association, text report, delete-adapter registry wipe, show-speed-in-KB/s, admin requirement.

## What this pass did not prove

- Exact `.tpf` / `.cpf` / `tmacv6.set` / `oui.db` byte layouts.
- Which NSI index (7, 10, 16) is which MIB.
- Whether `SetupDiChangeState` uses `DIF_PROPERTYCHANGE` or a disable/enable pair. Only the two API names are present.
- WinHTTP coclass vs a one-token declare. Export names are absent.
- That the update response is fetched, parsed, and executed. URLs, content type, and UX strings are present. No update handler was executed.
- That `-s` is implemented. It is documented in `CLIHelp.txt`’s packaged text only.
