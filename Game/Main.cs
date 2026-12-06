using System;
using System.Collections.Generic;
using System.Globalization;
using Blackwater.Core;
using Blackwater.World;
using Godot;

namespace Blackwater;

/// <summary>
/// Entry point. Builds the whole game in code (no hand-made scenes to keep in sync), in this order:
/// data → environment → terrain → water → vegetation → settlements → boat → player → NPCs → creature → rules,
/// dialogue, UI, audio. Starts on the title screen (a slow camera drift over Delta Outpost at dusk).
///
/// Loading a save reloads the scene with <see cref="PendingLoad"/> so every system starts from the saved state.
///
/// Command line (after `--`):
///   --capture=name@x,y,z>tx,ty,tz[@hour];...   screenshots into captures/ and quit (fly camera, no UI)
///   --play                                     skip the title (new game, or the autosave with --continue)
///   --creature=x,y,z                           (with --capture) put the Miremaw there, surfaced
/// Debug keys (debug builds): F1 fly camera, F2 +2 hours, F3 weather, F4 +100 scrap, F5 quicksave, F9 quickload.
/// </summary>
public partial class Main : Node3D
{
    public static Main Instance { get; private set; }
    public static GameProgress PendingLoad;

    public WorldData World;
    public TerrainField Field;
    public GameData Data;
    public GameProgress Progress = new();
    public Settings Settings;
    public EnvironmentRig Env;
    public Water Water;
    public TerrainView Terrain;
    public Vegetation Vegetation;
    public Settlements Places;
    public Boat.Boat Boat;
    public Player.PlayerController Player;
    public Creature.Director Director;
    public GameFlow Game;
    public Npc.DialogueRunner Dialogue;
    public UI.Ui Ui;
    public AudioDirector Audio;
    public Debug.FlyCamera FlyCam;
    public bool Started { get; private set; }
    public bool Paused => GetTree().Paused || !Started;

    readonly List<(string name, Vector3 pos, Vector3 target, float hour)> _captures = new();
    int _captureFrame;
    float _titleT;

    public override void _Ready()
    {
        Instance = this;
        Settings = Settings.Load();
        Sfx.SetupBuses();
        Settings.Apply();
        string dataDir = ProjectSettings.GlobalizePath("res://data");
        World = WorldData.LoadFile(System.IO.Path.Combine(dataDir, "world.json"));
        Data = GameData.LoadDir(dataDir);
        Field = new TerrainField(World);
        if (PendingLoad != null) { Progress = PendingLoad; PendingLoad = null; }
        Progress.BoatHull = MathF.Min(Progress.BoatHull, Progress.MaxHull(Data));

        Env = new EnvironmentRig { Name = "Environment", Hour = Progress.TimeOfDay };
        AddChild(Env);
        Terrain = new TerrainView { Name = "Terrain" };
        AddChild(Terrain);
        Terrain.Build(Field);
        Water = new Water { Name = "Water" };
        AddChild(Water);
        Vegetation = new Vegetation { Name = "Vegetation" };
        AddChild(Vegetation);
        Vegetation.Build(Field, World);
        var placesRoot = new Node3D { Name = "Places" };
        AddChild(placesRoot);
        Places = new Settlements(placesRoot, Field, World);
        Places.BuildAll();

        // The boat, at Delta Outpost's dock (or where the save left it).
        Boat = new Boat.Boat { Name = "Boat" };
        AddChild(Boat);
        Boat.Setup(Progress, Data);
        var (moor, moorYaw) = Places.Moorings[World.StartPoi];
        if (Progress.BoatPos != null) Boat.Teleport(new Vector3(Progress.BoatPos[0], 0.6f, Progress.BoatPos[2]), Progress.BoatYaw);
        else Boat.Teleport(moor, moorYaw);
        AddBoatStations();

        Player = new Player.PlayerController { Name = "Player" };
        Player.Setup(Boat);
        if (Progress.PlayerPos != null && !Progress.PlayerOnBoat) Player.PlaceInWorld(new Vector3(Progress.PlayerPos[0], Progress.PlayerPos[1] + 0.2f, Progress.PlayerPos[2]), Progress.PlayerYaw);
        else Player.BoardAt(Progress.PlayerPos != null ? new Vector3(Progress.PlayerPos[0], global::Blackwater.Boat.Boat.DeckTop + 0.1f, Progress.PlayerPos[2]) : new Vector3(0.9f, global::Blackwater.Boat.Boat.DeckTop + 0.1f, 1.0f), Progress.PlayerYaw);

        Dialogue = new Npc.DialogueRunner { Name = "Dialogue" };
        AddChild(Dialogue);
        SpawnNpcs();

        Director = new Creature.Director { Name = "Director" };
        AddChild(Director);
        Game = new GameFlow { Name = "Game" };
        AddChild(Game);
        Ui = new UI.Ui { Name = "Ui" };
        AddChild(Ui);
        Audio = new AudioDirector { Name = "Audio" };
        AddChild(Audio);

        Game.Toast += (t, b) => Ui.Toast(t, b);
        Game.ReadNote += n => Ui.ShowNote(n.Title, n.Text);
        Boat.Hit += d => { Player.Shake = MathF.Max(Player.Shake, 0.6f + d * 0.04f); Ui.HitFlash(0.15f + d * 0.02f); };

        FlyCam = new Debug.FlyCamera { Name = "FlyCam", Far = 4000f, Near = 0.05f, Fov = 65f };
        AddChild(FlyCam);

        ParseCommandLine();
        if (_captures.Count > 0) { Ui.Visible = false; Started = false; return; }
        foreach (var arg in OS.GetCmdlineUserArgs())
            if (arg.StartsWith("--test=")) { StartPlaying(); AddChild(Debug.TestScript.For(arg["--test=".Length..])); return; }
        bool play = Array.IndexOf(OS.GetCmdlineUserArgs(), "--play") >= 0 || Progress.PlayerPos != null || _startAfterReload;
        if (_startAfterReload) { _startAfterReload = false; CallDeferred(nameof(FirstSave)); }
        if (play) StartPlaying();
        else
        {
            FlyCam.MakeCurrent();
            Ui.ShowTitle();
        }
    }

    void AddBoatStations()
    {
        var d = Boat.Deck;
        Interactable.Make(d, new Vector3(0, global::Blackwater.Boat.Boat.DeckTop + 1.1f, global::Blackwater.Boat.Boat.CabinFront + 0.7f), new Vector3(1.4f, 0.9f, 0.8f),
            () => "Take the wheel", p => p.TakeStation(global::Blackwater.Player.PlayerController.Station.Wheel));
        Interactable.Make(d, global::Blackwater.Boat.Boat.TurretMount, new Vector3(1.2f, 1.2f, 1.6f),
            () => $"Man the gun ({Boat.Turret.Weapon?.Name})", p => p.TakeStation(global::Blackwater.Player.PlayerController.Station.Gun));
        Interactable.Make(d, global::Blackwater.Boat.Boat.BenchAt + new Vector3(0, 1.0f, 0), new Vector3(1.7f, 0.7f, 0.9f),
            () => "Use the workbench", _ => Ui.OpenBench());
    }

    void SpawnNpcs()
    {
        foreach (var (id, (pos, yaw)) in Places.NpcStands)
        {
            if (!Data.Npcs.TryGetValue(id, out var data)) continue;
            Dialogue.Register(Npc.Npc.Spawn(this, id, data, data.Glb, pos, yaw));
        }
        int i = 0;
        foreach (var (pos, yaw, poi) in Places.LocalStands)
            Npc.Npc.Spawn(this, $"local_{i}", null, $"local_{i++ % 8:00}", pos, yaw);
    }

    void StartPlaying()
    {
        Started = true;
        Ui.ShowHud(true);
        Player.Activate();
        if (!Progress.Met.Contains("earl_boggins") && Progress.Quests.Count == 0)
            Ui.Toast("Delta Outpost", "Earl is waiting on the dock. Walk over and talk to him (E).");
    }

    public void NewGame()
    {
        Progress = new GameProgress();
        PendingLoad = Progress;
        GetTree().ReloadCurrentScene();
        _startAfterReload = true;
    }
    static bool _startAfterReload;
    void FirstSave() => Game.Save("autosave");

    public void LoadGame(string slot)
    {
        var p = GameFlow.LoadSave(slot);
        if (p == null) { Ui.Toast("No save found", null); return; }
        PendingLoad = p;
        SetPaused(false);
        GetTree().ReloadCurrentScene();
    }

    public void SetPaused(bool on)
    {
        GetTree().Paused = on;
        if (on) Input.MouseMode = Input.MouseModeEnum.Visible;
    }

    void ParseCommandLine()
    {
        foreach (var arg in OS.GetCmdlineUserArgs())
        {
            if (arg.StartsWith("--creature="))
            {
                var c = arg["--creature=".Length..].Split(',');
                var at = new Vector3(F(c[0]), F(c[1]), F(c[2]));
                CallDeferred(nameof(PlaceCreatureForCapture), at);
            }
            if (!arg.StartsWith("--capture=")) continue;
            foreach (var spec in arg["--capture=".Length..].Split(';'))
            {
                var parts = spec.Split('@');
                var pt = parts[1].Split('>');
                Vector3 V(string s) { var c = s.Split(','); return new Vector3(F(c[0]), F(c[1]), F(c[2])); }
                float hour = parts.Length > 2 ? F(parts[2]) : 18.5f;
                _captures.Add((parts[0], V(pt[0]), V(pt[1]), hour));
            }
        }
    }
    static float F(string s) => float.Parse(s, CultureInfo.InvariantCulture);

    void PlaceCreatureForCapture(Vector3 at)
    {
        Director.Miremaw.PlaceAt(at, Vector3.Left);
        Director.Miremaw.Depth = -0.3f; Director.Miremaw.Speed = 0f;
    }

    public override void _Process(double delta)
    {
        if (_captures.Count > 0) { RunCaptures(); return; }
        if (!Started)
        {
            // Title: a slow drift over the outpost at dusk.
            _titleT += (float)delta;
            var poi = World.FindPoi(World.StartPoi);
            var c = new Vector3(poi.DockX, 0, poi.DockZ);
            float a = _titleT * 0.03f;
            FlyCam.LookFrom(c + new Vector3(MathF.Cos(a) * 60f, 9f + MathF.Sin(_titleT * 0.1f), MathF.Sin(a) * 60f), c + new Vector3(0, 3, 0));
            return;
        }
        Env.Dread = Director.Dread;
        Water.SetRain(Env.Rain, Env.IsNight);
        Terrain.SetRain(Env.Rain);
        Mats.SetRain(Env.Rain);
    }

    public override void _UnhandledInput(InputEvent e)
    {
        if (!OS.IsDebugBuild() || e is not InputEventKey k || !k.Pressed || k.Echo || !Started) return;
        switch (k.PhysicalKeycode)
        {
            case Key.F1:
                FlyCam.Active = !FlyCam.Active;
                if (FlyCam.Active) { FlyCam.LookFrom(Player.Cam.GlobalPosition, Player.Cam.GlobalPosition - Player.Cam.GlobalBasis.Z); FlyCam.MakeCurrent(); Player.InputLocked = true; }
                else { Player.Cam.MakeCurrent(); Player.InputLocked = false; }
                break;
            case Key.F2: Env.SkipHours(2f); break;
            case Key.F3: Env.NextWeather(); break;
            case Key.F4: Progress.Scrap += 100; break;
            case Key.F5: Game.Save("manual"); break;
            case Key.F9: LoadGame("manual"); break;
        }
    }

    void RunCaptures()
    {
        var c = _captures[0];
        if (_captureFrame == 0) { Env.Hour = c.hour; Env.TimeScale = 0f; FlyCam.LookFrom(c.pos, c.target); FlyCam.MakeCurrent(); }
        _captureFrame++;
        if (_captureFrame < 100) return;
        var img = GetViewport().GetTexture().GetImage();
        string dir = ProjectSettings.GlobalizePath("res://captures");
        System.IO.Directory.CreateDirectory(dir);
        img.SavePng(System.IO.Path.Combine(dir, c.name + ".png"));
        GD.Print($"CAPTURE {c.name}");
        _captures.RemoveAt(0);
        _captureFrame = 0;
        if (_captures.Count == 0) GetTree().Quit();
    }
}
