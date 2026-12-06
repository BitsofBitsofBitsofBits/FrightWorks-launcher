# FrightWorks launcher

The launcher for [FrightWorks](https://github.com/FrightWorks) ports (C#, [Avalonia](https://avaloniaui.net) 12,
Windows and Linux). Today it is the launcher of
[FrightWorks: Night of 100 Frights](https://github.com/FrightWorks/FrightWorks-no100f) and ships inside that game's
releases: the disc setup, settings, texture packs, mods, PS2 and Xbox extras, achievements and updates, plus the jobs
the game runs it for with no window (`--prepare`, `--packs`, `--extras`, `--mods`).

It moved here from the game repo's `launcher/` folder with its history (2026-12-06) and is built as that repo's
`launcher/` submodule. The game repo supplies:

- the release version (`version.props`) and the build ID (`wiicompiled/runtime/cmake/build_info.cmake`),
- the achievement list (`wiicompiled/runtime/include/no100f_achievement_catalog.inc`),
- the build scripts and packaging (`tools/build-launcher.ps1` and `.sh`, `tools/package-scooby.ps1`,
  `tools/package-linux.sh`).

The launcher's tests are here, in `tests/` (moved from the game repo's `tools/` with their history, 2026-12-06).

Releases, issues and the rules for contributing are in the game repo: its `.agents/REPO.md`, `docs/building.md` and
`docs/testing.md`.

## Building

From a game checkout with this submodule in place
(`git clone --recurse-submodules https://github.com/FrightWorks/FrightWorks-no100f.git`, or
`git submodule update --init` in an existing one):

```powershell
powershell -ExecutionPolicy Bypass -File tools\build-launcher.ps1   # launcher\publish\FrightWorks-No100F-Launcher.exe
```

```sh
tools/build-launcher.sh                                              # launcher/publish/FrightWorks-No100F-Launcher
```

A checkout of this repo on its own builds against a game checkout elsewhere with `-p:GameRepo=<its path>`.

## Tests

Each is a console program that needs only the .NET 10 SDK (no game, disc, screen or controller): Avalonia's headless
platform with CPU Skia drawing, and throwaway data in the folder you give it. From the game checkout's root:

```powershell
$env:DOTNET_CLI_TELEMETRY_OPTOUT = '1'
dotnet run --project launcher\tests\layout\LauncherLayoutTests.csproj -c Release -- autotest\launcher-layout
dotnet run --project launcher\tests\controller\LauncherControllerTests.csproj -c Release -- autotest\launcher-controller
dotnet run --project launcher\tests\hdr\LauncherHdrTests.csproj -c Release -- autotest\launcher-hdr
dotnet run --project launcher\tests\removal\LauncherRemovalTests.csproj -c Release -- <scratch folder>
dotnet run --project launcher\tests\hip-patch -c Release
```

| Folder | Checks |
| --- | --- |
| `tests/layout` | Every page of the real window at several sizes, settings round trips, fault routing (its deliberate errors print to stderr when it passes) |
| `tests/controller` | Pad navigation, menus, dialogs, sliders, layout matching |
| `tests/hdr` | The HDR settings window and its values |
| `tests/removal` | The setup step's "Remove the installed FrightWorks", with a stand-in uninstaller (the real one never runs) |
| `tests/hip-patch` | Patch mods (`ModPatches/`), the PS2/Xbox cutscene, texture and sound copies; its disc modes and `reference.py` are in the game repo's `docs/mod-patches.md` |

On Linux put `DOTNET_CLI_TELEMETRY_OPTOUT=1` in front of `dotnet` instead (the project has a no-telemetry rule). What
each suite covers in detail, and which change needs which test: the game repo's `docs/testing.md` and `.agents/REPO.md`
(Testing).

## Licence

GPL-3.0, as the game repo ([LICENSE](LICENSE)). Luckiest Guy font: SIL Open Font License
([fonts/LuckiestGuy-LICENSE.txt](fonts/LuckiestGuy-LICENSE.txt)).
