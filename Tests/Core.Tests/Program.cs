using System;
using System.Diagnostics;
using System.IO;
using Blackwater.Core;

// Headless checks for the pure-C# core: `dotnet run --project Tests/Core.Tests -c Release [-- --map out.raw]`.
// --map writes a 1000×1000 RGB raw image of the terrain (tools/raw_to_png.py turns it into a PNG).
var root = Path.GetFullPath(Path.Combine(AppContext.BaseDirectory, "../../../../.."));
int failures = 0;
void Check(bool ok, string what) { Console.WriteLine((ok ? "  ok   " : "  FAIL ") + what); if (!ok) failures++; }

var sw = Stopwatch.StartNew();
var world = WorldData.LoadFile(Path.Combine(root, "data/world.json"));
var field = new TerrainField(world);
Console.WriteLine($"terrain {field.N}x{field.N} in {sw.ElapsedMilliseconds} ms");

foreach (var p in world.Pois)
{
    Check(field.HeightAt(p.X, p.Z) > 0.5f, $"{p.Id}: settlement on dry ground ({field.HeightAt(p.X, p.Z):F2} m)");
    Check(field.HeightAt(p.DockX, p.DockZ) < -2.5f, $"{p.Id}: dock in deep water ({field.HeightAt(p.DockX, p.DockZ):F2} m)");
}
foreach (var c in world.Channels)
    foreach (var pt in c.Points)
        if (field.HeightAt(pt.X, pt.Z) > -1.5f) Check(false, $"channel {c.Id} too shallow at {pt}");


Check(QuestCheck.Run(root, out string qmsg), "quests/npcs data consistent " + qmsg);

int mapAt = Array.IndexOf(args, "--map");
if (mapAt >= 0)
{
    const int S = 1000;
    var px = new byte[S * S * 3];
    for (int y = 0; y < S; y++)
        for (int x = 0; x < S; x++)
        {
            float wx = x * world.Size / S - world.Size / 2, wz = y * world.Size / S - world.Size / 2;
            float h = field.HeightAt(wx, wz);
            int k = (y * S + x) * 3;
            if (h < 0) { float d = MathF.Min(1f, -h / 7f); px[k] = (byte)(30 - 20 * d); px[k + 1] = (byte)(60 - 30 * d); px[k + 2] = (byte)(70 - 20 * d); }
            else { float t = MathF.Min(1f, h / 3f); px[k] = (byte)(60 + 60 * t); px[k + 1] = (byte)(80 + 50 * t); px[k + 2] = (byte)(40 + 20 * t); }
        }
    foreach (var p in world.Pois)
        for (int d = -4; d <= 4; d++)
        {
            int cx = (int)((p.X + world.Size / 2) / world.Size * S), cy = (int)((p.Z + world.Size / 2) / world.Size * S);
            void Put(int xx, int yy, byte r, byte g, byte b) { if (xx >= 0 && yy >= 0 && xx < S && yy < S) { int k = (yy * S + xx) * 3; px[k] = r; px[k + 1] = g; px[k + 2] = b; } }
            Put(cx + d, cy, 255, 40, 40); Put(cx, cy + d, 255, 40, 40);
            int dx = (int)((p.DockX + world.Size / 2) / world.Size * S), dy = (int)((p.DockZ + world.Size / 2) / world.Size * S);
            Put(dx + d, dy, 255, 230, 40); Put(dx, dy + d, 255, 230, 40);
        }
    File.WriteAllBytes(args[mapAt + 1], px);
    Console.WriteLine($"map written: {args[mapAt + 1]}");
}
Console.WriteLine(failures == 0 ? "ALL PASSED" : $"{failures} FAILED");
return failures == 0 ? 0 : 1;
