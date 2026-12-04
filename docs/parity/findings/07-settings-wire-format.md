# TMAC v6 settings file

The v6.0.7 native reader at `0x4A5CB0` and writer at `0x4A5FD0` serialize preferences to `tmacv6.set`. The payload SHA-256 is `6c3d76c9a4d1652ce25ae8c2ba1907167cfaa0054b8e1325f370c52eafa74c97`. Code addresses use its preferred image base.

The outer reader accepts format versions 1 and 2. The writer emits version 2. Each preference occupies one byte. The installed sample uses `0x01` for true, and the offline reader accepts canonical `0x00` and `0x01`.

| Offset | Value | Native evidence |
|---|---|---|
| `0x00` | Settings version | Version dispatch at `0x4A5D42`–`0x4A5D65` |
| `0x01` | Automatic updates enabled | Object field `+0x3C`, getter `0x4A61F0`, setter `0x4A6260` |
| `0x02` | System tray icon | Object field `+0x34`, named metadata at `0x43F7AC` |
| `0x03` | System tray animation | Object field `+0x36`, named metadata at `0x43F790` |
| `0x04` | Check file association | Object field `+0x38`, named metadata at `0x43F704` |
| `0x05` in v2 | Show speed in kilobytes | Object field `+0x3A`, named metadata at `0x43F6E8`. The v1 branch at `0x4A5F14` defaults this field to true. |

The updater record follows immediately at offset `0x05` in v1 or `0x06` in v2. The settings reader creates the `AutomaticUpdates` object identified by the metadata at `0x4145AC` and passes it the stream at `0x4A5F64`. The component reader at `0x490010` checks for component version 1. Its writer at `0x4901C0` emits the same layout.

| Offset within updater record | Value |
|---|---|
| `0x00` | One-byte updater record version |
| `0x01` | Little-endian 8-byte OLE Automation date for the stored release stamp |
| `0x09` | Little-endian 8-byte OLE Automation date for the next check |
| `0x11` | Little-endian signed 16-bit check interval in days |
| `0x13` | Little-endian 32-bit byte count for the URL |
| `0x17` | URL bytes in UTF-16LE |

The defaults routine at `0x490300` initializes the release stamp to OLE date `40179.0` (2010-01-01), the next check to the current time, and the interval to 30. The update logic at `0x491193`–`0x4911D6` uses the stored interval in a date addition with the VB interval string `d` and saves the result to the next-check field.

## Verification

The 105-byte installed v2 settings file has SHA-256 `e156e342c134ca7f3222bc892cdbb699efd300d641ef5f1110f7328905e04be3`. The offline reader consumed the entire file and recovered all five preferences, the version-1 updater record, a 30-day interval, and the 76-byte URL string. The scratch input differed at byte `0x01` only, and its decoded updater record matched the installed sample. A synthetic v1 fixture checked the four-flag prefix and the default speed unit. The verification also exercised toggled v2 flags, nine malformed inputs, and the command-line output.

Run the read-only inspector with:

```powershell
python .\captures\analyze_tmac_settings.py 'C:\Program Files (x86)\Technitium\TMACv6.0\tmacv6.set'
```

The inspector reads the supplied file and prints JSON. Verification was offline. The settings workflow in the original TMAC window and an authentic v1 settings file remain unverified.

## OpenMAC settings import and persistence

The TMAC default constructor at VA `0x4A5A27` loads VB6 True and writes it to all five preference fields through `0x4A5A3A`. Its updater constructor stores the local time as the initial due date, a 30-day interval and the original update URL. OpenMAC now uses those five first-run defaults and stores the URL for native file interchange. Its update client reads its separately configured HTTPS feed.

The December 2 Release check called the normal first-run preference loader with a missing settings file. Of the 105 serialized bytes, all 97 outside the due date matched the installed TMAC sample. The other eight decoded to the current local time. In a second case the same loader retained four explicit legacy preferences set to False.

OpenMAC’s **Options → Import TMAC settings** reads all five fields and saves a native v2 file at `%LocalAppData%\OpenMAC\tmacv6.set`. Legacy OpenMAC preferences seed the four existing preferences when the native file is absent. The imported updater record is retained byte for byte. OpenMAC’s update client uses its configured release feed.

The Release WinForms check imported the installed v2 file byte for byte, changed all five menu checkboxes, and verified that exactly bytes `0x01` through `0x05` changed. A second form recovered all five values from the saved file. The installed file stayed unchanged. The startup association check queries the Windows shell before offering to register the app. The smoke test queried the association without modifying it. Unit tests covered the v1 speed-unit default, a v1-to-v2 write with identical updater bytes, and malformed input. [Microsoft Shell association query](https://learn.microsoft.com/en-us/windows/win32/api/shlwapi/nf-shlwapi-assocquerystringw)

### Automatic checks

`StartAutomaticUpdates` at `0x4903B0` passes the saved next-check date and `0x2710` milliseconds to `Timer.StartOn` at `0x4904A2`–`0x4904B7`. The timer function at `0x477210` compares the current date with the stored target, stops the timer, and raises its event when due. The updater’s HTTP 304 path at `0x49109F` and successful response paths advance the date using the stored interval. OpenMAC uses the same timer and schedule fields with its configured HTTPS feed.

The Release WinForms check verified that a future date kept the timer armed and a due date fired once after 10.02 seconds. No feed was configured for that run. The check then invoked the successful-response persistence path and verified that it updated only the eight-byte due date for the fixture’s 30-day interval. A separate unit test verifies a 12-day interval and reopening the new date. Original TMAC’s network update and installation were outside these checks.
