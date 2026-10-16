using Sadk.Formats.Container;
using Sadk.Formats.Effects;

namespace Core.Game.Rendering.Particles;

/// <summary>
/// The four curves of an effect (sadk-resurrected docs/sim/particles.md §2.5, §3.6): each multiplies its channel by
/// <c>f(t)</c> over the particle's normalised life. The process shader (<c>shaders/particles/pfx_process.gdshader</c>)
/// evaluates the same formulas on the GPU; this copy serves the emitter's bounds and the tests.
/// </summary>
public static class ParticleCurves
{
    /// <summary>
    /// The channels in file order (§2.5): velocity (3 components), size, colour RGB, opacity.
    /// </summary>
    public const int Velocity = 0, Size = 1, Colour = 2, Opacity = 3;

    /// <summary>
    /// <c>Math_FastCosLut</c> S 006e8a50: <c>sinTable[(round(x · 40.743664) + 64) &amp; 255]</c> with the table
    /// <c>sin(2π i / 256)</c> S 007fcd10, so a cosine quantised to 256 steps per turn.
    /// </summary>
    public static float CosLut(float x)
    {
        int i = ((int)MathF.Round(x * 40.743664f) + 64) & 255;
        return (float)Math.Sin(2 * Math.PI * i / 256);
    }

    /// <summary>
    /// <c>f(t)</c> of one curve: constant (S 004f1db0), linear (S 004f1e70), cosine (S 004f1f40), the four-point cubic
    /// (S 004f20a0, S 004f20e0), the original's own hermite (S 004f22c0, S 004f2330: <c>endSlope</c> acts as the end point
    /// of the tangents, not a textbook hermite) and the two noise curves (S 004f2620, S 004f2830). Unknown types read as
    /// constant (S 004f2940).
    /// </summary>
    public static float Eval(PfxCurve c, float t)
    {
        var v = c.Values;
        float V(int i) => i < v.Length ? v[i] : 0;
        switch (c.Type)
        {
            case 1: return V(0) + (V(1) - V(0)) * t;
            case 2: return V(0) + (V(1) - V(0)) * (1 - CosLut(MathF.PI * t)) / 2;
            case 3:
            {
                float c3 = V(3) - V(2) - V(1) + V(0), c2 = V(1) - V(0) - c3, c1 = V(2) - V(1);
                return V(0) + c1 * t + c2 * t * t + c3 * t * t * t;
            }
            case 4:
            {
                float k = (1 - V(4)) / 2, b = V(5);
                float m0 = k * (1 + b) * (V(0) - V(1)) + k * (1 - b) * (V(3) - V(0));
                float m1 = k * (1 + b) * (V(3) - V(0)) + k * (1 - b) * (V(2) - V(3));
                float t2 = t * t, t3 = t2 * t;
                return V(0) * (2 * t3 - 3 * t2 + 1) + m0 * (t3 - 2 * t2 + t) + m1 * (t3 - t2) + V(2) * (3 * t2 - 2 * t3);
            }
            case 5:
            case 6:
            {
                float x = V(0) * t;
                int i = (int)x;
                float f = x - i;
                float w = c.Type == 5 ? f : (1 - MathF.Cos(MathF.PI * f)) / 2;
                return ((1 - w) * Lattice(i + c.Offset) + w * Lattice(i + c.Offset + 1)) * V(1) + V(2);
            }
            default: return V(0);
        }
    }

    /// <summary>
    /// The noise lattice (32-bit wrapping arithmetic, the mask <c>0x7ffffff</c> at S 004f267e): values in (0.875, 1].
    /// </summary>
    public static float Lattice(int j)
    {
        unchecked
        {
            uint n = (uint)j * 0x3a;
            n ^= n << 13;
            return (float)(1 - ((n * (n * n * 0x3d73 + 0xc0ae5) + 0x208dd0d) & 0x7ffffff) * (1.0 / (1 << 30)));
        }
    }

    /// <summary>
    /// The largest <c>|f(t)|</c> and <c>|f(t)| · t</c> of a curve over the life, sampled (the emitter's bounds).
    /// </summary>
    public static (float Value, float TimesT) Max(PfxCurve c, int samples = 64)
    {
        float m = 0, mt = 0;
        for (int i = 0; i <= samples; i++)
        {
            float t = i / (float)samples, f = MathF.Abs(Eval(c, t));
            m = MathF.Max(m, f);
            mt = MathF.Max(mt, f * t);
        }
        return (m, mt);
    }
}

/// <summary>
/// The draws of <c>ai::math::RandomGenerator</c> (particles.md §2.9; <c>unit()</c> S 006ec410 on the Park–Miller
/// generator with the bit balancing of <c>SetSeed</c> S 006ec2a0). The presentation's own fixed-seed streams use it
/// (the fallback fire points, rendering.md §3.9); none of it touches the simulation.
/// </summary>
public sealed class ParticleRandom
{
    readonly ParkMiller g;

    public ParticleRandom(uint seed) => g = new ParkMiller(seed);

    /// <summary>
    /// <c>(state mod 1000001) / 1000000</c>, 0 .. 1.000001.
    /// </summary>
    public float Unit() => (float)((g.Next() % 1000001) / 1000000.0);
}
