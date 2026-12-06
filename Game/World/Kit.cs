using System.Collections.Generic;
using Godot;

namespace Blackwater.World;

/// <summary>Shared materials (Shaders/Surface.gdshader kinds), cached by their settings.</summary>
public static class Mats
{
    public const int Planks = 0, Steel = 1, Tin = 2, Concrete = 3, Brick = 4, Plain = 5;
    static readonly Dictionary<string, ShaderMaterial> Cache = new();
    static Shader _shader;
    public static readonly List<ShaderMaterial> All = new();

    public static ShaderMaterial Get(int kind, Color color, Color? color2 = null, float wear = 0.5f, float plank = 0.22f)
    {
        var c2 = color2 ?? new Color(0.32f, 0.14f, 0.06f);
        string key = $"{kind}|{color.ToHtml()}|{c2.ToHtml()}|{wear:F2}|{plank:F2}";
        if (Cache.TryGetValue(key, out var m)) return m;
        _shader ??= GD.Load<Shader>("res://Game/Shaders/Surface.gdshader");
        m = new ShaderMaterial { Shader = _shader };
        m.SetShaderParameter("kind", kind);
        m.SetShaderParameter("color", color);
        m.SetShaderParameter("color2", c2);
        m.SetShaderParameter("wear", wear);
        m.SetShaderParameter("plank_width", plank);
        Cache[key] = m; All.Add(m);
        return m;
    }

    public static ShaderMaterial Wood(float wear = 0.6f) => Get(Planks, new Color(0.36f, 0.27f, 0.18f), null, wear);
    public static ShaderMaterial DarkWood(float wear = 0.6f) => Get(Planks, new Color(0.22f, 0.16f, 0.11f), null, wear);
    public static ShaderMaterial Rust(Color paint, float wear = 0.6f) => Get(Steel, paint, new Color(0.3f, 0.12f, 0.05f), wear);
    public static ShaderMaterial TinRoof(float wear = 0.7f) => Get(Tin, new Color(0.42f, 0.42f, 0.4f), new Color(0.32f, 0.14f, 0.06f), wear);

    public static StandardMaterial3D Glow(Color c, float energy = 2f) => new() { AlbedoColor = c, EmissionEnabled = true, Emission = c, EmissionEnergyMultiplier = energy, ShadingMode = BaseMaterial3D.ShadingModeEnum.Unshaded };
    public static StandardMaterial3D Glass() => new() { AlbedoColor = new Color(0.25f, 0.3f, 0.3f, 0.25f), Transparency = BaseMaterial3D.TransparencyEnum.Alpha, Roughness = 0.08f, Metallic = 0.2f };

    public static void SetRain(float rain) { foreach (var m in All) m.SetShaderParameter("rain", rain); }
}

/// <summary>
/// A tiny construction kit for building things out of boxes and cylinders in code: each piece gets a mesh and,
/// optionally, a collision shape on the kit's body. Positions are local to <see cref="Root"/>.
/// </summary>
public sealed class Kit
{
    public readonly Node3D Root;
    public readonly CollisionObject3D Body;

    public Kit(Node3D root, CollisionObject3D body) { Root = root; Body = body; }

    /// <summary>A static kit: a StaticBody3D (layer 1) under <paramref name="parent"/> at <paramref name="at"/>.</summary>
    public static Kit Static(Node parent, Vector3 at, float yaw = 0f, string name = "Built")
    {
        var body = new StaticBody3D { Name = name, CollisionLayer = 1, CollisionMask = 0, Position = at, Rotation = new Vector3(0, yaw, 0) };
        parent.AddChild(body);
        return new Kit(body, body);
    }

    public MeshInstance3D Box(Vector3 pos, Vector3 size, Material mat, bool collide = true, Vector3? rotDeg = null, Node3D parent = null)
    {
        var mi = new MeshInstance3D { Mesh = new BoxMesh { Size = size }, MaterialOverride = mat, Position = pos };
        if (rotDeg != null) mi.RotationDegrees = rotDeg.Value;
        (parent ?? Root).AddChild(mi);
        if (collide && Body != null)
        {
            var cs = new CollisionShape3D { Shape = new BoxShape3D { Size = size } };
            Body.AddChild(cs);
            cs.Transform = RelativeTo(mi);
        }
        return mi;
    }

    public MeshInstance3D Cyl(Vector3 pos, float radius, float height, Material mat, bool collide = true, Vector3? rotDeg = null, float topRadius = -1f, int sides = 12, Node3D parent = null)
    {
        var mi = new MeshInstance3D
        {
            Mesh = new CylinderMesh { BottomRadius = radius, TopRadius = topRadius < 0 ? radius : topRadius, Height = height, RadialSegments = sides, Rings = 1 },
            MaterialOverride = mat, Position = pos,
        };
        if (rotDeg != null) mi.RotationDegrees = rotDeg.Value;
        (parent ?? Root).AddChild(mi);
        if (collide && Body != null)
        {
            var cs = new CollisionShape3D { Shape = new CylinderShape3D { Radius = radius, Height = height } };
            Body.AddChild(cs);
            cs.Transform = RelativeTo(mi);
        }
        return mi;
    }

    /// <summary>The transform of a node under Root (possibly nested) relative to Body.</summary>
    Transform3D RelativeTo(Node3D n)
    {
        var t = n.Transform;
        var p = n.GetParent() as Node3D;
        while (p != null && p != Body) { t = p.Transform * t; p = p.GetParent() as Node3D; }
        return t;
    }

    public OmniLight3D Lamp(Vector3 pos, Color c, float energy = 1.5f, float range = 9f, bool shadows = true, bool bulb = true)
    {
        var l = new OmniLight3D { Position = pos, LightColor = c, LightEnergy = energy, OmniRange = range, ShadowEnabled = shadows, LightVolumetricFogEnergy = 2.5f, OmniAttenuation = 1.4f };
        Root.AddChild(l);
        if (bulb) Root.AddChild(new MeshInstance3D { Mesh = new SphereMesh { Radius = 0.07f, Height = 0.14f }, MaterialOverride = Mats.Glow(c, 4f), Position = pos, CastShadow = GeometryInstance3D.ShadowCastingSetting.Off });
        return l;
    }
}
