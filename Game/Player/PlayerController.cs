using System;
using Blackwater.World;
using Godot;

namespace Blackwater.Player;

/// <summary>Anything the player can use with E: NPCs, pickups, doors, switches, the boat's stations.</summary>
public interface IInteractable
{
    string Prompt { get; }          // "Talk to Earl", "Take the wheel" (null = not usable now)
    void Interact(PlayerController player);
}

/// <summary>
/// First person. Adapted from River's PlayerController: while standing on the boat's deck the player is a child of
/// the boat and moves in its frame, so walking about a moving, rolling boat just works; stepping onto anything else
/// (dock, ground) switches back to the world frame.
///
/// Controls: WASD move · Shift run · Ctrl/C crouch · Space jump (swim up / climb out) · E use · mouse look.
/// At the wheel: W/S throttle up/down (it stays set), A/D steer, Space neutral, H horn, L lights, E leave.
/// At the gun: mouse aim, LMB fire, wheel/1-6 switch weapon, E leave.
/// </summary>
public partial class PlayerController : CharacterBody3D
{
    public static PlayerController Instance { get; private set; }
    public enum Station { None, Wheel, Gun }

    const float EyeHeight = 1.52f, CrouchEye = 1.0f, WalkSpeed = 2.4f, RunSpeed = 4.8f, CrouchSpeed = 1.3f, JumpSpeed = 4.0f, Gravity = 9.81f, SwimSpeed = 1.6f;

    public Camera3D Cam;
    public Station At { get; private set; }
    public bool OnBoat => GetParent() == _boat;
    public bool Swimming { get; private set; }
    public bool Crouching { get; private set; }
    public bool InputLocked;
    public bool TestWalk;                          // scripted tests: hold W                       // dialogue, menus
    public IInteractable Focus { get; private set; }
    public float Shake;
    public event Action Died;

    Boat.Boat _boat;
    float _yaw, _pitch, _eye = EyeHeight, _bob, _stepDist, _staggerT;
    Vector3 _stagger;
    RayCast3D _ray;
    SpotLight3D _torch;
    public bool TorchOn => _torch?.Visible ?? false;
    AudioStreamPlayer _swimSfx;
    Core.GameProgress P => Main.Instance.Progress;

    public void Setup(Boat.Boat boat)
    {
        Instance = this;
        _boat = boat;
        CollisionLayer = 8; CollisionMask = 1 | 4;
        FloorMaxAngle = Mathf.DegToRad(50f);
        FloorSnapLength = 0.35f;
        PlatformFloorLayers = 0;
        PlatformOnLeave = PlatformOnLeaveEnum.DoNothing;
        AddChild(new CollisionShape3D { Shape = new CapsuleShape3D { Radius = 0.3f, Height = 1.78f }, Position = new Vector3(0, 0.89f, 0) });
        Cam = new Camera3D { Name = "Eyes", Position = new Vector3(0, EyeHeight, 0), Fov = 75f, Near = 0.05f, Far = 4000f };
        AddChild(Cam);
        // Flashlight (F): a warm hand torch with a visible beam in the mist.
        _torch = new SpotLight3D
        {
            Name = "Flashlight", Visible = false, LightColor = new Color(1f, 0.9f, 0.75f), LightEnergy = 20f, SpotRange = 45f, SpotAngle = 22f,
            SpotAngleAttenuation = 0.6f, SpotAttenuation = 1.2f, ShadowEnabled = true, LightVolumetricFogEnergy = 1.6f, Position = new Vector3(0.18f, -0.15f, 0f),
        };
        Cam.AddChild(_torch);
        _ray = new RayCast3D { TargetPosition = new Vector3(0, 0, -2.6f), CollisionMask = 1 | 4 | 64, CollideWithAreas = true, CollideWithBodies = true };
        Cam.AddChild(_ray);
        _swimSfx = new AudioStreamPlayer { Stream = Sfx.Get("swim", true), VolumeDb = -8f, Bus = "Sfx" };
        AddChild(_swimSfx);
    }

    public void Activate() { Cam.MakeCurrent(); Input.MouseMode = Input.MouseModeEnum.Captured; }

    public void SetLook(float yaw, float pitch = 0f) { _yaw = yaw; _pitch = pitch; }
    public float Yaw => _yaw;

    /// <summary>Put the player on the boat at a deck position (local).</summary>
    public void BoardAt(Vector3 local, float yaw = 0f)
    {
        if (GetParent() != _boat) { if (GetParent() != null) Reparent(_boat, false); else _boat.AddChild(this); }
        Position = local; _yaw = yaw; Velocity = Vector3.Zero;
    }

    public void PlaceInWorld(Vector3 pos, float yaw)
    {
        if (GetParent() != Main.Instance) { if (GetParent() != null) Reparent(Main.Instance, false); else Main.Instance.AddChild(this); }
        GlobalPosition = pos; _yaw = yaw; Velocity = Vector3.Zero;
    }

    public void LeaveStation() { At = Station.None; _boat.Steer = 0f; }

    public void Stagger(Vector3 dir) { if (!OnBoat) return; _stagger = dir * 3.5f; _staggerT = 0.4f; Shake = MathF.Max(Shake, 0.8f); if (At == Station.None && _boat.ToLocal(GlobalPosition).X is var x && MathF.Abs(x) > 1.5f && GD.Randf() < 0.25f) { Velocity += dir * 4f + Vector3.Up * 3f; } }

    public void TakeDamage(float dmg, Vector3 from)
    {
        P.PlayerHealth = MathF.Max(0f, P.PlayerHealth - dmg);
        Shake = 1.2f;
        Velocity += (GlobalPosition - from).Normalized() with { Y = 0.4f } * 6f;
        Sfx.Play2D("hull_hit", -4f);
        if (P.PlayerHealth <= 0f) Died?.Invoke();
    }

    public override void _UnhandledInput(InputEvent e)
    {
        if (InputLocked || Input.MouseMode != Input.MouseModeEnum.Captured) return;
        if (e is InputEventMouseMotion m)
        {
            float sens = 0.0022f * (Main.Instance.Settings?.MouseSensitivity ?? 1f);
            _yaw -= m.Relative.X * sens;
            _pitch = Mathf.Clamp(_pitch - m.Relative.Y * sens, -1.45f, 1.45f);
        }
        if (e is InputEventKey k && k.Pressed && !k.Echo)
        {
            switch (k.PhysicalKeycode)
            {
                case Key.E: Use(); break;
                case Key.F: _torch.Visible = !_torch.Visible; Sfx.Play2D("ui_click", -8f); break;
                case Key.H: if (At == Station.Wheel) _boat.Horn(); break;
                case Key.L: if (At == Station.Wheel || OnBoat) _boat.ToggleLights(); break;
                case Key.W: if (At == Station.Wheel) _boat.ThrottleUp(); break;
                case Key.S: if (At == Station.Wheel) _boat.ThrottleDown(); break;
                case Key.Space: if (At == Station.Wheel) _boat.Neutral(); break;
            }
            if (At == Station.Gun && k.PhysicalKeycode >= Key.Key1 && k.PhysicalKeycode <= Key.Key6)
            {
                var list = Main.Instance.Data.Weapons;
                int i = (int)(k.PhysicalKeycode - Key.Key1);
                if (i < list.Count && P.WeaponsUnlocked.Contains(list[i].Id)) { P.EquippedWeapon = list[i].Id; _boat.Turret.RefreshWeapon(); Sfx.Play2D("upgrade", -8f); }
            }
        }
        if (e is InputEventMouseButton mb && mb.Pressed && At == Station.Gun)
        {
            if (mb.ButtonIndex == MouseButton.WheelUp) _boat.Turret.CycleWeapon(1);
            if (mb.ButtonIndex == MouseButton.WheelDown) _boat.Turret.CycleWeapon(-1);
        }
    }

    void Use()
    {
        if (At != Station.None) { LeaveStation(); return; }
        Focus?.Interact(this);
    }

    /// <summary>Called by the boat's station interactables.</summary>
    public void TakeStation(Station s)
    {
        if (!OnBoat) return;
        At = s;
        var stand = s == Station.Wheel ? Boat.Boat.WheelStand : Boat.Boat.GunStand;
        Position = stand + Vector3.Up * 0.05f;
        _yaw = 0f; _pitch = s == Station.Gun ? 0.05f : -0.1f;
    }

    public override void _PhysicsProcess(double delta)
    {
        float dt = (float)delta;
        bool onBoat = OnBoat;
        UpDirection = onBoat ? _boat.GlobalBasis.Y.Normalized() : Vector3.Up;
        bool active = !InputLocked && !Main.Instance.Paused;

        Vector2 input = Vector2.Zero;
        bool run = false, jump = false, crouch = false;
        if (active)
        {
            if (Input.IsPhysicalKeyPressed(Key.W) || TestWalk) input.Y += 1;
            if (Input.IsPhysicalKeyPressed(Key.S)) input.Y -= 1;
            if (Input.IsPhysicalKeyPressed(Key.A)) input.X -= 1;
            if (Input.IsPhysicalKeyPressed(Key.D)) input.X += 1;
            run = Input.IsPhysicalKeyPressed(Key.Shift);
            jump = Input.IsPhysicalKeyPressed(Key.Space);
            crouch = Input.IsPhysicalKeyPressed(Key.Ctrl) || Input.IsPhysicalKeyPressed(Key.C);
        }

        // ---- stations: the player stays put and drives / shoots instead of walking
        if (At != Station.None && !onBoat) At = Station.None;
        if (At == Station.Wheel)
        {
            _boat.Steer = active ? input.X : 0f;
            Position = Position.Lerp(Boat.Boat.WheelStand + Vector3.Up * 0.05f, 1f - MathF.Exp(-dt * 8f));
            input = Vector2.Zero; jump = false;
        }
        else if (At == Station.Gun)
        {
            Position = Position.Lerp(Boat.Boat.GunStand + Vector3.Up * 0.05f, 1f - MathF.Exp(-dt * 8f));
            _boat.Turret.AimAlong(-Cam.GlobalBasis.Z);
            _boat.Turret.Trigger(active && Input.IsMouseButtonPressed(MouseButton.Left), dt);
            input = Vector2.Zero; jump = false;
        }

        Rotation = new Vector3(0, _yaw, 0);
        var forward = -GlobalBasis.Z; var right = GlobalBasis.X;

        // ---- water
        float eta = Water.HeightAt(GlobalPosition.X, GlobalPosition.Z);
        bool wasSwimming = Swimming;
        Swimming = !onBoat && GlobalPosition.Y < eta - 1.05f;
        if (Swimming && !wasSwimming) { Sfx.At(GlobalPosition, "splash_small", 0f); Main.Instance.Water.Disturb(GlobalPosition, 0.6f, 4f); }
        if (Swimming != _swimSfx.Playing) { if (Swimming) _swimSfx.Play(); else _swimSfx.Stop(); }

        Crouching = crouch && !Swimming;
        var up = UpDirection;
        var v = Velocity;
        var planar = forward * input.Y + right * input.X;
        planar -= up * planar.Dot(up);
        if (planar.LengthSquared() > 1f) planar = planar.Normalized();

        if (Swimming)
        {
            var target = planar * SwimSpeed;
            v.X = Mathf.Lerp(v.X, target.X, 1f - MathF.Exp(-dt * 2f));
            v.Z = Mathf.Lerp(v.Z, target.Z, 1f - MathF.Exp(-dt * 2f));
            float floatY = eta - 1.35f;
            v.Y = Mathf.Lerp(v.Y, (floatY - GlobalPosition.Y) * 2.5f, 1f - MathF.Exp(-dt * 4f));
            if (jump) TryClimbOut();
            if (planar.LengthSquared() > 0.1f && (int)(Time.GetTicksMsec() / 700) % 2 == 0) Main.Instance.Water.Disturb(GlobalPosition, 0.12f, 2f);
        }
        else
        {
            float speed = Crouching ? CrouchSpeed : run ? RunSpeed : WalkSpeed;
            // Wading through shallows is slow.
            if (!onBoat && GlobalPosition.Y < eta - 0.3f) speed *= 0.6f;
            var vUp = up * v.Dot(up);
            var vPlanar = v - vUp;
            float accel = IsOnFloor() ? 12f : 2f;
            vPlanar = vPlanar.Lerp(planar * speed, 1f - MathF.Exp(-dt * accel));
            if (_staggerT > 0f) { vPlanar += _stagger * dt * 6f; _staggerT -= dt; }
            if (IsOnFloor())
            {
                vUp = Vector3.Zero;
                if (jump && !Crouching) vUp = up * JumpSpeed;
            }
            else vUp -= up * Gravity * dt;
            v = vPlanar + vUp;
        }
        Velocity = v;
        MoveAndSlide();
        UpdateSurface();

        // ---- footsteps
        if (IsOnFloor() && !Swimming)
        {
            float moved = new Vector2(Velocity.X, Velocity.Z).Length() * dt;
            if (onBoat) moved = (Velocity - up * Velocity.Dot(up)).Length() * dt;
            _stepDist += moved;
            _bob += moved * 2.4f;
            float stride = run ? 1.6f : 1.1f;
            if (_stepDist > stride)
            {
                _stepDist = 0f;
                bool wood = onBoat || OnPlanks();
                Sfx.At(GlobalPosition, (wood ? "step_wood_" : "step_mud_") + (GD.Randi() % 4 + 1), Crouching ? -16f : run ? -4f : -9f, 4f);
                if (!wood && GlobalPosition.Y < eta) Main.Instance.Water.Disturb(GlobalPosition, 0.1f, 2f);
            }
        }

        // ---- what am I looking at?
        Focus = null;
        if (At == Station.None && _ray.IsColliding())
        {
            for (Node n = _ray.GetCollider() as Node; n != null; n = n.GetParent())
                if (n is IInteractable it) { if (it.Prompt != null) Focus = it; break; }
        }

        // Health creeps back when nothing is chewing on you.
        if (Creature.Director.Instance?.Mode is Creature.Director.State.Roam or null) P.PlayerHealth = MathF.Min(100f, P.PlayerHealth + dt * 2f);
        if (Swimming && Creature.Director.Instance?.Mode == Creature.Director.State.Dead) { }
    }

    bool OnPlanks()
    {
        for (int i = 0; i < GetSlideCollisionCount(); i++)
            if (GetSlideCollision(i).GetCollider() is Node n && !n.IsInGroup("ground")) return true;
        return false;
    }

    /// <summary>Switch frames when we step from the boat to land or back (River's approach).</summary>
    void UpdateSurface()
    {
        for (int i = 0; i < GetSlideCollisionCount(); i++)
        {
            var c = GetSlideCollision(i);
            if (c.GetNormal().Dot(UpDirection) < 0.6f) continue;
            var body = c.GetCollider() as Node;
            if (body == _boat.Deck && !OnBoat) { Reparent(_boat, true); _yaw = Rotation.Y; return; }
            if (body != _boat.Deck && body != null && OnBoat) { Reparent(Main.Instance, true); _yaw = Rotation.Y; LeaveStation(); return; }
        }
        if (OnBoat)
        {
            var lp = Position;
            bool overDeck = MathF.Abs(lp.X) < Boat.Boat.RailX - 0.1f && lp.Z > -Boat.Boat.Length * 0.5f + 1.2f && lp.Z < Boat.Boat.Length * 0.5f - 0.15f;
            if (overDeck && lp.Y < Boat.Boat.DeckTop - 0.05f && lp.Y > Boat.Boat.DeckTop - 1.5f) { Position = lp with { Y = Boat.Boat.DeckTop }; Velocity = Velocity with { Y = 0f }; return; }
            if (GlobalPosition.Y < _boat.GlobalPosition.Y - 0.8f) { Reparent(Main.Instance, true); _yaw = Rotation.Y; LeaveStation(); }
        }
    }

    void TryClimbOut()
    {
        var local = _boat.ToLocal(GlobalPosition);
        if (MathF.Abs(local.X) < Boat.Boat.Beam * 0.5f + 1.3f && MathF.Abs(local.Z) < Boat.Boat.Length * 0.5f + 1.3f)
        {
            Reparent(_boat, false);
            Position = new Vector3(Math.Clamp(local.X, -1.2f, 1.2f), Boat.Boat.DeckTop + 0.1f, Math.Clamp(local.Z, -0.2f, 1.0f));
            Velocity = Vector3.Zero; _yaw = 0f;
            Sfx.At(GlobalPosition, "splash_small", -4f);
        }
        else Velocity = Velocity with { Y = 2.6f };
    }

    public override void _Process(double delta)
    {
        float dt = (float)delta;
        _eye = Mathf.Lerp(_eye, Crouching ? CrouchEye : Swimming ? 1.45f : EyeHeight, 1f - MathF.Exp(-dt * 10f));
        Shake = MathF.Max(0f, Shake - dt * 1.5f);
        float bobY = MathF.Sin(_bob * 2f) * 0.035f, bobX = MathF.Cos(_bob) * 0.02f;
        var level = Basis.FromEuler(new Vector3(_pitch, GlobalRotation.Y, 0));
        var attached = GlobalBasis * Basis.FromEuler(new Vector3(_pitch, 0, 0));
        // On the boat the eye compensates most of the roll, but not all: you feel the water.
        var b = OnBoat ? attached.Orthonormalized().Slerp(level.Orthonormalized(), 0.6f) : level;
        if (Shake > 0f) b = b.Rotated(b.Z, (float)GD.RandRange(-1, 1) * Shake * 0.03f).Rotated(Vector3.Up, (float)GD.RandRange(-1, 1) * Shake * 0.02f);
        Cam.GlobalTransform = new Transform3D(b, GlobalPosition + UpDirection * (_eye + bobY) + b.X * bobX);
    }
}
