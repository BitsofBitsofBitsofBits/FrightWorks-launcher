# FrightWorks launcher

The FrightWorks Launcher (C#, [Avalonia](https://avaloniaui.net) 12, Windows and Linux): one launcher for every
[FrightWorks](https://github.com/FrightWorks) game. Its main screen lists them down the left from the catalog
([docs/catalog.md](docs/catalog.md)) and shows the chosen one on the right: Play, its settings, mods and extras (the
disc setup, texture packs, PS2 and Xbox extras, achievements), and install, update and uninstall with the game's own
release. The whole launcher works with a controller, the keyboard or the mouse.

| Game | Repo | In the launcher |
| --- | --- | --- |
| Night of 100 Frights | [FrightWorks/FrightWorks-no100f](https://github.com/FrightWorks/FrightWorks-no100f) | Available |
| Unmasked | [FrightWorks/FrightWorks-unmasked](https://github.com/FrightWorks/FrightWorks-unmasked) | Coming soon |
| Mystery Mayhem | FrightWorks/FrightWorks-mayhem | Planned |

Every game also runs without it. A game's release ships its **helper** on top (`helper/`, built by the game repo with
its `launcher-game/game.json`: [docs/game-profile.md](docs/game-profile.md)): a small program with no window that
starts the game and runs its file jobs (`--prepare`, `--packs`, `--extras`, `--mods`, `--extract`), for the game
itself, its Start menu entry and RecompLauncher. The game repos have this repo as their `launcher/` submodule for the
helper and the shared code; the launcher itself is released from here.

How it finds and manages games:

- **Windows**: the game's own installer (Velopack, `<packId>-win-Setup.exe` from its latest release), run silently; the
  install is `%LOCALAPPDATA%\<packId>` whoever installed it, so one the player installed earlier is found as it is.
  Updates use the game's Velopack feed, with delta packages. Uninstall runs its `Update.exe uninstall`.
- **Linux**: the game's portable `.tar.gz`, unpacked into `$XDG_DATA_HOME/FrightWorks-Launcher/games/<id>` and
  replaced with each new release (a full download each time; the AppImages aren't used).
- Saves, settings, disc and mods are in each game's own data folders, so updates and removal leave them.
- Controllers are read with SDL3, which a release has beside the launcher (`SDL3.dll`, or `libSDL3.so.0` on Linux:
  `tools/package-launcher.*`), so a controller works before any game is installed. A build from source has none and
  uses an installed game's (on Windows a copy of it in the launcher's data folder, `controllers/<id>`; on Linux, where
  the games have SDL built in, the system's). The button pictures are the launcher's own (`art/buttons/`), the same
  for every game.
- The launcher's own settings are in `Launcher.toml` (`%LOCALAPPDATA%\FrightWorks-Launcher-Data`, or
  `$XDG_DATA_HOME/FrightWorks-Launcher`, or `LauncherData` beside a copy with `portable.txt`); the installed launcher
  (Windows) and the AppImage (Linux) update themselves from this repo's releases, while the zip and the `.tar.gz` only
  say when a newer release is out.

It moved here from no100f's `launcher/` folder with its history (2026-12-06).

## Disc images on network drives

The disc-image picker accepts local files and accessible network files. On Windows, choose a mapped network drive
or enter a UNC folder such as `\\server\share` in the Explorer picker's address bar, then select the image. Connect
or sign in to the share in Explorer first if necessary; the launcher uses your current Windows account's access.
On Linux, use a mounted network share with a filesystem path (a remote URL such as `smb://` is not a disc path).

Disc selection always opens the themed browser, whether you use a controller, keyboard or mouse. It offers drive
tabs and **Type a path**; **Browse with system file picker** explicitly opens the system picker for network locations
(use a keyboard or mouse there). Cancelling it returns to the themed browser. Disc checks and extraction are
unchanged: game files are copied into the game's data folder, so the image is not needed afterwards.
With a mouse, click anywhere across a folder or file row to open it or select the image, and use the wheel to scroll.

## Building

With the .NET 10 SDK:

```powershell
dotnet build FrightWorks.Launcher.csproj -c Release                       # bin\Release\net10.0\FrightWorks-Launcher.exe
powershell -ExecutionPolicy Bypass -File tools\package-launcher.ps1 -Zip -Installer   # dist\: the zip, the installer feed
```

```sh
tools/package-launcher.sh                                                 # dist/FrightWorks-Launcher-<ver>-Linux-x64.tar.gz
tools/package-launcher.sh --appimage                                      # also dist/installer-linux/: the AppImage and its feed
```

Both also put the controller library in the package: SDL's official `SDL3.dll` on Windows (downloaded and checked
against its SHA-256), and on Linux a `libSDL3.so.0` built from SDL's source by `tools/build-sdl.sh` (needs curl, cmake
and a C compiler; `libudev-dev` for hearing a controller being plugged in through udev). Its version is the games'.

The version is in `version.props`. `tools/package-launcher.ps1 -Installer` writes `FrightWorks-Launcher-win-Setup.exe`
and Velopack's feed (the games' helpers offer that Setup.exe by name, `helper/LauncherOffer.cs`); `-NoDownload -Feed
<dir>` makes a local test feed, which `FRIGHTWORKS_UPDATE_SOURCE=<dir>` points the installed launcher at.
`tools/package-launcher.sh --appimage` is its Linux counterpart: `FrightWorks-Launcher.AppImage` and Velopack's Linux
feed (`releases.linux.json`, the `-linux-full` and `-linux-delta` packages), with `--no-download --feed <dir>` for a
test feed. It also needs python3 and squashfs-tools. The AppImage keeps that one name in every release, so
`releases/latest/download/FrightWorks-Launcher.AppImage` always gives the newest.

A game's helper is built from its own repo (no100f: `tools/build-helper.ps1` and `.sh`), or from here with
`dotnet publish helper/FrightWorks.Helper.csproj -p:GameRepo=<the game checkout>`.

## Tests

Each is a console program that needs only the .NET 10 SDK (no disc, screen or controller): Avalonia's headless
platform with CPU Skia drawing, and throwaway data in the folder you give it. All but `tests/library` embed a game's
profile (`tests/GameProfile.props`): run them from a game checkout's `launcher/` submodule, or add
`-p:GameRepo=<a no100f checkout>`:

```powershell
$env:DOTNET_CLI_TELEMETRY_OPTOUT = '1'
dotnet run --project tests\library\LauncherLibraryTests.csproj -c Release -- <scratch folder>
dotnet run --project tests\layout\LauncherLayoutTests.csproj -c Release -- <scratch folder>
dotnet run --project tests\controller\LauncherControllerTests.csproj -c Release -- <scratch folder>
dotnet run --project tests\hdr\LauncherHdrTests.csproj -c Release -- <scratch folder>
dotnet run --project tests\removal\LauncherRemovalTests.csproj -c Release -- <scratch folder>
dotnet run --project tests\hip-patch -c Release
```

| Folder | Checks |
| --- | --- |
| `tests/library` | The catalog (built in, saved, broken), finding installs and their profiles, the home screen with nothing installed, two games and switching games, driven with a made-up controller, the keyboard and the mouse, at several window sizes (made-up installs in the scratch folder). With `--velopack <vpk.exe>` (Windows) also a real install, update and uninstall of a made-up game built from `helper/`, through a local feed; it installs to `%LOCALAPPDATA%\FrightWorks-LibraryTest` with Start menu and Apps entries while it runs, and removes them With `--sdl <folder>` it also starts the real controller library from a packaged launcher's folder. |
| `tests/layout` | Every page of the real window at several sizes, settings round trips, fault routing (its deliberate errors print to stderr when it passes), and a made-up second game's profile |
| `tests/controller` | Pad navigation on the home screen (one game) and in the menus, dialogs, sliders, layout matching; system-picker handoff/cancellation and network filesystem paths with simulated picker results (no native UI or network connection) |
| `tests/hdr` | The HDR settings window and its values |
| `tests/removal` | The setup step's "Remove the installed FrightWorks", with a stand-in uninstaller (the real one never runs) |
| `tests/hip-patch` | Patch mods (`ModPatches/`), the PS2/Xbox cutscene, texture and sound copies; its disc modes and `reference.py` are in no100f's `docs/mod-patches.md` |

On Linux put `DOTNET_CLI_TELEMETRY_OPTOUT=1` in front of `dotnet` instead (the project has a no-telemetry rule). What
each suite covers in detail, and which change needs which test: no100f's `docs/testing.md` and `.agents/REPO.md`
(Testing).

## Licence

GPL-3.0 ([LICENSE](LICENSE)). Third-party components: [THIRD-PARTY-NOTICES.md](THIRD-PARTY-NOTICES.md). Luckiest Guy
font: Apache License 2.0 ([fonts/LuckiestGuy-LICENSE.txt](fonts/LuckiestGuy-LICENSE.txt)).
