using System.Text;
using System.Xml.Linq;
using Sadk.Formats.Audio;
using Sadk.Formats.Effects;
using Sadk.Formats.Fonts;
using Sadk.Formats.Gltf;
using Sadk.Formats.Images;
using Sadk.Formats.Kex;
using Sadk.Formats.Lobby;
using Sadk.Formats.Lua;
using Sadk.Formats.Text;

namespace Sadk.Engine.Assets;

/// <summary>
/// The importers of the original's formats (docs/remake/assets.md §6.1): the pure step of each of the conversion's kinds,
/// which the conversion runs over the installation and the asset cache over a mod's raw files (<see cref="IAssetImporter"/>).
/// <see cref="Runtime"/> are those the cache applies; the conversion uses all of them.
/// </summary>
[ModApi(Since = "0.4")]
public static class BaseImporters
{
    public static readonly TextureImporter Texture = new();
    public static readonly PictureImporter Picture = new();
    public static readonly SoundImporter Sound = new();
    public static readonly FontImporter Font = new();
    public static readonly TextTableImporter TextTable = new();
    public static readonly EffectImporter Effect = new();
    public static readonly ModelImporter Model = new();
    public static readonly NpcImporter Npc = new();
    public static readonly LuaImporter Lua = new();

    /// <summary>
    /// The importers the asset cache applies to a mod's raw files: every one but <see cref="Npc"/> (avatar descriptions are
    /// read as presentation documents, which take <c>.xml</c> only) and <see cref="Lua"/> (nothing tells a mod's Lua 5.0 from
    /// converted Lua, and converting twice is not the same).
    /// </summary>
    public static IReadOnlyList<IAssetImporter> Runtime { get; } = new IAssetImporter[] { Texture, Picture, Sound, Font, TextTable, Effect, Model };

    /// <summary>
    /// Registers <see cref="Runtime"/> for the engine.
    /// </summary>
    public static void Register(AssetLoaders loaders)
    {
        foreach (var importer in Runtime) loaders.RegisterImporter(importer);
    }

    internal static string WithExtension(string path, string extension)
    {
        int slash = path.LastIndexOf('/'), dot = path.LastIndexOf('.');
        return (dot > slash ? path[..dot] : path) + extension;
    }
}

/// <summary>
/// The converter's rules for textures by where they live (docs/remake/assets.md §6.2): UI textures keep their chain, colour
/// index maps are kept exact. Logical paths compare without regard to case (§5.2).
/// </summary>
[ModApi(Since = "0.4")]
public static class TextureRules
{
    static readonly string[] Decals = { "game/gfx/decals.dds", "game/gfx/buildingselect.dds", "game/gfx/catapultTarget.dds" };
    static readonly string[] OtherUi = { "lobby/gfx/Village_Minimap.dds", "lobby/objects/minigame/PokerCards.dds" };

    /// <summary>
    /// UI textures keep their chain (their pixels are addressed by layouts and <c>iconconfig.xml</c>): every <c>.dds</c>
    /// under <c>game/gfx/</c> except the decals <c>decals.dds</c>, <c>buildingselect.dds</c> and <c>catapultTarget.dds</c>, plus
    /// <c>lobby/gfx/Village_Minimap.dds</c>, <c>lobby/objects/minigame/PokerCards.dds</c> and <c>game/language/*/ui_s2logo*.dds</c>.
    /// </summary>
    public static bool IsUiTexture(string path)
    {
        if (path.StartsWith("game/gfx/", StringComparison.OrdinalIgnoreCase))
            return !Decals.Any(d => d.Equals(path, StringComparison.OrdinalIgnoreCase));
        if (OtherUi.Any(u => u.Equals(path, StringComparison.OrdinalIgnoreCase))) return true;
        var parts = path.Split('/');
        return parts.Length == 4 && parts[0].Equals("game", StringComparison.OrdinalIgnoreCase)
               && parts[1].Equals("language", StringComparison.OrdinalIgnoreCase)
               && parts[3].StartsWith("ui_s2logo", StringComparison.OrdinalIgnoreCase);
    }

    /// <summary>
    /// Settler and avatar colour-index maps (<c>*_colorindices_*</c>, animation-models.md §3.15).
    /// </summary>
    public static bool IsColourIndexMap(string path) =>
        Path.GetFileName(path).Contains("_colorindices_", StringComparison.OrdinalIgnoreCase);
}

/// <summary>
/// A <c>.dds</c> by the rules of <c>DdsConversion</c> (docs/remake/assets.md §6.2): BC1 with one-bit alpha → BC7, missing mip
/// levels completed (not for UI textures, <see cref="TextureRules"/>), the formats Godot does not read expanded to A8R8G8B8,
/// colour-index maps kept exact; with the option <c>normalMap</c> (a <c>NormalMapUse</c>, from the settings that bind the
/// texture) an uncompressed normal map may become BC5. A <c>.dds</c> that holds a BMP becomes a <c>.png</c>. A file that needs
/// none of it comes out unchanged; one with a DX10 header (BC7, BC5: what the conversion makes, never the original's, a
/// Direct3D 9 game's) is the remake's and not the importer's (<see cref="Applies"/>).
/// </summary>
[ModApi(Since = "0.4")]
public sealed class TextureImporter : IAssetImporter
{
    public const string TopicBc7 = "texture: BC1 with alpha → BC7";
    public const string TopicNormalBc5 = "texture: normal map → BC5";
    public const string TopicNormalKept = "texture: normal map kept as A8R8G8B8";
    public const string TopicChain = "texture: mip chain completed";
    public const string TopicExpanded = "texture: expanded to A8R8G8B8";
    public const string TopicCube = "texture: cube map kept";
    public const string TopicBmp = "texture: BMP inside a .dds → .png";

    public string Name => "texture";
    public int Version => 3;
    public IReadOnlyList<string> Extensions { get; } = new[] { ".dds" };

    public bool Applies(ImportSource source) =>
        !(DdsFile.IsDds(source.Bytes) && source.Bytes.Length >= 88 && source.Bytes.AsSpan(84, 4).SequenceEqual("DX10"u8));

    public ImportResult Import(ImportSource source)
    {
        var path = source.Path;
        var bytes = source.Bytes;
        if (BmpImage.IsBmp(bytes))
            return new ImportResult(BaseImporters.WithExtension(path, ".png"), PictureToPng.FromBmp(bytes), new[] { new ImportNote(TopicBmp, path) });
        var normalMap = source.Option("normalMap") is { } use ? Enum.Parse<NormalMapUse>(use) : NormalMapUse.None;
        var r = DdsConversion.Convert(bytes, completeChain: !TextureRules.IsUiTexture(path), colourIndexMap: TextureRules.IsColourIndexMap(path), normalMap: normalMap);
        var notes = new List<ImportNote>();
        if (r.CubeMap) notes.Add(new(TopicCube, path));
        if (r.TranscodeMaxColourError is { } e)
            notes.Add(new(TopicBc7, $"{path}: largest colour error {e} on opaque texels, transparent texels up to {r.TranscodeMaxTransparentError} from black"));
        if (r.NormalMap is { } nm)
            notes.Add(new(nm.Bc5 ? TopicNormalBc5 : TopicNormalKept,
                $"{path}: {nm.Reason}; stored z vs rebuilt z: mean {nm.MeanZDeviation:F1}, max {nm.MaxZDeviation:F1} steps"));
        if (r.OutputLevels > r.SourceLevels) notes.Add(new(TopicChain, $"{path}: {r.OutputFormat}, {r.SourceLevels} → {r.OutputLevels} levels"));
        if (r.OutputFormat == DdsFormat.A8R8G8B8 && r.SourceFormat != DdsFormat.A8R8G8B8) notes.Add(new(TopicExpanded, $"{path}: from {r.SourceFormat}"));
        return new ImportResult(path, r.Bytes, notes);
    }
}

/// <summary>
/// <c>.tga</c> and <c>.bmp</c> pictures as <c>.png</c> (docs/remake/assets.md §6.1): top-left origin, the texels exact, RGB for
/// 24-bit, RGBA for 32-bit TGA, grey for 8-bit greyscale TGA, RGB for BMP.
/// </summary>
[ModApi(Since = "0.4")]
public sealed class PictureImporter : IAssetImporter
{
    public string Name => "image";
    public int Version => 1;
    public IReadOnlyList<string> Extensions { get; } = new[] { ".tga", ".bmp" };

    public ImportResult Import(ImportSource source) =>
        new(BaseImporters.WithExtension(source.Path, ".png"),
            source.Path.EndsWith(".tga", StringComparison.OrdinalIgnoreCase) ? PictureToPng.FromTga(source.Bytes) : PictureToPng.FromBmp(source.Bytes));
}

/// <summary>
/// IMA ADPCM and float <c>.wav</c> as PCM16 <c>.wav</c> (docs/remake/assets.md §6.1); a PCM16 file is not the importer's
/// (<see cref="Applies"/>).
/// </summary>
[ModApi(Since = "0.4")]
public sealed class SoundImporter : IAssetImporter
{
    public const string TopicPcm16 = "sound: converted to PCM16";

    public string Name => "sound";
    public int Version => 1;
    public IReadOnlyList<string> Extensions { get; } = new[] { ".wav" };

    public bool Applies(ImportSource source)
    {
        var wav = WavFile.Parse(source.Bytes);
        return !(wav.FormatTag == WavFile.Pcm && wav.BitsPerSample == 16);
    }

    public ImportResult Import(ImportSource source)
    {
        var wav = WavFile.Parse(source.Bytes);
        var pcm = wav.ToPcm16();
        return new ImportResult(source.Path, WavFile.WritePcm16(pcm, wav.Channels, wav.SampleRate), new[]
        {
            new ImportNote(TopicPcm16, $"{source.Path} (format {wav.FormatTag}, {wav.Channels} ch, {wav.SampleRate} Hz, {pcm.Length / wav.Channels} samples)"),
        });
    }
}

/// <summary>
/// A bitmap font with its page (docs/remake/assets.md §6.1, formats-inventory.md §3.6): the original loads the page as
/// <c>&lt;name&gt;_00.tga</c> whatever the font says; the font becomes one with Unicode glyph ids, the original's padding
/// arithmetic applied and a <c>page</c> line naming <c>&lt;name&gt;_00.png</c>, the page a <c>.png</c> with the border that holds what
/// the original's wrapping sampler reads past its edge (<see cref="BmFont.WrapBorder"/>). A font that already has Unicode
/// ids (<c>unicode=1</c>: a converted one) is not the importer's (<see cref="Applies"/>).
/// </summary>
[ModApi(Since = "0.4")]
public sealed class FontImporter : IAssetImporter
{
    public string Name => "font";
    public int Version => 2;
    public IReadOnlyList<string> Extensions { get; } = new[] { ".fnt" };

    public bool Applies(ImportSource source)
    {
        var text = Cp1252.Decode(source.Bytes);
        int end = text.IndexOf('\n');
        var info = end < 0 ? text : text[..end];
        return !System.Text.RegularExpressions.Regex.IsMatch(info, @"(^|\s)unicode=1(\s|$)");
    }

    public ImportResult Import(ImportSource source)
    {
        var font = source.Path;
        var page = source.Open(font[..^4] + "_00.tga") ?? throw new InvalidDataException($"{font}: no page {Path.GetFileName(font[..^4])}_00.tga");
        var bmf = BmFont.Parse(Cp1252.Decode(source.Bytes));
        var pagePng = BaseImporters.WithExtension(page.Path, ".png");
        var tga = TgaImage.Parse(page.Bytes);
        var notes = new List<ImportNote>();
        // glyphs the padding moves past the page's edge sample the opposite edge in the original (its font pass wraps,
        // BmFont.WrapBorder); the converted page carries that border, as wide as the farthest overhang
        int margin = bmf.PageOverhang();
        if (margin > 0 && (tga.Width != bmf.ScaleW || tga.Height != bmf.ScaleH))
        {
            // [TODO] S 004e2770: a page whose size differs from scaleW × scaleH is sampled scaled by the original (its texture
            // coordinates are divided by scaleW, scaleH); no shipped font has one, and the border is left out for it
            notes.Add(new("font", $"{font}: page {tga.Width} x {tga.Height} differs from scaleW {bmf.ScaleW} x scaleH {bmf.ScaleH}; edge glyphs not wrapped"));
            margin = 0;
        }
        var texels = margin > 0 ? BmFont.WrapBorder(tga.Argb, tga.Width, tga.Height, margin) : tga.Argb;
        var type = tga.Greyscale ? PngColorType.Grey : tga.PixelDepth == 32 ? PngColorType.Rgba : PngColorType.Rgb;
        return new ImportResult(new[]
        {
            new ImportedFile(font, new UTF8Encoding(false).GetBytes(bmf.WriteConverted(Path.GetFileName(pagePng), margin))),
            new ImportedFile(pagePng, PngWriter.EncodeArgb(tga.Width + 2 * margin, tga.Height + 2 * margin, texels, type)),
        }, notes);
    }
}

/// <summary>
/// The language text tables (<c>game/language/&lt;lang&gt;/*.txt</c>, formats-inventory.md §3.9) from Windows-1252 to UTF-8;
/// nothing else changes (docs/remake/assets.md §6.1). A file elsewhere, or one that already reads as UTF-8 (a converted
/// table, or one of plain ASCII, which is the same in both), is not the importer's (<see cref="Applies"/>).
/// </summary>
[ModApi(Since = "0.4")]
public sealed class TextTableImporter : IAssetImporter
{
    static readonly UTF8Encoding StrictUtf8 = new(false, throwOnInvalidBytes: true);

    public string Name => "text";
    public int Version => 1;
    public IReadOnlyList<string> Extensions { get; } = new[] { ".txt" };

    /// <summary>
    /// Whether a logical path is a language text table: <c>game/language/&lt;lang&gt;/&lt;name&gt;.txt</c>.
    /// </summary>
    public static bool IsTextTable(string path)
    {
        var parts = path.Split('/');
        return parts.Length == 4 && parts[0].Equals("game", StringComparison.OrdinalIgnoreCase)
               && parts[1].Equals("language", StringComparison.OrdinalIgnoreCase)
               && parts[3].EndsWith(".txt", StringComparison.OrdinalIgnoreCase);
    }

    public bool Applies(ImportSource source)
    {
        if (!IsTextTable(source.Path)) return false;
        try
        {
            StrictUtf8.GetCharCount(source.Bytes);
            return false;
        }
        catch (DecoderFallbackException) { return true; }
    }

    public ImportResult Import(ImportSource source) =>
        new(source.Path, new UTF8Encoding(false).GetBytes(Cp1252.Decode(source.Bytes)));
}

/// <summary>
/// A particle effect (<c>.pfx</c>) as <c>.pfx.json</c>: every field of the binary file under its name (docs/remake/assets.md
/// §6.1). The reader is the check: the file must parse to its last byte (particles.md §3.1).
/// </summary>
[ModApi(Since = "0.4")]
public sealed class EffectImporter : IAssetImporter
{
    public string Name => "effect";
    public int Version => 1;
    public IReadOnlyList<string> Extensions { get; } = new[] { ".pfx" };

    public ImportResult Import(ImportSource source) =>
        new(source.Path + ".json", new UTF8Encoding(false).GetBytes(PfxJson.Write(PfxFile.Parse(source.Bytes, applyLoadFixups: false))));
}

/// <summary>
/// A <c>.kex</c> as <c>.glb</c> at the same path (docs/remake/assets.md §6.1, §6.3): the reader with the client's load-time
/// bake (a file that does not parse to its last byte fails), <c>KexToModel</c>, <c>GlbWriter</c>. A material's texture is
/// asked for as the original asks (the mesh file's folder plus the bare file name, <c>Mesh_AppendSubsetsFromKMesh</c>
/// S 0076d010) and resolved by the bare-name rule (<see cref="ImportSource.Resolve"/>, §5.4), then with the extension swapped
/// to <c>.dds</c>; the notes name the ones resolved only so, through a duplicate name, or not at all.
/// </summary>
[ModApi(Since = "0.4")]
public sealed class ModelImporter : IAssetImporter
{
    public const string TopicSwapped = "model textures: resolved with the extension swapped to .dds";
    public const string TopicDuplicate = "model textures: resolved through a duplicate file name";
    public const string TopicMissing = "model textures: not found";
    public const string TopicReplaced = "model textures: not found, replaced at run time by other data (references per folder)";
    public const string TopicRepaired = "model: repaired for glTF";

    /// <summary>
    /// Meshes whose texture names the installation does not hold, because the game draws them with other data:
    /// settler meshes and lobby avatars. Counted per folder instead of listed.
    /// </summary>
    static readonly string[] ReplacedAtRunTime = { "game/character/meshes", "lobby/avatars" };

    public string Name => "model";
    public int Version => 1;
    public IReadOnlyList<string> Extensions { get; } = new[] { ".kex" };

    public ImportResult Import(ImportSource source)
    {
        var path = source.Path;
        var kex = KexReader.Parse(source.Bytes, bake: true);
        int slash = path.LastIndexOf('/');
        var dir = slash >= 0 ? path[..slash] : "";
        var log = new List<string>();
        var notes = new List<ImportNote>();
        var model = KexToModel.Convert(kex, bare => Texture(source, notes, path, dir, bare), log);
        foreach (var line in log) notes.Add(new(TopicRepaired, $"{path}: {line}"));
        return new ImportResult(path[..path.LastIndexOf('.')] + ".glb", GlbWriter.Write(model), notes);
    }

    static string? Texture(ImportSource source, List<ImportNote> notes, string kexPath, string dir, string bare)
    {
        var folder = dir.Length > 0 ? dir.Replace('/', '\\') + "\\" : "";
        var found = source.Resolve(folder + bare, out int candidates);
        if (found is not null)
        {
            if (candidates > 1) notes.Add(new(TopicDuplicate, $"{kexPath}: {bare} → {found} ({candidates} files of that name)"));
            return found;
        }
        var dds = Path.ChangeExtension(bare, ".dds");
        if (!dds.Equals(bare, StringComparison.OrdinalIgnoreCase))
        {
            found = source.Resolve(folder + dds, out candidates);
            if (found is not null)
            {
                notes.Add(new(TopicSwapped, $"{kexPath}: {bare} → {found}{(candidates > 1 ? $" ({candidates} files of that name)" : "")}"));
                return found;
            }
        }
        var replaced = ReplacedAtRunTime.FirstOrDefault(f => kexPath.StartsWith(f + "/", StringComparison.OrdinalIgnoreCase));
        notes.Add(replaced is not null ? new(TopicReplaced, replaced, Tally: true) : new(TopicMissing, $"{kexPath}: {bare}"));
        return null;
    }
}

/// <summary>
/// An avatar description (<c>game/npc/*.npc</c>, <c>InGameAvatarData::LoadFromFile</c> S 0068b850) as <c>game/npc/&lt;Name&gt;.xml</c>
/// (<see cref="NpcFile.ToXml"/>). The reader is the check: the file must parse to its last byte.
/// </summary>
[ModApi(Since = "0.4")]
public sealed class NpcImporter : IAssetImporter
{
    public string Name => "npc";
    public int Version => 1;
    public IReadOnlyList<string> Extensions { get; } = new[] { ".npc" };

    public ImportResult Import(ImportSource source)
    {
        var xml = NpcFile.Parse(source.Bytes).ToXml();
        xml.Declaration = new XDeclaration("1.0", "utf-8", null);
        return new ImportResult(BaseImporters.WithExtension(source.Path, ".xml"), new UTF8Encoding(false).GetBytes(xml.Declaration + "\n" + xml.Root));
    }
}

/// <summary>
/// The original's Lua 5.0 for MoonSharp (docs/remake/lua.md §3): the converted chunk at its own path, the original's plain
/// text beside it as <c>&lt;path&gt;.orig</c> for error reports (§3.1); every rewrite is a note. A chunk that is not valid Lua 5.0
/// fails: the original would not have run it either (lua.md §2.7).
/// </summary>
[ModApi(Since = "0.4")]
public sealed class LuaImporter : IAssetImporter
{
    public const string TopicRewrites = "lua rewrites";

    public string Name => "lua";
    public int Version => 1;
    public IReadOnlyList<string> Extensions { get; } = new[] { ".lua", ".cfg" };

    public ImportResult Import(ImportSource source)
    {
        var notes = new List<ImportNote>();
        var converted = Convert(source.Bytes, source.Path, notes);
        return new ImportResult(new[] { new ImportedFile(source.Path, converted), new ImportedFile(source.Path + ".orig", source.Bytes) }, notes);
    }

    /// <summary>
    /// Converts one chunk (<c>path</c> is its chunk name in error messages), with a note per rewrite; throws
    /// <see cref="InvalidDataException"/> with the compile errors when the chunk is not valid Lua 5.0.
    /// </summary>
    public static byte[] Convert(byte[] plain, string path, List<ImportNote> notes)
    {
        var result = Lua50Converter.Convert(plain, path);
        foreach (var rewrite in result.Rewrites) notes.Add(new(TopicRewrites, $"{path}:{rewrite}"));
        if (!result.Success) throw new InvalidDataException("not Lua 5.0: " + string.Join("; ", result.Errors));
        return result.Output!;
    }
}
