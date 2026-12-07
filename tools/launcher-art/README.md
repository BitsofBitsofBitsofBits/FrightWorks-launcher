# Scene art scripts (kept for later)

These scripts built the art of the launcher's old main screen, a haunted mansion whose signs were the menu. That
screen and its pictures were removed in v2.1.0 (commit `2b81562`), so nothing in the launcher uses their output now.
They are kept in case a scene comes back. They came from FrightWorks-no100f (`tools/launcher-art/`), where the
launcher lived until v2.0.0, and are unchanged apart from the icon paths in `make_launcher_art.py`'s description.

| Script | What it made |
| --- | --- |
| `make_launcher_art.py` | First version of the scene: `mansion.png`, `dog.png`, `ghost.png`, `mansion.json`. With `--icon`, the app icon (still used, see below) |
| `draw_bars.py` | The window bars of the house concept as straight lines; run before `make_mansion_v2.py` |
| `make_mansion_v2.py` | Second version of the scene: `mansion.png`, `mansion.json`, `background.png` |
| `smooth_glass.py` | Smooth edges for the window cut-outs; run after `make_mansion_v2.py` |
| `sprites.py` | Fog and cloud sprites cut out of a sheet |
| `beam.py` | The lighthouse beam and flare |

The scene scripts need numpy and Pillow, and concept pictures that are not in git. Give the output folder and the
picture paths yourself: the defaults (`launcher/art/...`) are from the time the launcher was a folder of the game's
repo. The last pictures they made are in this repo's history, under `art/` before `2b81562`.

## The app icon

`python tools/launcher-art/make_launcher_art.py --icon <icon.png> <file.ico> [...]` writes a square picture as an
`.ico` with every size Windows asks for. It made `frightworks.ico` here and the game's own copy in FrightWorks-no100f
(`wiicompiled/runtime/assets/icon/frightworks.ico`).
