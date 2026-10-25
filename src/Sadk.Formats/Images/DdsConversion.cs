namespace Sadk.Formats.Images;

/// <summary>
/// What the conversion did to one DDS texture. <c>Bytes</c> is the source itself when nothing changed. For a BC1 → BC7
/// transcode, the largest per-channel colour error on opaque texels and the largest channel of a transparent texel
/// (which the source decodes black), measured against the BC1 decode of every level.
/// </summary>
public sealed record DdsConversionResult(
    byte[] Bytes,
    bool Changed,
    DdsFormat SourceFormat,
    DdsFormat OutputFormat,
    int SourceLevels,
    int OutputLevels,
    int? TranscodeMaxColourError,
    int? TranscodeMaxTransparentError = null,
    bool CubeMap = false,
    NormalMapDecision? NormalMap = null);

/// <summary>
/// What the conversion decided for a texture that materials bind as a normal map and whose source is uncompressed:
/// <c>Bc5</c> when the map holds only x and y worth keeping, else the reason it stays A8R8G8B8. The deviations are in
/// 8-bit steps between the stored z and <c>sqrt(1 - x² - y²)</c> rebuilt from the stored x and y (level 0).
/// </summary>
public sealed record NormalMapDecision(bool Bc5, string Reason, double MeanZDeviation, double MaxZDeviation);

/// <summary>
/// The texture rules of the conversion (docs/remake/assets.md §6.2), independent of where a file lives; the job
/// decides which textures are UI textures or colour-index maps.
/// <list type="bullet">
/// <item><description>Cube maps stay as they are (the runtime reads their six faces itself).</description></item>
/// <item><description>Colour-index maps are never filtered, compressed or re-mipped (animation-models.md §3.15): A8R8G8B8 byte for
/// byte, other formats only expanded to A8R8G8B8 with their levels as they are.</description></item>
/// <item><description>DXT1 with a transparent texel in any level becomes BC7, every level re-encoded from the BC1 decode (Godot's
/// Vulkan path uploads DXT1 without its one-bit alpha; BC7 keeps the three-colour blocks' colours and the transparent
/// texels black, which BC3's four-colour line cannot); DXT1 without one, DXT3, DXT5 and A8R8G8B8 keep their bytes. Every other uncompressed format is expanded to A8R8G8B8, the values exact,
/// so Godot's loader always gets a format it reads.</description></item>
/// <item><description>A normal map (<c>normalMap</c>: the caller knows which textures the materials bind as one) whose source is
/// uncompressed becomes BC5 (x and y; the shader rebuilds z) when every texel of every level has alpha 255 (BC5
/// samples alpha 1, and a normal map's alpha may carry other data) and the stored z is near the rebuilt one
/// (<see cref="Bc5MaxMeanZDeviation"/>, <see cref="Bc5MaxZDeviation"/>), else it is expanded to A8R8G8B8 like any
/// other. Compressed normal maps are never re-encoded.</description></item>
/// <item><description><c>completeChain</c>: a chain that stops before 1 x 1 is completed from its last level (box filter, each new level
/// encoded in the output format: BC1 four-colour, BC2, BC3, BC7 or A8R8G8B8). UI textures keep theirs.</description></item>
/// </list>
/// </summary>
public static class DdsConversion
{
    /// <summary>
    /// A normal map becomes BC5 only if the mean of |stored z - rebuilt z| over level 0 stays within this many 8-bit steps
    /// (the data is then near unit length; the original's DXT normal maps of the terrain sit at 1.5 to 7.5).
    /// </summary>
    public const double Bc5MaxMeanZDeviation = 6.0;

    /// <summary>
    /// ... and the largest deviation within this many steps.
    /// </summary>
    public const double Bc5MaxZDeviation = 40.0;

    public static DdsConversionResult Convert(byte[] source, bool completeChain, bool colourIndexMap, bool normalMap = false)
    {
        var dds = DdsFile.Parse(source);
        var from = dds.Format;
        int n = dds.LevelCount;
        if (dds.IsCubeMap || (colourIndexMap && from == DdsFormat.A8R8G8B8))
            return new DdsConversionResult(source, false, from, from, n, n, null, null, dds.IsCubeMap);

        DdsFormat to;
        int? transcodeError = null, transcodeTransparent = null;
        NormalMapDecision? normal = null;
        List<byte[]> levels;
        if (colourIndexMap)
        {
            to = DdsFormat.A8R8G8B8;
            levels = Expand(dds);
            completeChain = false;
        }
        else if (normalMap && dds.Format != DdsFormat.Unknown && !dds.PixelFormat.IsCompressed && Decide(dds) is { } decision)
        {
            normal = decision;
            to = decision.Bc5 ? DdsFormat.Bc5 : DdsFormat.A8R8G8B8;
            levels = Enumerable.Range(0, n).Select(i => DdsFile.EncodeLevel(to, dds.DecodeLevel(i))).ToList();
        }
        else if (from == DdsFormat.Dxt1 && HasTransparentTexels(dds))
        {
            to = DdsFormat.Bc7;
            levels = new List<byte[]>(n);
            int err = 0, transparent = 0;
            for (int i = 0; i < n; i++)
            {
                var level = dds.DecodeLevel(i);
                var bc7 = Bc7Compression.Encode(level, Bc1AlphaWeights);
                levels.Add(bc7);
                MeasureAgainst(level, Bc7Compression.Decode(bc7, level.Width, level.Height), ref err, ref transparent);
            }
            transcodeError = err;
            transcodeTransparent = transparent;
        }
        else if (from is DdsFormat.Dxt1 or DdsFormat.Dxt3 or DdsFormat.Dxt5 or DdsFormat.A8R8G8B8)
        {
            to = from;
            levels = dds.Levels.ToList();
        }
        else
        {
            to = DdsFormat.A8R8G8B8;
            levels = Expand(dds);
        }

        int full = MipChain.FullLength(dds.Width, dds.Height);
        if (completeChain && n < full)
            foreach (var img in MipChain.Below(dds.DecodeLevel(n - 1)))
                levels.Add(DdsFile.EncodeLevel(to, img));

        if (to == from && levels.Count == n)
            return new DdsConversionResult(source, false, from, to, n, n, null, null, false, normal);
        DdsFile output;
        if (to == from)
        {
            output = dds;
            output.SetLevels(levels);
        }
        else output = DdsFile.Create(to, dds.Width, dds.Height, levels);
        return new DdsConversionResult(output.ToArray(), true, from, to, n, levels.Count, transcodeError, transcodeTransparent, false, normal);
    }

    /// <summary>
    /// What the BC1 → BC7 encoder minimises: alpha weighs far more than colour, so the one-bit alpha comes out exact
    /// (0 and 255) whenever a mode can hold it; the colours of invisible texels count like the others (black).
    /// </summary>
    public static readonly Bc7Weights Bc1AlphaWeights = new(1, 1, 1, 1000);

    /// <summary>
    /// The largest per-channel difference over the opaque texels of <c>reference</c> and the largest channel of a
    /// texel that is transparent there (its colour in the BC1 decode is black).
    /// </summary>
    public static void MeasureAgainst(RgbaImage reference, RgbaImage decoded, ref int maxOpaque, ref int maxTransparent)
    {
        var a = reference.Pixels;
        var b = decoded.Pixels;
        for (int i = 0; i < a.Length; i += 4)
        {
            if (a[i + 3] == 0)
                for (int c = 0; c < 3; c++) maxTransparent = Math.Max(maxTransparent, b[i + c]);
            else
                for (int c = 0; c < 3; c++) maxOpaque = Math.Max(maxOpaque, Math.Abs(a[i + c] - b[i + c]));
        }
    }

    static NormalMapDecision? Decide(DdsFile dds)
    {
        var (mean, max) = ZDeviation(dds.DecodeLevel(0));
        for (int i = 0; i < dds.LevelCount; i++)
        {
            var px = dds.DecodeLevel(i).Pixels;
            for (int t = 3; t < px.Length; t += 4)
                if (px[t] != 255)
                    return new NormalMapDecision(false, "alpha is not constant 255 (BC5 has none)", mean, max);
        }
        if (mean > Bc5MaxMeanZDeviation || max > Bc5MaxZDeviation)
            return new NormalMapDecision(false, "stored z far from the rebuilt z", mean, max);
        return new NormalMapDecision(true, "alpha 255, z rebuilds", mean, max);
    }

    /// <summary>
    /// Mean and largest |stored z - sqrt(1 - x² - y²)| of a normal map's texels (R, G, B = x, y, z as v / 255 * 2 - 1),
    /// in 8-bit steps of the channel (1 step = 2/255).
    /// </summary>
    public static (double Mean, double Max) ZDeviation(RgbaImage image)
    {
        var p = image.Pixels;
        double sum = 0, max = 0;
        int n = p.Length / 4;
        for (int i = 0; i < n; i++)
        {
            double x = p[i * 4] / 255.0 * 2 - 1, y = p[i * 4 + 1] / 255.0 * 2 - 1, z = p[i * 4 + 2] / 255.0 * 2 - 1;
            double d = Math.Abs(z - Math.Sqrt(Math.Max(0, 1 - x * x - y * y))) * 127.5;
            sum += d;
            max = Math.Max(max, d);
        }
        return (sum / n, max);
    }

    static bool HasTransparentTexels(DdsFile dds)
    {
        for (int i = 0; i < dds.LevelCount; i++)
        {
            var (w, h) = MipChain.LevelSize(dds.Width, dds.Height, i);
            if (BlockCompression.Bc1HasTransparentTexels(dds.Levels[i], w, h)) return true;
        }
        return false;
    }

    static List<byte[]> Expand(DdsFile dds) =>
        Enumerable.Range(0, dds.LevelCount).Select(i => UncompressedPixels.EncodeA8R8G8B8(dds.DecodeLevel(i))).ToList();
}
