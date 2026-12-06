using System.Collections.Generic;
using Blackwater.Core;
using Godot;

namespace Blackwater.World;

/// <summary>
/// The swamp's water surface: one big sheet at y = 0 that follows the camera (snapped so the ripples stay put),
/// drawn with Shaders/Swamp.gdshader. Anything can disturb it: <see cref="Disturb"/> adds a ring ripple
/// (boat wakes, the creature surfacing, bullets, splashes). The shader draws the 64 freshest/strongest.
/// </summary>
public partial class Water : Node3D
{
    public static Water Instance { get; private set; }
    public ShaderMaterial Material;
    MeshInstance3D _sheet;
    float _time;

    struct Ripple { public Vector2 P; public float Age, Strength, Life; }
    readonly List<Ripple> _ripples = new();
    readonly Vector4[] _upload = new Vector4[64];

    public float Time => _time;
    public static float HeightAt(float x, float z) => Waves.WaterLevel + Waves.Height(x, z, Instance?._time ?? 0f);

    public override void _Ready()
    {
        Instance = this;
        Material = new ShaderMaterial { Shader = GD.Load<Shader>("res://Game/Shaders/Swamp.gdshader") };
        Material.SetShaderParameter("ripple_large", ProceduralTextures.WaterNormals(512, 11, 4, 3.2f));
        Material.SetShaderParameter("ripple_small", ProceduralTextures.WaterNormals(512, 23, 8, 2.4f));
        Material.SetShaderParameter("foam_tex", ProceduralTextures.Foam(512, 5));
        _sheet = new MeshInstance3D
        {
            Name = "WaterSheet",
            Mesh = new PlaneMesh { Size = new Vector2(1800, 1800), SubdivideWidth = 359, SubdivideDepth = 359 },
            MaterialOverride = Material, CastShadow = GeometryInstance3D.ShadowCastingSetting.Off,
            ExtraCullMargin = 2f,
        };
        AddChild(_sheet);
    }

    /// <summary>A ring ripple at (x, z). Strength: bullet 0.15, footstep 0.1, boat wake 0.5, creature 1.5-3.</summary>
    public void Disturb(Vector3 at, float strength, float life = 6f)
    {
        _ripples.Add(new Ripple { P = new Vector2(at.X, at.Z), Strength = strength, Life = life });
        if (_ripples.Count > 160) _ripples.RemoveAt(0);
    }

    public override void _Process(double delta)
    {
        float dt = (float)delta;
        _time += dt;
        var cam = GetViewport().GetCamera3D();
        if (cam != null)
        {
            var p = cam.GlobalPosition;
            _sheet.GlobalPosition = new Vector3(Mathf.Snapped(p.X, 5f), 0f, Mathf.Snapped(p.Z, 5f));
        }
        for (int i = _ripples.Count - 1; i >= 0; i--)
        {
            var r = _ripples[i]; r.Age += dt; _ripples[i] = r;
            if (r.Age > r.Life) _ripples.RemoveAt(i);
        }
        // Newest last in the list: upload from the end (fresh wakes and creature rings matter most).
        int n = 0;
        for (int i = _ripples.Count - 1; i >= 0 && n < 64; i--)
        {
            var r = _ripples[i];
            _upload[n++] = new Vector4(r.P.X, r.P.Y, r.Age, r.Strength);
        }
        Material.SetShaderParameter("ripples", _upload);
        Material.SetShaderParameter("ripple_count", n);
        Material.SetShaderParameter("wave_time", _time);
    }

    public void SetRain(float rain, bool night)
    {
        Material.SetShaderParameter("rain", rain);
        Material.SetShaderParameter("roughness_boost", night ? 0.05f : 0f);
    }
}
