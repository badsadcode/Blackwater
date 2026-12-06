"""Writes one BadCharacters faction file per Blackwater NPC (one role, every slot pinned).

BadCharacters is used as-is (never modified): `generate_npcs.ps1` feeds these files to its CLI.
Edit a character here, re-run this script, then re-run generate_npcs.ps1.
"""
import json, pathlib

# id: (label, woman, height, skin, hair colour, slots, palette, accents, patterns)
NPCS = {
  "earl_boggins":   ("Earl Boggins", 0, 1.64, "#e0b090", "#c8c4bc",
      dict(hair="messy", beard="full", head="flatcap", top="jacket", bottom="cargo", feet="boots", hands="gloves", belt="utility", mask="none", armor="none", back="none", neck="scarf", prop="none"),
      ["#5a4a32", "#4a4a3a"], ["#7a3a22"], {"top": {"grime": 1}, "bottom": {"patched": 1}}),
  "sheriff_pickett": ("Sheriff Dwayne Pickett", 0, 1.82, "#d29b74", "#3a2a1a",
      dict(hair="short", beard="mustache", head="slouch", top="longsleeve", armor="waistcoat", bottom="pants", feet="tallboots", belt="belt", hands="none", mask="none", back="none", neck="none", prop="none"),
      ["#b89a64", "#6a5232"], ["#c8a040"], {"top": {"solid": 1}}),
  "sister_agnes":   ("Sister Agnes", 1, 1.56, "#ecc4a4", "#d8d8d8",
      dict(hair="none", beard="none", head="hood", top="robe", bottom="skirt", feet="boots", neck="scarf", hands="none", mask="none", armor="none", belt="sash", back="none", prop="none"),
      ["#16161a"], ["#e8e4da"], {"top": {"solid": 1}}),
  "walter_mcgraw":  ("Walter 'Two Fingers' McGraw", 0, 1.74, "#c68a64", "#6a4a2a",
      dict(hair="short", beard="stubble", head="hardhat", top="longsleeve", armor="hivis", bottom="cargo", feet="boots", hands="gloves", mask="goggles", belt="utility", back="none", neck="none", prop="none"),
      ["#3a4a5a", "#4a4a4a"], ["#e0b020"], {"top": {"grime": 1}, "bottom": {"grime": 1}}),
  "delilah_crowe":  ("Delilah Crowe", 1, 1.70, "#e8b896", "#a83a1a",
      dict(hair="ponytail", beard="none", head="boonie", top="jacket", bottom="pants", feet="tallboots", hands="gloves", mask="none", armor="vest", belt="belt", back="none", neck="none", prop="none"),
      ["#d8b020", "#3a4a3a"], ["#2a2a2a"], {"bottom": {"patched": 1}}),
  "milton_graves":  ("Milton Graves", 0, 1.70, "#e8c0a0", "#4a4038",
      dict(hair="messy", beard="goatee", head="bowler", top="longsleeve", armor="waistcoat", bottom="breeches", feet="tallboots", hands="none", mask="none", belt="none", back="rucksack", neck="scarf", prop="none"),
      ["#d8d0c0", "#3a2a22"], ["#6a2a2a"], {"top": {"grime": 1}}),
  "vernon":         ("Vernon", 0, 1.86, "#b57b55", "#1a1410",
      dict(hair="short", beard="stubble", head="bandana", top="duster", bottom="pants", feet="boots", mask="none", hands="none", armor="none", belt="belt", back="none", neck="none", prop="none"),
      ["#4a3a2a", "#2a2a2a"], ["#8a1a1a"], {"top": {"grime": 1}}),
  "clyde":          ("Clyde", 0, 1.60, "#e0b090", "#c88a3a",
      dict(hair="messy", beard="full", head="beanie", top="hoodie", bottom="cargo", feet="sneakers", mask="none", hands="none", armor="none", belt="none", back="backpack", neck="none", prop="none"),
      ["#4a5a3a", "#5a4a3a"], ["#c84a1a"], {"top": {"patched": 1}}),
  "dr_finch":       ("Dr. Penelope Finch", 1, 1.66, "#f0caa8", "#2a1a14",
      dict(hair="bun", beard="none", head="none", top="coat", bottom="pants", feet="sneakers", mask="goggles", hands="gloves", armor="none", belt="none", back="none", neck="none", prop="none"),
      ["#e8e8e4"], ["#3a6a8a"], {"top": {"grime": 1}}),
  "old_lenny":      ("Old Man Lenny", 0, 1.62, "#d8a888", "#eeeeea",
      dict(hair="long", beard="full", head="peaked", top="greatcoat", bottom="pants", feet="boots", mask="none", hands="none", armor="none", belt="none", back="none", neck="scarf", prop="none"),
      ["#1e2a3e", "#2a2a30"], ["#c8a040"], {"top": {"patched": 1}}),
  "buck_hensley":   ("Buck Hensley", 0, 1.92, "#d8a07a", "#5a2a14",
      dict(hair="short", beard="full", head="beanie", top="longsleeve", bottom="pants", feet="boots", hands="gloves", mask="none", armor="none", belt="belt", back="none", neck="none", prop="none"),
      ["#9a1e1e", "#2a3a5a"], ["#1a1a1a"], {"top": {"plaid": 1}}),
  "mabel_rook":     ("Mabel Rook", 1, 1.62, "#c68a64", "#5a5048",
      dict(hair="bun", beard="none", head="none", top="longsleeve", armor="waistcoat", bottom="skirt", feet="boots", hands="none", mask="none", belt="belt", back="none", neck="scarf", prop="none"),
      ["#5a6a5a", "#3a2a22"], ["#a87a3a"], {}),
  # Background townsfolk (Cypress Town, docks, camp): rolled, not pinned.
  "townsfolk":      ("Blackwater locals", 0.4, 1.70, None, None, None,
      ["#4a4a3a", "#5a4a32", "#3a4a4a", "#6a5a42"], ["#7a3a22", "#3a3a3a"], {"top": {"grime": 2, "patched": 1, "solid": 1}}),
}

out = pathlib.Path(__file__).parent / "factions"
out.mkdir(exist_ok=True)
for npc_id, (label, woman, h, skin, hair, slots, pal, acc, pat) in NPCS.items():
    f = {"label": label, "blurb": "Blackwater NPC", "base": "survivor" if slots is None else "casual",
         "women": woman, "height": [h, h + 0.001] if slots else [1.55, 1.9],
         "palette": pal, "accents": acc, "patterns": pat, "weaponStyles": [],
         "roles": [{"id": "npc", "label": label, "weight": 1}]}
    if slots:
        f["slots"] = {k: {v: 1} for k, v in slots.items()}
        f["skins"] = [skin]; f["hairColors"] = [hair]
    else:
        f["skins"] = ["#f0caa8", "#e0b090", "#c68a64", "#a8704a", "#7a4e32"]
        f["hairColors"] = ["#1a1410", "#3a2a1a", "#6a4a2a", "#8a8070", "#c8c4bc"]
    (out / f"{npc_id}.badfaction.json").write_text(json.dumps(
        {"format": "badcharacters-faction", "version": 1, "id": f"bw_{npc_id}", "faction": f}, indent=2))
print("wrote", len(NPCS), "faction files to", out)
