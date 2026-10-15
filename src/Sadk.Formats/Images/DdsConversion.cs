namespace Sadk.Formats.Images;

/// <summary>
/// What the conversion did to one DDS texture. <c>Bytes</c> is the source itself when nothing changed. For a BC1 → BC3
/// transcode, the largest per-channel colour error on opaque texels and the largest channel of a transparent texel
/// (which the source decodes black; <c>BlockCompression.TranscodeBc1ToBc3</c>).
/// </summary>
public sealed record DdsConversionResult(
    byte[] Bytes,
    bool Changed,
    DdsFormat SourceFormat,
    DdsFormat OutputFormat,
    int SourceLevels,
    int OutputLevels,
    int? Bc3MaxColourError,
    int? Bc3MaxTransparentError = null,
    bool CubeMap = false);

/// <summary>
/// The texture rules of the conversion (docs/remake/assets.md §6.2), independent of where a file lives; the job
/// decides which textures are UI textures or colour-index maps.
/// <list type="bullet">
/// <item><description>Cube maps stay as they are (the runtime reads their six faces itself).</description></item>
/// <item><description>Colour-index maps are never filtered, compressed or re-mipped (animation-models.md §3.15): A8R8G8B8 byte for
/// byte, other formats only expanded to A8R8G8B8 with their levels as they are.</description></item>
/// <item><description>DXT1 with a transparent texel in any level becomes DXT5 (BC3), every level transcoded (Godot's Vulkan path
/// uploads DXT1 without its one-bit alpha); DXT1 without one, DXT3, DXT5 and A8R8G8B8 keep their bytes. Every other uncompressed format is expanded to A8R8G8B8, the values exact,
/// so Godot's loader always gets a format it reads.</description></item>
/// <item><description><c>completeChain</c>: a chain that stops before 1 x 1 is completed from its last level (box filter, each new level
/// encoded in the output format: BC1 four-colour, BC2, BC3 or A8R8G8B8). UI textures keep theirs.</description></item>
/// </list>
/// </summary>
public static class DdsConversion
{
    public static DdsConversionResult Convert(byte[] source, bool completeChain, bool colourIndexMap)
    {
        var dds = DdsFile.Parse(source);
        var from = dds.Format;
        int n = dds.LevelCount;
        if (dds.IsCubeMap || (colourIndexMap && from == DdsFormat.A8R8G8B8))
            return new DdsConversionResult(source, false, from, from, n, n, null, null, dds.IsCubeMap);

        DdsFormat to;
        int? bc3Error = null, bc3Transparent = null;
        List<byte[]> levels;
        if (colourIndexMap)
        {
            to = DdsFormat.A8R8G8B8;
            levels = Expand(dds);
            completeChain = false;
        }
        else if (from == DdsFormat.Dxt1 && HasTransparentTexels(dds))
        {
            to = DdsFormat.Dxt5;
            levels = new List<byte[]>(n);
            int err = 0, transparent = 0;
            for (int i = 0; i < n; i++)
            {
                var (w, h) = MipChain.LevelSize(dds.Width, dds.Height, i);
                levels.Add(BlockCompression.TranscodeBc1ToBc3(dds.Levels[i], w, h, out int e, out int t));
                err = Math.Max(err, e);
                transparent = Math.Max(transparent, t);
            }
            bc3Error = err;
            bc3Transparent = transparent;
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
            return new DdsConversionResult(source, false, from, to, n, n, null);
        DdsFile output;
        if (to == from)
        {
            output = dds;
            output.SetLevels(levels);
        }
        else output = DdsFile.Create(to, dds.Width, dds.Height, levels);
        return new DdsConversionResult(output.ToArray(), true, from, to, n, levels.Count, bc3Error, bc3Transparent);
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
