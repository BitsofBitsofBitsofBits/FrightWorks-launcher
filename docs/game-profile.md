# Game profile (`launcher-game/game.json`)

The launcher is one codebase for every FrightWorks game. Each game repo has it as its `launcher/` submodule and builds
its own copy, and everything that differs between the games comes from the game repo's `launcher-game/game.json`.
The csproj reads that file from `GameRepo` (the folder above, or `-p:GameRepo=<path>`), the same way it reads
`version.props`, and embeds it. The launcher reads it at start (`GameProfile.cs`).

An optional `launcher-game/icon.ico` beside it replaces the FrightWorks icon of the launcher exe and window.

## Fields

| Field | Required | What it is |
|---|---|---|
| `id` | yes | Short id of the game (`no100f`, `unmasked`). |
| `name` | yes | What players call the program in dialogs, update questions and the About page ("FrightWorks"). |
| `title` | yes | The window title, the exe's product name and Discord's activity name ("FrightWorks: Night of 100 Frights"). |
| `shortTitle` | yes | The game on its own ("Night of 100 Frights"). |
| `sceneTitle` | no | The title in the sky on the main screen: a small first line, then one or more big ones. Defaults to `name` and `shortTitle` in capitals. |
| `exePrefix` | yes | `<exePrefix>-Launcher(.exe)` is the launcher, `<exePrefix>-Game(.exe)` the game in `data/` beside it. No spaces. |
| `repo` | yes | `owner/name` on GitHub: where the launcher looks for updates, and the About page's project link. |
| `page` | no | The game's web page. |
| `disc.id` | yes | The GameCube disc id the game takes (`GIHE78`). |
| `disc.revision` | no | The disc revision it needs; any revision when left out. |
| `disc.name`, `disc.region` | yes | For the player: "That is ..., not `name` for the `region` (`id`)." |
| `disc.help` | yes | The disc page's hint: which disc, and how to dump it. |
| `folders.data` | yes | Installed copy: `%LOCALAPPDATA%\<data>` (settings, disc, mods). Must match the runtime's `kInstalledDataDirectoryName`. |
| `folders.user` | yes | Installed copy: `Saved Games`, `Pictures` and `Videos\<user>`. Must match `kInstalledUserFolderName`. |
| `folders.linux` | yes | Linux without the portable marker: `$XDG_DATA_HOME/<linux>`. Must match `kApplicationDirectoryName`. |
| `installer.packId` | yes | Velopack's package id (`vpk pack --packId`): the install folder and its uninstall entry. It can't change once a release has shipped with it. |
| `oldGameExes`, `oldLauncherExes` | no | Earlier names of the two programs (no `.exe`): copies to import saves from, and processes that count as this game. |
| `configMatch` | no | Text that marks a `Config.toml` in a shared folder as this game's (for importing). None: such folders are never imported. |
| `discord` | no | The Discord status: `appId`, `largeImage`, `largeText`, and optionally `smallImage`, `smallText`, `url` (where the pictures link), `help` (the setting's hint) and up to two `buttons` (`label`, `url`). No `discord`: no Discord status and no Discord setting. |
| `achievements` | no | Path in the game repo of its achievement list (`ACHIEVEMENT("id", "name", "group", "description")` lines). None: no Achievements tab. |
| `texturePacks` | no | Packs offered on Extras > Textures: `folder` (`<number>-<name>`, lower number wins), `name`, `credit`, `about`, `bytes`, `url`, `hash` (`sha1:<hex>` or `sha256:<hex>` of the download), `archive` (`zip` or `rar`). None: only the player's own packs. |
| `features` | no | Pages and options only some games have (below). |
| `credits` | yes | The About page's credits. |

The csproj reads `exePrefix`, `title` and `achievements` with a pattern, so each of those keys must appear once in the
file.

## Features

| Feature | What it turns on |
|---|---|
| `discExtras` | Extras > Discs: the cutscenes, textures and sound from the game's PS2 or Xbox disc, and the game's `--extras` jobs. |
| `xboxLayout` | Settings > Controls: the GameCube / Original Xbox layout and "Match my controller". |
| `holidays` | Extras > Game: holiday events (`[game] holiday`). |
| `modPatches` | Mods with a `patch.json`, which add to levels built from the disc's HIP files. Without it a mod's `files/` and `textures/` still load. |

The rest (Play, Settings, Mods, disc setup, texture packs, folders, saves, updates, HDR, controllers, developer tools)
is the same for every game: they share the WiiCompiled runtime and its `Config.toml` keys and portable layout.

## The games

| Game | Repo | Profile |
|---|---|---|
| Night of 100 Frights | FrightWorks/FrightWorks-no100f | every feature; its names are the ones it shipped with (`FrightWorks-No100F-*`, `FrightWorks-Data`, `FrightWorks`, Linux `WiiCompiled`, package id `FrightWorks`) |
| Unmasked | FrightWorks/FrightWorks-unmasked | `FrightWorks-Unmasked-*` names and folders, package id `FrightWorks-Unmasked`, no features yet |

## Testing

The test suites build against the game checkout above (no100f's profile). The layout tests also load a made-up second
game's profile (`CheckOtherGame` in `tests/layout`) and check its names, folders, disc text and that none of the
features above show.
