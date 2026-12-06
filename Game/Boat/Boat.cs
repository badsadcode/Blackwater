using System;
using System.Collections.Generic;
using Blackwater.Core;
using Blackwater.World;
using Godot;

namespace Blackwater.Boat;

/// <summary>
/// The player's riverboat: a rigid body floating on the swamp (buoyancy per hull point on Core/Waves), pushed by a
/// propeller at the stern, steered by a rudder. Arcade, but with weight: it leans in turns and pitches when the
/// throttle bites. The throttle STAYS where it was set when the player walks away from the wheel (so you can run to
/// the gun mid-chase).
///
/// Layout (local: -Z is the bow, +Z the stern, Y up, deck top at <see cref="DeckTop"/>):
///   bow: headlights · wheelhouse (wheel + throttle) · engine housing with exhaust · workbench (port side) ·
///   stern: weapon platform with the turret. Railings all round, with boarding gaps midships on both sides.
/// The walkable parts are an AnimatableBody3D (<see cref="Deck"/>) that moves with the hull; the player becomes a
/// child of the boat while standing on it (as in River), so walking on a moving boat just works.
/// </summary>
public partial class Boat : RigidBody3D
{
    public const float Length = 14f, Beam = 5.2f, DeckTop = 0.6f, HullBottom = -0.9f;
    public const float BaseMass = 34000f;

    // Where the player stands for each station (local).
    // Deck plan (z): bow tip -7 · foredeck -7..-3.3 · wheelhouse -3.3..-0.5 · boarding gap -0.7..0.7 ·
    // engine 0.4..2.2 · workbench 2.6..3.2 · gun platform 4.3..6.5 · stern rail 6.9. Walkways ≥ 1.1 m both sides.
    public const float CabinHalfWidth = 1.2f, CabinFront = -3.3f, CabinBack = -0.5f, RailX = 2.45f;
    public static readonly Vector3 WheelStand = new(0f, DeckTop, -1.95f);
    public static readonly Vector3 GunStand = new(0f, DeckTop, 6.15f);
    public static readonly Vector3 BenchStand = new(0f, DeckTop, 3.7f);
    public static readonly Vector3 TurretMount = new(0f, DeckTop + 0.9f, 5.3f);
    public static readonly Vector3 BenchAt = new(0f, DeckTop, 2.9f);

    public AnimatableBody3D Deck;
    public Turret Turret;
    public int Throttle { get; private set; }          // -2 .. 5 (0 = neutral)
    public float Steer;                                // -1 .. 1 (set while someone is at the wheel)
    public bool LightsOn { get; private set; } = true;
    public bool SearchlightOn { get; private set; }
    public float Speed => LinearVelocity.Length();
    public float ForwardSpeed => LinearVelocity.Dot(-GlobalBasis.Z);
    public bool Moored { get; private set; }
    public event Action<float> Hit;                    // damage taken (for camera shake, audio)

    readonly List<Vector3> _points = new();
    Node3D _wheel, _throttleLever, _visualUpgrades;
    SpotLight3D _headL, _headR, _search;
    readonly List<Light3D> _navLights = new();
    AudioStreamPlayer3D _engine, _wash, _horn, _hullHit;
    float _wakeTimer, _steerSmooth, _rudderVis, _hornCool;
    GameProgress _p;
    GameData _d;

    public void Setup(GameProgress progress, GameData data)
    {
        _p = progress; _d = data;
        Mass = BaseMass;
        CenterOfMassMode = CenterOfMassModeEnum.Custom;
        CenterOfMass = new Vector3(0, -0.55f, 0.4f);
        LinearDampMode = DampMode.Replace; AngularDampMode = DampMode.Replace;
        LinearDamp = 0f; AngularDamp = 0f;
        CollisionLayer = 2; CollisionMask = 1;
        ContinuousCd = true; CanSleep = false;
        PhysicsMaterialOverride = new PhysicsMaterial { Friction = 0.3f, Bounce = 0.05f };
        AddToGroup("boat");

        AddChild(new CollisionShape3D { Shape = new BoxShape3D { Size = new Vector3(Beam, DeckTop - HullBottom, Length) }, Position = new Vector3(0, (DeckTop + HullBottom) * 0.5f, 0) });
        for (int a = 0; a < 6; a++)
            for (int c = 0; c < 3; c++)
                _points.Add(new Vector3((c - 1) * Beam * 0.38f, HullBottom + 0.1f, (a + 0.5f) / 6f * Length - Length * 0.5f));

        Deck = new AnimatableBody3D { Name = "Deck", CollisionLayer = 4, CollisionMask = 0, SyncToPhysics = false };
        AddChild(Deck);
        BuildModel();
        Turret = new Turret { Name = "Turret", Position = TurretMount };
        Deck.AddChild(Turret);
        Turret.Setup(this, progress, data);
        BuildAudio();
        RefreshUpgrades();
    }

    // ------------------------------------------------------------------ model

    void BuildModel()
    {
        var kit = new Kit(Deck, Deck);
        var hullPaint = new Color(0.2f, 0.27f, 0.25f);
        var hullMat = Mats.Rust(hullPaint, 0.75f);
        var deckMat = Mats.Get(Mats.Planks, new Color(0.33f, 0.25f, 0.17f), null, 0.75f, 0.16f);
        var cabinMat = Mats.Rust(new Color(0.55f, 0.52f, 0.42f), 0.7f);
        var trim = Mats.Rust(new Color(0.42f, 0.12f, 0.08f), 0.8f);

        // Hull: a tapered, pointed shape (visual); walkable plank boxes (collision) covering the deck outline.
        Deck.AddChild(new MeshInstance3D { Mesh = HullMesh(), MaterialOverride = hullMat });
        kit.Box(new Vector3(0, DeckTop - 0.05f, 1.875f), new Vector3(Beam - 0.2f, 0.1f, 10.15f), deckMat);
        kit.Box(new Vector3(0, DeckTop - 0.05f, -4.25f), new Vector3(2.9f, 0.1f, 2.1f), deckMat);
        kit.Box(new Vector3(0, DeckTop - 0.05f, -5.9f), new Vector3(1.3f, 0.1f, 1.4f), deckMat);
        // Railings (collision as low walls), with boarding gaps midships on both sides.
        float rh = 1.0f, rx = RailX;
        void Rail(Vector3 a, Vector3 b)
        {
            var mid = (a + b) * 0.5f; float len = a.DistanceTo(b);
            float yaw = Mathf.RadToDeg(Mathf.Atan2(b.X - a.X, b.Z - a.Z));
            kit.Box(mid + new Vector3(0, rh * 0.5f, 0), new Vector3(0.08f, rh, len), trim, true, new Vector3(0, yaw, 0));
        }
        foreach (float sx in new[] { -1f, 1f })
        {
            Rail(new Vector3(sx * rx, DeckTop, -3.2f), new Vector3(sx * rx, DeckTop, -0.7f));
            Rail(new Vector3(sx * rx, DeckTop, 0.7f), new Vector3(sx * rx, DeckTop, 6.9f));
            Rail(new Vector3(sx * rx, DeckTop, -3.2f), new Vector3(0, DeckTop, -6.9f));
        }
        Rail(new Vector3(-rx, DeckTop, 6.9f), new Vector3(rx, DeckTop, 6.9f));
        // Tyres hung on the sides (fenders): the boat's been bumping docks for decades.
        var rubber = Mats.Get(Mats.Plain, new Color(0.05f, 0.05f, 0.05f), null, 0.2f);
        foreach (float z in new[] { -2.0f, 1.5f, 4.5f })
            foreach (float sx in new[] { -1f, 1f })
                kit.Cyl(new Vector3(sx * (Beam * 0.5f + 0.12f), DeckTop - 0.45f, z), 0.38f, 0.22f, rubber, false, new Vector3(0, 0, 90), 0.38f, 14);

        // Wheelhouse: windows all round, door at the back.
        float wx = CabinHalfWidth, z0 = CabinFront, z1 = CabinBack, wh = 2.3f, y0 = DeckTop;
        kit.Box(new Vector3(0, y0 + 0.5f, z0), new Vector3(wx * 2, 1.0f, 0.1f), cabinMat);
        kit.Box(new Vector3(0, y0 + wh - 0.2f, z0), new Vector3(wx * 2, 0.4f, 0.1f), cabinMat);
        foreach (float x in new[] { -wx + 0.06f, 0f, wx - 0.06f })
            kit.Box(new Vector3(x, y0 + 1.5f, z0), new Vector3(0.1f, 1.0f, 0.1f), cabinMat);
        foreach (float sx in new[] { -1f, 1f })
        {
            kit.Box(new Vector3(sx * wx, y0 + 0.5f, (z0 + z1) * 0.5f), new Vector3(0.1f, 1.0f, z1 - z0), cabinMat);
            kit.Box(new Vector3(sx * wx, y0 + wh - 0.2f, (z0 + z1) * 0.5f), new Vector3(0.1f, 0.4f, z1 - z0), cabinMat);
            kit.Box(new Vector3(sx * wx, y0 + 1.5f, (z0 + z1) * 0.5f), new Vector3(0.1f, 1.0f, 0.1f), cabinMat);
            kit.Box(new Vector3(sx * (wx + 0.5f) * 0.5f, y0 + wh * 0.5f, z1), new Vector3(wx - 0.5f, wh, 0.1f), cabinMat);   // back wall beside the door
        }
        kit.Box(new Vector3(0, y0 + wh - 0.2f, z1), new Vector3(1.0f, 0.4f, 0.1f), cabinMat);
        kit.Box(new Vector3(0, y0 + wh + 0.06f, (z0 + z1) * 0.5f), new Vector3(wx * 2 + 0.3f, 0.12f, z1 - z0 + 0.4f), Mats.TinRoof());
        var front = Mats.GlassPane(new Vector2(wx * 2 - 0.1f, 1.0f), false, 0f, null, 0.0f, 0.18f);
        kit.Pane(new Vector3(0, y0 + 1.5f, z0 - 0.07f), new Vector2(wx * 2 - 0.1f, 1.0f), 180f, front);
        var side = Mats.GlassPane(new Vector2(z1 - z0 - 0.1f, 1.0f), false, 0f, null, 0.0f, 0.3f);
        kit.Pane(new Vector3(-wx - 0.07f, y0 + 1.5f, (z0 + z1) * 0.5f), new Vector2(z1 - z0 - 0.1f, 1.0f), -90f, side);
        kit.Pane(new Vector3(wx + 0.07f, y0 + 1.5f, (z0 + z1) * 0.5f), new Vector2(z1 - z0 - 0.1f, 1.0f), 90f, side);
        // Dashboard, wheel, throttle lever.
        kit.Box(new Vector3(0, y0 + 0.55f, z0 + 0.35f), new Vector3(wx * 2 - 0.2f, 1.1f, 0.6f), Mats.DarkWood(0.7f));
        // The wheel spins about its own axle: a tilted mount, and the wheel turning about the mount's local Y.
        var wheelMount = new Node3D { Position = new Vector3(0, y0 + 1.1f, z0 + 0.72f), RotationDegrees = new Vector3(-72, 0, 0), Scale = Vector3.One * 0.72f };
        Deck.AddChild(wheelMount);
        _wheel = new Node3D();
        wheelMount.AddChild(_wheel);
        wheelMount.AddChild(new MeshInstance3D { Mesh = new CylinderMesh { TopRadius = 0.05f, BottomRadius = 0.05f, Height = 0.5f }, MaterialOverride = Mats.Rust(new Color(0.2f, 0.2f, 0.2f), 0.4f), Position = new Vector3(0, 0.25f, 0) });
        var wood = Mats.Get(Mats.Plain, new Color(0.35f, 0.2f, 0.1f), null, 0.4f);
        _wheel.AddChild(new MeshInstance3D { Mesh = new TorusMesh { InnerRadius = 0.3f, OuterRadius = 0.36f, Rings = 24, RingSegments = 8 }, MaterialOverride = wood });
        for (int i = 0; i < 4; i++)
            _wheel.AddChild(new MeshInstance3D { Mesh = new BoxMesh { Size = new Vector3(0.7f, 0.03f, 0.03f) }, MaterialOverride = wood, RotationDegrees = new Vector3(0, i * 45f, 0) });
        for (int i = 0; i < 8; i++)
        {
            float a = i * Mathf.Tau / 8f;
            _wheel.AddChild(new MeshInstance3D { Mesh = new CylinderMesh { TopRadius = 0.025f, BottomRadius = 0.03f, Height = 0.14f }, MaterialOverride = wood, Position = new Vector3(Mathf.Cos(a) * 0.43f, 0, Mathf.Sin(a) * 0.43f), Rotation = new Vector3(0, -a, Mathf.Pi * 0.5f) });
        }
        _throttleLever = new Node3D { Position = new Vector3(0.65f, y0 + 1.12f, z0 + 0.55f) };
        Deck.AddChild(_throttleLever);
        _throttleLever.AddChild(new MeshInstance3D { Mesh = new CylinderMesh { TopRadius = 0.02f, BottomRadius = 0.02f, Height = 0.35f }, MaterialOverride = Mats.Rust(new Color(0.2f, 0.2f, 0.2f), 0.3f), Position = new Vector3(0, 0.17f, 0) });
        _throttleLever.AddChild(new MeshInstance3D { Mesh = new SphereMesh { Radius = 0.05f, Height = 0.1f }, MaterialOverride = Mats.Get(Mats.Plain, new Color(0.6f, 0.08f, 0.05f)), Position = new Vector3(0, 0.36f, 0) });
        kit.Lamp(new Vector3(0, y0 + wh - 0.25f, (z0 + z1) * 0.5f), new Color(1f, 0.68f, 0.35f), 0.9f, 5f, true);

        // Engine housing and exhaust (midships, narrow: walkways either side).
        kit.Box(new Vector3(0, y0 + 0.5f, 1.3f), new Vector3(1.6f, 1.0f, 1.8f), Mats.Rust(new Color(0.25f, 0.25f, 0.22f), 0.85f));
        kit.Cyl(new Vector3(0.5f, y0 + 1.9f, 0.8f), 0.16f, 1.9f, Mats.Rust(new Color(0.12f, 0.12f, 0.12f), 0.9f), false);
        // Workbench aft of the engine, across the boat, facing the stern.
        var b0 = BenchAt;
        kit.Box(b0 + new Vector3(0, 0.45f, 0), new Vector3(1.6f, 0.9f, 0.6f), Mats.DarkWood(0.8f));
        kit.Box(b0 + new Vector3(0, 0.93f, 0.05f), new Vector3(1.7f, 0.06f, 0.75f), Mats.Wood(0.8f));
        kit.Box(b0 + new Vector3(-0.5f, 1.03f, 0.2f), new Vector3(0.18f, 0.14f, 0.12f), Mats.Rust(new Color(0.15f, 0.25f, 0.35f), 0.5f), false);
        // Storage in the stern corners, out of the way.
        kit.Box(new Vector3(1.95f, y0 + 0.35f, 6.35f), new Vector3(0.7f, 0.7f, 0.7f), Mats.Wood(0.8f));
        kit.Cyl(new Vector3(-1.95f, y0 + 0.45f, 6.35f), 0.3f, 0.9f, Mats.Rust(new Color(0.45f, 0.18f, 0.1f), 0.8f));
        // Weapon platform: a steel plate and a pedestal.
        kit.Box(new Vector3(0, y0 + 0.015f, 5.4f), new Vector3(2.4f, 0.03f, 2.2f), Mats.Rust(new Color(0.3f, 0.3f, 0.28f), 0.7f), false);   // flush: nothing to trip on
        kit.Cyl(new Vector3(0, y0 + 0.5f, TurretMount.Z), 0.22f, 0.8f, Mats.Rust(new Color(0.2f, 0.22f, 0.2f), 0.6f));

        // Lights.
        _headL = Headlight(new Vector3(-0.45f, DeckTop + 0.55f, -6.3f));
        _headR = Headlight(new Vector3(0.45f, DeckTop + 0.55f, -6.3f));
        _search = new SpotLight3D
        {
            Position = new Vector3(0, y0 + wh + 0.45f, z0 + 0.8f), LightColor = new Color(1f, 0.96f, 0.85f), LightEnergy = 12f, SpotRange = 160f, SpotAngle = 9f,
            ShadowEnabled = true, LightVolumetricFogEnergy = 4f, Visible = false,
        };
        Deck.AddChild(_search);
        kit.Cyl(new Vector3(0, y0 + wh + 0.3f, z0 + 0.8f), 0.22f, 0.35f, Mats.Rust(new Color(0.2f, 0.2f, 0.2f), 0.6f), false, new Vector3(90, 0, 0));
        _navLights.Add(kit.Lamp(new Vector3(-wx - 0.05f, y0 + wh - 0.3f, z0 + 0.4f), new Color(1f, 0.1f, 0.05f), 0.6f, 3.5f, false));
        _navLights.Add(kit.Lamp(new Vector3(wx + 0.05f, y0 + wh - 0.3f, z0 + 0.4f), new Color(0.1f, 1f, 0.2f), 0.6f, 3.5f, false));
        _navLights.Add(kit.Lamp(new Vector3(0, y0 + 1.3f, 6.95f), new Color(1f, 0.95f, 0.85f), 0.8f, 6f, false));

        _visualUpgrades = new Node3D { Name = "Upgrades" };
        Deck.AddChild(_visualUpgrades);
    }

    SpotLight3D Headlight(Vector3 pos)
    {
        var l = new SpotLight3D { Position = pos, LightColor = new Color(1f, 0.85f, 0.6f), LightEnergy = 5f, SpotRange = 70f, SpotAngle = 26f, ShadowEnabled = true, LightVolumetricFogEnergy = 3f, RotationDegrees = new Vector3(-4, 0, 0) };
        Deck.AddChild(l);
        Deck.AddChild(new MeshInstance3D { Mesh = new CylinderMesh { TopRadius = 0.14f, BottomRadius = 0.17f, Height = 0.22f }, MaterialOverride = Mats.Rust(new Color(0.15f, 0.15f, 0.15f)), Position = pos + new Vector3(0, 0, 0.08f), RotationDegrees = new Vector3(90, 0, 0) });
        Deck.AddChild(new MeshInstance3D { Mesh = new CylinderMesh { TopRadius = 0.13f, BottomRadius = 0.13f, Height = 0.02f }, MaterialOverride = Mats.Glow(new Color(1f, 0.85f, 0.6f), 3f), Position = pos + new Vector3(0, 0, -0.04f), RotationDegrees = new Vector3(90, 0, 0) });
        return l;
    }

    /// <summary>The hull: deck outline with a pointed bow, tapering to a narrower flat bottom.</summary>
    static ArrayMesh HullMesh()
    {
        // Half-width at stations along z (bow at -L/2).
        float[] zs = { -7f, -5.6f, -3.2f, 2.5f, 6.3f, 7f };
        float[] hw = { 0.05f, 1.45f, 2.6f, 2.6f, 2.5f, 2.25f };
        var st = new SurfaceTool();
        st.Begin(Mesh.PrimitiveType.Triangles);
        Vector3 Top(int i, float s) => new(s * hw[i], DeckTop, zs[i]);
        Vector3 Bot(int i, float s) => new(s * hw[i] * 0.72f, HullBottom, zs[i] * 0.94f + (i == 0 ? 0.7f : 0f));
        void Quad(Vector3 a, Vector3 b, Vector3 c, Vector3 d)
        {
            var n = (b - a).Cross(c - a).Normalized();
            st.SetNormal(n); st.AddVertex(a); st.AddVertex(b); st.AddVertex(c);
            st.SetNormal(n); st.AddVertex(a); st.AddVertex(c); st.AddVertex(d);
        }
        for (int i = 0; i < zs.Length - 1; i++)
        {
            Quad(Top(i, 1), Bot(i, 1), Bot(i + 1, 1), Top(i + 1, 1));
            Quad(Top(i, -1), Top(i + 1, -1), Bot(i + 1, -1), Bot(i, -1));
            Quad(Bot(i, -1), Bot(i + 1, -1), Bot(i + 1, 1), Bot(i, 1));
        }
        int last = zs.Length - 1;
        Quad(Top(last, -1), Top(last, 1), Bot(last, 1), Bot(last, -1));   // transom
        // Deck surface (visual only; collision is the plank boxes).
        // Just under the plank boxes' tops, or the two surfaces fight over the same pixels (flicker).
        var sink = new Vector3(0, -0.04f, 0);
        for (int i = 0; i < zs.Length - 1; i++)
            Quad(Top(i, -1) + sink, Top(i, 1) + sink, Top(i + 1, 1) + sink, Top(i + 1, -1) + sink);
        return st.Commit();
    }

    // ------------------------------------------------------------------ upgrades (visible)

    public void RefreshUpgrades()
    {
        foreach (var c in _visualUpgrades.GetChildren()) c.QueueFree();
        var kit = new Kit(_visualUpgrades, Deck);
        int armor = _p.Upgrades["armor"], speed = _p.Upgrades["speed"], weap = _p.Upgrades["weapons"];
        var plate = Mats.Rust(new Color(0.3f, 0.3f, 0.29f), 0.55f);
        // Armour plates bolted along the sides, more per level; window bars at 4; a ram at the bow at 7; cage at 9.
        for (int i = 0; i < armor; i++)
        {
            float z = -2.6f + (i % 5) * 1.9f; float side = i < 5 ? -1f : 1f;
            if (armor >= 5 && i < 5) { kit.Box(new Vector3(-Beam * 0.5f - 0.05f, DeckTop - 0.25f, z), new Vector3(0.06f, 0.75f, 1.7f), plate, false); kit.Box(new Vector3(Beam * 0.5f + 0.05f, DeckTop - 0.25f, z), new Vector3(0.06f, 0.75f, 1.7f), plate, false); }
            else kit.Box(new Vector3(side * (Beam * 0.5f + 0.05f), DeckTop - 0.25f, z), new Vector3(0.06f, 0.75f, 1.7f), plate, false);
        }
        if (armor >= 4)
            for (int b = 0; b < 6; b++)
                kit.Box(new Vector3(-1.05f + b * 0.42f, DeckTop + 1.5f, CabinFront - 0.09f), new Vector3(0.04f, 1.0f, 0.04f), plate, false);
        if (armor >= 7)
        {
            kit.Box(new Vector3(-0.5f, DeckTop - 0.3f, -6.3f), new Vector3(0.1f, 1.0f, 1.4f), plate, false, new Vector3(0, -38, 0));
            kit.Box(new Vector3(0.5f, DeckTop - 0.3f, -6.3f), new Vector3(0.1f, 1.0f, 1.4f), plate, false, new Vector3(0, 38, 0));
        }
        if (armor >= 9) kit.Box(new Vector3(0, DeckTop + 2.6f, (CabinFront + CabinBack) * 0.5f), new Vector3(2.7f, 0.08f, 3.2f), plate, false);
        // Engine: a second exhaust at 3, bigger stacks at 6, a supercharger box at 8.
        var soot = Mats.Rust(new Color(0.1f, 0.1f, 0.1f), 0.9f);
        if (speed >= 3) kit.Cyl(new Vector3(-0.5f, DeckTop + 1.9f, 0.8f), speed >= 6 ? 0.22f : 0.15f, 1.9f + speed * 0.08f, soot, false);
        if (speed >= 6) kit.Cyl(new Vector3(0.5f, DeckTop + 2.0f, 0.8f), 0.22f, 2.1f, soot, false);
        if (speed >= 8) kit.Box(new Vector3(0, DeckTop + 1.25f, 1.6f), new Vector3(1.0f, 0.5f, 0.9f), Mats.Rust(new Color(0.5f, 0.1f, 0.05f), 0.4f), false);
        // Weapons: a gun shield at 2, wider at 5; ammo boxes.
        if (weap >= 2) kit.Box(new Vector3(0, DeckTop + 1.0f, 4.4f), new Vector3(weap >= 5 ? 2.2f : 1.4f, 0.9f, 0.06f), plate, true);
        for (int i = 0; i < Math.Min(weap, 4); i++) kit.Box(new Vector3(-1.95f, DeckTop + 0.2f, 4.6f + i * 0.45f), new Vector3(0.35f, 0.4f, 0.4f), Mats.Rust(new Color(0.25f, 0.3f, 0.15f), 0.4f), false);
        // Extra lights from the searchlight blueprint.
        Turret?.RefreshWeapon();
        LocalizeMaterials(Deck);
    }

    // ------------------------------------------------------------------ materials that ride along

    readonly Dictionary<ShaderMaterial, ShaderMaterial> _local = new();

    /// <summary>
    /// The shared weathered-surface materials draw patterns in world space; on a moving boat that makes the rust and
    /// planks slide. Every boat part gets a copy drawn in the boat's frame instead (Shaders/Surface.gdshader, space = 1).
    /// </summary>
    public void LocalizeMaterials(Node root)
    {
        foreach (var n in root.FindChildren("*", "MeshInstance3D", true, false))
        {
            var mi = (MeshInstance3D)n;
            if (mi.MaterialOverride is not ShaderMaterial sm || (int)sm.GetShaderParameter("space") == 1) continue;
            if (!sm.Shader.ResourcePath.EndsWith("Surface.gdshader")) continue;
            if (!_local.TryGetValue(sm, out var copy))
            {
                copy = (ShaderMaterial)sm.Duplicate();
                copy.SetShaderParameter("space", 1);
                _local[sm] = copy;
                Mats.All.Add(copy);
            }
            mi.MaterialOverride = copy;
        }
    }

    // ------------------------------------------------------------------ audio

    void BuildAudio()
    {
        _engine = Sfx.Player3D("boat_engine", loop: true, db: -4f, unitSize: 8f);
        _engine.Position = new Vector3(0, 1f, 0.5f);
        AddChild(_engine); _engine.Play();
        _wash = Sfx.Player3D("wake_splash", loop: true, db: -12f, unitSize: 6f);
        AddChild(_wash); _wash.Play();
        _horn = Sfx.Player3D("boat_horn", db: 2f, unitSize: 30f);
        AddChild(_horn);
        _hullHit = Sfx.Player3D("hull_hit", db: 0f, unitSize: 12f);
        AddChild(_hullHit);
    }

    // ------------------------------------------------------------------ controls

    public void ThrottleUp() { Throttle = Math.Min(5, Throttle + 1); Sfx.Play2D("ui_click", -10f); }
    public void ThrottleDown() { Throttle = Math.Max(-2, Throttle - 1); Sfx.Play2D("ui_click", -10f); }
    public void Neutral() => Throttle = 0;

    public void Horn()
    {
        if (_hornCool > 0f) return;
        _hornCool = 2.5f;
        _horn.Play();
        // The creature hears it. Of course it does.
        Creature.Director.Instance?.Noise(GlobalPosition, 900f);
    }

    public void ToggleLights()
    {
        if (_p.Has("searchlight")) { SearchlightOn = !SearchlightOn; }
        else LightsOn = !LightsOn;
        Sfx.Play2D("ui_click", -6f);
    }

    public void TakeDamage(float amount)
    {
        float reduction = 1f - 0.07f * _p.Upgrades["armor"];
        float dmg = amount * reduction;
        _p.BoatHull = MathF.Max(0f, _p.BoatHull - dmg);
        _hullHit.PitchScale = (float)GD.RandRange(0.8, 1.1);
        _hullHit.Play();
        Hit?.Invoke(dmg);
    }

    // ------------------------------------------------------------------ simulation

    public override void _PhysicsProcess(double delta)
    {
        float dt = (float)delta;
        var xf = GlobalTransform;
        var com = xf * CenterOfMass;
        var v = LinearVelocity; var w = AngularVelocity;
        float t = World.Water.Instance?.Time ?? 0f;

        // Buoyancy per hull point.
        float area = Length * Beam / _points.Count;
        float submerged = 0f;
        foreach (var lp in _points)
        {
            var p = xf * lp;
            float eta = Waves.WaterLevel + Waves.Height(p.X, p.Z, t);
            float depth = Math.Clamp(eta - p.Y, 0f, DeckTop - HullBottom);
            if (depth <= 0f) continue;
            submerged += 1f;
            var pv = v + w.Cross(p - com);
            var f = new Vector3(0, 1000f * 9.81f * area * depth * 0.92f, 0);
            f.Y -= 2400f * area * pv.Y;                // heave damping
            ApplyForce(f, p - GlobalPosition);
        }
        float wet = submerged / _points.Count;

        // Water drag in the boat's frame: little along the keel, a lot sideways (so it carves turns).
        var fwd = -xf.Basis.Z; var right = xf.Basis.X;
        float vf = v.Dot(fwd), vr = v.Dot(right);
        var drag = -fwd * vf * MathF.Abs(vf) * 420f - fwd * vf * 900f - right * vr * MathF.Abs(vr) * 3200f - right * vr * 5000f;
        ApplyCentralForce(drag * wet);
        // Rotational damping.
        float yawRate = w.Dot(xf.Basis.Y);
        ApplyTorque(-xf.Basis.Y * yawRate * 95000f * wet);
        ApplyTorque(-(w - xf.Basis.Y * yawRate) * 60000f);

        // Propeller and rudder (only bite when the stern is in the water).
        float speedLvl = _p.Upgrades["speed"];
        float maxThrust = 80000f * (1f + 0.15f * speedLvl);
        float topBoost = 1f + 0.12f * speedLvl;
        float throttle = Throttle >= 0 ? Throttle / 5f : Throttle / 2f * 0.5f;
        var stern = xf * new Vector3(0, HullBottom + 0.2f, Length * 0.5f - 0.3f);
        float thrust = throttle * maxThrust * topBoost * wet;
        ApplyForce(fwd * thrust, stern - GlobalPosition);
        _steerSmooth = Mathf.MoveToward(_steerSmooth, Steer, dt * 2.5f);
        // Rudder: works with water flowing past it (speed) plus a little prop wash so you can turn from a crawl.
        float rudder = _steerSmooth * (MathF.Abs(vf) * 2600f + MathF.Abs(throttle) * 11000f) * wet * MathF.Sign(vf + throttle * 0.5f + 0.001f);
        ApplyForce(-right * rudder, stern - GlobalPosition);
        // Lean into turns (arcade feel): a little roll torque.
        ApplyTorque(fwd * yawRate * vf * 1800f);

        // Mooring: at neutral, slow and near a dock, the boat holds still (a rope we don't bother drawing).
        Moored = false;
        if (Throttle == 0 && v.Length() < 2.5f && NearDock())
        {
            Moored = true;
            ApplyCentralForce(-new Vector3(v.X, 0, v.Z) * Mass * 1.2f);
            ApplyTorque(-xf.Basis.Y * yawRate * Mass * 2f);
        }
    }

    bool NearDock()
    {
        foreach (var p in Main.Instance.World.Pois)
            if (new Vector2(p.DockX - GlobalPosition.X, p.DockZ - GlobalPosition.Z).Length() < 30f) return true;
        return false;
    }

    public override void _Process(double delta)
    {
        float dt = (float)delta;
        _hornCool -= dt;
        var inv = new Projection(GlobalTransform.AffineInverse());
        foreach (var m in _local.Values) m.SetShaderParameter("frame_inv", inv);
        // Wheel and lever follow the controls.
        _rudderVis = Mathf.Lerp(_rudderVis, Steer, 1f - MathF.Exp(-dt * 6f));
        if (_wheel != null) _wheel.Rotation = new Vector3(0, -_rudderVis * 2.2f, 0);
        if (_throttleLever != null) _throttleLever.RotationDegrees = new Vector3(-Throttle * 12f, 0, 0);
        // Engine sound: idle chug rising with throttle and speed.
        float load = MathF.Abs(Throttle) / 5f;
        _engine.PitchScale = 0.75f + load * 0.75f + Speed * 0.02f;
        _engine.VolumeDb = -8f + load * 7f;
        _wash.VolumeDb = Mathf.LinearToDb(Mathf.Clamp(Speed / 9f, 0.01f, 1f)) - 4f;
        // Lights.
        bool night = Main.Instance.Env.IsNight || Main.Instance.Env.Hour > 18.5f || Main.Instance.Env.Hour < 7f;
        _headL.Visible = _headR.Visible = LightsOn;
        _search.Visible = SearchlightOn;
        foreach (var l in _navLights) l.Visible = LightsOn;
        // Wakes: rings from the bow and the prop wash.
        _wakeTimer -= dt;
        if (_wakeTimer <= 0f && Speed > 0.8f)
        {
            _wakeTimer = 0.18f;
            float s = Math.Clamp(Speed / 8f, 0.1f, 1f);
            World.Water.Instance?.Disturb(ToGlobal(new Vector3(0, 0, Length * 0.5f + 0.5f)), 0.25f + 0.45f * s, 7f);
            World.Water.Instance?.Disturb(ToGlobal(new Vector3(0, 0, -Length * 0.5f + 0.8f)), 0.15f + 0.3f * s, 5f);
        }
        if (MathF.Abs(Throttle) > 0 && Speed < 0.8f) { _wakeTimer -= dt; if (_wakeTimer < -0.4f) { _wakeTimer = 0f; World.Water.Instance?.Disturb(ToGlobal(new Vector3(0, 0, Length * 0.5f)), 0.3f, 4f); } }
    }

    // Sinking/respawn is handled by Game (GameFlow).
    public void Teleport(Vector3 pos, float yaw)
    {
        LinearVelocity = Vector3.Zero; AngularVelocity = Vector3.Zero;
        GlobalTransform = new Transform3D(new Basis(Vector3.Up, yaw), pos);
        Throttle = 0;
    }
}
