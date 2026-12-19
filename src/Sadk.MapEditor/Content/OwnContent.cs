using System.Globalization;
using System.Text;
using System.Xml.Linq;
using Sadk.Engine;
using Sadk.Engine.Assets;
using Sadk.Engine.Content;
using Sadk.Engine.Mods;

namespace Core.MapEditor.Content;

/// <summary>
/// A ground texture of the map's own (docs/remake/map-editor.md §4.4): what the New texture dialog makes. Its pattern is the
/// registry entry <c>&lt;mod id&gt;.&lt;key&gt;</c> of the map's content mod (<see cref="OwnContent"/>) with the ground flags and the
/// minimap colour, drawn by a <c>&lt;Pattern&gt;</c> of the same name in the mod's <c>game/settings/terrain_static_data.xml</c> (the
/// open path any mod draws a texture through, renderer.md §10.4) with its pictures, tiling, depth, look and edge.
/// </summary>
[ModApi(Since = "0.3")]
public sealed record OwnTexture
{
    /// <summary>
    /// The texture's own key in the map (letters, digits, <c>_</c>), fixed when it is made: its pattern's id is the hash of
    /// <c>&lt;mod id&gt;.&lt;key&gt;</c>, which the map's cells store.
    /// </summary>
    public required string Key { get; init; }

    /// <summary>
    /// Its name by language code (<c>en</c>, <c>de</c>, …), as the list shows it.
    /// </summary>
    public IReadOnlyDictionary<string, string> Names { get; init; } = new SortedDictionary<string, string>(StringComparer.Ordinal);

    /// <summary>
    /// The ground flags (<see cref="PatternDef"/>: <c>pa_setBlocked</c>, <c>pa_setForBuilding</c>, <c>pa_setForMining</c>,
    /// <c>pa_setForShip</c>, <c>pa_setForPlanting</c>): what may stand and grow there.
    /// </summary>
    public bool Blocked { get; init; }

    /// <inheritdoc cref="Blocked"/>
    public bool ForBuilding { get; init; }

    /// <inheritdoc cref="Blocked"/>
    public bool ForMining { get; init; }

    /// <inheritdoc cref="Blocked"/>
    public bool ForShip { get; init; }

    /// <inheritdoc cref="Blocked"/>
    public bool ForPlanting { get; init; }

    /// <summary>
    /// The cell's colour on the minimap (<c>pa_setMiniMapColor</c>; at first the pattern's default).
    /// </summary>
    public Rgba MiniMapColor { get; init; } = new PatternDef().MiniMapColor;

    /// <summary>
    /// How large a tile of the picture lies on the ground (the pattern's <c>texScale</c>, both directions) and of the normal and depth
    /// maps (<c>nrmScale</c>): the picture repeats every <c>1 / scale</c> world units.
    /// </summary>
    public float TexScale { get; init; } = 1;

    /// <inheritdoc cref="TexScale"/>
    public float NrmScale { get; init; } = 1;

    /// <summary>
    /// How deep the depth map reaches below the ground, in world units (<c>parallaxHeight</c>; 0 draws it flat).
    /// </summary>
    public float Depth { get; init; }

    /// <summary>
    /// The pattern's look: its type in <c>shaders/terrain/types.xml</c> (<c>type</c>), by number; a named look (<see cref="Look"/>) is
    /// drawn in its place.
    /// </summary>
    public int Type { get; init; }

    /// <summary>
    /// The pattern's look by name (<c>type="map.&lt;id&gt;.&lt;key&gt;"</c>: a look of the map's own, <see cref="OwnLook"/>, or a mod's), or
    /// null for the numbered look of <see cref="Type"/>. A named look's number is given when the table is read, so it is never stored.
    /// </summary>
    public string? Look { get; init; }

    /// <summary>
    /// The mask its edges blend through (<c>transition</c>: an index into <c>graphics.xml</c>'s transitions).
    /// </summary>
    public int Transition { get; init; }

    /// <summary>
    /// The colour picture as a DDS (BC7 with its whole mip chain, docs/remake/assets.md §6.2).
    /// </summary>
    public required byte[] Picture { get; init; }

    /// <summary>
    /// The normal map as a DDS (BC5), or null: drawn flat.
    /// </summary>
    public byte[]? Normal { get; init; }

    /// <summary>
    /// The depth map as a DDS (BC4), or null: drawn without parallax.
    /// </summary>
    public byte[]? DepthMap { get; init; }
}

/// <summary>
/// An ambient sound of the map's own (docs/remake/map-editor.md §4.2): an audio file with a name and the range it is heard over, a
/// <see cref="SoundDef"/> of the type Ambient in the map's content mod, listed and placed as the base game's.
/// </summary>
[ModApi(Since = "0.3")]
public sealed record OwnSound
{
    /// <summary>
    /// The sound's own key in the map, fixed when it is made (its record's id is the hash of <c>&lt;mod id&gt;.&lt;key&gt;</c>).
    /// </summary>
    public required string Key { get; init; }

    /// <inheritdoc cref="OwnTexture.Names"/>
    public IReadOnlyDictionary<string, string> Names { get; init; } = new SortedDictionary<string, string>(StringComparer.Ordinal);

    /// <summary>
    /// The audio file's bytes: Ogg Vorbis, or a WAVE file of 16-bit PCM (the converter's two forms, docs/remake/assets.md §6.1).
    /// </summary>
    public required byte[] Audio { get; init; }

    /// <summary>
    /// The file's kind, <c>ogg</c> or <c>wav</c>.
    /// </summary>
    public required string Extension { get; init; }

    /// <summary>
    /// How far it is heard, in world units (<c>sn_set2DDistance</c>).
    /// </summary>
    public float Range { get; init; } = 10;

    /// <summary>
    /// Its volume, 0 to 255 (<c>sn_setVolume</c>).
    /// </summary>
    public int Volume { get; init; } = 255;

    /// <summary>
    /// Its priority (<c>sn_setPriority</c>).
    /// </summary>
    public int Priority { get; init; }

    /// <summary>
    /// Whether it is a 3D sound (<c>sn_set3DSound</c>); the base game's ambient sounds are not.
    /// </summary>
    public bool Is3D { get; init; }

    /// <summary>
    /// Whether it loops (<c>sn_setLooping</c>), as every base ambient sound does.
    /// </summary>
    public bool Looping { get; init; } = true;
}

/// <summary>
/// The map's own content (docs/remake/map-editor.md §4.4, §4.5, §4.2): its textures, ground looks and ambient sounds, kept as a data-only
/// mod the package carries (<c>mods/map.&lt;id&gt;.zip</c>, §6.1), so the map's loading, saving, test play, saves, replays and rooms carry it as any mod, and
/// nobody is asked about it (§6.3: definitions and assets, no code). Its id is <c>map.</c> and the map's identity when its first texture
/// or sound was made (32 hexadecimal digits), and its entries' keys begin with it, so the patterns and sounds of two maps never share an
/// id (the hash of the key, mods.md §6.4). The id stays with the content when the map is saved under another name. The mod's files are
/// made from the content alone, always to the same bytes:
/// <code><![CDATA[
/// mod.xml
/// defs/content.xml                                   <Pattern key="map.<id>.<key>" .../> and <Sound key="map.<id>.<key>" .../>
/// assets/game/settings/terrain_static_data.xml       a <Pattern name="map.<id>.<key>" texture=... normal=... depth=.../> per texture
/// assets/game/map/textures/map.<id>/<key>.dds        the picture (BC7), <key>_n.dds the normal map (BC5), <key>_d.dds the depth (BC4)
/// assets/game/sound/ambients/map.<id>/<key>.<ogg|wav>
/// assets/game/language/<lang>/map.<id>.txt           the names, !map.<id>.<key> TAB name
/// patches/looks.xml                                  a <Type name="map.<id>.<key>"> per look, added to shaders/terrain/types.xml
/// assets/shaders/terrain/map.<id>/<key>.gdshaderinc  a look's type part; <key>.gdshader, <key>_blend.gdshader its wrappers
///                                                    (a mirroring look's screen-space pair <key>_ssr.gdshader, <key>_ssr_blend.gdshader)
/// ]]></code>
/// <c>mod.xml</c> names the digest of the other files (<c>&lt;Content sha256&gt;</c>): a mod's content hash counts its manifest and
/// definitions but not its assets (mods.md §9.1), and a changed picture or sound must give the map another mod set, loaded again. The
/// files are read back the same way (<see cref="Read"/>), so the mod in the package is the content's one place. The remake's own:
/// the original's editor has no textures or sounds of a map's own.
/// </summary>
[ModApi(Since = "0.3")]
public sealed class OwnContent
{
    /// <summary>
    /// The version the mod is written with; its content hash tells two contents apart.
    /// </summary>
    public const string Version = "1.0.0";

    const string Prefix = "map.";

    /// <param name="modId">the content mod's id (<see cref="IdOf"/>)</param>
    /// <param name="textures">the textures</param>
    /// <param name="sounds">the sounds</param>
    public OwnContent(string modId, IEnumerable<OwnTexture> textures, IEnumerable<OwnSound> sounds) : this(modId, textures, sounds, []) { }

    /// <param name="modId">the content mod's id (<see cref="IdOf"/>)</param>
    /// <param name="textures">the textures</param>
    /// <param name="sounds">the sounds</param>
    /// <param name="looks">the ground looks</param>
    public OwnContent(string modId, IEnumerable<OwnTexture> textures, IEnumerable<OwnSound> sounds, IEnumerable<OwnLook> looks)
    {
        if (!IsOwnId(modId)) throw new ArgumentException($"\"{modId}\" is no id of a map's own content", nameof(modId));
        ModId = modId;
        Textures = textures.OrderBy(t => t.Key, StringComparer.Ordinal).ToList();
        Sounds = sounds.OrderBy(s => s.Key, StringComparer.Ordinal).ToList();
        Looks = looks.OrderBy(l => l.Key, StringComparer.Ordinal).ToList();
    }

    /// <summary>
    /// The content mod's id.
    /// </summary>
    public string ModId { get; }

    /// <summary>
    /// The textures, by key.
    /// </summary>
    public IReadOnlyList<OwnTexture> Textures { get; }

    /// <summary>
    /// The sounds, by key.
    /// </summary>
    public IReadOnlyList<OwnSound> Sounds { get; }

    /// <summary>
    /// The ground looks, by key.
    /// </summary>
    public IReadOnlyList<OwnLook> Looks { get; }

    public bool IsEmpty => Textures.Count == 0 && Sounds.Count == 0 && Looks.Count == 0;

    /// <summary>
    /// The content mod's id of a map's identity: <c>map.</c> and its 32 hexadecimal digits.
    /// </summary>
    public static string IdOf(Guid map) => Prefix + map.ToString("N");

    /// <summary>
    /// Whether a mod's id is one of a map's own content.
    /// </summary>
    public static bool IsOwnId(string id) =>
        id.Length == Prefix.Length + 32 && id.StartsWith(Prefix, StringComparison.Ordinal) && id[Prefix.Length..].All(c => c is >= '0' and <= '9' or >= 'a' and <= 'f');

    /// <summary>
    /// The registry key of a texture's pattern or of a sound, and the name of a look's type.
    /// </summary>
    public string KeyOf(string key) => $"{ModId}.{key}";

    /// <summary>
    /// The text key of an entry's name (its <c>Name</c> in the registry), looked up in the mod's language tables.
    /// </summary>
    public string NameKeyOf(string key) => $"!{ModId}.{key}";

    /// <summary>
    /// The texture of a key, or null.
    /// </summary>
    public OwnTexture? Texture(string key) => Textures.FirstOrDefault(t => t.Key == key);

    /// <summary>
    /// The sound of a key, or null.
    /// </summary>
    public OwnSound? Sound(string key) => Sounds.FirstOrDefault(s => s.Key == key);

    /// <summary>
    /// The look of a key, or null.
    /// </summary>
    public OwnLook? Look(string key) => Looks.FirstOrDefault(l => l.Key == key);

    /// <summary>
    /// The look a type's name names (<see cref="KeyOf"/>), or null.
    /// </summary>
    public OwnLook? LookNamed(string? typeName) =>
        typeName is not null && typeName.StartsWith(ModId + ".", StringComparison.Ordinal) ? Look(typeName[(ModId.Length + 1)..]) : null;

    /// <summary>
    /// The content with the texture, in place of one of its key.
    /// </summary>
    public OwnContent With(OwnTexture texture) => new(ModId, Textures.Where(t => t.Key != texture.Key).Append(texture), Sounds, Looks);

    /// <summary>
    /// The content with the sound, in place of one of its key.
    /// </summary>
    public OwnContent With(OwnSound sound) => new(ModId, Textures, Sounds.Where(s => s.Key != sound.Key).Append(sound), Looks);

    /// <summary>
    /// The content with the look, in place of one of its key.
    /// </summary>
    public OwnContent With(OwnLook look) => new(ModId, Textures, Sounds, Looks.Where(l => l.Key != look.Key).Append(look));

    /// <summary>
    /// The content without the texture, sound or look of a key.
    /// </summary>
    public OwnContent Without(string key) => new(ModId, Textures.Where(t => t.Key != key), Sounds.Where(s => s.Key != key), Looks.Where(l => l.Key != key));

    /// <summary>
    /// A key no texture or sound has yet, made from a name (its letters and digits, lower case; <c>texture</c> or <c>sound</c> without
    /// any), with a number after it where it is taken.
    /// </summary>
    public string FreeKey(string name, string fallback)
    {
        var b = new StringBuilder();
        foreach (char ch in name.Normalize(NormalizationForm.FormD).ToLowerInvariant())
        {
            if (ch is >= 'a' and <= 'z' or >= '0' and <= '9') b.Append(ch);
            else if ((ch == ' ' || ch == '_' || ch == '-') && b.Length > 0 && b[^1] != '_') b.Append('_');
            if (b.Length >= 24) break;
        }
        var stem = b.ToString().Trim('_');
        if (stem.Length == 0 || char.IsDigit(stem[0])) stem = fallback + stem;
        string key = stem;
        for (int n = 2; Texture(key) is not null || Sound(key) is not null || Look(key) is not null; n++) key = $"{stem}_{n}";
        return key;
    }

    // ── The mod's files ──────────────────────────────────────────────────────────────────────────────────────────────

    /// <summary>
    /// The logical path of a texture's picture; <c>_n</c> and <c>_d</c> before the extension for the normal and the depth map.
    /// </summary>
    public string TexturePath(string key, string suffix = "") => $"game/map/textures/{ModId}/{key}{suffix}.dds";

    /// <summary>
    /// The logical path of a sound's file.
    /// </summary>
    public string SoundPath(OwnSound sound) => $"game/sound/ambients/{ModId}/{sound.Key}.{sound.Extension}";

    /// <summary>
    /// The logical path of a language's table of the names.
    /// </summary>
    public string NamesPath(string language) => $"game/language/{language}/{ModId}.txt";

    /// <summary>
    /// The folder of the looks' shaders (a logical path).
    /// </summary>
    public string LookFolder => $"shaders/terrain/{ModId}";

    /// <summary>
    /// The logical path of a look's type part.
    /// </summary>
    public string LookPart(string key) => $"{LookFolder}/{key}.gdshaderinc";

    /// <summary>
    /// The logical path of a look's wrapper of a pass.
    /// </summary>
    public string LookShader(string key, LookWrapper wrapper) => $"{LookFolder}/{key}{wrapper switch
    {
        LookWrapper.Blend => "_blend",
        LookWrapper.ScreenSpaceSolid => "_ssr",
        LookWrapper.ScreenSpaceBlend => "_ssr_blend",
        _ => "",
    }}.gdshader";

    /// <summary>
    /// The path of the patch that adds the looks to <c>shaders/terrain/types.xml</c> (a mod's <c>patches/</c>, mods.md §6.6).
    /// </summary>
    public const string LooksPatch = "patches/looks.xml";

    const string Assets = "assets/", Defs = "defs/content.xml", Settings = "game/settings/terrain_static_data.xml";

    /// <summary>
    /// The mod's files by their path in it, in ordinal order.
    /// </summary>
    public IReadOnlyDictionary<string, byte[]> Files()
    {
        var files = new SortedDictionary<string, byte[]>(StringComparer.Ordinal)
        {
            [Defs] = Xml(new XElement("Defs", Textures.Select(PatternXml).Concat(Sounds.Select(SoundXml)))),
        };
        if (Textures.Count > 0)
            files[Assets + Settings] = Xml(new XElement("terrain_static_data", new XElement("Patterns", Textures.Select(RenderXml))));
        foreach (var t in Textures)
        {
            files[Assets + TexturePath(t.Key)] = t.Picture;
            if (t.Normal is not null) files[Assets + TexturePath(t.Key, "_n")] = t.Normal;
            if (t.DepthMap is not null) files[Assets + TexturePath(t.Key, "_d")] = t.DepthMap;
        }
        foreach (var s in Sounds) files[Assets + SoundPath(s)] = s.Audio;
        if (Looks.Count > 0)
        {
            files[LooksPatch] = Xml(new XElement("Patches", new XElement("Patch", new XAttribute("file", Core.Game.Rendering.Terrain.TerrainTypes.Path),
                new XElement("Add", new XAttribute("xpath", "/TerrainTypes"), Looks.Select(LookXml)))));
            foreach (var l in Looks)
            {
                files[Assets + LookPart(l.Key)] = new UTF8Encoding(false).GetBytes(l.Part.Replace("\r\n", "\n"));
                foreach (var w in GroundLooks.WrappersOf(l))
                    files[Assets + LookShader(l.Key, w)] = new UTF8Encoding(false).GetBytes(GroundLooks.Wrapper(l, w, $"#include \"vfs://{LookPart(l.Key)}\""));
            }
        }
        var languages = Textures.SelectMany(t => t.Names.Keys).Concat(Sounds.SelectMany(s => s.Names.Keys)).Distinct().Order(StringComparer.Ordinal);
        foreach (var lang in languages)
        {
            var table = new StringBuilder("// the names of the map's own textures and sounds (key TAB name)\n");
            foreach (var (key, names) in Textures.Select(t => (t.Key, t.Names)).Concat(Sounds.Select(s => (s.Key, s.Names))).OrderBy(x => x.Key, StringComparer.Ordinal))
                if (names.TryGetValue(lang, out var name)) table.Append(NameKeyOf(key)).Append('\t').Append(OneLine(name)).Append('\n');
            files[Assets + NamesPath(lang)] = new UTF8Encoding(false).GetBytes(table.ToString());
        }
        // the digest of every other file: a mod's content hash counts mod.xml and its definitions, not its assets (mods.md §9.1), and a
        // picture or sound changed must change it too, so that the map's mod set is loaded again with it
        using (var hash = System.Security.Cryptography.IncrementalHash.CreateHash(System.Security.Cryptography.HashAlgorithmName.SHA256))
        {
            foreach (var (path, bytes) in files)
            {
                hash.AppendData(Encoding.UTF8.GetBytes($"{path}\0{bytes.Length}\0"));
                hash.AppendData(bytes);
            }
            files["mod.xml"] = Xml(new XElement("Mod", new XAttribute("id", ModId), new XAttribute("version", Version),
                new XElement("Title", "The map's own textures, looks and sounds"),
                new XElement("Description", "Made in the map editor: the ground textures, ground looks and ambient sounds this map brings."),
                new XElement("Content", new XAttribute("sha256", Convert.ToHexString(hash.GetHashAndReset()).ToLowerInvariant()))));
        }
        return files;
    }

    /// <summary>
    /// The mod as the game reads one: its files held in memory.
    /// </summary>
    public ModSource Source()
    {
        var files = Files();
        return new ModSource
        {
            Manifest = ModManifest.Parse(Encoding.UTF8.GetString(files["mod.xml"]), $"{MapBrings.ModsFolder}{ModId}/mod.xml"),
            Origin = ModOrigin.Map, Location = $"{MapBrings.ModsFolder}{ModId}.zip", Files = () => new MemoryLayer($"map:{ModId}", files),
        };
    }

    /// <summary>
    /// The map's mods with this content as the carried copy of its mod (<see cref="ModPack.Pack"/>, the same bytes for the same
    /// content), or without the mod when the content is empty.
    /// </summary>
    public MapMods ApplyTo(MapMods mods) => IsEmpty ? mods.Drop(ModId) : mods.Carry(Source(), VersionRange.Parse("=" + Version));

    /// <summary>
    /// The map's own content in its mods, or null when it has none (more than one such mod: the first by id).
    /// </summary>
    public static OwnContent? Of(MapMods mods)
    {
        if (mods.Brings.Mods.FirstOrDefault(m => IsOwnId(m.Source.Id)) is not { } own) return null;
        using var files = own.Source.OpenFiles();
        return Read(own.Source.Id, files);
    }

    /// <summary>
    /// The content of a content mod's files (what <see cref="Files"/> writes). What the files do not say keeps its default; a texture
    /// without its picture is left out.
    /// </summary>
    public static OwnContent Read(string modId, VfsLayer files)
    {
        var content = new OwnContent(modId, [], []);
        byte[]? Bytes(string path) => files.TryGet(LogicalPath.Key(path), out var e) ? files.ReadAllBytes(e) : null;
        XElement? Doc(string path) => Bytes(path) is { } b ? XDocument.Load(new MemoryStream(b)).Root : null;

        var names = new Dictionary<string, SortedDictionary<string, string>>(StringComparer.Ordinal);
        foreach (var e in files.Entries)
        {
            if (!e.Key.StartsWith(Assets + "game/language/", StringComparison.Ordinal) || !e.Key.EndsWith($"/{modId}.txt", StringComparison.Ordinal)) continue;
            var lang = e.Key[(Assets + "game/language/").Length..].Split('/')[0];
            foreach (var line in Encoding.UTF8.GetString(files.ReadAllBytes(e)).Split('\n'))
            {
                int tab = line.IndexOf('\t');
                if (line.StartsWith("//", StringComparison.Ordinal) || tab < 0) continue;
                var key = line[..tab];
                var prefix = $"!{modId}.";
                if (!key.StartsWith(prefix, StringComparison.Ordinal)) continue;
                if (!names.TryGetValue(key[prefix.Length..], out var byLang)) names[key[prefix.Length..]] = byLang = new(StringComparer.Ordinal);
                byLang[lang] = line[(tab + 1)..].TrimEnd('\r');
            }
        }
        IReadOnlyDictionary<string, string> NamesOf(string key) =>
            names.TryGetValue(key, out var n) ? n : new SortedDictionary<string, string>(StringComparer.Ordinal);

        var render = new Dictionary<string, XElement>(StringComparer.Ordinal);
        foreach (var p in Doc(Assets + Settings)?.Descendants("Pattern") ?? [])
            if ((string?)p.Attribute("name") is { } n) render[n] = p;

        var textures = new List<OwnTexture>();
        var sounds = new List<OwnSound>();
        var looks = new List<OwnLook>();
        var prefixKey = modId + ".";
        foreach (var e in Doc(Defs)?.Elements() ?? [])
        {
            if ((string?)e.Attribute("key") is not { } full || !full.StartsWith(prefixKey, StringComparison.Ordinal)) continue;
            var key = full[prefixKey.Length..];
            if (e.Name.LocalName == "Pattern")
            {
                if (Bytes(Assets + content.TexturePath(key)) is not { } picture) continue;
                render.TryGetValue(full, out var r);
                var scale = Floats(r, "texScale");
                var nscale = Floats(r, "nrmScale");
                var colour = e.Element("MiniMapColor");
                textures.Add(new OwnTexture
                {
                    Key = key, Names = NamesOf(key),
                    Blocked = Bool(e, "Blocked"), ForBuilding = Bool(e, "ForBuilding"), ForMining = Bool(e, "ForMining"),
                    ForShip = Bool(e, "ForShip"), ForPlanting = Bool(e, "ForPlanting"),
                    MiniMapColor = colour is null ? new PatternDef().MiniMapColor
                        : new Rgba(Byte(colour, "R"), Byte(colour, "G"), Byte(colour, "B"), Byte(colour, "A")),
                    TexScale = scale ?? 1, NrmScale = nscale ?? scale ?? 1,
                    Depth = Float(r, "parallaxHeight") ?? 0, Type = (int)(Float(r, "type") ?? 0), Look = LookOf(r),
                    Transition = (int)(Float(r, "transition") ?? 0),
                    Picture = picture, Normal = Bytes(Assets + content.TexturePath(key, "_n")), DepthMap = Bytes(Assets + content.TexturePath(key, "_d")),
                });
            }
            else if (e.Name.LocalName == "Sound")
            {
                var file = e.Element("FileNames")?.Elements().FirstOrDefault()?.Value ?? "";
                if (file.Length == 0 || Bytes(Assets + file) is not { } audio) continue;
                sounds.Add(new OwnSound
                {
                    Key = key, Names = NamesOf(key), Audio = audio, Extension = Path.GetExtension(file).TrimStart('.').ToLowerInvariant(),
                    Range = Float(e, "Distance2D") ?? 10, Volume = (int)(Float(e, "Volume") ?? 255), Priority = (int)(Float(e, "Priority") ?? 0),
                    Is3D = Bool(e, "Is3D"), Looping = (string?)e.Attribute("Looping") is not { } l || l == "true",
                });
            }
        }
        foreach (var t in Doc(LooksPatch)?.Descendants("Type") ?? [])
        {
            if ((string?)t.Attribute("name") is not { } full || !full.StartsWith(prefixKey, StringComparison.Ordinal)) continue;
            var key = full[prefixKey.Length..];
            if (Bytes(Assets + content.LookPart(key)) is not { } part) continue;
            var solid = Bytes(Assets + content.LookShader(key, LookWrapper.Solid)) is { } w ? Encoding.UTF8.GetString(w) : "";
            looks.Add(new OwnLook
            {
                Key = key, Title = (string?)t.Attribute("title") ?? "", Light = GroundLooks.LightOf(solid) ?? "diffuse",
                EnvironmentCube = Bool(t, "environmentCube"), Mirror = Bool(t, "mirror"), Part = Encoding.UTF8.GetString(part),
            });
        }
        return new OwnContent(modId, textures, sounds, looks);
    }

    // ── Writing ──────────────────────────────────────────────────────────────────────────────────────────────────────

    XElement PatternXml(OwnTexture t) => new("Pattern",
        new XAttribute("key", KeyOf(t.Key)), new XAttribute("Name", NameKeyOf(t.Key)), new XAttribute("GfxName", KeyOf(t.Key)),
        new XAttribute("Blocked", B(t.Blocked)), new XAttribute("ForBuilding", B(t.ForBuilding)), new XAttribute("ForMining", B(t.ForMining)),
        new XAttribute("ForShip", B(t.ForShip)), new XAttribute("ForPlanting", B(t.ForPlanting)),
        new XElement("MiniMapColor", new XAttribute("R", t.MiniMapColor.R), new XAttribute("G", t.MiniMapColor.G),
            new XAttribute("B", t.MiniMapColor.B), new XAttribute("A", t.MiniMapColor.A)));

    XElement RenderXml(OwnTexture t)
    {
        var e = new XElement("Pattern", new XAttribute("name", KeyOf(t.Key)), new XAttribute("texture", TexturePath(t.Key)),
            new XAttribute("texScale", $"{F(t.TexScale)} {F(t.TexScale)}"));
        if (t.Normal is not null) e.Add(new XAttribute("normal", TexturePath(t.Key, "_n")));
        e.Add(new XAttribute("nrmScale", $"{F(t.NrmScale)} {F(t.NrmScale)}"));
        if (t.DepthMap is not null) e.Add(new XAttribute("depth", TexturePath(t.Key, "_d")));
        e.Add(new XAttribute("parallaxHeight", F(t.Depth)), new XAttribute("transition", t.Transition),
            new XAttribute("type", t.Look ?? t.Type.ToString(CultureInfo.InvariantCulture)));
        return e;
    }

    // a look's entry of the types table: named, so its number is given when the table is read (TerrainTypes)
    XElement LookXml(OwnLook l)
    {
        var e = new XElement("Type", new XAttribute("name", KeyOf(l.Key)));
        if (l.Title.Length > 0) e.Add(new XAttribute("title", OneLine(l.Title)));
        e.Add(new XAttribute("solid", LookShader(l.Key, LookWrapper.Solid)), new XAttribute("blend", LookShader(l.Key, LookWrapper.Blend)));
        if (l.EnvironmentCube) e.Add(new XAttribute("environmentCube", "true"));
        if (l.Mirror)
        {
            e.Add(new XAttribute("mirror", "true"), new XElement("Reflection", new XAttribute("mode", "ScreenSpace"),
                new XAttribute("solid", LookShader(l.Key, LookWrapper.ScreenSpaceSolid)), new XAttribute("blend", LookShader(l.Key, LookWrapper.ScreenSpaceBlend))));
        }
        return e;
    }

    // a texture's look by name: a type that is not a number
    static string? LookOf(XElement? r) =>
        (string?)r?.Attribute("type") is { } v && !float.TryParse(v, NumberStyles.Float, CultureInfo.InvariantCulture, out _) && v.Trim().Length > 0 ? v.Trim() : null;

    XElement SoundXml(OwnSound s) => new("Sound",
        new XAttribute("key", KeyOf(s.Key)), new XAttribute("Name", NameKeyOf(s.Key)), new XAttribute("Type", nameof(SoundType.Ambient)),
        new XAttribute("Looping", B(s.Looping)), new XAttribute("Is3D", B(s.Is3D)), new XAttribute("Distance2D", F(s.Range)),
        new XAttribute("Volume", s.Volume), new XAttribute("Priority", s.Priority),
        new XElement("FileNames", new XElement("Item", SoundPath(s))));

    static string B(bool v) => v ? "true" : "false";

    static string F(float v) => v.ToString("R", CultureInfo.InvariantCulture);

    static string OneLine(string s) => s.Replace('\t', ' ').Replace('\r', ' ').Replace('\n', ' ').Trim();

    static bool Bool(XElement e, string name) => string.Equals((string?)e.Attribute(name), "true", StringComparison.OrdinalIgnoreCase);

    static byte Byte(XElement e, string name) => byte.TryParse((string?)e.Attribute(name), NumberStyles.Integer, CultureInfo.InvariantCulture, out var b) ? b : (byte)255;

    static float? Float(XElement? e, string name) =>
        float.TryParse((string?)e?.Attribute(name), NumberStyles.Float, CultureInfo.InvariantCulture, out var f) ? f : null;

    static float? Floats(XElement? e, string name) =>
        ((string?)e?.Attribute(name))?.Split(' ', StringSplitOptions.RemoveEmptyEntries) is [var first, ..]
        && float.TryParse(first, NumberStyles.Float, CultureInfo.InvariantCulture, out var f) ? f : null;

    static byte[] Xml(XElement e)
    {
        var settings = new System.Xml.XmlWriterSettings { Indent = true, Encoding = new UTF8Encoding(false), NewLineChars = "\n" };
        using var ms = new MemoryStream();
        using (var w = System.Xml.XmlWriter.Create(ms, settings)) new XDocument(e).Save(w);
        return ms.ToArray();
    }
}
