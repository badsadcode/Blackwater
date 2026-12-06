# BLACKWATER

*Something in the water is hungry. The locals recommend not thinking about it.*

A first-person swamp horror adventure by **Bad Ideas Works**. Take Earl's mostly-waterproof riverboat, help the
strange little people of Blackwater County, collect scrap, upgrade the boat into a monster-hunting machine, and
survive **the Miremaw** until you're ready to end it at the Marsh Laboratory.

Design: [`docs/Blackwater.md`](docs/Blackwater.md) · Map: [`docs/Blackwater.png`](docs/Blackwater.png) · Dev log: [`devlog/`](devlog/)

## Run it

**Double-click `Play Blackwater.bat`.** It builds the game and starts it (first run also imports assets and copies the
trees). `Open in Godot Editor.bat` opens the project. If Godot moves, edit the `GODOT=` line in both files.

The long way:

* Godot **4.7.2 .NET** (`D:\GODOT472\...`), .NET SDK 8+. Open `project.godot` and press Play, or:
  `dotnet build Blackwater.csproj` then run Godot with `--path .`
* First time on a new machine: copy the trees in with `tools/import_trees.ps1` (they're kept out of git, like River's).
  Without them the game draws placeholder trunks.

## Controls

| | |
|---|---|
| Move / run / crouch / jump | WASD · Shift · Ctrl or C · Space |
| Use, talk, take the wheel / gun / workbench | E |
| Flashlight | F |
| **At the wheel** | W/S throttle up/down (it stays set when you leave!) · A/D steer · Space stop · H horn · L lights · E leave |
| **At the gun** | mouse aim · LMB fire · mouse wheel or 1–6 change weapon · E leave |
| Map · track next quest · menu | M · J · Esc |
| Dialogue | E/click continue · Tab skip · 1/2 choose |
| Debug builds | F1 fly camera · F2 +2 h · F3 weather · F4 +100 scrap · F5 quicksave · F9 quickload |

## Where things are

| | |
|---|---|
| `data/` | everything a designer edits: `world.json` (map trace), `quests.json`, `npcs.json` (all dialogue), `boat.json` (upgrades, weapons) |
| `Game/` | the game, built in code (see `CLAUDE.md`) |
| `Assets/Characters` | chibi NPCs from **BadCharacters** — regenerate with `tools/characters/generate_npcs.ps1` |
| `Assets/Audio` | synthesized placeholder sounds — `tools/make_audio.py`; drop in a real recording with the same name to replace one |
| `Assets/Voice` | NoorVox clips `<lineId>.wav` — see `voice/README.md`. Missing clips = subtitles only |
| `voice/` | the NoorVox kit: dialogue CSV/JSON, casting sheet, one-shot generate script |
| `tools/` | map tracer, NPC + tree importers, sound synth, capture and test scripts |

## Credits

Water rendering adapted from **River** (badsadcode/river). Characters: **BadCharacters** (chibi style).
Trees: the **JustBad** vegetation packs. Voices (soon): **NoorVox**. Built by Tom, Sage and Noor.
