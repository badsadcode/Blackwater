using System;
using System.Collections.Generic;
using Blackwater.Core;
using Blackwater.World;
using Godot;

namespace Blackwater.Boat;

/// <summary>Anything weapons can hurt (the Miremaw's body parts).</summary>
public interface IHittable { void TakeHit(float damage, Vector3 at, string kind); }

/// <summary>
/// The stern weapon mount. One weapon at a time (chosen from the unlocked ones), all sharing the heat mechanic:
/// every shot adds heat, the gun cools when idle, and at full heat it locks until it has cooled down a lot.
/// Kinds (data/boat.json): gun (hitscan bullets with tracers), harpoon and cannon (ballistic projectiles),
/// flame (short cone), shock (a beam that also slows the creature).
/// </summary>
public partial class Turret : Node3D
{
    public const uint HitMask = 1 | 16;    // terrain/buildings + creature parts

    public float Heat { get; private set; }
    public bool Overheated { get; private set; }
    public GameData.Weapon Weapon { get; private set; }
    public Node3D Muzzle;

    Boat _boat;
    GameProgress _p;
    GameData _d;
    Node3D _yaw, _pitch, _model;
    float _cooldown, _yawAngle, _pitchAngle, _recoil, _flash;
    OmniLight3D _flashLight;
    MeshInstance3D _flashMesh;
    GpuParticles3D _flame;
    AudioStreamPlayer3D _loopSfx;
    MeshInstance3D _beam;
    ImmediateMesh _beamMesh;
    readonly List<Projectile> _projectiles = new();
    readonly RandomNumberGenerator _rng = new();

    sealed class Projectile { public Node3D Node; public Vector3 Vel; public float Life; public bool Explosive; public float Damage; }

    public void Setup(Boat boat, GameProgress p, GameData d)
    {
        _boat = boat; _p = p; _d = d;
        _yaw = new Node3D { Name = "Yaw" }; AddChild(_yaw);
        _pitch = new Node3D { Name = "Pitch", Position = new Vector3(0, 0.25f, 0) }; _yaw.AddChild(_pitch);
        _model = new Node3D(); _pitch.AddChild(_model);
        Muzzle = new Node3D { Name = "Muzzle" }; _pitch.AddChild(Muzzle);
        _flashLight = new OmniLight3D { LightColor = new Color(1f, 0.7f, 0.35f), LightEnergy = 0f, OmniRange = 9f, ShadowEnabled = false, LightVolumetricFogEnergy = 3f };
        Muzzle.AddChild(_flashLight);
        _flashMesh = new MeshInstance3D { Mesh = new SphereMesh { Radius = 0.18f, Height = 0.36f }, MaterialOverride = Mats.Glow(new Color(1f, 0.75f, 0.35f), 6f), Visible = false, CastShadow = GeometryInstance3D.ShadowCastingSetting.Off };
        Muzzle.AddChild(_flashMesh);
        _flame = BuildFlame(); Muzzle.AddChild(_flame);
        _beamMesh = new ImmediateMesh();
        _beam = new MeshInstance3D { Mesh = _beamMesh, MaterialOverride = Mats.Glow(new Color(0.55f, 0.75f, 1f), 8f), TopLevel = true, CastShadow = GeometryInstance3D.ShadowCastingSetting.Off };
        AddChild(_beam);
        _loopSfx = new AudioStreamPlayer3D { Bus = "Sfx", UnitSize = 12f };
        Muzzle.AddChild(_loopSfx);
        RefreshWeapon();
    }

    GpuParticles3D BuildFlame()
    {
        var mat = new ParticleProcessMaterial
        {
            Direction = new Vector3(0, 0, -1), Spread = 7f, InitialVelocityMin = 16f, InitialVelocityMax = 22f, Gravity = new Vector3(0, 2.5f, 0),
            ScaleMin = 0.4f, ScaleMax = 1.2f, DampingMin = 2f, DampingMax = 4f,
            ScaleCurve = new CurveTexture { Curve = Curve01(0.3f, 2.2f) },
            ColorRamp = new GradientTexture1D { Gradient = new Gradient { Colors = new[] { new Color(1f, 0.9f, 0.6f, 1f), new Color(1f, 0.45f, 0.1f, 0.9f), new Color(0.3f, 0.1f, 0.05f, 0.5f), new Color(0.1f, 0.1f, 0.1f, 0f) }, Offsets = new[] { 0f, 0.3f, 0.7f, 1f } } },
        };
        var quad = new QuadMesh { Size = new Vector2(0.9f, 0.9f) };
        quad.Material = new StandardMaterial3D
        {
            ShadingMode = BaseMaterial3D.ShadingModeEnum.Unshaded, VertexColorUseAsAlbedo = true, Transparency = BaseMaterial3D.TransparencyEnum.Alpha,
            BlendMode = BaseMaterial3D.BlendModeEnum.Add, BillboardMode = BaseMaterial3D.BillboardModeEnum.Particles, AlbedoTexture = SoftDot(),
        };
        return new GpuParticles3D { Amount = 220, Lifetime = 1.0f, ProcessMaterial = mat, DrawPass1 = quad, Emitting = false, LocalCoords = false, VisibilityAabb = new Aabb(new Vector3(-20, -10, -30), new Vector3(40, 20, 40)) };
    }

    static Curve Curve01(float a, float b) { var c = new Curve(); c.AddPoint(new Vector2(0, a / 2.2f)); c.AddPoint(new Vector2(1, 1)); c.MaxValue = 1f; return c; }

    static Texture2D _dot;
    public static Texture2D SoftDot()
    {
        if (_dot != null) return _dot;
        var img = Image.CreateEmpty(64, 64, false, Image.Format.Rgba8);
        for (int y = 0; y < 64; y++) for (int x = 0; x < 64; x++)
            {
                float d = new Vector2(x - 31.5f, y - 31.5f).Length() / 32f;
                float a = Mathf.Clamp(1f - d, 0f, 1f); a *= a;
                img.SetPixel(x, y, new Color(1, 1, 1, a));
            }
        return _dot = ImageTexture.CreateFromImage(img);
    }

    /// <summary>Builds the equipped weapon's model and muzzle position.</summary>
    public void RefreshWeapon()
    {
        if (_model == null) return;
        if (!_p.WeaponsUnlocked.Contains(_p.EquippedWeapon)) _p.EquippedWeapon = "rustbucket";
        Weapon = _d.FindWeapon(_p.EquippedWeapon);
        foreach (var c in _model.GetChildren()) c.QueueFree();
        var kit = new Kit(_model, null);
        var gun = Mats.Rust(new Color(0.12f, 0.13f, 0.12f), 0.6f);
        var olive = Mats.Rust(new Color(0.22f, 0.25f, 0.14f), 0.6f);
        float len = 1.2f;
        switch (Weapon.Kind)
        {
            case "gun":
                bool heavy = Weapon.Id == "betty";
                kit.Box(new Vector3(0, 0, 0.1f), new Vector3(0.28f, 0.28f, 0.8f), heavy ? olive : gun);
                kit.Cyl(new Vector3(0, 0.02f, -0.75f), heavy ? 0.07f : 0.045f, heavy ? 1.3f : 1.0f, gun, false, new Vector3(90, 0, 0));
                if (heavy) kit.Cyl(new Vector3(0, 0.02f, -0.4f), 0.1f, 0.5f, olive, false, new Vector3(90, 0, 0));
                kit.Box(new Vector3(0.22f, -0.05f, 0.1f), new Vector3(0.16f, 0.22f, 0.3f), olive);    // ammo can
                kit.Box(new Vector3(0, -0.05f, 0.6f), new Vector3(0.5f, 0.05f, 0.05f), gun);           // handles
                len = heavy ? 1.45f : 1.25f; break;
            case "harpoon":
                kit.Cyl(new Vector3(0, 0, -0.3f), 0.14f, 1.6f, olive, false, new Vector3(90, 0, 0));
                kit.Cyl(new Vector3(0, 0, -1.2f), 0.05f, 0.5f, gun, false, new Vector3(90, 0, 0), 0.0f);
                kit.Cyl(new Vector3(0, -0.2f, 0.3f), 0.18f, 0.5f, Mats.Rust(new Color(0.6f, 0.45f, 0.1f), 0.5f), false, new Vector3(90, 0, 0));
                len = 1.45f; break;
            case "flame":
                kit.Cyl(new Vector3(0, 0, -0.4f), 0.06f, 1.2f, gun, false, new Vector3(90, 0, 0));
                kit.Cyl(new Vector3(-0.25f, -0.1f, 0.3f), 0.2f, 0.8f, Mats.Rust(new Color(0.55f, 0.12f, 0.08f), 0.7f), false);
                kit.Cyl(new Vector3(0.25f, -0.1f, 0.3f), 0.2f, 0.8f, Mats.Rust(new Color(0.55f, 0.12f, 0.08f), 0.7f), false);
                len = 1.0f; break;
            case "shock":
                kit.Box(new Vector3(0, 0, 0.1f), new Vector3(0.45f, 0.4f, 0.6f), Mats.Rust(new Color(0.75f, 0.7f, 0.5f), 0.5f));
                for (int i = 0; i < 4; i++) kit.Cyl(new Vector3(0, 0, -0.35f - i * 0.18f), 0.16f - i * 0.02f, 0.06f, Mats.Rust(new Color(0.6f, 0.4f, 0.2f), 0.2f), false, new Vector3(90, 0, 0));
                kit.Cyl(new Vector3(0, 0, -0.7f), 0.03f, 0.8f, gun, false, new Vector3(90, 0, 0));
                len = 1.1f; break;
            case "cannon":
                kit.Box(new Vector3(0, 0, 0.2f), new Vector3(0.6f, 0.5f, 0.9f), olive);
                kit.Cyl(new Vector3(0, 0.03f, -0.9f), 0.15f, 1.9f, gun, false, new Vector3(90, 0, 0), 0.12f);
                for (int i = 0; i < 5; i++) kit.Cyl(new Vector3(0, 0.03f, -0.3f - i * 0.25f), 0.2f, 0.06f, Mats.Rust(new Color(0.5f, 0.55f, 0.6f), 0.3f), false, new Vector3(90, 0, 0));
                kit.Box(new Vector3(0.36f, 0.05f, 0.2f), new Vector3(0.12f, 0.35f, 0.5f), Mats.Glow(new Color(0.3f, 1f, 0.5f), 1.5f), false);
                len = 1.9f; break;
        }
        Muzzle.Position = new Vector3(0, 0.03f, -len);
        _flame.Emitting = false;
        Heat = 0f; Overheated = false;
        _boat?.LocalizeMaterials(this);
    }

    public void CycleWeapon(int dir)
    {
        var list = _d.Weapons.FindAll(w => _p.WeaponsUnlocked.Contains(w.Id));
        if (list.Count <= 1) return;
        int i = list.FindIndex(w => w.Id == _p.EquippedWeapon);
        _p.EquippedWeapon = list[(i + dir + list.Count) % list.Count].Id;
        RefreshWeapon();
        Sfx.Play2D("upgrade", -8f);
    }

    /// <summary>Point the gun along a world direction (the gunner's view).</summary>
    public void AimAlong(Vector3 dir)
    {
        var local = GlobalBasis.Inverse() * dir;
        float yaw = Mathf.Atan2(-local.X, -local.Z);
        float pitch = Mathf.Asin(Mathf.Clamp(local.Y, -1f, 1f));
        _yawAngle = yaw; _pitchAngle = Mathf.Clamp(pitch, Mathf.DegToRad(-15f), Mathf.DegToRad(50f));
    }

    float DamageMult => 1f + 0.12f * _p.Upgrades["weapons"];
    float CoolMult => 1f + 0.08f * _p.Upgrades["weapons"];

    /// <summary>Called every frame by the gunner (held = trigger down).</summary>
    public void Trigger(bool held, float dt)
    {
        bool firing = held && !Overheated;
        if (Weapon.Kind == "flame") _flame.Emitting = firing;
        bool loopKind = Weapon.Kind == "flame" || Weapon.Kind == "shock";
        if (loopKind)
        {
            if (firing && !_loopSfx.Playing) { _loopSfx.Stream = Sfx.Get(Weapon.Kind == "flame" ? "flame_loop" : "shock_loop", true); _loopSfx.Play(); }
            if (!firing && _loopSfx.Playing) _loopSfx.Stop();
        }
        if (!firing) { _beam.Visible = false; return; }
        _cooldown -= dt;
        while (_cooldown <= 0f && !Overheated)
        {
            _cooldown += 1f / Weapon.Rate;
            FireOnce();
            Heat += Weapon.HeatPerShot;
            if (Heat >= 1f) { Heat = 1f; Overheated = true; Sfx.At(Muzzle.GlobalPosition, "overheat", -2f); _flame.Emitting = false; _beam.Visible = false; break; }
        }
    }

    void FireOnce()
    {
        var origin = Muzzle.GlobalPosition;
        var fwd = -Muzzle.GlobalBasis.Z;
        float spread = Mathf.DegToRad(Weapon.Spread);
        var dir = (fwd + Muzzle.GlobalBasis.X * _rng.RandfRange(-spread, spread) + Muzzle.GlobalBasis.Y * _rng.RandfRange(-spread, spread)).Normalized();
        float dmg = Weapon.Damage * DamageMult;
        switch (Weapon.Kind)
        {
            case "gun":
                Hitscan(origin, dir, Weapon.Range, dmg, "bullet", true);
                Flash(0.05f);
                _recoil = 0.06f;
                Sfx.At(origin, Weapon.Id == "betty" ? "hmg_shot" : "mg_shot", Weapon.Id == "betty" ? 2f : 0f, 18f, 0.12f);
                Creature.Director.Instance?.Noise(origin, 600f);
                break;
            case "harpoon":
                Launch(origin, dir * 70f, dmg, false, Harpoon());
                _recoil = 0.25f; Sfx.At(origin, "harpoon_fire", 2f, 14f);
                break;
            case "cannon":
                Launch(origin, dir * 95f, dmg, true, Shell());
                Flash(0.18f); _recoil = 0.45f; Sfx.At(origin, "cannon_fire", 6f, 30f);
                Creature.Director.Instance?.Noise(origin, 1200f);
                break;
            case "flame":
                ConeDamage(origin, fwd, Weapon.Range, 14f, dmg / Weapon.Rate, "fire");
                break;
            case "shock":
                Beam(origin, fwd, Weapon.Range, dmg / Weapon.Rate * 2f);
                break;
        }
    }

    void Flash(float t) { _flash = t; }

    void Hitscan(Vector3 from, Vector3 dir, float range, float dmg, string kind, bool tracer)
    {
        var space = GetWorld3D().DirectSpaceState;
        var q = PhysicsRayQueryParameters3D.Create(from, from + dir * range, HitMask);
        q.CollideWithAreas = false;
        var hit = space.IntersectRay(q);
        float dist = range;
        Vector3 end = from + dir * range;
        if (hit.Count > 0) { end = (Vector3)hit["position"]; dist = from.DistanceTo(end); }
        // Water before the hit?
        if (dir.Y < -0.001f)
        {
            float tw = (0f - from.Y) / dir.Y;
            if (tw > 0f && tw < dist)
            {
                end = from + dir * tw;
                Water.Instance?.Disturb(end, 0.18f, 2.5f);
                if (tracer) Tracer(from, end);
                return;
            }
        }
        if (hit.Count > 0 && (GodotObject)hit["collider"] is Node n && FindHittable(n) is IHittable h) h.TakeHit(dmg, end, kind);
        if (tracer) Tracer(from, end);
    }

    static IHittable FindHittable(Node n)
    {
        for (var c = n; c != null; c = c.GetParent()) if (c is IHittable h) return h;
        return null;
    }

    void Tracer(Vector3 a, Vector3 b)
    {
        var mid = (a + b) * 0.5f; float len = a.DistanceTo(b);
        var mi = new MeshInstance3D { Mesh = new BoxMesh { Size = new Vector3(0.03f, 0.03f, MathF.Min(len, 14f)) }, MaterialOverride = Mats.Glow(new Color(1f, 0.75f, 0.4f), 5f), CastShadow = GeometryInstance3D.ShadowCastingSetting.Off, TopLevel = true };
        AddChild(mi);
        var dir = (b - a).Normalized();
        var segMid = a + dir * MathF.Min(len, 14f) * 0.5f + dir * MathF.Max(0f, len - 14f) * 0.5f;
        mi.GlobalTransform = new Transform3D(Basis.LookingAt(dir, MathF.Abs(dir.Y) > 0.99f ? Vector3.Right : Vector3.Up), segMid);
        GetTree().CreateTimer(0.04).Timeout += mi.QueueFree;
    }

    Node3D Harpoon()
    {
        var n = new Node3D { TopLevel = true };
        n.AddChild(new MeshInstance3D { Mesh = new CylinderMesh { TopRadius = 0.03f, BottomRadius = 0.03f, Height = 1.6f }, MaterialOverride = Mats.Rust(new Color(0.3f, 0.3f, 0.3f), 0.4f), RotationDegrees = new Vector3(90, 0, 0) });
        n.AddChild(new MeshInstance3D { Mesh = new CylinderMesh { TopRadius = 0f, BottomRadius = 0.09f, Height = 0.3f }, MaterialOverride = Mats.Rust(new Color(0.5f, 0.5f, 0.5f), 0.2f), RotationDegrees = new Vector3(-90, 0, 0), Position = new Vector3(0, 0, -0.9f) });
        return n;
    }

    Node3D Shell()
    {
        var n = new Node3D { TopLevel = true };
        n.AddChild(new MeshInstance3D { Mesh = new SphereMesh { Radius = 0.14f, Height = 0.5f }, MaterialOverride = Mats.Glow(new Color(0.4f, 1f, 0.6f), 6f), RotationDegrees = new Vector3(90, 0, 0) });
        n.AddChild(new OmniLight3D { LightColor = new Color(0.4f, 1f, 0.6f), LightEnergy = 2f, OmniRange = 6f });
        return n;
    }

    void Launch(Vector3 from, Vector3 vel, float dmg, bool explosive, Node3D model)
    {
        AddChild(model);
        model.GlobalPosition = from;
        model.LookAt(from + vel, Vector3.Up);
        _projectiles.Add(new Projectile { Node = model, Vel = vel + _boat.LinearVelocity, Life = 4f, Explosive = explosive, Damage = dmg });
    }

    void ConeDamage(Vector3 from, Vector3 fwd, float range, float angleDeg, float dmg, string kind)
    {
        var m = Creature.Director.Instance?.Miremaw;
        if (m == null) return;
        foreach (var part in m.Parts)
        {
            var to = part.GlobalPosition - from;
            float d = to.Length();
            if (d > range + 2f) continue;
            if (to.Normalized().Dot(fwd) < Mathf.Cos(Mathf.DegToRad(angleDeg))) continue;
            ((IHittable)m).TakeHit(dmg, part.GlobalPosition, kind);
            return;
        }
    }

    void Beam(Vector3 from, Vector3 fwd, float range, float dmg)
    {
        var space = GetWorld3D().DirectSpaceState;
        var hit = space.IntersectRay(PhysicsRayQueryParameters3D.Create(from, from + fwd * range, HitMask));
        var end = hit.Count > 0 ? (Vector3)hit["position"] : from + fwd * range;
        if (hit.Count > 0 && (GodotObject)hit["collider"] is Node n && FindHittable(n) is IHittable h) h.TakeHit(dmg, end, "shock");
        // Jagged lightning line, redrawn each tick.
        _beamMesh.ClearSurfaces();
        _beamMesh.SurfaceBegin(Mesh.PrimitiveType.Lines);
        var prev = from; int segs = 14;
        var side = fwd.Cross(Vector3.Up).Normalized(); var up = side.Cross(fwd);
        for (int i = 1; i <= segs; i++)
        {
            var p = from.Lerp(end, i / (float)segs);
            if (i < segs) p += side * _rng.RandfRange(-0.5f, 0.5f) + up * _rng.RandfRange(-0.5f, 0.5f);
            _beamMesh.SurfaceAddVertex(prev); _beamMesh.SurfaceAddVertex(p); prev = p;
        }
        _beamMesh.SurfaceEnd();
        _beam.GlobalTransform = Transform3D.Identity;
        _beam.Visible = true;
        _flash = 0.03f; _flashLight.LightColor = new Color(0.5f, 0.7f, 1f);
        if (end.Y < 0.3f) Water.Instance?.Disturb(end, 0.3f, 2f);
    }

    void Explode(Vector3 at, float dmg)
    {
        Sfx.At(at, "explosion", 8f, 40f);
        Water.Instance?.Disturb(at, 2.2f, 8f);
        var light = new OmniLight3D { LightColor = new Color(1f, 0.6f, 0.3f), LightEnergy = 16f, OmniRange = 30f, LightVolumetricFogEnergy = 6f, TopLevel = true };
        AddChild(light); light.GlobalPosition = at + Vector3.Up;
        var ball = new MeshInstance3D { Mesh = new SphereMesh { Radius = 1f, Height = 2f }, MaterialOverride = Mats.Glow(new Color(1f, 0.55f, 0.2f), 5f), TopLevel = true, CastShadow = GeometryInstance3D.ShadowCastingSetting.Off };
        AddChild(ball); ball.GlobalPosition = at;
        var tw = CreateTween();
        tw.SetParallel();
        tw.TweenProperty(ball, "scale", Vector3.One * 6f, 0.35f);
        tw.TweenProperty(light, "light_energy", 0f, 0.6f);
        tw.Chain().TweenCallback(Callable.From(() => { ball.QueueFree(); light.QueueFree(); }));
        var m = Creature.Director.Instance?.Miremaw;
        if (m != null && m.Parts.Exists(p => p.GlobalPosition.DistanceTo(at) < 7f)) ((IHittable)m).TakeHit(dmg, at, "explosion");
        Creature.Director.Instance?.Noise(at, 1500f);
    }

    public override void _Process(double delta)
    {
        float dt = (float)delta;
        // Cool down when not firing (and a little even when firing, but not enough to sustain).
        Heat = MathF.Max(0f, Heat - Weapon.Cool * CoolMult * dt * (_cooldown > -0.1f && _cooldown < 1f / Weapon.Rate ? 0.35f : 1f));
        if (Overheated && Heat < 0.35f) Overheated = false;
        _cooldown = MathF.Max(_cooldown, -0.2f);

        // Aim smoothing (it's a heavy old mount).
        _yaw.Rotation = new Vector3(0, Mathf.LerpAngle(_yaw.Rotation.Y, _yawAngle, 1f - MathF.Exp(-dt * 14f)), 0);
        _pitch.Rotation = new Vector3(Mathf.Lerp(_pitch.Rotation.X, _pitchAngle, 1f - MathF.Exp(-dt * 14f)), 0, 0);
        _recoil = MathF.Max(0f, _recoil - dt * 1.5f);
        _model.Position = new Vector3(0, 0, _recoil);
        _flash -= dt;
        _flashLight.LightEnergy = _flash > 0f ? 6f : 0f;
        _flashMesh.Visible = _flash > 0f && Weapon.Kind != "shock";
        if (_flash <= 0f) _flashLight.LightColor = new Color(1f, 0.7f, 0.35f);

        // Projectiles.
        var space = GetWorld3D().DirectSpaceState;
        for (int i = _projectiles.Count - 1; i >= 0; i--)
        {
            var pr = _projectiles[i];
            pr.Life -= dt;
            var from = pr.Node.GlobalPosition;
            pr.Vel += Vector3.Down * 9.81f * dt * (pr.Explosive ? 0.5f : 0.8f);
            var to = from + pr.Vel * dt;
            var hit = space.IntersectRay(PhysicsRayQueryParameters3D.Create(from, to, HitMask));
            bool done = pr.Life <= 0f;
            if (hit.Count > 0)
            {
                var at = (Vector3)hit["position"];
                if (pr.Explosive) Explode(at, pr.Damage);
                else
                {
                    if ((GodotObject)hit["collider"] is Node n && FindHittable(n) is IHittable h) { h.TakeHit(pr.Damage, at, "harpoon"); Sfx.At(at, "harpoon_hit", 4f, 14f); }
                }
                done = true;
            }
            else if (to.Y < 0f)
            {
                if (pr.Explosive) Explode(new Vector3(to.X, 0, to.Z), pr.Damage * 0.6f);
                else { Water.Instance?.Disturb(to, 0.6f, 4f); Sfx.At(to, "splash_small", -2f); }
                done = true;
            }
            if (done) { pr.Node.QueueFree(); _projectiles.RemoveAt(i); continue; }
            pr.Node.GlobalPosition = to;
            if (pr.Vel.LengthSquared() > 0.01f) pr.Node.LookAt(to + pr.Vel, Vector3.Up);
        }
    }
}
