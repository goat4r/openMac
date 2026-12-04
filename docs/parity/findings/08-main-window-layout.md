# TMAC v6.0.7 main-window reference

The vendor's screenshot measures 621 × 492 pixels, including the window frame. It shows five adapter columns in order: Network Connections, Changed, MAC Address, Link Status, and Speed. A row checkbox sits in the first column. The Information page places connection fields at left, the original and active MAC groups at right, then the address controls and a two-series traffic plot below. [Vendor screenshot](https://technitium.com/tmac/ScreenShot1.png)

The reference executable has SHA-256 6c3d76c9a4d1652ce25ae8c2ba1907167cfaa0054b8e1325f370c52eafa74c97. Its PE icon group 1 contains five images. OpenMAC embeds that icon group and retains its OpenMAC window title.

The OpenMAC Release client measures 608 × 455 at 96 DPI. A WinForms check with synthetic display data verified five-column order, bound row text, inline checkboxes, the compact Information layout, and clear access to the bottom controls. All three tabs were rendered at the new size. On the test host the adapter list follows the active Windows theme to keep row text legible. The client uses a light palette on the surrounding panels and preserves high-contrast mode.

The vendor screenshot covers the Information tab. Exact colors, window chrome and control behavior across the remaining original dialogs and tabs have not been verified in a running TMAC session.

## IP Address controls

The installed TMAC help identifies separate context menus on the address, gateway and DNS lists for IPv4 and IPv6. It also documents opening the editor by typing into a list, deleting the selected entry with Delete, changing DNS priority with Move Up or Move Down, and controlling DHCPv6 from the Action menu. [TMAC help](https://technitium.com/tmac/help.html)

OpenMAC's Release check verified all six context menus, DHCPv6 mode commands, the IPv4 mask and IPv6 prefix entry forms, and adapter-scoped change plans. OpenMAC restricts address and gateway removal to manual entries. DNS changes save manual settings for the selected address family. The Windows check prepared plans from live adapter readouts without executing them.

The compact menu strip and 95-pixel adapter grid position the tabs closer to the vendor reference at 96 DPI. The latest Release render confirms legible adapter text and visible controls on all three tabs. The adapter grid follows Windows colors. The original screenshot uses a light grid and different title bar chrome.
