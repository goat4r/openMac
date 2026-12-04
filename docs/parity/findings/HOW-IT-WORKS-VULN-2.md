# HOW-IT-WORKS — TMAC MAC spoof (VULN-2)

## Mechanism

Technitium MAC Address Changer does **not** need a custom kernel driver. It uses the long-standing Windows NIC property:

```
HKLM\SYSTEM\CurrentControlSet\Control\Class\<network-class>\<NNNN>\NetworkAddress
```

Value = spoofed MAC (hex). Original stored as `OriginalNetworkAddress` for restore.

Then it cycles the adapter via SetupAPI:

`SetupDiGetClassDevsA` → enum → `SetupDiSetClassInstallParamsA` → **`SetupDiChangeState`**

so NDIS re-reads `NetworkAddress`.

## CLI

```
tmac -n "Ethernet" -m 00:11:22:33:44:55
tmac -n "Wi-Fi" -r02
```

Requires elevated admin token.

## Attacker can do

Do run elevated CLI/GUI change → causes registry NetworkAddress write + NIC restart → enables host L2 identity spoof on that interface.

## Also confirmed in pe_5 (2026-11-29)

Static pass on `pe_5_off4612926.exe`. Detail and offsets: `findings/01-tmac-feature-inventory.md`.

- **Apply path.** `setupapi.dll` declares are only `SetupDiGetClassDevsA`, `SetupDiEnumDeviceInfo`, `SetupDiGetDeviceRegistryPropertyA`, `SetupDiDestroyDeviceInfoList`, `SetupDiSetClassInstallParamsA`, `SetupDiChangeState`. No `SetupDiCallClassInstaller`, no `DeviceIoControl`. Registry writes use `RegSetValueExA` on `SYSTEM\CurrentControlSet\Control\Class\` value `NetworkAddress`, with `OriginalNetworkAddress` kept for `-ro` / restore. `IsUserAnAdmin` is the gate. `ms_bridgemp` is refused; the bridge message says Windows keeps the first member MAC with octet `0x02`.
- **IPv4.** `Services\Tcpip\Parameters\Interfaces\` (`IPAddress`, `SubnetMask`, `DefaultGateway`, `DefaultGatewayMetric`, `NameServer`, `EnableDHCP`) plus `Parameters\PersistentRoutes` (`0.0.0.0,0.0.0.0,`). DHCPv4 release/renew is `IpReleaseAddress` / `IpRenewAddress`.
- **IPv6.** `services\TCPIP6\Parameters\Interfaces\` (`NameServer`, `Dhcpv6NameServer`) and NSI `{eb004a01-9b1a-11d4-9123-0050047759bc}` indexes `\7`, `\10`, `\16` (`\16` is next to `GetIPv6InfoFromRegistry`). Address/route APIs are the Vista unicast/forward2 set, with a `GetIPv6InfoFromAPIWinXP` fallback. DHCPv6 uses `dhcpcsvc6` (`Dhcpv6RequestPrefix` / `RenewPrefix` / `ReleasePrefix` / `RequestParams`) and also `ipconfig /release6` and `ipconfig /renew6` through `CreateProcessW`.
- **IE proxy.** `Software\Microsoft\Windows\CurrentVersion\Internet Settings` values `ProxyEnable` and `ProxyServer` (`IEProxy.SetProxySettings`). No `ProxyOverride`. CLI form is `-pxy ipv4:port`; bare `-pxy` is the documented disable.
- **OUI / update.** WinHTTP shows up as `WINHTTP.dll` + the token `WinHttp` only (no `WinHttpOpen` / `WinHttpSendRequest`). OUI GET is `http://standards-oui.ieee.org/oui/oui.txt` into `oui.db`, with `If-Modified-Since` / `Last-Modified` and `Content-Type: text/plain`. User-Agent suffix literal is ` (http://tmac.technitium.com)`. Update check URL is `http://go.technitium.com/fwlink/?id=11` with `application/octet-stream` and an explicit “update protocol version” check. Fetch and install were not executed.
