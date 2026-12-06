# FrightWorks launcher

The launcher for [FrightWorks](https://github.com/FrightWorks) ports (C#, [Avalonia](https://avaloniaui.net) 12,
Windows and Linux): the disc setup, settings, texture packs, mods, updates and, for the games that have them, PS2 and
Xbox extras and achievements, plus the jobs the game runs it for with no window (`--prepare`, `--packs`, `--extras`,
`--mods`).

One codebase serves every FrightWorks game. Each game repo has this repo as its `launcher/` submodule, builds its own
copy and ships it in its releases:
[FrightWorks: Night of 100 Frights](https://github.com/FrightWorks/FrightWorks-no100f) and
[FrightWorks: Unmasked](https://github.com/FrightWorks/FrightWorks-unmasked). It moved here from no100f's `launcher/`
folder with its history (2026-12-06). The game repo supplies:

- its game profile, `launcher-game/game.json`: names, disc, folders, update repo, Discord, texture packs and which
  game-only pages it has ([docs/game-profile.md](docs/game-profile.md)),
- the release version (`version.props`) and the build ID (`wiicompiled/runtime/cmake/build_info.cmake`),
- its achievement list, if it has one (named in `game.json`),
- the build scripts and packaging (in no100f: `tools/build-launcher.ps1` and `.sh`, `tools/package-scooby.ps1`,
  `tools/package-linux.sh`).

The launcher's tests are here, in `tests/` (moved from the game repo's `tools/` with their history, 2026-12-06).

Releases, issues and the rules for contributing are in the game repo: its `.agents/REPO.md`, `docs/building.md` and
`docs/testing.md`.

## Building

From a game checkout with this submodule in place
(`git clone --recurse-submodules https://github.com/FrightWorks/FrightWorks-no100f.git`, or
`git submodule update --init` in an existing one):

```powershell
powershell -ExecutionPolicy Bypass -File tools\build-launcher.ps1   # launcher\publish\<exePrefix>-Launcher.exe
```

```sh
tools/build-launcher.sh                                              # launcher/publish/<exePrefix>-Launcher
```

The exe is named after the game (`exePrefix` in its `game.json`): `FrightWorks-No100F-Launcher` in no100f.

A checkout of this repo on its own builds against a game checkout elsewhere with `-p:GameRepo=<its path>`.

## Tests

Each is a console program that needs only the .NET 10 SDK (no game, disc, screen or controller): Avalonia's headless
platform with CPU Skia drawing, and throwaway data in the folder you give it. They build against no100f's profile, so run
them from a no100f checkout's root:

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
| `tests/layout` | Every page of the real window at several sizes, settings round trips, fault routing (its deliberate errors print to stderr when it passes), and a made-up second game's profile |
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
