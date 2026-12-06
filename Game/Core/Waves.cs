using System;

namespace Blackwater.Core;

/// <summary>
/// The swamp's lazy swell. Mirror of wave_height() in Game/Shaders/Swamp.gdshader: keep the two identical,
/// the boat and the creature float on this copy.
/// </summary>
public static class Waves
{
    public const float WaterLevel = 0f;

    public static float Height(float x, float z, float t) =>
        0.022f * MathF.Sin(x * 0.21f + t * 0.9f) + 0.017f * MathF.Sin(z * 0.17f - t * 0.7f + 1.3f)
        + 0.009f * MathF.Sin((x + z) * 0.43f + t * 1.6f);
}
