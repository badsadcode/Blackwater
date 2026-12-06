using System;
using Godot;

namespace Blackwater;

/// <summary>
/// The soundscape. Sound is half the horror, so this listens to everything:
///   * ambience layers: day/night swamp beds, insects, frogs, rain, water lapping near the boat;
///   * SILENCE: when the creature is close (Director.Dread) the insects and frogs stop. Listen for the quiet.
///   * false alarms now and then (a splash, birds taking off, a far-off roar that might be thunder);
///   * thunder after lightning; a heartbeat at low health;
///   * music: sparse. Relief near settlements, a tension drone while stalked, the chase when it attacks.
/// </summary>
public partial class AudioDirector : Node
{
    AudioStreamPlayer _day, _night, _insects, _frogs, _rain, _lap, _heart;
    AudioStreamPlayer _relief, _tension, _chase, _title;
    float _falseAlarm = 60f;
    readonly RandomNumberGenerator _rng = new();
    Main M => Main.Instance;

    public override void _Ready()
    {
        ProcessMode = ProcessModeEnum.Always;
        _rng.Seed = 99;
        _day = Sfx.Loop2D(this, "amb_swamp_day", -80f, "Ambience");
        _night = Sfx.Loop2D(this, "amb_swamp_night", -80f, "Ambience");
        _insects = Sfx.Loop2D(this, "amb_insects", -80f, "Ambience");
        _frogs = Sfx.Loop2D(this, "amb_frogs", -80f, "Ambience");
        _rain = Sfx.Loop2D(this, "amb_rain", -80f, "Ambience");
        _lap = Sfx.Loop2D(this, "water_lap", -80f, "Ambience");
        _heart = Sfx.Loop2D(this, "heartbeat", -80f, "Sfx");
        _relief = Sfx.Loop2D(this, "music_relief", -80f, "Music");
        _tension = Sfx.Loop2D(this, "music_tension", -80f, "Music");
        _chase = Sfx.Loop2D(this, "music_chase", -80f, "Music");
        _title = Sfx.Loop2D(this, "music_title", -6f, "Music");
        M.Env.Lightning += close => GetTree().CreateTimer(close ? 0.4 : _rng.RandfRange(1.5f, 4f)).Timeout += () => Sfx.Play2D(close ? "thunder_close" : "thunder", close ? 0f : -4f);
    }

    static void Fade(AudioStreamPlayer p, float targetDb, float dt, float speed = 12f)
    {
        if (p == null) return;
        p.VolumeDb = Mathf.MoveToward(p.VolumeDb, targetDb, speed * dt);
    }

    public override void _Process(double delta)
    {
        float dt = (float)delta;
        bool playing = M.Started;
        float dread = M.Director?.Dread ?? 0f;
        float night = M.Env.IsNight ? 1f : Mathf.Clamp((M.Env.Hour - 19f) / 1.5f, 0f, 1f) + Mathf.Clamp((6.5f - M.Env.Hour) / 1.5f, 0f, 1f);
        night = Mathf.Clamp(night, 0f, 1f);
        // Silence grows with dread: the frogs and insects shut up first, fast (that's the warning).
        float alive = 1f - Mathf.SmoothStep(0.25f, 0.6f, dread);
        float bed = playing ? 0f : -10f;
        Fade(_day, Mathf.LinearToDb(Mathf.Max(0.001f, (1f - night) * (0.35f + 0.65f * alive))) - 4f + bed, dt);
        Fade(_night, Mathf.LinearToDb(Mathf.Max(0.001f, night * (0.3f + 0.7f * alive))) - 3f + bed, dt);
        Fade(_insects, Mathf.LinearToDb(Mathf.Max(0.001f, alive)) - 10f + bed, dt, 30f);
        Fade(_frogs, Mathf.LinearToDb(Mathf.Max(0.001f, alive * (0.3f + night))) - 9f + bed, dt, 30f);
        Fade(_rain, Mathf.LinearToDb(Mathf.Max(0.001f, M.Env.Rain)) - 2f, dt);
        bool nearWater = playing && (M.Player.OnBoat || M.Field.ShoreAt(M.Player.GlobalPosition.X, M.Player.GlobalPosition.Z) < 8f);
        Fade(_lap, nearWater ? -10f : -60f, dt);
        Fade(_heart, playing && M.Progress.PlayerHealth < 35f ? -2f : -80f, dt, 30f);

        // Music.
        var mode = M.Director?.Mode;
        bool chase = playing && mode is Creature.Director.State.Charge or Creature.Director.State.Attack or Creature.Director.State.Boss or Creature.Director.State.Intro;
        bool tense = playing && !chase && dread > 0.4f;
        bool relief = playing && !chase && !tense && (M.Director?.PlayerSafe ?? false);
        Fade(_title, playing ? -80f : -6f, dt, 15f);
        Fade(_chase, chase ? -3f : -80f, dt, chase ? 40f : 10f);
        Fade(_tension, tense ? -6f : -80f, dt, 10f);
        Fade(_relief, relief ? -9f : -80f, dt, 6f);

        // False alarms: the player should sometimes mistake ordinary noises for the creature.
        if (!playing || M.Paused) return;
        _falseAlarm -= dt;
        if (_falseAlarm <= 0f)
        {
            _falseAlarm = _rng.RandfRange(70f, 160f);
            if (dread > 0.3f || (M.Director?.PlayerSafe ?? true)) return;
            var cam = M.Player.Cam.GlobalPosition;
            float a = _rng.RandfRange(0, Mathf.Tau);
            var at = cam + new Vector3(MathF.Cos(a), 0, MathF.Sin(a)) * _rng.RandfRange(30f, 80f);
            switch (_rng.RandiRange(0, 3))
            {
                case 0: Sfx.At(at with { Y = 0 }, "splash_big", -6f, 25f); M.Water.Disturb(at with { Y = 0 }, 1.2f, 6f); break;
                case 1: Sfx.At(at + Vector3.Up * 8f, "birds_flee", 0f, 30f); break;
                case 2: Sfx.At(at with { Y = 0 }, "bubbles", -2f, 15f); M.Water.Disturb(at with { Y = 0 }, 0.6f, 4f); break;
                default: Sfx.At(cam + (at - cam) * 8f, "creature_roar_far", -8f, 300f); break;
            }
        }
    }
}
