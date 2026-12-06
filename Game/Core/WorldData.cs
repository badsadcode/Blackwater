using System;
using System.Collections.Generic;
using System.IO;
using System.Text.Json;

namespace Blackwater.Core;

/// <summary>
/// data/world.json: Blackwater's geography, traced from the map (tools/trace_map.py writes it).
/// World space: metres, x east, z south (north is -Z), y up, water level y = 0, centred on (0, 0).
/// </summary>
public sealed class WorldData
{
    public sealed class Channel { public string Id; public float Width, Depth; public List<(float X, float Z)> Points = new(); }
    public sealed class Lake { public string Id; public float X, Z, Rx, Rz, Depth; }
    public sealed class Poi { public string Id, Name, Npc; public float X, Z, DockX, DockZ; }
    public sealed class Zone { public string Id; public float X, Z, Radius; }

    public float Size;
    public readonly List<Channel> Channels = new();
    public readonly List<Lake> Lakes = new();
    public readonly List<Poi> Pois = new();
    public readonly List<Zone> ThreatZones = new();
    public string StartPoi;

    public Poi FindPoi(string id) => Pois.Find(p => p.Id == id);

    public static WorldData Load(string json)
    {
        using var doc = JsonDocument.Parse(json);
        var r = doc.RootElement;
        var w = new WorldData { Size = r.GetProperty("size").GetSingle() };
        foreach (var c in r.GetProperty("channels").EnumerateArray())
        {
            var ch = new Channel { Id = c.GetProperty("id").GetString(), Width = c.GetProperty("width").GetSingle(), Depth = c.GetProperty("depth").GetSingle() };
            foreach (var p in c.GetProperty("points").EnumerateArray()) ch.Points.Add((p[0].GetSingle(), p[1].GetSingle()));
            w.Channels.Add(ch);
        }
        foreach (var l in r.GetProperty("lakes").EnumerateArray())
        {
            var c = l.GetProperty("centre"); var rad = l.GetProperty("radius");
            w.Lakes.Add(new Lake { Id = l.GetProperty("id").GetString(), X = c[0].GetSingle(), Z = c[1].GetSingle(), Rx = rad[0].GetSingle(), Rz = rad[1].GetSingle(), Depth = l.GetProperty("depth").GetSingle() });
        }
        foreach (var p in r.GetProperty("pois").EnumerateArray())
        {
            var c = p.GetProperty("centre"); var d = p.GetProperty("dock");
            w.Pois.Add(new Poi
            {
                Id = p.GetProperty("id").GetString(), Name = p.GetProperty("name").GetString(),
                Npc = p.GetProperty("npc").ValueKind == JsonValueKind.Null ? null : p.GetProperty("npc").GetString(),
                X = c[0].GetSingle(), Z = c[1].GetSingle(), DockX = d[0].GetSingle(), DockZ = d[1].GetSingle(),
            });
        }
        foreach (var z in r.GetProperty("threatZones").EnumerateArray())
        {
            var c = z.GetProperty("centre");
            w.ThreatZones.Add(new Zone { Id = z.GetProperty("id").GetString(), X = c[0].GetSingle(), Z = c[1].GetSingle(), Radius = z.GetProperty("radius").GetSingle() });
        }
        w.StartPoi = r.GetProperty("start").GetProperty("poi").GetString();
        return w;
    }

    public static WorldData LoadFile(string path) => Load(File.ReadAllText(path));
}
