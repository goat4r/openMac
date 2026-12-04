# TMAC preset file formats

The v6.0.7 payload used for static analysis is `bin/payload/pe_5_off4612926.exe`, SHA-256 `6c3d76c9a4d1652ce25ae8c2ba1907167cfaa0054b8e1325f370c52eafa74c97`. All binary addresses below are virtual addresses at the preferred image base. The VB header leads to a table of 63 objects and a native x86 code range. The object table identifies `Preset`, `MemoryStream`, `PresetSupport`, and `ObsoletePresetFormats`. [VB6 structure reference](https://sandsprite.com/vb-reversing/files/Alex_Ionescu_vb_structures.pdf)

## Native v6 `.tpf`

The file starts with a one-byte format version and a little-endian signed 16-bit record count. The v6 reader calls the byte and integer readers at `0x4A2AE9` and `0x4A2B2A`, then calls the record reader once per declared record. `Preset.ReadFrom` at `0x498C90` tests the record version before reading its name. Native version 1 files have no persisted selection index.

| Record order | Wire layout |
|---|---|
| Record header | One-byte version, preset name, one-byte mode, custom address string |
| IPv4 | Two one-byte flags, then count-prefixed lists of address/mask string pairs, gateway string and 32-bit metric pairs, and DNS strings |
| IPv6 | Two one-byte flags, then count-prefixed address and gateway lists. The address entries pair a 16-byte IPv6 value with a 32-bit prefix length. The gateway entries pair a 16-byte next hop with a 32-bit metric. The remaining count-prefixed list contains DNS strings. |
| Proxy | Two one-byte flags, server string, and a little-endian 32-bit port |

Strings carry a little-endian 32-bit byte length and UTF-16LE data. Each list count is a little-endian signed 16-bit value. The stock file uses `-1` for absent lists. All three records in the 327-byte `captures/samples/Default.tpf` start at `0x03`, `0x4B`, and `0x97`. The record walk reaches EOF at `0x147`. That fixture confirms the full envelope, populated IPv4 sections, and empty IPv6 and proxy sections. Populated IPv6 and proxy sections have static read evidence, including both 16-byte reads at `0x4995A3` and `0x499808`.

The former DZMAC interpretation treated offset `0x03` as a selection index and could change the record version. The fork identifies the native layout before parsing and retains the original byte ranges for each validated record.

A .NET check saved scratch copies of the stock sample and compared them with independently constructed expected byte sequences. Changing the selection preserved all 327 bytes. A rename changed only the target name length and UTF-16LE string. A subsequent deletion removed exactly the chosen record and updated the two-byte count while keeping the other records intact. A DNS edit changed only the DNS string and its length, and a DHCP change replaced only the IPv4 block. Both changes reloaded using the native format. The original sample stayed byte-identical. See `captures/samples/default-tpf-source-report.json`.

The native writer supports an absent IPv4 section, DHCP with optional DNS, or one static address with optional gateway and DNS. It preserves untouched native collections, including multi-entry lists and explicit zero-count lists. Changing an IPv4 section outside the editor's model triggers the existing conversion warning. The checks covered the wire format and the fork reader. Opening the edited files in TMAC and applying them to a live adapter remain unverified.

The native IPv6 object method tables at `0x414C04` and `0x414C90` identify the address and prefix pair as `IPAddressBytes` and `OnLinkPrefixLength`, and the gateway pair as `NextHopBytes` and `Metric`. The preview reads those groups, the stored DHCP flag, DNS strings and the proxy flags, server and port directly from the validated record bytes. It also exposes IPv4 lists that the single-entry editor cannot represent. An isolated WinForms check loaded the Release executable and verified the displayed values, omitted empty groups and byte-identical output after viewing. The populated file used synthetic data appended to a copy of the factory layout. Comparison with an authentic populated TMAC export remains open.

### OpenMAC native file editor

On 2026-11-30 the Release build passed an isolated WinForms check against a populated synthetic native file. The check opened the editor, verified a save without edits, then added an IPv4 address, a second IPv4 DNS entry, and an IPv6 address, and changed the IPv6 DNS and proxy port. Reopening the edited file recovered every changed field. A second save matched the edited file byte for byte.

Serializer tests cover byte preservation of untouched sections and records, selection export, and merging native presets from different files. The original TMAC application export and live network behavior remain unverified.

## Legacy `.cpf`

Technitium documented that v6.0.2 introduced import of older `.cpf` presets. The v6.0.7 importer dispatches `.cpf` to `0x4AB5D0`, which invokes the VB6 file reader at `0x4AC3B0`. The reader gets a four-byte header, isolates the low 24 bits for the count and selects legacy record layouts 0 and 1. The archived v5 Release 3 writer at `0x45849F` sets the version-1 bit above the count and writes the header before the records. [Technitium v6.0.2 release notes](https://blog.technitium.com/2012/01/technitium-mac-address-changer-v602.html)

| Field | Observed legacy wire layout |
|---|---|
| File header | Four-byte little-endian value. The high byte is the format version and the lower three bytes are the record count. |
| Common record fields | Name as a length-prefixed byte string, one-byte flags, and a length-prefixed custom address string |
| IPv4 arrays | Five VB6 dynamic string arrays, in order of address, subnet mask, gateway, metric as text, and DNS server |
| Version 1 fields | Length-prefixed proxy server string followed by a four-byte little-endian port |

String lengths are unsigned little-endian 16-bit byte counts. Each observed array uses a little-endian 16-bit rank of one, a 32-bit element count and a 32-bit lower bound. Records are packed end to end. The v6 migration path for version 0 copies the common fields and starts with empty proxy fields. A factory version-0 example is still needed to verify that version on disk. [Microsoft Get statement reference](https://learn.microsoft.com/en-us/office/vba/language/reference/user-interface-help/get-statement)

### Factory fixture and verification

The archived v5 Release 3 ZIP matches the independently published SHA-256 `2454ccdb61f0dd01c567fe36882fc1da1282ade4c6ba4edaa59b141147842b62`. Its sole installer member contains a `presets.cpf` catalog entry at file offset `0x31E15E`. The entry points to 506 bytes starting at zero-based offset `0x15E646`. The name and length match the packed catalog. The archive was inspected as data. [Mirror archive listing and digest](https://technitium-mac-address-changer.softonic.com/)

The extracted `captures/samples/presets-v5r3.cpf` has SHA-256 `5f84597f3b6b29e03a3ad3b1a62d6710189dd871a4650bbf52f412a99284c558`. The read-only parser `captures/analyze_legacy_cpf.py` consumed all 506 bytes and recovered four version-1 records beginning at `0x04`, `0x6C`, `0xC9`, and `0x153`. The last contains the only nonempty proxy server field. Results are in `captures/samples/presets-v5r3-report.json`.

The fork now exposes the same fields in a read-only preview under **File → Open Preset**. An isolated WinForms check loaded the reader and dialog from the Release executable, selected each factory preset, verified the final record's proxy port, and compared the fixture before and after the preview. The fixture stayed byte-identical. The version-0 reader has a synthetic regression test based on the inferred layout. Adding legacy records to the editable preset list and authentic version-0 verification remain open.

### TMAC v6 import interpretation

The raw arrays alone do not show which settings the v6 converter would use. Its legacy import routine reads the flags before selecting the IPv4 groups and proxy state. The preview now displays that interpretation alongside the original fields.

| Decision | Evidence in the v6 converter |
|---|---|
| DHCP takes precedence in the IPv4 section | The test at `0x4AB7CE` selects DHCP and advances to the proxy decision, bypassing the three manual group checks. |
| Addresses and subnet masks are a group | The branch at `0x4AB856` reads the arrays at legacy record offsets `0x0C` and `0x10`. |
| Gateways and metrics are a group | The branch at `0x4ABBA4` reads the arrays at `0x14` and `0x18`. |
| DNS has its own group gate | The branch at `0x4ABEAE` reads the DNS array at `0x1C`. |
| Proxy can be unchanged, disabled or enabled | The flag test at `0x4AB818` controls whether TMAC imports proxy settings. If selected, the empty-string comparison at `0x4AC12D` determines the stored enable state. |

The Release preview was checked against the four factory version-1 records. The two sample network presets show addresses, gateways and DNS. The DHCP record shows DHCP. The proxy summary covers disabled, unchanged and enabled states. All 109 unit tests passed with one worker.

Archived publisher pages led to distributor listings for TMAC v4.5, v4.7 and the original v5. The archived binary URLs returned 404 and the old live distributor endpoints closed the connection. This search recovered listings but no authentic version-0 preset. [Archived publisher page](https://web.archive.org/web/20070323044634id_/http://www.technitium.com:80/tmac/index.html) · [Archived v5 distributor listing](https://web.archive.org/web/20090115010701/http://www.download.com:80/3001-2085_4-10554920.html)

### OpenMAC editable legacy network import

The OpenMAC Release build converted all four v5 Release 3 factory presets into native TPF records. The check recovered the removal preset's explicit zero address and mask, the DHCP preset's dynamic mode, the static profile's gateway, and the proxy profile's host and port. OpenMAC reopened a mixed seven-record file containing those four profiles and its three default presets. The legacy source bytes matched their initial checksum.

The conversion brings over selected IPv4 and HTTP proxy fields and uses the original-address MAC mode. Empty selected lists remain explicit. Validation reports the affected preset if a legacy address list and its masks cannot be paired.


### Unified preset editor follow-up

The original help describes a single New/Edit dialog and Delete-key support for selected presets. The compiled form stores the Include MAC Address checkbox and the Internet Explorer HTTP Proxy group. OpenMAC now uses one editor for the MAC and proxy tab and the two IP tabs. The preset list accepts multi-selection for deletion and opens the editor on double-click.

### Opening a preset in a running window

The native association command contains the `-o` switch near `0x41FEEE`. The binary names the hidden DDE form and its `SendDDE` and `RecvDDE` controls. At `0x4A9EC1` the sender passes the `RecvDDE` string to the link control. The receive-side event at `0x4A9FD0` forwards the received path to `0x4A63C0`.

OpenMAC’s shell command uses `-o` with a quoted preset path. Its existing GUI receives the request through `WM_COPYDATA`, using Windows’ normal message privilege boundary. A cross-process check from the Release assembly opened the factory file under a Unicode filename and verified that the request waited while the window was disabled. It then restored from the tray, selected Presets, and loaded the file without changing it. A second bare launch restored the same window and kept the file open. The check did not change the live Windows association. [Microsoft documentation for WM_COPYDATA](https://learn.microsoft.com/en-us/windows/win32/dataxchg/wm-copydata)

The Release WinForms check used the normal New and Edit buttons. It authored a file containing two IPv4 addresses, two IPv4 DNS entries, IPv6 addresses and a proxy, then reopened it. The three TMAC factory records remained byte-identical. Re-saving the new preset without edits produced the same file bytes.

OpenMAC stores the excluded MAC selection as mode 0 and routes its Apply command through the network settings implementation after confirmation. The original ReadFrom method copies the mode byte directly, and the original dialog includes a MAC checkbox. An original application round-trip of the newly authored mode 0 fixture and live network application remain unverified. [TMAC help](https://technitium.com/tmac/help.html)


### Preset list controls follow-up

The installed frmCreatePreset metadata identifies Include Internet Protocol, DHCP, and separate address, gateway, and DNS selection checkboxes for both IP versions. It also identifies the two proxy checkboxes. The compiled IPv4Panel menu at file offsets 0x22430 through 0x22642 supplies the Add, Remove, Copy, Move Up, and Move Down captions. OpenMAC uses those group controls and menu captions.

WinForms verification used the normal New and Edit entry points. It added and removed addresses, moved a DNS server up, toggled DHCP, and verified the saved ordering. A new record with an absent IPv4 gateway list and an explicitly empty IPv6 gateway list retained both representations when reopened. The original factory records and the unchanged re-save matched byte-for-byte.
