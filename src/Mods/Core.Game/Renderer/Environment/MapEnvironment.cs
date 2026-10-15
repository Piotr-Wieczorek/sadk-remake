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
/// A match map's environment arithmetic (docs/remake/renderer.md §11): the blend of the map's environment and its spheres
/// at a ground point. The engine applies the result (<see cref="EnvironmentRig"/>, <see cref="EnvironmentMath"/>).
/// </summary>
public static class MapEnvironment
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

    static Vector3 V(float[]? c) => c is { Length: >= 3 } ? new Vector3(c[0], c[1], c[2]) : Vector3.Zero;
}
