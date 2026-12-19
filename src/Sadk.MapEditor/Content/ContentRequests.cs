using System.Text;
using Core.MapEditor.Generate;
using Sadk.Engine;
using Sadk.Engine.Content;
using Sadk.Formats.Audio;
using Sadk.Formats.Images;
using Sadk.Formats.Settings;

namespace Core.MapEditor.Content;

/// <summary>
/// What the New texture dialog (and <c>core.mapeditor.content.texture</c>) asks for (docs/remake/map-editor.md §4.4): the files, how
/// the normal and depth maps come about, the tiling, depth, look and edge, the ground flags, the minimap colour and the names. A
/// texture changed (<see cref="Key"/>) keeps what is not given again: its picture without a new file, a given map without a new
/// file.
/// </summary>
[ModApi(Since = "0.3")]
public sealed record TextureRequest
{
    /// <summary>
    /// The texture changed, or null for a new one.
    /// </summary>
    public string? Key { get; init; }

    /// <summary>
    /// The name by language code.
    /// </summary>
    public IReadOnlyDictionary<string, string> Names { get; init; } = new SortedDictionary<string, string>(StringComparer.Ordinal);

    /// <summary>
    /// The picture's file (PNG, or any picture Godot reads); empty keeps a changed texture's picture.
    /// </summary>
    public string Picture { get; init; } = "";

    /// <summary>
    /// Where the normal map comes from, and its file when given (empty keeps a changed texture's map).
    /// </summary>
    public ReliefSource Normal { get; init; } = ReliefSource.Generated;

    /// <inheritdoc cref="Normal"/>
    public string NormalFile { get; init; } = "";

    /// <summary>
    /// Where the depth map comes from, and its file when given (empty keeps a changed texture's map).
    /// </summary>
    public ReliefSource Depth { get; init; } = ReliefSource.Generated;

    /// <inheritdoc cref="Depth"/>
    public string DepthFile { get; init; } = "";

    /// <summary>
    /// How strongly a generated normal map follows the height: texels of rise over the depth map's whole range (the remake's
    /// design value 8: the base game's normal maps' slopes, [inferred] by eye against <c>z_meadow_00_n</c>).
    /// </summary>
    public double Strength { get; init; } = 8;

    /// <summary>
    /// How many world units one picture covers on the ground (the pattern's <c>texScale</c> is its inverse); the normal and depth
    /// maps tile the same.
    /// </summary>
    public float TileSize { get; init; } = 10;

    /// <summary>
    /// How deep the depth map reaches below the ground, in world units (<c>parallaxHeight</c>; the original's default 0,
    /// <c>TerrainPatternDef::ctor</c> S 006ba3f0).
    /// </summary>
    public float ParallaxDepth { get; init; }

    /// <summary>
    /// The look (a type of <c>shaders/terrain/types.xml</c>) and the edge (a transition mask of <c>graphics.xml</c>).
    /// </summary>
    public int Type { get; init; }

    /// <inheritdoc cref="Type"/>
    public int Transition { get; init; }

    /// <summary>
    /// The look by name (a look of the map's own or a mod's, <see cref="OwnTexture.Look"/>), or null for the numbered look of
    /// <see cref="Type"/>.
    /// </summary>
    public string? Look { get; init; }

    /// <summary>
    /// The ground flags (<see cref="OwnTexture"/>); a new texture is ground to build and plant on, as the base game's meadows.
    /// </summary>
    public bool Blocked { get; init; }

    /// <inheritdoc cref="Blocked"/>
    public bool ForBuilding { get; init; } = true;

    /// <inheritdoc cref="Blocked"/>
    public bool ForMining { get; init; }

    /// <inheritdoc cref="Blocked"/>
    public bool ForShip { get; init; }

    /// <inheritdoc cref="Blocked"/>
    public bool ForPlanting { get; init; } = true;

    /// <summary>
    /// The minimap colour; null takes the picture's mean colour.
    /// </summary>
    public Rgba? MiniMapColor { get; init; }

    /// <summary>
    /// The request of a texture of the map's own as it is (to change it): its values, no files.
    /// </summary>
    public static TextureRequest Of(OwnTexture t) => new()
    {
        Key = t.Key, Names = t.Names, Normal = t.Normal is null ? ReliefSource.None : ReliefSource.Given,
        Depth = t.DepthMap is null ? ReliefSource.None : ReliefSource.Given, TileSize = t.TexScale > 0 ? 1 / t.TexScale : 10,
        ParallaxDepth = t.Depth, Type = t.Type, Look = t.Look, Transition = t.Transition, Blocked = t.Blocked, ForBuilding = t.ForBuilding,
        ForMining = t.ForMining, ForShip = t.ForShip, ForPlanting = t.ForPlanting, MiniMapColor = t.MiniMapColor,
    };

    /// <summary>
    /// A new texture's values from the map's terrain: the tiling of its base patterns of the type (the middle one), the rest as
    /// <see cref="TextureRequest"/>'s defaults.
    /// </summary>
    public static TextureRequest Defaults(IReadOnlyList<TerrainPattern> patterns, int type = 0)
    {
        var sizes = patterns.Where(p => p.Alias is null && p.Type == type && p.TexScale[0] > 0).Select(p => 1 / p.TexScale[0]).Order().ToList();
        return new TextureRequest { Type = type, TileSize = sizes.Count > 0 ? sizes[sizes.Count / 2] : 10 };
    }

    /// <summary>
    /// The pictures the request gives, read and made the stored size (<see cref="TextureMaking.SideFor"/>): the colour picture (a
    /// changed texture's own when no file is given) and the maps made as asked. <paramref name="load"/> reads a file
    /// (<see cref="ContentFiles.Picture"/>).
    /// </summary>
    public TextureImages Images(OwnTexture? old, Func<string, RgbaImage>? load = null)
    {
        load ??= ContentFiles.Picture;
        RgbaImage picture;
        if (Picture.Length > 0)
        {
            var read = load(Picture);
            picture = TextureMaking.Fit(read, TextureMaking.SideFor(read.Width), TextureMaking.SideFor(read.Height));
        }
        else picture = old is not null ? TextureMaking.Decode(old.Picture) : throw new ArgumentException(Sadk.Engine.Text.Locale.Fetch("!core.mapeditor.content.nopicture"));
        RgbaImage? Given(string file) => file.Length > 0 ? TextureMaking.Fit(load(file), picture.Width, picture.Height) : null;
        var normal = Normal == ReliefSource.Given ? Given(NormalFile) : null;
        var depth = Depth == ReliefSource.Given ? Given(DepthFile) : null;
        // a map kept from the texture changed counts as given to the other's generation
        if (Normal == ReliefSource.Given && normal is null && old?.Normal is { } on && Depth == ReliefSource.Generated) normal = ReliefFromStored(on, picture);
        if (Depth == ReliefSource.Given && depth is null && old?.DepthMap is { } od && Normal == ReliefSource.Generated) depth = Fitted(TextureMaking.Decode(od), picture);
        var normalSource = Normal == ReliefSource.Given && normal is null ? ReliefSource.None : Normal;
        var depthSource = Depth == ReliefSource.Given && depth is null ? ReliefSource.None : Depth;
        return TextureMaking.Maps(picture, normalSource, normal, depthSource, depth, Strength);
    }

    /// <summary>
    /// The texture of the request in a content (<paramref name="key"/> its key there), its maps stored; a map given without a new file
    /// is the changed texture's, kept to the byte.
    /// </summary>
    public OwnTexture Make(string key, OwnTexture? old, Func<string, RgbaImage>? load = null)
    {
        var images = Images(old, load);
        float scale = TileSize > 0 ? 1 / TileSize : 1;
        var made = TextureMaking.Make(new OwnTexture
        {
            Key = key, Names = Names, Blocked = Blocked, ForBuilding = ForBuilding, ForMining = ForMining, ForShip = ForShip,
            ForPlanting = ForPlanting, MiniMapColor = MiniMapColor ?? TextureMaking.MeanColour(images.Picture), TexScale = scale,
            NrmScale = scale, Depth = Math.Max(0, ParallaxDepth), Type = Type, Look = Look, Transition = Transition, Picture = [],
        }, images);
        if (old is null) return made;
        // what is kept stays as it was stored
        return made with
        {
            Picture = Picture.Length == 0 ? old.Picture : made.Picture,
            Normal = Normal == ReliefSource.Given && NormalFile.Length == 0 && old.Normal is not null ? old.Normal : made.Normal,
            DepthMap = Depth == ReliefSource.Given && DepthFile.Length == 0 && old.DepthMap is not null ? old.DepthMap : made.DepthMap,
        };
    }

    static RgbaImage ReliefFromStored(byte[] dds, RgbaImage picture)
    {
        var n = Fitted(TextureMaking.Decode(dds), picture);
        // a stored BC5 map holds x and y; z is made again
        for (int i = 0; i < n.Width * n.Height; i++)
        {
            double x = n.Pixels[i * 4] / 127.5 - 1, y = n.Pixels[i * 4 + 1] / 127.5 - 1;
            n.Pixels[i * 4 + 2] = (byte)Math.Round((Math.Sqrt(Math.Max(0, 1 - x * x - y * y)) + 1) * 127.5);
        }
        return n;
    }

    static RgbaImage Fitted(RgbaImage image, RgbaImage like) =>
        image.Width == like.Width && image.Height == like.Height ? image : TextureMaking.Fit(image, like.Width, like.Height);
}

/// <summary>
/// What the New sound dialog (and <c>core.mapeditor.content.sound</c>) asks for (docs/remake/map-editor.md §4.2): the audio file, the
/// name and the range it is heard over; a sound changed (<see cref="Key"/>) keeps its file when none is given.
/// </summary>
[ModApi(Since = "0.3")]
public sealed record SoundRequest
{
    /// <summary>
    /// The sound changed, or null for a new one.
    /// </summary>
    public string? Key { get; init; }

    /// <inheritdoc cref="TextureRequest.Names"/>
    public IReadOnlyDictionary<string, string> Names { get; init; } = new SortedDictionary<string, string>(StringComparer.Ordinal);

    /// <summary>
    /// The audio file: Ogg Vorbis or WAVE (any WAVE the game reads; stored as 16-bit PCM). Empty keeps a changed sound's.
    /// </summary>
    public string File { get; init; } = "";

    /// <summary>
    /// How far it is heard, in world units (<c>sn_set2DDistance</c>).
    /// </summary>
    public float Range { get; init; } = 50;

    /// <summary>
    /// Its volume, 0 to 255 (<c>sn_setVolume</c>).
    /// </summary>
    public int Volume { get; init; } = 64;

    /// <summary>
    /// The values a new sound starts with: those of the base game's first ambient sound (its range, volume, priority, looping; all of
    /// the base game's are alike, <c>sounds.lua</c>), the request's own without one.
    /// </summary>
    public static SoundRequest Defaults(IEnumerable<SoundDef> ambients) =>
        ambients.FirstOrDefault(s => s.Type == SoundType.Ambient) is { } first
            ? new SoundRequest { Range = first.Distance2D > 0 ? first.Distance2D : 50, Volume = first.Volume }
            : new SoundRequest();

    /// <summary>
    /// The sound of the request in a content (<paramref name="key"/> its key there): its file read and checked, a WAVE stored as 16-bit
    /// PCM; the base game's first ambient sound's priority, looping and 3D switch (<paramref name="like"/>), else an ambient
    /// sound's defaults.
    /// </summary>
    public OwnSound Make(string key, OwnSound? old, SoundDef? like, Func<string, byte[]>? read = null)
    {
        read ??= System.IO.File.ReadAllBytes;
        byte[] audio;
        string extension;
        if (File.Length > 0) (audio, extension) = ContentFiles.Audio(read(File), File);
        else if (old is not null) (audio, extension) = (old.Audio, old.Extension);
        else throw new ArgumentException(Sadk.Engine.Text.Locale.Fetch("!core.mapeditor.content.nosound"));
        return new OwnSound
        {
            Key = key, Names = Names, Audio = audio, Extension = extension, Range = Math.Max(1, Range), Volume = Math.Clamp(Volume, 0, 255),
            Priority = old?.Priority ?? like?.Priority ?? 100, Is3D = old?.Is3D ?? like?.Is3D ?? false, Looping = old?.Looping ?? like?.Looping ?? true,
        };
    }
}

/// <summary>
/// The files the content dialogs read from the disk.
/// </summary>
[ModApi(Since = "0.3")]
public static class ContentFiles
{
    /// <summary>
    /// The picture filters of the dialogs' file pickers.
    /// </summary>
    public static readonly string[] PictureFilters = ["*.png, *.jpg, *.jpeg, *.webp, *.tga, *.bmp ; Pictures"];

    /// <summary>
    /// The audio filters of the dialogs' file pickers.
    /// </summary>
    public static readonly string[] AudioFilters = ["*.ogg, *.wav ; Ogg Vorbis, WAVE"];

    /// <summary>
    /// A picture of a file as 8-bit RGBA (a 16-bit PNG by the high bytes).
    /// </summary>
    public static RgbaImage Picture(string path)
    {
        var raster = GeneratorImages.Load(path);
        var img = new RgbaImage(raster.Width, raster.Height);
        for (int y = 0; y < raster.Height; y++)
            for (int x = 0; x < raster.Width; x++)
            {
                var (r, g, b, a) = raster.Pixel(x, y);
                int i = (y * raster.Width + x) * 4;
                img.Pixels[i] = (byte)(r >> 8);
                img.Pixels[i + 1] = (byte)(g >> 8);
                img.Pixels[i + 2] = (byte)(b >> 8);
                img.Pixels[i + 3] = (byte)(a >> 8);
            }
        return img;
    }

    /// <summary>
    /// An audio file as the content stores it: Ogg Vorbis as it is, a WAVE as 16-bit PCM (<see cref="WavFile.ToPcm16"/>); anything else is
    /// refused (<see cref="InvalidDataException"/>).
    /// </summary>
    public static (byte[] Audio, string Extension) Audio(byte[] bytes, string name)
    {
        if (bytes.Length >= 4 && Encoding.ASCII.GetString(bytes, 0, 4) == "OggS") return (bytes, "ogg");
        if (bytes.Length >= 12 && Encoding.ASCII.GetString(bytes, 0, 4) == "RIFF" && Encoding.ASCII.GetString(bytes, 8, 4) == "WAVE")
        {
            WavFile wav;
            try { wav = WavFile.Parse(bytes); }
            catch (Exception e) when (e is InvalidDataException or ArgumentException or IndexOutOfRangeException or NotSupportedException)
            {
                throw new InvalidDataException(string.Format(Sadk.Engine.Text.Locale.Fetch("!core.mapeditor.content.badsound"), name), e);
            }
            if (wav is { FormatTag: WavFile.Pcm, BitsPerSample: 16 }) return (bytes, "wav");
            try { return (WavFile.WritePcm16(wav.ToPcm16(), wav.Channels, wav.SampleRate), "wav"); }
            catch (NotSupportedException e)
            {
                throw new InvalidDataException(string.Format(Sadk.Engine.Text.Locale.Fetch("!core.mapeditor.content.badsound"), name), e);
            }
        }
        throw new InvalidDataException(string.Format(Sadk.Engine.Text.Locale.Fetch("!core.mapeditor.content.badsound"), name));
    }
}
