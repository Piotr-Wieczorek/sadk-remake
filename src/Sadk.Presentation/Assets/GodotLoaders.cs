using System.Buffers.Binary;
using Godot;
using Sadk.Engine.Assets;
using Sadk.Formats.Fonts;

namespace Sadk.Presentation.Assets;

/// <summary>
/// The loaders that make engine resources (docs/remake/assets.md §5.2, §6.1): textures, models, sounds, fonts, shaders.
/// Decoding (file → <c>Image</c>, stream objects) runs on any thread; textures reach the GPU in <c>Finish</c>, on the main
/// thread (assets.md §5.5).
/// </summary>
public static class GodotLoaders
{
    public static void Register(AssetLoaders loaders)
    {
        loaders.Register(new AssetLoader<object>(AssetKinds.Texture, ".dds", s => DecodeDds(s.ReadAllBytes()), FinishTexture));
        foreach (var (ext, load) in new (string, Func<Image, byte[], Error>)[]
                 {
                     (".png", (i, b) => i.LoadPngFromBuffer(b)), (".jpg", (i, b) => i.LoadJpgFromBuffer(b)),
                     (".webp", (i, b) => i.LoadWebpFromBuffer(b)), (".tga", (i, b) => i.LoadTgaFromBuffer(b)),
                     (".ktx2", (i, b) => i.LoadKtxFromBuffer(b)),
                 })
            loaders.Register(new AssetLoader<object>(AssetKinds.Texture, ext, s => DecodeImage(s, load), FinishTexture));

        loaders.Register(new AssetLoader<AudioStream>(AssetKinds.Sound, ".ogg",
            s => AudioStreamOggVorbis.LoadFromBuffer(s.ReadAllBytes()) ?? throw new InvalidDataException("Ogg Vorbis stream not readable")));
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
    /// A DDS file: Godot's loader for 2D textures; cube maps (caps2 0xFE00) face by face, since Godot's loader reads
    /// only the first face [viewer].
    /// </summary>
    static object DecodeDds(byte[] b)
    {
        if (b.Length < 128 || BinaryPrimitives.ReadUInt32LittleEndian(b) != 0x20534444) throw new InvalidDataException("not a DDS file");
        if ((BinaryPrimitives.ReadUInt32LittleEndian(b.AsSpan(112)) & 0xFE00) == 0xFE00) return DecodeCube(b);
        var img = new Image();
        var err = img.LoadDdsFromBuffer(b);
        if (err != Error.Ok) throw new InvalidDataException($"DDS not readable: {err}");
        return img;
    }

    static Godot.Collections.Array<Image> DecodeCube(byte[] b)
    {
        int h = BinaryPrimitives.ReadInt32LittleEndian(b.AsSpan(12)), w = BinaryPrimitives.ReadInt32LittleEndian(b.AsSpan(16));
        int mips = Math.Max(1, BinaryPrimitives.ReadInt32LittleEndian(b.AsSpan(28)));
        string fourcc = System.Text.Encoding.ASCII.GetString(b, 84, 4);
        (Image.Format fmt, int block, int bpp) = fourcc switch
        {
            "DXT1" => (Image.Format.Dxt1, 8, 0), "DXT3" => (Image.Format.Dxt3, 16, 0), "DXT5" => (Image.Format.Dxt5, 16, 0),
            _ when BinaryPrimitives.ReadInt32LittleEndian(b.AsSpan(88)) == 32 => (Image.Format.Rgba8, 0, 4),
            _ => throw new NotSupportedException($"cube map format {fourcc}"),
        };
        int Bytes(int mw, int mh) => block > 0 ? Math.Max(1, (mw + 3) / 4) * Math.Max(1, (mh + 3) / 4) * block : mw * mh * bpp;
        int full = 1 + (int)Math.Floor(Math.Log2(Math.Max(w, h)));
        int faceBytes = 0;
        for (int i = 0, mw = w, mh = h; i < mips; i++, mw = Math.Max(1, mw / 2), mh = Math.Max(1, mh / 2)) faceBytes += Bytes(mw, mh);
        bool complete = mips == full;
        var faces = new Godot.Collections.Array<Image>();
        for (int f = 0; f < 6; f++)
        {
            var data = new byte[complete ? faceBytes : Bytes(w, h)];
            Array.Copy(b, 128 + f * faceBytes, data, 0, data.Length);
            if (bpp == 4) for (int k = 0; k < data.Length; k += 4) (data[k], data[k + 2]) = (data[k + 2], data[k]);   // BGRA → RGBA
            var img = Image.CreateFromData(w, h, complete, fmt, data);
            if (!complete)
            {
                if (img.IsCompressed()) img.Decompress();
                img.GenerateMipmaps();
            }
            faces.Add(img);
        }
        return faces;
    }

    static Image DecodeImage(AssetSource s, Func<Image, byte[], Error> load)
    {
        var img = new Image();
        var err = load(img, s.ReadAllBytes());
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
        var pageEntry = (bmf.PageFile is null ? null : s.Sibling(bmf.PageFile))
                        ?? throw new InvalidDataException($"font page {bmf.PageFile} not found");
        var page = new Image();
        var err = page.LoadPngFromBuffer(s.Vfs.ReadAllBytes(pageEntry));
        if (err != Error.Ok) throw new InvalidDataException($"font page {pageEntry}: {err}");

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
