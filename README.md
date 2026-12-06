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
- the build scripts, tests and packaging (`tools/build-launcher.ps1` and `.sh`, `tools/launcher-*-tests`,
  `tools/hip-patch-tests`, `tools/package-scooby.ps1`, `tools/package-linux.sh`).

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

## Licence

GPL-3.0, as the game repo ([LICENSE](LICENSE)). Luckiest Guy font: SIL Open Font License
([fonts/LuckiestGuy-LICENSE.txt](fonts/LuckiestGuy-LICENSE.txt)).
