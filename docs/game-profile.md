# Game profile (`launcher-game/game.json`)

The FrightWorks Launcher is one program for every FrightWorks game, and everything that differs between the games
comes from each game repo's `launcher-game/game.json`. It reaches the launcher two ways:

- **In the game's release**, as `data/game.json` beside the game (with the achievement list it names as
  `data/achievements.inc`). The launcher reads it from the installed game when that game is selected
  (`GameInstall.Profile`, `GameProfile.FromGameFolder`); a game's package script copies both (no100f:
  `tools/package-scooby.ps1`, `tools/package-linux.sh`). A release without it (one that shipped its own launcher) shows
  on the main screen with only Updates, Uninstall and "Open its launcher".
- **Built into the game's helper** (`helper/`, below), which the game repo builds with `-p:GameRepo=<its root>` (the
  default is the folder two up, when this repo is its `launcher/` submodule). The helper embeds it, as the per-game
  launcher did.

Which games exist, and where to download them before one is installed, is the launcher's own catalog
([catalog.md](catalog.md)); the profile takes over once the game is installed.

An optional `launcher-game/icon.ico` beside `game.json` replaces the FrightWorks icon of the helper exe.

## The helper

`helper/FrightWorks.Helper.csproj` builds `<exePrefix>(.exe)`: the program on top of every release, with no window.
With no arguments it starts `data/<exePrefix>-Game`; it is the installer's main program, so the Start menu entry and
the start after an install or update land there. It also runs the game's file jobs (`--prepare`, `--packs`, `--mods`,
`--extras`, `--extract`; the same code as the launcher's pages) and Velopack's install steps. On Windows, the first
start of an installed game with no FrightWorks Launcher offers it once (`helper/LauncherOffer.cs`, answer kept in
`UserData/launcher-offer.txt`). Started by the game's installer on the launcher's behalf
(`FRIGHTWORKS_INSTALLED_BY_LAUNCHER=1`) it exits without starting the game.

## Fields

| Field | Required | What it is |
|---|---|---|
| `id` | yes | Short id of the game (`no100f`, `unmasked`). |
| `name` | yes | What players call the program in dialogs, update questions and the About page ("FrightWorks"). |
| `title` | yes | The launcher's title while the game is selected, the helper's product name and Discord's activity name ("FrightWorks: Night of 100 Frights"). |
| `shortTitle` | yes | The game on its own ("Night of 100 Frights"). |
| `sceneTitle` | no | The game's title in the launcher: a small first line (the brand), then one or more big ones (the name on the home screen). Defaults to `name` and `shortTitle` in capitals. |
| `exePrefix` | yes | `<exePrefix>(.exe)` is the helper, `<exePrefix>-Game(.exe)` the game in `data/` beside it (`<exePrefix>-Launcher` in releases before the helper). No spaces. Must match the catalog's. |
| `repo` | yes | `owner/name` on GitHub: the About page's project link. (Downloads and updates use the catalog's `repo`.) |
| `page` | no | The game's web page. |
| `disc.id` | yes | The GameCube disc id the game takes (`GIHE78`). |
| `disc.revision` | no | The disc revision it needs; any revision when left out. |
| `disc.name`, `disc.region` | yes | For the player: "That is ..., not `name` for the `region` (`id`)." |
| `disc.help` | yes | The disc page's hint: which disc, and how to dump it. |
| `folders.data` | yes | Installed copy: `%LOCALAPPDATA%\<data>` (settings, disc, mods). Must match the runtime's `kInstalledDataDirectoryName`. |
| `folders.user` | yes | Installed copy: `Saved Games`, `Pictures` and `Videos\<user>`. Must match `kInstalledUserFolderName`. |
| `folders.linux` | yes | Linux without the portable marker: `$XDG_DATA_HOME/<linux>`. Must match `kApplicationDirectoryName`. |
| `installer.packId` | yes | Velopack's package id (`vpk pack --packId`): the install folder (`%LOCALAPPDATA%\<packId>`), its uninstall entry and the installer's name (`<packId>-win-Setup.exe`). It can't change once a release has shipped with it. Must match the catalog's. |
| `oldGameExes`, `oldLauncherExes` | no | Earlier names of the two programs (no `.exe`): copies to import saves from, and processes that count as this game. |
| `configMatch` | no | Text that marks a `Config.toml` in a shared folder as this game's (for importing). None: such folders are never imported. |
| `discord` | no | The Discord status: `appId`, `largeImage`, `largeText`, and optionally `smallImage`, `smallText`, `url` (where the pictures link), `help` (the setting's hint) and up to two `buttons` (`label`, `url`). No `discord`: no Discord status and no Discord setting. |
| `achievements` | no | Path in the game repo of its achievement list (`ACHIEVEMENT("id", "name", "group", "description")` lines). None: no Achievements tab. |
| `texturePacks` | no | Packs offered on Extras > Textures: `folder` (`<number>-<name>`, lower number wins), `name`, `credit`, `about`, `bytes`, `url`, `hash` (`sha1:<hex>` or `sha256:<hex>` of the download), `archive` (`zip` or `rar`). None: only the player's own packs. |
| `features` | no | Pages and options only some games have (below). |
| `credits` | yes | The About page's credits. |

The helper's csproj reads `exePrefix`, `title` and `achievements` with a pattern, so each of those keys must appear
once in the file.

## Features

| Feature | What it turns on |
|---|---|
| `discExtras` | Extras > Discs: the cutscenes, textures and sound from the game's PS2 or Xbox disc, and the game's `--extras` jobs. |
| `xboxLayout` | Settings > Controls: the GameCube / Original Xbox layout and "Match my controller". |
| `holidays` | Extras > Game: holiday events (`[game] holiday`). |
| `modPatches` | Mods with a `patch.json`, which add to levels built from the disc's HIP files. Without it a mod's `files/` and `textures/` still load. |

The rest (Play, Settings, Mods, disc setup, texture packs, folders, saves, updates, HDR, controllers, developer tools)
is the same for every game: they share the WiiCompiled runtime and its `Config.toml` keys and portable layout. The
launcher's own settings (the selected game, its window, update checks) are in `Launcher.toml`
(`LauncherSettings.cs`), not in a game's config.

## The games

| Game | Repo | Profile |
|---|---|---|
| Night of 100 Frights | FrightWorks/FrightWorks-no100f | every feature; its names are the ones it shipped with (`FrightWorks-No100F-*`, `FrightWorks-Data`, `FrightWorks`, Linux `WiiCompiled`, package id `FrightWorks`) |
| Unmasked | FrightWorks/FrightWorks-unmasked | `FrightWorks-Unmasked-*` names and folders, package id `FrightWorks-Unmasked`, no features yet |

## Testing

The layout, controller, HDR and removal suites embed a game checkout's profile into the test program
(`tests/GameProfile.props`: no100f's, from the folder two up or `-p:GameRepo=<path>`). The layout tests also load a
made-up second game's profile (`CheckOtherGame` in `tests/layout`) and check its names, folders, disc text and that
none of the features above show. `tests/library` needs no game: it installs made-up games (and, with `--velopack`, a
real Velopack package built from `helper/`) and switches between them.
