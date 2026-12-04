# OpenMAC comparison with TMAC 6.0.7

The comparison uses the installed TMAC executable with SHA-256 `6C3D76C9A4D1652CE25AE8C2BA1907167CFAA0054B8E1325F370C52EAFA74C97`, the factory files from the installer, the vendor screenshot, and the compiled OpenMAC Release.

The original November 29 Cursor request appears in the workspace chat named “(4) reverse engineer backup”. It asks for TMAC behavior on Windows with DeltaZulu DZMAC as the reference. The current application retains the OpenMAC name requested in this chat.

## Opening a preset from Windows

In separate 32-bit and 64-bit processes, OpenMAC registered its real executable, document description, icon and open command in private Windows registry hives. Its own association query recognized the registration in both views. Windows then used the registered open command with a test receiver in place of the executable. The receiver saw exactly two arguments, `-o` and the complete filename `Prøfile & sample — one.tpf`. The 327-byte preset retained its contents. The desktop's actual association still named TMAC after the checks. [Private Windows registry hives](https://learn.microsoft.com/en-us/windows/win32/api/winreg/nf-winreg-regloadappkeyw) · [Windows Shell class-key dispatch](https://learn.microsoft.com/en-us/windows/win32/api/shellapi/ns-shellapi-shellexecuteinfow)

With the same receiver and sample, Windows delivered six arguments using the installed TMAC command template. The original template leaves the filename placeholder unquoted. OpenMAC quotes it. This measures the arguments delivered to a receiver. TMAC's VB6 parser could interpret the raw command line differently. An earlier Release test separately verified that OpenMAC forwards the full filename to the existing window. An Explorer double-click through a real user-selected OpenMAC default, including its elevation prompt, remains unverified.

## Presets, settings and offline vendor lookup

The packaged TMAC factory preset file contains three records and 327 bytes. The previous OpenMAC first run generated 259 bytes, with its first difference at offset 51. It also reopened with the second list entry selected. The authentic native file contains no saved selection. The native OpenMAC reader opens it at the first entry. These observations concern the file and the OpenMAC UI. The original application's initial visual selection was not observed.

After the correction, a fresh OpenMAC form in an empty directory created exactly the original 327 bytes using its native serializer. SHA-256 was `29106FA8E3C3D9370CED3D1C18F6D99A139710D6F77C8E61D468934DBD7EFEEB`. The form selected the first record on both opens. Separate parser checks preserved the complete authentic file and settings fixture.

All four presets in the authentic v5 Release 3 CPF converted and reopened. The installed v2 settings file round-tripped all 105 bytes. No authentic v1 settings file, v0 CPF, or TMAC-written TPF with populated IPv6 or proxy sections was found in the installation, project, scratch files or the examined installer archives. Existing generated samples exercise the corresponding parser branches. [Publisher's release identification](https://technitium.com/tmac/)

With both the private vendor cache and the original vendor file absent, the compiled OpenMAC vendor reader returned zero records. Given the installed TMAC database, it returned 21,359 unique prefixes from 21,362 rows, including vendor names and addresses. Neither lookup created a cache. The OpenMAC installer supplies no offline vendor database. This affects offline first use on a machine without TMAC or an existing cache.

## Traffic chart

The reference plot at 96 DPI spans 229 × 88 pixels from its top border through its baseline. OpenMAC's previous plot was six pixels taller and its top edge was gray. The corrected compact plot uses a black top and sides, a gray baseline, and four 13-pixel readout rows. The chart and Connection Details panel share the original right edge at x600 in the full-window capture. [Vendor screenshot](https://technitium.com/tmac/ScreenShot1.png)

Each 32-bit and 64-bit render of the packaged executable matched the same 2,212 reference pixels along the frame, baseline and blank readout rows. Both MAC headings, both displayed address samples and both vendor text prefixes matched the reference pixels at their original coordinates. The four actual read-only edit fields passed 28 checks per architecture for selection, keyboard behavior, tooltips, accessible names and menu handling. The address fields are three pixels shorter than the original edit bounds so they do not overlap the vendor text below. High-contrast mode continues to use Windows system colors.

The highest trace in the published frame leaves 16 clear interior rows above it. OpenMAC now implements the recovered MSChart 1, 2, 5, 10 decimal-step outward rounding (`TrafficDisplay.ComputeAutoScaleMax`) using an initial division count derived from the plot height and a 13-pixel label height. On a 1,628 kbps peak, the packaged Release build scales to a 2,000 kbps ceiling and renders the peak at `y=17`, leaving 16 clear interior rows above it. All four persisted TMAC chart axes enable automatic scaling and omit explicit endpoints. A non-elevated 32-bit probe confirmed the installed control's interface metadata. Independent instantiation returned `CLASS_E_NOTLICENSED`. Exact live label text bounds in the original remain unverified.

## Installer

The installed TMAC directory contains thirteen distribution files and one generated settings file. OpenMAC's MSI contains five application files. TMAC includes an offline vendor database, a factory TPF, a standalone CLI guide, its own uninstaller, and separate help assets. TMAC's installed shortcuts cover seven roles and carry descriptions. The seven equivalent OpenMAC shortcut entries now also include descriptions. OpenMAC uses its own name, GPL license and Windows Installer removal command. TMAC's installed-apps entry has version 6.0 and vendor/help URLs. The OpenMAC MSI declares version 1.2.0.0 and supplies neither URL.

Windows Installer costing covers eight shortcut combinations for each of two user scopes and two entry routes. It checks the planned shortcuts, destinations and dialog transitions. Private Windows Installer previews rendered and closed all 19 affected pages. On the six primary pages, all 12 heading and description samples rose from 1.15:1 to 19.17:1 in Windows dark appearance. Forty-six static text controls on the white installer artwork use the corrected foreground. Control attributes, navigation and install sequence tables matched across the contrast change. Previewing exercises rendering and enumerates the controls. Interactive wizard execution, actual shortcut creation and removal after installing the package still require a native test guest.

The final app SHA-256 is `D67666FEF1C9C654E41B7BE1AD6B12D1D9A7C99C74DF91FD21F0075284B1D8A0`. The MSI SHA-256 is `70EE7FDD31C6F284440157C0DF74AEADBE69843CE9683D7DC7D5C5D40F60841F`. The SHA-256 of its setup launcher is `2D60FAC16DCF7D85BEE44A28E504E4231C9FC861173EA139E3ACDBBCD7B44A7E`. All five MSI files matched their release sources and the launcher's embedded MSI matched the verified installer.

All 204 tests passed with the exact packaged OpenMAC executable and the test runner's declared dependencies. Running tests from a mixed app and test staging folder had picked up the wrong version of a test dependency. The MSI payload excludes that dependency.

## Remaining end-to-end comparisons

The packaged OpenMAC report reader and writer passed 207 assertions per Windows architecture with current independent route and binding snapshots. Both four-adapter files measured 4,271 bytes. Only a link speed value differed between the two live samples. A direct comparison still needs an original export with equivalent Windows inputs. The earlier Wine guest stopped with VB6 error 430 before the File menu.

The packaged OpenMAC form completed a real scheduled HTTPS request to a temporary server on the same machine. The test process accepted only that server's certificate. The response reported OpenMAC's current version. The saved date advanced by the configured 12 days and the other preference bytes matched. The server saw only the manifest request. A published OpenMAC feed and the complete update-to-install flow remain open.

Other outstanding checks include the original tray's live responses and live adapter and proxy changes. The tracker counts each of its thirteen groups once regardless of how many individual assertions a group has passed.
