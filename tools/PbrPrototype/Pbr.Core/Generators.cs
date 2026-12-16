using System.Numerics;

namespace Pbr.Core;

/// <summary>Version 1 of the crude single-picture PBR generators (brief, milestone 2). Each map has parameters and an invert switch.</summary>
public static class Generators
{
    public sealed record DelightParams(float SigmaFraction = 0.07f, float Strength = 0.8f);
    /// <param name="BandWeights">weights of the bands at sigma 1, 2, 4 .. 32 texels of a 512-wide texture (scaled with the width)</param>
    /// <param name="FineWeight">weight of each octave finer than the first band (detail below 1/512 of the width, e.g. what a 4x upscale adds)</param>
    /// <param name="Invert">turns the height upside down (for textures where dark means high)</param>
    public sealed record HeightParams(float[]? BandWeights = null, float FineWeight = 0.04f, bool Invert = false);
    public sealed record NormalParams(float Strength = 6f, bool DirectX = false);
    public sealed record AoParams(float K = 6f, float[]? Radii = null, bool Invert = false);
    public sealed record RoughnessParams(float R0 = 0.72f, float A = 0.8f, float B = 2.0f, bool Invert = false);

    /// <summary>Removes baked light: divide by a wide blur of luminance, multiply by its mean, blend by strength.</summary>
    public static FloatImage Delight(FloatImage src, DelightParams p, bool wrap)
    {
        int w = src.Width, h = src.Height, n = w * h;
        var lum = Filters.Luminance(src);
        var low = Filters.Gaussian(lum, w, h, p.SigmaFraction * w, wrap);
        var mean = new Vector<float>((float)(Simd.Sum(lum) / n));
        var o = new FloatImage(w, h, src.Channels, srgb: true);
        if (src.Channels == 4) Array.Copy(src.Planes[3], o.Planes[3], n);
        var one = Vector<float>.One;
        Simd.For(n, (s, e) =>
        {
            for (int i = s; i < e; i += Simd.Width)
            {
                var gain = mean / Vector.Max(Simd.Load(low, i), new Vector<float>(1e-3f));
                gain = one + (gain - one) * p.Strength;
                for (int c = 0; c < 3; c++)
                    Simd.Store(Simd.LinearToSrgb(Simd.Clamp(Simd.SrgbToLinear(Simd.Load(src.Planes[c], i)) * gain, 0, 1)), o.Planes[c], i);
            }
        });
        return o;
    }

    /// <summary>Luminance split into difference-of-Gaussian bands, weighted, stretched over the 1st..99th percentile.</summary>
    public static FloatImage Height(FloatImage baseColour, HeightParams p, bool wrap)
    {
        int w = baseColour.Width, h = baseColour.Height, n = w * h;
        var lum = Filters.Luminance(baseColour);
        Simd.For(n, (s, e) => { for (int i = s; i < e; i += Simd.Width) Simd.Store(Simd.LinearToSrgb(Simd.Load(lum, i)), lum, i); }); // perceptual, so dark detail counts
        float[] weights = p.BandWeights ?? [0.25f, 0.5f, 0.8f, 1.0f, 0.8f, 0.4f];
        // Octaves (sigma in texels) and their weights: the fine ones below the reference first, then the reference bands.
        float unit = w / 512f;
        var bands = new List<(float Sigma, float Weight)>();
        for (float s = unit / 2; s >= 0.75f; s /= 2) bands.Insert(0, (s, p.FineWeight));
        for (int b = 0; b < weights.Length; b++) bands.Add((MathF.Pow(2, b) * unit, weights[b]));
        // The blurs are independent of each other: all at once, then the bands summed in order.
        var blurred = new float[bands.Count][];
        Parallel.For(0, bands.Count, b => blurred[b] = Filters.Gaussian(lum, w, h, bands[b].Sigma, wrap));
        var hgt = new float[n];
        float sign = p.Invert ? -1f : 1f;
        Simd.For(n, (s, e) =>
        {
            for (int i = s; i < e; i += Simd.Width)
            {
                var prev = Simd.Load(lum, i);
                var acc = Vector<float>.Zero;
                for (int b = 0; b < bands.Count; b++)
                {
                    var next = Simd.Load(blurred[b], i);
                    acc += (prev - next) * bands[b].Weight;
                    prev = next;
                }
                Simd.Store(acc * sign, hgt, i);
            }
        });
        Filters.PercentileStretch(hgt);
        var o = FloatImage.Plane(w, h);
        o.Planes[0] = hgt;
        return o;
    }

    /// <summary>
    /// Normals from height by the Scharr gradient: n = normalize(-s dh/dx, +s dh/dy, 1) for OpenGL (Y+); DirectX flips y.
    /// Vectors along x where the 3x3 neighbourhood stays inside the row; the first and last columns one by one.
    /// </summary>
    public static FloatImage Normal(FloatImage height, NormalParams p, bool wrap)
    {
        int w = height.Width, h = height.Height;
        var hp = height.Planes[0];
        var o = new FloatImage(w, h, 3);
        float s = p.Strength * (w / 256f), sy = p.DirectX ? -s : s;
        float[] ox = o.Planes[0], oy = o.Planes[1], oz = o.Planes[2];
        int V = Simd.Width;
        var half = new Vector<float>(0.5f);
        Parallel.For(0, h, y =>
        {
            int r0 = (wrap ? (y - 1 + h) % h : Math.Max(0, y - 1)) * w, r1 = y * w, r2 = (wrap ? (y + 1) % h : Math.Min(h - 1, y + 1)) * w;
            void One(int x)
            {
                var (dx, dy) = Filters.Scharr(hp, w, h, x, y, wrap);
                float nx = -s * dx, ny = sy * dy;
                float l = MathF.Sqrt(nx * nx + ny * ny + 1);
                ox[r1 + x] = nx / l * 0.5f + 0.5f; oy[r1 + x] = ny / l * 0.5f + 0.5f; oz[r1 + x] = 1 / l * 0.5f + 0.5f;
            }
            int x = 0;
            if (w > 0) One(x++);
            for (; x + V + 1 <= w; x += V)
            {
                Vector<float> L(int row, int dx) => new Vector<float>(hp, row + x + dx);
                var gx = ((L(r0, 1) - L(r0, -1)) * 3f + (L(r1, 1) - L(r1, -1)) * 10f + (L(r2, 1) - L(r2, -1)) * 3f) / 32f;
                var gy = ((L(r2, -1) - L(r0, -1)) * 3f + (L(r2, 0) - L(r0, 0)) * 10f + (L(r2, 1) - L(r0, 1)) * 3f) / 32f;
                var nx = gx * -s; var ny = gy * sy;
                var inv = Vector<float>.One / Vector.SquareRoot(nx * nx + ny * ny + Vector<float>.One);
                (nx * inv * half + half).CopyTo(ox, r1 + x);
                (ny * inv * half + half).CopyTo(oy, r1 + x);
                (inv * half + half).CopyTo(oz, r1 + x);
            }
            for (; x < w; x++) One(x);
        });
        return o;
    }

    /// <summary>Fast AO: clamp(1 - k * mean over radii of max(0, blur(h) - h)).</summary>
    public static FloatImage AmbientOcclusion(FloatImage height, AoParams p, bool wrap)
    {
        int w = height.Width, h = height.Height, n = w * h;
        var hp = height.Planes[0];
        float[] radii = p.Radii ?? [2f, 4f, 8f, 16f];
        var blurred = new float[radii.Length][];
        Parallel.For(0, radii.Length, k => blurred[k] = Filters.Gaussian(hp, w, h, radii[k] * (w / 512f), wrap));
        var o = FloatImage.Plane(w, h);
        float[] dst = o.Planes[0];
        float scale = p.K / radii.Length;
        Simd.For(n, (s, e) =>
        {
            for (int i = s; i < e; i += Simd.Width)
            {
                var hv = Simd.Load(hp, i);
                var occ = Vector<float>.Zero;
                foreach (var b in blurred) occ += Vector.Max(Vector<float>.Zero, Simd.Load(b, i) - hv);
                var ao = Simd.Clamp(Vector<float>.One - occ * scale, 0, 1);
                Simd.Store(p.Invert ? Vector<float>.One - ao : ao, dst, i);
            }
        });
        return o;
    }

    /// <summary>r0 + a (0.5 - high-pass luminance) + b * local standard deviation.</summary>
    public static FloatImage Roughness(FloatImage baseColour, RoughnessParams p, bool wrap)
    {
        int w = baseColour.Width, h = baseColour.Height, n = w * h;
        var lum = Filters.Luminance(baseColour);
        var sq = new float[n];
        Simd.For(n, (s, e) => { for (int i = s; i < e; i += Simd.Width) { var l = Simd.Load(lum, i); Simd.Store(l * l, sq, i); } });
        float sigma = 2.5f * (w / 512f);
        float[] blur = null!, blurSq = null!;
        Parallel.Invoke(() => blur = Filters.Gaussian(lum, w, h, sigma, wrap), () => blurSq = Filters.Gaussian(sq, w, h, sigma, wrap));
        var o = FloatImage.Plane(w, h);
        float[] dst = o.Planes[0];
        Simd.For(n, (s, e) =>
        {
            for (int i = s; i < e; i += Simd.Width)
            {
                var l = Simd.Load(lum, i); var b = Simd.Load(blur, i);
                // r0 + a (0.5 - (0.5 + l - b)) = r0 - a (l - b)
                var std = Vector.SquareRoot(Vector.Max(Vector<float>.Zero, Simd.Load(blurSq, i) - b * b));
                var r = Simd.Clamp(new Vector<float>(p.R0) - (l - b) * p.A + std * p.B, 0.05f, 1f);
                Simd.Store(p.Invert ? Vector<float>.One - r : r, dst, i);
            }
        });
        return o;
    }
}
