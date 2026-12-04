# TMAC 6.0.7 text report

The installed TMAC executable has SHA-256 `6c3d76c9a4d1652ce25ae8c2ba1907167cfaa0054b8e1325f370c52eafa74c97`. The addresses below are x86 virtual addresses in that executable unless stated otherwise.

| Behavior | Reference evidence |
|---|---|
| Save dialog | VA `0x448BC5` through `0x448BD4` supplies the default extension `txt`, the single `Text File (*.txt)\|*.txt` filter and the title `Save Text Report As`. |
| Headings | The native code supplies the lengths 51, 11 and 13 for the three equals-sign underlines at `0x448EA3`, `0x448F87` and `0x449247`. The date mask at `0x417E08` uses weekday and month names, a two-digit day, and two spaces before the time. |
| Field labels | Each call to the helper at `0x45CD90` supplies a width of 40 and a period. The value begins immediately after the last period. Each field ends in CRLF. |
| Address families | Both TCP binding flags appear for every adapter. The tests at `0x459579` and `0x459B51` skip each disabled family's DHCP, address, gateway and DNS fields. The binding lookup uses the TCP/IP v4 and v6 services' Linkage Bind lists at `0x4553AC` and `0x455414`. |
| Displayed values | IPv4 addresses use a parenthesized subnet mask. IPv6 addresses use a slash and prefix length. Both gateway fields use a parenthesized metric. Repeated DNS servers receive one field each. IPv4 uses `MIB_IPFORWARDROW.dwForwardMetric1` at `0x4545FC`; IPv6 uses `MIB_IPFORWARD_ROW2.Metric` at `0x46E417`. For IPv6 the native loop includes each distinct nonzero next hop on the selected interface, including next hops from routes with a nonzero destination prefix. |
| DHCPv6 | The NSI interface record lookup at `0x44FB8D`–`0x44FC60` uses the little-endian interface LUID as its value name and a 368-byte buffer. After a successful read it tests byte 10 for equality to 1. A missing or oversized record yields False. This describes what TMAC displays on this Windows version. |
| Link status | The native formatter at `0x4572FC`–`0x45738E` takes the administrative and operational states independently. It can print Testing, Unreachable, Disconnected, Connecting, Connected and Unknown as well as the common Up, Down, Operational and Non Operational values. |
| File and viewer | TMAC opens the file for output at `0x449413`, writes via VB6 Print at `0x44942C`, closes it, then invokes the shell open verb at `0x4494AF`. The Print descriptor at `0x417E80` adds a final CRLF. The runtime converts text through the Windows ANSI code page without a BOM. |

OpenMAC preserves its own name and version in the heading. Its Release tests cover the field order, date, dot leaders, multiple addresses and DNS servers, disabled-family omission, legacy DHCPv6 record boundaries and file bytes. The viewer opens saved .txt files with the registered text handler.

On December 1 a read-only x86 and x64 Windows comparison invoked the actual adapter factory, report conversion, formatter and file writer against the installed vendor database. The initial two runs produced byte-identical 3,910-byte files at a fixed timestamp. Independent Windows queries confirmed the protocol bindings and route metrics. These runs exposed a fourth adapter in the original window missing from the .NET Framework enumeration.

The December 2 integrated Release included the kernel-debugger connection using its Windows PnP identity and native interface row. Each architecture passed 219 checks, exported four adapters and matched all eight protocol binding flags. The two files differed only in a connection's link speed, which changed between samples. The non-present connection had a blank hardware address. Its grid checkbox and configuration actions respected the non-present state.

TMAC calls its bit-rate formatter at `0x4453E3` and `0x44C4C8` before populating subitem 4 of the adapter list. The byte-rate formatter only supplies the traffic readouts. OpenMAC now keeps link speed in bits per second when the traffic-unit preference changes. The final build passed 223 independent checks per architecture. At a fixed report time, the two four-adapter exports were identical across all 4,618 bytes.

Two disposable Wine 11.0 runs of the unmodified original reached TMAC's VB6 error 430 before it displayed the File menu. The second run disabled the update and association checks and supplied the authentic 21,362-record vendor cache. No original report was exported from this environment. The log shows an unsupported WinHTTP COM interface query immediately before the exception. A direct comparison of two reports from equivalent Windows inputs remains outstanding.
