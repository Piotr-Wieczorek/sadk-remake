using System.IO.Compression;
using System.Text;
using System.Xml.Linq;
using Sadk.Formats.Map;
using Sadk.Formats.Settings;
using Sadk.Formats.Text;

namespace Sadk.Convert.Jobs;

/// <summary>
/// A map package (<c>maps/&lt;name&gt;.sadkmap</c> in the converted tree, docs/remake/assets.md §7) from an <c>.s2m</c> and its
/// companions: the <c>.bin</c>
/// sidecar, the <c>.bmp</c> preview, the map script and its cutscene camera paths (campaign maps), and the map's own keys
/// of the language tables. The package is a zip with fixed entry order and times, so the same sources give the same
/// bytes.
/// <para>
/// The preview is found by the file name: the map list names its maps by their files (<c>MapSelect_FillMapList</c>
/// S 00614ec0) and asks for <c>[data]\maps\freeGameMaps\&lt;name&gt;.bmp</c> (frontend-screens.md §3.4). The other
/// companions are found by the map's internal name (MapInfo +0x24, map-format.md §1.3), each through the original's
/// lookup by bare file name (<see cref="Sadk.Formats.Install.BareNameIndex"/>):
/// <list type="bullet">
/// <item><description>the environment: <c>GameFile_FinishLoad</c> S 005aa1b0 → <c>CEnviromentMgr::LoadMapEnvData</c> S 00685580 asks
/// for the name cut before its last <c>.</c>, plus <c>.bin</c>, with no folder (the base directory <c>File_Exists</c> S 006e70e0
/// would put in front is never set), so the file is found only when exactly one file of that name lies below <c>data</c>.
/// Without it the map keeps <c>local_enviroment.xml</c>'s values (<c>MapEnvData</c>'s constructor S 006aee30), which
/// <see cref="Sadk.Formats.Settings.GameSettings.DefaultEnvironment"/> gives at load. This load replaces the one
/// <c>S2CG::Scene::Init</c> S 006824c0 made before the map was read (map folder + name + <c>.bin</c>,
/// <c>Env_BuildMapEnvDataPath</c> S 006852b0), so only its rule counts;</description></item>
/// <item><description>the script: <c>GameFile_LoadMap</c> S 005aa7b0 asks for the map type's folder (<see cref="DataFolder"/>) +
/// name + <c>.lua</c>;</description></item>
/// <item><description>the cutscene camera paths: <c>Cutscene_BuildScriptPath</c> S 0078a940 asks for the folder + name + <c>_</c> +
/// cutscene + <c>.lua</c> (camera-input-cutscenes.md §3.7). The cutscene names are in the script, so the package takes
/// every <c>&lt;name&gt;_*.lua</c> the lookup finds.</description></item>
/// </list>
/// In the shipped maps the internal name equals the file name. The map editors save a map's environment as
/// <c>&lt;internal name&gt;.bin</c> beside a map file of any name.
/// </para>
/// <para>
/// Planning reads only the file list (<see cref="Converter.Plan"/>), so a job claims the companions named after its map
/// file, the internal name's for every shipped map, and depends on every <c>.bin</c> of the installation and every
/// <c>.lua</c> beside the map: a change to one makes the map stale. The other <c>.bin</c> files of the map folders are
/// claimed with the maps, so the report does not list them as unconverted. A script the lookup finds in another folder
/// is read but not watched for changes.
/// </para>
/// <para>
/// The job reads the map's header only. The whole world part is not parsed here: its doodad records' size depends on
/// the doodad types' lifetimes, a fact of the registry the property scripts build when they run (and mods may change),
/// so <c>Sadk.Headless verify</c> parses every package with the base game's registry (assets.md §4.2).
/// </para>
/// </summary>
sealed class MapJob : ConversionJob
{
    public static readonly IJobFactory Factory = new MapFactory();

    readonly string map;
    readonly string? preview;
    readonly string? briefings, uiTable;

    MapJob(string map, IReadOnlyList<string> sources, string? preview, string? briefings, string? uiTable, IReadOnlyList<string> dependencies)
        : base("map:" + map, sources)
    {
        this.map = map; this.preview = preview;
        this.briefings = briefings; this.uiTable = uiTable;
        Dependencies = dependencies;
    }

    public override string Kind => "map";

    /// <summary>
    /// The folder the original puts before a map's script and cutscene names (<c>MapPath::BuildDirectory</c> S 0052c320,
    /// <c>MapPath_GetDataSubdir</c> S 0052c100): types 0 and 100 the free-game maps, 1 and 0x65 the campaign maps, 2 and 0x66
    /// the tutorial maps; null for the types whose folder is the player's documents folder (3, 0x67, 10, 0x6e), which
    /// the conversion does not read; empty for any other type.
    /// </summary>
    public static string? DataFolder(int mapType) => mapType switch
    {
        0 or 100 => @"[data]\maps\freeGameMaps\",
        1 or 0x65 => @"[data]\maps\campaignMaps\",
        2 or 0x66 => @"[data]\maps\tutorialMaps\",
        3 or 0x67 or 10 or 0x6e => null,
        _ => "",
    };

    /// <summary>
    /// The request for the map's environment (S 00685580): the name cut before its last <c>.</c>, plus <c>.bin</c>, without
    /// a folder.
    /// </summary>
    public static string EnvironmentRequest(string name) => (name.LastIndexOf('.') is >= 0 and var dot ? name[..dot] : name) + ".bin";

    public override void Run(ConversionContext ctx)
    {
        var s2m = ctx.Read(map);
        var info = S2mReader.ReadInfo(s2m);

        var name = info.Name;
        var stem = Path.GetFileNameWithoutExtension(map);
        if (!name.Equals(stem, StringComparison.OrdinalIgnoreCase))
            ctx.Report.Add("map: internal name differs from the file name", $"{map}: {name}");
        var lang = ctx.Install.Identity.Language;
        bool campaign = info.MapType == 1;
        var files = new SortedDictionary<string, byte[]>(StringComparer.Ordinal)
        {
            [$"world/{name}.s2m"] = s2m,
        };
        // the map's own folder stands in for the documents folder of the user-map and save types
        var folder = DataFolder(info.MapType) ?? map[..(map.LastIndexOf('/') + 1)].Replace('/', '\\');
        var read = new List<string>();
        if (ctx.Names.Resolve(EnvironmentRequest(name)) is { } bin)
        {
            // [TODO] S 006aea80: a .bin under 64 bytes fails the map here; the original reads the fields the file has
            var env = EnvData.ParseBin(ctx.Read(bin)) ?? throw new InvalidDataException($"{bin}: too short");
            files["world/environment.xml"] = Xml(env.ToXml());
            read.Add(bin);
        }
        if (preview is not null) files["preview.png"] = Bridges.PreviewToPng(ctx.Read(preview));
        if (ctx.Names.Resolve(folder + name + ".lua") is { } script)
        {
            ConvertScript(ctx, files, script, $"script/{name}.lua");
            read.Add(script);
        }
        foreach (var c in CutsceneFiles(ctx.Names, ctx.Install, folder, name))
        {
            ConvertScript(ctx, files, c, "script/" + Path.GetFileName(c));
            read.Add(c);
        }
        foreach (var unread in Sources.Skip(1).Where(s => s != preview && !read.Contains(s, StringComparer.Ordinal)))
            ctx.Report.Add("map: a companion named after the file, not after the map's internal name, is not read", $"{unread} ({map}: {name})");

        // the map's own text keys (assets.md §7): campaign map C<nn> owns B<n>_* (briefing pages, n without the
        // leading zero), C<nn> (title), C<nn>_* (subtitle, description, quests); a free map's title is the key of
        // its name in ui.txt
        var keys = new List<(string Key, string Value)>();
        string? titleKey = null, descriptionKey = null;
        if (campaign && briefings is not null && name.Length == 3 && int.TryParse(name[1..], out int number))
        {
            foreach (var (k, v) in TextTable(ctx, briefings))
                if (k.StartsWith($"B{number}_", StringComparison.Ordinal) || k == name || k.StartsWith(name + "_", StringComparison.Ordinal))
                    keys.Add((k, v));
            titleKey = name;
            descriptionKey = keys.Any(k => k.Key == name + "_desc") ? name + "_desc" : null;
        }
        else if (uiTable is not null && TextTable(ctx, uiTable).FirstOrDefault(kv => kv.Key == name) is { Key: not null } title)
        {
            keys.Add(title);
            titleKey = name;
        }
        if (keys.Count > 0)
            files[$"locale/{lang}/map.txt"] = Encoding.UTF8.GetBytes(string.Concat(keys.Select(k => $"{k.Key}\t{k.Value.Replace("\n", "\\n")}\r\n")));

        var hash = ContentHash(files);
        var manifest = new XElement("Map",
            new XAttribute("id", info.GuidValid ? new Guid(info.Guid).ToString() : ""),
            new XAttribute("name", name),
            new XAttribute("version", 1),
            new XAttribute("contentHash", hash),
            new XAttribute("format", "s2m"),
            new XAttribute("type", campaign ? "campaign" : "free"),
            new XAttribute("players", info.StartPositions.Count),
            new XAttribute("width", info.Width),
            new XAttribute("height", info.Height),
            new XAttribute("originalClients", "true"),
            new XAttribute("scriptApi", "original"));
        if (titleKey is not null) manifest.Add(new XAttribute("titleKey", titleKey));
        if (descriptionKey is not null) manifest.Add(new XAttribute("descriptionKey", descriptionKey));
        manifest.Add(new XElement("RequiredMods"));
        files["map.xml"] = Xml(manifest);
        if (!info.GuidValid) ctx.Report.Add("map: without a UUID", map);

        ctx.Write(this, $"maps/{name}.sadkmap", Zip(files));
    }

    /// <summary>
    /// The cutscene camera paths of map <paramref name="name"/>: every file name <c>&lt;name&gt;_*.lua</c> below <c>data</c>
    /// (ignoring case), each resolved as the original resolves <c>folder + file name</c> (S 0078a940).
    /// </summary>
    static IEnumerable<string> CutsceneFiles(Sadk.Formats.Install.BareNameIndex names, Installation install, string folder, string name)
    {
        var prefix = (name + "_").ToLowerInvariant();
        return install.Files
            .Select(f => Path.GetFileName(f.Path).ToLowerInvariant())
            .Where(n => n.StartsWith(prefix, StringComparison.Ordinal) && n.EndsWith(".lua", StringComparison.Ordinal))
            .Distinct(StringComparer.Ordinal)
            .Select(n => names.Resolve(folder + n))
            .OfType<string>()
            .Distinct(StringComparer.Ordinal)
            .Order(StringComparer.Ordinal);
    }

    void ConvertScript(ConversionContext ctx, SortedDictionary<string, byte[]> files, string source, string entry)
    {
        var plain = ctx.Read(source);
        files[entry] = Bridges.ConvertLua(ctx, plain, source);
        files[entry + ".orig"] = plain;
    }

    /// <summary>
    /// Keys and values of a text table in file order (formats-inventory.md §3.9).
    /// </summary>
    static List<(string Key, string Value)> TextTable(ConversionContext ctx, string path) =>
        ctx.Shared("table " + path, () => Sadk.Formats.Text.TextTable.Entries(Cp1252.Decode(ctx.Install.Read(path))).ToList());

    static byte[] Xml(XElement e)
    {
        var settings = new System.Xml.XmlWriterSettings { Indent = true, Encoding = new UTF8Encoding(false), NewLineChars = "\n" };
        using var ms = new MemoryStream();
        using (var w = System.Xml.XmlWriter.Create(ms, settings)) new XDocument(e).Save(w);
        return ms.ToArray();
    }

    static string ContentHash(SortedDictionary<string, byte[]> files)
    {
        using var sha = System.Security.Cryptography.IncrementalHash.CreateHash(System.Security.Cryptography.HashAlgorithmName.SHA256);
        foreach (var (path, bytes) in files)
        {
            sha.AppendData(Encoding.UTF8.GetBytes(path + "\n" + bytes.Length + "\n"));
            sha.AppendData(bytes);
        }
        return System.Convert.ToHexString(sha.GetHashAndReset()).ToLowerInvariant();
    }

    /// <summary>
    /// Entries in name order with a fixed time, so the archive's bytes depend only on its contents.
    /// </summary>
    static byte[] Zip(SortedDictionary<string, byte[]> files)
    {
        using var ms = new MemoryStream();
        using (var zip = new ZipArchive(ms, ZipArchiveMode.Create, leaveOpen: true))
            foreach (var (path, bytes) in files)
            {
                var e = zip.CreateEntry(path, CompressionLevel.Optimal);
                e.LastWriteTime = new DateTimeOffset(1980, 1, 1, 0, 0, 0, TimeSpan.Zero);
                using var s = e.Open();
                s.Write(bytes);
            }
        return ms.ToArray();
    }

    sealed class MapFactory : IJobFactory
    {
        public IEnumerable<ConversionJob> Claim(Installation install, ISet<string> unclaimed)
        {
            var lang = install.Identity.Language;
            string? Table(string file) => install.Get($"game/language/{lang}/{file}")?.Path;
            var briefings = Table("briefings.txt");
            var ui = Table("ui.txt");
            var tables = new[] { briefings, ui }.OfType<string>().ToList();
            static string Folder(string path) => path[..(path.LastIndexOf('/') + 1)];
            var maps = unclaimed.Where(p => p.EndsWith(".s2m", StringComparison.OrdinalIgnoreCase)).ToList();
            var mapFolders = maps.Select(Folder).ToHashSet(StringComparer.OrdinalIgnoreCase);
            // what a map's sidecars can be: any .bin (its environment is asked for without a folder), the scripts beside it
            var bins = install.Files.Select(f => f.Path).Where(p => PerFileFactory.HasExtension(p, ".bin")).ToList();
            var jobs = new List<ConversionJob>();
            foreach (var map in maps)
            {
                var dir = Folder(map);
                var stem = Path.GetFileNameWithoutExtension(map);
                string? Companion(string ext) => unclaimed.FirstOrDefault(p => p.Equals(dir + stem + ext, StringComparison.OrdinalIgnoreCase));
                var cutscenes = unclaimed.Where(p => p.StartsWith(dir + stem + "_", StringComparison.OrdinalIgnoreCase)
                                                     && p.EndsWith(".lua", StringComparison.OrdinalIgnoreCase)
                                                     && p.LastIndexOf('/') == dir.Length - 1).ToList();
                var preview = Companion(".bmp");
                var sources = new[] { map }.Concat(new[] { Companion(".bin"), preview, Companion(".lua") }.OfType<string>()).Concat(cutscenes).ToList();
                var own = sources.ToHashSet(StringComparer.Ordinal);
                var scripts = install.Files.Select(f => f.Path)
                    .Where(p => PerFileFactory.HasExtension(p, ".lua") && Folder(p).Equals(dir, StringComparison.OrdinalIgnoreCase));
                var deps = tables.Concat(bins).Concat(scripts).Where(p => !own.Contains(p)).Distinct(StringComparer.Ordinal).ToList();
                jobs.Add(new MapJob(map, sources, preview, briefings, ui, deps) { Weight = install.Get(map)!.Size });
            }
            // the map folders' other .bin files are environments asked for by an internal name: they go with the maps
            foreach (var p in unclaimed.Where(p => PerFileFactory.HasExtension(p, ".bin") && mapFolders.Contains(Folder(p))).ToList())
                unclaimed.Remove(p);
            return jobs;
        }
    }
}
