using System.Numerics;

namespace Pbr.Core;

/// <summary>Plane filters. With <c>wrap</c> every filter wraps at the edges (tileable textures); otherwise edges clamp.</summary>
public static class Filters
{
    static int Index(int i, int n, bool wrap) => wrap ? ((i % n) + n) % n : Math.Clamp(i, 0, n - 1);

    public static float SrgbToLinear(float c) => c <= 0.04045f ? c / 12.92f : MathF.Pow((c + 0.055f) / 1.055f, 2.4f);
    public static float LinearToSrgb(float c) => c <= 0.0031308f ? c * 12.92f : 1.055f * MathF.Pow(c, 1 / 2.4f) - 0.055f;

    /// <summary>Rec. 709 luminance in linear light, of an sRGB image.</summary>
    public static float[] Luminance(FloatImage img)
    {
        int n = img.Width * img.Height;
        var l = new float[n];
        float[] r = img.Planes[0], g = img.Planes[1], b = img.Planes[2];
        Simd.For(n, (s, e) =>
        {
            for (int i = s; i < e; i += Simd.Width)
                Simd.Store(Simd.SrgbToLinear(Simd.Load(r, i)) * 0.2126f + Simd.SrgbToLinear(Simd.Load(g, i)) * 0.7152f
                    + Simd.SrgbToLinear(Simd.Load(b, i)) * 0.0722f, l, i);
        });
        return l;
    }

    /// <summary>Sigmas above this use three box passes instead of the exact kernel.</summary>
    public const float BoxThreshold = 4f;

    /// <summary>
    /// Gaussian blur: the exact separable kernel up to <see cref="BoxThreshold"/>, above it three box passes of running sums
    /// (Kovesi's widths), whose cost does not grow with sigma.
    /// </summary>
    public static float[] Gaussian(float[] src, int w, int h, float sigma, bool wrap)
        => sigma > BoxThreshold ? BoxGaussian(src, w, h, sigma, wrap) : ExactGaussian(src, w, h, sigma, wrap);

    /// <summary>
    /// Three box passes per direction. The running sums go down the columns, a vector of neighbouring columns at once; the
    /// horizontal direction is the same on the transposed plane.
    /// </summary>
    public static float[] BoxGaussian(float[] src, int w, int h, float sigma, bool wrap)
    {
        const int n = 3;
        double wIdeal = Math.Sqrt(12 * sigma * sigma / n + 1);
        int wl = (int)Math.Floor(wIdeal); if (wl % 2 == 0) wl--;
        int wu = wl + 2;
        int m = (int)Math.Round((12 * sigma * sigma - n * wl * wl - 4 * n * wl - 3 * n) / (-4.0 * wl - 4));
        var a = (float[])src.Clone();
        var b = new float[src.Length];
        for (int pass = 0; pass < n; pass++) { BoxColumns(a, b, w, h, ((pass < m ? wl : wu) - 1) / 2, wrap); (a, b) = (b, a); }
        Transpose(a, b, w, h); (a, b) = (b, a);
        for (int pass = 0; pass < n; pass++) { BoxColumns(a, b, h, w, ((pass < m ? wl : wu) - 1) / 2, wrap); (a, b) = (b, a); }
        Transpose(a, b, h, w);
        return b;
    }

    /// <summary>A box of radius <paramref name="r"/> down every column: blocks of 64 columns per task, one vector of columns per running sum.</summary>
    static void BoxColumns(float[] src, float[] dst, int w, int h, int r, bool wrap)
    {
        const int Block = 64;
        int V = Simd.Width;
        var inv = new Vector<float>(1f / (2 * r + 1));
        Parallel.For(0, (w + Block - 1) / Block, bi =>
        {
            int x0 = bi * Block, x1 = Math.Min(w, x0 + Block);
            int vx1 = x0 + (x1 - x0) / V * V; // vector columns; the rest (an odd width's end) one by one
            int lanes = (vx1 - x0) / V;
            Span<Vector<float>> acc = stackalloc Vector<float>[Block];
            for (int k = 0; k < lanes; k++)
            {
                var s = Vector<float>.Zero;
                for (int i = -r; i <= r; i++) s += new Vector<float>(src, Index(i, h, wrap) * w + x0 + k * V);
                acc[k] = s;
            }
            for (int y = 0; y < h; y++)
            {
                int row = y * w, add = Index(y + r + 1, h, wrap) * w, sub = Index(y - r, h, wrap) * w;
                for (int k = 0; k < lanes; k++)
                {
                    int x = x0 + k * V;
                    (acc[k] * inv).CopyTo(dst, row + x);
                    acc[k] += new Vector<float>(src, add + x) - new Vector<float>(src, sub + x);
                }
            }
            float sinv = 1f / (2 * r + 1);
            for (int x = vx1; x < x1; x++)
            {
                float s = 0;
                for (int i = -r; i <= r; i++) s += src[Index(i, h, wrap) * w + x];
                for (int y = 0; y < h; y++)
                {
                    dst[y * w + x] = s * sinv;
                    s += src[Index(y + r + 1, h, wrap) * w + x] - src[Index(y - r, h, wrap) * w + x];
                }
            }
        });
    }

    static void Transpose(float[] src, float[] dst, int w, int h)
    {
        const int B = 64;
        Parallel.For(0, (h + B - 1) / B, by =>
        {
            for (int bx = 0; bx < w; bx += B)
                for (int y = by * B; y < Math.Min(h, by * B + B); y++)
                    for (int x = bx; x < Math.Min(w, bx + B); x++)
                        dst[x * h + y] = src[y * w + x];
        });
    }

    /// <summary>Separable Gaussian blur, kernel radius 3 sigma; both passes vectorised across x.</summary>
    public static float[] ExactGaussian(float[] src, int w, int h, float sigma, bool wrap)
    {
        if (sigma < 0.3f) return (float[])src.Clone();
        int r = (int)MathF.Ceiling(sigma * 3);
        var k = new float[2 * r + 1];
        float sum = 0;
        for (int i = -r; i <= r; i++) { k[i + r] = MathF.Exp(-i * i / (2 * sigma * sigma)); sum += k[i + r]; }
        for (int i = 0; i < k.Length; i++) k[i] /= sum;
        int V = Simd.Width;

        var tmp = new float[src.Length];
        var dst = new float[src.Length];
        // Horizontal: vectors where the whole kernel stays inside the row, the edges one by one (wrapped or clamped).
        Parallel.For(0, h, y =>
        {
            int row = y * w;
            int x = 0;
            for (; x < Math.Min(r, w); x++) tmp[row + x] = Tap(src, row, w, x, k, r, wrap);
            for (; x + V + r <= w; x += V)
            {
                var acc = Vector<float>.Zero;
                for (int t = 0; t < k.Length; t++) acc += new Vector<float>(src, row + x - r + t) * k[t];
                acc.CopyTo(tmp, row + x);
            }
            for (; x < w; x++) tmp[row + x] = Tap(src, row, w, x, k, r, wrap);
        });
        // Vertical: every row a weighted sum of whole rows, vectors along x.
        Parallel.For(0, h, y =>
        {
            Span<int> rows = stackalloc int[k.Length];
            for (int t = 0; t < k.Length; t++) rows[t] = Index(y + t - r, h, wrap) * w;
            int o = y * w, x = 0;
            for (; x + V <= w; x += V)
            {
                var acc = Vector<float>.Zero;
                for (int t = 0; t < k.Length; t++) acc += new Vector<float>(tmp, rows[t] + x) * k[t];
                acc.CopyTo(dst, o + x);
            }
            for (; x < w; x++)
            {
                float acc = 0;
                for (int t = 0; t < k.Length; t++) acc += tmp[rows[t] + x] * k[t];
                dst[o + x] = acc;
            }
        });
        return dst;
    }

    static float Tap(float[] src, int row, int w, int x, float[] k, int r, bool wrap)
    {
        float acc = 0;
        for (int t = 0; t < k.Length; t++) acc += src[row + Index(x - r + t, w, wrap)] * k[t];
        return acc;
    }

    /// <summary>
    /// Stretches the given low..high percentiles to 0..1. The percentiles are exact order statistics, found without sorting:
    /// a histogram of 65,536 bins finds the bin that holds each, and only that bin's values are sorted.
    /// </summary>
    public static void PercentileStretch(float[] p, float lowPct = 0.01f, float highPct = 0.99f)
    {
        int n = p.Length;
        int kLo = (int)(lowPct * (n - 1)), kHi = (int)(highPct * (n - 1));
        // min and max
        float min = float.MaxValue, max = float.MinValue;
        object gate = new();
        Simd.For(n, (s, e) =>
        {
            var vmin = new Vector<float>(float.MaxValue); var vmax = new Vector<float>(float.MinValue);
            int i = s;
            for (; i + Simd.Width <= e; i += Simd.Width) { var v = new Vector<float>(p, i); vmin = Vector.Min(vmin, v); vmax = Vector.Max(vmax, v); }
            float lmin = float.MaxValue, lmax = float.MinValue;
            for (int j = 0; j < Simd.Width; j++) { lmin = Math.Min(lmin, vmin[j]); lmax = Math.Max(lmax, vmax[j]); }
            for (; i < e; i++) { lmin = Math.Min(lmin, p[i]); lmax = Math.Max(lmax, p[i]); }
            lock (gate) { min = Math.Min(min, lmin); max = Math.Max(max, lmax); }
        });
        float lo = min, hi = max;
        if (max > min)
        {
            const int Bins = 1 << 16;
            float scale = Bins / (max - min);
            int Bin(float v) => Math.Min(Bins - 1, (int)((v - min) * scale));
            var hist = new int[Bins];
            Parallel.For(0, (n + 65535) / 65536, () => new int[Bins], (c, _, local) =>
            {
                for (int i = c * 65536, e = Math.Min(n, i + 65536); i < e; i++) local[Bin(p[i])]++;
                return local;
            }, local => { lock (hist) for (int b = 0; b < Bins; b++) hist[b] += local[b]; });
            float Select(int k)
            {
                int b = 0, before = 0;
                while (before + hist[b] <= k) before += hist[b++];
                var inBin = new List<float>(hist[b]);
                for (int i = 0; i < n; i++) if (Bin(p[i]) == b) inBin.Add(p[i]);
                inBin.Sort();
                return inBin[k - before];
            }
            lo = Select(kLo); hi = Select(kHi);
        }
        var vlo = new Vector<float>(lo);
        var vspan = new Vector<float>(Math.Max(hi - lo, 1e-6f));
        Simd.For(n, (s, e) =>
        {
            for (int i = s; i < e; i += Simd.Width) Simd.Store(Simd.Clamp((Simd.Load(p, i) - vlo) / vspan, 0, 1), p, i);
        });
    }

    /// <summary>Samples a plane with the Scharr operator; returns d/dx and d/dy (y pointing down).</summary>
    public static (float dx, float dy) Scharr(float[] p, int w, int h, int x, int y, bool wrap)
    {
        float At(int xx, int yy) => p[Index(yy, h, wrap) * w + Index(xx, w, wrap)];
        float dx = (3 * (At(x + 1, y - 1) - At(x - 1, y - 1)) + 10 * (At(x + 1, y) - At(x - 1, y)) + 3 * (At(x + 1, y + 1) - At(x - 1, y + 1))) / 32f;
        float dy = (3 * (At(x - 1, y + 1) - At(x - 1, y - 1)) + 10 * (At(x, y + 1) - At(x, y - 1)) + 3 * (At(x + 1, y + 1) - At(x + 1, y - 1))) / 32f;
        return (dx, dy);
    }

    static double Lanczos(double x, int a)
    {
        if (x == 0) return 1;
        if (Math.Abs(x) >= a) return 0;
        double px = Math.PI * x;
        return a * Math.Sin(px) * Math.Sin(px / a) / (px * px);
    }

    /// <summary>Lanczos-3 resize of every plane. sRGB colour is resized in linear light; alpha on its own.</summary>
    public static FloatImage ResizeLanczos(FloatImage src, int nw, int nh, bool wrap = false)
    {
        var o = new FloatImage(nw, nh, src.Channels, src.Srgb);
        for (int c = 0; c < src.Channels; c++)
        {
            bool lin = src.Srgb && c < 3;
            var p = lin ? src.Planes[c].Select(SrgbToLinear).ToArray() : src.Planes[c];
            var r = ResizePlane(p, src.Width, src.Height, nw, nh, wrap);
            if (lin) for (int i = 0; i < r.Length; i++) r[i] = LinearToSrgb(Math.Clamp(r[i], 0, 1));
            else for (int i = 0; i < r.Length; i++) r[i] = Math.Clamp(r[i], 0, 1);
            o.Planes[c] = r;
        }
        return o;
    }

    public static FloatImage ResizeNearest(FloatImage src, int nw, int nh)
    {
        var o = new FloatImage(nw, nh, src.Channels, src.Srgb);
        for (int c = 0; c < src.Channels; c++)
            for (int y = 0; y < nh; y++)
                for (int x = 0; x < nw; x++)
                    o.Planes[c][y * nw + x] = src.Planes[c][(y * src.Height / nh) * src.Width + x * src.Width / nw];
        return o;
    }

    static float[] ResizePlane(float[] p, int w, int h, int nw, int nh, bool wrap)
    {
        const int a = 3;
        var tmp = new float[nw * h];
        double sx = (double)w / nw, sy = (double)h / nh;
        Parallel.For(0, h, y =>
        {
            for (int x = 0; x < nw; x++)
            {
                double cx = (x + 0.5) * sx - 0.5, acc = 0, ws = 0;
                for (int i = (int)Math.Floor(cx) - a + 1; i <= (int)Math.Floor(cx) + a; i++)
                {
                    double k = Lanczos(cx - i, a); acc += k * p[y * w + Index(i, w, wrap)]; ws += k;
                }
                tmp[y * nw + x] = (float)(acc / ws);
            }
        });
        var o = new float[nw * nh];
        Parallel.For(0, nh, y =>
        {
            double cy = (y + 0.5) * sy - 0.5;
            for (int x = 0; x < nw; x++)
            {
                double acc = 0, ws = 0;
                for (int i = (int)Math.Floor(cy) - a + 1; i <= (int)Math.Floor(cy) + a; i++)
                {
                    double k = Lanczos(cy - i, a); acc += k * tmp[Index(i, h, wrap) * nw + x]; ws += k;
                }
                o[y * nw + x] = (float)(acc / ws);
            }
        });
        return o;
    }
}
