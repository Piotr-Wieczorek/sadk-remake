using Godot;
using Sadk.Formats.Settings;

namespace Core.Game.Rendering;

/// <summary>
/// The environment's values at one point: the map's default and its local spheres blended (MapEnvData::Update
/// S 006ae700 [inferred]). Colours are the original's, in gamma space.
/// </summary>
public readonly record struct EnvValues(Vector3 Background, Vector3 Ambient, Vector3 LightColor, float ShadowIntensity,
    float FogStart, float FogEnd);

/// <summary>
/// The arithmetic of the environment (docs/remake/renderer.md §11, §11.1), apart from Godot's nodes so it can be tested.
/// </summary>
public static class EnvironmentMath
{
    /// <summary>
    /// The environment at a ground point in the original's axes (x, z = Godot's x, −z): a sphere weighs 1 inside its
    /// inner radius, falling linearly to 0 at the outer one, by 2D distance; the weights are divided by the number of
    /// spheres that have any; the map's default fills the rest up to 1. The centres are read as the original's world
    /// x, z [inferred]. A value the data does not have counts as zero (no fog when the fog's end is 0).
    /// </summary>
    public static EnvValues Blend(EnvData env, float x, float z)
    {
        var weights = new float[env.Spheres.Count];
        int n = 0;
        for (int k = 0; k < weights.Length; k++)
        {
            var sp = env.Spheres[k];
            float dist = MathF.Sqrt((x - sp.CentreX) * (x - sp.CentreX) + (z - sp.CentreZ) * (z - sp.CentreZ));
            weights[k] = dist <= sp.Inner ? 1f : dist >= sp.Outer ? 0f : 1 - (dist - sp.Inner) / Math.Max(sp.Outer - sp.Inner, 1e-6f);
            if (weights[k] > 0) n++;
        }
        Vector3 bg = default, amb = default, light = default;
        float shadow = 0, fog0 = 0, fog1 = 0, sum = 0;
        void Add(EnvData v, float w)
        {
            bg += w * V(v.Background);
            amb += w * V(v.Ambient);
            light += w * V(v.LightColor);
            shadow += w * ((float?)v.ShadowIntensity ?? 0);
            float[]? fog = v.Fog;
            if (fog is { Length: >= 2 })
            {
                fog0 += w * fog[0];
                fog1 += w * fog[1];
            }
        }
        for (int k = 0; k < weights.Length; k++)
            if (weights[k] > 0)
            {
                float w = weights[k] / n;
                Add(env.Spheres[k].Env, w);
                sum += w;
            }
        if (sum < 1) Add(env, 1 - sum);
        return new EnvValues(bg, amb, light, shadow, fog0, fog1);
    }

    /// <summary>
    /// The factor of the direct light in shadow: 1 − clamp(clamp((|elevation| − 20°) / 20°, 0, 1) × shadowIntensity, 0, 1)
    /// (MapEnvData::ApplyToDevice S 006ae3a0, SetInverseClampedFloat_15c S 004f5120). <c>darkness</c> scales how much
    /// light the shadow takes away (1 = the map's own strength; <see cref="RenderSettings.ShadowDarkness"/>).
    /// </summary>
    public static float ShadowFactor(int elevationDeg, float shadowIntensity, float darkness = 1)
    {
        float e = Math.Clamp((MathF.Abs(elevationDeg) - 20f) / 20f, 0, 1);
        float taken = Math.Clamp(e * shadowIntensity, 0, 1);
        return 1 - Math.Clamp(taken * darkness, 0, 1);
    }

    /// <summary>
    /// The fog's distances for a camera <c>eyeDistance</c> units from its focus (renderer.md §11.1): the map's own up to
    /// the original's farthest eye distance <c>e0</c>; beyond it, with <see cref="FogMode.Dynamic"/>, both scaled by
    /// <c>eyeDistance / e0</c>. <see cref="FogMode.Off"/> gives no fog (null).
    /// </summary>
    public static (float Start, float End)? Fog(float start, float end, float eyeDistance, FogMode mode, float e0 = MapRenderer.OriginalEyeDistance)
    {
        if (mode == FogMode.Off || end <= 1) return null;
        float scale = mode == FogMode.Dynamic && eyeDistance > e0 ? eyeDistance / e0 : 1;
        return (start * scale, end * scale);
    }

    /// <summary>
    /// The camera's far plane: just beyond the fog's end, where nothing more is seen; 3000 without fog.
    /// </summary>
    public static float FarPlane((float Start, float End)? fog) => fog is { } f ? f.End * 1.02f : 3000f;

    /// <summary>
    /// How far the sun's shadow map reaches: <c>range</c> times the eye distance, at least 30 and at most 1500 units, and
    /// never beyond the far plane.
    /// </summary>
    public static float ShadowDistance(float eyeDistance, float range, float far) =>
        MathF.Min(Math.Clamp(eyeDistance * range, 30f, 1500f), far);

    static Vector3 V(float[]? c) => c is { Length: >= 3 } ? new Vector3(c[0], c[1], c[2]) : Vector3.Zero;
}
