using Sadk.Engine;
using Sadk.Engine.Content;
using Sadk.Formats.Images;

namespace Core.MapEditor.Content;

/// <summary>
/// Where a texture's normal or depth map comes from (docs/remake/map-editor.md §4.4): none, a file given, or generated.
/// </summary>
[ModApi(Since = "0.3")]
public enum ReliefSource { None, Given, Generated }

/// <summary>
/// A texture's pictures before they are stored: the colour picture, its normal and depth map where it has them, all of one size
/// (sides powers of two).
/// </summary>
[ModApi(Since = "0.3")]
public sealed record TextureImages(RgbaImage Picture, RgbaImage? Normal, RgbaImage? Depth);

/// <summary>
/// How the New texture dialog makes a texture's maps and stores them (docs/remake/map-editor.md §4.4):
/// <list type="bullet">
/// <item><description><b>Generated maps</b> are made as renderer.md §25 item 3 makes them from the base game's (<see cref="ReliefMaps"/>):
/// a depth map integrated from a given normal map; a normal map derived from a given depth map, or, with neither given, both from the
/// picture's luminance (weaker: a picture holds colour, not shape).</description></item>
/// <item><description><b>Stored</b> as the converter stores the base game's textures (docs/remake/assets.md §6.2): the picture BC7, the
/// normal map BC5 (x and y; the terrain's shaders rebuild z), the depth map BC4, each a DDS with its whole mip chain (a normal map's
/// levels made unit length again).</description></item>
/// </list>
/// The remake's own: the original has no textures of a map's own. Nothing here needs a screen.
/// </summary>
[ModApi(Since = "0.3")]
public static class TextureMaking
{
    /// <summary>
    /// The longest side a texture keeps (the base game's ground textures are at most 1024; the remake's own limit, a setting of the
    /// editor's code).
    /// </summary>
    public static int MaxSide { get; set; } = 1024;

    /// <summary>
    /// The sense of the green channel of a generated normal map: that of the base game's terrain normal maps, as their integration
    /// finds it (<see cref="ReliefMaps.HeightFromNormals"/>; [known] measured on <c>z_meadow_00_n.dds</c>, <c>ContentTextureTests</c>).
    /// </summary>
    public static int Green { get; set; } = 1;

    /// <summary>
    /// The side a picture's side is made: the nearest power of two (the larger one on a tie), at most <see cref="MaxSide"/>.
    /// </summary>
    public static int SideFor(int side)
    {
        int lower = 1;
        while (lower * 2 <= side) lower *= 2;
        int upper = lower == side ? side : lower * 2;
        int pick = side - lower < upper - side ? lower : upper;
        return Math.Clamp(pick, 4, MaxSide);
    }

    /// <summary>
    /// The maps of a texture from its picture and what is given. The images must have the picture's size (power-of-two sides).
    /// </summary>
    /// <param name="picture">the colour picture</param>
    /// <param name="normal">where the normal map comes from</param>
    /// <param name="givenNormal">the given normal map (x, y, z in red, green, blue), for <see cref="ReliefSource.Given"/></param>
    /// <param name="depth">where the depth map comes from</param>
    /// <param name="givenDepth">the given depth map (grey, white the top), for <see cref="ReliefSource.Given"/></param>
    /// <param name="strength">how strongly a generated normal map follows the height (texels of rise for the whole range of the depth)</param>
    public static TextureImages Maps(RgbaImage picture, ReliefSource normal, RgbaImage? givenNormal, ReliefSource depth, RgbaImage? givenDepth,
        double strength)
    {
        int w = picture.Width, h = picture.Height;
        void Check(RgbaImage? image, string what)
        {
            if (image is not null && (image.Width != w || image.Height != h))
                throw new ArgumentException($"the {what} is {image.Width} x {image.Height}, the picture {w} x {h}");
        }
        Check(givenNormal, "normal map");
        Check(givenDepth, "depth map");
        float[]? pictureHeight = null;
        float[] FromPicture() => pictureHeight ??= ReliefMaps.HeightFromPicture(picture);

        RgbaImage? n = normal switch
        {
            ReliefSource.Given => givenNormal ?? throw new ArgumentException("no normal map given"),
            ReliefSource.Generated => ReliefMaps.Normals(depth == ReliefSource.Given && givenDepth is not null
                ? ReliefMaps.HeightFromDepth(givenDepth) : FromPicture(), w, h, strength, Green),
            _ => null,
        };
        RgbaImage? d = depth switch
        {
            ReliefSource.Given => givenDepth ?? throw new ArgumentException("no depth map given"),
            ReliefSource.Generated when normal == ReliefSource.Given && givenNormal is not null =>
                ReliefMaps.Depth(ReliefMaps.HeightFromNormals(givenNormal).Height, w, h),
            ReliefSource.Generated => Grey(FromPicture(), w, h),
            _ => null,
        };
        return new TextureImages(picture, n, d);
    }

    /// <summary>
    /// The picture as stored: BC7 with its whole mip chain.
    /// </summary>
    public static byte[] Colour(RgbaImage picture) => Dds(DdsFormat.Bc7, picture, MipChain.Below(picture));

    /// <summary>
    /// The normal map as stored: BC5 with its whole mip chain, each level's normals unit length.
    /// </summary>
    public static byte[] NormalMap(RgbaImage normal) => Dds(DdsFormat.Bc5, normal, ReliefMaps.NormalLevels(normal));

    /// <summary>
    /// The depth map as stored: BC4 (its red) with its whole mip chain.
    /// </summary>
    public static byte[] DepthMap(RgbaImage depth) => Dds(DdsFormat.Bc4, depth, MipChain.Below(depth));

    /// <summary>
    /// A picture at another size, each texel the bilinear mean of the source around its centre, the edges wrapping round (a ground
    /// texture tiles); the picture itself when its size is the size asked.
    /// </summary>
    public static RgbaImage Fit(RgbaImage source, int width, int height)
    {
        if (source.Width == width && source.Height == height) return source;
        var img = new RgbaImage(width, height);
        int sw = source.Width, sh = source.Height;
        // shrinking far: the source is averaged over boxes first, so the bilinear samples see every texel
        while (sw >= width * 2 && sh >= height * 2 && sw % 2 == 0 && sh % 2 == 0)
        {
            source = Half(source);
            (sw, sh) = (source.Width, source.Height);
        }
        var s = source.Pixels;
        Parallel.For(0, height, y =>
        {
            double fy = (y + 0.5) * sh / height - 0.5;
            int y0 = (int)Math.Floor(fy);
            double ty = fy - y0;
            int ya = ((y0 % sh) + sh) % sh, yb = (ya + 1) % sh;
            for (int x = 0; x < width; x++)
            {
                double fx = (x + 0.5) * sw / width - 0.5;
                int x0 = (int)Math.Floor(fx);
                double tx = fx - x0;
                int xa = ((x0 % sw) + sw) % sw, xb = (xa + 1) % sw;
                for (int ch = 0; ch < 4; ch++)
                {
                    double top = s[(ya * sw + xa) * 4 + ch] * (1 - tx) + s[(ya * sw + xb) * 4 + ch] * tx;
                    double bottom = s[(yb * sw + xa) * 4 + ch] * (1 - tx) + s[(yb * sw + xb) * 4 + ch] * tx;
                    img.Pixels[(y * width + x) * 4 + ch] = (byte)Math.Clamp(Math.Round(top * (1 - ty) + bottom * ty), 0, 255);
                }
            }
        });
        return img;
    }

    static RgbaImage Half(RgbaImage source)
    {
        int w = source.Width / 2, h = source.Height / 2;
        var img = new RgbaImage(w, h);
        var s = source.Pixels;
        for (int y = 0; y < h; y++)
            for (int x = 0; x < w; x++)
                for (int ch = 0; ch < 4; ch++)
                {
                    int a = ((2 * y) * source.Width + 2 * x) * 4 + ch, b = a + source.Width * 4;
                    img.Pixels[(y * w + x) * 4 + ch] = (byte)((s[a] + s[a + 4] + s[b] + s[b + 4] + 2) / 4);
                }
        return img;
    }

    /// <summary>
    /// The first level of a stored map, decoded (a texture taken up again in the dialog).
    /// </summary>
    public static RgbaImage Decode(byte[] dds) => DdsFile.Parse(dds).DecodeLevel(0);

    /// <summary>
    /// The picture's mean colour, opaque: the minimap colour a new texture starts with.
    /// </summary>
    public static Rgba MeanColour(RgbaImage picture)
    {
        long r = 0, g = 0, b = 0;
        int n = picture.Width * picture.Height;
        var p = picture.Pixels;
        for (int i = 0; i < n; i++)
        {
            r += p[i * 4];
            g += p[i * 4 + 1];
            b += p[i * 4 + 2];
        }
        return new Rgba((byte)((r + n / 2) / n), (byte)((g + n / 2) / n), (byte)((b + n / 2) / n), 255);
    }

    /// <summary>
    /// A texture of the map's own from its maps and settings (<paramref name="template"/>: key, names, flags, tiling, depth, look, edge),
    /// its maps stored.
    /// </summary>
    public static OwnTexture Make(OwnTexture template, TextureImages images) => template with
    {
        Picture = Colour(images.Picture),
        Normal = images.Normal is { } n ? NormalMap(n) : null,
        DepthMap = images.Depth is { } d ? DepthMap(d) : null,
    };

    static RgbaImage Grey(float[] height, int w, int h)
    {
        var img = new RgbaImage(w, h);
        for (int i = 0; i < height.Length; i++)
        {
            byte v = (byte)Math.Clamp(Math.Round(height[i] * 255, MidpointRounding.AwayFromZero), 0, 255);
            img.Pixels[i * 4] = img.Pixels[i * 4 + 1] = img.Pixels[i * 4 + 2] = v;
            img.Pixels[i * 4 + 3] = 255;
        }
        return img;
    }

    static byte[] Dds(DdsFormat format, RgbaImage top, IEnumerable<RgbaImage> below) =>
        DdsFile.Create(format, top.Width, top.Height, new[] { top }.Concat(below).Select(l => DdsFile.EncodeLevel(format, l))).ToArray();
}
