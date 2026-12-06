using System;
using Godot;

namespace Blackwater.World;

/// <summary>
/// Sky, sun and moon, fog, ground mist, weather and lightning, driven by the game clock.
/// Built in code (like River's EnvironmentRig, which it borrows its settings from), tuned for a swamp:
/// heavy volumetric fog that hugs the water, humid haze, warm sickly dusk, near-black moonlit nights.
///
/// A game day lasts <see cref="DayMinutes"/> real minutes. Weather drifts between clear, misty, rain and storm.
/// <see cref="Dread"/> (0..1, set by the creature director) thickens the fog and drains the colour.
/// </summary>
public partial class EnvironmentRig : Node3D
{
    public const float DayMinutes = 40f;

    public DirectionalLight3D Sun, Moon;
    public WorldEnvironment WorldEnv;
    public Godot.Environment Env;
    public float Hour = 18.5f;
    public float TimeScale = 1f;
    public float Rain { get; private set; }          // 0..1, smoothed
    public float Storm { get; private set; }         // 0..1
    public float Dread;                              // set each frame by the creature director
    public bool IsNight => Hour < 5.5f || Hour > 20.5f;
    public event Action<bool> Lightning;             // true = close strike
    public string WeatherName => _weather switch { 0 => "clear", 1 => "mist", 2 => "rain", _ => "storm" };

    ProceduralSkyMaterial _sky;
    FogVolume _mist;
    ShaderMaterial _mistMat;
    GpuParticles3D _rain;
    int _weather = 1;                // start misty
    float _weatherTimer = 240f, _flash, _nextStrike = 20f;
    readonly RandomNumberGenerator _rng = new();

    public override void _Ready()
    {
        _rng.Seed = 4242;
        _sky = new ProceduralSkyMaterial { SunAngleMax = 18f, SunCurve = 0.1f, UseDebanding = true, EnergyMultiplier = 1f };
        Env = new Godot.Environment
        {
            BackgroundMode = Godot.Environment.BGMode.Sky,
            Sky = new Sky { SkyMaterial = _sky, ProcessMode = Sky.ProcessModeEnum.Incremental, RadianceSize = Sky.RadianceSizeEnum.Size256 },
            AmbientLightSource = Godot.Environment.AmbientSource.Sky,
            ReflectedLightSource = Godot.Environment.ReflectionSource.Sky,
            TonemapMode = Godot.Environment.ToneMapper.Agx, TonemapExposure = 1.0f,
            SsaoEnabled = true, SsaoRadius = 1.4f, SsaoIntensity = 1.6f, SsaoDetail = 0.6f,
            SsilEnabled = true, SsilRadius = 4f, SsilIntensity = 0.8f,
            GlowEnabled = true, GlowIntensity = 0.55f, GlowBloom = 0.06f, GlowHdrThreshold = 0.9f,
            FogEnabled = true, FogDensity = 0.0003f, FogHeight = 3f, FogHeightDensity = 0.12f, FogAerialPerspective = 0.35f, FogSkyAffect = 0.5f,
            VolumetricFogEnabled = true, VolumetricFogDensity = 0.012f, VolumetricFogAnisotropy = 0.62f,
            VolumetricFogLength = 220f, VolumetricFogDetailSpread = 2.0f, VolumetricFogAmbientInject = 0.4f,
            VolumetricFogTemporalReprojectionEnabled = true,
            AdjustmentEnabled = true, AdjustmentSaturation = 1.0f, AdjustmentContrast = 1.12f,
        };
        WorldEnv = new WorldEnvironment { Environment = Env, CameraAttributes = new CameraAttributesPractical { DofBlurFarEnabled = false } };
        AddChild(WorldEnv);

        Sun = new DirectionalLight3D
        {
            Name = "Sun", ShadowEnabled = true, DirectionalShadowMode = DirectionalLight3D.ShadowMode.Parallel4Splits,
            DirectionalShadowMaxDistance = 260f, LightAngularDistance = 0.8f, ShadowBias = 0.05f, ShadowNormalBias = 2.2f,
            LightVolumetricFogEnergy = 1.6f,
        };
        AddChild(Sun);
        Moon = new DirectionalLight3D
        {
            Name = "Moon", ShadowEnabled = true, DirectionalShadowMode = DirectionalLight3D.ShadowMode.Parallel2Splits,
            DirectionalShadowMaxDistance = 140f, LightColor = new Color(0.55f, 0.65f, 0.9f), LightVolumetricFogEnergy = 2.2f,
        };
        AddChild(Moon);

        // Ground mist: a fog volume that follows the camera and hugs the water (Shaders/Mist.gdshader).
        _mistMat = new ShaderMaterial { Shader = GD.Load<Shader>("res://Game/Shaders/Mist.gdshader") };
        _mistMat.SetShaderParameter("noise3d", new NoiseTexture3D
        {
            Width = 64, Height = 32, Depth = 64, Seamless = true,
            Noise = new FastNoiseLite { NoiseType = FastNoiseLite.NoiseTypeEnum.SimplexSmooth, Frequency = 0.03f, FractalOctaves = 3 },
        });
        _mist = new FogVolume { Size = new Vector3(700, 30, 700), Shape = RenderingServer.FogVolumeShape.Box, Material = _mistMat };
        AddChild(_mist);

        _rain = BuildRain();
        AddChild(_rain);
    }

    GpuParticles3D BuildRain()
    {
        var mat = new ParticleProcessMaterial
        {
            EmissionShape = ParticleProcessMaterial.EmissionShapeEnum.Box, EmissionBoxExtents = new Vector3(30, 1, 30),
            Direction = new Vector3(0.1f, -1, 0.05f), Spread = 3f, InitialVelocityMin = 18f, InitialVelocityMax = 22f, Gravity = new Vector3(0, -9.8f, 0),
        };
        var drop = new QuadMesh { Size = new Vector2(0.015f, 0.5f) };
        drop.Material = new StandardMaterial3D
        {
            ShadingMode = BaseMaterial3D.ShadingModeEnum.Unshaded, Transparency = BaseMaterial3D.TransparencyEnum.Alpha,
            AlbedoColor = new Color(0.7f, 0.75f, 0.8f, 0.28f), BillboardMode = BaseMaterial3D.BillboardModeEnum.FixedY,
        };
        return new GpuParticles3D { Amount = 6000, Lifetime = 1.4f, ProcessMaterial = mat, DrawPass1 = drop, Emitting = false, VisibilityAabb = new Aabb(new Vector3(-35, -30, -35), new Vector3(70, 40, 70)) };
    }

    /// <summary>For quick debugging (F-keys): jump the clock / cycle the weather.</summary>
    public void SkipHours(float h) => Hour = (Hour + h) % 24f;
    public void NextWeather() { _weather = (_weather + 1) % 4; _weatherTimer = 300f; }
    /// <summary>Tests: set the weather at once (0 clear, 1 mist, 2 rain, 3 storm).</summary>
    public void ForceWeather(int w) { _weather = w; _weatherTimer = 9999f; Rain = w >= 2 ? (w == 3 ? 1f : 0.6f) : 0f; Storm = w == 3 ? 1f : 0f; }

    public override void _Process(double delta)
    {
        float dt = (float)delta;
        Hour = (Hour + dt * TimeScale * 24f / (DayMinutes * 60f)) % 24f;

        // Weather: hold for a few minutes, then drift. Storms are rarer.
        _weatherTimer -= dt;
        if (_weatherTimer <= 0f)
        {
            float r = _rng.Randf();
            _weather = r < 0.3f ? 0 : r < 0.6f ? 1 : r < 0.87f ? 2 : 3;
            _weatherTimer = _rng.RandfRange(180f, 420f);
        }
        float rainTarget = _weather >= 2 ? (_weather == 3 ? 1f : 0.6f) : 0f;
        Rain = Mathf.MoveToward(Rain, rainTarget, dt / 20f);
        Storm = Mathf.MoveToward(Storm, _weather == 3 ? 1f : 0f, dt / 25f);

        var cam = GetViewport().GetCamera3D();
        var camPos = cam?.GlobalPosition ?? Vector3.Zero;

        // --- sun path: east at 6, overhead-ish at 13, west at 20 (tilted south)
        float dayT = (Hour - 6.5f) / 14f;              // 0 sunrise .. 1 sunset
        float elev = Mathf.Sin(Mathf.Clamp(dayT, -0.2f, 1.2f) * Mathf.Pi) * 58f;
        float az = Mathf.Lerp(-100f, 100f, dayT);
        Sun.RotationDegrees = new Vector3(-elev, az + 180f, 0);
        float dayK = Mathf.SmoothStep(-4f, 8f, elev);
        float golden = Mathf.SmoothStep(25f, 3f, elev) * dayK;
        float nightK = 1f - Mathf.SmoothStep(-10f, 2f, elev);
        float overcast = Mathf.Max(Rain, _weather == 1 ? 0.35f : 0f);

        Sun.Visible = dayK > 0.01f;
        Sun.LightEnergy = dayK * Mathf.Lerp(1.5f, 0.45f, overcast);
        Sun.LightColor = new Color(1f, 0.93f, 0.8f).Lerp(new Color(1f, 0.58f, 0.32f), golden);

        // Moon: opposite the sun, cold and dim. Enough to read silhouettes, not to feel safe.
        float moonElev = 35f + 10f * Mathf.Sin(Hour * 0.3f);
        Moon.RotationDegrees = new Vector3(-moonElev, 210f, 0);
        Moon.Visible = nightK > 0.01f;
        Moon.LightEnergy = nightK * Mathf.Lerp(0.32f, 0.12f, overcast);

        // Sky colours.
        var dayTop = new Color(0.36f, 0.45f, 0.52f).Lerp(new Color(0.45f, 0.47f, 0.47f), overcast);
        var duskTop = new Color(0.22f, 0.22f, 0.3f);
        var nightTop = new Color(0.02f, 0.028f, 0.05f);
        var top = nightTop.Lerp(duskTop.Lerp(dayTop, 1f - golden), dayK);
        var horizonDay = new Color(0.62f, 0.62f, 0.55f).Lerp(new Color(0.85f, 0.45f, 0.25f), golden);
        var horizon = new Color(0.03f, 0.04f, 0.05f).Lerp(horizonDay, dayK);
        _sky.SkyTopColor = top; _sky.SkyHorizonColor = horizon;
        _sky.GroundHorizonColor = horizon * 0.8f; _sky.GroundBottomColor = horizon * 0.3f;
        _sky.SunCurve = 0.1f;

        // Fog: thick and greenish-grey by day, amber at dusk, deep blue-black at night. Dread closes it in.
        var fogDay = new Color(0.55f, 0.58f, 0.52f).Lerp(new Color(0.75f, 0.5f, 0.32f), golden);
        var fogNight = new Color(0.05f, 0.06f, 0.08f);
        var fogCol = fogNight.Lerp(fogDay, dayK);
        Env.FogLightColor = fogCol;
        Env.FogDensity = Mathf.Lerp(0.00025f, 0.0009f, Mathf.Max(overcast * 0.4f, Dread * 0.8f)) + Rain * 0.0004f;
        Env.VolumetricFogAlbedo = fogCol.Lerp(new Color(0.8f, 0.82f, 0.78f), 0.4f);
        Env.VolumetricFogDensity = Mathf.Lerp(0.0007f, 0.004f, Mathf.Max(overcast * 0.4f, Dread)) + nightK * 0.0008f + Rain * 0.0012f;
        Env.VolumetricFogEmission = new Color(0.02f, 0.025f, 0.035f) * nightK * 0.5f;
        Env.AmbientLightEnergy = Mathf.Lerp(0.45f, 0.7f, dayK);   // modest fill: let the sun model the shapes
        Env.AdjustmentSaturation = Mathf.Lerp(1.0f, 0.6f, Dread) - nightK * 0.12f;
        Env.TonemapExposure = Mathf.Lerp(1.6f, 1.0f, dayK);

        // Lightning: in storms, a flash every so often; the thunder follows (Audio listens to the event).
        if (Storm > 0.5f)
        {
            _nextStrike -= dt;
            if (_nextStrike <= 0f)
            {
                _nextStrike = _rng.RandfRange(8f, 26f);
                _flash = 1f;
                Lightning?.Invoke(_rng.Randf() < 0.3f);
            }
        }
        _flash = Mathf.MoveToward(_flash, 0f, dt * 3.5f);
        float flicker = _flash > 0f ? _flash * (0.6f + 0.4f * Mathf.Sin(_flash * 60f)) : 0f;
        if (flicker > 0.01f)
        {
            _sky.SkyTopColor = _sky.SkyTopColor.Lerp(new Color(0.7f, 0.75f, 0.9f), flicker);
            Env.AmbientLightEnergy += flicker * 2.5f;
        }

        // Mist follows the camera, snapped (the noise is in world space), densest at dawn and at night.
        if (_mist != null)
        {
            _mist.GlobalPosition = new Vector3(Mathf.Snapped(camPos.X, 8f), 11f, Mathf.Snapped(camPos.Z, 8f));
            float morning = Mathf.Clamp(1f - Mathf.Abs(Hour - 6.5f) / 3f, 0f, 1f);
            _mistMat.SetShaderParameter("density", 0.07f + 0.06f * Mathf.Max(morning, nightK * 0.7f) + 0.05f * Dread + (_weather == 1 ? 0.04f : 0f));
            _mistMat.SetShaderParameter("base_density", 0.004f + 0.012f * morning + 0.006f * Dread);
            _mistMat.SetShaderParameter("albedo", fogCol.Lerp(Colors.White, 0.35f));
        }

        if (_rain != null)
        {
            _rain.Emitting = Rain > 0.05f;
            _rain.AmountRatio = Mathf.Clamp(Rain, 0.05f, 1f);
            _rain.GlobalPosition = camPos + Vector3.Up * 14f;
        }
        RenderingServer.GlobalShaderParameterSet("player_pos", camPos);
    }
}
