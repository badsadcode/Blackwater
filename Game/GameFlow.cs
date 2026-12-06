using System;
using System.Collections.Generic;
using System.Linq;
using Blackwater.Core;
using Blackwater.World;
using Godot;

namespace Blackwater;

/// <summary>
/// The rules of play on top of <see cref="GameProgress"/>: picking things up, quest items appearing where quests
/// need them, "use" objectives (switches), notes, discovering places, autosaves, death and sinking.
/// </summary>
public partial class GameFlow : Node
{
    Main M => Main.Instance;
    GameProgress P => M.Progress;
    GameData D => M.Data;

    readonly Dictionary<string, Pickup> _questItems = new();
    readonly Dictionary<string, Interactable> _useSpots = new();
    readonly Dictionary<string, Pickup> _scrap = new();
    float _tick, _autosaveTimer = 120f, _saveCool;
    bool _sinking;
    string _lastPoi;

    public event Action<string, string> Toast;            // title, body
    public event Action<GameData.Note> ReadNote;

    public override void _Ready()
    {
        foreach (var (id, pos, value) in M.Places.ScrapSites)
            if (!P.Collected.Contains(id)) _scrap[id] = Pickup.MakeScrap(M, id, pos, value);
        foreach (var note in D.Notes) PlaceNote(note);
        M.Player.Died += OnPlayerDied;
        M.Boat.Hit += _ => { if (P.BoatHull <= 0f && !_sinking) Sink(); };
        if (M.Director != null) M.Director.Killed += OnMiremawKilled;
        RefreshLighthouse();
    }

    void PlaceNote(GameData.Note n)
    {
        var at = M.Places.Spots.Get(n.Poi, n.Spot) + new Vector3(0.8f, 0, 0.6f);
        var paper = new MeshInstance3D { Mesh = new BoxMesh { Size = new Vector3(0.3f, 0.01f, 0.4f) }, MaterialOverride = Mats.Get(Mats.Plain, new Color(0.75f, 0.7f, 0.58f)), RotationDegrees = new Vector3(0, 23, 0) };
        var holder = new Node3D { Name = "Note_" + n.Id };
        M.AddChild(holder);
        holder.GlobalPosition = at + Vector3.Up * 0.03f;
        holder.AddChild(paper);
        Interactable.Make(holder, new Vector3(0, 0.15f, 0), new Vector3(0.8f, 0.4f, 0.8f), () => $"Read: {n.Title}", _ => { Sfx.Play2D("item_pickup", -8f); ReadNote?.Invoke(n); });
    }

    // ------------------------------------------------------------------ pickups

    public void Collect(Pickup p)
    {
        if (p.Scrap > 0)
        {
            P.Scrap += p.Scrap;
            P.Collected.Add(p.Id);
            _scrap.Remove(p.Id);
            Sfx.At(p.GlobalPosition, "scrap_pickup", 0f, 6f);
            Toast?.Invoke($"+{p.Scrap} scrap", null);
        }
        else if (p.Item != null)
        {
            P.Inventory.Add(p.Item);
            _questItems.Remove(p.Item);
            Sfx.Play2D("item_pickup");
            var item = D.Items[p.Item];
            Toast?.Invoke(item.Name, item.Text);
            CheckObjectiveProgress();
        }
        p.QueueFree();
    }

    /// <summary>What marker an NPC shows: "!" a quest to offer, "?" a quest to hand in, "" nothing.</summary>
    public string MarkerFor(string npcId)
    {
        foreach (var q in D.Quests)
        {
            if (q.Giver != npcId) continue;
            if (P.ReadyToHandIn(q)) return "?";
        }
        foreach (var q in D.Quests)
            if (q.Giver == npcId && P.Available(q)) return "!";
        return "";
    }

    void CheckObjectiveProgress()
    {
        foreach (var q in D.Quests)
            if (P.ReadyToHandIn(q) && !P.Has("toldready:" + q.Id))
            {
                P.Flags.Add("toldready:" + q.Id);
                var giver = D.Npcs[q.Giver];
                Toast?.Invoke(q.Title, $"Return to {giver.Name}.");
            }
    }

    // ------------------------------------------------------------------ quests

    public void OnQuestStarted(GameData.Quest q)
    {
        Sfx.Play2D("ui_click");
        Toast?.Invoke($"New quest: {q.Title}", q.Summary);
        SyncQuestObjects();
        Save("autosave");
    }

    public void OnQuestCompleted(GameData.Quest q, List<string> rewards)
    {
        Sfx.Play2D("quest_complete", -2f, "Music");
        Toast?.Invoke($"Quest complete: {q.Title}", string.Join("\n", rewards));
        M.Boat.RefreshUpgrades();
        RefreshLighthouse();
        SyncQuestObjects();
        Save("autosave");
    }

    /// <summary>Spawn the items and switches active quests need; remove ones no longer needed.</summary>
    void SyncQuestObjects()
    {
        var needItems = new HashSet<string>();
        var needUse = new HashSet<string>();
        foreach (var q in D.Quests)
        {
            if (!P.Active(q.Id)) continue;
            for (int i = 0; i < q.Objectives.Count; i++)
            {
                var o = q.Objectives[i];
                if (o.Type == "fetch" && !P.Inventory.Contains(o.Item)) needItems.Add(o.Item);
                // A "use" objective opens once the objectives before it are done.
                if (o.Type == "use" && !P.ObjectiveDone(q, i) && Enumerable.Range(0, i).All(k => P.ObjectiveDone(q, k))) needUse.Add($"{q.Id}:{i}");
            }
        }
        foreach (var id in _questItems.Keys.ToList()) if (!needItems.Contains(id)) { _questItems[id].QueueFree(); _questItems.Remove(id); }
        foreach (var id in needItems)
        {
            if (_questItems.ContainsKey(id)) continue;
            var (q, o) = FindObjective(id);
            var at = M.Places.Spots.Get(o.Poi, o.Spot);
            // Several items in one spot: fan them out.
            int k = _questItems.Count(kv => FindObjective(kv.Key).o.Spot == o.Spot && FindObjective(kv.Key).o.Poi == o.Poi);
            at += new Vector3(k * 0.9f, 0, -k * 0.5f);
            _questItems[id] = Pickup.QuestItem(M, id, D.Items[id].Name, at);
        }
        foreach (var key in _useSpots.Keys.ToList()) if (!needUse.Contains(key)) { _useSpots[key].QueueFree(); _useSpots.Remove(key); }
        foreach (var key in needUse)
        {
            if (_useSpots.ContainsKey(key)) continue;
            var parts = key.Split(':');
            var q = D.FindQuest(parts[0]); int i = int.Parse(parts[1]);
            var o = q.Objectives[i];
            var holder = new Node3D { Name = "Use_" + key.Replace(':', '_') };
            M.AddChild(holder);
            holder.GlobalPosition = M.Places.Spots.Get(o.Poi, o.Spot);
            // A big old lever on a post, so it reads as "operate me".
            var kit = new Kit(holder, null);
            kit.Box(new Vector3(0, 0.6f, 0), new Vector3(0.5f, 1.2f, 0.4f), Mats.Rust(new Color(0.3f, 0.32f, 0.3f), 0.7f), false);
            kit.Box(new Vector3(0, 1.35f, 0.15f), new Vector3(0.06f, 0.6f, 0.06f), Mats.Get(Mats.Plain, new Color(0.6f, 0.1f, 0.05f)), false, new Vector3(30, 0, 0));
            kit.Lamp(new Vector3(0, 1.4f, 0), new Color(1f, 0.3f, 0.1f), 0.8f, 3f, false);
            _useSpots[key] = Interactable.Make(holder, new Vector3(0, 0.8f, 0), new Vector3(1f, 1.6f, 1f), () => o.Label ?? "Operate", _ => UseObjective(q, i));
        }
    }

    (GameData.Quest q, GameData.Objective o) FindObjective(string item)
    {
        foreach (var q in D.Quests) foreach (var o in q.Objectives) if (o.Item == item) return (q, o);
        return (null, null);
    }

    void UseObjective(GameData.Quest q, int i)
    {
        P.Flags.Add($"used:{q.Id}:{i}");
        Sfx.Play2D("upgrade");
        if (q.Id == "light_at_the_end") { P.Flags.Add("lighthouse_lit"); RefreshLighthouse(); Toast?.Invoke("The lighthouse burns again", "For a moment, the whole swamp holds its breath."); }
        if (q.Id == "final_hunt")
        {
            Toast?.Invoke("The array hums", "The water starts to tremble. Something enormous is coming.");
            M.Director.StartFinale(M.Places.Spots.Get("marsh_lab", "dock"));
            Save("before_the_hunt");
        }
        SyncQuestObjects();
        CheckObjectiveProgress();
    }

    void RefreshLighthouse()
    {
        bool lit = P.Has("lighthouse_lit");
        if (M.Places.LighthouseLamp != null) M.Places.LighthouseLamp.LightEnergy = lit ? 3f : 0f;
        if (M.Places.LighthouseBeam != null) M.Places.LighthouseBeam.LightEnergy = lit ? 30f : 0f;
    }

    void OnMiremawKilled()
    {
        Toast?.Invoke("THE MIREMAW IS DEAD", "Blackwater County is quiet. Properly quiet. Go and tell everyone.");
        CheckObjectiveProgress();
        M.Ui.ShowEnding();
        Save("autosave");
    }

    // ------------------------------------------------------------------ death and sinking

    void OnPlayerDied()
    {
        M.Ui.Fade("You didn't make it.\n\nThe swamp keeps what it takes. Earl fishes you out, mostly intact.", () =>
        {
            P.PlayerHealth = 100f;
            P.Scrap = (int)(P.Scrap * 0.85f);
            RespawnAtLastDock();
        });
    }

    void Sink()
    {
        _sinking = true;
        M.Ui.Fade("The boat goes down.\n\nEarl tows her back to the outpost and patches her up. It costs you some scrap. And some dignity.", () =>
        {
            P.BoatHull = M.Progress.MaxHull(D) * 0.6f;
            P.Scrap = (int)(P.Scrap * 0.8f);
            _sinking = false;
            RespawnAtLastDock();
        });
    }

    void RespawnAtLastDock()
    {
        string poi = P.Discovered.Contains(_lastPoi ?? "") ? _lastPoi : "delta_outpost";
        var (moor, yaw) = M.Places.Moorings[poi];
        M.Boat.Teleport(moor, yaw);
        M.Player.LeaveStation();
        M.Player.BoardAt(new Vector3(0, Boat.Boat.DeckTop + 0.1f, 1f));
        if (M.Director.Mode != Creature.Director.State.Boss) M.Director.Miremaw.PlaceAt(M.Director.Miremaw.HeadPosition + Vector3.Down * 3f, Vector3.Forward);
    }

    // ------------------------------------------------------------------ save / load

    public void Save(string slot)
    {
        if (_saveCool > 0f && slot == "autosave") return;
        // Never save mid-fight: a save must not drop the player into certain death.
        var mode = M.Director?.Mode;
        if (slot == "autosave" && mode is Creature.Director.State.Charge or Creature.Director.State.Attack or Creature.Director.State.Stalk) return;
        _saveCool = 10f;
        P.PlayerOnBoat = M.Player.OnBoat;
        var pp = M.Player.OnBoat ? M.Player.Position : M.Player.GlobalPosition;
        P.PlayerPos = new[] { pp.X, pp.Y, pp.Z };
        P.PlayerYaw = M.Player.Yaw;
        var bp = M.Boat.GlobalPosition;
        P.BoatPos = new[] { bp.X, bp.Y, bp.Z };
        P.BoatYaw = M.Boat.GlobalRotation.Y;
        P.TimeOfDay = M.Env.Hour;
        using var f = FileAccess.Open($"user://save_{slot}.json", FileAccess.ModeFlags.Write);
        f?.StoreString(P.ToJson());
        if (slot != "autosave") Toast?.Invoke("Game saved", null);
    }

    public static bool HasSave(string slot) => FileAccess.FileExists($"user://save_{slot}.json");

    public static GameProgress LoadSave(string slot)
    {
        using var f = FileAccess.Open($"user://save_{slot}.json", FileAccess.ModeFlags.Read);
        return f == null ? null : GameProgress.FromJson(f.GetAsText());
    }

    // ------------------------------------------------------------------ per frame

    public override void _Process(double delta)
    {
        float dt = (float)delta;
        if (M.Paused) return;
        P.PlayTime += dt;
        _saveCool -= dt;
        _tick -= dt;
        if (_tick > 0f) return;
        _tick = 0.5f;
        // Discovering places, and remembering the last one with a dock (for respawns).
        var at = M.Player.GlobalPosition;
        foreach (var poi in M.World.Pois)
            if (new Vector2(at.X - poi.X, at.Z - poi.Z).Length() < 90f || new Vector2(at.X - poi.DockX, at.Z - poi.DockZ).Length() < 40f)
            {
                _lastPoi = poi.Id;
                if (P.Discovered.Add(poi.Id)) { Toast?.Invoke(poi.Name, "Discovered"); Save("autosave"); }
            }
        SyncQuestObjects();
        _autosaveTimer -= 0.5f;
        if (_autosaveTimer <= 0f) { _autosaveTimer = 120f; if (M.Director.PlayerSafe) Save("autosave"); }
        // Flickering lights (labs, mine).
        foreach (var n in GetTree().GetNodesInGroup("flicker"))
            if (n is Light3D l) l.LightEnergy = GD.Randf() < 0.15f ? 0.1f : 1.4f;
    }
}
