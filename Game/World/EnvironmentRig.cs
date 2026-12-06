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

    ShaderMaterial _sky;                 // Shaders/Sky.gdshader: atmosphere + volumetric clouds + stars
    float _coverage = 0.55f;
    Vector2 _windOffset;
    bool _nightLightsOn = true;
    FogVolume _mist;
    ShaderMaterial _mistMat;
    GpuParticles3D _rain, _fireflies, _motes;
    int _weather = 1;                // start misty
    float _weatherTimer = 240f, _flash, _nextStrike = 20f;
    readonly RandomNumberGenerator _rng = new();

    public override void _Ready()
    {
        _rng.Seed = 4242;
        _sky = new ShaderMaterial { Shader = GD.Load<Shader>("res://Game/Shaders/Sky.gdshader") };
        // Cloud shapes: big soft billows, and a finer cellular noise that erodes their edges into wisps.
        _sky.SetShaderParameter("cloud_noise", new NoiseTexture3D
        {
            Width = 96, Height = 48, Depth = 96, Seamless = true,
            Noise = new FastNoiseLite { NoiseType = FastNoiseLite.NoiseTypeEnum.Perlin, Frequency = 0.045f, FractalOctaves = 5, FractalGain = 0.55f, Seed = 7 },
        });
        _sky.SetShaderParameter("detail_noise", new NoiseTexture3D
        {
            Width = 48, Height = 48, Depth = 48, Seamless = true,
            Noise = new FastNoiseLite { NoiseType = FastNoiseLite.NoiseTypeEnum.Cellular, Frequency = 0.08f, FractalOctaves = 3, CellularReturnType = FastNoiseLite.CellularReturnTypeEnum.Distance, Seed = 11 },
        });
        Env = new Godot.Environment
        {
            BackgroundMode = Godot.Environment.BGMode.Sky,
            Sky = new Sky { SkyMaterial = _sky, ProcessMode = Sky.ProcessModeEnum.Incremental, RadianceSize = Sky.RadianceSizeEnum.Size128 },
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
            DirectionalShadowMaxDistance = 140f, LightColor = new Color(0.6f, 0.72f, 1.0f), LightVolumetricFogEnergy = 2.5f,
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
        _fireflies = BuildFireflies();
        AddChild(_fireflies);
        _motes = BuildMotes();
        AddChild(_motes);
        Env.AdjustmentColorCorrection = BuildGrade();
    }

    /// <summary>Fireflies over the water and in the reeds at night: drifting, blinking, a little HDR so they glow.</summary>
    GpuParticles3D BuildFireflies()
    {
        var blink = new Gradient();
        blink.Offsets = new[] { 0f, 0.12f, 0.2f, 0.35f, 0.42f, 0.6f, 0.68f, 0.85f, 1f };
        var on = new Color(2.4f, 3.0f, 0.7f, 1f); var off = new Color(0.2f, 0.3f, 0.05f, 0f);
        blink.Colors = new[] { off, on, off, off, on, off, off, on, off };
        var mat = new ParticleProcessMaterial
        {
            EmissionShape = ParticleProcessMaterial.EmissionShapeEnum.Box, EmissionBoxExtents = new Vector3(35, 2.2f, 35),
            Direction = Vector3.Up, Spread = 180f, InitialVelocityMin = 0.1f, InitialVelocityMax = 0.5f, Gravity = Vector3.Zero,
            TurbulenceEnabled = true, TurbulenceNoiseStrength = 1.2f, TurbulenceNoiseScale = 4f, TurbulenceNoiseSpeed = new Vector3(0.1f, 0.05f, 0.1f),
            ColorRamp = new GradientTexture1D { Gradient = blink, UseHdr = true },
        };
        var dot = new SphereMesh { Radius = 0.03f, Height = 0.06f, RadialSegments = 6, Rings = 3 };
        dot.Material = new StandardMaterial3D { ShadingMode = BaseMaterial3D.ShadingModeEnum.Unshaded, VertexColorUseAsAlbedo = true, Transparency = BaseMaterial3D.TransparencyEnum.Alpha, BlendMode = BaseMaterial3D.BlendModeEnum.Add };
        return new GpuParticles3D { Amount = 160, Lifetime = 7f, ProcessMaterial = mat, DrawPass1 = dot, Emitting = false, Preprocess = 7f, VisibilityAabb = new Aabb(new Vector3(-40, -5, -40), new Vector3(80, 12, 80)) };
    }

    /// <summary>Dust, pollen and spores hanging in the air: they catch the light shafts by day.</summary>
    GpuParticles3D BuildMotes()
    {
        var fade = new Gradient { Offsets = new[] { 0f, 0.2f, 0.8f, 1f }, Colors = new[] { new Color(1, 0.95f, 0.85f, 0), new Color(1, 0.95f, 0.85f, 0.5f), new Color(1, 0.95f, 0.85f, 0.5f), new Color(1, 0.95f, 0.85f, 0) } };
        var mat = new ParticleProcessMaterial
        {
            EmissionShape = ParticleProcessMaterial.EmissionShapeEnum.Box, EmissionBoxExtents = new Vector3(18, 5, 18),
            Direction = Vector3.Up, Spread = 180f, InitialVelocityMin = 0.02f, InitialVelocityMax = 0.12f, Gravity = new Vector3(0.05f, -0.01f, 0.02f),
            TurbulenceEnabled = true, TurbulenceNoiseStrength = 0.4f, TurbulenceNoiseScale = 6f,
            ColorRamp = new GradientTexture1D { Gradient = fade },
        };
        var q = new QuadMesh { Size = new Vector2(0.018f, 0.018f) };
        q.Material = new StandardMaterial3D { VertexColorUseAsAlbedo = true, Transparency = BaseMaterial3D.TransparencyEnum.Alpha, BillboardMode = BaseMaterial3D.BillboardModeEnum.Enabled, AlbedoTexture = Boat.Turret.SoftDot(), Roughness = 1f, BacklightEnabled = true, Backlight = new Color(1, 0.9f, 0.7f) };
        return new GpuParticles3D { Amount = 500, Lifetime = 12f, ProcessMaterial = mat, DrawPass1 = q, Emitting = false, Preprocess = 12f, VisibilityAabb = new Aabb(new Vector3(-25, -8, -25), new Vector3(50, 16, 50)) };
    }

    /// <summary>
    /// The colour grade (a 16³ lookup table): cool, slightly teal shadows, warm highlights, a gentle S-curve.
    /// The look of a photograph of a swamp at dusk rather than flat game colours.
    /// </summary>
    static ImageTexture3D BuildGrade()
    {
        const int N = 16;
        var slices = new Godot.Collections.Array<Image>();
        for (int b = 0; b < N; b++)
        {
            var img = Image.CreateEmpty(N, N, false, Image.Format.Rgb8);
            for (int g = 0; g < N; g++)
                for (int r = 0; r < N; r++)
                {
                    var c = new Vector3(r, g, b) / (N - 1);
                    float lum = c.Dot(new Vector3(0.2126f, 0.7152f, 0.0722f));
                    float sh = (1f - lum) * (1f - lum), hi = lum * lum;
                    c *= new Vector3(1f, 1f, 1f).Lerp(new Vector3(0.93f, 1.0f, 1.06f), sh * 0.8f);   // teal shadows
                    c *= new Vector3(1f, 1f, 1f).Lerp(new Vector3(1.05f, 1.0f, 0.92f), hi * 0.8f);   // warm highlights
                    for (int k = 0; k < 3; k++) { float v = Mathf.Clamp(c[k], 0f, 1f); c[k] = v + (v * v * (3f - 2f * v) - v) * 0.22f; }
                    img.SetPixel(r, g, new Color(c.X, c.Y, c.Z));
                }
            slices.Add(img);
        }
        var tex = new ImageTexture3D();
        tex.Create(Image.Format.Rgb8, N, N, N, false, slices);
        return tex;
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
        // Moonlight: dark but readable. Blue-silver shapes, black shadows, the mist glowing faintly.
        Moon.LightEnergy = nightK * Mathf.Lerp(0.8f, 0.35f, overcast);

        // Sky colours.
        // Blue above the clouds on fair days (the clouds themselves bring the grey), leaden under rain.
        float skyGrey = Mathf.Max(Rain, _weather == 1 ? 0.25f : 0f);
        var dayTop = new Color(0.24f, 0.4f, 0.6f).Lerp(new Color(0.42f, 0.45f, 0.47f), skyGrey);
        var duskTop = new Color(0.22f, 0.22f, 0.3f);
        var nightTop = new Color(0.035f, 0.05f, 0.095f);
        var top = nightTop.Lerp(duskTop.Lerp(dayTop, 1f - golden), dayK);
        var horizonDay = new Color(0.62f, 0.62f, 0.55f).Lerp(new Color(0.85f, 0.45f, 0.25f), golden);
        var horizon = new Color(0.06f, 0.08f, 0.11f).Lerp(horizonDay, dayK);
        _sky.SetShaderParameter("zenith_color", top);
        _sky.SetShaderParameter("horizon_color", horizon);
        _sky.SetShaderParameter("ground_color", horizon * 0.3f);
        _sky.SetShaderParameter("sun_dir", Sun.GlobalBasis.Z);
        _sky.SetShaderParameter("moon_dir", Moon.GlobalBasis.Z);
        _sky.SetShaderParameter("sun_color", Sun.LightColor);
        _sky.SetShaderParameter("sun_energy", dayK * Mathf.Lerp(1.6f, 0.6f, Rain));
        _sky.SetShaderParameter("night", nightK);
        // Clouds: broken on clear days, a lid when it rains, towering and dark in storms.
        float coverTarget = _weather switch { 0 => 0.42f, 1 => 0.6f, 2 => 0.86f, _ => 0.97f };
        _coverage = Mathf.MoveToward(_coverage, coverTarget, dt / 60f);
        _sky.SetShaderParameter("coverage", _coverage);
        _sky.SetShaderParameter("darkness", Mathf.Max(Storm, Rain * 0.6f));
        _windOffset += new Vector2(18f, 7f) * (1f + Storm) * dt * Mathf.Max(TimeScale, 0.05f);
        _sky.SetShaderParameter("wind_offset", _windOffset);

        // Fog: thick and greenish-grey by day, amber at dusk, deep blue-black at night. Dread closes it in.
        var fogDay = new Color(0.55f, 0.58f, 0.52f).Lerp(new Color(0.75f, 0.5f, 0.32f), golden);
        var fogNight = new Color(0.1f, 0.13f, 0.18f);
        var fogCol = fogNight.Lerp(fogDay, dayK);
        Env.FogLightColor = fogCol;
        Env.FogDensity = Mathf.Lerp(0.00025f, 0.0009f, Mathf.Max(overcast * 0.4f, Dread * 0.8f)) + Rain * 0.0004f;
        Env.VolumetricFogAlbedo = fogCol.Lerp(new Color(0.9f, 0.92f, 0.92f), 0.6f);
        Env.VolumetricFogDensity = Mathf.Lerp(0.0007f, 0.004f, Mathf.Max(overcast * 0.4f, Dread)) + nightK * 0.0008f + Rain * 0.0012f;
        Env.VolumetricFogEmission = new Color(0.02f, 0.025f, 0.035f) * nightK * 0.5f;
        Env.AmbientLightEnergy = Mathf.Lerp(1.3f, 0.7f, dayK);    // night: the whole sky is the light; day: let the sun model the shapes
        Env.AdjustmentSaturation = Mathf.Lerp(1.0f, 0.6f, Dread) - nightK * 0.12f;
        Env.TonemapExposure = Mathf.Lerp(2.0f, 1.0f, dayK);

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
        _sky.SetShaderParameter("flash", flicker);
        if (flicker > 0.01f)
        {
            Env.AmbientLightEnergy += flicker * 2.5f;
        }

        // Mist follows the camera, snapped (the noise is in world space), densest at dawn and at night.
        if (_mist != null)
        {
            _mist.GlobalPosition = new Vector3(Mathf.Snapped(camPos.X, 8f), 11f, Mathf.Snapped(camPos.Z, 8f));
            float morning = Mathf.Clamp(1f - Mathf.Abs(Hour - 6.5f) / 3f, 0f, 1f);
            _mistMat.SetShaderParameter("density", 0.045f + 0.05f * Mathf.Max(morning, nightK * 0.7f) + 0.04f * Dread + (_weather == 1 ? 0.03f : 0f));
            _mistMat.SetShaderParameter("base_density", 0.004f + 0.01f * morning + 0.005f * Dread);
            var mistDay = new Color(0.95f, 0.96f, 0.95f).Lerp(new Color(1f, 0.86f, 0.72f), golden);
            _mistMat.SetShaderParameter("albedo", new Color(0.62f, 0.7f, 0.85f).Lerp(mistDay, dayK));
        }

        if (_fireflies != null)
        {
            _fireflies.Emitting = nightK > 0.3f && Rain < 0.3f && Dread < 0.5f;   // they go dark when it's near
            _fireflies.GlobalPosition = new Vector3(camPos.X, 1.6f, camPos.Z);
            _motes.Emitting = dayK > 0.3f && Rain < 0.2f;
            _motes.GlobalPosition = camPos;
        }
        if (_rain != null)
        {
            _rain.Emitting = Rain > 0.05f;
            _rain.AmountRatio = Mathf.Clamp(Rain, 0.05f, 1f);
            _rain.GlobalPosition = camPos + Vector3.Up * 14f;
        }
        bool lightsOn = Hour > 18.2f || Hour < 6.8f || Rain > 0.7f;
        if (lightsOn != _nightLightsOn)
        {
            _nightLightsOn = lightsOn;
            foreach (var n in GetTree().GetNodesInGroup("night_lights")) if (n is Node3D l) l.Visible = lightsOn;
        }
        RenderingServer.GlobalShaderParameterSet("player_pos", camPos);
        RenderingServer.GlobalShaderParameterSet("wind_strength", Mathf.Clamp(0.2f + Rain * 0.4f + Storm * 0.6f, 0f, 1f));
    }
}
