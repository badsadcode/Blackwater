using System;
using System.Collections.Generic;
using Blackwater.Core;
using Godot;

namespace Blackwater.Creature;

/// <summary>
/// Decides what the Miremaw wants. It always exists somewhere in the swamp (roaming the channels); encounters
/// follow the rhythm the design asks for: anticipation → sudden attack → intense combat → relief.
///
///   Roam        deep, slow, from channel point to channel point. Hears noise (horn, gunfire, engine) and investigates.
///   Stalk       circles the prey just under the surface: ripples, silence, a distant roar (the warning signs).
///   Charge      back breaking the surface, straight at the boat (or the player on foot), mouth opening.
///   Attack      bites/rams, then swims past and turns for another pass.
///   Retreat     dives and leaves when hurt enough (it comes back later, angrier: <see cref="GameProgress.CreatureWounds"/>).
///   Intro       the scripted first meeting on the way back with Earl's toolbox.
///   Boss/Dead   the finale at the Marsh Laboratory.
/// Settlements with people are safe: it won't come within <see cref="SafeRadius"/> of them.
/// <see cref="Dread"/> (0..1) drives fog, colour, ambience silence and music.
/// </summary>
public partial class Director : Node
{
    public enum State { Roam, Investigate, Stalk, Charge, Attack, Retreat, Intro, Boss, Dead }
    public const float SafeRadius = 85f;

    public static Director Instance { get; private set; }
    public Miremaw Miremaw;
    public State Mode { get; private set; } = State.Roam;
    public float Dread { get; private set; }
    public float Threat { get; private set; }
    public bool PlayerSafe { get; private set; }
    public event Action<State> ModeChanged;
    public event Action Killed;

    float _stateTime, _cooldown = 90f, _swimTime, _attackCool;
    int _passes;
    Vector3 _noiseAt;
    readonly RandomNumberGenerator _rng = new();
    readonly List<Vector3> _waypoints = new();
    GameProgress P => Main.Instance.Progress;

    public override void _Ready()
    {
        Instance = this;
        _rng.Seed = 1313;
        var w = Main.Instance.World;
        foreach (var c in w.Channels)
            foreach (var pt in c.Points) _waypoints.Add(new Vector3(pt.X, 0, pt.Z));
        foreach (var l in w.Lakes) _waypoints.Add(new Vector3(l.X, 0, l.Z));

        Miremaw = new Miremaw { Name = "Miremaw" };
        Main.Instance.AddChild(Miremaw);
        var start = _waypoints[_rng.RandiRange(0, _waypoints.Count - 1)];
        // Start far from the player.
        var prey = PreyPosition();
        foreach (var wp in _waypoints) if (wp.DistanceTo(prey) > start.DistanceTo(prey)) start = wp;
        Miremaw.PlaceAt(start + Vector3.Down * 6f, Vector3.Forward);
        Miremaw.Damaged += OnDamaged;
        if (P.Has("miremaw_dead")) Enter(State.Dead);
        else SetRoam();
    }

    // ------------------------------------------------------------------ the player as prey

    Vector3 PreyPosition()
    {
        var pl = Player.PlayerController.Instance;
        if (pl == null) return Main.Instance.Boat?.GlobalPosition ?? Vector3.Zero;
        return pl.OnBoat ? Main.Instance.Boat.GlobalPosition : pl.GlobalPosition;
    }

    Vector3 PreyVelocity()
    {
        var pl = Player.PlayerController.Instance;
        return pl != null && pl.OnBoat ? Main.Instance.Boat.LinearVelocity : pl?.Velocity ?? Vector3.Zero;
    }

    bool InSafeZone(Vector3 p)
    {
        foreach (var poi in Main.Instance.World.Pois)
        {
            if (poi.Npc == null) continue;
            if (new Vector2(p.X - poi.X, p.Z - poi.Z).Length() < SafeRadius) return true;
            if (new Vector2(p.X - poi.DockX, p.Z - poi.DockZ).Length() < SafeRadius * 0.6f) return true;
        }
        return false;
    }

    bool InThreatZone(Vector3 p)
    {
        foreach (var z in Main.Instance.World.ThreatZones)
            if (new Vector2(p.X - z.X, p.Z - z.Z).Length() < z.Radius) return true;
        foreach (var id in new[] { "marsh_lab", "mine", "research" })
        {
            var poi = Main.Instance.World.FindPoi(id);
            if (new Vector2(p.X - poi.X, p.Z - poi.Z).Length() < 260f) return true;
        }
        return false;
    }

    // ------------------------------------------------------------------ events

    /// <summary>Something loud happened. If the creature can hear it, it comes to look.</summary>
    public void Noise(Vector3 at, float radius)
    {
        if (!P.Has("met_miremaw") || Mode is State.Dead or State.Boss or State.Intro) return;
        if (Mode != State.Roam) return;
        if (Miremaw.HeadPosition.DistanceTo(at) > radius) return;
        _cooldown = MathF.Max(0f, _cooldown - 25f);
        if (_cooldown > 30f) return;
        _noiseAt = at;
        Enter(State.Investigate);
    }

    void OnDamaged(float dmg, string kind)
    {
        if (Mode == State.Boss)
        {
            if (Miremaw.Health <= 0f) Die();
            else if (_rng.Randf() < 0.04f) Sfx.At(Miremaw.HeadPosition, "creature_hurt", 8f, 50f);
            return;
        }
        if (Mode is State.Roam or State.Investigate or State.Stalk) Enter(State.Charge);
        if (_rng.Randf() < 0.05f) Sfx.At(Miremaw.HeadPosition, "creature_hurt", 6f, 40f);
        float limit = 260f + 70f * P.CreatureWounds;
        if (Miremaw.EncounterDamage >= limit && Mode != State.Retreat) Enter(State.Retreat);
    }

    /// <summary>The resonance array at the Marsh Laboratory is switched on: the finale begins.</summary>
    public void StartFinale(Vector3 arrayAt)
    {
        P.Flags.Add("array_active");
        Miremaw.MaxHealth = Miremaw.Health = 1500f + 150f * P.CreatureWounds;
        var dir = new Vector3(_rng.RandfRange(-1, 1), 0, _rng.RandfRange(-1, 1)).Normalized();
        Miremaw.PlaceAt(arrayAt + dir * 320f + Vector3.Down * 8f, -dir);
        Enter(State.Boss);
        Miremaw.Roar(true);
    }

    void Die()
    {
        Enter(State.Dead);
        P.Flags.Add("miremaw_dead");
        Miremaw.Roar();
        Sfx.At(Miremaw.HeadPosition, "creature_death", 12f, 120f);
        Killed?.Invoke();
    }

    // ------------------------------------------------------------------ state machine

    void Enter(State s)
    {
        Mode = s; _stateTime = 0f;
        switch (s)
        {
            case State.Investigate: Miremaw.Depth = 5f; Miremaw.Speed = 8f; Miremaw.Target = _noiseAt; break;
            case State.Stalk:
                Miremaw.Depth = 2.2f; Miremaw.Speed = 7f; _passes = 0;
                Sfx.At(Miremaw.HeadPosition + Vector3.Up * 4f, "birds_flee", 4f, 60f);
                Miremaw.Roar(true);
                break;
            case State.Charge: Miremaw.Depth = 0.7f; Miremaw.Speed = 13f + 1.2f * P.CreatureWounds; Miremaw.Roar(); break;
            case State.Attack: break;
            case State.Retreat:
                Miremaw.Depth = 7f; Miremaw.Speed = 14f; Miremaw.JawOpen = 0f;
                Sfx.At(Miremaw.HeadPosition, "creature_hurt", 10f, 60f);
                Sfx.At(Miremaw.HeadPosition, "splash_big", 8f, 50f);
                Miremaw.Target = FarWaypoint(PreyPosition(), 800f);
                break;
            case State.Intro: Miremaw.Depth = 0.6f; Miremaw.Speed = 9f; Miremaw.Roar(); break;
            case State.Boss: Miremaw.Depth = 1.0f; Miremaw.Speed = 14f; break;
            case State.Dead: Miremaw.Speed = 0f; Miremaw.Depth = -0.2f; Miremaw.JawOpen = 0.7f; break;
        }
        ModeChanged?.Invoke(s);
    }

    void SetRoam()
    {
        Enter(State.Roam);
        Miremaw.Depth = 6f; Miremaw.Speed = 3.2f;
        Miremaw.Target = RandomWaypointAwayFromTowns();
    }

    Vector3 RandomWaypointAwayFromTowns()
    {
        for (int tries = 0; tries < 20; tries++)
        {
            var wp = _waypoints[_rng.RandiRange(0, _waypoints.Count - 1)];
            if (!InSafeZone(wp)) return wp;
        }
        return _waypoints[0];
    }

    Vector3 FarWaypoint(Vector3 from, float min)
    {
        for (int tries = 0; tries < 40; tries++)
        {
            var wp = _waypoints[_rng.RandiRange(0, _waypoints.Count - 1)];
            if (wp.DistanceTo(from) > min && !InSafeZone(wp)) return wp;
        }
        return from + (Miremaw.HeadPosition - from).Normalized() * min;
    }

    /// <summary>Teleports the creature (unseen, deep) to somewhere in the water ~250 m from the prey.</summary>
    void BringCloser(Vector3 prey)
    {
        if (Miremaw.HeadPosition.DistanceTo(prey) < 350f) return;
        var field = Main.Instance.Field;
        for (int i = 0; i < 40; i++)
        {
            float a = _rng.RandfRange(0, Mathf.Tau);
            var p = prey + new Vector3(Mathf.Cos(a), 0, Mathf.Sin(a)) * _rng.RandfRange(220f, 300f);
            if (field.HeightAt(p.X, p.Z) < -2.5f && !InSafeZone(p)) { Miremaw.PlaceAt(p + Vector3.Down * 5f, (prey - p).Normalized()); return; }
        }
    }

    public override void _Process(double delta)
    {
        float dt = (float)delta;
        if (Main.Instance.Paused) return;
        _stateTime += dt;
        _cooldown -= dt;
        _attackCool -= dt;
        var prey = PreyPosition();
        var pl = Player.PlayerController.Instance;
        var boat = Main.Instance.Boat;
        PlayerSafe = InSafeZone(prey);
        var m = Miremaw;
        float distHead = new Vector2(m.HeadPosition.X - prey.X, m.HeadPosition.Z - prey.Z).Length();
        bool met = P.Has("met_miremaw");

        // Threat builds while the player is out in the open; faster at night, in the red zones, with the engine roaring.
        if (met && !PlayerSafe && Mode == State.Roam)
        {
            float rate = 1f + (Main.Instance.Env.IsNight ? 0.8f : 0f) + (InThreatZone(prey) ? 2f : 0f) + MathF.Abs(boat.Throttle) * 0.1f;
            Threat += rate * dt;
        }
        else if (PlayerSafe) Threat = MathF.Max(0f, Threat - dt * 2f);
        // Swimming is a very bad idea.
        _swimTime = pl != null && pl.Swimming ? _swimTime + dt : MathF.Max(0f, _swimTime - dt * 2f);

        switch (Mode)
        {
            case State.Roam:
                if (m.HeadPosition.DistanceTo(m.Target) < 15f) m.Target = RandomWaypointAwayFromTowns();
                // The scripted first meeting.
                if (!met && P.Inventory.Contains("toolbox") && pl != null && pl.OnBoat)
                {
                    var wreck = Main.Instance.Places.Spots.Get("delta_outpost", "wreck");
                    if (prey.DistanceTo(wreck) > 60f)
                    {
                        var fwd = -boat.GlobalBasis.Z;
                        var side = boat.GlobalBasis.X;
                        m.PlaceAt(prey + fwd * 70f + side * 35f + Vector3.Down * 3f, -side);
                        Enter(State.Intro);
                    }
                }
                if (met && !PlayerSafe && ((_cooldown <= 0f && Threat > 70f) || _swimTime > 10f))
                {
                    Threat = 0f;
                    BringCloser(prey);
                    Enter(State.Stalk);
                }
                break;

            case State.Investigate:
                if (m.HeadPosition.DistanceTo(m.Target) < 20f || _stateTime > 40f)
                {
                    if (distHead < 170f && !PlayerSafe) Enter(State.Stalk); else SetRoam();
                }
                break;

            case State.Stalk:
            {
                // Circle the prey at ~45 m, closing slowly.
                float r = Mathf.Lerp(60f, 35f, _stateTime / 16f);
                var off = m.HeadPosition - prey; off.Y = 0;
                var tangent = off.Normalized().Cross(Vector3.Up);
                m.Target = prey + off.Normalized() * r + tangent * 25f;
                if (PlayerSafe) { SetRoamAfterGiveUp(); break; }
                if (_stateTime > _rng.RandfRange(10f, 16f) || _swimTime > 4f) Enter(State.Charge);
                break;
            }

            case State.Charge:
                m.Target = prey + PreyVelocity() * 0.9f;
                m.JawOpen = Mathf.Clamp(1f - (distHead - 6f) / 14f, 0f, 1f);
                if (PlayerSafe && _stateTime > 3f) { SetRoamAfterGiveUp(); break; }
                if (pl != null && pl.OnBoat && distHead < 9f && _attackCool <= 0f) Bite(true);
                else if (pl != null && !pl.OnBoat && distHead < 4.5f && _attackCool <= 0f) Bite(false);
                if (_stateTime > 25f) { _stateTime = 0f; m.Target = prey; }
                break;

            case State.Attack:
            {
                // Swim on past the prey, then turn back for another pass.
                m.JawOpen = Mathf.MoveToward(m.JawOpen, 0f, dt * 2f);
                if (_stateTime > 3.5f || m.HeadPosition.DistanceTo(m.Target) < 6f)
                {
                    _passes++;
                    if (_passes >= 3 + P.CreatureWounds && !PlayerSafe) { Enter(State.Stalk); _stateTime = 8f; }
                    else Enter(State.Charge);
                }
                break;
            }

            case State.Retreat:
                if (_stateTime > 18f)
                {
                    P.CreatureWounds++;
                    m.Health = m.MaxHealth; m.EncounterDamage = 0f;
                    _cooldown = _rng.RandfRange(150f, 240f);
                    SetRoam();
                }
                break;

            case State.Intro:
            {
                // Rise beside the boat, pace it, bump it once, then go.
                var side = boat.GlobalBasis.X;
                m.Target = prey + side * 22f + boat.LinearVelocity * 1.5f + (-boat.GlobalBasis.Z) * 10f;
                m.Depth = _stateTime < 9f ? 0.6f : 2f;
                if (_stateTime > 9f && _stateTime < 11f) { m.Target = prey; m.Speed = 12f; m.JawOpen = 0.6f; }
                if (_stateTime > 9f && distHead < 9f && _attackCool <= 0f)
                {
                    _attackCool = 30f;
                    boat.TakeDamage(5f);
                    boat.ApplyCentralImpulse(side * -boat.Mass * 1.5f + Vector3.Up * boat.Mass * 0.6f);
                    Sfx.At(prey, "hull_scrape", 6f, 20f);
                }
                if (_stateTime > 14f)
                {
                    P.Flags.Add("met_miremaw");
                    _cooldown = 200f;
                    Enter(State.Retreat);
                }
                break;
            }

            case State.Boss:
            {
                // Relentless passes; every so often it dives and bursts up under the boat.
                if (_stateTime < 0.1f) break;
                bool dive = ((int)(_stateTime / 14f)) % 3 == 2;
                m.Depth = dive ? 7f : 0.8f;
                m.Speed = dive ? 10f : 15f;
                m.Target = prey + PreyVelocity() * (dive ? 0.3f : 0.9f);
                m.JawOpen = Mathf.Clamp(1f - (distHead - 6f) / 14f, 0f, 1f);
                if (distHead < (dive ? 6f : 9f) && _attackCool <= 0f)
                {
                    if (dive)
                    {
                        _attackCool = 4f;
                        boat.TakeDamage(18f);
                        boat.ApplyCentralImpulse(Vector3.Up * boat.Mass * 4f);
                        Sfx.At(prey, "splash_big", 10f, 60f);
                        Main.Instance.Water.Disturb(prey, 3f, 8f);
                        m.Roar();
                    }
                    else Bite(pl == null || pl.OnBoat);
                    Mode = State.Boss;   // stay in Boss
                }
                break;
            }

            case State.Dead:
                // It floats, belly up-ish, slowly drifting.
                m.Target = m.HeadPosition;
                break;
        }

        // Dread: what the player should feel right now.
        float target = Mode switch
        {
            State.Stalk => 0.55f + 0.3f * Mathf.Clamp(1f - distHead / 80f, 0f, 1f),
            State.Investigate => distHead < 200f ? 0.35f : 0.1f,
            State.Charge or State.Attack or State.Boss or State.Intro => 1f,
            State.Retreat => 0.4f,
            _ => Mathf.Clamp(1f - distHead / 260f, 0f, 0.4f),
        };
        if (PlayerSafe && Mode != State.Boss) target *= 0.3f;
        Dread = Mathf.MoveToward(Dread, target, dt * (target > Dread ? 0.5f : 0.12f));
    }

    void SetRoamAfterGiveUp()
    {
        _cooldown = 80f;
        Miremaw.Roar(true);
        SetRoam();
    }

    void Bite(bool boatTarget)
    {
        _attackCool = 2.5f;
        var m = Miremaw;
        var pl = Player.PlayerController.Instance;
        m.JawOpen = 1f;
        Sfx.At(m.HeadPosition, "creature_bite", 10f, 30f);
        Sfx.At(m.HeadPosition, "splash_big", 6f, 40f);
        Main.Instance.Water.Disturb(m.HeadPosition with { Y = 0 }, 2.5f, 7f);
        if (boatTarget)
        {
            var boat = Main.Instance.Boat;
            boat.TakeDamage(10f + 2.5f * P.CreatureWounds + (Mode == State.Boss ? 6f : 0f));
            var push = (boat.GlobalPosition - m.HeadPosition) with { Y = 0 };
            boat.ApplyImpulse(push.Normalized() * boat.Mass * 2.2f + Vector3.Up * boat.Mass * 0.8f, new Vector3(0, 0, 3f));
            // Anyone standing on deck stumbles; anyone at the rail might go over.
            pl?.Stagger(push.Normalized());
        }
        else pl?.TakeDamage(Mode == State.Boss ? 60f : 40f, m.HeadPosition);
        // Swim on through: aim well past the prey.
        var prey = PreyPosition();
        var through = prey - m.HeadPosition; through.Y = 0;
        m.Target = prey + through.Normalized() * 45f;
        if (Mode != State.Boss) Enter(State.Attack);
        m.Roar();
    }
}
