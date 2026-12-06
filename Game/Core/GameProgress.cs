using System;
using System.Collections.Generic;
using System.IO;
using System.Linq;
using System.Text.Json;

namespace Blackwater.Core;

public enum QuestState { NotStarted, Active, Done }

/// <summary>
/// Everything that is saved: the player's progress through Blackwater. Plain fields so it serialises as-is
/// (user://save_*.json). The rules that change it (quests, rewards, upgrades, dialogue choice) live here too,
/// so they can be tested headlessly. Pure C# (no Godot types).
/// </summary>
public sealed class GameProgress
{
    public int Version = 1;
    public int Scrap;
    public float PlayerHealth = 100, BoatHull = 100;
    public Dictionary<string, int> Upgrades = new() { ["speed"] = 0, ["armor"] = 0, ["weapons"] = 0 };
    public HashSet<string> Blueprints = new();
    public HashSet<string> WeaponsUnlocked = new() { "rustbucket" };
    public string EquippedWeapon = "rustbucket";
    public HashSet<string> Flags = new();
    public Dictionary<string, QuestState> Quests = new();
    public HashSet<string> Inventory = new();         // quest items carried
    public HashSet<string> Collected = new();         // scrap piles / pickups already taken (by id)
    public HashSet<string> Discovered = new();        // POIs visited
    public HashSet<string> Met = new();               // NPCs spoken to
    public HashSet<string> Seen = new();              // milestone conversations already heard
    public Dictionary<string, int> ChatterIndex = new();
    public string TrackedQuest;
    public float[] PlayerPos, BoatPos; public float BoatYaw, PlayerYaw; public bool PlayerOnBoat = true;
    public float TimeOfDay = 18.5f;                   // hours; the game starts at dusk
    public int CreatureWounds;                        // encounters it has retreated from (it comes back angrier)
    public float PlayTime;

    // ------------------------------------------------------------------ queries

    public QuestState State(string q) => Quests.TryGetValue(q, out var s) ? s : QuestState.NotStarted;
    public bool Done(string q) => State(q) == QuestState.Done;
    public bool Active(string q) => State(q) == QuestState.Active;
    public bool Has(string flag) => Flags.Contains(flag);

    /// <summary>"flag:x", "done:q", "active:q", optionally prefixed with '!'.</summary>
    public bool Test(string cond)
    {
        bool neg = cond.StartsWith('!'); if (neg) cond = cond[1..];
        int c = cond.IndexOf(':');
        string kind = c < 0 ? "flag" : cond[..c], arg = c < 0 ? cond : cond[(c + 1)..];
        bool r = kind switch { "flag" => Has(arg), "done" => Done(arg), "active" => Active(arg), _ => false };
        return neg ? !r : r;
    }

    public bool ObjectiveDone(GameData.Quest q, int i)
    {
        var o = q.Objectives[i];
        return o.Type switch
        {
            "fetch" => Inventory.Contains(o.Item) || Done(q.Id),
            "use" => Has($"used:{q.Id}:{i}") || Done(q.Id),
            "survive" => Has("miremaw_dead"),
            _ => false,
        };
    }

    public bool ReadyToHandIn(GameData.Quest q) => Active(q.Id) && Enumerable.Range(0, q.Objectives.Count).All(i => ObjectiveDone(q, i));

    public bool Available(GameData.Quest q) => State(q.Id) == QuestState.NotStarted && q.Requires.All(Done);

    /// <summary>The first not-yet-done objective of a quest (for the tracker and map), or -1.</summary>
    public int CurrentObjective(GameData.Quest q)
    {
        for (int i = 0; i < q.Objectives.Count; i++) if (!ObjectiveDone(q, i)) return i;
        return -1;
    }

    // ------------------------------------------------------------------ actions

    public void StartQuest(GameData.Quest q) { Quests[q.Id] = QuestState.Active; TrackedQuest ??= q.Id; if (!Active(TrackedQuest)) TrackedQuest = q.Id; }

    /// <summary>Hand in: take the quest items, give the rewards. Returns a short description of the rewards.</summary>
    public List<string> CompleteQuest(GameData data, GameData.Quest q)
    {
        var got = new List<string>();
        Quests[q.Id] = QuestState.Done;
        foreach (var o in q.Objectives) if (o.Item != null) Inventory.Remove(o.Item);
        if (q.RewardScrap > 0) { Scrap += q.RewardScrap; got.Add($"+{q.RewardScrap} scrap"); }
        foreach (var b in q.RewardBlueprints) { Blueprints.Add(b); got.Add($"Blueprint: {data.Upgrades[b].Label} (levels {data.Upgrades[b].Free + 1}-{data.Upgrades[b].Levels})"); }
        foreach (var w in q.RewardWeapons) { WeaponsUnlocked.Add(w); got.Add($"Weapon: {data.FindWeapon(w)?.Name ?? w}"); }
        foreach (var f in q.RewardFlags)
        {
            Flags.Add(f);
            if (f == "searchlight") got.Add("Boat searchlight (L)");
            if (f == "workbench") got.Add("Boat workbench unlocked");
        }
        if (TrackedQuest == q.Id) TrackedQuest = Quests.Where(kv => kv.Value == QuestState.Active).Select(kv => kv.Key).FirstOrDefault();
        return got;
    }

    public enum UpgradeResult { Ok, Maxed, NeedBlueprint, NeedScrap, NeedWorkbench }

    public UpgradeResult CanUpgrade(GameData data, string cat)
    {
        var u = data.Upgrades[cat]; int lvl = Upgrades[cat];
        if (!Has("workbench")) return UpgradeResult.NeedWorkbench;
        if (lvl >= u.Levels) return UpgradeResult.Maxed;
        if (lvl + 1 > u.Free && !Blueprints.Contains(cat)) return UpgradeResult.NeedBlueprint;
        if (Scrap < u.Cost(lvl + 1)) return UpgradeResult.NeedScrap;
        return UpgradeResult.Ok;
    }

    public bool TryUpgrade(GameData data, string cat)
    {
        if (CanUpgrade(data, cat) != UpgradeResult.Ok) return false;
        Scrap -= data.Upgrades[cat].Cost(Upgrades[cat] + 1);
        Upgrades[cat]++;
        if (cat == "armor") BoatHull += 15;   // new plates come undamaged
        return true;
    }

    public float MaxHull(GameData data) => data.Hull + 15 * Upgrades["armor"];

    public int RepairCost(GameData data) => (int)MathF.Ceiling((MaxHull(data) - BoatHull) / 10f) * data.RepairCostPerTen;

    public bool TryRepair(GameData data)
    {
        int cost = RepairCost(data);
        if (cost <= 0 || !Has("workbench")) return false;
        if (Scrap < cost)
        {
            // Partial repair: whatever the scrap buys.
            int tens = Scrap / data.RepairCostPerTen; if (tens == 0) return false;
            Scrap -= tens * data.RepairCostPerTen; BoatHull = MathF.Min(MaxHull(data), BoatHull + tens * 10); return true;
        }
        Scrap -= cost; BoatHull = MaxHull(data); return true;
    }

    // ------------------------------------------------------------------ dialogue

    public enum TalkKind { Intro, Offer, Complete, Milestone, Waiting, Chatter, Ending }

    /// <summary>What an NPC says when the player talks to them now (and what happens after).</summary>
    public sealed class Conversation
    {
        public TalkKind Kind; public string Npc; public string Quest; public string MilestoneKey;
        public List<GameData.Line> Lines = new();
    }

    /// <summary>
    /// Priority: first meeting (intro, then straight into an offer if there is one) → hand in a finished quest →
    /// an unheard story milestone → offer an available quest → remind about an active one → chatter.
    /// After the Miremaw is dead: the ending line (once), then chatter.
    /// </summary>
    public Conversation NextConversation(GameData data, string npcId)
    {
        var npc = data.Npcs[npcId];
        var conv = new Conversation { Npc = npcId };
        bool first = !Met.Contains(npcId);
        if (first) { conv.Kind = TalkKind.Intro; conv.Lines.AddRange(npc.Intro); }

        var mine = data.Quests.Where(q => q.Giver == npcId).ToList();
        var handIn = mine.FirstOrDefault(q => ReadyToHandIn(q));
        if (handIn != null && npc.Quests.TryGetValue(handIn.Id, out var ht))
        {
            conv.Kind = TalkKind.Complete; conv.Quest = handIn.Id; conv.Lines.AddRange(ht.Complete); return conv;
        }
        if (Has("miremaw_dead") && npc.Ending.Count > 0 && !Seen.Contains(npcId + ":ending"))
        {
            conv.Kind = TalkKind.Ending; conv.MilestoneKey = npcId + ":ending"; conv.Lines.AddRange(npc.Ending); return conv;
        }
        if (!first)
            foreach (var (when, lines) in npc.Milestones)
                if (!Seen.Contains(npcId + ":" + when) && Test(when))
                {
                    conv.Kind = TalkKind.Milestone; conv.MilestoneKey = npcId + ":" + when; conv.Lines.AddRange(lines); return conv;
                }
        var offer = mine.FirstOrDefault(Available);
        if (offer != null && npc.Quests.TryGetValue(offer.Id, out var ot))
        {
            conv.Kind = TalkKind.Offer; conv.Quest = offer.Id; conv.Lines.AddRange(ot.Offer); return conv;
        }
        if (first) return conv;
        var active = mine.FirstOrDefault(q => Active(q.Id));
        if (active != null && npc.Quests.TryGetValue(active.Id, out var at))
        {
            conv.Kind = TalkKind.Waiting; conv.Quest = active.Id; conv.Lines.AddRange(at.Waiting); return conv;
        }
        conv.Kind = TalkKind.Chatter;
        if (npc.Chatter.Count > 0)
        {
            ChatterIndex.TryGetValue(npcId, out int ci);
            conv.Lines.AddRange(npc.Chatter[ci % npc.Chatter.Count]);
            ChatterIndex[npcId] = ci + 1;
        }
        return conv;
    }

    /// <summary>Called when a conversation has been heard to the end (before any choice).</summary>
    public void Heard(Conversation c)
    {
        Met.Add(c.Npc);
        if (c.MilestoneKey != null) Seen.Add(c.MilestoneKey);
    }

    // ------------------------------------------------------------------ save / load

    static readonly JsonSerializerOptions Json = new() { IncludeFields = true, WriteIndented = true };
    public string ToJson() => JsonSerializer.Serialize(this, Json);
    public static GameProgress FromJson(string s) => JsonSerializer.Deserialize<GameProgress>(s, Json);
    public GameProgress Clone() => FromJson(ToJson());
}

/// <summary>Consistency checks for the data files (run by the headless tests).</summary>
public static class QuestCheck
{
    public static bool Run(string root, out string message)
    {
        var errors = new List<string>();
        var data = GameData.LoadDir(Path.Combine(root, "data"));
        var world = WorldData.LoadFile(Path.Combine(root, "data/world.json"));
        string[] spots = { "house", "shed", "dock", "yard", "wreck" };
        foreach (var q in data.Quests)
        {
            if (!data.Npcs.TryGetValue(q.Giver, out var giver)) errors.Add($"{q.Id}: giver {q.Giver} missing");
            else if (!giver.Quests.ContainsKey(q.Id)) errors.Add($"{q.Id}: {q.Giver} has no dialogue for it");
            foreach (var r in q.Requires) if (data.FindQuest(r) == null) errors.Add($"{q.Id}: requires unknown {r}");
            foreach (var o in q.Objectives)
            {
                if (o.Item != null && !data.Items.ContainsKey(o.Item)) errors.Add($"{q.Id}: unknown item {o.Item}");
                if (o.Poi != null && world.FindPoi(o.Poi) == null) errors.Add($"{q.Id}: unknown poi {o.Poi}");
                if (o.Spot != null && Array.IndexOf(spots, o.Spot) < 0) errors.Add($"{q.Id}: unknown spot {o.Spot}");
            }
            foreach (var w in q.RewardWeapons) if (data.FindWeapon(w) == null) errors.Add($"{q.Id}: unknown weapon {w}");
        }
        foreach (var n in data.Npcs.Values) if (world.FindPoi(n.Poi) == null) errors.Add($"npc {n.Id}: unknown poi {n.Poi}");
        var ids = new HashSet<string>();
        foreach (var n in data.Npcs.Values)
            foreach (var l in n.Intro.Concat(n.Ending).Concat(n.Quests.Values.SelectMany(t => t.Offer.Concat(t.Accept).Concat(t.Decline).Concat(t.Waiting).Concat(t.Complete)))
                         .Concat(n.Milestones.SelectMany(m => m.Lines)).Concat(n.Chatter.SelectMany(c => c)))
                if (!ids.Add(l.Id)) errors.Add($"duplicate line id {l.Id}");

        // Play the main story through on paper: every main quest must become available in order.
        var p = new GameProgress();
        int guard = 0;
        while (guard++ < 100)
        {
            var next = data.Quests.FirstOrDefault(q => p.Available(q));
            if (next == null) break;
            p.StartQuest(next);
            foreach (var o in next.Objectives) if (o.Item != null) p.Inventory.Add(o.Item);
            for (int i = 0; i < next.Objectives.Count; i++) if (next.Objectives[i].Type == "use") p.Flags.Add($"used:{next.Id}:{i}");
            if (next.Objectives.Any(o => o.Type == "survive")) p.Flags.Add("miremaw_dead");
            if (!p.ReadyToHandIn(next)) { errors.Add($"{next.Id}: can't be handed in after its objectives"); break; }
            p.CompleteQuest(data, next);
        }
        foreach (var q in data.Quests) if (!p.Done(q.Id)) errors.Add($"{q.Id}: never becomes available");
        var rt = GameProgress.FromJson(p.ToJson());
        if (rt.Scrap != p.Scrap || rt.Quests.Count != p.Quests.Count) errors.Add("save round-trip lost data");

        message = errors.Count == 0 ? $"({data.Quests.Count} quests, {ids.Count} lines)" : string.Join("; ", errors);
        return errors.Count == 0;
    }
}
