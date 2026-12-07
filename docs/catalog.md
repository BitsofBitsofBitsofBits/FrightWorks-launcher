# Game catalog (`games/catalog.json`)

The games the launcher's main screen lists, and what it needs before a game is installed: where its releases are,
what its installer and install folder are called, and what to say about it. Once a game is installed, its own profile
(`data/game.json` in the install, [game-profile.md](game-profile.md)) takes over for everything else.

The file is built into the launcher (`GameCatalog.BuiltIn`). At start the launcher also reads the copy on this repo's
`main` branch (`GameCatalog.RemoteUrl`) and keeps it in its data folder (`catalog.json`), so a change merged to `main`
reaches every launcher without a release: a game going from `comingSoon` to `available`, a new game, a new page. A
copy that doesn't parse is ignored. The launcher only reads the catalog: it never runs anything from it, and it only
downloads releases from the `repo` named there.

## Fields

`{ "games": [ ... ] }`, in the order the main screen lists them. Each game:

| Field | Required | What it is |
|---|---|---|
| `id` | yes | Short id (`no100f`): the selected game in `Launcher.toml`, the Linux install folder `games/<id>`, the game's small picture in the list (`art/games/<id>.png` in this repo, 128 px, built into the launcher; a game without one shows its initial). Unique. |
| `title` | yes | Full name ("FrightWorks: Night of 100 Frights"): used in questions and messages. |
| `shortTitle` | yes | The game's name in the list. |
| `sceneTitle` | yes | The game's title lines, kept in step with its profile's `sceneTitle` (the first line is the brand, the rest is the name over the game's pane on the home screen). |
| `status` | yes | `available` (Install offered once a release has a download for this system), `comingSoon` (Install offered only once a release exists; until then "Not out yet"), `planned` (never offered). |
| `repo` | yes | `owner/name` on GitHub: the latest release is looked up there (`releases/latest`). |
| `page` | no | The game's web page (the Project page tile opens it, else the repo). |
| `packId` | yes | The game's Velopack package id: the installer asset `<packId>-win-Setup.exe`, the install folder `%LOCALAPPDATA%\<packId>`. Must match the game's `installer.packId`. |
| `exePrefix` | yes | The game's exe names: the helper `<exePrefix>(.exe)` (or `<exePrefix>-Launcher` in an older release), the game `data/<exePrefix>-Game`. No spaces. Must match the game's `exePrefix`. |
| `about` | yes | One or two sentences under the game's tiles. |

## What a release needs

- **Windows**: `<packId>-win-Setup.exe` and Velopack's feed (`releases.win.json`, the full package and, after the
  first, a delta), as `vpk pack` writes them. The launcher runs the Setup.exe silently and updates with Velopack's
  update manager (deltas when it can).
- **Linux**: a `*-Linux-x64.tar.gz` holding one folder with the helper on top and the game in `data/`. The launcher
  unpacks it into its games folder (`$XDG_DATA_HOME/FrightWorks-Launcher/games/<id>`), removes the portable marker so
  the player's files go to the game's own `$XDG_DATA_HOME` folder, and replaces the folder on each update.
- **Both**: `data/game.json` (and `data/achievements.inc` when the profile names an achievement list) in the package.

## Testing without GitHub

`FRIGHTWORKS_GAMES_SOURCE=<folder>` replaces GitHub for game installs and updates: `<folder>/<id>/` holds what a
release would (a `vpk pack` output folder on Windows, the `.tar.gz` on Linux). With it set the launcher also skips
reading the catalog from `main`. `tests/library` uses it for a real install, update and uninstall
(`--velopack <vpk.exe>`).
