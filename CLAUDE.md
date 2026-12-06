# Working on BLACKWATER

Bad Ideas Works. Tom is the founder/designer; Sage (Claude) engineers; Noor (ChatGPT) co-designs.
Studio motto #001: *code shall remain understandable to whichever AI inherits this mess.*

## Fixed choices
* Godot **4.7.2**, **C#** (.NET 8), **Forward+**, Jolt physics. Single player. Design: `docs/Blackwater.md`.
* The whole game is built in code from `Game/Main.cs` (no hand-made scenes). Designer data lives in `data/*.json`.
* External repos are sources, never modified: BadCharacters (NPC GLBs via its CLI), River (water shader, player-on-raft
  approach), JustBad vegetation packs (trees), NoorVox (voices). Keep Blackwater self-contained.
* Tom's priorities: atmosphere (lighting, fog, sound) and the Choo-Choo-Charles-like loop. Ask Tom before big artistic
  changes (looks, palettes, tone); decide technical things yourself and note them in `docs/DECISIONS.md`.

## Checks
* Headless: `dotnet run --project Tests/Core.Tests -c Release` (terrain vs the map, quest/dialogue data consistency,
  plays the main story through on paper, save round-trip). `-- --map out.raw` dumps a top-down terrain image.
* In the engine (needs a GPU; a window opens briefly):
  * `tools/capture.sh "name@x,y,z>tx,ty,tz@hour;..."` → `captures/name.png` (add `--creature=x,y,z` by hand to pose the Miremaw)
  * `tools/test.sh drive|encounter|talk|ui` → scripted play-throughs, `TEST` log lines + screenshots
* Godot rejects `return` in `fragment()`; grep logs for `SHADER ERROR` after shader edits.
* Windows Python writes CRLF unless `newline=''` is passed; git normalises (`.gitattributes`), harmless.

## Layout
* `Game/Core/` — pure C#: `WorldData` (map trace), `TerrainField` (height grid from it), `GameData` (quests, npcs,
  boat), `GameProgress` (the save + quest/upgrade/dialogue rules), `Waves` (mirror of the water shader's swell).
* `Game/World/` — terrain chunks, `Water` (+ ripple disturbances), `Vegetation` (streamed MultiMesh, per-instance LOD),
  `Settlements` (every place built from boxes via `Kit`; registers spots house/shed/dock/yard/wreck),
  `EnvironmentRig` (sky, sun/moon, fog, mist volume, weather, lightning), `Interactable`/`Pickup`.
* `Game/Boat/` — `Boat` (rigid body + walkable deck, throttle, rudder, mooring, visible upgrades), `Turret` (6 weapons, heat).
* `Game/Player/` — first person; child of the boat while on deck (River's trick); stations wheel/gun.
* `Game/Creature/` — `Miremaw` (segment-chain body, limbs, hitboxes on layer 5), `Director` (roam/stalk/charge/attack/
  retreat/intro/boss, dread, safe zones around settlements with people).
* `Game/Npc/` — `Npc` (BadCharacters GLB, anims, markers), `DialogueRunner` (subtitles, NoorVox clips, choices).
* `Game/UI/Ui.cs` — every screen. `Game/Audio/` — `Sfx` (loading/looping), `AudioDirector` (ambience, silence, music).
* `Game/GameFlow.cs` — pickups, quest objects, notes, discovery, saves, death/sinking.

## Physics layers
1 ground + buildings · 2 boat hull · 3 (value 4) boat deck · 4 (value 8) player · 5 (value 16) creature hitboxes ·
7 (value 64) interactables (areas). Hull never collides with deck/player.

## Voice lines
Line ids are `<npc>_<section>_<n>` from `data/npcs.json` (rules in its `_readme`). The game plays
`Assets/Voice/<lineId>.wav` if present. Re-export the NoorVox inputs with `python tools/export_voice_lines.py`
after editing dialogue (ids shift if you insert lines mid-conversation).

## Dev log
`devlog/` is the public dev log (The Blackwater Bugle). **No technical talk** (Tom's brief). See `devlog/README.md`.
