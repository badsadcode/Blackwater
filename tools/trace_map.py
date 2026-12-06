"""Blackwater's geography, traced by hand from docs/Blackwater.png -> data/world.json.

Coordinates below are pixels on the map half of the image scaled to 1170 x 1536 (see map_px()).
The world is 4 x 4 km, centred on (0, 0): x east, z south (Godot: north is -Z), metres.
Edit the traces here, re-run `python tools/trace_map.py`, and the game picks up data/world.json.
"""
import json, pathlib

def map_px(x, y):
    return [round((x - 30) * 4000 / 1110 - 2000, 1), round((y - 30) * 4000 / 1470 - 2000, 1)]

# (id, width m, depth m, points px). Main route: wide and deep (the Miremaw hunts there). Side canals: narrow.
CHANNELS = [
    ("delta_run",     60, 7, [(700,1330),(728,1262),(735,1210),(690,1165),(610,1135),(585,1090),(595,1020),(650,955),(728,885),(790,840),(812,790),(790,745),(755,708)]),
    ("fishery_link",  50, 6, [(755,708),(700,690),(640,740),(546,752),(460,735),(410,745)]),
    ("plantation_s",  45, 6, [(410,745),(360,720),(300,710),(220,715),(160,690),(130,652)]),
    ("plantation_n",  45, 6, [(130,652),(70,610),(55,545),(95,505),(190,480),(290,465),(366,442),(430,470),(490,490),(545,465),(570,430),(555,390),(534,368)]),
    ("north_run",     55, 7, [(534,368),(590,320),(683,287),(760,295),(860,300),(925,330),(981,380)]),
    ("east_run",      50, 6, [(981,380),(1000,430),(960,470),(900,500),(870,545),(880,600),(895,640),(840,670),(790,700),(755,708)]),
    ("town_north",    35, 5, [(545,465),(580,520),(610,560),(660,565),(720,560),(770,585),(800,640),(790,700)]),
    ("lighthouse_cut",22, 4, [(720,560),(730,515),(760,470)]),
    ("warden_cut",    35, 5, [(410,745),(400,800),(425,860),(470,930),(500,990),(545,1030),(585,1090)]),
    ("church_cut",    25, 4, [(300,710),(325,760),(315,810),(270,860),(200,910),(120,960),(50,1000)]),
    ("logging_arm",   25, 4, [(534,368),(515,320),(490,270),(440,225),(360,225),(300,265)]),
    ("research_arm",  20, 3, [(683,287),(700,240),(760,215),(860,230),(930,215)]),
    ("lagoon_cut",    30, 4, [(1000,430),(1060,440),(1120,470)]),
    ("lab_canal",     22, 4, [(812,790),(870,830),(940,870),(990,895)]),
    ("mine_canal",    22, 4, [(735,1215),(790,1245),(850,1285),(895,1300)]),
    ("west_bog",      20, 3, [(55,545),(40,700),(70,820),(120,960)]),
]
# Open water: (id, centre px, radius px x/y, depth m)
LAKES = [
    ("delta_bay",   (560,1440), (300,95), 6),
    ("delta_pool",  (745,1335), (65,45), 6),
    ("east_lagoon", (1110,480), (55,60), 5),
    ("north_pond",  (960,215), (45,30), 3),
    ("bog_pond",    (110,1000), (70,45), 3),
]
# Points of interest: building centre px, dock px, the NPC who lives there.
POIS = [
    ("delta_outpost",  "Delta Outpost",     (640,1250), (728,1262), "earl_boggins"),
    ("wardens_station","Warden's Station",  (430,960),  (500,990),  "sheriff_pickett"),
    ("church_ruins",   "Church Ruins",      (240,790),  (318,800),  "sister_agnes"),
    ("plantation",     "Old Plantation",    (245,580),  (130,652),  "milton_graves"),
    ("cypress_town",   "Cypress Town",      (575,640),  (546,752),  "mabel_rook"),
    ("fishery",        "Fishery",           (745,800),  (790,840),  "delilah_crowe"),
    ("sawmill",        "Sawmill",           (960,615),  (895,640),  "walter_mcgraw"),
    ("north_docks",    "North Docks",       (1020,330), (981,380),  "vernon"),
    ("logging_camp",   "Logging Camp",      (385,370),  (366,442),  "buck_hensley"),
    ("lighthouse",     "Old Lighthouse",    (790,400),  (760,470),  "old_lenny"),
    ("research",       "Research Facility", (745,190),  (683,287),  "dr_finch"),
    ("marsh_lab",      "Marsh Laboratory",  (1050,880), (990,895),  None),
    ("mine",           "Abandoned Mine",    (975,1265), (895,1300), None),
]
THREAT = [("threat_southeast", (1010,1080), 160)]   # the red-hatched zone

def pull_in(c, d, max_dist=85.0):
    """Map icons sit far from their dock circles; in 3D the settlement must be a short walk from its dock."""
    dx, dz = c[0] - d[0], c[1] - d[1]
    l = (dx * dx + dz * dz) ** 0.5
    if l <= max_dist: return c
    return [round(d[0] + dx / l * max_dist, 1), round(d[1] + dz / l * max_dist, 1)]

world = {
    "size": 4000, "waterLevel": 0.0,
    "channels": [{"id": i, "width": w, "depth": d, "points": [map_px(*p) for p in pts]} for i, w, d, pts in CHANNELS],
    "lakes": [{"id": i, "centre": map_px(*c), "radius": [r[0] * 4000 / 1110, r[1] * 4000 / 1470], "depth": d} for i, c, r, d in LAKES],
    "pois": [{"id": i, "name": n, "centre": pull_in(map_px(*c), map_px(*d)), "dock": map_px(*d), "npc": npc} for i, n, c, d, npc in POIS],
    "threatZones": [{"id": i, "centre": map_px(*c), "radius": r * 3.2} for i, c, r in THREAT],
    "start": {"poi": "delta_outpost"},
}
out = pathlib.Path(__file__).resolve().parent.parent / "data" / "world.json"
out.write_text(json.dumps(world, indent=1))
print("wrote", out)
