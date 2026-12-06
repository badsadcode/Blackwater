# Decisions

* **D1 Engine and structure.** Godot 4.7.2 C# Forward+ as the design says; everything built in code like River, so an
  AI can read the whole game top-down from `Main.cs`.
* **D2 Geography.** `tools/trace_map.py` traces Tom's map into `data/world.json` (channels as polylines with width and
  depth, lakes, places, docks). The map's icons sit far from their dock circles at 4 km scale, so each settlement is
  pulled to within 85 m of its dock. Terrain = lumpy swamp land with flooded hollows, channels carved by a meandering
  bowl, settlement pads that never fill navigable channels.
* **D3 Water.** Still water at y = 0 (a swamp doesn't flow), so River's flow-field machinery is dropped; its light model
  (refraction + absorption + own SSR + fresnel) is kept with tannin-black colours. New: ring-ripple disturbances
  (wakes, the creature, bullets) and rain rings. `Core/Waves.cs` mirrors the shader's swell for buoyancy.
* **D4 Boat.** RigidBody with per-point buoyancy and keel-aligned drag; deck is an AnimatableBody child; the player is
  reparented to the boat on deck (River). Throttle is a persistent setting (design §7). Moored = held still at neutral
  near a dock.
* **D5 Creature.** One persistent Miremaw; a segment chain following the head's trail (cheap, reads well in fog).
  Encounters come from a threat meter (open water, night, red zones, engine noise) plus noise investigation; it
  retreats after enough damage and returns angrier (`CreatureWounds`). Settlements with people are safe zones.
* **D6 Trees.** Light edition of the JustBad packs (LOD0–2), git-ignored like River's D18; per-instance LOD by
  refilling MultiMesh buffers as the camera moves (Godot's visibility ranges are per node, too coarse).
* **D7 NPCs.** One BadCharacters faction file per NPC with every slot pinned (the CLI can't load a single recipe);
  BadCharacters itself is untouched. Chibi skin gets light subsurface scattering in game.
* **D8 Sound.** Synthesized placeholders (`tools/make_audio.py`), same file names for real recordings later.
  Ambience goes silent as dread rises: the warning sign the design asks for.
* **D9 Saves.** `GameProgress` is the save (JSON in user://). Loading reloads the scene from it. Autosaves skip
  moments when the creature is stalking or attacking.
