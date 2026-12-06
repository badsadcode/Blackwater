using System;
using System.Collections.Generic;
using Blackwater.Player;
using Godot;

namespace Blackwater.Debug;

/// <summary>
/// Scripted play-throughs for checking the game without hands on the keyboard (`-- --test=name`):
/// each test is a list of timed steps; "shot:name" saves the current (player) view to captures/name.png.
/// Prints TEST lines (positions, speeds, states) so a run can be read from the log. Quits at the end.
///   drive      take the wheel, throttle up, steer, check the boat moves and turns; walk on the moving deck
///   encounter  meet the Miremaw: it stalks, charges and bites; the gunner shoots back
///   talk       talk to Earl, accept the first quest
/// </summary>
public partial class TestScript : Node
{
    readonly List<(float at, Action step)> _steps = new();
    float _t; int _next;
    static Main M => Main.Instance;

    public static TestScript For(string name)
    {
        var t = new TestScript { Name = "Test_" + name, ProcessMode = ProcessModeEnum.Always };
        var b = Main.Instance.Boat; var p = Main.Instance.Player;
        void Log(string what) => GD.Print($"TEST {name} t={t._t:0.0} {what} boat={b.GlobalPosition.X:0.0},{b.GlobalPosition.Y:0.00},{b.GlobalPosition.Z:0.0} v={b.ForwardSpeed:0.0} hull={Main.Instance.Progress.BoatHull:0} onboat={p.OnBoat} player={p.GlobalPosition.X:0.0},{p.GlobalPosition.Y:0.00},{p.GlobalPosition.Z:0.0} mode={Main.Instance.Director.Mode}");
        switch (name)
        {
            case "drive":
                t.At(1f, () => { Log("start"); p.TakeStation(PlayerController.Station.Wheel); });
                t.At(1.5f, () => t.Shot("drive_wheel"));
                t.At(2f, () => { b.ThrottleUp(); b.ThrottleUp(); b.ThrottleUp(); Log("throttle 3"); });
                t.At(10f, () => { Log("cruising"); t.Shot("drive_cruise"); p.LeaveStation(); b.Steer = 0.8f; });
                t.At(16f, () => { Log("turned"); b.Steer = 0f; });
                t.At(16.5f, () => { p.SetLook(Mathf.Pi, -0.15f); });
                t.At(19f, () => { Log("left wheel, throttle held"); t.Shot("drive_deck"); });
                t.At(24f, () => { Log("end"); });
                break;
            case "encounter":
                t.At(0.2f, () => { b.Teleport(new Vector3(234, 0.2f, 517), 0f); });
                t.At(0.5f, () => { M.Progress.Flags.Add("met_miremaw"); p.TakeStation(PlayerController.Station.Gun); b.ThrottleUp(); b.ThrottleUp(); });
                t.At(1f, () => { var d = M.Director; d.Miremaw.PlaceAt(b.GlobalPosition + new Vector3(60, -3, 30), Vector3.Left); typeof(Creature.Director).GetMethod("Enter", System.Reflection.BindingFlags.NonPublic | System.Reflection.BindingFlags.Instance).Invoke(d, new object[] { Creature.Director.State.Stalk }); Log("stalk"); });
                t.At(6f, () => { Log("stalking"); AimAtCreature(); t.Shot("enc_stalk"); });
                for (float s = 6.2f; s < 30f; s += 0.2f) t.At(s, AimAtCreature);
                t.At(14f, () => { Log("charge?"); AimAtCreature(); t.Shot("enc_charge"); });
                t.At(14.1f, () => t._fire = true);
                t.At(20f, () => { Log("fighting"); t.Shot("enc_fight"); });
                t.At(30f, () => { t._fire = false; Log("end"); });
                break;
            case "ui":
                t.At(1f, () => { M.Progress.Scrap = 240; M.Progress.Flags.Add("workbench"); M.Progress.Blueprints.Add("speed"); M.Progress.WeaponsUnlocked.Add("swamp_poker"); M.Progress.Discovered.Add("cypress_town"); M.Ui.OpenBench(); });
                t.At(2f, () => t.Shot("ui_bench"));
                t.At(2.2f, () => { foreach (var c in new[] { "armor", "armor", "armor", "armor", "speed", "speed", "speed", "speed", "weapons", "weapons" }) M.Progress.TryUpgrade(M.Data, c); M.Boat.RefreshUpgrades(); M.Ui.CloseAll(); });
                t.At(3f, () => { M.Progress.StartQuest(M.Data.FindQuest("mostly_waterproof")); M.Ui.OpenMap(); });
                t.At(4f, () => t.Shot("ui_map"));
                t.At(4.5f, () => { M.Ui.CloseAll(); M.FlyCam.LookFrom(b.GlobalPosition + new Vector3(9, 5, 10), b.GlobalPosition + Vector3.Up); M.FlyCam.MakeCurrent(); });
                t.At(6f, () => { Log("upgraded"); t.Shot("ui_upgraded_boat"); });
                break;
            case "glass":
                t.At(0.5f, () => { M.Env.ForceWeather(2); M.Env.Hour = 17.6f; M.Env.TimeScale = 0f; p.TakeStation(PlayerController.Station.Wheel); });
                t.At(6f, () => t.Shot("glass_wheel_rain"));
                t.At(6.1f, () => { p.SetLook(0f, -0.05f); M.Player.Cam.Fov = 35f; });
                t.At(6.15f, () => { t.Shot("glass_wheel_zoom"); M.Player.Cam.Fov = 75f; });
                t.At(6.2f, () => { p.LeaveStation(); p.Position = new Vector3(1.1f, global::Blackwater.Boat.Boat.DeckTop + 0.05f, -0.9f); p.SetLook(Mathf.Pi * 0.8f, 0.05f); });
                t.At(8f, () => t.Shot("glass_side_outside"));
                t.At(8.2f, () => { M.Env.ForceWeather(1); M.Env.Hour = 22.3f; var c = M.World.FindPoi("cypress_town"); M.FlyCam.LookFrom(new Vector3(c.X + 4, 2.2f, c.Z + 14), new Vector3(c.X, 1.8f, c.Z)); M.FlyCam.MakeCurrent(); M.Ui.ShowHud(false); });
                t.At(12f, () => t.Shot("glass_town_night"));
                t.At(12.2f, () => { M.Env.Hour = 21f; M.FlyCam.LookFrom(new Vector3(436.5f, 3.9f, 1344.3f), new Vector3(433.6f, 3.8f, 1345.4f)); });
                t.At(15f, () => t.Shot("glass_outpost_close"));
                break;
            case "walk":
                // Walk a lap of the deck: bow, both sides, stern. Logs where the player gets to.
                t.At(0.5f, () => { M.Env.ForceWeather(1); M.Env.Hour = 9f; p.BoardAt(new Vector3(0, global::Blackwater.Boat.Boat.DeckTop + 0.1f, 0.0f)); });
                (Vector3 at, string name)[] route = { (new(1.8f, 0, 0), "side_mid"), (new(1.8f, 0, -3.3f), "side_cabin_front"), (new(0, 0, -5.6f), "bow"), (new(-1.8f, 0, -3.3f), "port_cabin_front"), (new(-1.8f, 0, 3.0f), "port_aft"), (new(0, 0, 6.3f), "stern"), (new(1.8f, 0, 3.0f), "stbd_aft"), (new(0, 0, -1.2f), "in_cabin") };
                float when = 1f;
                foreach (var (at, nm) in route)
                {
                    var target = at; var label = nm; float start = when;
                    for (float k = 0; k < 6f; k += 0.05f) t.At(start + k, () => { var lp = p.Position; var d = new Vector3(target.X - lp.X, 0, target.Z - lp.Z); if (d.Length() > 0.3f) { p.SetLook(Mathf.Atan2(-d.X, -d.Z), 0.1f); p.TestWalk = true; } else p.TestWalk = false; });
                    t.At(start + 6f, () => { var lp = p.Position; Log($"{label} reached={new Vector2(lp.X - target.X, lp.Z - target.Z).Length() < 0.6f} at {lp.X:0.0},{lp.Z:0.0}"); });
                    when += 6.2f;
                }
                t.At(when, () => { p.TestWalk = false; p.SetLook(Mathf.Pi * 0.75f, -0.1f); });
                t.At(when + 0.5f, () => t.Shot("walk_deck"));
                t.At(when + 0.6f, () => { M.FlyCam.LookFrom(b.GlobalPosition + new Vector3(10, 7, 12), b.GlobalPosition + Vector3.Up); M.FlyCam.MakeCurrent(); });
                t.At(when + 2f, () => t.Shot("walk_boat"));
                t.At(when + 2.1f, () => { p.Cam.MakeCurrent(); p.PlaceInWorld(M.Places.Moorings["cypress_town"].pos + new Vector3(0, 1, 0), 0); M.Env.Hour = 10f; });
                t.At(when + 2.2f, () => { var c = M.World.FindPoi("cypress_town"); M.FlyCam.LookFrom(new Vector3(c.DockX, 2.2f, c.DockZ), new Vector3(c.X, 2f, c.Z)); M.FlyCam.MakeCurrent(); M.Ui.ShowHud(false); });
                t.At(when + 6f, () => t.Shot("fog_day"));
                t.At(when + 6.1f, () => { M.Env.Hour = 6.6f; });
                t.At(when + 9f, () => t.Shot("fog_dawn"));
                break;
            case "night":
                t.At(0.5f, () => { M.Env.ForceWeather(1); M.Env.Hour = 22.5f; M.Env.TimeScale = 0f; var e = M.Places.NpcStands["earl_boggins"]; p.PlaceInWorld(e.pos + new Vector3(Mathf.Sin(e.yaw), 0.3f, Mathf.Cos(e.yaw)) * 9f, e.yaw); p.SetLook(e.yaw, -0.05f); });
                t.At(4f, () => t.Shot("night_notorch"));
                t.At(4.1f, () => Input.ParseInputEvent(new InputEventKey { PhysicalKeycode = Key.F, Pressed = true }));
                t.At(5.5f, () => t.Shot("night_torch"));
                t.At(5.6f, () => { var c = M.World.FindPoi("delta_outpost"); p.PlaceInWorld(new Vector3(c.DockX, 1.2f, c.DockZ) + new Vector3(-8, 0, 3), 0f); p.SetLook(Mathf.Atan2(-(c.DockX - 30 - (c.DockX - 8)), -1f), -0.1f); });
                t.At(8.5f, () => t.Shot("night_dock"));
                t.At(8.6f, () => { M.Ui.ShowHud(false); var c = M.World.FindPoi("cypress_town"); M.FlyCam.LookFrom(new Vector3(c.DockX, 2.4f, c.DockZ + 4), new Vector3(c.X, 3f, c.Z)); M.FlyCam.MakeCurrent(); });
                t.At(12f, () => t.Shot("night_town"));
                t.At(12.1f, () => { M.Env.Hour = 6.7f; M.FlyCam.LookFrom(new Vector3(560, 3, 1330), new Vector3(420, 2, 1250)); });
                t.At(16f, () => t.Shot("mist_dawn"));
                t.At(16.1f, () => { M.Env.Hour = 11f; M.FlyCam.LookFrom(new Vector3(560, 25, 1450), new Vector3(420, 0, 1150)); });
                t.At(20f, () => t.Shot("mist_day"));
                break;
            case "talk":
                t.At(1f, () => { var earl = M.Places.NpcStands["earl_boggins"]; p.PlaceInWorld(earl.pos + new Vector3(Mathf.Sin(earl.yaw), 0.3f, Mathf.Cos(earl.yaw)) * 2.2f, earl.yaw); p.SetLook(earl.yaw, -0.05f); Log("near earl"); });
                t.At(2.5f, () => { t.Shot("talk_approach"); });
                t.At(3f, () => { foreach (var n in M.GetChildren()) if (n is Npc.Npc npc && npc.Id == "earl_boggins") M.Dialogue.Talk(npc); });
                t.At(5f, () => t.Shot("talk_line"));
                for (int i = 0; i < 6; i++) t.At(6f + i * 0.6f, () => { M.Ui.FinishLine(); Input.ParseInputEvent(new InputEventKey { PhysicalKeycode = Key.E, Pressed = true }); });
                t.At(11f, () => t.Shot("talk_choice"));
                t.At(11.5f, () => Input.ParseInputEvent(new InputEventKey { PhysicalKeycode = Key.Key1, Pressed = true }));
                for (int i = 0; i < 3; i++) t.At(12f + i * 0.6f, () => { M.Ui.FinishLine(); Input.ParseInputEvent(new InputEventKey { PhysicalKeycode = Key.E, Pressed = true }); });
                t.At(15f, () => { Log($"quest={M.Progress.State("mostly_waterproof")}"); t.Shot("talk_after"); });
                break;
        }
        t.At(t._steps.Count > 0 ? t._steps[^1].at + 1f : 1f, () => Main.Instance.GetTree().Quit());
        return t;

        void AimAtCreature() { var m = Main.Instance.Director.Miremaw; p.Cam.LookAt(m.HeadPosition + Vector3.Up, Vector3.Up); var f = -p.Cam.GlobalBasis.Z; p.SetLook(Mathf.Atan2(-f.X, -f.Z) - b.GlobalRotation.Y, Mathf.Asin(Mathf.Clamp(f.Y, -1, 1))); }
    }

    bool _fire;
    void At(float time, Action a) { _steps.Add((time, a)); _steps.Sort((x, y) => x.at.CompareTo(y.at)); }

    void Shot(string name)
    {
        var img = GetViewport().GetTexture().GetImage();
        string dir = ProjectSettings.GlobalizePath("res://captures");
        System.IO.Directory.CreateDirectory(dir);
        img.SavePng(System.IO.Path.Combine(dir, name + ".png"));
        GD.Print($"CAPTURE {name}");
    }

    public override void _Process(double delta)
    {
        _t += (float)delta;
        while (_next < _steps.Count && _steps[_next].at <= _t) _steps[_next++].step();
        if (_fire) M.Boat.Turret.Trigger(true, (float)delta);
    }
}
