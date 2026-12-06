using System;
using System.Collections.Concurrent;
using System.Collections.Generic;
using System.Threading.Tasks;
using Blackwater.Core;
using Godot;

namespace Blackwater.World;

/// <summary>
/// Draws and collides the <see cref="TerrainField"/>.
///   * Far mesh: every chunk at a quarter of the resolution (8 m), always present, hidden near the camera.
///   * Near meshes: full resolution (2 m) chunks built on worker threads around the camera, dropped when far.
///   * Collision: one HeightMapShape3D over the whole county (2 m cells, scaled).
/// </summary>
public partial class TerrainView : Node3D
{
    public const int ChunkCells = 64;           // 128 m
    const float NearRadius = 420f, DropRadius = 560f;

    TerrainField _f;
    ShaderMaterial _mat;
    int _chunks;
    readonly Dictionary<(int, int), MeshInstance3D> _near = new();
    readonly HashSet<(int, int)> _building = new();
    readonly ConcurrentQueue<((int, int) key, Godot.Collections.Array arrays)> _ready = new();
    readonly Dictionary<(int, int), MeshInstance3D> _far = new();

    public void Build(TerrainField f)
    {
        _f = f;
        _mat = new ShaderMaterial { Shader = GD.Load<Shader>("res://Game/Shaders/Terrain.gdshader") };
        _chunks = (int)MathF.Ceiling((f.N - 1) / (float)ChunkCells);
        for (int cj = 0; cj < _chunks; cj++)
            for (int ci = 0; ci < _chunks; ci++)
            {
                var mi = new MeshInstance3D { Mesh = MakeMesh(BuildArrays(ci, cj, 4)), MaterialOverride = _mat, CastShadow = GeometryInstance3D.ShadowCastingSetting.Off };
                AddChild(mi);
                _far[(ci, cj)] = mi;
            }

        // Collision.
        var hm = new HeightMapShape3D { MapWidth = f.N, MapDepth = f.N, MapData = f.H };
        var body = new StaticBody3D { Name = "Ground", CollisionLayer = 1, CollisionMask = 0 };
        body.AddChild(new CollisionShape3D { Shape = hm, Scale = new Vector3(TerrainField.Cell, 1, TerrainField.Cell) });
        body.AddToGroup("ground");
        AddChild(body);
    }

    Godot.Collections.Array BuildArrays(int ci, int cj, int step)
    {
        int i0 = ci * ChunkCells, j0 = cj * ChunkCells;
        int i1 = Math.Min(i0 + ChunkCells, _f.N - 1), j1 = Math.Min(j0 + ChunkCells, _f.N - 1);
        int nx = (i1 - i0) / step + 1, nz = (j1 - j0) / step + 1;
        var verts = new Vector3[nx * nz];
        var normals = new Vector3[nx * nz];
        var colors = new Color[nx * nz];
        int N = _f.N;
        for (int b = 0; b < nz; b++)
            for (int a = 0; a < nx; a++)
            {
                int i = Math.Min(i0 + a * step, i1), j = Math.Min(j0 + b * step, j1);
                int k = j * N + i;
                float x = i * TerrainField.Cell - _f.Half, z = j * TerrainField.Cell - _f.Half;
                verts[b * nx + a] = new Vector3(x, _f.H[k], z);
                float hl = _f.H[j * N + Math.Max(i - 1, 0)], hr = _f.H[j * N + Math.Min(i + 1, N - 1)];
                float hd = _f.H[Math.Max(j - 1, 0) * N + i], hu = _f.H[Math.Min(j + 1, N - 1) * N + i];
                normals[b * nx + a] = new Vector3(hl - hr, 2f * TerrainField.Cell, hd - hu).Normalized();
                colors[b * nx + a] = new Color(Math.Clamp(_f.Shore[k] / 40f, 0f, 1f), 0, 0);
            }
        var idx = new int[(nx - 1) * (nz - 1) * 6];
        int t = 0;
        for (int b = 0; b < nz - 1; b++)
            for (int a = 0; a < nx - 1; a++)
            {
                int v = b * nx + a;
                idx[t++] = v; idx[t++] = v + 1; idx[t++] = v + nx;
                idx[t++] = v + 1; idx[t++] = v + nx + 1; idx[t++] = v + nx;
            }
        var arrays = new Godot.Collections.Array();
        arrays.Resize((int)Mesh.ArrayType.Max);
        arrays[(int)Mesh.ArrayType.Vertex] = verts;
        arrays[(int)Mesh.ArrayType.Normal] = normals;
        arrays[(int)Mesh.ArrayType.Color] = colors;
        arrays[(int)Mesh.ArrayType.Index] = idx;
        return arrays;
    }

    static ArrayMesh MakeMesh(Godot.Collections.Array arrays)
    {
        var m = new ArrayMesh();
        m.AddSurfaceFromArrays(Mesh.PrimitiveType.Triangles, arrays);
        return m;
    }

    public override void _Process(double delta)
    {
        if (_f == null) return;
        var cam = GetViewport().GetCamera3D();
        if (cam == null) return;
        var p = cam.GlobalPosition;
        float cs = ChunkCells * TerrainField.Cell;

        // Finished near chunks: swap them in.
        int swapped = 0;
        while (swapped < 4 && _ready.TryDequeue(out var r))
        {
            _building.Remove(r.key);
            if (_near.ContainsKey(r.key)) continue;
            var mi = new MeshInstance3D { Mesh = MakeMesh(r.arrays), MaterialOverride = _mat };
            AddChild(mi);
            _near[r.key] = mi;
            _far[r.key].Visible = false;
            swapped++;
        }

        // Request chunks inside the near radius (nearest first: a few per frame).
        int requested = 0;
        int ci0 = (int)((p.X + _f.Half) / cs), cj0 = (int)((p.Z + _f.Half) / cs);
        int rc = (int)MathF.Ceiling(NearRadius / cs) + 1;
        for (int ring = 0; ring <= rc && requested < 3; ring++)
            for (int dj = -ring; dj <= ring && requested < 3; dj++)
                for (int di = -ring; di <= ring && requested < 3; di++)
                {
                    if (Math.Max(Math.Abs(di), Math.Abs(dj)) != ring) continue;
                    int ci = ci0 + di, cj = cj0 + dj;
                    if (ci < 0 || cj < 0 || ci >= _chunks || cj >= _chunks) continue;
                    var key = (ci, cj);
                    if (_near.ContainsKey(key) || _building.Contains(key)) continue;
                    if (ChunkDistance(ci, cj, p) > NearRadius) continue;
                    _building.Add(key);
                    requested++;
                    Task.Run(() => { try { _ready.Enqueue((key, BuildArrays(key.Item1, key.Item2, 1))); } catch (Exception e) { GD.PushError($"Terrain chunk {key}: {e}"); } });
                }

        // Drop near chunks that are far behind.
        List<(int, int)> drop = null;
        foreach (var (key, mi) in _near)
            if (ChunkDistance(key.Item1, key.Item2, p) > DropRadius) (drop ??= new()).Add(key);
        if (drop != null)
            foreach (var key in drop) { _near[key].QueueFree(); _near.Remove(key); _far[key].Visible = true; }
    }

    float ChunkDistance(int ci, int cj, Vector3 p)
    {
        float cs = ChunkCells * TerrainField.Cell;
        float x0 = ci * cs - _f.Half, z0 = cj * cs - _f.Half;
        float dx = MathF.Max(0f, MathF.Max(x0 - p.X, p.X - (x0 + cs)));
        float dz = MathF.Max(0f, MathF.Max(z0 - p.Z, p.Z - (z0 + cs)));
        return MathF.Sqrt(dx * dx + dz * dz);
    }

    public void SetRain(float rain) => _mat?.SetShaderParameter("wetness_rain", rain);
}
