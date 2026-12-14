# OpenMAC build / run (this machine)

For version 1.3, use the [current build commands](README.md#build-and-test) and [preview checks](docs/verification-1.3.md). The following notes describe the earlier 1.2.5 environment.

## Historical 1.2.5 notes

The OpenMAC Release application and setup can be rebuilt with the local .NET SDK.

## Toolchain

- No `C:\Program Files (x86)\Microsoft Visual Studio\Installer\vswhere.exe`
- Used: `dotnet` SDK **8.0.425**, MSBuild **17.11.48** (`dotnet msbuild`)
- NuGet: machine had **no package sources**. Restore must pass nuget.org.

## Commands

```powershell
cd C:\Users\rkfam\Desktop\web-re\lab\dzmac-ref

dotnet restore src\DZMAC.sln --source https://api.nuget.org/v3/index.json

dotnet msbuild src\DZMAC.sln /p:Configuration=Release /p:Platform="Any CPU" /v:minimal
```

`src\Directory.Build.props` was added so `dotnet msbuild` can compile ObjectListView `resx` (MSB3822/MSB3823: `GenerateResourceUsePreserializedResources` + `System.Resources.Extensions`). Full Visual Studio may not need that file.

## Output exe

The main window uses the compact TMAC reference layout and retains the OpenMAC application title. Live tests with sample adapter data checked the compact client size, column order, grid text, inline checkboxes, and visible bottom controls.

```
C:\Users\rkfam\Desktop\web-re\lab\dzmac-ref\src\dzmac\bin\Release\net481\OpenMAC.exe
```

The Release build includes legacy TMAC `.cpf` preview and network import, native TMAC settings import and persistence, native `.tpf` import and export, multi-entry IPv4, IPv6 and proxy preset editing, the original notification-area animation frames, and a manual Windows proxy editor. The build also includes IPv6 preset application, DHCPv6 lease actions, preset proxy review, and an OpenMAC GitHub release checker. The IP Address tab supports direct IPv4 and IPv6 edits. The Release regression suite runs with one MSTest worker. The current result and reference comparisons are recorded in the parity tracker.

`OpenMAC.exe -o "path to a preset.tpf"` opens the file in the GUI. An existing OpenMAC window is restored and reused.

Also produced:

- `src\ObjectListView\src\ObjectListView2022\bin\Release\net481\ObjectListView.dll`
- `src\dzmac.Tests\bin\Release\net481\dzmac.Tests.exe`

## Admin requirement

`app.manifest` is **`requireAdministrator`**. GUI and CLI both UAC-elevate.

OpenMAC opens the main window with no arguments, `-help`, or `/?`. Use `--help` for console help. Windows requires elevation to launch either entry point.

**`-list`** lists adapters (name, MAC, description) without `-n`. Paneer fork patch.

Do not run `-m` / `-r` / `-r02` / `-re` / `-di` / `-en` / `-ro` unless you intend to change this host.

## CLI (TMAC-shaped)

IPv4, IPv6 and proxy options can run in one command. Use `-n` when changing an adapter. A standalone proxy command applies to the current Windows user and can run without an adapter name.

```text
OpenMAC --help
OpenMAC -n "Ethernet" -m 00:01:02:03:04:05
OpenMAC -n "Ethernet" -m
OpenMAC -n "Ethernet" -r
OpenMAC -n "Ethernet" -r02
OpenMAC -n "Ethernet" -nm 02:00:00:00:00:01
OpenMAC -n "Ethernet" -h
OpenMAC -n "Ethernet" -i 192.168.1.50/255.255.255.0
OpenMAC -n "Ethernet" -g 192.168.1.1/1
OpenMAC -n "Ethernet" -d 1.1.1.1,8.8.8.8
OpenMAC -n "Ethernet" -rl
OpenMAC -n "Ethernet" -rn
OpenMAC -n "Ethernet" -re
OpenMAC -n "Ethernet" -di
OpenMAC -n "Ethernet" -en
OpenMAC -n "Ethernet" -ro
```

| Flag | Behavior |
|------|----------|
| `-n <name>` | Connection name for adapter operations |
| `-m [mac]` | Set MAC; omit value = restore original MAC |
| `-nm [mac]` | Same as `-m` |
| `-r` / `-nr` | Random MAC from OUI list |
| `-r02` / `-nr02` | Random MAC, first octet forced locally administered (`0x02`) |
| `-i` `-g` `-d` `-h` | IPv4 / DHCP |
| `-rl` `-rn` | DHCP release / renew |
| `-re` `-di` `-en` | Reset / disable / enable adapter |
| `-ro` | Restore original MAC **registry record** |
| `-s` | Accepted. CLI output uses the console. |
| `-i6` `-g6` `-d6` | Add IPv6 addresses or gateways and set ordered DNS servers |
| `-h6` `-rl6` `-rn6` | Enable DHCPv6, release its lease, or renew its lease |
| `-pxy [IPv4:port]` | Enable the current Windows user's manual HTTP proxy, or omit the endpoint to disable it. `-n` is optional. |
| `-f file -p name` | Apply a named preset's IPv4, IPv6, Windows proxy, and original MAC settings. The preset takes precedence over manual address and DNS options. Omit `-f` to use the default preset file or built-in presets. Use `-re` to restart the connection after applying it. |

Vendor lookups use OpenMAC’s native `oui.db` cache, an existing CSV cache, or the installed TMAC database. **Help > Update OUI List** downloads the IEEE registry and saves the refreshed cache.

## Upstream release binary (optional)

Prebuilt v1.1.0.0 (smaller, no local patches): `C:\Users\rkfam\Desktop\web-re\lab\dzmac-ref\bin\DZMAC.exe`

## Windows setup

Build the setup executable and the embedded Windows Installer package from the fork root.

```powershell
.\installer\Build-Setup.ps1
```

The default output is `artifacts\live-reference\Release`. Run `net481\OpenMAC.Setup.exe` for the wizard. Its Options page lets you choose Desktop, Start menu, and Programs shortcuts and their user scope. Use `/default` by itself for unattended setup with all three shortcuts for all users. For a custom directory, pass `/path` and add the shortcut switches for the destinations you want.

```powershell
.\artifacts\live-reference\Release\net481\OpenMAC.Setup.exe /desktop /programmenu /path "C:\OpenMAC"
```

`/desktop`, `/startmenu`, and `/programmenu` select the Desktop, Start menu, and Programs group shortcuts. With a custom path, shortcuts go in the current user's Windows folders unless you specify `/allusers`. The Programs group contains OpenMAC, Help, Read Me, License, and Uninstall OpenMAC. Setup installs the application machine-wide and records the chosen paths for removal.

The MSI checks for .NET Framework 4.8.1 and registers OpenMAC as a choice for opening `.tpf` files. Live Windows tests covered both shortcut scopes and verified that removal preserved preexisting presets.

## GitHub repository and release check

OpenMAC's support, about, update and issues links and its release check all derive from one GitHub repository, `goat4r/openMac` by default. Pass `-GitHubRepository` to change it everywhere at once: the portable `OpenMAC.exe.config` (`OpenMAC.GitHubRepository`), the installed `help.html` and the Windows installed-apps entry.

```powershell
.\installer\Build-Setup.ps1 -GitHubRepository 'goat4r/openMac'
```

| Role | Destination |
|------|-------------|
| Support (`ARPHELPLINK`), About (`ARPURLINFOABOUT`), Help → OpenMAC Website, About box | `https://github.com/{repo}` |
| Update information (`ARPURLUPDATEINFO`), help page Download | `https://github.com/{repo}/releases` |
| Help → OpenMAC Issues, help page Issues | `https://github.com/{repo}/issues` |
| Release check | `https://api.github.com/repos/{repo}/releases/latest` |

The release check reads `tag_name` (for example `v1.3.0` or `1.3.0.0`), `html_url` and the asset named `OpenMAC.Setup.exe`. The update prompt opens that asset's `browser_download_url` in the browser, or the release page when the asset is missing. Asset downloads must use HTTPS on `github.com` or `objects.githubusercontent.com`. A 404 response (no published release, or a repository the API cannot see) means no update. Publish a non-draft, non-prerelease GitHub release with the setup attached to offer an update.

Use **Help → Check For Software Updates** for a manual check. **Options → Automatic Updates Enabled** enables a check when the saved due date arrives. Successful checks advance the due date by the saved interval, which defaults to 30 days. Automatic checks revalidate with the stored ETag or Last-Modified value. Manual checks request a fresh response.
