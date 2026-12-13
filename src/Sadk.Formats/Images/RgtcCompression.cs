namespace Sadk.Formats.Images;

/// <summary>
/// BC5 (DXGI_FORMAT_BC5_UNORM; OpenGL's ARB_texture_compression_rgtc): red and green as two BC4 blocks of 8 bytes per
/// 4 x 4 texels, written from the format's published layout. A BC4 block holds two 8-bit end points and 3-bit indices;
/// end point 0 above end point 1 gives eight evenly spaced values, end point 0 at or below end point 1 gives six and
/// the extremes 0 and 255. The encoder tries both ways per block (range of the texels, then rounds of least squares
/// with the indices re-chosen) and writes the one with the smaller squared error. Each block is encoded on its own and
/// the arithmetic does not depend on thread order, so the output depends on the input alone. A BC5 normal map stores
/// x and y; the shader rebuilds z as <c>sqrt(1 - x * x - y * y)</c>.
/// </summary>
public static class RgtcCompression
{
    /// <summary>
    /// The red and green channels of <c>image</c> as BC5, red's block first.
    /// </summary>
    public static byte[] EncodeBc5(RgbaImage image)
    {
        int bw = Math.Max(1, (image.Width + 3) / 4), bh = Math.Max(1, (image.Height + 3) / 4);
        var o = new byte[bw * bh * 16];
        void Row(int by)
        {
            var st = new State();
            var v = st.V;
            for (int bx = 0; bx < bw; bx++)
                for (int c = 0; c < 2; c++)
                {
                    for (int y = 0; y < 4; y++)
                        for (int x = 0; x < 4; x++)
                        {
                            int sx = Math.Min(bx * 4 + x, image.Width - 1), sy = Math.Min(by * 4 + y, image.Height - 1);
                            v[y * 4 + x] = image.Pixels[(sy * image.Width + sx) * 4 + c];
                        }
                    EncodeBlock(st, o.AsSpan((by * bw + bx) * 16 + c * 8, 8));
                }
        }
        if (bw * bh >= 2048) Parallel.For(0, bh, Row);
        else for (int by = 0; by < bh; by++) Row(by);
        return o;
    }

    /// <summary>
    /// One channel of <c>image</c> (0 red, the default) as BC4 (DXGI_FORMAT_BC4_UNORM): one 8-byte block per 4 x 4 texels, encoded as
    /// each of BC5's two blocks is. A depth map is stored so (docs/remake/assets.md §6.2).
    /// </summary>
    public static byte[] EncodeBc4(RgbaImage image, int channel = 0)
    {
        int bw = Math.Max(1, (image.Width + 3) / 4), bh = Math.Max(1, (image.Height + 3) / 4);
        var o = new byte[bw * bh * 8];
        void Row(int by)
        {
            var st = new State();
            var v = st.V;
            for (int bx = 0; bx < bw; bx++)
            {
                for (int y = 0; y < 4; y++)
                    for (int x = 0; x < 4; x++)
                    {
                        int sx = Math.Min(bx * 4 + x, image.Width - 1), sy = Math.Min(by * 4 + y, image.Height - 1);
                        v[y * 4 + x] = image.Pixels[(sy * image.Width + sx) * 4 + channel];
                    }
                EncodeBlock(st, o.AsSpan((by * bw + bx) * 8, 8));
            }
        }
        if (bw * bh >= 2048) Parallel.For(0, bh, Row);
        else for (int by = 0; by < bh; by++) Row(by);
        return o;
    }

    /// <summary>
    /// The eight palette values of end points (e0, e1): eight steps if e0 &gt; e1 (integer division as the reference
    /// decoders), else six and 0 and 255.
    /// </summary>
    static void Palette(int e0, int e1, Span<int> pal)
    {
        pal[0] = e0;
        pal[1] = e1;
        if (e0 > e1)
            for (int k = 1; k <= 6; k++) pal[1 + k] = ((7 - k) * e0 + k * e1) / 7;
        else
        {
            for (int k = 1; k <= 4; k++) pal[1 + k] = ((5 - k) * e0 + k * e1) / 5;
            pal[6] = 0;
            pal[7] = 255;
        }
    }

    sealed class State
    {
        public readonly int[] V = new int[16], Idx = new int[16], BestIdx = new int[16];
        public long Best;
        public int BestE0, BestE1;
    }

    /// <summary>
    /// Encodes the 16 values <c>st.V</c> into an 8-byte BC4 block.
    /// </summary>
    static void EncodeBlock(State st, Span<byte> dst)
    {
        var v = st.V;
        int min = 255, max = 0, innerMin = 255, innerMax = 0;
        for (int i = 0; i < 16; i++)
        {
            min = Math.Min(min, v[i]);
            max = Math.Max(max, v[i]);
            if (v[i] != 0 && v[i] != 255)
            {
                innerMin = Math.Min(innerMin, v[i]);
                innerMax = Math.Max(innerMax, v[i]);
            }
        }
        st.Best = long.MaxValue;
        // Eight steps: e0 above e1.
        if (max > min) Try(st, max, min, true);
        // Six steps and the extremes 0 and 255: e0 at or below e1, over the texels that are not 0 or 255.
        if (innerMax >= innerMin) Try(st, innerMin, innerMax, false);
        else Try(st, 0, 0, false);

        dst.Clear();
        dst[0] = (byte)st.BestE0;
        dst[1] = (byte)st.BestE1;
        ulong bits = 0;
        for (int i = 0; i < 16; i++) bits |= (ulong)st.BestIdx[i] << (3 * i);
        for (int i = 0; i < 6; i++) dst[2 + i] = (byte)(bits >> (8 * i));
    }

    /// <summary>
    /// Rounds of: indices for the end points, then least squares for the end points given the indices.
    /// </summary>
    static void Try(State st, int e0, int e1, bool eight)
    {
        var v = st.V;
        var idx = st.Idx;
        for (int round = 0; round < 6; round++)
        {
            long err = Assign(v, e0, e1, idx);
            if (err < st.Best)
            {
                st.Best = err;
                st.BestE0 = e0; st.BestE1 = e1;
                idx.CopyTo(st.BestIdx, 0);
            }
            if (err == 0) return;
            double aa = 0, bb = 0, ab = 0, ap = 0, bp = 0;
            for (int i = 0; i < 16; i++)
            {
                if (!eight && idx[i] >= 6) continue; // 0 and 255 do not depend on the end points
                double w = StepWeight(idx[i], eight);
                aa += (1 - w) * (1 - w);
                bb += w * w;
                ab += (1 - w) * w;
                ap += (1 - w) * v[i];
                bp += w * v[i];
            }
            double det = aa * bb - ab * ab;
            if (det < 1e-6) return;
            int n0 = (int)Math.Clamp(Math.Floor((bb * ap - ab * bp) / det + 0.5), 0, 255);
            int n1 = (int)Math.Clamp(Math.Floor((aa * bp - ab * ap) / det + 0.5), 0, 255);
            if (eight)
            {
                if (n0 == n1) { if (n0 < 255) n0++; else n1--; }
                else if (n0 < n1) (n0, n1) = (n1, n0);
            }
            else if (n0 > n1) (n0, n1) = (n1, n0);
            if (n0 == e0 && n1 == e1) return;
            e0 = n0; e1 = n1;
        }
    }

    /// <summary>
    /// Where palette step <c>i</c> lies between end point 0 (0) and end point 1 (1).
    /// </summary>
    static double StepWeight(int i, bool eight) => i switch { 0 => 0, 1 => 1, _ => (i - 1) / (eight ? 7.0 : 5.0) };

    static long Assign(int[] v, int e0, int e1, int[] idx)
    {
        Span<int> pal = stackalloc int[8];
        Palette(e0, e1, pal);
        long total = 0;
        for (int i = 0; i < 16; i++)
        {
            long bestE = long.MaxValue;
            for (int k = 0; k < 8; k++)
            {
                long d = v[i] - pal[k];
                if (d * d < bestE) { bestE = d * d; idx[i] = k; }
            }
            total += bestE;
        }
        return total;
    }

    static int Value(ReadOnlySpan<byte> blk, int texel)
    {
        Span<int> pal = stackalloc int[8];
        Palette(blk[0], blk[1], pal);
        ulong bits = 0;
        for (int i = 0; i < 6; i++) bits |= (ulong)blk[2 + i] << (8 * i);
        return pal[(int)(bits >> (3 * texel) & 7)];
    }

    /// <summary>
    /// BC4 to RGBA: the value in red, green and blue 0, alpha 255 (what GPUs sample).
    /// </summary>
    public static RgbaImage DecodeBc4(ReadOnlySpan<byte> data, int width, int height)
    {
        int bw = Math.Max(1, (width + 3) / 4), bh = Math.Max(1, (height + 3) / 4);
        if (data.Length < bw * bh * 8) throw new InvalidDataException($"BC4 data of {data.Length} bytes for {width} x {height}");
        var img = new RgbaImage(width, height);
        var p = img.Pixels;
        for (int i = 0; i < width * height; i++) p[i * 4 + 3] = 255;
        for (int by = 0; by < bh; by++)
            for (int bx = 0; bx < bw; bx++)
            {
                var blk = data.Slice((by * bw + bx) * 8, 8);
                for (int y = 0; y < 4 && by * 4 + y < height; y++)
                    for (int x = 0; x < 4 && bx * 4 + x < width; x++)
                        p[((by * 4 + y) * width + bx * 4 + x) * 4] = (byte)Value(blk, y * 4 + x);
            }
        return img;
    }

    /// <summary>
    /// BC5 to RGBA: red and green, blue 0, alpha 255 (what GPUs sample).
    /// </summary>
    public static RgbaImage DecodeBc5(ReadOnlySpan<byte> data, int width, int height)
    {
        int bw = Math.Max(1, (width + 3) / 4), bh = Math.Max(1, (height + 3) / 4);
        if (data.Length < bw * bh * 16) throw new InvalidDataException($"RGTC data of {data.Length} bytes for {width} x {height}");
        var img = new RgbaImage(width, height);
        var p = img.Pixels;
        for (int i = 0; i < width * height; i++) p[i * 4 + 3] = 255;
        for (int by = 0; by < bh; by++)
            for (int bx = 0; bx < bw; bx++)
                for (int c = 0; c < 2; c++)
                {
                    var blk = data.Slice((by * bw + bx) * 16 + c * 8, 8);
                    for (int y = 0; y < 4 && by * 4 + y < height; y++)
                        for (int x = 0; x < 4 && bx * 4 + x < width; x++)
                            p[((by * 4 + y) * width + bx * 4 + x) * 4 + c] = (byte)Value(blk, y * 4 + x);
                }
        return img;
    }
}
