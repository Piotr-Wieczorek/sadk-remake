using Core.Game.Rendering;
using Sadk.Formats.Settings;
using Xunit;

namespace Sadk.Tests.Rendering;

/// <summary>
/// The runtime blend's remake additions (docs/remake/renderer.md §11.2, map-editor.md §3.3): partial zones, the smooth curve, the
/// hard edge of equal radii, and zones that name every value giving the original's arithmetic.
/// </summary>
public sealed class EnvironmentZoneTests
{
    static EnvData Env(float v, float fog0 = 100, float fog1 = 200) => new()
    {
        Background = [v, v, v], Ambient = [v, v, v], LightColor = [v, v, v], ShadowIntensity = v, Fog = [fog0, fog1],
    };

    [Fact]
    public void APartialZoneBlendsOnlyTheValuesItNames()
    {
        var env = Env(0);
        var fog = Env(1, 300, 400);
        fog.Sets = EnvFields.Fog;
        env.Spheres.Add(new EnvSphere(0, 0, 10, 20, fog));
        var b = MapEnvironment.Blend(env, 0, 0);
        Assert.Equal((300f, 400f), (b.FogStart, b.FogEnd));
        Assert.Equal(0f, b.Ambient.X);                          // the map's: the zone does not name it
        Assert.Equal(0f, b.ShadowIntensity);
    }

    [Fact]
    public void EachValueIsSharedOnlyAmongTheZonesThatNameIt()
    {
        var env = Env(0);
        var full = Env(1, 300, 400);
        var fog = Env(0.5f, 500, 600);
        fog.Sets = EnvFields.Fog;
        env.Spheres.Add(new EnvSphere(0, 0, 10, 20, full));
        env.Spheres.Add(new EnvSphere(0, 0, 10, 20, fog));
        var b = MapEnvironment.Blend(env, 0, 0);
        Assert.Equal(1f, b.Ambient.X, 6);                       // the full zone alone names the ambient
        Assert.Equal(400f, b.FogStart, 3);                      // both name the fog: half each
    }

    [Fact]
    public void TheSmoothCurveFollowsTheLinearWeight()
    {
        var env = Env(0);
        env.Spheres.Add(new EnvSphere(0, 0, 0, 8, Env(1), EnvBlend.Smooth));
        Assert.Equal(0.5f, MapEnvironment.Blend(env, 4, 0).Ambient.X, 5);       // w = 0.5 stays
        Assert.Equal(0.84375f, MapEnvironment.Blend(env, 2, 0).Ambient.X, 5);   // w = 0.75 → 0.84375
        Assert.Equal(0.15625f, MapEnvironment.Blend(env, 6, 0).Ambient.X, 5);   // w = 0.25 → 0.15625
    }

    [Fact]
    public void EqualRadiiGiveAHardEdge()
    {
        var env = Env(0);
        env.Spheres.Add(new EnvSphere(0, 0, 5, 5, Env(1)));
        Assert.Equal(1f, MapEnvironment.Blend(env, 3, 4).Ambient.X);            // exactly on the edge: no NaN, whole
        Assert.Equal(1f, MapEnvironment.Blend(env, 3, 3.9f).Ambient.X);
        Assert.Equal(0f, MapEnvironment.Blend(env, 3, 4.1f).Ambient.X);
    }

    [Fact]
    public void FullLinearZonesGiveTheOriginalsArithmetic()
    {
        // three overlapping zones at odd weights: the per-group blend equals the original's single pass (S 006ae700) to the bit
        var env = Env(0.3f, 120, 260);
        env.Spheres.Add(new EnvSphere(1.5f, 2, 3, 11, Env(0.9f, 40, 90)));
        env.Spheres.Add(new EnvSphere(-4, 1, 2, 7.5f, Env(0.1f, 400, 900)));
        env.Spheres.Add(new EnvSphere(30, 30, 1, 2, Env(0.7f)));
        var b = MapEnvironment.Blend(env, 0.37f, 1.21f);
        var expected = Original(env, 0.37f, 1.21f);
        Assert.Equal(expected[3], b.Ambient.X);
        Assert.Equal(expected[9], b.ShadowIntensity);
        Assert.Equal(expected[10], b.FogStart);
        Assert.Equal(expected[11], b.FogEnd);
    }

    // the original's single pass over all twelve values (MapEnvData::Update S 006ae700), as the remake ported it first
    static float[] Original(EnvData env, float x, float z)
    {
        static float[] Raw(EnvData v) => [.. v.Background, .. v.Ambient, .. v.LightColor, v.ShadowIntensity, .. v.Fog];
        var weights = new float[env.Spheres.Count];
        int count = 0;
        for (int k = 0; k < weights.Length; k++)
        {
            var sp = env.Spheres[k];
            float dx = sp.CentreX - x, dz = sp.CentreZ - z;
            float dsq = (float)((double)dz * dz + (double)dx * dx);
            if (sp.Inner * sp.Inner > dsq) { weights[k] = 1; count++; }
            else if (sp.Outer * sp.Outer < dsq) weights[k] = 0;
            else
            {
                weights[k] = (float)(1.0 - ((double)(float)Math.Sqrt(dsq) - sp.Inner) / ((double)sp.Outer - sp.Inner));
                count++;
            }
        }
        if (count == 0) return Raw(env);
        float inv = (float)(1.0 / count), sum = 0;
        var b = new float[12];
        for (int k = 0; k < weights.Length; k++)
        {
            float w = inv * weights[k];
            var v = Raw(env.Spheres[k].Env);
            for (int i = 0; i < 12; i++) b[i] = k == 0 ? w * v[i] : (float)((double)v[i] * w + b[i]);
            sum = w + sum;
        }
        if (1 > sum)
        {
            var v = Raw(env);
            for (int i = 0; i < 12; i++) b[i] = (float)((double)v[i] * (1 - sum) + b[i]);
        }
        return b;
    }

    [Fact]
    public void BlendingEveryFrameAllocatesNothing()
    {
        var env = new EnvData { Background = [0.1f, 0.2f, 0.3f], Ambient = [0.4f, 0.4f, 0.4f], LightColor = [1, 1, 1], ShadowIntensity = 0.5f, Fog = [100, 300] };
        for (int i = 0; i < 12; i++)
            env.Spheres.Add(new EnvSphere(i * 30, i * 10, 20, 60, new EnvData { Ambient = [i / 12f, 0, 0], Fog = [50, 200] }, EnvBlend.Linear));
        for (int i = 0; i < 10; i++) MapEnvironment.Blend(env, i, 5);
        long before = GC.GetAllocatedBytesForCurrentThread();
        for (int i = 0; i < 100; i++)
        {
            MapEnvironment.Blend(env, i, 5);
            MapEnvironment.Own(env);
        }
        Assert.Equal(0, GC.GetAllocatedBytesForCurrentThread() - before);
    }
}
