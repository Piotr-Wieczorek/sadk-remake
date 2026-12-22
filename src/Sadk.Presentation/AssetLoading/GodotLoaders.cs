using Godot;
using Sadk.Engine.Assets;
using Sadk.Formats.Fonts;
using Sadk.Formats.Images;

namespace Sadk.Presentation.Assets;

/// <summary>
/// The loaders that make engine resources (docs/remake/assets.md §5.2, §6.1): textures, models, sounds, fonts, shaders.
/// Decoding (file → <c>Image</c>, stream objects) runs on any thread; textures reach the GPU in <c>Finish</c>, on the main
/// thread (assets.md §5.5).
/// </summary>
public static class GodotLoaders
{
    /// <summary>
    /// The picture formats Godot decodes from a buffer, by extension: the one table behind the texture loaders and
    /// <see cref="DecodePicture"/> (a <c>.dds</c> is <c>DecodeDds</c>'s, for its cube maps). A raw <c>.tga</c> or <c>.bmp</c> of a mod's
    /// reaches the <c>.png</c> loader imported (<c>PictureImporter</c>, the conversion's rule); this table's <c>.tga</c> is for a
    /// layer of the remake's formats.
    /// </summary>
    static readonly (string Extension, Func<Image, byte[], Error> Load)[] Pictures =
    {
        (".png", (i, b) => i.LoadPngFromBuffer(b)), (".jpg", (i, b) => i.LoadJpgFromBuffer(b)),
        (".webp", (i, b) => i.LoadWebpFromBuffer(b)), (".tga", (i, b) => i.LoadTgaFromBuffer(b)),
        (".ktx2", (i, b) => i.LoadKtxFromBuffer(b)),
    };

    public static void Register(AssetLoaders loaders)
    {
        loaders.Register(new AssetLoader<object>(AssetKinds.Texture, ".dds", s => DecodeDds(s.ReadAllBytes()), FinishTexture));
        foreach (var (ext, load) in Pictures)
            loaders.Register(new AssetLoader<object>(AssetKinds.Texture, ext, s => Decode(load, s.ReadAllBytes()), FinishTexture));

        loaders.Register(new AssetLoader<AudioStream>(AssetKinds.Sound, ".ogg",
            s => LoadOgg(s) ?? throw new InvalidDataException("Ogg Vorbis stream not readable")));
        loaders.Register(new AssetLoader<AudioStream>(AssetKinds.Sound, ".wav",
            s => AudioStreamWav.LoadFromBuffer(s.ReadAllBytes(), new Godot.Collections.Dictionary()) ?? throw new InvalidDataException("WAVE file not readable")));
        loaders.Register(new AssetLoader<AudioStream>(AssetKinds.Sound, ".mp3",
            s => AudioStreamMP3.LoadFromBuffer(s.ReadAllBytes()) ?? throw new InvalidDataException("MP3 stream not readable")));

        ModelLoader.Register(loaders);

        loaders.Register(new AssetLoader<FontFile>(AssetKinds.Font, ".fnt", DecodeBitmapFont));
        // vector fonts are drawn as the project draws its default font (gui/theme/default_font_*: multichannel signed
        // distance fields, mipmaps, antialiasing, hinting, subpixel positioning; Godot applies those to its built-in
        // font only, ThemeDB::initialize_theme). The settings are read here, on the main thread; fonts decode on any thread
        ProjectFontLook look = ProjectFontLook.Read();
        foreach (var ext in new[] { ".ttf", ".otf" })
            loaders.Register(new AssetLoader<FontFile>(AssetKinds.Font, ext, s => look.Apply(new FontFile { Data = s.ReadAllBytes() })));

        // Shaders: made by the vfs:// loader on the main thread, so Godot's preprocessor resolves their includes through the
        // virtual file system (a mod's file replaces an include for every shader) and a shader recompiles when an include
        // changes; asked for either way, it is the same resource (renderer.md §7.2)
        loaders.Register(new AssetLoader<string>(AssetKinds.Shader, ".gdshader",
            s => VfsResourceLoader.PathOf(s.Entry.Path),
            path => ResourceLoader.Load<Shader>(path) ?? throw new InvalidDataException($"{path}: not loaded (is the vfs:// loader registered?)")));
    }

    /// <summary>
    /// A 2D picture file as an image on the CPU, in the format the file has (the BC formats as they are), for a texture the
    /// caller builds itself (the terrain's picture arrays); null for a file whose extension no picture loader reads.
    /// </summary>
    public static Image? DecodePicture(string extension, byte[] bytes)
    {
        if (extension == ".dds") return DecodeDds(bytes) as Image ?? throw new InvalidDataException("a cube map, not a 2D picture");
        foreach (var (ext, load) in Pictures)
            if (ext == extension) return Decode(load, bytes);
        return null;
    }

    /// <summary>
    /// A DDS file: Godot's loader for 2D textures; cube maps (the caps2 cube bit) face by face, since Godot's loader reads
    /// only the first face [viewer].
    /// </summary>
    /// <summary>
    /// An Ogg Vorbis file without a managed copy of it (a music track is several megabytes, a copy of it an object on the large
    /// object heap): a file of a folder on disk (<see cref="DirectoryLayer"/>: the converted data, a folder mod) Godot reads by
    /// its path itself; an import's bytes (a mod's file in an original format) are handed over as they are; any other file (a
    /// mod's or a package's archive, a folder below another layer, a file in memory) is read into a pooled buffer, handed over
    /// as a span (a stream that cannot tell its length whole, as before).
    /// </summary>
    static AudioStreamOggVorbis? LoadOgg(AssetSource s)
    {
        if (s.Imported is { } imported) return AudioStreamOggVorbis.LoadFromBuffer(imported.Main.Bytes.AsSpan());
        if (s.Entry.Layer is DirectoryLayer disk) return AudioStreamOggVorbis.LoadFromFile(disk.FullPath(s.Entry));
        using var stream = s.Open();
        if (!stream.CanSeek) return AudioStreamOggVorbis.LoadFromBuffer(s.ReadAllBytes());
        int length = checked((int)stream.Length);
        byte[] buffer = System.Buffers.ArrayPool<byte>.Shared.Rent(length);
        try
        {
            stream.ReadExactly(buffer, 0, length);
            return AudioStreamOggVorbis.LoadFromBuffer(buffer.AsSpan(0, length));
        }
        finally
        {
            System.Buffers.ArrayPool<byte>.Shared.Return(buffer);
        }
    }

    static object DecodeDds(byte[] b)
    {
        if (DdsFile.PeekIsCubeMap(b)) return DecodeCube(DdsFile.Parse(b));
        var img = new Image();
        var err = img.LoadDdsFromBuffer(b);
        if (err != Error.Ok) throw new InvalidDataException($"DDS not readable: {err}");
        return img;
    }

    /// <summary>
    /// The six faces of a cube map, in any format <c>DdsFile</c> reads (the BC formats Godot uploads as they are, every
    /// other format decoded to RGBA8). A chain that stops short of 1 x 1 keeps only level 0, decompressed and regenerated.
    /// </summary>
    static Godot.Collections.Array<Image> DecodeCube(DdsFile dds)
    {
        Image.Format? gpu = dds.Format switch
        {
            DdsFormat.Dxt1 => Image.Format.Dxt1, DdsFormat.Dxt3 => Image.Format.Dxt3, DdsFormat.Dxt5 => Image.Format.Dxt5,
            DdsFormat.Bc5 => Image.Format.RgtcRg, DdsFormat.Bc7 => Image.Format.BptcRgba,
            _ => null,
        };
        bool complete = dds.LevelCount == MipChain.FullLength(dds.Width, dds.Height);
        int levels = complete ? dds.LevelCount : 1;
        var faces = new Godot.Collections.Array<Image>();
        for (int f = 0; f < dds.Faces.Length; f++)
        {
            var data = Concat(gpu is null
                ? Enumerable.Range(0, levels).Select(l => dds.DecodeLevel(l, f).Pixels)
                : dds.Faces[f].Take(levels));
            var img = Image.CreateFromData(dds.Width, dds.Height, complete, gpu ?? Image.Format.Rgba8, data);
            if (!complete)
            {
                if (img.IsCompressed()) img.Decompress();
                img.GenerateMipmaps();
            }
            faces.Add(img);
        }
        return faces;
    }

    static byte[] Concat(IEnumerable<byte[]> levels)
    {
        var parts = levels.ToList();
        var all = new byte[parts.Sum(p => p.Length)];
        int at = 0;
        foreach (var p in parts) { p.CopyTo(all, at); at += p.Length; }
        return all;
    }

    static Image Decode(Func<Image, byte[], Error> load, byte[] bytes)
    {
        var img = new Image();
        var err = load(img, bytes);
        if (err != Error.Ok) throw new InvalidDataException($"image not readable: {err}");
        return img;
    }

    static object FinishTexture(object decoded) => decoded switch
    {
        Image img => ImageTexture.CreateFromImage(img),
        Godot.Collections.Array<Image> faces => CreateCube(faces),
        _ => throw new InvalidOperationException(decoded.GetType().Name),
    };

    static Cubemap CreateCube(Godot.Collections.Array<Image> faces)
    {
        var cube = new Cubemap();
        var err = cube.CreateFromImages(faces);
        if (err != Error.Ok) throw new InvalidDataException($"cube map: {err}");
        return cube;
    }

    /// <summary>
    /// A converted BMFont (assets.md §6.1: Unicode ids, padding already applied, one page) built through the
    /// <c>FontFile</c> API the way Godot's own bitmap-font loader builds it, so the page comes from the virtual file system
    /// (Godot's <c>LoadBitmapFont</c> reads only real files).
    /// </summary>
    static FontFile DecodeBitmapFont(AssetSource s)
    {
        var bmf = BmFont.Parse(System.Text.Encoding.UTF8.GetString(s.ReadAllBytes()));
        // the page beside it: the import's own for a raw font a mod ships (FontImporter), else the file system's
        var pageBytes = (bmf.PageFile is null ? null : s.ReadSibling(bmf.PageFile))
                        ?? throw new InvalidDataException($"font page {bmf.PageFile} not found");
        var page = new Image();
        var err = page.LoadPngFromBuffer(pageBytes);
        if (err != Error.Ok) throw new InvalidDataException($"font page {bmf.PageFile}: {err}");

        int baseSize = Math.Abs(bmf.Size) > 0 ? Math.Abs(bmf.Size) : bmf.LineHeight;
        var size = new Vector2I(baseSize, 0);
        var font = new FontFile
        {
            FixedSize = baseSize,
            FixedSizeScaleMode = TextServer.FixedSizeScaleMode.IntegerOnly,
            Antialiasing = TextServer.FontAntialiasing.None,
            GenerateMipmaps = false,
        };
        font.SetTextureImage(0, size, 0, page);
        font.SetCacheAscent(0, baseSize, bmf.Base);
        font.SetCacheDescent(0, baseSize, bmf.LineHeight - bmf.Base);
        foreach (var g in bmf.Glyphs)
        {
            font.SetGlyphTextureIdx(0, size, g.Id, 0);
            font.SetGlyphUVRect(0, size, g.Id, new Rect2(g.X, g.Y, g.Width, g.Height));
            font.SetGlyphOffset(0, size, g.Id, new Vector2(g.XOffset, g.YOffset - bmf.Base));
            font.SetGlyphSize(0, size, g.Id, new Vector2(g.Width, g.Height));
            font.SetGlyphAdvance(0, baseSize, g.Id, new Vector2(g.XAdvance, 0));
        }
        return font;
    }

    /// <summary>
    /// The distance range of the vector fonts' multichannel signed distance fields, in texels of the field (Godot's default
    /// is 8). The remake's own choice: the UI's text shader (<c>ui/text/garamond.gdshader</c>) draws outlines, a heavier
    /// stroke and soft shadows from the field, which reach only half the range beyond a glyph's edge.
    /// </summary>
    public const int VectorMsdfPixelRange = 16;

    /// <summary>
    /// The project's settings for drawing its default font, applied to the vector fonts the game loads.
    /// </summary>
    readonly record struct ProjectFontLook(bool Msdf, bool Mipmaps, TextServer.FontAntialiasing Antialiasing,
        TextServer.Hinting Hinting, TextServer.SubpixelPositioning Subpixel)
    {
        public static ProjectFontLook Read() => new(
            (bool)ProjectSettings.GetSetting("gui/theme/default_font_multichannel_signed_distance_field", false),
            (bool)ProjectSettings.GetSetting("gui/theme/default_font_generate_mipmaps", false),
            (TextServer.FontAntialiasing)(int)ProjectSettings.GetSetting("gui/theme/default_font_antialiasing", (int)TextServer.FontAntialiasing.Gray),
            (TextServer.Hinting)(int)ProjectSettings.GetSetting("gui/theme/default_font_hinting", (int)TextServer.Hinting.Light),
            (TextServer.SubpixelPositioning)(int)ProjectSettings.GetSetting("gui/theme/default_font_subpixel_positioning", (int)TextServer.SubpixelPositioning.Auto));

        public FontFile Apply(FontFile font)
        {
            font.MultichannelSignedDistanceField = Msdf;
            font.MsdfPixelRange = VectorMsdfPixelRange;
            font.GenerateMipmaps = Mipmaps;
            font.Antialiasing = Antialiasing;
            font.Hinting = Hinting;
            font.SubpixelPositioning = Subpixel;
            return font;
        }
    }
}
