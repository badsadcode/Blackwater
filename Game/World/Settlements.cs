using System;
using System.Collections.Generic;
using Blackwater.Core;
using Godot;

namespace Blackwater.World;

/// <summary>Named places inside each settlement (where quest items, notes and switches go).</summary>
public sealed class Spots
{
    readonly Dictionary<string, Vector3> _p = new();
    public void Set(string poi, string spot, Vector3 at) => _p[poi + ":" + spot] = at;
    public Vector3 Get(string poi, string spot) => _p.TryGetValue(poi + ":" + spot, out var v) ? v : Vector3.Zero;
    public bool Has(string poi, string spot) => _p.ContainsKey(poi + ":" + spot);
}

/// <summary>
/// Builds every point of interest from code: a dock out to the boat basin, the place's signature building(s)
/// (matching the map: stilt shacks, watchtowers, the church ruin, the plantation house, the lighthouse, concrete
/// labs, the mine), a shed, a wreck on the shore, lamps, scrap. Registers the five spots every settlement has:
/// house, shed, dock, yard, wreck. Returns where each NPC should stand.
/// </summary>
public sealed class Settlements
{
    readonly Node3D _root;
    readonly TerrainField _f;
    readonly WorldData _w;
    public readonly Spots Spots = new();
    public readonly Dictionary<string, (Vector3 pos, float yaw)> NpcStands = new();
    public readonly List<(Vector3 pos, float yaw, string poi)> LocalStands = new();
    public readonly List<(string id, Vector3 pos, int value)> ScrapSites = new();
    public readonly Dictionary<string, (Vector3 pos, float yaw)> Moorings = new();   // where the boat sits at each dock
    readonly RandomNumberGenerator _rng = new();

    public Settlements(Node3D root, TerrainField f, WorldData w) { _root = root; _f = f; _w = w; _rng.Seed = 777; }

    float G(float x, float z) => _f.HeightAt(x, z);
    float G(Vector3 p) => _f.HeightAt(p.X, p.Z);

    public void BuildAll()
    {
        foreach (var poi in _w.Pois) BuildPoi(poi);
        ScatterWildScrap();
    }

    // ------------------------------------------------------------------ pieces

    /// <summary>A plank dock from the shore to the boat basin, on posts, with a lamp at the end.</summary>
    Vector3 Dock(WorldData.Poi p, out float yaw)
    {
        var (sx, sz) = _f.ShorePointToward(p);
        var shore = new Vector3(sx, 0, sz);
        var end = new Vector3(p.DockX, 0, p.DockZ);
        var dir = (end - shore); dir.Y = 0;
        float len = MathF.Max(dir.Length(), 8f);
        dir = dir.Normalized();
        // Start a few metres up the bank, end at the basin.
        var a = shore - dir * 6f; var b = shore + dir * MathF.Min(len, 40f);
        yaw = Mathf.Atan2(dir.X, dir.Z);
        float deckY = 0.85f;
        var mid = (a + b) * 0.5f;
        float l = a.DistanceTo(b);
        var kit = Kit.Static(_root, new Vector3(mid.X, 0, mid.Z), yaw, $"Dock_{p.Id}");
        var wood = Mats.Wood(0.8f);
        kit.Box(new Vector3(0, deckY, 0), new Vector3(2.6f, 0.12f, l), wood);
        // Ramp from the bank onto the dock.
        float bankY = G(a);
        if (bankY > -0.5f)
        {
            float rise = deckY - bankY;
            kit.Box(new Vector3(0, (deckY + bankY) * 0.5f, -l * 0.5f - 2f), new Vector3(2.6f, 0.12f, MathF.Sqrt(16f + rise * rise)), wood, true, new Vector3(Mathf.RadToDeg(MathF.Atan2(rise, 4f)), 0, 0));
        }
        var post = Mats.DarkWood(0.9f);
        for (float t = -l * 0.5f; t <= l * 0.5f; t += 3f)
            foreach (float s in new[] { -1.2f, 1.2f })
            {
                kit.Cyl(new Vector3(s, deckY - 2.2f, t), 0.13f, 4.8f, post, true);
            }
        // End platform where the boat ties up.
        kit.Box(new Vector3(0, deckY, l * 0.5f + 2.5f), new Vector3(6f, 0.12f, 5f), wood);
        foreach (var (x, z) in new[] { (-2.8f, 0.4f), (2.8f, 0.4f), (-2.8f, 4.8f), (2.8f, 4.8f) })
            kit.Cyl(new Vector3(x, deckY - 1.8f, l * 0.5f + z), 0.16f, 5.4f, post, true);
        // Bollards and a lamp post.
        kit.Cyl(new Vector3(2.5f, deckY + 0.3f, l * 0.5f + 4.4f), 0.12f, 0.5f, Mats.Rust(new Color(0.2f, 0.2f, 0.2f)), false);
        kit.Cyl(new Vector3(-2.6f, deckY + 1.5f, l * 0.5f + 0.6f), 0.07f, 3f, post, true);
        kit.Lamp(new Vector3(-2.6f, deckY + 3f, l * 0.5f + 0.9f), new Color(1f, 0.7f, 0.38f), 1.6f, 14f, false);
        var endWorld = kit.Root.ToGlobal(new Vector3(0, deckY + 0.1f, l * 0.5f + 2.5f));
        if (p.Npc != null || p.Id == "marsh_lab")
            Floodlight(kit.Root.ToGlobal(new Vector3(2.7f, 0, l * 0.5f + 0.4f)), kit.Root.ToGlobal(new Vector3(0, 0, l * 0.5f + 4f)), true, $"DockFlood_{p.Id}", 6.5f, p.Id == "marsh_lab");
        // The boat moors alongside the platform's right side, parallel to the dock.
        // The boat moors side-on in front of the end platform, pointing along the channel (whichever way is
        // deeper further on), so you can drive straight off.
        var right = new Vector3(dir.Z, 0, -dir.X);
        var moor = endWorld + dir * (2.5f + Blackwater.Boat.Boat.Beam * 0.5f + 0.15f); moor.Y = 0.6f;   // hull against the platform edge
        float Depth(Vector3 d) { float s = 0; for (int k = 1; k <= 6; k++) s += MathF.Min(0f, G(moor + d * k * 10f)); return s; }
        var along = Depth(right) < Depth(-right) ? right : -right;
        Moorings[p.Id] = (moor, Mathf.Atan2(-along.X, -along.Z));
        Spots.Set(p.Id, "dock", endWorld);
        return endWorld;
    }

    /// <summary>A cabin with a doorway in its front (+z) wall, windows, a pitched roof, a lamp inside.</summary>
    Vector3 Cabin(Vector3 at, float yaw, float w, float d, float h, Material wall, Material roof, bool stilts = false, bool lit = true, string name = "Cabin", float doorW = 1.2f)
    {
        float ground = G(at);
        float floorY = stilts ? MathF.Max(ground, 0f) + 1.1f : ground + 0.15f;
        var kit = Kit.Static(_root, new Vector3(at.X, floorY, at.Z), yaw, name);
        float t = 0.14f;
        kit.Box(new Vector3(0, -0.07f, 0), new Vector3(w, 0.14f, d), Mats.Wood(0.7f));
        kit.Box(new Vector3(0, h * 0.5f, -d * 0.5f), new Vector3(w, h, t), wall);
        kit.Box(new Vector3(-w * 0.5f, h * 0.5f, 0), new Vector3(t, h, d), wall);
        kit.Box(new Vector3(w * 0.5f, h * 0.5f, 0), new Vector3(t, h, d), wall);
        float side = (w - doorW) * 0.5f;
        kit.Box(new Vector3(-(doorW + side) * 0.5f, h * 0.5f, d * 0.5f), new Vector3(side, h, t), wall);
        kit.Box(new Vector3((doorW + side) * 0.5f, h * 0.5f, d * 0.5f), new Vector3(side, h, t), wall);
        kit.Box(new Vector3(0, h - 0.25f, d * 0.5f), new Vector3(doorW, 0.5f, t), wall);
        // Gable roof along x.
        float pitch = 28f, half = w * 0.5f + 0.4f, slab = half / MathF.Cos(Mathf.DegToRad(pitch));
        float rise = MathF.Tan(Mathf.DegToRad(pitch)) * half * 0.5f;
        kit.Box(new Vector3(-half * 0.5f, h + rise, 0), new Vector3(slab, 0.1f, d + 0.6f), roof, true, new Vector3(0, 0, pitch));
        kit.Box(new Vector3(half * 0.5f, h + rise, 0), new Vector3(slab, 0.1f, d + 0.6f), roof, true, new Vector3(0, 0, -pitch));
        kit.Box(new Vector3(0, h + 0.05f, 0), new Vector3(w, 0.06f, d), Mats.DarkWood(), false);    // ceiling
        // Windows: warm glow if someone lives here, black if not.
        // Windows: real glass with a room behind it (lit by a lamp if someone lives here, dark if not).
        var sidePane = Mats.GlassPane(new Vector2(0.8f, 0.75f), true, lit ? 1f : 0f, new Vector2(2, 2), 0.035f, 0.6f);
        var frontPane = Mats.GlassPane(new Vector2(0.7f, 0.75f), true, lit ? 1f : 0f, new Vector2(2, 2), 0.035f, 0.6f);
        foreach (float s in new[] { -1f, 1f })
        {
            kit.Pane(new Vector3(s * (w * 0.5f + 0.075f), h * 0.55f, 0), new Vector2(0.8f, 0.75f), s * 90f, sidePane);
            kit.Pane(new Vector3(s * w * 0.28f, h * 0.55f, d * 0.5f + 0.075f), new Vector2(0.7f, 0.75f), 0f, frontPane);
        }
        if (lit) kit.Lamp(new Vector3(0, h - 0.4f, 0), new Color(1f, 0.66f, 0.34f), 1.1f, Math.Max(w, d) + 3f, true);
        if (stilts)
            foreach (var (x, z) in new[] { (-w * 0.5f, -d * 0.5f), (w * 0.5f, -d * 0.5f), (-w * 0.5f, d * 0.5f), (w * 0.5f, d * 0.5f), (0f, d * 0.5f), (0f, -d * 0.5f) })
                kit.Cyl(new Vector3(x, -2f, z), 0.15f, 4f, Mats.DarkWood(0.9f), true);
        if (stilts && floorY - ground > 0.5f)
        {
            // Steps up to the door.
            float drop = floorY - MathF.Max(ground, -0.2f);
            kit.Box(new Vector3(0, -drop * 0.5f, d * 0.5f + 1.4f), new Vector3(1.2f, 0.1f, MathF.Sqrt(2.6f * 2.6f + drop * drop)), Mats.Wood(0.8f), true, new Vector3(-Mathf.RadToDeg(MathF.Atan2(drop, 2.6f)), 0, 0));
        }
        return kit.Root.ToGlobal(new Vector3(0, 0.1f, -d * 0.15f));
    }

    /// <summary>
    /// A floodlight on a pole: a sodium-warm lamp head aimed at <paramref name="aim"/>, visible beam in the mist,
    /// switched on at dusk (group "night_lights"). Shadows only where asked (they cost).
    /// </summary>
    void Floodlight(Vector3 at, Vector3 aim, bool shadows, string name, float height = 7f, bool flicker = false)
    {
        float g = MathF.Max(G(at), 0f);
        var kit = Kit.Static(_root, new Vector3(at.X, g, at.Z), 0f, name);
        var steel = Mats.Rust(new Color(0.22f, 0.22f, 0.2f), 0.7f);
        kit.Cyl(new Vector3(0, height * 0.5f, 0), 0.09f, height, steel, true);
        kit.Box(new Vector3(0, height - 0.1f, 0), new Vector3(0.9f, 0.08f, 0.08f), steel, false).CastShadow = GeometryInstance3D.ShadowCastingSetting.Off;
        var top = kit.Root.ToGlobal(new Vector3(0, height, 0));
        var head = new Node3D { Name = "FloodHead" };
        kit.Root.AddChild(head);
        head.GlobalPosition = top;
        var target = aim with { Y = MathF.Max(G(aim), 0f) };
        if ((target - top).LengthSquared() > 0.1f) head.LookAt(target, Vector3.Up);
        // The housing must not cast shadows: the light sits inside it and would shadow its own beam.
        head.AddChild(new MeshInstance3D { Mesh = new BoxMesh { Size = new Vector3(0.55f, 0.4f, 0.3f) }, MaterialOverride = steel, Position = new Vector3(0, 0, 0.12f), CastShadow = GeometryInstance3D.ShadowCastingSetting.Off });
        var lit = new Node3D { Name = "Lit" };
        lit.AddToGroup("night_lights");
        head.AddChild(lit);
        lit.AddChild(new MeshInstance3D { Mesh = new BoxMesh { Size = new Vector3(0.45f, 0.3f, 0.02f) }, MaterialOverride = Mats.Glow(new Color(1f, 0.8f, 0.55f), 6f), Position = new Vector3(0, 0, -0.04f), CastShadow = GeometryInstance3D.ShadowCastingSetting.Off });
        var spot = new SpotLight3D
        {
            LightColor = new Color(1f, 0.8f, 0.56f), LightEnergy = 14f, SpotRange = 45f, Position = new Vector3(0, 0, -0.1f), SpotAngle = 38f, SpotAngleAttenuation = 0.8f,
            ShadowEnabled = shadows, LightVolumetricFogEnergy = 2.2f, DistanceFadeEnabled = true, DistanceFadeBegin = 220f, DistanceFadeLength = 60f,
        };
        lit.AddChild(spot);
        if (flicker) spot.AddToGroup("flicker");
    }

    Vector3 FrontOf(Vector3 centre, float yaw, float dist) => centre + new Vector3(MathF.Sin(yaw), 0, MathF.Cos(yaw)) * dist;

    void Tower(Vector3 at, float height, float top, string name)
    {
        float g = G(at);
        var kit = Kit.Static(_root, new Vector3(at.X, g, at.Z), 0, name);
        var wood = Mats.DarkWood(0.85f);
        foreach (var (x, z) in new[] { (-1.6f, -1.6f), (1.6f, -1.6f), (-1.6f, 1.6f), (1.6f, 1.6f) })
            kit.Box(new Vector3(x * 0.8f, height * 0.5f, z * 0.8f), new Vector3(0.22f, height, 0.22f), wood, true, new Vector3(-z * 2f, 0, x * 2f));
        for (float y = 3f; y < height; y += 3f)
        {
            kit.Box(new Vector3(0, y, -1.3f), new Vector3(2.8f, 0.12f, 0.12f), wood, false);
            kit.Box(new Vector3(0, y, 1.3f), new Vector3(2.8f, 0.12f, 0.12f), wood, false);
        }
        kit.Box(new Vector3(0, height, 0), new Vector3(top, 0.15f, top), Mats.Wood(0.8f));
        kit.Box(new Vector3(0, height + 0.6f, top * 0.5f), new Vector3(top, 1.0f, 0.1f), wood);
        kit.Box(new Vector3(0, height + 0.6f, -top * 0.5f), new Vector3(top, 1.0f, 0.1f), wood);
        kit.Box(new Vector3(top * 0.5f, height + 0.6f, 0), new Vector3(0.1f, 1.0f, top), wood);
        kit.Box(new Vector3(-top * 0.5f, height + 0.6f, 0), new Vector3(0.1f, 1.0f, top), wood);
        kit.Box(new Vector3(0, height + 2.6f, 0), new Vector3(top + 0.6f, 0.12f, top + 0.6f), Mats.TinRoof(), false);
        foreach (var (x, z) in new[] { (-1f, -1f), (1f, -1f), (-1f, 1f), (1f, 1f) })
            kit.Box(new Vector3(x * top * 0.48f, height + 1.6f, z * top * 0.48f), new Vector3(0.1f, 2f, 0.1f), wood, false);
        kit.Lamp(new Vector3(0, height + 2.2f, 0), new Color(1f, 0.7f, 0.4f), 1.4f, 10f, false);
    }

    /// <summary>A half-sunk boat on the shore. Returns a spot on its deck (reachable by wading).</summary>
    Vector3 Wreck(WorldData.Poi p)
    {
        var dock = new Vector3(p.DockX, 0, p.DockZ);
        Vector3 best = dock; float bestScore = 1e9f;
        for (int i = 0; i < 64; i++)
        {
            float a = i * Mathf.Tau / 64f;
            for (float r = 35f; r < 110f; r += 12f)
            {
                var c = dock + new Vector3(MathF.Cos(a), 0, MathF.Sin(a)) * r;
                float h = G(c);
                if (h < -0.7f || h > 0.25f) continue;
                float score = MathF.Abs(h + 0.3f) * 30f + MathF.Abs(r - 55f) * 0.3f;
                foreach (var q in _w.Pois) if (new Vector2(c.X - q.X, c.Z - q.Z).Length() < 45f) score += 1000f;
                if (score < bestScore) { bestScore = score; best = c; }
            }
        }
        float yaw = _rng.RandfRange(0, Mathf.Tau);
        float g = G(best);
        var kit = Kit.Static(_root, new Vector3(best.X, g - 0.2f, best.Z), yaw, $"Wreck_{p.Id}");
        var hull = Mats.Rust(new Color(0.25f, 0.3f, 0.32f), 0.95f);
        var tilt = new Vector3(_rng.RandfRange(-14, -8), 0, _rng.RandfRange(12, 22));
        var body = new Node3D { RotationDegrees = tilt };
        kit.Root.AddChild(body);
        kit.Box(new Vector3(0, 0.2f, 0), new Vector3(2.6f, 1.2f, 7f), hull, true, null, body);
        kit.Box(new Vector3(0, 0.85f, 0.2f), new Vector3(2.4f, 0.1f, 6.2f), Mats.Wood(1f), true, null, body);
        kit.Box(new Vector3(0, 1.5f, -1.6f), new Vector3(1.8f, 1.3f, 1.8f), Mats.Rust(new Color(0.5f, 0.48f, 0.4f), 1f), true, null, body);
        kit.Box(new Vector3(0.4f, 0.3f, 3.4f), new Vector3(1.6f, 0.9f, 0.8f), hull, true, new Vector3(0, 30, 0), body);
        return kit.Root.ToGlobal(body.Transform * new Vector3(0, 1.05f, 1.6f));
    }

    void Shed(Vector3 at, float yaw, string poi, bool lit = false)
    {
        var inside = Cabin(at, yaw, 3.2f, 3.0f, 2.4f, Mats.Wood(0.9f), Mats.TinRoof(0.9f), false, lit, $"Shed_{poi}", 1.0f);
        Spots.Set(poi, "shed", inside);
    }

    void Crates(Vector3 at, int n)
    {
        var kit = Kit.Static(_root, new Vector3(at.X, G(at), at.Z), _rng.RandfRange(0, 6), "Crates");
        for (int i = 0; i < n; i++)
        {
            float s = _rng.RandfRange(0.6f, 1.1f);
            kit.Box(new Vector3(_rng.RandfRange(-2f, 2f), s * 0.5f + (i % 3 == 2 ? 1f : 0f), _rng.RandfRange(-2f, 2f)), Vector3.One * s, Mats.Wood(0.8f), true, new Vector3(0, _rng.RandfRange(0, 90), 0));
        }
    }

    void Barrels(Vector3 at, int n)
    {
        var kit = Kit.Static(_root, new Vector3(at.X, G(at), at.Z), 0, "Barrels");
        for (int i = 0; i < n; i++)
            kit.Cyl(new Vector3(_rng.RandfRange(-1.5f, 1.5f), 0.45f, _rng.RandfRange(-1.5f, 1.5f)), 0.3f, 0.9f, Mats.Rust(new Color(_rng.RandfRange(0.2f, 0.5f), 0.15f, 0.1f), 0.9f), true);
    }

    void LogPile(Vector3 at, float yaw)
    {
        var kit = Kit.Static(_root, new Vector3(at.X, G(at), at.Z), yaw, "Logs");
        var bark = Mats.Get(Mats.Plain, new Color(0.25f, 0.18f, 0.12f), null, 0.8f);
        for (int row = 0; row < 3; row++)
            for (int i = 0; i < 4 - row; i++)
                kit.Cyl(new Vector3(i * 0.75f - (3 - row) * 0.37f, 0.36f + row * 0.62f, 0), 0.36f, 6f, bark, true, new Vector3(90, 0, 0), -1f, 10);
    }

    // ------------------------------------------------------------------ the places

    void BuildPoi(WorldData.Poi p)
    {
        var c = new Vector3(p.X, 0, p.Z);
        var dockEnd = Dock(p, out float dockYaw);
        // Face the main building's door towards the dock.
        var toDock = (dockEnd - c); toDock.Y = 0;
        float yaw = Mathf.Atan2(toDock.X, toDock.Z);
        var right = new Vector3(MathF.Cos(yaw), 0, -MathF.Sin(yaw));
        var fwd = new Vector3(MathF.Sin(yaw), 0, MathF.Cos(yaw));
        Vector3 house;
        var wood = Mats.Wood(0.75f);
        var paint = Mats.Get(Mats.Planks, new Color(0.55f, 0.53f, 0.47f), null, 0.85f);
        switch (p.Id)
        {
            case "delta_outpost":
                house = Cabin(c, yaw, 7f, 6f, 3f, wood, Mats.TinRoof(), true, true, "Outpost");
                Tower(c - right * 7f - fwd * 2f, 9f, 3.6f, "OutpostTower");
                Crates(c + right * 7f + fwd * 4f, 5); Barrels(c + right * 6f - fwd * 3f, 4);
                break;
            case "wardens_station":
                house = Cabin(c, yaw, 6f, 5f, 3f, Mats.Get(Mats.Planks, new Color(0.3f, 0.32f, 0.25f), null, 0.8f), Mats.TinRoof(), true, true, "Station");
                Tower(c + right * 8f, 14f, 4f, "WardenTower");
                Barrels(c - right * 6f + fwd * 3f, 3);
                break;
            case "church_ruins":
                house = Church(c, yaw);
                break;
            case "plantation":
                house = Plantation(c, yaw);
                break;
            case "cypress_town":
                house = Cabin(c, yaw, 8f, 6f, 3.2f, Mats.Get(Mats.Planks, new Color(0.45f, 0.3f, 0.2f), null, 0.6f), Mats.TinRoof(0.6f), false, true, "Store");
                Town(c, yaw, right, fwd);
                break;
            case "fishery":
                house = Cabin(c, yaw, 9f, 6f, 3.2f, Mats.Get(Mats.Planks, new Color(0.35f, 0.38f, 0.36f), null, 0.85f), Mats.TinRoof(), true, true, "Fishery");
                FishRacks(c + fwd * 8f + right * 5f, yaw);
                Barrels(c - right * 7f, 5);
                break;
            case "sawmill":
                house = Sawmill(c, yaw, right, fwd);
                break;
            case "north_docks":
                house = Cabin(c, yaw, 12f, 8f, 4.5f, Mats.Rust(new Color(0.35f, 0.25f, 0.18f), 0.85f), Mats.TinRoof(), false, true, "Warehouse", 2.6f);
                Cabin(c - right * 14f, yaw, 8f, 6f, 3.5f, Mats.Rust(new Color(0.3f, 0.3f, 0.28f)), Mats.TinRoof(), false, false, "Warehouse2", 2.2f);
                Crates(c + fwd * 9f + right * 6f, 8); Crates(c + fwd * 10f - right * 6f, 6); Barrels(c + right * 9f, 6);
                break;
            case "logging_camp":
                house = Cabin(c, yaw, 6f, 5f, 2.8f, Mats.DarkWood(0.8f), Mats.TinRoof(), false, true, "Bunkhouse");
                Cabin(c + right * 10f - fwd * 3f, yaw, 5f, 4f, 2.6f, Mats.DarkWood(0.85f), Mats.TinRoof(), false, false, "Bunkhouse2");
                LogPile(c + fwd * 9f - right * 6f, yaw); LogPile(c - fwd * 8f + right * 4f, yaw + 0.4f); LogPile(c + fwd * 6f + right * 10f, yaw - 0.3f);
                break;
            case "lighthouse":
                house = Lighthouse(c, yaw, right);
                break;
            case "research":
                house = Concrete(c, yaw, right, fwd, true);
                break;
            case "marsh_lab":
                house = Concrete(c, yaw, right, fwd, false);
                break;
            case "mine":
                house = Mine(c, yaw, right, fwd);
                break;
            default:
                house = Cabin(c, yaw, 6f, 5f, 3f, wood, Mats.TinRoof());
                break;
        }
        Spots.Set(p.Id, "house", house);
        Shed(c - right * 20f + fwd * 4f, yaw + 0.3f, p.Id, p.Npc != null);
        var yard = c - fwd * 14f + right * 6f;
        yard.Y = G(yard) + 0.05f;
        Spots.Set(p.Id, "yard", yard);
        if (p.Npc != null)
            Floodlight(c + fwd * 10f - right * 9f, c + fwd * 3f, false, $"YardFlood_{p.Id}", 7.5f);
        Spots.Set(p.Id, "wreck", Wreck(p));
        // The NPC waits in front of the main building, facing the dock.
        if (p.Npc != null)
        {
            var stand = c + fwd * 6.5f + right * 1.5f; stand.Y = G(stand);
            if (p.Id == "lighthouse") stand = c + fwd * 7f + right * 4f;
            stand.Y = MathF.Max(G(stand), 0.1f);
            NpcStands[p.Npc] = (stand, yaw);
            if (p.Npc == "vernon") { var cl = stand + right * 1.6f; cl.Y = G(cl); NpcStands["clyde"] = (cl, yaw - 0.3f); }
        }
        // Scrap around the place: by the shed, the yard, the wreck, the dock.
        int n = p.Npc == null ? 8 : 5;
        for (int i = 0; i < n; i++)
        {
            float a = _rng.RandfRange(0, Mathf.Tau), r = _rng.RandfRange(10f, 40f);
            var s = c + new Vector3(MathF.Cos(a), 0, MathF.Sin(a)) * r;
            float h = G(s);
            if (h < -0.4f) continue;
            ScrapSites.Add(($"scrap_{p.Id}_{i}", s with { Y = h + 0.02f }, _rng.RandiRange(3, p.Npc == null ? 9 : 6)));
        }
        var wr = Spots.Get(p.Id, "wreck");
        ScrapSites.Add(($"scrap_{p.Id}_wreck", wr + new Vector3(0.6f, 0.05f, -0.8f), 6));
    }

    Vector3 Church(Vector3 c, float yaw)
    {
        float g = G(c);
        var kit = Kit.Static(_root, new Vector3(c.X, g, c.Z), yaw, "Church");
        var brick = Mats.Get(Mats.Brick, new Color(0.45f, 0.24f, 0.18f), new Color(0.18f, 0.24f, 0.1f), 0.9f);
        float w = 9f, d = 16f, h = 7f;
        kit.Box(new Vector3(0, 0.05f, 0), new Vector3(w, 0.1f, d), Mats.Get(Mats.Concrete, new Color(0.4f, 0.38f, 0.33f), new Color(0.15f, 0.2f, 0.08f), 0.9f));
        kit.Box(new Vector3(-w * 0.5f, h * 0.5f, 0), new Vector3(0.6f, h, d), brick);
        kit.Box(new Vector3(w * 0.5f, h * 0.35f, -2f), new Vector3(0.6f, h * 0.7f, d - 4f), brick);    // collapsed corner
        kit.Box(new Vector3(0, h * 0.5f, -d * 0.5f), new Vector3(w, h, 0.6f), brick);
        kit.Box(new Vector3(-2.9f, h * 0.5f, d * 0.5f), new Vector3(3.2f, h, 0.6f), brick);
        kit.Box(new Vector3(2.9f, h * 0.5f, d * 0.5f), new Vector3(3.2f, h, 0.6f), brick);
        kit.Box(new Vector3(0, h - 1f, d * 0.5f), new Vector3(2.6f, 2f, 0.6f), brick);
        // Roof beams, mostly gone.
        for (int i = 0; i < 4; i++) kit.Box(new Vector3(0, h + 0.2f, -d * 0.4f + i * 3f), new Vector3(w + 0.5f, 0.25f, 0.3f), Mats.DarkWood(1f), false, new Vector3(0, 0, i == 2 ? 14 : 0));
        // Bell tower.
        kit.Box(new Vector3(0, 7.5f, -d * 0.5f - 2f), new Vector3(3.6f, 15f, 3.6f), brick);
        kit.Box(new Vector3(0, 16f, -d * 0.5f - 2f), new Vector3(2.2f, 3f, 2.2f), Mats.DarkWood(0.9f), true, new Vector3(0, 45, 0));
        // Pews, toppled.
        for (int i = 0; i < 5; i++) kit.Box(new Vector3(i % 2 == 0 ? -2f : 2f, 0.45f, -4f + i * 1.8f), new Vector3(3f, 0.9f, 0.4f), Mats.DarkWood(0.9f), true, new Vector3(0, _rng.RandfRange(-10, 10), i == 3 ? 70 : 0));
        // Candles: Sister Agnes keeps a few lit.
        kit.Lamp(new Vector3(0, 1.2f, -d * 0.5f + 1.2f), new Color(1f, 0.6f, 0.25f), 1.4f, 10f, true);
        kit.Box(new Vector3(0, 0.55f, -d * 0.5f + 1.2f), new Vector3(2f, 1.1f, 0.8f), Mats.Get(Mats.Concrete, new Color(0.55f, 0.52f, 0.46f)), true);
        // The crypt entrance: a hole with growth around it (the "house" spot for the quest).
        var crypt = new Vector3(2f, 0.05f, -d * 0.5f + 3.5f);
        kit.Box(crypt + new Vector3(0, 0.02f, 0), new Vector3(1.6f, 0.04f, 1.6f), Mats.Get(Mats.Plain, new Color(0.02f, 0.015f, 0.02f)), false);
        // Graveyard.
        for (int i = 0; i < 10; i++)
            kit.Box(new Vector3(-8f - (i % 3) * 2f, 0.5f, -6f + (i / 3) * 3f), new Vector3(0.7f, 1f, 0.15f), Mats.Get(Mats.Concrete, new Color(0.45f, 0.45f, 0.42f), new Color(0.2f, 0.25f, 0.1f), 1f), true, new Vector3(_rng.RandfRange(-12, 12), 0, _rng.RandfRange(-12, 12)));
        return kit.Root.ToGlobal(crypt);
    }

    Vector3 Plantation(Vector3 c, float yaw)
    {
        var white = Mats.Get(Mats.Planks, new Color(0.62f, 0.6f, 0.55f), null, 0.95f, 0.18f);
        var house = Cabin(c, yaw, 14f, 9f, 6.5f, white, Mats.Get(Mats.Tin, new Color(0.25f, 0.25f, 0.27f), new Color(0.3f, 0.14f, 0.06f), 0.9f), false, false, "Plantation", 1.6f);
        float g = G(c);
        var kit = Kit.Static(_root, new Vector3(c.X, g + 0.15f, c.Z), yaw, "Porch");
        kit.Box(new Vector3(0, 0, 6f), new Vector3(15f, 0.2f, 3f), Mats.Wood(0.9f));
        for (int i = 0; i < 6; i++) kit.Cyl(new Vector3(-6.5f + i * 2.6f, 3.2f, 7.2f), 0.22f, 6.4f, white, true);
        kit.Box(new Vector3(0, 6.5f, 6f), new Vector3(15.4f, 0.3f, 3.4f), white);
        kit.Box(new Vector3(0, 3.3f, 7.2f), new Vector3(15f, 0.12f, 0.12f), white, false);
        // Basement hatch beside the house (the quest spot is "house" inside, the ledger lies on the floor).
        kit.Lamp(new Vector3(-4f, 2.5f, 6.5f), new Color(1f, 0.62f, 0.3f), 1.2f, 8f, false);
        // Milton's lit corner: he lives in the porch room, the rest of the house is dark.
        return house;
    }

    void Town(Vector3 c, float yaw, Vector3 right, Vector3 fwd)
    {
        var colours = new[] { new Color(0.4f, 0.28f, 0.2f), new Color(0.3f, 0.35f, 0.3f), new Color(0.5f, 0.45f, 0.35f), new Color(0.35f, 0.3f, 0.35f) };
        var offsets = new[] { (-16f, 2f), (16f, 0f), (-14f, -16f), (13f, -15f), (0f, -24f), (-28f, -6f), (27f, -8f) };
        for (int i = 0; i < offsets.Length; i++)
        {
            var at = c + right * offsets[i].Item1 + fwd * offsets[i].Item2;
            Cabin(at, yaw + _rng.RandfRange(-0.25f, 0.25f), _rng.RandfRange(5f, 7f), _rng.RandfRange(4.5f, 6f), _rng.RandfRange(2.8f, 3.4f),
                  Mats.Get(Mats.Planks, colours[i % colours.Length], null, 0.7f), Mats.TinRoof(0.7f), false, i % 3 != 2, $"House{i}");
            if (i < 5) LocalStands.Add((FrontOf(at, yaw, 4f) with { Y = G(FrontOf(at, yaw, 4f)) }, yaw + _rng.RandfRange(-1f, 1f), "cypress_town"));
        }
        // The church with the steeple (from the map).
        var ch = c + fwd * -10f + right * -2f;
        var kit = Kit.Static(_root, new Vector3(ch.X, G(ch), ch.Z), yaw, "TownChurch");
        var white = Mats.Get(Mats.Planks, new Color(0.58f, 0.57f, 0.53f), null, 0.85f);
        kit.Box(new Vector3(0, 3f, -12f), new Vector3(7f, 6f, 10f), white);
        kit.Box(new Vector3(0, 8f, -8f), new Vector3(2.4f, 10f, 2.4f), white);
        kit.Cyl(new Vector3(0, 15f, -8f), 1.6f, 5f, Mats.TinRoof(0.5f), true, null, 0f, 4);
        kit.Lamp(new Vector3(0, 9.5f, -8f), new Color(1f, 0.75f, 0.4f), 1.2f, 12f, false);
        // Street lamps.
        for (int i = 0; i < 4; i++)
        {
            var at = c + right * (-12f + i * 8f) + fwd * 5f;
            var lk = Kit.Static(_root, new Vector3(at.X, G(at), at.Z), 0, "StreetLamp");
            lk.Cyl(new Vector3(0, 1.6f, 0), 0.06f, 3.2f, Mats.Rust(new Color(0.15f, 0.15f, 0.15f)), true);
            lk.Lamp(new Vector3(0, 3.25f, 0), new Color(1f, 0.68f, 0.35f), 1.5f, 12f, i == 1);
        }
        Barrels(c + right * 8f + fwd * 6f, 3); Crates(c - right * 8f + fwd * 7f, 4);
    }

    void FishRacks(Vector3 at, float yaw)
    {
        var kit = Kit.Static(_root, new Vector3(at.X, G(at), at.Z), yaw, "FishRacks");
        var wood = Mats.DarkWood(0.9f);
        for (int i = 0; i < 3; i++)
        {
            kit.Cyl(new Vector3(-2f, 1f, i * 2f), 0.06f, 2f, wood); kit.Cyl(new Vector3(2f, 1f, i * 2f), 0.06f, 2f, wood);
            kit.Cyl(new Vector3(0, 1.9f, i * 2f), 0.04f, 4f, wood, false, new Vector3(0, 0, 90));
            for (int f = 0; f < 6; f++)
                kit.Box(new Vector3(-1.6f + f * 0.6f, 1.55f, i * 2f), new Vector3(0.12f, 0.6f, 0.05f), Mats.Get(Mats.Plain, new Color(0.35f, 0.33f, 0.25f)), false);
        }
    }

    Vector3 Sawmill(Vector3 c, float yaw, Vector3 right, Vector3 fwd)
    {
        var house = Cabin(c, yaw, 14f, 9f, 5f, Mats.Get(Mats.Planks, new Color(0.38f, 0.2f, 0.14f), null, 0.9f), Mats.TinRoof(0.95f), false, true, "Mill", 3f);
        var kit = Kit.Static(_root, new Vector3(c.X, G(c), c.Z), yaw, "MillYard");
        kit.Cyl(new Vector3(5f, 6f, -2f), 0.5f, 12f, Mats.Get(Mats.Brick, new Color(0.4f, 0.22f, 0.16f), new Color(0.1f, 0.1f, 0.1f), 0.9f));
        // The big saw blade (it still spins sometimes; nobody knows why).
        kit.Cyl(new Vector3(0, 1.4f, 1.5f), 1.2f, 0.05f, Mats.Rust(new Color(0.5f, 0.5f, 0.5f), 0.6f), false, new Vector3(0, 0, 90), -1f, 24);
        kit.Box(new Vector3(0, 0.6f, 1.5f), new Vector3(1.2f, 1.2f, 6f), Mats.Rust(new Color(0.3f, 0.3f, 0.28f), 0.8f));
        LogPile(c + fwd * 10f - right * 8f, yaw); LogPile(c + fwd * 12f + right * 7f, yaw + 0.2f);
        Barrels(c - right * 10f + fwd * 4f, 4);
        return house;
    }

    Vector3 Lighthouse(Vector3 c, float yaw, Vector3 right)
    {
        var at = c - right * 4f;
        float g = G(at);
        var kit = Kit.Static(_root, new Vector3(at.X, g, at.Z), yaw, "Lighthouse");
        var stripe = Mats.Get(Mats.Planks, new Color(0.65f, 0.63f, 0.58f), null, 0.9f, 0.6f);
        var red = Mats.Get(Mats.Planks, new Color(0.45f, 0.12f, 0.08f), null, 0.9f, 0.6f);
        for (int i = 0; i < 6; i++) kit.Cyl(new Vector3(0, 1.75f + i * 3.5f, 0), 3.2f - i * 0.25f, 3.5f, i % 2 == 0 ? stripe : red, true, null, 3.2f - (i + 1) * 0.25f, 16);
        kit.Cyl(new Vector3(0, 22.5f, 0), 2.0f, 2.4f, Mats.Glass(), false, null, -1, 16);
        kit.Cyl(new Vector3(0, 24.2f, 0), 2.3f, 1.2f, Mats.Rust(new Color(0.15f, 0.2f, 0.18f)), false, null, 0.3f, 16);
        // The lamp (lit by the quest).
        var lamp = new OmniLight3D { Name = "LighthouseLamp", Position = new Vector3(0, 22.5f, 0), LightColor = new Color(1f, 0.9f, 0.7f), LightEnergy = 0f, OmniRange = 60f, LightVolumetricFogEnergy = 5f };
        kit.Root.AddChild(lamp);
        var beam = new SpotLight3D { Name = "LighthouseBeam", Position = new Vector3(0, 22.5f, 0), LightColor = new Color(1f, 0.92f, 0.75f), LightEnergy = 0f, SpotRange = 500f, SpotAngle = 7f, LightVolumetricFogEnergy = 8f };
        kit.Root.AddChild(beam);
        LighthouseLamp = lamp; LighthouseBeam = beam;
        Cabin(c + right * 7f, yaw, 6f, 5f, 2.8f, Mats.Get(Mats.Planks, new Color(0.5f, 0.5f, 0.48f), null, 0.85f), Mats.TinRoof(), false, true, "KeeperCottage");
        // Inside the tower base: the lamp mechanism (quest "use" spot).
        return kit.Root.ToGlobal(new Vector3(0, 0.3f, 1.5f));
    }
    public OmniLight3D LighthouseLamp;
    public SpotLight3D LighthouseBeam;

    Vector3 Concrete(Vector3 c, float yaw, Vector3 right, Vector3 fwd, bool research)
    {
        var conc = Mats.Get(Mats.Concrete, new Color(0.5f, 0.5f, 0.47f), new Color(0.15f, 0.22f, 0.08f), 0.9f);
        var house = Cabin(c, yaw, 12f, 9f, 4f, conc, Mats.Get(Mats.Concrete, new Color(0.35f, 0.35f, 0.33f)), false, research, research ? "Facility" : "Lab", 1.6f);
        float g = G(c);
        var kit = Kit.Static(_root, new Vector3(c.X, g, c.Z), yaw, research ? "FacilityYard" : "LabYard");
        if (research)
        {
            Cabin(c + right * 15f - fwd * 4f, yaw, 10f, 8f, 5f, conc, Mats.TinRoof(0.7f), false, false, "Facility2", 2.5f);
            // Radar dish on a lattice (from the map).
            kit.Box(new Vector3(-12f, 5f, -6f), new Vector3(1.2f, 10f, 1.2f), Mats.Rust(new Color(0.4f, 0.4f, 0.4f), 0.8f));
            kit.Cyl(new Vector3(-12f, 11f, -6f), 4f, 0.6f, Mats.Rust(new Color(0.6f, 0.6f, 0.58f), 0.7f), false, new Vector3(50, 30, 0), 1.0f, 20);
            kit.Lamp(new Vector3(-12f, 13.5f, -6f), new Color(1f, 0.1f, 0.05f), 1.5f, 6f, false);
        }
        else
        {
            // Domes / silos (from the map), cracked and overgrown.
            for (int i = 0; i < 3; i++)
            {
                var at = new Vector3(-14f + i * 9f, 0, -12f);
                kit.Cyl(at + new Vector3(0, 3f, 0), 3.5f, 6f, conc, true, null, -1f, 16);
                var dome = new MeshInstance3D { Mesh = new SphereMesh { Radius = 3.5f, Height = 3.5f, IsHemisphere = true }, MaterialOverride = conc, Position = at + new Vector3(0, 6f, 0) };
                kit.Root.AddChild(dome);
            }
            // Strange growths creeping out of the doors: the organism lives here.
            var growth = new ShaderMaterial { Shader = GD.Load<Shader>("res://Game/Shaders/Creature.gdshader") };
            growth.SetShaderParameter("growth", 1f);
            for (int i = 0; i < 14; i++)
            {
                float r = _rng.RandfRange(0.5f, 1.8f);
                kit.Root.AddChild(new MeshInstance3D { Mesh = new SphereMesh { Radius = r, Height = r * 1.4f }, MaterialOverride = growth, Position = new Vector3(_rng.RandfRange(-14f, 14f), r * 0.3f, _rng.RandfRange(-16f, 8f)) });
            }
            // A flickering emergency light.
            var flick = kit.Lamp(new Vector3(0, 3.8f, 5f), new Color(1f, 0.2f, 0.1f), 1.5f, 10f, false);
            flick.AddToGroup("flicker");
        }
        return house;
    }

    Vector3 Mine(Vector3 c, float yaw, Vector3 right, Vector3 fwd)
    {
        float g = G(c);
        var kit = Kit.Static(_root, new Vector3(c.X, g, c.Z), yaw, "Mine");
        var rock = Mats.Get(Mats.Concrete, new Color(0.3f, 0.28f, 0.25f), new Color(0.15f, 0.2f, 0.1f), 1f);
        // A rocky hill with a timbered tunnel mouth.
        kit.Root.AddChild(new MeshInstance3D { Mesh = new SphereMesh { Radius = 18f, Height = 18f, IsHemisphere = true, RadialSegments = 14, Rings = 6 }, MaterialOverride = rock, Position = new Vector3(0, -2f, -16f), Scale = new Vector3(1.3f, 0.9f, 1f) });
        kit.Box(new Vector3(-12f, 6f, -14f), new Vector3(10f, 14f, 10f), rock, true);
        kit.Box(new Vector3(12f, 6f, -14f), new Vector3(10f, 14f, 10f), rock, true);
        kit.Box(new Vector3(0, 9f, -16f), new Vector3(14f, 8f, 14f), rock, true);
        var timber = Mats.DarkWood(0.95f);
        // Tunnel: walls and roof going into the hill (the "house" spot is inside).
        kit.Box(new Vector3(-2f, 1.6f, -10f), new Vector3(0.4f, 3.2f, 12f), timber);
        kit.Box(new Vector3(2f, 1.6f, -10f), new Vector3(0.4f, 3.2f, 12f), timber);
        kit.Box(new Vector3(0, 3.3f, -10f), new Vector3(4.4f, 0.3f, 12f), timber);
        kit.Box(new Vector3(0, 1.6f, -16.2f), new Vector3(4f, 3.2f, 0.4f), rock);
        kit.Box(new Vector3(0, 3.6f, -4f), new Vector3(5f, 0.5f, 0.5f), timber, false);
        // Rails and a cart.
        kit.Box(new Vector3(-0.5f, 0.05f, -2f), new Vector3(0.08f, 0.1f, 22f), Mats.Rust(new Color(0.3f, 0.2f, 0.15f)), false);
        kit.Box(new Vector3(0.5f, 0.05f, -2f), new Vector3(0.08f, 0.1f, 22f), Mats.Rust(new Color(0.3f, 0.2f, 0.15f)), false);
        kit.Box(new Vector3(0, 0.6f, 3f), new Vector3(1.3f, 0.9f, 1.8f), Mats.Rust(new Color(0.35f, 0.22f, 0.15f), 0.9f));
        // Headframe.
        Tower(c + right * 10f + fwd * 4f, 10f, 3f, "Headframe");
        var lamp = kit.Lamp(new Vector3(0, 2.8f, -8f), new Color(1f, 0.55f, 0.25f), 0.8f, 8f, true);
        lamp.AddToGroup("flicker");
        return kit.Root.ToGlobal(new Vector3(0, 0.1f, -13f));
    }

    /// <summary>Wrecked boats and junk along the channels away from settlements: scrap to find while exploring.</summary>
    void ScatterWildScrap()
    {
        int made = 0;
        for (int i = 0; i < 400 && made < 70; i++)
        {
            float x = _rng.RandfRange(-1900f, 1900f), z = _rng.RandfRange(-1900f, 1900f);
            float h = G(x, z), sh = _f.ShoreAt(x, z);
            if (h < 0.05f || sh > 14f) continue;
            bool nearPoi = false;
            foreach (var p in _w.Pois) if (new Vector2(x - p.X, z - p.Z).Length() < 120f) { nearPoi = true; break; }
            if (nearPoi) continue;
            ScrapSites.Add(($"scrap_w_{made}", new Vector3(x, h + 0.02f, z), _rng.RandiRange(4, 10)));
            // Every third one has a small sunk skiff or a rusted drum pile beside it.
            if (made % 3 == 0)
            {
                var kit = Kit.Static(_root, new Vector3(x + 2f, h - 0.3f, z), _rng.RandfRange(0, 6), "Junk");
                kit.Box(new Vector3(0, 0.2f, 0), new Vector3(1.4f, 0.6f, 4f), Mats.Rust(new Color(0.3f, 0.32f, 0.3f), 1f), true, new Vector3(_rng.RandfRange(-10, 10), 0, _rng.RandfRange(8, 25)));
            }
            made++;
        }
    }
}
