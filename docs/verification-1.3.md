# OpenMAC 1.3.0 verification

December 26, 2026 · Windows 10 Enterprise evaluation VM · .NET Framework 4.8.1

**Unsigned release.** Each section describes the build tested on that date. Use the checksums on the GitHub release for downloads. Earlier local builds have different hashes.

## December 26 release checks

- All 590 tests passed on the build PC and in the Windows 10 VM with High Contrast Black enabled. Both runs had zero skips. The dialog test checks for identical foreground and background colors on standard text and list controls under both application theme preferences. The layout tests now include 175% alongside 100%, 125%, 150% and 200%. These checks do not cover every pixel, mixed-DPI monitors or physical displays.
- The VM rebooted with a factory rule and a sign-in schedule enabled for the spare adapter. While paused until restart, Run now returned a paused result with zero changes. After restart the agent ran with both entries enabled, cleared the pause and skipped the schedule because the rule had priority. Both connections were up.
- Removing the earlier installer under SYSTEM left the signed-in user's startup command behind. The updated installer cleared the matching command and all seven personal links. A second removal preserved a command for a portable copy. This covers currently loaded profiles. Unloaded profiles are left alone.
- WiX reports ICE61 because the package deliberately supports replacing another build with the same three-part version. The upgrade and removal checks exercise that path. The warning remains visible. Avoid deploying an older package with the same version.

## December 26 external disable and enable

Based on `89d297e` with local changes. The Release build produced no compiler warnings. One WinForms exception test exceeded its 10-second child process limit during the first run. After guest shutdown, all 588 tests passed with no skips or changes to the timeout. The guest disk check found no errors.

The normal packaging build recompiled the desktop executable with a different hash. For this preview, a local copy of the packaging script staged the already tested application files instead. The desktop executable in the portable ZIP matches the one run in the guest (SHA-256 `3B310D477188FA860CF071FDD84953949D21EBF8F43DBA98F51A9CA024593C19`). The CLI, x86 helper and vendor database also matched the test build. Both package digests matched the checksum file and manifests. WinGet validation passed. WiX reported its existing ICE61 same-version replacement warning.

The installer (SHA-256 `7971A7C5B15829D04C00A1B4D915E595E86435ED8649F0DD6B78D48C4D265874`) upgraded the earlier preview in the guest with exit code 0. The installed desktop, CLI, x86 helper, vendor database and both help files matched the portable package. All 92 installed console checks passed, including expected errors for invalid inputs. Preset rename and read-back also passed.

The desktop now compares both the adapter ID and Windows' disabled flag when a device change arrives. A re-enabled adapter gets another refresh after link negotiation. A disconnected cable alone does not count as a disabled device.

The test used a disposable Windows 10 guest with separate management and test adapters. With the same OpenMAC window open, Windows disabled and then enabled Ethernet 4 twice. The row became unchecked, displayed “Down, Non Operational” and showed 0 bps. After re-enabling, the row became checked and displayed “Up, Operational” and 1 Gbps. No F5 or relaunch was needed between transitions. Ethernet 5 remained selected and up. OpenMAC responded after both cycles.

The new regression test checks a disabled adapter, an unchanged second adapter, changes in enumeration order, re-enabling and physical removal. The live test used emulated Ethernet. Other device drivers and administrative changes that do not disable the Windows device still need separate checks.

## December 22 open window and the `02` tip

Code of commit `9515447`, setup SHA-256 `5038B5B5B6D2F163…`. The window checks used a virtual USB network adapter in the Windows 10 VM.

| Check | Result |
|---|---|
| Automated suite | All 587 tests passed on the build machine. No compiler warnings. |
| Installed build | Setup exit 0 and all 92 console checks passed in the VM. Checksums and WinGet manifest validation succeeded. |
| Plugged in with the window open | The adapter appeared by itself with its address, link and speed. It did so again after being pulled out and put back. |
| Unplugged with the window open | The adapter left the list by itself. An address filled in for it was cleared, so it could not be applied to the adapter selected next. |
| Dialog open | The list stayed as it was while the About window was open and caught up after it closed. |
| Disabled adapter | Disabled outside OpenMAC and refreshed with F5, it showed "Down, Non Operational". It left the list when unplugged. |
| `02` tip | The first refused address still suggested `02`. After the adapter had ignored a `02` address too, the message said another one is unlikely to work. All three attempts exited 4. |
| Safety | No crash was logged. The VM shut down normally. The host's network settings were not changed. |

### Defects found and fixed

- The open window kept listing an unplugged adapter as up until it was refreshed.
- The `02` tip was repeated for an adapter that had already ignored such an address.
- The agent's failure notice suggested `02` whenever the message contained those digits, for example in the address itself. This is covered by a unit test only.

### Known on December 22

- Disabling or enabling an adapter outside OpenMAC required a manual refresh. See the December 26 fix above.

## December 22 real Wi-Fi, Mobile Hotspot and USB unplugging

Code of commit `ffc2981`, setup SHA-256 `98990159BBBF80AC…`. The Wi-Fi and hotspot checks ran on the Windows 11 build PC with an Intel Wi-Fi 7 BE201. The USB checks used a virtual USB network adapter in the Windows 10 VM.

| Check | Result |
|---|---|
| Automated suite | All 583 tests passed on the build machine. No compiler warnings. |
| Installed build | Setup exit 0 and all 92 console checks passed in the VM. Checksums and WinGet manifest validation succeeded. |
| Real Wi-Fi address change | The Intel driver ignored both a `02` address and one with Intel's own prefix. OpenMAC reported `hw_locked` (exit 4), removed the override and kept the factory address. `restore` exited 0. |
| Wi-Fi reconnection | The network is set to connect manually. It reconnected within seconds of every restart, and the test's own fallback was never needed. With the earlier build the fallback had to step in three times. |
| Mobile Hotspot | Status was correct with the hotspot on and off. This driver runs the hotspot on its own adapter, not on a Windows virtual one, so `hotspot sync` explained that and exited 1. `unsync` had nothing to undo. |
| No cable | With the VM's cable out, a change and a restore each took 1 second. The earlier build timed out after 14 seconds and left the address unchanged. |
| USB unplugged while the app is open | The window kept responding and commands on the missing adapter exited 3. Cleanup refused the adapter while connected, then listed and removed its records once it was out. It set itself up again when plugged back in. |
| USB unplugged during a change | Pulled at four points: while disabled, just after the restart, while checking and during the undo. Each time OpenMAC exited 3 and said the adapter was disconnected. It left no override and no disabled flag, and the adapter worked after plugging back in. |
| USB address change | Windows' own RNDIS driver read the address before passing on the new one and never asked again, so the change had no effect. OpenMAC reported exit 4. This was seen with the virtual device only. |
| Safety | The PC's Wi-Fi ended on its factory address with no override. The first live run deleted the adapter's existing `OriginalNetworkAddress` value; the second wrote it back. |

### Defects found and fixed

- An enabled adapter with no cable or Wi-Fi network counted as disabled, so a change timed out and was reverted.
- After an adapter restart, Windows did not rejoin a Wi-Fi network set to connect manually. OpenMAC now rejoins it.
- An adapter pulled out during a change came back disabled, and the driver was blamed.
- A refused change restarted the adapter three times. It now does so twice.
- With the hotspot on, `hotspot sync` still advised turning it on.

## December 22 removed adapters, UAC and high contrast

This earlier pass took the items still listed as unverified and tested the ones a virtual machine allows. It found and fixed two defects. Its package had setup SHA-256 `74883B28E9C53EE4…`.

| Check | Result |
|---|---|
| Automated suite | All 578 tests passed on the build machine, and in the VM with high contrast off and on. No compiler warnings. |
| Installed build | Setup exit 0, all 92 console checks passed, no error or warning event at a normal start. |
| Packaging | Both SHA-256 checksums matched the files and the WinGet and Scoop manifests. WinGet manifest validation succeeded. |
| Removed adapter | A PCIe network card was unplugged from the running VM. `omac cleanup` listed it, a dry run kept its records, `--yes` was required, and the real cleanup removed its class, network, TCP/IP and device records. A second run found nothing. After the card was plugged in again, Windows set it up afresh and OpenMAC could change its address. |
| Refusals | Cleanup refused connected (exit 1) and disabled (exit 2) adapters and kept their records. |
| USB records | Three unplugged USB network devices were listed and removed. Their driver had never started in the VM, so this covers the leftover records and not unplugging a working USB adapter. |
| UAC prompt | With the normal prompt on, an unelevated change exited 5 without prompting. `--elevate` declined changed nothing (exit 5) and approved changed the address. Unattended setup exited 1602 when declined and 0 when approved. It needs one approval, and Windows names the prompt "Windows® installer". |
| Start with Windows | After a real restart the prompt appeared at sign-in and the desktop opened once approved. |
| Upgrade | An upgrade from the December 21 build with the agent running passed all 22 checks of `tools/Test-Agent.ps1`. |
| Safety | The host was only read. Nothing was installed, cleaned up or changed on it. |

The upgrade, UAC, sign-in, refusal and USB checks used a build from this pass made before the high contrast fix. The final package repeated the console matrix, the PCIe cleanup and the normal and high contrast starts.

### Defects found and fixed

- `omac cleanup` could never find a removed adapter, because it searched the list of present adapters. It now reads the devices Windows remembers. `omac cleanup` without a name lists them.
- In high contrast the "Why?" link was dark blue on black, the traffic totals kept a white panel, and the IPv4 entry boxes combined Windows' white text with a fixed white background. All three now use the Windows colours. The main window was looked at in the VM; the IPv4 boxes are covered by a contrast test.

## December 21 sign-in, startup and layout checks

The results in this section and below describe earlier builds.

| Check | Result |
|---|---|
| Build | The Release build had no warnings or errors. The separate WiX build reported its existing ICE61 warning because setup allows same-version replacement. |
| Regression suite | All 575 tests passed on the build machine and again in the Windows 10 VM. No failures or skips. |
| Installation | Setup returned 0. The installed desktop and console hashes matched the portable package. All 91 installed console checks passed, including the new startup previews and invalid input. Preset rename and read-back passed too. |
| Packaging | Both SHA-256 checksums matched the assets and manifests. WinGet manifest validation succeeded. |
| Start with Windows | Off by default. Confirming the option registered the current account for sign-in. The entry survived an upgrade. After restarting the guest, the desktop opened with the optional agent still absent. CLI disable and enable worked. Uninstall removed this account's matching entry. |
| Vendor list | The picker loaded all 40,677 assignments in batches. Changing themes after it filled exposed a freeze. Reloading cached entries in batches fixed the freeze. Switching back and forth left the app responsive and the row count unchanged. |
| Speed | Column width uses measured text and adjusts the adjacent columns when needed. The tests include fractional rates, with and without the rules column, at 100%, 125%, 150% and 200% scale. Actual VM links were 1 Gbps. |
| Preset preview | The first full VM suite exposed clipping at 200% on a 1280 × 800 screen. Controls now fit the client area and the table can scroll. The original test and a new size-constrained regression passed. |
| Themes | Both modes were inspected with temporary dark Windows system colors in the VM. The original colors were restored. The schedule editor was opened in the VM. The schedule and Wi-Fi refusal dialogs were also rendered off screen in both modes on the build machine with dark system colors. The refusal used synthetic data. |
| Spare Ethernet | A brand-style address was applied on the isolated spare. Windows reported the new address and the offline database matched its prefix to Intel Corporate. Restore cleared the override and both adapters were up with their original addresses. |

The sign-in, uninstall, schedule and spare-adapter checks used builds from this pass before the last preset layout change. The final package was reinstalled and checked with the full console matrix and both themes. Testing did not install the software on the host or change host networking. The VM account could launch elevated programs. Interactive UAC approval at sign-in remains untested.

### Startup measurements

In the final back-to-back comparison, the median launch time fell from 8.445 seconds to 2.555 seconds, about 70% shorter. Each build was installed and launched four times in the same guest. VM load varies. A separate run of the final build ranged from 2.54 to 3.93 seconds.

| Windows 10 VM | Launch 1 | Launch 2 | Launch 3 | Launch 4 |
|---|---:|---:|---:|---:|
| Earlier build | 9.045 s | 8.069 s | 7.952 s | 8.821 s |
| Final build | 2.560 s | 2.550 s | 2.467 s | 2.659 s |

Timings cover the process launch to the first visible main window with its adapter list. Windows was already running. The picker continues filling in the background. Windows can delay sign-in apps separately. The timing runs do not measure the elapsed time from boot or from sign-in.

The VM shut down normally. The final image check reported no errors.

## December 21 theme gaps and random address style

This closes the gaps listed under "Not themed" and "Known difference" in the next section. Written by gpt-6.3-astra (Codex, xhigh) as four tasks, reviewed and merged locally up to `4ce24a5`, then packaged and installed in the Windows 10 VM on a fresh overlay.

| Check | Result |
|---|---|
| Automated suite | 569 tests passed, no compiler warnings. |
| Installed build | Setup exit 0, all 88 console checks passed, no error or warning event at the final start-up. |
| Dark mode | The main, adapter, IP list and tray menus, message boxes, Keep prompt, IP entry, preset editor, rule editor and Change history with its scroll bar follow the theme. The menu bar keeps its spacing after switching. |
| Ordinary light mode | Menus and message boxes are Windows' own, as before. |
| Random address style | Any vendor and Private address were applied to the spare adapter and read back from Windows. Same vendor drew an address with the adapter's own prefix. The choice survived a restart of the app. Undo and `omac restore` put the original address back. |
| Flaws found in the first VM look | The adapter list flashed white during a change, button captions were cut off, and greyed-out check boxes, drop-down text and links were too dark. Fixed; captions, links and the rule editor were looked at again. The list is covered by a test, because the short busy moment was not caught again on screen. |
| Not looked at | Brand styles applied to an adapter, the Wi-Fi refused window, the schedule editor, dragging a themed scroll bar by hand, screen readers, and the installed app on a PC with dark Windows colours. |
| Safety | Only the spare adapter was changed and it was restored. The VM shut down cleanly. The host's Wi-Fi address was the usual one. |

## December 21 light and dark mode fix

On a PC whose Windows colours are themed black, light mode came out black with unreadable links. Light mode now uses its own light colours in that case. With ordinary Windows colours it is left native, as before. Dark mode now also draws the main menu bar and its menus, the selected rows in dialog lists and the drop-down buttons, and on Windows 10 the title bar changes as soon as the mode is switched.

| Check | Result |
|---|---|
| Automated suite | 534 tests passed. The two new ones cover light mode on dark Windows colours and the menu drawing. |
| Installed build in the VM | Setup exit 0, all 88 console checks passed, no error or warning event at start-up. Light mode looked native. Dark mode was checked on the three tabs, the Options menu and its Notifications submenu. |
| Dark Windows colours | Checked only with off-screen renders on the build PC, not with the installed app. |
| Not themed | Right-click menus, the tray menu, message boxes and scroll bars keep Windows' own colours in both modes. |
| Not looked at | Preset editor, rule and schedule editor, IP entry, Wi-Fi refused and Keep prompt windows. They use the same theme code. |
| Known difference | The menu bar names sit further apart after switching to dark than when the app starts in dark mode. |

## December 20 desktop additions

Code of commit `ed34a5b`, installed from `OpenMAC.Setup.exe` into the Windows 10 VM over the December 18 install. The VM disk was a fresh overlay on an untouched backing image. Only the spare adapter was changed; the management adapter and the host's adapters kept their addresses.

| Check | Result |
|---|---|
| Release build | Zero compiler warnings in the application and the tests. |
| Automated suite | 525 tests passed in about 16 seconds on an interactive desktop, none failed or skipped. A test-assembly hook now turns exceptions on UI threads into test failures instead of a dialog that hangs the run. |
| Installed console | All 88 checks passed on the installed copy. |
| Start-up | The desktop starts in 16 to 27 seconds on a machine whose list contains the kernel-debugger adapter, with no error box and no error event. |
| Main window | The driver verdict ("Usually works"), the Saved… link and the private-address link sit in free space without moving the classic layout. Ctrl+R filled the address boxes without applying anything. The menus list Undo last change (Ctrl+Z), Random MAC Address (Ctrl+R), Restore Original (Ctrl+Shift+R) and Options → Notifications (Off, Errors only, All). |
| Rule column | Adding a rule and a schedule from the console and pressing F5 added the "Rule / next change" column (`ui2test · stable \| every 6 h …`). Removing them and refreshing removed it. |
| Windows and menus | The Change history window opened with its filters, Use this address again and Export CSV. The right-click menu offered all five entries, and the copied `omac set "{GUID}" <address>` line parsed (dry run). The Automation window opened. The Saved addresses dialog opened with two entries, "Use" filled the boxes and closing it raised no error. The preset preview showed the current and new MAC and Cancel changed nothing. |
| Tray | The tooltip listed each adapter with its address. The menu offered Automation, Pause automation, New random address (one entry per changeable adapter, the kernel-debugger entry excluded), Undo last change and Change history. |
| Live changes on the spare adapter | Change Now! (Keep prompt, success box), Undo with Ctrl+Z (confirmation, Keep prompt, "using its original address again"), the tray's New random address (confirmation, Keep prompt) and Restore Original with Ctrl+Shift+R (confirmation, Keep prompt, success box) all worked. History recorded each with its source (`gui` change, `gui` undo, `tray` random, `gui` restore). |
| History window | Use this address again asked for confirmation, showed the Keep prompt and applied the recorded address. Export CSV wrote a UTF-8 file with a byte-order mark, CRLF line endings, ISO 8601 times and correctly quoted fields. |
| Background agent | With Options → Notifications set to All, the agent was installed and a rule gave the spare adapter a fixed address. The SYSTEM agent applied it in 31 seconds, the history recorded a `rule` change, the desktop showed the balloon "Ethernet 4 now uses its ui2note address." and the list refreshed itself. The agent and rule were removed afterwards. |
| Shutdown | The VM powered off on an ACPI request in 12 seconds and the overlay's dirty flag was false. |

### Defects found while verifying

- Closing the Saved addresses window resized its list after the columns were gone. A size handler threw and Windows Forms' modal error box hung the test suite on an interactive desktop (the Codex sandbox has no interactive desktop, so it passed there). Fixed in `905a832` with guards in the same pattern in the history and Automation windows, plus regression tests.
- Starting the desktop app crashed on a computer that has the kernel-debugger adapter, or any adapter disabled in Device Manager: the tray code read `NetworkInterfaceType`, which that pseudo interface does not implement ("The method or operation is not implemented"). Found by installing the build and starting it in the VM. Fixed in `ed34a5b`; adapters are now classified through one safe helper, a failing adapter is skipped with a warning, and a test double that behaves like the real pseudo interface covers the tray, undo, rule column and driver verdict.

### Polish pass (`ff4382b`, `89c13e9`)

Small things the VM pass turned up, each rechecked in the guest with the installed build:

- The tray tooltip lists only adapters that have an address, so the kernel-debugger line is gone (`Ethernet 5 …` and `Ethernet 4 … (rule)`).
- Rewriting `automation.json` from the console while the app is open no longer logs `tray_rules_unavailable`; the app retries the read. The guest log showed no warnings after the rule edits.
- Choosing Use in Saved addresses clears the vendor name left over from a previous random address.
- With a rule or schedule present, the list takes space from Link Status and the Rule column first, so Network Connections stays readable (the first header read "Network Conne…" before). Removing the rule and schedule and refreshing restored the classic widths exactly.
- Tray, tooltip, undo and notification refreshes log a warning and carry on instead of showing an error box.
- New controls have accessible names, the Saved link's tab order is fixed and tray menu mnemonics no longer collide. The wording pass changed two of TMAC's own strings ("Change Now !" and "(.tpf )"); they were restored.
- Final build: 532 tests pass, the installed console passed all 88 checks, the app started in 24 seconds and the guest log had no errors or warnings from that run.

### Installer artwork

The setup wizard's header still carried a mark taken from the TMAC installer (`installer/Artwork/TmacHeaderMark.bmp`, added on December 4). It is removed. `installer/Build-WizardHeader.ps1` now draws every wizard picture at build time from OpenMAC's own application icon: the blue header on the welcome and finish pages, a white banner on the licence, folder, options and progress pages (it replaces WiX's red disc), and the side picture on the repair page. The pictures are stored at 24 bits per pixel because an 8-bit version banded badly on the icon gradient, so the setup grew from 3.15 MB to 3.63 MB.

| Check | Result |
|---|---|
| Package contents | The three pictures stored in the MSI (`OpenMacWizardHeader`, `WixUI_Bmp_Banner`, `WixUI_Bmp_Dialog`) match the files the build produced, byte for byte. `OpenMAC.Setup.exe` and the ZIP match `SHA256SUMS.txt`, and `omac.exe version --json` from the extracted ZIP reports 1.3.0. |
| Wizard in the VM | A fresh overlay showed the new header on the welcome and finish pages and the new banner on the licence, folder, options and progress pages. Running the same setup again showed the repair page with the new side picture. Cancelling closed the wizard without an interrupted page. |
| Install | A first-time install through the wizard (header-only build) and an upgrade over it to the final build both finished. The installed console passed all 88 checks after each. The desktop app then started in 11 seconds with the OpenMAC icon and nothing logged as an error or warning. |
| Safety | No adapter address was changed in the guest, and the host's Wi-Fi address matched the baseline. The VM powered off in 12 seconds with a clean disk. All 532 unit tests pass. |

### Not exercised

- The Wi-Fi retry dialog (the guest has no Wi-Fi) was covered by unit tests only.
- Windows high contrast, real high-DPI displays, real Wi-Fi and USB adapter removal.

## December 18 desktop build

| Check | Result |
|---|---|
| Release build | Zero compiler warnings or errors. WiX emitted ICE61 because setup allows same-version replacement. |
| Automated suite | All 400 tests passed on the build machine and again in the VM. Zero failed or skipped in either run. Includes the updater, elevated output and preset validation regressions. |
| Installed console | All 88 checks passed, plus preset rename and read-back. These include supported commands, rejected inputs, exit codes, reports and dry runs. |
| Setup | Exit 0. The previous preset file retained its hash. The installed desktop, console, x86 helper, two guides and vendor database matched the portable ZIP by SHA-256. |
| Distribution | WinGet validated the manifest. Both package hashes matched SHA256SUMS.txt and the corresponding WinGet and Scoop manifests. Package manager installs were last exercised on December 14. |
| Desktop | The crescent changed the theme. The private-address shortcut confirmed a stable rule on spare Ethernet 3, offered the Agent tab and left the agent uninstalled. The CLI saw the saved rule and the pause set from the dialog. A paused pass reported zero changes. |
| Restart | With the agent installed and paused, a full Windows restart cleared the pause. The agent started again. Both the installed and portable consoles reported the same unpaused state. Both adapters stayed up. |
| Other pause modes | One-hour and indefinite pauses each blocked a pass. Agent removal and explicit resume succeeded. The one-hour expiry boundary was tested with a simulated clock. |
| Shutdown | The VM exited with code 0 after a power-down request. The final disk check found no errors. No host adapter settings were changed. |

The desktop pass also exercised the rule editor, preview, enable switch, six-hour schedule creation, tray pause, manual schedule blocking, agent installation, start, stop and removal, keyboard theme switching and preference persistence. These checks used earlier builds from the same pass. Screenshots with a **3** suffix and logs for build **ui3** represent the final package.

### Fixes verified during the pass

- The pause menu could close too early and a checkbox event could replay. The desktop now keeps the menu alive and avoids repeating the edit.
- Support diagnostics could crash when Windows failed to load hotspot metadata. The app falls back to checking Wi-Fi Direct adapters. Support export and hotspot status passed in the wired VM.
- A Windows boot identifier repeated after a full restart. The new implementation records a token in a volatile machine registry key. Windows discards it on a full restart. Reading status never creates a key. Fast Startup may preserve a session across shutdown, so use **Restart** to end this pause.

The first restart with the fix required relaunching QEMU after a hypervisor exit. The repeat used QEMU's controlled exit on reset and a fresh launch of the same disk. The before and after logs show the Windows boot times, the unchanged on-disk pause marker and the resulting agent status. The final runs used a fresh overlay directly on the base VM after a previous overlay entered Automatic Repair.

### Repeat the restart check

In a disposable Windows VM with no configured rules or schedules, install setup and the optional agent. Run `omac agent pause restart` from an elevated console. Confirm `omac agent status --json` shows a running, paused agent. Restart Windows, sign in and check for a running agent with `paused` set to false. Remove the optional agent after the test.

## Historical checks from December 14

| Check | Result |
|---|---|
| Release build | Desktop, console, x86 file dialog helper and tests built with zero errors. WiX reported ICE61 because the installer permits same-version replacement. |
| Automated suite | 333 passed, 0 failed, 0 skipped. |
| Installed console | 76 cases passed, plus a separate preset rename and read-back. Machine PATH resolved the installed console. |
| WinGet | Manifest validation, removal and reinstall passed. The edited preset collection survived byte for byte. The two apps, x86 helper, guides and vendor database matched the ZIP by SHA-256. |
| Scoop | Installed the cached ZIP, checked the hash, created a shortcut and ran version and vendor status via the shim. Five payload hashes matched. Uninstall removed the shortcut and shim. |
| Package integrity | Both SHA-256 entries matched the files and the corresponding package manifests. The offline database reported 40,677 assignments. |
| Desktop | The console opened a preset file with spaces in its name. The desktop showed the saved DHCP preset and disabled Apply for the IP-only tunnel. Refresh removed the selected tunnel after Windows removed it. |
| Shutdown | QEMU accepted the power-down request and exited with code 0. The disk check found no errors. |

Both package managers used their real clients and unmodified manifests with locally cached files. The VM was isolated. WinGet could not refresh its source and used the cached catalog. Windows SmartScreen could not reach its service and prompted before running the unsigned setup. This run does not establish unattended installation or public download availability.

### Network checks from December 14

- The installed console applied two IPv4 addresses, IPv6 and ordered DNS on the spare adapter. It added and removed individual addresses and a gateway, reordered DNS, sampled traffic and restored DHCP. The VM management connection was separate.
- A delayed simulated link loss during a 12-second observation window produced the expected `rolled_back` result and exit code 1. History recorded successful recovery. After reconnecting, the original address was in use with no override and the spare had its DHCP address again. Both adapters reported 1 Gbps. The test used the spare's factory address throughout.
- A disabled adapter remained discoverable by GUID and in the physical filter. Cleanup refused both the disabled and the active device. Re-enabling restored service. A desktop check during this run reproduced a stale 0 bps display and verified that the refresh fix showed 1 Gbps after link negotiation.
- A native IPv6-in-IPv4 tunnel exposed two bugs. Windows supplied an eight-byte identifier and no ordinary device record. OpenMAC now shows the tunnel as IP only and reads its administrative state from Windows. The installed test checked discovery, regular list numbering, IPv6, traffic, four rejected write previews and removal. The host Tailscale tunnel also appeared as operational and inspection only.
- Host checks were read-only. Windows reported Mobile Hotspot off on the host and unavailable in the Ethernet VM. No host network configuration was changed.
- Simulated updater responses covered verified downloads, conflicting or missing checksums, truncated content, wrong digests, redirects and cancellation.

The prior preview also passed an upgrade from 1.2.5, seed recovery, release lookup, clipboard, history, support export, menu and settings checks. The console matrix covers JSON, exit codes, dry runs, preset field preservation and selected identifiers in the support export.

## Earlier December 18 agent checks

`tools/Test-Agent.ps1` ran as SYSTEM in the Windows 10 VM against two earlier installer builds (A `1782A5BBB957CAAA…`, B `3C4E137F6E5A31B8…`, different product codes). It changed only the spare adapter (Ethernet 2, e1000, factory `52-54-00-AA-BB-CC`). The management adapter kept its address and link throughout. 22 of 22 checks passed:

| Check | Result |
|---|---|
| Install | Setup A installed to `C:\Program Files (x86)\OpenMAC` and did not install the agent |
| Unsafe location | `agent install` from a copy in `C:\TestLab` was refused (exit 1) and created no task |
| Agent install | Both tasks installed, the agent ran. `%ProgramData%\OpenMAC` is owned by SYSTEM and closed to users; `secret.key` is readable by administrators only |
| Stable rule | `4A-64-14-39-C7-FF` applied for the network's DHCP server `52-55-0A-00-03-02` (the lab network has no gateway). It matched an HMAC computed independently from the key. `rule test` agreed |
| No churn | No further change over 75 s while connected, and none after a reconnect |
| Random rule | No change while connected; one new locally administered address within 7 s of a reconnect; no second change |
| Factory rule | Restored `52-54-00-AA-BB-CC` and removed the override within 5 s |
| Schedule | `schedule run` changed the address once; `restore` brought the factory address back |
| Privacy | DHCPv6 DUID reset and restored byte for byte; a random computer name was staged and the original restored; IPv6 hardening ran |
| Hotspot | `hotspot sync` reported the missing Wi-Fi Direct adapter (exit 1); `unsync` had nothing to undo |
| Agent lifecycle | `agent uninstall` removed both tasks and stopped the process; `agent install` started it again |
| Upgrade | Setup B upgraded A with exit 0 while the agent ran; the agent was stopped before `omac.exe` was replaced and running again afterwards |
| Removal | `msiexec /x` exited 0, removed both tasks and the process, and kept `automation.json` and `secret.key`. Reinstalling did not bring the agent back |

Earlier runs in this session found and fixed four defects: `agent status` crashed reading the task's program (late-bound `Item` is a property), a damaged `DateTimeStyles` combination broke loading saved rules, the ACL check counted inherit-only entries on `C:\`, and the upgrade failed with Windows Installer error 2613 because a deferred action ran before RemoveExistingProducts. The VM tests ran as SYSTEM. An upgrade started without elevation relies on the old version's removal stopping the agent, which only versions with this change do. Real Wi-Fi (SSID rules, Intel and other drivers, Mobile Hotspot sync) is untested: the VM has wired adapters only.

## Repeating the VM checks

Use `tools/Test-Installed.ps1`, `tools/Test-DisabledAdapter.ps1` and `tools/Test-IpTunnel.ps1` with `-Root` pointing to the installed application directory. The latter two require the isolated two-adapter lab and change the guest network temporarily. `tools/Test-Agent.ps1` installs two setups itself (`-SetupA`, `-SetupB`); run it as SYSTEM from a one-off scheduled task because it takes about six minutes.

## Remaining limits

- USB unplugging was tested with a virtual adapter. No physical USB adapter was used.
- Real Wi-Fi was tested with one Intel adapter, which ignores address changes. A successful change on a real Wi-Fi adapter, and hotspot sync on a driver that uses a Windows virtual adapter, are untested.
- VPN reconfiguration and a newer public upgrade were not exercised. Recovery checks local link and IP state and a previously responsive gateway where available. Internet availability can still vary.
- Version 1.3.0 is unsigned. A signed build would require regenerated hashes and package manifests.
- Ordinary light mode uses native menus and prompts when Windows colors are light. Windows high contrast takes precedence. High-DPI layouts still need visual checks on target systems. In high contrast only the main window's Information tab was looked at.
- All fifteen proposed desktop items and the theme switch are implemented. The dated sections list the scope and limitations of each check.

## Using the files

Extract the full ZIP before launching the portable build. Compare `Get-FileHash .\OpenMAC.Setup.exe -Algorithm SHA256` with the setup entry in SHA256SUMS.txt. The digest checks file integrity. It does not establish the publisher's identity.
