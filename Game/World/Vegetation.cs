using System;
using System.Collections.Concurrent;
using System.Collections.Generic;
using System.Threading.Tasks;
using Blackwater.Core;
using Godot;
using Noise = Blackwater.Core.Noise;

namespace Blackwater.World;

/// <summary>
/// The swamp forest, streamed around the camera in 192 m cells (MultiMesh per species and LOD).
/// Species come from the JustBad vegetation packs (Assets/Trees, copied by tools/import_trees.ps1);
/// hanging moss, dead snags and lily pads are made here in code (the packs have none).
/// Placement is deterministic: the same tree is always in the same place.
/// </summary>
public partial class Vegetation : Node3D
{
    const float CellSize = 192f, LoadRadius = 640f, DropRadius = 760f, Grid = 3.2f;

    sealed class Species
    {
        public string Name;
        public Mesh[] Lods;                  // LOD0..2 (null entries allowed)
        public float[] LodEnd;               // visibility end per LOD
        public bool Shadows = true;
        public Func<Sample, float> Chance;   // probability per 3.2 m grid point
        public float ScaleMin = 0.8f, ScaleMax = 1.2f;
        public bool Moss;                    // hang moss from this tree
        public float Height = 10f;           // for moss placement
        public float SinkMin, SinkMax;       // push below ground (roots, flared bases)
    }
    public struct Sample { public float H, Shore; public bool Channel; public float Noise; }

    TerrainField _f;
    WorldData _w;
    readonly List<Species> _species = new();
    Species _moss;
    readonly Dictionary<(int, int), Node3D> _cells = new();
    readonly HashSet<(int, int)> _pending = new();
    readonly ConcurrentQueue<((int, int) key, List<Transform3D>[] xforms)> _ready = new();

    public void Build(TerrainField f, WorldData w)
    {
        _f = f; _w = w;
        Add("bald_cypress", new[] { "A", "B", "C" }, 10f, s => s.Channel ? 0f : (s.H > -1.1f && s.Shore < 30f ? 0.11f * (0.5f + s.Noise) : s.Shore < 90f ? 0.025f : 0.008f), moss: true, height: 20f, smin: 0.2f, smax: 0.6f);
        Add("southern_live_oak", new[] { "A", "B", "C" }, 10f, s => s.H > 0.4f && s.Shore > 12f ? 0.016f * (0.3f + s.Noise) : 0f, moss: true, height: 13f);
        Add("white_willow", new[] { "A" }, 10f, s => s.H > 0.2f && s.Shore > 3f && s.Shore < 25f ? 0.01f : 0f, height: 12f);
        Add("black_alder", new[] { "A", "B" }, 10f, s => s.H > 0.3f && s.Shore > 8f ? 0.01f * (1f - s.Noise) : 0f, height: 14f);
        Add("saw_palmetto", new[] { "A", "B", "C" }, 3f, s => s.H > 0.15f && s.Shore > 2f ? 0.09f * (0.4f + s.Noise) : 0f, small: true);
        Add("common_reed", new[] { "A", "B" }, 2.5f, s => s.H > -0.9f && s.H < 0.35f && !s.Channel ? 0.45f * s.Noise : (s.Channel && s.H > -0.8f ? 0.25f : 0f), small: true, smin: 0f, smax: 0.1f);
        Add("greater_tussock-sedge", new[] { "A", "B" }, 1f, s => s.H > -0.3f && s.H < 1.0f && s.Shore < 40f ? 0.12f : 0f, small: true);
        Add("birds_nest_fern", new[] { "A", "B" }, 1f, s => s.H > 0.5f && s.Shore > 10f ? 0.05f * s.Noise : 0f, small: true);
        // Procedural extras.
        _species.Add(new Species
        {
            Name = "snag", Lods = new[] { SnagMesh(), null, null }, LodEnd = new[] { 450f, 0f, 0f },
            Chance = s => s.H > -1.4f && s.H < 0.6f && !s.Channel ? 0.012f + 0.02f * (1f - s.Noise) : 0f, ScaleMin = 0.7f, ScaleMax = 1.4f,
        });
        _species.Add(new Species
        {
            Name = "lily", Lods = new[] { LilyMesh(), null, null }, LodEnd = new[] { 70f, 0f, 0f }, Shadows = false,
            Chance = s => s.H < -0.25f && s.H > -2.6f && s.Noise > 0.45f ? 0.25f : 0f, ScaleMin = 0.6f, ScaleMax = 1.4f,
        });
        GD.Print($"VEG species: {_species.Count} ({string.Join(", ", _species.ConvertAll(x => x.Name))})");
        _moss = new Species { Name = "moss", Lods = new[] { MossMesh(), null, null }, LodEnd = new[] { 160f, 0f, 0f } };
    }

    void Add(string name, string[] variants, float size, Func<Sample, float> chance, bool moss = false, float height = 2f, bool small = false, float smin = 0f, float smax = 0.05f)
    {
        float[] ends = small ? new[] { 30f, 70f, 110f } : new[] { 55f, 170f, 650f };
        int vi = 0;
        foreach (var v in variants)
        {
            var lods = new Mesh[3];
            for (int l = 0; l < 3; l++) lods[l] = LoadMesh($"res://Assets/Trees/{name}_{v}_LOD{l}.glb");
            if (lods[0] == null) lods[0] = small ? null : PlaceholderTree();
            if (lods[0] == null) continue;
            int count = variants.Length;
            _species.Add(new Species
            {
                Name = $"{name}_{v}", Lods = lods, LodEnd = ends, Shadows = true,
                Chance = s => chance(s) / count, Moss = moss, Height = height, SinkMin = smin, SinkMax = smax,
            });
            vi++;
        }
    }

    static Mesh LoadMesh(string path)
    {
        if (!ResourceLoader.Exists(path)) return null;
        var scene = GD.Load<PackedScene>(path);
        var root = scene.Instantiate();
        Mesh found = null;
        foreach (var n in root.FindChildren("*", "MeshInstance3D", true, false))
        {
            var mi = (MeshInstance3D)n;
            found = mi.Mesh;
            // Swap the imported materials for the wind shader (Shaders/Foliage.gdshader): same textures and colours,
            // darkened a touch for the swamp gloom, but the plant now sways and its leaves flutter.
            float height = MathF.Max(found.GetAabb().Size.Y, 0.5f);
            for (int s = 0; s < found.GetSurfaceCount(); s++)
                if (found.SurfaceGetMaterial(s) is StandardMaterial3D sm)
                {
                    bool leaves = sm.Transparency != BaseMaterial3D.TransparencyEnum.Disabled;
                    found.SurfaceSetMaterial(s, FoliageMaterial(sm.AlbedoTexture, sm.AlbedoColor * new Color(0.78f, 0.82f, 0.72f), leaves, sm.VertexColorUseAsAlbedo, height, height < 3f ? 0.035f : 0.012f, 0f));
                }
            break;
        }
        root.Free();
        return found;
    }

    static Shader _foliage;
    public static ShaderMaterial FoliageMaterial(Texture2D tex, Color color, bool cutout, bool vertexColor, float height, float sway, float hanging)
    {
        _foliage ??= GD.Load<Shader>("res://Game/Shaders/Foliage.gdshader");
        var m = new ShaderMaterial { Shader = _foliage };
        m.SetShaderParameter("albedo_tex", tex);
        m.SetShaderParameter("has_texture", tex != null);
        m.SetShaderParameter("albedo_color", color);
        m.SetShaderParameter("cutout", cutout);
        m.SetShaderParameter("use_vertex_color", vertexColor);
        m.SetShaderParameter("tree_height", height);
        m.SetShaderParameter("sway", sway);
        m.SetShaderParameter("hanging", hanging);
        return m;
    }

    // ------------------------------------------------------------------ procedural meshes

    static StandardMaterial3D Bark(Color c) => new() { AlbedoColor = c, Roughness = 0.95f };

    static Mesh PlaceholderTree()
    {
        var st = new SurfaceTool();
        var m = new CylinderMesh { TopRadius = 0.2f, BottomRadius = 0.6f, Height = 14f };
        var mesh = new ArrayMesh();
        mesh.AddSurfaceFromArrays(Mesh.PrimitiveType.Triangles, m.GetMeshArrays());
        mesh.SurfaceSetMaterial(0, Bark(new Color(0.2f, 0.17f, 0.13f)));
        return mesh;
    }

    /// <summary>A dead, broken trunk with a couple of stubs: grey, bleached, leaning slightly.</summary>
    static Mesh SnagMesh()
    {
        var st = new SurfaceTool();
        st.Begin(Mesh.PrimitiveType.Triangles);
        void Tube(Vector3 a, Vector3 b, float ra, float rb, int seg)
        {
            var axis = (b - a).Normalized();
            var side = axis.Cross(Vector3.Forward).Length() > 0.1f ? axis.Cross(Vector3.Forward).Normalized() : axis.Cross(Vector3.Right).Normalized();
            var up = axis.Cross(side);
            for (int i = 0; i < seg; i++)
            {
                float a0 = i * Mathf.Tau / seg, a1 = (i + 1) * Mathf.Tau / seg;
                Vector3 d0 = side * Mathf.Cos(a0) + up * Mathf.Sin(a0), d1 = side * Mathf.Cos(a1) + up * Mathf.Sin(a1);
                var p0 = a + d0 * ra; var p1 = a + d1 * ra; var p2 = b + d1 * rb; var p3 = b + d0 * rb;
                st.SetNormal(d0); st.AddVertex(p0); st.SetNormal(d1); st.AddVertex(p1); st.SetNormal(d1); st.AddVertex(p2);
                st.SetNormal(d0); st.AddVertex(p0); st.SetNormal(d1); st.AddVertex(p2); st.SetNormal(d0); st.AddVertex(p3);
            }
        }
        Tube(new Vector3(0, -0.6f, 0), new Vector3(0.1f, 3f, 0), 0.55f, 0.35f, 9);
        Tube(new Vector3(0.1f, 3f, 0), new Vector3(0.35f, 7.5f, 0.1f), 0.35f, 0.2f, 8);
        Tube(new Vector3(0.35f, 7.5f, 0.1f), new Vector3(0.3f, 9.2f, 0.2f), 0.2f, 0.06f, 7);
        Tube(new Vector3(0.2f, 5f, 0), new Vector3(1.8f, 6.6f, 0.4f), 0.12f, 0.03f, 6);
        Tube(new Vector3(0.3f, 6.5f, 0.1f), new Vector3(-1.2f, 7.8f, -0.6f), 0.1f, 0.03f, 6);
        // Root flare.
        for (int i = 0; i < 5; i++)
        {
            float a = i * Mathf.Tau / 5f;
            Tube(new Vector3(0, 0.6f, 0), new Vector3(Mathf.Cos(a) * 1.3f, -0.4f, Mathf.Sin(a) * 1.3f), 0.25f, 0.08f, 5);
        }
        var mesh = st.Commit();
        mesh.SurfaceSetMaterial(0, Bark(new Color(0.34f, 0.32f, 0.29f)));
        return mesh;
    }

    /// <summary>Spanish moss: a clump of hanging, tapering grey-green strands (alpha-scissored ribbons).</summary>
    static Mesh MossMesh()
    {
        // Texture: vertical fibres, ragged at the bottom.
        int W = 64, H = 128;
        var img = Image.CreateEmpty(W, H, true, Image.Format.Rgba8);
        var rng = new Rng(77);
        var cover = new float[W];
        for (int x = 0; x < W; x++) cover[x] = 0.4f + 0.6f * rng.Next01();
        for (int y = 0; y < H; y++)
            for (int x = 0; x < W; x++)
            {
                float fy = y / (float)H;
                float fibre = MathF.Abs(MathF.Sin(x * 1.7f + MathF.Sin(y * 0.11f) * 2f));
                float a = fy < cover[x] ? 1f : 0f;
                a *= fibre > 0.35f ? 1f : 0f;
                float shade = 0.75f + 0.25f * rng.Next01();
                img.SetPixel(x, y, new Color(0.42f * shade, 0.45f * shade, 0.36f * shade, a));
            }
        img.GenerateMipmaps();
        var mat = FoliageMaterial(ImageTexture.CreateFromImage(img), Colors.White, true, false, 2.5f, 0f, 1f);
        var st = new SurfaceTool();
        st.Begin(Mesh.PrimitiveType.Triangles);
        var r = new Rng(5);
        for (int s = 0; s < 7; s++)
        {
            float ang = r.Range(0f, Mathf.Tau), len = r.Range(1.2f, 2.8f), w = r.Range(0.3f, 0.6f);
            var c = new Vector3(r.Range(-0.6f, 0.6f), r.Range(-0.2f, 0.2f), r.Range(-0.6f, 0.6f));
            var side = new Vector3(Mathf.Cos(ang), 0, Mathf.Sin(ang)) * w * 0.5f;
            var n = new Vector3(-Mathf.Sin(ang), 0, Mathf.Cos(ang));
            Vector3 a = c - side, b = c + side, d = c + new Vector3(0, -len, 0) - side * 0.3f, e = c + new Vector3(0, -len, 0) + side * 0.3f;
            st.SetNormal(n);
            st.SetUV(new Vector2(0, 0)); st.AddVertex(a); st.SetUV(new Vector2(1, 0)); st.AddVertex(b); st.SetUV(new Vector2(1, 1)); st.AddVertex(e);
            st.SetUV(new Vector2(0, 0)); st.AddVertex(a); st.SetUV(new Vector2(1, 1)); st.AddVertex(e); st.SetUV(new Vector2(0, 1)); st.AddVertex(d);
        }
        var mesh = st.Commit();
        mesh.SurfaceSetMaterial(0, mat);
        return mesh;
    }

    static Mesh LilyMesh()
    {
        var st = new SurfaceTool();
        st.Begin(Mesh.PrimitiveType.Triangles);
        var r = new Rng(9);
        for (int p = 0; p < 5; p++)
        {
            var c = new Vector3(r.Range(-1.2f, 1.2f), 0.015f, r.Range(-1.2f, 1.2f));
            float rad = r.Range(0.15f, 0.32f), notch = r.Range(0f, Mathf.Tau);
            const int seg = 12;
            for (int i = 0; i < seg; i++)
            {
                float a0 = notch + 0.35f + i * (Mathf.Tau - 0.35f) / seg, a1 = notch + 0.35f + (i + 1) * (Mathf.Tau - 0.35f) / seg;
                st.SetNormal(Vector3.Up);
                st.AddVertex(c); st.AddVertex(c + new Vector3(Mathf.Cos(a1), 0, Mathf.Sin(a1)) * rad); st.AddVertex(c + new Vector3(Mathf.Cos(a0), 0, Mathf.Sin(a0)) * rad);
            }
        }
        var mesh = st.Commit();
        mesh.SurfaceSetMaterial(0, new StandardMaterial3D { AlbedoColor = new Color(0.12f, 0.2f, 0.06f), Roughness = 0.45f, CullMode = BaseMaterial3D.CullModeEnum.Disabled });
        return mesh;
    }

    // ------------------------------------------------------------------ streaming

    public override void _Process(double delta)
    {
        if (_f == null) return;
        var cam = GetViewport().GetCamera3D();
        if (cam == null) return;
        var p = cam.GlobalPosition;

        int made = 0;
        while (made < 2 && _ready.TryDequeue(out var r)) { _pending.Remove(r.key); Instantiate(r.key, r.xforms); made++; }

        int ci0 = (int)MathF.Floor((p.X + _f.Half) / CellSize), cj0 = (int)MathF.Floor((p.Z + _f.Half) / CellSize);
        int rc = (int)MathF.Ceiling(LoadRadius / CellSize);
        int asked = 0;
        for (int ring = 0; ring <= rc && asked < 2; ring++)
            for (int dj = -ring; dj <= ring && asked < 2; dj++)
                for (int di = -ring; di <= ring && asked < 2; di++)
                {
                    if (Math.Max(Math.Abs(di), Math.Abs(dj)) != ring) continue;
                    var key = (ci0 + di, cj0 + dj);
                    if (_cells.ContainsKey(key) || _pending.Contains(key)) continue;
                    if (CellDistance(key, p) > LoadRadius) continue;
                    if (key.Item1 < 0 || key.Item2 < 0 || key.Item1 * CellSize > _f.Half * 2 || key.Item2 * CellSize > _f.Half * 2) continue;
                    _pending.Add(key); asked++;
                    Task.Run(() => { try { _ready.Enqueue((key, Place(key))); } catch (Exception e) { GD.PushError($"Vegetation cell {key}: {e}"); } });
                }

        List<(int, int)> drop = null;
        foreach (var kv in _cells) if (CellDistance(kv.Key, p) > DropRadius) (drop ??= new()).Add(kv.Key);
        if (drop != null) foreach (var k in drop) { _cells[k].QueueFree(); _cells.Remove(k); _cellData.Remove(k); }
        RefreshNear(p, delta);
    }

    float CellDistance((int, int) key, Vector3 p)
    {
        float x0 = key.Item1 * CellSize - _f.Half, z0 = key.Item2 * CellSize - _f.Half;
        float dx = MathF.Max(0f, MathF.Max(x0 - p.X, p.X - (x0 + CellSize)));
        float dz = MathF.Max(0f, MathF.Max(z0 - p.Z, p.Z - (z0 + CellSize)));
        return MathF.Sqrt(dx * dx + dz * dz);
    }

    /// <summary>Worker thread: where every plant in a cell goes (index = species, last = moss).</summary>
    List<Transform3D>[] Place((int, int) key)
    {
        var lists = new List<Transform3D>[_species.Count + 1];
        for (int i = 0; i < lists.Length; i++) lists[i] = new List<Transform3D>();
        float x0 = key.Item1 * CellSize - _f.Half, z0 = key.Item2 * CellSize - _f.Half;
        int n = (int)(CellSize / Grid);
        for (int b = 0; b < n; b++)
            for (int a = 0; a < n; a++)
            {
                int gi = key.Item1 * n + a, gj = key.Item2 * n + b;
                float x = x0 + (a + Noise.Hash01(gi, gj, 1)) * Grid, z = z0 + (b + Noise.Hash01(gi, gj, 2)) * Grid;
                if (NearSettlement(x, z)) continue;
                var s = new Sample
                {
                    H = _f.HeightAt(x, z), Shore = _f.ShoreAt(x, z),
                    Channel = _f.IsChannel(x, z) && _f.HeightAt(x, z) < -1.0f,
                    Noise = Noise.Fbm(x / 60f, z / 60f, 99, 2) * 0.5f + 0.5f,
                };
                float roll = Noise.Hash01(gi, gj, 3);
                float acc = 0f;
                for (int si = 0; si < _species.Count; si++)
                {
                    acc += _species[si].Chance(s);
                    if (roll >= acc) continue;
                    var sp = _species[si];
                    float sc = MathUtil.Lerp(sp.ScaleMin, sp.ScaleMax, Noise.Hash01(gi, gj, 4));
                    float yaw = Noise.Hash01(gi, gj, 5) * Mathf.Tau;
                    float y = sp.Name == "lily" ? 0f : s.H - MathUtil.Lerp(sp.SinkMin, sp.SinkMax, Noise.Hash01(gi, gj, 6));
                    var basis = new Basis(Vector3.Up, yaw).Scaled(Vector3.One * sc);
                    if (sp.Name == "snag") basis = basis.Rotated(new Vector3(Mathf.Cos(yaw), 0, Mathf.Sin(yaw)), 0.12f);
                    lists[si].Add(new Transform3D(basis, new Vector3(x, y, z)));
                    if (sp.Moss)
                        for (int m = 0; m < 3; m++)
                        {
                            float ma = Noise.Hash01(gi, gj, 10 + m) * Mathf.Tau, mr = (1.5f + 2.5f * Noise.Hash01(gi, gj, 20 + m)) * sc;
                            float mh = sp.Height * sc * (0.45f + 0.35f * Noise.Hash01(gi, gj, 30 + m));
                            lists[^1].Add(new Transform3D(new Basis(Vector3.Up, ma).Scaled(Vector3.One * (0.8f + 0.6f * sc)), new Vector3(x + Mathf.Cos(ma) * mr, y + mh, z + Mathf.Sin(ma) * mr)));
                        }
                    break;
                }
            }
        return lists;
    }

    bool NearSettlement(float x, float z)
    {
        foreach (var p in _w.Pois)
        {
            float dx = x - p.X, dz = z - p.Z;
            if (dx * dx + dz * dz < 50f * 50f) return true;
            // The dock and the path to it.
            float lx = p.DockX - p.X, lz = p.DockZ - p.Z, len2 = lx * lx + lz * lz;
            float t = Math.Clamp((dx * lx + dz * lz) / len2, 0f, 1f);
            float ex = x - (p.X + lx * t), ez = z - (p.Z + lz * t);
            if (ex * ex + ez * ez < 14f * 14f) return true;
            float ddx = x - p.DockX, ddz = z - p.DockZ;
            if (ddx * ddx + ddz * ddz < 30f * 30f) return true;
        }
        return false;
    }

    /// <summary>A loaded cell: per species, its plants and one MultiMesh per LOD (refilled as the camera moves).</summary>
    sealed class Cell
    {
        public Node3D Node; public List<Transform3D>[] Lists; public MultiMeshInstance3D[][] Mmis;
        public Vector3 LastRefresh = new(1e9f, 0, 1e9f);
    }
    readonly Dictionary<(int, int), Cell> _cellData = new();

    void Instantiate((int, int) key, List<Transform3D>[] lists)
    {
        var cell = new Cell { Node = new Node3D { Name = $"Veg_{key.Item1}_{key.Item2}" }, Lists = lists, Mmis = new MultiMeshInstance3D[lists.Length][] };
        AddChild(cell.Node);
        _cells[key] = cell.Node;
        _cellData[key] = cell;
        for (int si = 0; si < lists.Length; si++)
        {
            var sp = si < _species.Count ? _species[si] : _moss;
            cell.Mmis[si] = new MultiMeshInstance3D[3];
            if (lists[si].Count == 0) continue;
            for (int l = 0; l < 3; l++)
            {
                if (sp.Lods[l] == null) continue;
                var mmi = new MultiMeshInstance3D
                {
                    Multimesh = new MultiMesh { TransformFormat = MultiMesh.TransformFormatEnum.Transform3D, Mesh = sp.Lods[l] },
                    CastShadow = sp.Shadows && l < 2 ? GeometryInstance3D.ShadowCastingSetting.On : GeometryInstance3D.ShadowCastingSetting.Off,
                };
                cell.Node.AddChild(mmi);
                cell.Mmis[si][l] = mmi;
            }
        }
        var cam = GetViewport().GetCamera3D();
        Refresh(cell, cam?.GlobalPosition ?? Vector3.Zero);
    }

    /// <summary>Sorts every plant of a cell into its LOD by its own distance to the camera.</summary>
    void Refresh(Cell cell, Vector3 cam)
    {
        cell.LastRefresh = cam;
        var buf = new List<float>[3];
        for (int si = 0; si < cell.Lists.Length; si++)
        {
            var sp = si < _species.Count ? _species[si] : _moss;
            var list = cell.Lists[si];
            if (list.Count == 0) continue;
            for (int l = 0; l < 3; l++) (buf[l] ??= new List<float>()).Clear();
            foreach (var t in list)
            {
                float d = new Vector2(t.Origin.X - cam.X, t.Origin.Z - cam.Z).Length();
                int lod = -1;
                for (int l = 0; l < 3; l++) if (sp.Lods[l] != null && d < sp.LodEnd[l]) { lod = l; break; }
                if (lod < 0) continue;
                var b = t.Basis; var o = t.Origin; var bl = buf[lod];
                bl.Add(b.X.X); bl.Add(b.Y.X); bl.Add(b.Z.X); bl.Add(o.X);
                bl.Add(b.X.Y); bl.Add(b.Y.Y); bl.Add(b.Z.Y); bl.Add(o.Y);
                bl.Add(b.X.Z); bl.Add(b.Y.Z); bl.Add(b.Z.Z); bl.Add(o.Z);
            }
            for (int l = 0; l < 3; l++)
            {
                var mmi = cell.Mmis[si][l];
                if (mmi == null) continue;
                var mm = mmi.Multimesh;
                mm.InstanceCount = buf[l].Count / 12;
                if (mm.InstanceCount > 0) mm.Buffer = buf[l].ToArray();
                mmi.Visible = mm.InstanceCount > 0;
            }
        }
    }

    double _refreshTimer;
    void RefreshNear(Vector3 cam, double dt)
    {
        _refreshTimer -= dt;
        if (_refreshTimer > 0) return;
        _refreshTimer = 0.1;
        int done = 0;
        foreach (var (key, cell) in _cellData)
        {
            float d = CellDistance(key, cam);
            float moved = new Vector2(cell.LastRefresh.X - cam.X, cell.LastRefresh.Z - cam.Z).Length();
            float need = d < 200f ? 6f : d < 500f ? 30f : 80f;
            if (moved > need) { Refresh(cell, cam); if (++done >= 3) break; }
        }
    }
}
