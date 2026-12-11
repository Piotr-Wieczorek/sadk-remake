using Sadk.Engine;

namespace Core.MapEditor.Generate;

/// <summary>
/// The parameters of the original's noise functions (<c>NBase::PerlinNoise</c>, <c>FBMNoise</c>, <c>MultiFractalNoise</c>): the
/// eight words the terrain generator copies into its noise object (<c>ai::terrain::TerrainGenerator + 0x18</c>, S 006b1910
/// <c>MOVSD.REP</c> of 8 dwords), named by what each noise function reads (sadk-resurrected
/// docs/sim/map-editor-devtools.md §2.6, §3.11) [known: the readers' disassembly]:
/// <list type="table">
/// <item><term>0, 1</term><description><see cref="SeedX"/>, <see cref="SeedY"/> (ints): added to the lattice cell of every sample
/// (<c>InterpolatedNoise</c> S 006b14f0 / S 006b15d0), so they move the noise and act as its seed.</description></item>
/// <item><term>2</term><description><see cref="Octaves"/> (int): the Perlin sum's octaves; FBM and multifractal sum
/// <c>Octaves − 1</c> terms; the fault-line mode draws this many faults.</description></item>
/// <item><term>3</term><description><see cref="Persistence"/>: the Perlin octave weight base (<c>pow(persistence, i)</c>); unread
/// by FBM and multifractal.</description></item>
/// <item><term>4</term><description><see cref="Frequency"/>: FBM's and multifractal's sample scale; unread by Perlin.</description></item>
/// <item><term>5</term><description><see cref="Amplitude"/>: FBM's and multifractal's first term weight; unread by Perlin.</description></item>
/// <item><term>6</term><description><see cref="Gain"/>: Perlin's scale of the sum; FBM's weight factor per term and scale of the
/// sum; multifractal's weight factor per term.</description></item>
/// <item><term>7</term><description><see cref="Bias"/>: added to Perlin's and FBM's result; multifractal's factor per term (its
/// "offset").</description></item>
/// </list>
/// The defaults are the generator's constructor's (<c>TerrainGenerator::ctor</c> S 006b0e60): 0, 0, 8 and five times 1.0.
/// </summary>
[ModApi(Since = "0.3")]
public readonly record struct NoiseParameters(int SeedX, int SeedY, int Octaves, float Persistence, float Frequency, float Amplitude,
    float Gain, float Bias)
{
    /// <summary>
    /// The terrain generator's defaults (S 006b0e60): <c>{0, 0, 8, 1.0f × 5}</c>.
    /// </summary>
    public static NoiseParameters Defaults => new(0, 0, 8, 1f, 1f, 1f, 1f, 1f);
}

/// <summary>
/// The original's value noise (<c>NBase</c>), as the unreachable terrain generator uses it (sadk-resurrected
/// docs/sim/map-editor-devtools.md §3.11), ported from the disassembly [known] with every x87 operation as a float operation (the
/// program runs the FPU at 24-bit precision, <c>Fpu_SetDefaultControlWord</c> S 0057b9b0; see <c>Core.Game.Logic.X87Single</c>),
/// in the original's order, so the same parameters give the same values. Presentation side (the editor), deterministic.
/// <para>
/// Two lattice functions, each a 3 × 3 weighted sum of an integer hash (the centre ¼, the four sides ⅛ each, the four corners
/// 1⁄16 each; the hash input <c>n = x + 57·y</c>, then <c>n ^ (n &lt;&lt; 13)</c>):
/// <list type="bullet">
/// <item><c>NoiseGenerator_01::SmoothNoise</c> S 006b0f20, Perlin's: <c>1 − (((n²·15731 + 789221)·n + 0x5208DD0D) &amp; 0x7FFFFFFF)
/// · 2⁻³⁰</c>, −1 … 1. [original-bug] S 006b0f20: the original adds <c>0x0208DD0D</c> and masks with <c>0x07FFFFFF</c> (one hex
/// digit short each of the classic value noise it follows), which gives 0.875 … 1, so its Perlin terrain varies by an eighth of
/// its gain; the remake uses the classic constant and mask.</item>
/// <item><c>NoiseGenerator_11::SmoothNoise</c> S 006b11c0, FBM's and multifractal's: <c>1 − (((n²·19417 + 189581)·n − 3421365)
/// &amp; 0x4B746F) / 3354521</c>, about −0.47 … 1.</item>
/// </list>
/// </para>
/// </summary>
[ModApi(Since = "0.3")]
public static class OriginalNoise
{
    /// <summary>
    /// The two lattice functions of the original.
    /// </summary>
    public enum Lattice
    {
        /// <summary><c>NoiseGenerator_01</c> (Perlin's).</summary>
        Generator01,

        /// <summary><c>NoiseGenerator_11</c> (FBM's and multifractal's).</summary>
        Generator11,
    }

    // 2^-30, the double constant S 007e5378 (exact as a float)
    const float Inv2Pow30 = 1f / 1073741824f;

    // S 006b0f20: the hash term of one lattice point, with the classic constant and mask ([original-bug], see the class)
    static float Term01(int n)
    {
        unchecked
        {
            uint m = (uint)n;
            m ^= m << 13;
            int p = (int)(((m * m * 15731u + 789221u) * m + 0x5208DD0Du) & 0x7FFFFFFFu);
            return 1f - p * Inv2Pow30;
        }
    }

    // S 006b11c0: the hash term of one lattice point; the divisor is the double constant S 007f97c0 (3354521.0)
    static float Term11(int n)
    {
        unchecked
        {
            uint m = (uint)n;
            m ^= m << 13;
            int p = (int)(((m * m * 19417u + 189581u) * m - 3421365u) & 0x4B746Fu);
            return 1f - p / 3354521f;
        }
    }

    /// <summary>
    /// <c>NoiseGenerator_01::SmoothNoise(x, y)</c> S 006b0f20 [known, disassembly]: the sides summed in the order n + 1, n − 1,
    /// n − 57, n + 57 and times 0.125; the corners n − 56, n − 58, n + 56, n + 58 and times 0.0625; those two added, then the
    /// centre times 0.25 (the double constants S 007e69e8, S 007e6248, S 007e5df8).
    /// </summary>
    public static float Smooth01(int x, int y) => Smooth(x, y, Lattice.Generator01);

    /// <summary>
    /// <c>NoiseGenerator_11::SmoothNoise(x, y)</c> S 006b11c0 [known, disassembly]: the same weighting and order as
    /// <see cref="Smooth01"/> over its own hash.
    /// </summary>
    public static float Smooth11(int x, int y) => Smooth(x, y, Lattice.Generator11);

    static float Smooth(int x, int y, Lattice lattice) =>
        lattice == Lattice.Generator01 ? Smooth01Of(unchecked(y * 57 + x)) : Smooth11Of(unchecked(y * 57 + x));

    static float Smooth01Of(int n)
    {
        unchecked
        {
            float sides = Term01(n + 1) + Term01(n - 1);
            sides += Term01(n - 57);
            sides += Term01(n + 57);
            sides *= 0.125f;
            float corners = Term01(n - 56) + Term01(n - 58);
            corners += Term01(n + 56);
            corners += Term01(n + 58);
            corners *= 0.0625f;
            float around = sides + corners;
            return around + Term01(n) * 0.25f;
        }
    }

    static float Smooth11Of(int n)
    {
        unchecked
        {
            float sides = Term11(n + 1) + Term11(n - 1);
            sides += Term11(n - 57);
            sides += Term11(n + 57);
            sides *= 0.125f;
            float corners = Term11(n - 56) + Term11(n - 58);
            corners += Term11(n + 56);
            corners += Term11(n + 58);
            corners *= 0.0625f;
            float around = sides + corners;
            return around + Term11(n) * 0.25f;
        }
    }

    /// <summary>
    /// <c>NoiseBase::InterpolatedNoise(x, y)</c> S 006b14f0 (lattice 01) and S 006b15d0 (lattice 11) [known, disassembly]: the
    /// lattice cell <c>(trunc x, trunc y)</c> (<c>_ftol2</c>, toward zero) plus the seed offsets, the fractions
    /// <c>x − trunc x</c>, <c>y − trunc y</c> (negative for negative coordinates, as the original's), the four corners blended
    /// linearly: <c>row0 = n00·(1 − fx) + n10·fx</c>, <c>row1 = n01·(1 − fx) + n11·fx</c>, <c>row1·fy + row0·(1 − fy)</c>; the
    /// corners are sampled in the order (1, 0), (0, 0), (1, 1), (0, 1).
    /// </summary>
    public static float Interpolated(Lattice lattice, int seedX, int seedY, float x, float y)
    {
        unchecked
        {
            int ix = (int)x, iy = (int)y;
            float fx = x - ix, fy = y - iy;
            int cx = ix + seedX, cy = iy + seedY;
            float n10 = Smooth(cx + 1, cy, lattice);
            float n00 = Smooth(cx, cy, lattice);
            float n11 = Smooth(cx + 1, cy + 1, lattice);
            float n01 = Smooth(cx, cy + 1, lattice);
            float notFx = 1f - fx;
            float row0 = n00 * notFx + n10 * fx;
            float row1 = n01 * notFx + n11 * fx;
            float notFy = 1f - fy;
            return row1 * fy + row0 * notFy;
        }
    }

    /// <summary>
    /// <c>Math_PowFloatInt(base, e)</c> S 006b1460 [known, disassembly]: square and multiply over <c>|e|</c> in floats, the
    /// reciprocal for a negative <c>e</c>.
    /// </summary>
    public static float Pow(float b, int e)
    {
        uint n = unchecked((uint)(e < 0 ? -e : e));
        float r = 1f;
        while (true)
        {
            if ((n & 1) != 0) r *= b;
            n >>= 1;
            if (n == 0) break;
            b *= b;
        }
        return e < 0 ? 1f / r : r;
    }

    /// <summary>
    /// <c>PerlinNoise&lt;NoiseGenerator_01&gt;::GetValue(x, y)</c> S 006b16b0 [known, disassembly]: for octave <c>i</c> of
    /// <see cref="NoiseParameters.Octaves"/>, the frequency <c>1 &lt;&lt; i</c> (as an unsigned number), the lattice-01 noise at
    /// <c>(f·x, f·y)</c> times <c>pow(persistence, i)</c> summed; the result <c>gain · sum + bias</c> (the struct's "scale" and
    /// "bias", parameters 6 and 7).
    /// </summary>
    public static float Perlin(in NoiseParameters p, float x, float y)
    {
        float sum = 0f;
        for (int i = 0; i < p.Octaves; i++)
        {
            float f = (uint)(1 << (i & 31));
            float fy = f * y, fx = f * x;
            float n = Interpolated(Lattice.Generator01, p.SeedX, p.SeedY, fx, fy);
            sum = Pow(p.Persistence, i) * n + sum;
        }
        return p.Gain * sum + p.Bias;
    }

    /// <summary>
    /// <c>FBMNoise&lt;NoiseGenerator_11&gt;::GetValue(x, y)</c> S 006b1760 [known, disassembly]: the point scaled by
    /// <see cref="NoiseParameters.Frequency"/>; <c>Octaves − 1</c> times the lattice-11 noise there times the weight (from
    /// <see cref="NoiseParameters.Amplitude"/>, times <see cref="NoiseParameters.Gain"/> after each term) summed, the point doubled
    /// after each term; the result <c>gain · sum + bias</c>.
    /// <para>
    /// [original-bug] S 006b1760: the original samples every term at the same point (no frequency step per octave), so its sum
    /// is one noise sample times a geometric series, not fractal noise; the multifractal function S 006b1800 shares it. The remake
    /// doubles the point after each term, the octave step of Perlin's sum in the same generator (<c>1 &lt;&lt; i</c>, S 006b16b0)
    /// [inferred: the original names no step of its own].
    /// </para>
    /// </summary>
    public static float Fbm(in NoiseParameters p, float x, float y)
    {
        float sum = 0f, weight = p.Amplitude;
        int left = p.Octaves - 1;
        if (left > 0)
        {
            float sx = x * p.Frequency, sy = y * p.Frequency;
            do
            {
                float n = Interpolated(Lattice.Generator11, p.SeedX, p.SeedY, sx, sy);
                left--;
                sum = n * weight + sum;
                weight *= p.Gain;
                sx *= 2f;
                sy *= 2f;
            }
            while (left != 0);
        }
        return p.Gain * sum + p.Bias;
    }

    /// <summary>
    /// <c>MultiFractalNoise&lt;NoiseGenerator_11&gt;::GetValue(x, y)</c> S 006b1800 [known, disassembly]: a product from 1;
    /// <c>Octaves − 1</c> times <c>product = ((noise · offset) · weight) · product</c> with the weight from
    /// <see cref="NoiseParameters.Amplitude"/> times <see cref="NoiseParameters.Gain"/> after each term, the offset
    /// <see cref="NoiseParameters.Bias"/>; the point as FBM's, doubled after each term (<see cref="Fbm"/>, with its
    /// [original-bug]).
    /// </summary>
    public static float MultiFractal(in NoiseParameters p, float x, float y)
    {
        float product = 1f, weight = p.Amplitude;
        int left = p.Octaves - 1;
        if (left > 0)
        {
            float sx = x * p.Frequency, sy = y * p.Frequency;
            do
            {
                float n = Interpolated(Lattice.Generator11, p.SeedX, p.SeedY, sx, sy);
                left--;
                float t = n * p.Bias;
                t *= weight;
                product = t * product;
                weight *= p.Gain;
                sx *= 2f;
                sy *= 2f;
            }
            while (left != 0);
        }
        return product;
    }
}
