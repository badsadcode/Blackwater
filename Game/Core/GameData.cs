using System;
using System.Collections.Generic;
using System.IO;
using System.Text.Json;

namespace Blackwater.Core;

/// <summary>
/// The designer-editable data in data/: quests.json, npcs.json, boat.json. Pure C# (no Godot types).
/// </summary>
public sealed class GameData
{
    // ------------------------------------------------------------------ quests
    public sealed class Item { public string Id, Name, Text; }
    public sealed class Objective { public string Type, Item, Poi, Spot, Text, Label; }
    public sealed class Quest
    {
        public string Id, Title, Giver, Summary; public bool Main;
        public List<string> Requires = new();
        public List<Objective> Objectives = new();
        public int RewardScrap; public List<string> RewardBlueprints = new(), RewardWeapons = new(), RewardFlags = new();
    }

    // ------------------------------------------------------------------ npcs
    /// <summary>One spoken line. Id is the voice file name (Assets/Voice/&lt;Id&gt;.wav).</summary>
    public sealed class Line { public string Id, Speaker, Text; }
    public sealed class QuestTalk { public List<Line> Offer = new(), Accept = new(), Decline = new(), Waiting = new(), Complete = new(); }
    public sealed class Npc
    {
        public string Id, Name, Poi, Idle, Glb, Partner, TalkVia;
        public List<Line> Intro = new(), Ending = new();
        public Dictionary<string, QuestTalk> Quests = new();
        public List<(string When, List<Line> Lines)> Milestones = new();
        public List<List<Line>> Chatter = new();
    }
    public sealed class Note { public string Id, Poi, Spot, Title, Text; }

    // ------------------------------------------------------------------ boat
    public sealed class Upgrade { public string Id, Label, Effect; public int Levels, Free, Base, Step; public int Cost(int level) => (int)MathF.Round(Base + Step * MathF.Pow(level, 1.5f)); }
    public sealed class Weapon { public string Id, Name, Kind, Desc; public float Damage, Rate, HeatPerShot, Cool, Spread, Range; }

    public readonly Dictionary<string, Item> Items = new();
    public readonly List<Quest> Quests = new();
    public readonly Dictionary<string, Npc> Npcs = new();
    public readonly List<Note> Notes = new();
    public List<Line> Letter = new();
    public string LetterTitle, ChoiceAccept, ChoiceDecline;
    public readonly Dictionary<string, Upgrade> Upgrades = new();
    public readonly List<Weapon> Weapons = new();
    public int Hull, RepairCostPerTen;

    public Quest FindQuest(string id) => Quests.Find(q => q.Id == id);
    public Weapon FindWeapon(string id) => Weapons.Find(w => w.Id == id);

    public static GameData LoadDir(string dataDir) => Load(
        File.ReadAllText(Path.Combine(dataDir, "quests.json")),
        File.ReadAllText(Path.Combine(dataDir, "npcs.json")),
        File.ReadAllText(Path.Combine(dataDir, "boat.json")));

    public static GameData Load(string questsJson, string npcsJson, string boatJson)
    {
        var g = new GameData();
        using (var doc = JsonDocument.Parse(questsJson))
        {
            foreach (var it in doc.RootElement.GetProperty("items").EnumerateObject())
                g.Items[it.Name] = new Item { Id = it.Name, Name = Str(it.Value, "name"), Text = Str(it.Value, "text") };
            foreach (var q in doc.RootElement.GetProperty("quests").EnumerateArray())
            {
                var quest = new Quest
                {
                    Id = Str(q, "id"), Title = Str(q, "title"), Giver = Str(q, "giver"), Summary = Str(q, "summary"),
                    Main = q.TryGetProperty("main", out var m) && m.GetBoolean(),
                };
                if (q.TryGetProperty("requires", out var req)) foreach (var r in req.EnumerateArray()) quest.Requires.Add(r.GetString());
                foreach (var o in q.GetProperty("objectives").EnumerateArray())
                    quest.Objectives.Add(new Objective { Type = Str(o, "type"), Item = Str(o, "item"), Poi = Str(o, "poi"), Spot = Str(o, "spot"), Text = Str(o, "text"), Label = Str(o, "label") });
                var rw = q.GetProperty("rewards");
                if (rw.TryGetProperty("scrap", out var sc)) quest.RewardScrap = sc.GetInt32();
                if (rw.TryGetProperty("blueprints", out var bp)) foreach (var b in bp.EnumerateArray()) quest.RewardBlueprints.Add(b.GetString());
                if (rw.TryGetProperty("weapons", out var wp)) foreach (var b in wp.EnumerateArray()) quest.RewardWeapons.Add(b.GetString());
                if (rw.TryGetProperty("flags", out var fl)) foreach (var b in fl.EnumerateArray()) quest.RewardFlags.Add(b.GetString());
                g.Quests.Add(quest);
            }
        }
        using (var doc = JsonDocument.Parse(npcsJson))
        {
            var root = doc.RootElement;
            g.ChoiceAccept = Str(root.GetProperty("player_choices"), "accept");
            g.ChoiceDecline = Str(root.GetProperty("player_choices"), "decline");
            foreach (var n in root.GetProperty("npcs").EnumerateObject())
            {
                var v = n.Value; string id = n.Name;
                var npc = new Npc
                {
                    Id = id, Name = Str(v, "name"), Poi = Str(v, "poi"), Idle = Str(v, "idle") ?? "Idle", Glb = Str(v, "glb") ?? id,
                    Partner = Str(v, "partner"), TalkVia = Str(v, "talkVia"),
                };
                npc.Intro = Lines(v, "intro", id, $"{id}_intro");
                npc.Ending = Lines(v, "ending", id, $"{id}_ending");
                if (v.TryGetProperty("quests", out var qs))
                    foreach (var q in qs.EnumerateObject())
                    {
                        string p = $"{id}_q_{q.Name}";
                        npc.Quests[q.Name] = new QuestTalk
                        {
                            Offer = Lines(q.Value, "offer", id, p + "_offer"), Accept = Lines(q.Value, "accept", id, p + "_accept"),
                            Decline = Lines(q.Value, "decline", id, p + "_decline"), Waiting = Lines(q.Value, "waiting", id, p + "_waiting"),
                            Complete = Lines(q.Value, "complete", id, p + "_complete"),
                        };
                    }
                if (v.TryGetProperty("milestones", out var ms))
                    foreach (var m in ms.EnumerateObject())
                        npc.Milestones.Add((m.Name, Lines(ms, m.Name, id, $"{id}_m_{m.Name.Replace(':', '_')}")));
                if (v.TryGetProperty("chatter", out var ch))
                {
                    int i = 1;
                    foreach (var set in ch.EnumerateArray()) { npc.Chatter.Add(LinesOf(set, id, $"{id}_chatter_{i}")); i++; }
                }
                g.Npcs[id] = npc;
            }
            var letter = root.GetProperty("letter");
            g.LetterTitle = Str(letter, "title");
            g.Letter = Lines(letter, "lines", "narrator", "letter");
            foreach (var nt in root.GetProperty("notes").EnumerateArray())
                g.Notes.Add(new Note { Id = Str(nt, "id"), Poi = Str(nt, "poi"), Spot = Str(nt, "spot"), Title = Str(nt, "title"), Text = Str(nt, "text") });
        }
        using (var doc = JsonDocument.Parse(boatJson))
        {
            var root = doc.RootElement;
            g.Hull = root.GetProperty("hull").GetInt32();
            g.RepairCostPerTen = root.GetProperty("repairCostPerTenHull").GetInt32();
            foreach (var u in root.GetProperty("upgrades").EnumerateObject())
                g.Upgrades[u.Name] = new Upgrade
                {
                    Id = u.Name, Label = Str(u.Value, "label"), Effect = Str(u.Value, "effect"),
                    Levels = u.Value.GetProperty("levels").GetInt32(), Free = u.Value.GetProperty("free").GetInt32(),
                    Base = u.Value.GetProperty("base").GetInt32(), Step = u.Value.GetProperty("step").GetInt32(),
                };
            foreach (var w in root.GetProperty("weapons").EnumerateArray())
                g.Weapons.Add(new Weapon
                {
                    Id = Str(w, "id"), Name = Str(w, "name"), Kind = Str(w, "kind"), Desc = Str(w, "desc"),
                    Damage = w.GetProperty("damage").GetSingle(), Rate = w.GetProperty("rate").GetSingle(),
                    HeatPerShot = w.GetProperty("heatPerShot").GetSingle(), Cool = w.GetProperty("cool").GetSingle(),
                    Spread = w.GetProperty("spread").GetSingle(), Range = w.GetProperty("range").GetSingle(),
                });
        }
        return g;
    }

    static string Str(JsonElement e, string name) => e.TryGetProperty(name, out var v) && v.ValueKind == JsonValueKind.String ? v.GetString() : null;

    static List<Line> Lines(JsonElement parent, string name, string speaker, string idPrefix) =>
        parent.TryGetProperty(name, out var arr) ? LinesOf(arr, speaker, idPrefix) : new List<Line>();

    /// <summary>"@clyde text" = Clyde speaks this line (the id still belongs to this conversation).</summary>
    static List<Line> LinesOf(JsonElement arr, string speaker, string idPrefix)
    {
        var list = new List<Line>(); int n = 1;
        foreach (var l in arr.EnumerateArray())
        {
            string text = l.GetString(), who = speaker;
            if (text.StartsWith('@')) { int sp = text.IndexOf(' '); who = text[1..sp]; text = text[(sp + 1)..]; }
            list.Add(new Line { Id = $"{idPrefix}_{n++}", Speaker = who, Text = text });
        }
        return list;
    }
}
