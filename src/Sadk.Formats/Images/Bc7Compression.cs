using System.Numerics;

namespace Sadk.Formats.Images;

/// <summary>
/// What the BC7 encoder minimises: the squared difference of each channel times its weight (integers, default 1).
/// A colour map whose alpha must stay exact raises <c>Alpha</c>. <c>ClearColourPercent</c> scales the colour weights
/// of texels whose alpha is 0: 100 treats them like every other texel (the default), less lets the colours of
/// visible texels win over the colour of invisible ones.
/// </summary>
public readonly record struct Bc7Weights(int Red = 1, int Green = 1, int Blue = 1, int Alpha = 1, int ClearColourPercent = 100)
{
    /// <summary>
    /// Equal weights for the four channels, clear texels like the others (<c>new Bc7Weights()</c> of a struct is all zeros).
    /// </summary>
    public static Bc7Weights Default => new(1, 1, 1, 1, 100);
}

/// <summary>
/// BC7 (BPTC, DXGI_FORMAT_BC7_UNORM) for 8-bit RGBA, written from the format's published layout (Khronos Data
/// Format Specification, "BPTC Compressed Texture Image Formats"; Direct3D 11 functional specification). The encoder
/// writes three modes, which together cover what the remake needs:
/// <list type="bullet">
/// <item><description>mode 6: one subset, RGBA end points of 7 bits plus a p-bit each, 4-bit indices (16 steps), the
/// workhorse for colour maps and for blocks whose alpha is the same everywhere or varies with the colour;</description></item>
/// <item><description>mode 5: one subset, RGB end points of 7 bits with 2-bit indices and a separate alpha channel
/// with 8-bit end points and its own 2-bit indices, which holds blocks of an exact 0 and 255 alpha (BC1's one-bit
/// alpha) at any colour;</description></item>
/// <item><description>mode 7: two subsets (one of the 64 partitions) of RGBA end points of 5 bits plus a p-bit with 2-bit
/// indices, tried when a block's alpha varies and the other two leave an error: it holds a block whose transparent
/// texels are black next to opaque texels of several colours (BC1's three-colour blocks).</description></item>
/// </list>
/// Per block the modes are fitted (principal axis of the texels, then rounds of least squares on the end points
/// with the indices re-chosen each time) and the one with the smallest weighted squared error is written (mode 7 only for the best three partitions by a cheap measure). The output
/// depends only on the input texels: single-threaded per block, integer error sums, no dependence on thread order, so
/// the same input gives the same bytes on every run. The decoder reads modes 5, 6 and 7 (what the encoder writes) and
/// throws <see cref="NotSupportedException"/> for the others.
/// </summary>
public static class Bc7Compression
{
    /// <summary>
    /// Mode 7 is tried only when the better of modes 5 and 6 leaves more than this weighted squared error (an RMS of about 3
    /// per colour channel over the block at weight 1: 16 texels x 3 channels x 100 x 3²).
    /// </summary>
    const long Mode7Threshold = 16 * 3 * 100 * 9;

    // Interpolation weights of BC7 (out of 64) for 2-, 3- and 4-bit indices.
    static readonly int[] Weights2 = { 0, 21, 43, 64 };
    static readonly int[] Weights4 = { 0, 4, 9, 13, 17, 21, 26, 30, 34, 38, 43, 47, 51, 55, 60, 64 };

    static int Lerp(int a, int b, int w) => ((64 - w) * a + w * b + 32) >> 6;

    /// <summary>
    /// <c>image</c> as BC7: 16 bytes per 4 x 4 block, rows of blocks top to bottom. A side that is not a multiple of
    /// four repeats its last texels into the block.
    /// </summary>
    public static byte[] Encode(RgbaImage image, Bc7Weights? weightsOrNull = null)
    {
        var weights = weightsOrNull ?? Bc7Weights.Default;
        int bw = Math.Max(1, (image.Width + 3) / 4), bh = Math.Max(1, (image.Height + 3) / 4);
        var output = new byte[bw * bh * 16];
        void Row(int by)
        {
            Span<int> px = stackalloc int[64];
            for (int bx = 0; bx < bw; bx++)
            {
                GatherBlock(image, bx, by, px);
                EncodeBlock(px, weights, output.AsSpan((by * bw + bx) * 16, 16));
            }
        }
        if (bw * bh >= 2048) Parallel.For(0, bh, Row);
        else for (int by = 0; by < bh; by++) Row(by);
        return output;
    }

    /// <summary>
    /// One 4 x 4 block of <c>image</c> as 16 x (R, G, B, A); texels beyond the picture repeat the last row or column.
    /// </summary>
    internal static void GatherBlock(RgbaImage image, int bx, int by, Span<int> px)
    {
        var p = image.Pixels;
        for (int y = 0; y < 4; y++)
            for (int x = 0; x < 4; x++)
            {
                int sx = Math.Min(bx * 4 + x, image.Width - 1), sy = Math.Min(by * 4 + y, image.Height - 1);
                int s = (sy * image.Width + sx) * 4, d = (y * 4 + x) * 4;
                for (int c = 0; c < 4; c++) px[d + c] = p[s + c];
            }
    }

    /// <summary>
    /// Encodes the 16 texels <c>px</c> (R, G, B, A each) into <c>dst</c> (16 bytes) with the better of modes 6 and 5.
    /// </summary>
    public static void EncodeBlock(ReadOnlySpan<int> px, Bc7Weights weights, Span<byte> dst)
    {
        Span<int> tw = stackalloc int[64];
        TexelWeights(px, weights, tw);
        Span<byte> a = stackalloc byte[16], b = stackalloc byte[16];
        long e6 = EncodeMode6(px, tw, a);
        if (e6 == 0)
        {
            a.CopyTo(dst);
            return;
        }
        long e5 = EncodeMode5(px, tw, b);
        if (e5 < e6) { e6 = e5; b.CopyTo(a); }
        bool alphaVaries = false;
        for (int i = 1; i < 16; i++) alphaVaries |= px[i * 4 + 3] != px[3];
        if (e6 > Mode7Threshold && alphaVaries)
        {
            Span<byte> c = stackalloc byte[16];
            if (EncodeMode7(px, tw, c) < e6) c.CopyTo(a);
        }
        a.CopyTo(dst);
    }

    /// <summary>
    /// The weighted squared error of <c>EncodeBlock</c>'s two modes for the texels; for tests and tuning.
    /// </summary>
    internal static (long Mode6, long Mode5) ModeErrors(ReadOnlySpan<int> px, Bc7Weights weights)
    {
        Span<int> tw = stackalloc int[64];
        TexelWeights(px, weights, tw);
        Span<byte> t = stackalloc byte[16];
        return (EncodeMode6(px, tw, t), EncodeMode5(px, tw, t));
    }

    /// <summary>
    /// The weight of every channel of every texel: the channel's weight times 100, the colour channels of a texel with
    /// alpha 0 times the clear-colour percentage instead.
    /// </summary>
    static void TexelWeights(ReadOnlySpan<int> px, Bc7Weights w, Span<int> tw)
    {
        for (int i = 0; i < 16; i++)
        {
            int colour = px[i * 4 + 3] == 0 ? w.ClearColourPercent : 100;
            tw[i * 4] = w.Red * colour;
            tw[i * 4 + 1] = w.Green * colour;
            tw[i * 4 + 2] = w.Blue * colour;
            tw[i * 4 + 3] = w.Alpha * 100;
        }
    }

    // ---- the fit shared by both modes -------------------------------------------------------------------------

    enum Quant { Bits7PBit, Bits5PBit, Bits7, Bits8 }

    /// <summary>
    /// Fits the end points of one subset: <c>ch</c> are the channels it covers (indices into px), <c>levels</c> 4 or
    /// 16. Returns the weighted squared error and leaves the end points (as the 8-bit values the decoder expands them
    /// to, each endpoint's p-bit being the lowest bit for <c>Bits7PBit</c>) in e0, e1 and the indices in idx.
    /// </summary>
    static long Fit(ReadOnlySpan<int> px, ReadOnlySpan<int> ch, ReadOnlySpan<int> tw, Quant quant, int levels,
                    Span<int> e0, Span<int> e1, Span<int> idx)
    {
        int d = ch.Length;
        var table = levels == 4 ? Weights2 : Weights4;
        Span<double> pts = stackalloc double[16 * 4];
        Span<double> mean = stackalloc double[4];
        Span<double> m = stackalloc double[16];
        double msum = 0;
        for (int i = 0; i < 16; i++)
        {
            for (int k = 0; k < d; k++) m[i] += tw[i * 4 + ch[k]];
            m[i] /= d;
            msum += m[i];
        }
        if (msum <= 0)
        {
            for (int i = 0; i < 16; i++) m[i] = 1;
            msum = 16;
        }
        for (int i = 0; i < 16; i++)
            for (int k = 0; k < d; k++)
            {
                double v = px[i * 4 + ch[k]];
                pts[i * 4 + k] = v;
                mean[k] += v * m[i] / msum;
            }

        // Principal axis of the texels (power iteration from the widest channel), texels counted by weight.
        Span<double> cov = stackalloc double[16];
        for (int i = 0; i < 16; i++)
            for (int j = 0; j < d; j++)
                for (int k = 0; k < d; k++)
                    cov[j * 4 + k] += m[i] * (pts[i * 4 + j] - mean[j]) * (pts[i * 4 + k] - mean[k]);
        Span<double> axis = stackalloc double[4];
        int widest = 0;
        for (int k = 1; k < d; k++) if (cov[k * 4 + k] > cov[widest * 4 + widest]) widest = k;
        for (int k = 0; k < d; k++) axis[k] = cov[k * 4 + widest];
        if (d > 1)
        {
            Span<double> next = stackalloc double[4];
            for (int it = 0; it < 12; it++)
            {
                double norm = 0;
                for (int j = 0; j < d; j++)
                {
                    double s = 0;
                    for (int k = 0; k < d; k++) s += cov[j * 4 + k] * axis[k];
                    next[j] = s;
                    norm += s * s;
                }
                if (norm < 1e-12) break;
                norm = Math.Sqrt(norm);
                for (int j = 0; j < d; j++) axis[j] = next[j] / norm;
            }
        }
        else axis[0] = 1;
        double tmin = double.MaxValue, tmax = double.MinValue;
        for (int i = 0; i < 16; i++)
        {
            if (m[i] <= 0) continue;
            double t = 0;
            for (int k = 0; k < d; k++) t += (pts[i * 4 + k] - mean[k]) * axis[k];
            tmin = Math.Min(tmin, t);
            tmax = Math.Max(tmax, t);
        }
        Span<double> lo = stackalloc double[4], hi = stackalloc double[4];
        for (int k = 0; k < d; k++)
        {
            lo[k] = Math.Clamp(mean[k] + axis[k] * tmin, 0, 255);
            hi[k] = Math.Clamp(mean[k] + axis[k] * tmax, 0, 255);
        }

        Span<double> cw = stackalloc double[4];
        for (int k = 0; k < d; k++)
            for (int i = 0; i < 16; i++) cw[k] += tw[i * 4 + ch[k]];
        long best = long.MaxValue;
        Span<int> q0 = stackalloc int[4], q1 = stackalloc int[4], cur = stackalloc int[16];
        bool stop = false;
        for (int round = 0; round < 5; round++)
        {
            Quantize(lo, d, quant, cw, q0);
            Quantize(hi, d, quant, cw, q1);
            long err = Assign(pts, d, ch, tw, table, levels, q0, q1, cur);
            if (err < best)
            {
                best = err;
                q0[..d].CopyTo(e0);
                q1[..d].CopyTo(e1);
                cur.CopyTo(idx);
                if (err == 0) break;
            }
            // Least squares on the end points for the chosen indices, channel by channel, texels counted by weight.
            for (int k = 0; k < d; k++)
            {
                double aa = 0, bb = 0, ab = 0, ap = 0, bp = 0;
                for (int i = 0; i < 16; i++)
                {
                    double w = table[cur[i]] / 64.0, mi = tw[i * 4 + ch[k]];
                    aa += mi * (1 - w) * (1 - w);
                    bb += mi * w * w;
                    ab += mi * (1 - w) * w;
                    ap += mi * (1 - w) * pts[i * 4 + k];
                    bp += mi * w * pts[i * 4 + k];
                }
                double det = aa * bb - ab * ab;
                if (det < 1e-6 * (aa + bb + 1)) { stop = true; break; }
                lo[k] = Math.Clamp((bb * ap - ab * bp) / det, 0, 255);
                hi[k] = Math.Clamp((aa * bp - ab * ap) / det, 0, 255);
            }
            if (stop) break;
        }
        return best;
    }

    static int Expand7(int q) => q << 1 | q >> 6;

    /// <summary>
    /// The end point <c>v</c> as the 8-bit values the decoder will see. With a p-bit the lowest bit is shared by all
    /// channels and chosen to leave the smaller weighted squared distance (<c>cw</c>: the weight of each channel).
    /// </summary>
    static void Quantize(ReadOnlySpan<double> v, int d, Quant quant, ReadOnlySpan<double> cw, Span<int> o)
    {
        switch (quant)
        {
            case Quant.Bits8:
                for (int k = 0; k < d; k++) o[k] = (int)Math.Clamp(Math.Floor(v[k] + 0.5), 0, 255);
                break;
            case Quant.Bits7:
                for (int k = 0; k < d; k++)
                {
                    int q = (int)Math.Clamp(Math.Floor(v[k] * 127 / 255 + 0.5), 0, 127);
                    int bestQ = q;
                    double bestD = Math.Abs(Expand7(q) - v[k]);
                    for (int n = Math.Max(0, q - 1); n <= Math.Min(127, q + 1); n++)
                    {
                        double dist = Math.Abs(Expand7(n) - v[k]);
                        if (dist < bestD) { bestD = dist; bestQ = n; }
                    }
                    o[k] = Expand7(bestQ);
                }
                break;
            case Quant.Bits5PBit: // five bits and a shared p-bit: six bits, expanded to eight as (v << 2) | (v >> 4)
            {
                double best5 = double.MaxValue;
                Span<int> t5 = stackalloc int[4];
                for (int p = 0; p < 2; p++)
                {
                    double err = 0;
                    for (int k = 0; k < d; k++)
                    {
                        int q0 = (int)Math.Clamp(Math.Floor(v[k] * 63 / 255 / 2), 0, 31);
                        double bd = double.MaxValue;
                        for (int q = Math.Max(0, q0 - 1); q <= Math.Min(31, q0 + 1); q++)
                        {
                            int v6 = q << 1 | p, e = v6 << 2 | v6 >> 4;
                            double dist = Math.Abs(e - v[k]);
                            if (dist < bd) { bd = dist; t5[k] = e; }
                        }
                        err += cw[k] * bd * bd;
                    }
                    if (err < best5)
                    {
                        best5 = err;
                        t5[..d].CopyTo(o);
                    }
                }
                break;
            }
            default:
                double bestErr = double.MaxValue;
                Span<int> t = stackalloc int[4];
                for (int p = 0; p < 2; p++)
                {
                    double err = 0;
                    for (int k = 0; k < d; k++)
                    {
                        int q = (int)Math.Clamp(Math.Floor((v[k] - p) / 2 + 0.5), 0, 127);
                        t[k] = q << 1 | p;
                        err += cw[k] * (t[k] - v[k]) * (t[k] - v[k]);
                    }
                    if (err < bestErr)
                    {
                        bestErr = err;
                        t[..d].CopyTo(o);
                    }
                }
                break;
        }
    }

    /// <summary>
    /// The nearest palette entry per texel (by projection on the end points' line, then the exact weighted error of
    /// the entry and its two neighbours); returns the total error.
    /// </summary>
    static long Assign(ReadOnlySpan<double> pts, int d, ReadOnlySpan<int> ch, ReadOnlySpan<int> tw, int[] table, int levels,
                       ReadOnlySpan<int> q0, ReadOnlySpan<int> q1, Span<int> idx)
    {
        Span<int> pal = stackalloc int[16 * 4];
        for (int l = 0; l < levels; l++)
            for (int k = 0; k < d; k++) pal[l * 4 + k] = Lerp(q0[k], q1[k], table[l]);
        double denom = 0;
        for (int k = 0; k < d; k++) denom += (double)(q1[k] - q0[k]) * (q1[k] - q0[k]);
        long total = 0;
        for (int i = 0; i < 16; i++)
        {
            int guess = 0;
            if (denom > 0)
            {
                double t = 0;
                for (int k = 0; k < d; k++) t += (pts[i * 4 + k] - q0[k]) * (q1[k] - q0[k]);
                guess = (int)Math.Clamp(Math.Floor(t / denom * (levels - 1) + 0.5), 0, levels - 1);
            }
            long bestE = long.MaxValue;
            int bestL = guess;
            for (int l = Math.Max(0, guess - 1); l <= Math.Min(levels - 1, guess + 1); l++)
            {
                long e = 0;
                for (int k = 0; k < d; k++)
                {
                    long diff = (long)pts[i * 4 + k] - pal[l * 4 + k];
                    e += tw[i * 4 + ch[k]] * diff * diff;
                }
                if (e < bestE) { bestE = e; bestL = l; }
            }
            idx[i] = bestL;
            total += bestE;
        }
        return total;
    }

    // ---- mode 6 ----------------------------------------------------------------------------------------------

    static long EncodeMode6(ReadOnlySpan<int> px, ReadOnlySpan<int> tw, Span<byte> dst)
    {
        Span<int> e0 = stackalloc int[4], e1 = stackalloc int[4], idx = stackalloc int[16];
        long err = Fit(px, stackalloc int[] { 0, 1, 2, 3 }, tw, Quant.Bits7PBit, 16, e0, e1, idx);
        if (idx[0] >= 8) // the anchor texel's index has its top bit implied 0: swap the end points
        {
            for (int k = 0; k < 4; k++) (e0[k], e1[k]) = (e1[k], e0[k]);
            for (int i = 0; i < 16; i++) idx[i] = 15 - idx[i];
        }
        dst.Clear();
        int pos = 0;
        Put(dst, ref pos, 1 << 6, 7);
        for (int c = 0; c < 4; c++)
        {
            Put(dst, ref pos, (uint)e0[c] >> 1, 7);
            Put(dst, ref pos, (uint)e1[c] >> 1, 7);
        }
        Put(dst, ref pos, (uint)e0[0] & 1, 1);
        Put(dst, ref pos, (uint)e1[0] & 1, 1);
        for (int i = 0; i < 16; i++) Put(dst, ref pos, (uint)idx[i], i == 0 ? 3 : 4);
        return err;
    }

    // ---- mode 5 (rotation 0) -----------------------------------------------------------------------------------

    static long EncodeMode5(ReadOnlySpan<int> px, ReadOnlySpan<int> tw, Span<byte> dst)
    {
        Span<int> c0 = stackalloc int[4], c1 = stackalloc int[4], ci = stackalloc int[16];
        Span<int> a0 = stackalloc int[4], a1 = stackalloc int[4], ai = stackalloc int[16];
        long err = Fit(px, stackalloc int[] { 0, 1, 2 }, tw, Quant.Bits7, 4, c0, c1, ci);
        err += Fit(px, stackalloc int[] { 3 }, tw, Quant.Bits8, 4, a0, a1, ai);
        if (ci[0] >= 2)
        {
            for (int k = 0; k < 3; k++) (c0[k], c1[k]) = (c1[k], c0[k]);
            for (int i = 0; i < 16; i++) ci[i] = 3 - ci[i];
        }
        if (ai[0] >= 2)
        {
            (a0[0], a1[0]) = (a1[0], a0[0]);
            for (int i = 0; i < 16; i++) ai[i] = 3 - ai[i];
        }
        dst.Clear();
        int pos = 0;
        Put(dst, ref pos, 1 << 5, 6);
        Put(dst, ref pos, 0, 2); // rotation
        for (int c = 0; c < 3; c++)
        {
            Put(dst, ref pos, (uint)c0[c] >> 1, 7);
            Put(dst, ref pos, (uint)c1[c] >> 1, 7);
        }
        Put(dst, ref pos, (uint)a0[0], 8);
        Put(dst, ref pos, (uint)a1[0], 8);
        for (int i = 0; i < 16; i++) Put(dst, ref pos, (uint)ci[i], i == 0 ? 1 : 2);
        for (int i = 0; i < 16; i++) Put(dst, ref pos, (uint)ai[i], i == 0 ? 1 : 2);
        return err;
    }



    // ---- mode 7 (two subsets of RGBA, 5 bits and a p-bit per end point) -----------------------------------------------

    /// <summary>
    /// Tries the partitions whose two subsets fit the texels' colours and alpha best by a cheap measure (the weighted
    /// variance of each subset) and writes the best fitted one; returns its error.
    /// </summary>
    static long EncodeMode7(ReadOnlySpan<int> px, ReadOnlySpan<int> tw, Span<byte> dst)
    {
        const int Tries = 6;
        Span<long> cost = stackalloc long[64];
        Span<long> sumw = stackalloc long[8], sumsq = stackalloc long[8];
        for (int part = 0; part < 64; part++)
        {
            var map = Bc7Tables.Partition2[part];
            long sq = 0;
            sumw.Clear(); sumsq.Clear();
            for (int i = 0; i < 16; i++)
            {
                int sub = map[i];
                for (int c = 0; c < 4; c++)
                {
                    long w = tw[i * 4 + c], v = px[i * 4 + c];
                    sumw[sub * 4 + c] += w * v;
                    sumsq[sub * 4 + c] += w * v * v;
                }
            }
            // The weighted sum of squares around each subset's per-channel mean (per-channel weights differ per texel, so
            // this is the measure of how well one colour per subset would do).
            for (int sub = 0; sub < 2; sub++)
                for (int c = 0; c < 4; c++)
                {
                    long wc = 0;
                    for (int i = 0; i < 16; i++) if (map[i] == sub) wc += tw[i * 4 + c];
                    if (wc > 0) sq += sumsq[sub * 4 + c] - sumw[sub * 4 + c] * sumw[sub * 4 + c] / wc;
                }
            cost[part] = sq;
        }
        Span<int> chosen = stackalloc int[Tries];
        for (int t = 0; t < Tries; t++)
        {
            int best = -1;
            for (int part = 0; part < 64; part++)
            {
                bool taken = false;
                for (int u = 0; u < t; u++) taken |= chosen[u] == part;
                if (!taken && (best < 0 || cost[part] < cost[best])) best = part;
            }
            chosen[t] = best;
        }
        long bestErr = long.MaxValue;
        Span<int> e0 = stackalloc int[8], e1 = stackalloc int[8], idx = stackalloc int[16], subTw = stackalloc int[64];
        Span<int> be = stackalloc int[16], bi = stackalloc int[16];
        int bestPart = 0;
        Span<int> ch = stackalloc int[] { 0, 1, 2, 3 };
        Span<int> cand = stackalloc int[16], candIdx = stackalloc int[16];
        Span<int> a = stackalloc int[4], b = stackalloc int[4], ix = stackalloc int[16];
        for (int t = 0; t < Tries; t++)
        {
            int part = chosen[t];
            var map = Bc7Tables.Partition2[part];
            long err = 0;
            for (int sub = 0; sub < 2; sub++)
            {
                for (int i = 0; i < 16; i++)
                    for (int c = 0; c < 4; c++) subTw[i * 4 + c] = map[i] == sub ? tw[i * 4 + c] : 0;
                err += Fit(px, ch, subTw, Quant.Bits5PBit, 4, a, b, ix);
                int anchor = sub == 0 ? 0 : Bc7Tables.Anchor2[part];
                if (ix[anchor] >= 2)
                {
                    for (int k = 0; k < 4; k++) (a[k], b[k]) = (b[k], a[k]);
                    for (int i = 0; i < 16; i++) ix[i] = 3 - ix[i];
                }
                for (int k = 0; k < 4; k++) { cand[sub * 8 + k] = a[k]; cand[sub * 8 + 4 + k] = b[k]; }
                for (int i = 0; i < 16; i++) if (map[i] == sub) candIdx[i] = ix[i];
            }
            if (err < bestErr)
            {
                bestErr = err;
                bestPart = part;
                cand.CopyTo(be);
                candIdx.CopyTo(bi);
            }
            if (err == 0) break;
        }
        dst.Clear();
        int pos = 0;
        Put(dst, ref pos, 1 << 7, 8);
        Put(dst, ref pos, (uint)bestPart, 6);
        for (int c = 0; c < 4; c++)
            for (int ep = 0; ep < 4; ep++) // subset 0 end points 0 and 1, subset 1 end points 0 and 1
            {
                int e = be[(ep >> 1) * 8 + (ep & 1) * 4 + c];
                Put(dst, ref pos, (uint)(e >> 3), 5); // the 6-bit value is e >> 2; its top five bits
            }
        for (int ep = 0; ep < 4; ep++) Put(dst, ref pos, (uint)(be[(ep >> 1) * 8 + (ep & 1) * 4] >> 2 & 1), 1);
        int anchor1 = Bc7Tables.Anchor2[bestPart];
        for (int i = 0; i < 16; i++) Put(dst, ref pos, (uint)bi[i], i == 0 || i == anchor1 ? 1 : 2);
        return bestErr;
    }

    static void Put(Span<byte> dst, ref int pos, uint value, int bits)
    {
        for (int i = 0; i < bits; i++, pos++)
            if ((value >> i & 1) != 0) dst[pos >> 3] |= (byte)(1 << (pos & 7));
    }

    static uint Get(ReadOnlySpan<byte> src, ref int pos, int bits)
    {
        uint v = 0;
        for (int i = 0; i < bits; i++, pos++)
            v |= (uint)(src[pos >> 3] >> (pos & 7) & 1) << i;
        return v;
    }

    // ---- decoder -------------------------------------------------------------------------------------------------

    /// <summary>
    /// BC7 blocks of modes 5 and 6 (what <see cref="Encode"/> writes, rotation 0 to 3) to RGBA.
    /// </summary>
    public static RgbaImage Decode(ReadOnlySpan<byte> data, int width, int height)
    {
        int bw = Math.Max(1, (width + 3) / 4), bh = Math.Max(1, (height + 3) / 4);
        if (data.Length < bw * bh * 16) throw new InvalidDataException($"BC7 data of {data.Length} bytes for {width} x {height}");
        var img = new RgbaImage(width, height);
        Span<int> px = stackalloc int[64];
        for (int by = 0; by < bh; by++)
            for (int bx = 0; bx < bw; bx++)
            {
                DecodeBlock(data.Slice((by * bw + bx) * 16, 16), px);
                for (int y = 0; y < 4 && by * 4 + y < height; y++)
                    for (int x = 0; x < 4 && bx * 4 + x < width; x++)
                        for (int c = 0; c < 4; c++)
                            img.Pixels[((by * 4 + y) * width + bx * 4 + x) * 4 + c] = (byte)px[(y * 4 + x) * 4 + c];
            }
        return img;
    }

    /// <summary>
    /// One block of mode 5 or 6 as 16 x (R, G, B, A).
    /// </summary>
    public static void DecodeBlock(ReadOnlySpan<byte> blk, Span<int> px)
    {
        int mode = BitOperations.TrailingZeroCount((uint)blk[0] | 0x100u);
        int pos = mode + 1;
        if (mode == 6)
        {
            Span<int> e = stackalloc int[8];
            for (int c = 0; c < 4; c++)
            {
                e[c] = (int)Get(blk, ref pos, 7) << 1;
                e[4 + c] = (int)Get(blk, ref pos, 7) << 1;
            }
            int p0 = (int)Get(blk, ref pos, 1), p1 = (int)Get(blk, ref pos, 1);
            for (int c = 0; c < 4; c++) { e[c] |= p0; e[4 + c] |= p1; }
            for (int i = 0; i < 16; i++)
            {
                int l = (int)Get(blk, ref pos, i == 0 ? 3 : 4);
                for (int c = 0; c < 4; c++) px[i * 4 + c] = Lerp(e[c], e[4 + c], Weights4[l]);
            }
        }
        else if (mode == 5)
        {
            int rot = (int)Get(blk, ref pos, 2);
            Span<int> e = stackalloc int[6];
            for (int c = 0; c < 3; c++)
            {
                e[c] = Expand7((int)Get(blk, ref pos, 7));
                e[3 + c] = Expand7((int)Get(blk, ref pos, 7));
            }
            int a0 = (int)Get(blk, ref pos, 8), a1 = (int)Get(blk, ref pos, 8);
            Span<int> ci = stackalloc int[16];
            for (int i = 0; i < 16; i++) ci[i] = (int)Get(blk, ref pos, i == 0 ? 1 : 2);
            for (int i = 0; i < 16; i++)
            {
                int l = (int)Get(blk, ref pos, i == 0 ? 1 : 2);
                for (int c = 0; c < 3; c++) px[i * 4 + c] = Lerp(e[c], e[3 + c], Weights2[ci[i]]);
                px[i * 4 + 3] = Lerp(a0, a1, Weights2[l]);
                if (rot != 0) (px[i * 4 + 3], px[i * 4 + rot - 1]) = (px[i * 4 + rot - 1], px[i * 4 + 3]);
            }
        }
        else if (mode == 7)
        {
            int part = (int)Get(blk, ref pos, 6);
            Span<int> e = stackalloc int[16]; // [end point 0..3][channel]
            for (int c = 0; c < 4; c++)
                for (int ep = 0; ep < 4; ep++) e[ep * 4 + c] = (int)Get(blk, ref pos, 5) << 1;
            for (int ep = 0; ep < 4; ep++)
            {
                int pb = (int)Get(blk, ref pos, 1);
                for (int c = 0; c < 4; c++)
                {
                    int v6 = e[ep * 4 + c] | pb;
                    e[ep * 4 + c] = v6 << 2 | v6 >> 4;
                }
            }
            var map = Bc7Tables.Partition2[part];
            int anchor1 = Bc7Tables.Anchor2[part];
            for (int i = 0; i < 16; i++)
            {
                int sub = map[i];
                int l = (int)Get(blk, ref pos, i == 0 || i == anchor1 ? 1 : 2);
                for (int c = 0; c < 4; c++) px[i * 4 + c] = Lerp(e[sub * 8 + c], e[sub * 8 + 4 + c], Weights2[l]);
            }
        }
        else throw new NotSupportedException($"BC7 mode {mode} (the decoder reads the modes the encoder writes: 5, 6 and 7)");
    }
}
