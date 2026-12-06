using System;
using System.Collections.Generic;
using Blackwater.Boat;
using Blackwater.World;
using Godot;

namespace Blackwater.Creature;

/// <summary>
/// THE MIREMAW. A 22 m amphibious horror: salamander body, crocodile limbs, catfish barbels, a mouth far too wide,
/// pale blind-looking eyes, parasitic growths and spines along its back.
///
/// Body: a chain of segments that follows the head's path (like a snake), so it swims in S-curves and its back
/// breaks the surface in a line behind the head. Four limbs paddle when swimming and walk on land.
/// Motion: the head steers towards <see cref="Target"/> at <see cref="Speed"/>, at a chosen depth below the water
/// (or on the ground where the water is too shallow: it simply walks out of the swamp).
/// The <see cref="Director"/> decides what it wants; this class just does it well.
/// Hits: every segment has a collider on layer 5 (value 16); the head takes double damage (aim for the eyes).
/// </summary>
public partial class Miremaw : Node3D, IHittable
{
    public const int Segments = 16;
    const float SegLen = 1.35f;

    public Vector3 Target;           // where the head goes
    public float Speed = 4f;         // m/s
    public float Depth = 4f;         // metres under the surface the head swims at (negative: above)
    public float JawOpen;            // 0..1
    public float Slow { get; private set; }   // the Shocker's effect, 0..1
    public bool OnLand { get; private set; }
    public float Health = 220f;
    public float MaxHealth = 220f;
    public float EncounterDamage;    // damage taken this encounter (Director decides when to retreat)
    public event Action<float, string> Damaged;
    public readonly List<Node3D> Parts = new();

    Vector3 _head;                   // head position
    Vector3 _heading = Vector3.Forward;
    readonly List<Vector3> _trail = new();     // past head positions (newest first), spaced ~0.25 m
    readonly Node3D[] _seg = new Node3D[Segments];
    Node3D _jaw, _skull;
    readonly List<(Node3D hip, Node3D upper, Node3D lower, int seg, float side, float phase)> _legs = new();
    readonly List<Node3D> _barbels = new();
    readonly List<ShaderMaterial> _mats = new();
    float _walkPhase, _hurtFlash, _burn, _shockFx, _t, _surfaceTimer, _swimPhase;
    AudioStreamPlayer3D _growl, _rumble;

    public Vector3 HeadPosition => _head;
    public Vector3 Heading => _heading;
    public bool Surfaced => _head.Y > -1.2f;

    public override void _Ready()
    {
        var skinMat = Mat(false);
        var growthMat = Mat(true);
        var toothMat = new StandardMaterial3D { AlbedoColor = new Color(0.62f, 0.58f, 0.45f), Roughness = 0.35f };
        var eyeMat = new StandardMaterial3D { AlbedoColor = new Color(0.8f, 0.82f, 0.7f), Roughness = 0.05f, EmissionEnabled = true, Emission = new Color(0.75f, 0.85f, 0.6f), EmissionEnergyMultiplier = 0.6f, RimEnabled = true };

        var rng = new RandomNumberGenerator { Seed = 666 };
        for (int i = 0; i < Segments; i++)
        {
            float t = i / (float)(Segments - 1);
            // Thickest just behind the shoulders, tapering into a long flat tail.
            float girth = i == 0 ? 1.9f : Mathf.Lerp(2.3f, 0.25f, Mathf.Pow(Mathf.Max(0f, (t - 0.12f) / 0.88f), 0.9f));
            var seg = new Node3D { Name = $"Seg{i}", TopLevel = true };
            AddChild(seg);
            _seg[i] = seg;
            if (i == 0) continue;   // the head is built separately
            var body = new MeshInstance3D { Mesh = new SphereMesh { Radius = 1f, Height = 2f, RadialSegments = 20, Rings = 10 }, MaterialOverride = skinMat, Scale = new Vector3(girth * 1.15f, girth * 0.8f, SegLen * 1.05f) };
            seg.AddChild(body);
            // Spines along the back, crooked and broken.
            if (i < Segments - 2)
            {
                float h = girth * rng.RandfRange(0.5f, 1.0f);
                seg.AddChild(new MeshInstance3D { Mesh = new CylinderMesh { TopRadius = 0.01f, BottomRadius = 0.14f * girth, Height = h }, MaterialOverride = growthMat, Position = new Vector3(rng.RandfRange(-0.15f, 0.15f), girth * 0.75f + h * 0.4f, 0), RotationDegrees = new Vector3(rng.RandfRange(15, 45), 0, rng.RandfRange(-15, 15)) });
            }
            // Growths: dark lumps bulging out of the hide.
            int lumps = rng.RandiRange(0, 3);
            for (int g = 0; g < lumps; g++)
            {
                float a = rng.RandfRange(-2.4f, 2.4f);
                float r = rng.RandfRange(0.2f, 0.5f) * girth;
                seg.AddChild(new MeshInstance3D { Mesh = new SphereMesh { Radius = r, Height = r * 2f }, MaterialOverride = growthMat, Position = new Vector3(Mathf.Sin(a) * girth * 1.05f, Mathf.Cos(a) * girth * 0.75f, rng.RandfRange(-0.4f, 0.4f)) });
            }
            AddHitbox(seg, new SphereShape3D { Radius = girth * 0.9f }, 1f);
        }

        // ---------------------------------------------------------- head
        var head = _seg[0];
        _skull = new Node3D(); head.AddChild(_skull);
        // Flat, wide skull (salamander) with a catfish snout.
        _skull.AddChild(new MeshInstance3D { Mesh = new SphereMesh { Radius = 1f, Height = 2f, RadialSegments = 24, Rings = 12 }, MaterialOverride = skinMat, Scale = new Vector3(2.0f, 0.75f, 2.2f), Position = new Vector3(0, 0.35f, -0.6f) });
        _skull.AddChild(new MeshInstance3D { Mesh = new SphereMesh { Radius = 1f, Height = 2f }, MaterialOverride = skinMat, Scale = new Vector3(1.6f, 0.45f, 1.2f), Position = new Vector3(0, 0.25f, -2.3f) });
        // Upper teeth: two uneven rows around the snout.
        AddTeeth(_skull, 0.0f, -1f, toothMat, rng, 26);
        // Eyes: four, pale, too far apart.
        foreach (var (x, y, z, r) in new[] { (-1.45f, 0.75f, -1.0f, 0.24f), (1.45f, 0.75f, -1.0f, 0.24f), (-1.05f, 0.85f, -1.75f, 0.13f), (1.05f, 0.85f, -1.75f, 0.13f) })
            _skull.AddChild(new MeshInstance3D { Mesh = new SphereMesh { Radius = r, Height = r * 2f }, MaterialOverride = eyeMat, Position = new Vector3(x, y, z) });
        // Barbels: long whiskers that drag in the water.
        foreach (var (x, len) in new[] { (-1.2f, 3.2f), (1.2f, 3.2f), (-0.6f, 2.0f), (0.6f, 2.0f) })
        {
            var b = new Node3D { Position = new Vector3(x, 0.05f, -2.7f) };
            _skull.AddChild(b);
            b.AddChild(new MeshInstance3D { Mesh = new CylinderMesh { TopRadius = 0.11f, BottomRadius = 0.01f, Height = len }, MaterialOverride = skinMat, Position = new Vector3(0, -len * 0.5f, 0) });
            _barbels.Add(b);
        }
        // Lower jaw on a hinge at the back of the skull: opens VERY wide.
        _jaw = new Node3D { Position = new Vector3(0, -0.05f, 0.4f) };
        head.AddChild(_jaw);
        _jaw.AddChild(new MeshInstance3D { Mesh = new SphereMesh { Radius = 1f, Height = 2f, RadialSegments = 20, Rings = 10 }, MaterialOverride = skinMat, Scale = new Vector3(1.9f, 0.42f, 2.9f), Position = new Vector3(0, -0.2f, -1.9f) });
        AddTeeth(_jaw, -0.05f, 1f, toothMat, rng, 24, -1.5f);
        // Inside of the mouth: dark, wet, red.
        _jaw.AddChild(new MeshInstance3D { Mesh = new SphereMesh { Radius = 1f, Height = 2f }, MaterialOverride = new StandardMaterial3D { AlbedoColor = new Color(0.18f, 0.03f, 0.03f), Roughness = 0.15f }, Scale = new Vector3(1.6f, 0.2f, 2.5f), Position = new Vector3(0, 0.05f, -1.9f) });
        AddHitbox(head, new SphereShape3D { Radius = 1.9f }, 2f, new Vector3(0, 0.3f, -1.2f));

        // ---------------------------------------------------------- limbs (segments 3 and 9)
        foreach (var (si, side, phase) in new[] { (3, -1f, 0f), (3, 1f, 0.5f), (9, -1f, 0.5f), (9, 1f, 0f) })
        {
            var hip = new Node3D { Position = new Vector3(side * 1.9f, -0.3f, 0) };
            _seg[si].AddChild(hip);
            var upper = new Node3D(); hip.AddChild(upper);
            upper.AddChild(new MeshInstance3D { Mesh = new CapsuleMesh { Radius = 0.42f, Height = 2.6f }, MaterialOverride = skinMat, Position = new Vector3(side * 1.1f, 0, 0), RotationDegrees = new Vector3(0, 0, 90) });
            var lower = new Node3D { Position = new Vector3(side * 2.1f, 0, 0) };
            upper.AddChild(lower);
            lower.AddChild(new MeshInstance3D { Mesh = new CapsuleMesh { Radius = 0.32f, Height = 2.4f }, MaterialOverride = skinMat, Position = new Vector3(0, -1.1f, 0) });
            // A splayed webbed hand with claws.
            for (int c = 0; c < 4; c++)
                lower.AddChild(new MeshInstance3D { Mesh = new CylinderMesh { TopRadius = 0.0f, BottomRadius = 0.09f, Height = 0.7f }, MaterialOverride = toothMat, Position = new Vector3((c - 1.5f) * 0.18f, -2.3f, -0.25f), RotationDegrees = new Vector3(-70, 0, (c - 1.5f) * 12f) });
            _legs.Add((hip, upper, lower, si, side, phase));
        }

        // Sounds that travel with it.
        _growl = Sfx.Player3D("creature_growl", true, -6f, 18f);
        head.AddChild(_growl);
        _rumble = Sfx.Player3D("underwater_rumble", true, -4f, 25f);
        head.AddChild(_rumble);
        _rumble.Play();

        for (int i = 0; i < 400; i++) _trail.Add(_head + Vector3.Back * i * 0.25f);
    }

    ShaderMaterial Mat(bool growth)
    {
        var m = new ShaderMaterial { Shader = GD.Load<Shader>("res://Game/Shaders/Creature.gdshader") };
        m.SetShaderParameter("growth", growth ? 1f : 0f);
        _mats.Add(m);
        return m;
    }

    static void AddTeeth(Node3D parent, float y, float dir, Material mat, RandomNumberGenerator rng, int n, float yOff = 0f)
    {
        for (int i = 0; i < n; i++)
        {
            float t = i / (float)(n - 1);
            float a = Mathf.Lerp(-1.25f, 1.25f, t);
            float row = i % 2 == 0 ? 0f : 0.22f;
            float len = rng.RandfRange(0.25f, 0.6f) * (1f - 0.4f * Mathf.Abs(a));
            var pos = new Vector3(Mathf.Sin(a) * (1.75f - row), y + yOff * 0f, -1.3f - Mathf.Cos(a) * (2.0f - row));
            parent.AddChild(new MeshInstance3D
            {
                Mesh = new CylinderMesh { TopRadius = 0f, BottomRadius = 0.075f, Height = len, RadialSegments = 6 },
                MaterialOverride = mat, Position = pos + new Vector3(0, -dir * len * 0.45f + (dir > 0 ? 0.1f : 0f), 0),
                RotationDegrees = new Vector3(rng.RandfRange(-14, 14) + (dir > 0 ? 180f : 0f), 0, rng.RandfRange(-14, 14)),
            });
        }
    }

    void AddHitbox(Node3D seg, Shape3D shape, float mult, Vector3? offset = null)
    {
        var body = new HitPart { Body = this, Multiplier = mult, CollisionLayer = 16, CollisionMask = 0, SyncToPhysics = false };
        body.AddChild(new CollisionShape3D { Shape = shape, Position = offset ?? Vector3.Zero });
        seg.AddChild(body);
        Parts.Add(seg);
    }

    /// <summary>A collider on one body part; hits are forwarded to the Miremaw with the part's multiplier.</summary>
    public partial class HitPart : AnimatableBody3D, IHittable
    {
        public Miremaw Body; public float Multiplier = 1f;
        public void TakeHit(float damage, Vector3 at, string kind) => Body.TakeHit(damage * Multiplier, at, kind);
    }

    public void TakeHit(float damage, Vector3 at, string kind)
    {
        if (Health <= 0f) return;
        Health -= damage;
        EncounterDamage += damage;
        _hurtFlash = 1f;
        if (kind == "fire") _burn = MathF.Min(1f, _burn + 0.02f);
        if (kind == "shock") { Slow = 1f; _shockFx = 1f; }
        if (kind != "fire" && kind != "shock") World.Water.Instance?.Disturb(at with { Y = 0 }, 0.2f, 2f);
        Damaged?.Invoke(damage, kind);
    }

    /// <summary>Put the creature somewhere (and lay its body out behind it).</summary>
    public void PlaceAt(Vector3 pos, Vector3 heading)
    {
        _head = pos; _heading = heading.Normalized();
        _trail.Clear();
        for (int i = 0; i < 400; i++) _trail.Add(pos - _heading * i * 0.25f);
        Target = pos;
    }

    public float GroundAt(Vector3 p) => Main.Instance.Field.HeightAt(p.X, p.Z);

    public override void _PhysicsProcess(double delta)
    {
        float dt = (float)delta;
        _t += dt;
        Slow = MathF.Max(0f, Slow - dt / 2.5f);
        var main = Main.Instance;
        if (main == null) return;

        // ---- steer the head
        var to = Target - _head; to.Y = 0;
        float dist = to.Length();
        float speed = Speed * (1f - 0.65f * Slow) * (OnLand ? 0.55f : 1f);
        if (dist > 0.5f)
        {
            var want = to / dist;
            // Turn rate limited: it's huge. Faster when charging.
            float turn = (0.9f + speed * 0.12f) * dt;
            var cur = new Vector3(_heading.X, 0, _heading.Z).Normalized();
            float ang = cur.SignedAngleTo(want, Vector3.Up);
            cur = cur.Rotated(Vector3.Up, Mathf.Clamp(ang, -turn, turn));
            _heading = cur;
            float step = MathF.Min(speed * dt, dist);
            _head += _heading * step;
            _swimPhase += step * 0.35f;
        }
        // ---- vertical: swim at depth, or walk on the ground where it's shallow
        float ground = GroundAt(_head);
        float waterY = World.Water.HeightAt(_head.X, _head.Z);
        float swimY = waterY - Depth;
        float minY = ground + 1.6f;                 // belly on the bottom
        OnLand = ground > waterY - 1.8f;
        float targetY = OnLand ? ground + 1.9f : MathF.Max(swimY, minY);
        _head.Y = Mathf.Lerp(_head.Y, targetY, 1f - MathF.Exp(-dt * (OnLand ? 5f : 1.6f)));

        // ---- trail and segments
        if (_trail.Count == 0 || _trail[0].DistanceTo(_head) > 0.25f)
        {
            _trail.Insert(0, _head);
            if (_trail.Count > 400) _trail.RemoveAt(_trail.Count - 1);
        }
        else _trail[0] = _head;
        LayOutBody(dt);

        // ---- surfacing makes ripples and wakes
        _surfaceTimer -= dt;
        if (_surfaceTimer <= 0f && !OnLand)
        {
            _surfaceTimer = 0.3f;
            for (int i = 0; i < Segments; i += 3)
            {
                var p = _seg[i].GlobalPosition;
                float depthBelow = waterY - p.Y;
                if (depthBelow < 3.2f) World.Water.Instance?.Disturb(p with { Y = 0 }, Mathf.Lerp(1.6f, 0.3f, depthBelow / 3.2f) * (speed > 3f ? 1.3f : 0.8f), 6f);
            }
        }
    }

    void LayOutBody(float dt)
    {
        // Walk along the trail: segment i sits i * SegLen behind the head.
        float sway = MathF.Sin(_swimPhase * 2.2f) * (OnLand ? 0.12f : 0.35f);
        int k = 0; float acc = 0f;
        Vector3 prev = _head;
        for (int i = 0; i < Segments; i++)
        {
            float want = i * SegLen;
            Vector3 pos = _trail[^1];
            for (; k < _trail.Count - 1; k++)
            {
                float d = _trail[k].DistanceTo(_trail[k + 1]);
                if (acc + d >= want) { pos = _trail[k].Lerp(_trail[k + 1], (want - acc) / MathF.Max(d, 1e-4f)); break; }
                acc += d;
            }
            // Side-to-side undulation growing towards the tail.
            var dir = i == 0 ? _heading : (prev - pos).Normalized();
            if (dir.LengthSquared() < 0.01f) dir = _heading;
            var side = dir.Cross(Vector3.Up).Normalized();
            float wave = MathF.Sin(_swimPhase * 2.2f - i * 0.55f) * sway * (0.2f + i / (float)Segments) * 1.6f;
            var p = pos + side * wave;
            // Never through the ground.
            float g = GroundAt(p);
            p.Y = MathF.Max(p.Y, g + 0.6f);
            _seg[i].GlobalTransform = new Transform3D(Basis.LookingAt(i == 0 ? _heading + Vector3.Up * Mathf.Clamp(_head.Y - _trail[Math.Min(8, _trail.Count - 1)].Y, -0.5f, 0.5f) : dir, Vector3.Up), p);
            prev = pos;
        }
        // Jaw, barbels, legs.
        _jaw.RotationDegrees = new Vector3(Mathf.Lerp(0f, 48f, JawOpen) + MathF.Sin(_t * 1.3f) * 2f, 0, 0);
        for (int b = 0; b < _barbels.Count; b++)
            _barbels[b].RotationDegrees = new Vector3(70f + MathF.Sin(_t * 1.7f + b) * 12f, 0, (b % 2 == 0 ? -1 : 1) * (15f + MathF.Sin(_t + b) * 8f));
        _walkPhase += dt * (OnLand ? Speed * 0.6f : 1.2f + Speed * 0.15f);
        foreach (var (hip, upper, lower, si, side, phase) in _legs)
        {
            float ph = (_walkPhase + phase) * Mathf.Tau;
            if (OnLand)
            {
                // Sprawling walk: swing forward/back, lift, plant.
                upper.Rotation = new Vector3(0, side * MathF.Sin(ph) * 0.6f, side * (-0.35f + MathF.Max(0f, MathF.Cos(ph)) * 0.35f));
                lower.Rotation = new Vector3(0, 0, side * 0.15f);
            }
            else
            {
                // Tucked back along the body, sculling a little.
                upper.Rotation = new Vector3(0, side * (1.0f + MathF.Sin(ph) * 0.25f), side * 0.25f);
                lower.Rotation = new Vector3(0.6f, 0, 0);
            }
        }
    }

    public override void _Process(double delta)
    {
        float dt = (float)delta;
        _hurtFlash = MathF.Max(0f, _hurtFlash - dt * 4f);
        _shockFx = MathF.Max(0f, _shockFx - dt * 2f);
        foreach (var m in _mats)
        {
            m.SetShaderParameter("hurt", _hurtFlash);
            m.SetShaderParameter("burn", _burn);
            m.SetShaderParameter("shock", _shockFx);
        }
        bool near = Surfaced || OnLand;
        if (near && !_growl.Playing) _growl.Play();
        if (!near && _growl.Playing) _growl.Stop();
        _rumble.VolumeDb = Surfaced ? -18f : -2f;
    }

    public void Roar(bool far = false) => Sfx.At(_seg[0].GlobalPosition, far ? "creature_roar_far" : "creature_roar", far ? 6f : 10f, far ? 200f : 60f, 0.05f);
}
