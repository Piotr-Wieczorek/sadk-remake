using System.Buffers.Binary;

namespace Sadk.Formats.Images;

/// <summary>
/// BC1 (DXT1), BC2 (DXT3) and BC3 (DXT5) blocks: decoders, fast range-fit encoders and the BC1 → BC3 transcode of
/// textures with one-bit alpha (docs/remake/assets.md §6.2).
/// <para>
/// Decoding follows D3D9: a BC1 block with c0 ≤ c1 is in three-colour mode, its index 3 is transparent black
/// (0, 0, 0, 0); the colour blocks of BC2 and BC3 are always four-colour. 5- and 6-bit end points expand exactly
/// (round(v · 255 / 31), round(v · 255 / 63)); the interpolated colours are rounded thirds and halves.
/// </para>
/// </summary>
public static class BlockCompression
{
    enum Kind { Bc1, Bc2, Bc3 }

    public static RgbaImage DecodeBc1(ReadOnlySpan<byte> data, int width, int height) => Decode(data, width, height, Kind.Bc1);
    public static RgbaImage DecodeBc2(ReadOnlySpan<byte> data, int width, int height) => Decode(data, width, height, Kind.Bc2);
    public static RgbaImage DecodeBc3(ReadOnlySpan<byte> data, int width, int height) => Decode(data, width, height, Kind.Bc3);

    /// <summary>
    /// BC1 from RGB; alpha is ignored. Every block is in four-colour mode (c0 &gt; c1, or c0 = c1 with all indices 0),
    /// so the result never has transparent texels.
    /// </summary>
    public static byte[] EncodeBc1(RgbaImage img) => Encode(img, Kind.Bc1);

    /// <summary>
    /// BC2: four-colour block plus 4-bit alpha (round(a · 15 / 255)).
    /// </summary>
    public static byte[] EncodeBc2(RgbaImage img) => Encode(img, Kind.Bc2);

    /// <summary>
    /// BC3: four-colour block plus the interpolated alpha block (the better of the eight- and six-value modes).
    /// </summary>
    public static byte[] EncodeBc3(RgbaImage img) => Encode(img, Kind.Bc3);

    /// <summary>
    /// Whether a BC1 surface has a transparent texel: a block in three-colour mode (c0 ≤ c1) whose index 3 is used by
    /// a texel inside the surface (the padding texels of levels smaller than a block do not count).
    /// </summary>
    public static bool Bc1HasTransparentTexels(ReadOnlySpan<byte> data, int width, int height)
    {
        int bw = Math.Max(1, (width + 3) / 4), bh = Math.Max(1, (height + 3) / 4);
        CheckLength(data, bw * bh * 8);
        for (int by = 0; by < bh; by++)
            for (int bx = 0; bx < bw; bx++)
            {
                var blk = data.Slice((by * bw + bx) * 8, 8);
                if (BinaryPrimitives.ReadUInt16LittleEndian(blk) > BinaryPrimitives.ReadUInt16LittleEndian(blk[2..])) continue;
                uint idx = BinaryPrimitives.ReadUInt32LittleEndian(blk[4..]);
                int mask = ValidMask(bx, by, width, height);
                for (int i = 0; i < 16; i++)
                    if ((mask >> i & 1) != 0 && (idx >> 2 * i & 3) == 3) return true;
            }
        return false;
    }

    /// <summary>
    /// BC1 with one-bit alpha → BC3 of the same size (assets.md §6.2). The alpha block holds the one-bit alpha exactly
    /// (0 and 255). A four-colour BC1 colour block is copied, since BC3 decodes it identically. A three-colour block
    /// (c0, c1, their midpoint and transparent black) has no exact four-colour equivalent; it is re-encoded from its
    /// decoded colours by <c>TranscodeColourBlock</c>, which favours the opaque texels. <c>maxOpaqueError</c> is the largest
    /// per-channel difference of the decoded colours over the opaque texels, <c>maxTransparentError</c> the largest
    /// channel of a transparent texel, which D3D9 decodes black.
    /// </summary>
    public static byte[] TranscodeBc1ToBc3(ReadOnlySpan<byte> bc1, int width, int height, out int maxOpaqueError, out int maxTransparentError)
    {
        int bw = Math.Max(1, (width + 3) / 4), bh = Math.Max(1, (height + 3) / 4);
        CheckLength(bc1, bw * bh * 8);
        var o = new byte[bw * bh * 16];
        Span<byte> px = stackalloc byte[64];
        maxOpaqueError = 0;
        maxTransparentError = 0;
        for (int by = 0; by < bh; by++)
            for (int bx = 0; bx < bw; bx++)
            {
                int b = by * bw + bx;
                var src = bc1.Slice(b * 8, 8);
                var dst = o.AsSpan(b * 16, 16);
                int mask = ValidMask(bx, by, width, height);
                DecodeColourBlock(src, true, px);
                EncodeAlphaBlock(px, mask, dst);
                if (BinaryPrimitives.ReadUInt16LittleEndian(src) > BinaryPrimitives.ReadUInt16LittleEndian(src[2..]))
                {
                    src.CopyTo(dst[8..]);
                    continue;
                }
                var (oe, te, _) = TranscodeColourBlock(src, px, mask, dst[8..]);
                maxOpaqueError = Math.Max(maxOpaqueError, oe);
                maxTransparentError = Math.Max(maxTransparentError, te);
            }
        return o;
    }

    /// <summary>
    /// A three-colour BC1 block as a four-colour block. A four-colour palette is a line, so the opaque colours and
    /// the transparent black cannot both stay exact unless black lies on their line; the opaque texels (the visible
    /// ones) come first. Candidate end points: the range fits of the opaque texels and of all texels (transparent ones
    /// black), the BC1 end points themselves, and each BC1 end point with the other moved half their distance further
    /// out, whose palette holds c0, the midpoint and c1 (when that stays in range). The winner has the smallest largest
    /// error on opaque texels, errors up to 4 (R5G6B5 rounding) counting as equal, then the transparent texels
    /// nearest to black, then the smallest squared error, then the earlier candidate. Returns the winner's errors.
    /// </summary>
    static (int Opaque, int Transparent, long Squared) TranscodeColourBlock(ReadOnlySpan<byte> src, ReadOnlySpan<byte> px, int mask, Span<byte> dst)
    {
        int opaque = 0;
        for (int i = 0; i < 16; i++)
            if (px[i * 4 + 3] != 0) opaque |= 1 << i;
        opaque &= mask;
        Span<ushort> cand = stackalloc ushort[14];
        int n = 2 * RangeFit(px, opaque, cand);
        n += 2 * RangeFit(px, mask, cand[n..]);
        ushort c0 = BinaryPrimitives.ReadUInt16LittleEndian(src), c1 = BinaryPrimitives.ReadUInt16LittleEndian(src[2..]);
        Span<byte> pal = stackalloc byte[16];
        ColourPalette(c0, c1, true, pal);
        cand[n++] = c0; cand[n++] = c1;
        cand[n++] = c0; cand[n++] = Quantize565(pal[0] + 1.5f * (pal[4] - pal[0]), pal[1] + 1.5f * (pal[5] - pal[1]), pal[2] + 1.5f * (pal[6] - pal[2]));
        cand[n++] = c1; cand[n++] = Quantize565(pal[4] + 1.5f * (pal[0] - pal[4]), pal[5] + 1.5f * (pal[1] - pal[5]), pal[6] + 1.5f * (pal[2] - pal[6]));

        Span<byte> blk = stackalloc byte[8];
        Span<byte> back = stackalloc byte[64];
        (int, int, long) best = (int.MaxValue, int.MaxValue, long.MaxValue);
        for (int c = 0; c < n; c += 2)
        {
            WriteColourBlock(px, mask, cand[c], cand[c + 1], blk);
            DecodeColourBlock(blk, false, back);
            int oe = 0, te = 0;
            long sq = 0;
            for (int i = 0; i < 16; i++)
            {
                if ((mask >> i & 1) == 0) continue;
                for (int k = 0; k < 3; k++)
                {
                    int d = Math.Abs(px[i * 4 + k] - back[i * 4 + k]);
                    sq += d * d;
                    if ((opaque >> i & 1) != 0) oe = Math.Max(oe, d); else te = Math.Max(te, d);
                }
            }
            if ((Math.Max(oe, 4), te, sq).CompareTo((Math.Max(best.Item1, 4), best.Item2, best.Item3)) < 0)
            {
                best = (oe, te, sq);
                blk.CopyTo(dst);
            }
        }
        return best;
    }

    // ---- decoding ----

    static RgbaImage Decode(ReadOnlySpan<byte> data, int width, int height, Kind kind)
    {
        int bw = Math.Max(1, (width + 3) / 4), bh = Math.Max(1, (height + 3) / 4), size = kind == Kind.Bc1 ? 8 : 16;
        CheckLength(data, bw * bh * size);
        var img = new RgbaImage(width, height);
        var p = img.Pixels;
        Span<byte> px = stackalloc byte[64];
        for (int by = 0; by < bh; by++)
            for (int bx = 0; bx < bw; bx++)
            {
                var blk = data.Slice((by * bw + bx) * size, size);
                switch (kind)
                {
                    case Kind.Bc1: DecodeColourBlock(blk, true, px); break;
                    case Kind.Bc2: DecodeColourBlock(blk[8..], false, px); DecodeAlphaBc2(blk, px); break;
                    default: DecodeColourBlock(blk[8..], false, px); DecodeAlphaBc3(blk, px); break;
                }
                for (int ty = 0; ty < 4; ty++)
                {
                    int y = by * 4 + ty;
                    if (y >= height) break;
                    for (int tx = 0; tx < 4; tx++)
                    {
                        int x = bx * 4 + tx;
                        if (x >= width) break;
                        px.Slice((ty * 4 + tx) * 4, 4).CopyTo(p.AsSpan((y * width + x) * 4, 4));
                    }
                }
            }
        return img;
    }

    static byte Expand5(int v) => (byte)((v * 255 + 15) / 31);
    static byte Expand6(int v) => (byte)((v * 255 + 31) / 63);

    /// <summary>
    /// The four palette entries (RGBA) of a colour block.
    /// </summary>
    static void ColourPalette(ushort c0, ushort c1, bool bc1, Span<byte> pal)
    {
        pal[0] = Expand5(c0 >> 11); pal[1] = Expand6(c0 >> 5 & 63); pal[2] = Expand5(c0 & 31); pal[3] = 255;
        pal[4] = Expand5(c1 >> 11); pal[5] = Expand6(c1 >> 5 & 63); pal[6] = Expand5(c1 & 31); pal[7] = 255;
        if (!bc1 || c0 > c1)
        {
            for (int k = 0; k < 3; k++)
            {
                pal[8 + k] = (byte)((2 * pal[k] + pal[4 + k] + 1) / 3);
                pal[12 + k] = (byte)((pal[k] + 2 * pal[4 + k] + 1) / 3);
            }
            pal[11] = 255; pal[15] = 255;
        }
        else
        {
            for (int k = 0; k < 3; k++)
            {
                pal[8 + k] = (byte)((pal[k] + pal[4 + k] + 1) / 2);
                pal[12 + k] = 0;
            }
            pal[11] = 255; pal[15] = 0;
        }
    }

    static void DecodeColourBlock(ReadOnlySpan<byte> blk, bool bc1, Span<byte> px)
    {
        Span<byte> pal = stackalloc byte[16];
        ColourPalette(BinaryPrimitives.ReadUInt16LittleEndian(blk), BinaryPrimitives.ReadUInt16LittleEndian(blk[2..]), bc1, pal);
        uint idx = BinaryPrimitives.ReadUInt32LittleEndian(blk[4..]);
        for (int i = 0; i < 16; i++) pal.Slice((int)(idx >> 2 * i & 3) * 4, 4).CopyTo(px[(i * 4)..]);
    }

    static void DecodeAlphaBc2(ReadOnlySpan<byte> blk, Span<byte> px)
    {
        ulong bits = BinaryPrimitives.ReadUInt64LittleEndian(blk);
        for (int i = 0; i < 16; i++) px[i * 4 + 3] = (byte)((bits >> 4 * i & 15) * 17);
    }

    static void DecodeAlphaBc3(ReadOnlySpan<byte> blk, Span<byte> px)
    {
        Span<byte> pal = stackalloc byte[8];
        AlphaPalette(blk[0], blk[1], pal);
        ulong bits = BinaryPrimitives.ReadUInt64LittleEndian(blk) >> 16;
        for (int i = 0; i < 16; i++) px[i * 4 + 3] = pal[(int)(bits >> 3 * i & 7)];
    }

    /// <summary>
    /// a0 &gt; a1: eight values, six interpolated in sevenths; otherwise six values, four interpolated in fifths, then 0
    /// and 255.
    /// </summary>
    static void AlphaPalette(int a0, int a1, Span<byte> pal)
    {
        pal[0] = (byte)a0; pal[1] = (byte)a1;
        if (a0 > a1)
            for (int i = 2; i < 8; i++) pal[i] = (byte)(((8 - i) * a0 + (i - 1) * a1 + 3) / 7);
        else
        {
            for (int i = 2; i < 6; i++) pal[i] = (byte)(((6 - i) * a0 + (i - 1) * a1 + 2) / 5);
            pal[6] = 0; pal[7] = 255;
        }
    }

    // ---- encoding ----

    static byte[] Encode(RgbaImage img, Kind kind)
    {
        int w = img.Width, h = img.Height;
        int bw = Math.Max(1, (w + 3) / 4), bh = Math.Max(1, (h + 3) / 4), size = kind == Kind.Bc1 ? 8 : 16;
        var o = new byte[bw * bh * size];
        Span<byte> px = stackalloc byte[64];
        for (int by = 0; by < bh; by++)
            for (int bx = 0; bx < bw; bx++)
            {
                int mask = Gather(img, bx, by, px);
                var dst = o.AsSpan((by * bw + bx) * size, size);
                switch (kind)
                {
                    case Kind.Bc1: EncodeColourBlock(px, mask, dst); break;
                    case Kind.Bc2: EncodeAlphaBc2(px, mask, dst); EncodeColourBlock(px, mask, dst[8..]); break;
                    default: EncodeAlphaBlock(px, mask, dst); EncodeColourBlock(px, mask, dst[8..]); break;
                }
            }
        return o;
    }

    /// <summary>
    /// The block's texels into <c>px</c> (RGBA, 16 texels); returns the mask of the texels inside the surface.
    /// </summary>
    static int Gather(RgbaImage img, int bx, int by, Span<byte> px)
    {
        px.Clear();
        int mask = 0;
        for (int ty = 0; ty < 4; ty++)
        {
            int y = by * 4 + ty;
            if (y >= img.Height) break;
            for (int tx = 0; tx < 4; tx++)
            {
                int x = bx * 4 + tx;
                if (x >= img.Width) break;
                img.Pixels.AsSpan((y * img.Width + x) * 4, 4).CopyTo(px[((ty * 4 + tx) * 4)..]);
                mask |= 1 << (ty * 4 + tx);
            }
        }
        return mask;
    }

    static int ValidMask(int bx, int by, int width, int height)
    {
        int mask = 0;
        for (int ty = 0; ty < 4 && by * 4 + ty < height; ty++)
            for (int tx = 0; tx < 4 && bx * 4 + tx < width; tx++) mask |= 1 << (ty * 4 + tx);
        return mask;
    }

    /// <summary>
    /// Range fit in four-colour mode, the encoder of new mip levels: the end points of <c>RangeFit</c>, quantized to
    /// R5G6B5, each texel the nearest of the four palette colours; of the two candidate pairs the one with the smaller
    /// squared error wins (the first on a tie). Texels outside <c>mask</c> take index 0 and do not count.
    /// </summary>
    static void EncodeColourBlock(ReadOnlySpan<byte> px, int mask, Span<byte> dst)
    {
        Span<ushort> ends = stackalloc ushort[4];
        int pairs = RangeFit(px, mask, ends);
        long err = WriteColourBlock(px, mask, ends[0], ends[1], dst);
        if (pairs < 2 || err == 0) return;
        Span<byte> alt = stackalloc byte[8];
        if (WriteColourBlock(px, mask, ends[2], ends[3], alt) < err) alt.CopyTo(dst);
    }

    /// <summary>
    /// The principal axis of the texels' colours (power iteration on their covariance) and end points at the
    /// extremes along it, as R5G6B5 pairs: first the two texels farthest apart along the axis (exact when the colours
    /// lie on a line, as in every BC1 block), then the axis through the mean cut at the same two projections (better
    /// when the colours spread across the axis). Returns the number of pairs written (1 when the texels do not vary or
    /// <c>mask</c> is empty, then black).
    /// </summary>
    static int RangeFit(ReadOnlySpan<byte> px, int mask, Span<ushort> ends)
    {
        int n = 0;
        float mr = 0, mg = 0, mb = 0;
        for (int i = 0; i < 16; i++)
            if ((mask >> i & 1) != 0) { mr += px[i * 4]; mg += px[i * 4 + 1]; mb += px[i * 4 + 2]; n++; }
        if (n == 0) { ends[0] = ends[1] = 0; return 1; }
        mr /= n; mg /= n; mb /= n;
        float crr = 0, crg = 0, crb = 0, cgg = 0, cgb = 0, cbb = 0;
        for (int i = 0; i < 16; i++)
        {
            if ((mask >> i & 1) == 0) continue;
            float r = px[i * 4] - mr, g = px[i * 4 + 1] - mg, b = px[i * 4 + 2] - mb;
            crr += r * r; crg += r * g; crb += r * b; cgg += g * g; cgb += g * b; cbb += b * b;
        }
        // start from the covariance column of the largest variance; it is orthogonal to the principal axis only
        // when the colours do not vary at all
        float vr, vg, vb;
        if (crr >= cgg && crr >= cbb) { vr = crr; vg = crg; vb = crb; }
        else if (cgg >= cbb) { vr = crg; vg = cgg; vb = cgb; }
        else { vr = crb; vg = cgb; vb = cbb; }
        for (int it = 0; it < 8; it++)
        {
            float r = crr * vr + crg * vg + crb * vb, g = crg * vr + cgg * vg + cgb * vb, b = crb * vr + cgb * vg + cbb * vb;
            float m = Math.Max(Math.Abs(r), Math.Max(Math.Abs(g), Math.Abs(b)));
            if (m == 0) break;
            vr = r / m; vg = g / m; vb = b / m;
        }
        int lo = -1, hi = -1;
        float tlo = float.MaxValue, thi = float.MinValue;
        for (int i = 0; i < 16; i++)
        {
            if ((mask >> i & 1) == 0) continue;
            float t = px[i * 4] * vr + px[i * 4 + 1] * vg + px[i * 4 + 2] * vb;
            if (t < tlo) { tlo = t; lo = i; }
            if (t > thi) { thi = t; hi = i; }
        }
        ends[0] = Quantize565(px[(hi * 4)..]);
        ends[1] = Quantize565(px[(lo * 4)..]);
        float len2 = vr * vr + vg * vg + vb * vb, tm = mr * vr + mg * vg + mb * vb;
        if (len2 == 0 || hi == lo) return 1;
        float s0 = (thi - tm) / len2, s1 = (tlo - tm) / len2;
        ends[2] = Quantize565(mr + s0 * vr, mg + s0 * vg, mb + s0 * vb);
        ends[3] = Quantize565(mr + s1 * vr, mg + s1 * vg, mb + s1 * vb);
        return 2;
    }

    static ushort Quantize565(ReadOnlySpan<byte> c) =>
        (ushort)((c[0] * 31 + 127) / 255 << 11 | (c[1] * 63 + 127) / 255 << 5 | (c[2] * 31 + 127) / 255);

    static ushort Quantize565(float r, float g, float b)
    {
        Span<byte> c = stackalloc byte[3];
        c[0] = (byte)Math.Clamp(MathF.Round(r), 0, 255);
        c[1] = (byte)Math.Clamp(MathF.Round(g), 0, 255);
        c[2] = (byte)Math.Clamp(MathF.Round(b), 0, 255);
        return Quantize565(c);
    }

    /// <summary>
    /// End points in four-colour order (c0 &gt; c1; equal end points take index 0 everywhere) and the nearest index per
    /// texel (squared RGB distance, the lower index on a tie). Returns the summed squared error.
    /// </summary>
    static long WriteColourBlock(ReadOnlySpan<byte> px, int mask, ushort c0, ushort c1, Span<byte> dst)
    {
        if (c0 < c1) (c0, c1) = (c1, c0);
        uint idx = 0;
        long err = 0;
        Span<byte> pal = stackalloc byte[16];
        ColourPalette(c0, c1, false, pal);
        int kinds = c0 != c1 ? 4 : 1;
        for (int i = 0; i < 16; i++)
        {
            if ((mask >> i & 1) == 0) continue;
            int best = 0, bestD = int.MaxValue;
            for (int k = 0; k < kinds; k++)
            {
                int dr = px[i * 4] - pal[k * 4], dg = px[i * 4 + 1] - pal[k * 4 + 1], db = px[i * 4 + 2] - pal[k * 4 + 2];
                int d = dr * dr + dg * dg + db * db;
                if (d < bestD) { bestD = d; best = k; }
            }
            idx |= (uint)best << 2 * i;
            err += bestD;
        }
        BinaryPrimitives.WriteUInt16LittleEndian(dst, c0);
        BinaryPrimitives.WriteUInt16LittleEndian(dst[2..], c1);
        BinaryPrimitives.WriteUInt32LittleEndian(dst[4..], idx);
        return err;
    }

    static void EncodeAlphaBc2(ReadOnlySpan<byte> px, int mask, Span<byte> dst)
    {
        ulong bits = 0;
        for (int i = 0; i < 16; i++)
            if ((mask >> i & 1) != 0) bits |= (ulong)((px[i * 4 + 3] * 15 + 127) / 255) << 4 * i;
        BinaryPrimitives.WriteUInt64LittleEndian(dst, bits);
    }

    /// <summary>
    /// The BC3 alpha block: the eight-value mode between the smallest and largest alpha, or the six-value mode
    /// between the smallest and largest alpha other than 0 and 255 (which it holds exactly), whichever has the smaller
    /// squared error (eight on a tie). A block of 0 and 255 only is exact in both.
    /// </summary>
    static void EncodeAlphaBlock(ReadOnlySpan<byte> px, int mask, Span<byte> dst)
    {
        int min = 255, max = 0, min6 = 255, max6 = 0;
        for (int i = 0; i < 16; i++)
        {
            if ((mask >> i & 1) == 0) continue;
            int a = px[i * 4 + 3];
            min = Math.Min(min, a); max = Math.Max(max, a);
            if (a != 0 && a != 255) { min6 = Math.Min(min6, a); max6 = Math.Max(max6, a); }
        }
        if (mask == 0) { min = max = 255; }
        if (min == max)
        {
            dst[0] = (byte)min; dst[1] = (byte)min;
            dst[2..8].Clear();
            return;
        }
        Span<byte> pal8 = stackalloc byte[8];
        Span<byte> pal6 = stackalloc byte[8];
        AlphaPalette(max, min, pal8);
        if (min6 > max6) { min6 = max6 = 0; } // no value between 0 and 255
        AlphaPalette(min6, max6, pal6);
        ulong bits8 = AlphaIndices(px, mask, pal8, out long e8), bits6 = AlphaIndices(px, mask, pal6, out long e6);
        bool six = e6 < e8;
        dst[0] = (byte)(six ? min6 : max);
        dst[1] = (byte)(six ? max6 : min);
        ulong bits = six ? bits6 : bits8;
        for (int k = 0; k < 6; k++) dst[2 + k] = (byte)(bits >> 8 * k);
    }

    static ulong AlphaIndices(ReadOnlySpan<byte> px, int mask, ReadOnlySpan<byte> pal, out long error)
    {
        ulong bits = 0;
        error = 0;
        for (int i = 0; i < 16; i++)
        {
            if ((mask >> i & 1) == 0) continue;
            int a = px[i * 4 + 3], best = 0, bestD = int.MaxValue;
            for (int k = 0; k < 8; k++)
            {
                int d = Math.Abs(a - pal[k]);
                if (d < bestD) { bestD = d; best = k; }
            }
            bits |= (ulong)best << 3 * i;
            error += bestD * bestD;
        }
        return bits;
    }

    static void CheckLength(ReadOnlySpan<byte> data, int need)
    {
        if (data.Length < need) throw new InvalidDataException($"block data of {data.Length} bytes, {need} needed");
    }
}
