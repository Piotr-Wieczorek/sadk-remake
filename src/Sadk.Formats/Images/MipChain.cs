namespace Sadk.Formats.Images;

/// <summary>
/// Mip chain sizes and the box filter that completes missing chains (docs/remake/assets.md §6.2).
/// </summary>
public static class MipChain
{
    /// <summary>
    /// Levels of a full chain down to 1 x 1: each level halves both sides, rounding down, never below 1.
    /// </summary>
    public static int FullLength(int width, int height)
    {
        int n = 1;
        for (int s = Math.Max(width, height); s > 1; s >>= 1) n++;
        return n;
    }

    public static (int Width, int Height) LevelSize(int width, int height, int level) =>
        (Math.Max(1, width >> level), Math.Max(1, height >> level));

    /// <summary>
    /// The next level: each texel is the rounded average of the 2 x 2 texels above it, channel by channel (alpha not
    /// premultiplied). A side of 1 clamps (the pair is the same texel twice); an odd side drops its last row or column.
    /// </summary>
    public static RgbaImage Downsample(RgbaImage src)
    {
        int w = Math.Max(1, src.Width / 2), h = Math.Max(1, src.Height / 2);
        var dst = new RgbaImage(w, h);
        var s = src.Pixels;
        var d = dst.Pixels;
        int sw = src.Width;
        for (int y = 0; y < h; y++)
        {
            int y0 = Math.Min(2 * y, src.Height - 1), y1 = Math.Min(2 * y + 1, src.Height - 1);
            for (int x = 0; x < w; x++)
            {
                int x0 = Math.Min(2 * x, sw - 1), x1 = Math.Min(2 * x + 1, sw - 1);
                int a = (y0 * sw + x0) * 4, b = (y0 * sw + x1) * 4, c = (y1 * sw + x0) * 4, e = (y1 * sw + x1) * 4;
                int o = (y * w + x) * 4;
                for (int k = 0; k < 4; k++) d[o + k] = (byte)((s[a + k] + s[b + k] + s[c + k] + s[e + k] + 2) >> 2);
            }
        }
        return dst;
    }

    /// <summary>
    /// The levels below <c>last</c> down to 1 x 1, each filtered from the one before (empty when <c>last</c> is 1 x 1).
    /// </summary>
    public static List<RgbaImage> Below(RgbaImage last)
    {
        var levels = new List<RgbaImage>();
        for (var cur = last; cur.Width > 1 || cur.Height > 1;)
        {
            cur = Downsample(cur);
            levels.Add(cur);
        }
        return levels;
    }
}
