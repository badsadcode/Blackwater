using System;
using System.Threading.Tasks;

namespace Blackwater.Core;

/// <summary>
/// The ground of Blackwater County as a height grid (2 m cells over 4 × 4 km), built from <see cref="WorldData"/>:
///   1. low, lumpy swamp land (0.3–2.5 m above the water) with flooded hollows (shallow standing water);
///   2. channels carved along the traced waterways (deep in the middle: the Miremaw hunts there);
///   3. lakes and the southern bay;
///   4. settlement pads (dry ground to build on) and a deep basin at every dock.
/// Also a signed distance to the shore (+ on land, − in water) for vegetation and props.
/// Pure C# (no Godot types).
/// </summary>
public sealed class TerrainField
{
    public const float Cell = 2f;
    public readonly int N;            // grid is N × N vertices
    public readonly float Half;       // world spans [-Half, Half]
    public readonly float[] H;        // height, metres (water level is 0)
    public readonly float[] Shore;    // signed distance to the waterline, metres (+ land)
    public readonly byte[] Channel;   // 1 where a traced channel/lake is (open, navigable water)
    readonly WorldData _w;

    public TerrainField(WorldData w, int seed = 1337)
    {
        _w = w;
        Half = w.Size * 0.5f;
        N = (int)(w.Size / Cell) + 1;
        H = new float[N * N];
        Shore = new float[N * N];
        Channel = new byte[N * N];

        // 1. Base land.
        Parallel.For(0, N, j =>
        {
            for (int i = 0; i < N; i++)
            {
                float x = i * Cell - Half, z = j * Cell - Half;
                float h = 1.05f + 0.75f * Noise.Fbm(x / 340f, z / 340f, seed, 4) + 0.3f * Noise.Fbm(x / 55f, z / 55f, seed + 7, 3);
                // Flooded woodland: wide hollows a hand's depth under water.
                float bog = Noise.Fbm(x / 210f, z / 210f, seed + 21, 3);
                if (bog < -0.12f) h -= MathUtil.Smoothstep(-0.12f, -0.5f, bog) * 1.8f;
                // The county's edge: higher, drier ground (a natural wall of forest).
                float edge = MathF.Max(MathF.Abs(x), MathF.Abs(z));
                h += MathUtil.Smoothstep(Half - 160f, Half - 20f, edge) * 4f;
                H[j * N + i] = h;
            }
        });

        // 2. Channels.
        foreach (var ch in w.Channels)
            for (int s = 0; s + 1 < ch.Points.Count; s++)
                CarveSegment(ch.Points[s], ch.Points[s + 1], ch.Width * 0.5f, ch.Depth, seed);

        // 3. Lakes.
        foreach (var l in w.Lakes) CarveLake(l, seed);

        // 4. Settlements: a dry pad around the buildings, a ridge to the dock, a basin at the dock.
        foreach (var p in w.Pois) ShapePoi(p);

        ComputeShoreDistance();
    }

    int Idx(float x, float z, out bool inside)
    {
        int i = (int)MathF.Round((x + Half) / Cell), j = (int)MathF.Round((z + Half) / Cell);
        inside = i >= 0 && j >= 0 && i < N && j < N;
        return inside ? j * N + i : -1;
    }

    void ForCells(float x0, float z0, float x1, float z1, Action<int, float, float> body)
    {
        int i0 = Math.Max(0, (int)MathF.Floor((x0 + Half) / Cell)), i1 = Math.Min(N - 1, (int)MathF.Ceiling((x1 + Half) / Cell));
        int j0 = Math.Max(0, (int)MathF.Floor((z0 + Half) / Cell)), j1 = Math.Min(N - 1, (int)MathF.Ceiling((z1 + Half) / Cell));
        Parallel.For(j0, j1 + 1, j =>
        {
            for (int i = i0; i <= i1; i++) body(j * N + i, i * Cell - Half, j * Cell - Half);
        });
    }

    /// <summary>Channel cross-section: a smooth bowl, then a muddy bank rising to the land.</summary>
    static float Bowl(float t, float depth) => -depth * MathF.Pow(MathF.Max(0f, 1f - t * t), 0.55f) - 0.35f;

    void CarveSegment((float X, float Z) a, (float X, float Z) b, float half, float depth, int seed)
    {
        const float bank = 14f;
        float reach = half * 1.3f + bank + 8f;
        ForCells(MathF.Min(a.X, b.X) - reach, MathF.Min(a.Z, b.Z) - reach, MathF.Max(a.X, b.X) + reach, MathF.Max(a.Z, b.Z) + reach, (k, x, z) =>
        {
            // Domain warp: the traced polylines become meanders.
            float wx = x + 14f * Noise.Fbm(x / 160f, z / 160f, seed + 40, 2), wz = z + 14f * Noise.Fbm(x / 160f + 31f, z / 160f, seed + 41, 2);
            x = wx; z = wz;
            float abx = b.X - a.X, abz = b.Z - a.Z;
            float t = Math.Clamp(((x - a.X) * abx + (z - a.Z) * abz) / (abx * abx + abz * abz), 0f, 1f);
            float dx = x - (a.X + abx * t), dz = z - (a.Z + abz * t);
            float d = MathF.Sqrt(dx * dx + dz * dz);
            // Ragged banks: width breathes along the channel.
            float hw = half * (1f + 0.22f * Noise.Fbm(x / 70f, z / 70f, seed + 50, 2)) + 3f * Noise.Gradient(x / 12f, z / 12f, seed + 51);
            float carved;
            if (d < hw) { carved = Bowl(d / hw, depth); Channel[k] = 1; }
            else carved = MathUtil.Lerp(-0.35f, H[k], MathUtil.Smoothstep(0f, bank, d - hw));
            if (carved < H[k]) H[k] = carved;
        });
    }

    void CarveLake(WorldData.Lake l, int seed)
    {
        float reach = MathF.Max(l.Rx, l.Rz) * 1.4f + 20f;
        ForCells(l.X - reach, l.Z - reach, l.X + reach, l.Z + reach, (k, x, z) =>
        {
            float ux = (x - l.X) / l.Rx, uz = (z - l.Z) / l.Rz;
            float r = MathF.Sqrt(ux * ux + uz * uz) + 0.12f * Noise.Fbm(x / 90f, z / 90f, seed + 60, 3);
            float carved;
            if (r < 1f) { carved = Bowl(r, l.Depth); Channel[k] = 1; }
            else carved = MathUtil.Lerp(-0.35f, H[k], MathUtil.Smoothstep(1f, 1.25f, r));
            if (carved < H[k]) H[k] = carved;
        });
    }

    void ShapePoi(WorldData.Poi p)
    {
        // Dry pad.
        const float pad = 62f;
        ForCells(p.X - pad - 30, p.Z - pad - 30, p.X + pad + 30, p.Z + pad + 30, (k, x, z) =>
        {
            float d = MathF.Sqrt((x - p.X) * (x - p.X) + (z - p.Z) * (z - p.Z));
            float wgt = MathUtil.Smoothstep(pad + 30f, pad, d);
            float target = 1.25f;
            // Never fill in a navigable channel beyond the buildings themselves.
            if (Channel[k] == 1 && d > 38f) return;
            if (H[k] < target) H[k] = MathUtil.Lerp(H[k], target, wgt);
        });
        // A ridge from the pad to the shore near the dock, and a basin at the dock.
        float ddx = p.DockX - p.X, ddz = p.DockZ - p.Z, len = MathF.Sqrt(ddx * ddx + ddz * ddz);
        if (len < 1f) return;
        float ux = ddx / len, uz = ddz / len;
        float ridgeEnd = MathF.Max(0f, len - 26f);
        ForCells(MathF.Min(p.X, p.DockX) - 40, MathF.Min(p.Z, p.DockZ) - 40, MathF.Max(p.X, p.DockX) + 40, MathF.Max(p.Z, p.DockZ) + 40, (k, x, z) =>
        {
            float along = (x - p.X) * ux + (z - p.Z) * uz;
            float across = MathF.Abs(-(x - p.X) * uz + (z - p.Z) * ux);
            if (along > 0f && along < ridgeEnd)
            {
                float wgt = MathUtil.Smoothstep(9f, 4f, across) * MathUtil.Smoothstep(ridgeEnd, ridgeEnd - 10f, along);
                if (H[k] < 1.0f) H[k] = MathUtil.Lerp(H[k], 1.0f, wgt);
            }
            float dd = MathF.Sqrt((x - p.DockX) * (x - p.DockX) + (z - p.DockZ) * (z - p.DockZ));
            if (dd < 22f)
            {
                float basin = Bowl(dd / 22f, 4.5f);
                if (basin < H[k]) { H[k] = basin; Channel[k] = 1; }
            }
        });
    }

    /// <summary>Two-pass chamfer distance to the waterline (cells where the sign of H changes).</summary>
    void ComputeShoreDistance()
    {
        const float big = 1e6f, diag = Cell * 1.41421f;
        var land = new float[N * N]; var water = new float[N * N];
        for (int k = 0; k < N * N; k++) { land[k] = H[k] >= 0f ? big : 0f; water[k] = H[k] < 0f ? big : 0f; }
        Chamfer(land, diag); Chamfer(water, diag);
        for (int k = 0; k < N * N; k++) Shore[k] = H[k] >= 0f ? land[k] : -water[k];
    }

    void Chamfer(float[] d, float diag)
    {
        for (int j = 0; j < N; j++)
            for (int i = 0; i < N; i++)
            {
                int k = j * N + i; float v = d[k];
                if (i > 0) v = MathF.Min(v, d[k - 1] + Cell);
                if (j > 0) { v = MathF.Min(v, d[k - N] + Cell); if (i > 0) v = MathF.Min(v, d[k - N - 1] + diag); if (i < N - 1) v = MathF.Min(v, d[k - N + 1] + diag); }
                d[k] = v;
            }
        for (int j = N - 1; j >= 0; j--)
            for (int i = N - 1; i >= 0; i--)
            {
                int k = j * N + i; float v = d[k];
                if (i < N - 1) v = MathF.Min(v, d[k + 1] + Cell);
                if (j < N - 1) { v = MathF.Min(v, d[k + N] + Cell); if (i < N - 1) v = MathF.Min(v, d[k + N + 1] + diag); if (i > 0) v = MathF.Min(v, d[k + N - 1] + diag); }
                d[k] = v;
            }
    }

    // ------------------------------------------------------------------ sampling (bilinear)

    public float HeightAt(float x, float z) => Sample(H, x, z);
    public float ShoreAt(float x, float z) => Sample(Shore, x, z);
    public bool IsChannel(float x, float z) { int k = Idx(x, z, out bool ok); return ok && Channel[k] == 1; }

    float Sample(float[] a, float x, float z)
    {
        float fx = Math.Clamp((x + Half) / Cell, 0f, N - 1.001f), fz = Math.Clamp((z + Half) / Cell, 0f, N - 1.001f);
        int i = (int)fx, j = (int)fz; float u = fx - i, v = fz - j;
        int k = j * N + i;
        return MathUtil.Lerp(MathUtil.Lerp(a[k], a[k + 1], u), MathUtil.Lerp(a[k + N], a[k + N + 1], u), v);
    }

    /// <summary>Walks from the POI centre towards its dock and returns the first point over water (the shore).</summary>
    public (float X, float Z) ShorePointToward(WorldData.Poi p)
    {
        float dx = p.DockX - p.X, dz = p.DockZ - p.Z, len = MathF.Sqrt(dx * dx + dz * dz);
        for (float s = 0; s < len; s += 1f)
        {
            float x = p.X + dx / len * s, z = p.Z + dz / len * s;
            if (HeightAt(x, z) < 0.05f) return (x, z);
        }
        return (p.DockX, p.DockZ);
    }
}
