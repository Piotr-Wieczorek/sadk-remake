using System.IO.Compression;
using System.Text;
using System.Xml.Linq;
using Sadk.Formats.Map;
using Sadk.Formats.Properties;
using Sadk.Formats.Settings;
using Sadk.Formats.Text;

namespace Sadk.Convert.Jobs;

/// A map package (`<name>.sadkmap`, docs/remake/assets.md §7) from an `.s2m` and its companions: the `.bin`
/// sidecar, the `.bmp` preview, the map script and its cutscene camera paths (campaign maps), and the map's own keys
/// of the language tables. The package is a zip with fixed entry order and times, so the same sources give the same
/// bytes.
///
/// Companions are found by the map's internal name (MapInfo +0x24), which the original builds the `.lua` and `.bin`
/// paths from (map-format.md §1.3); in the shipped maps it equals the file name. Cutscenes are
/// `<name>_<k><label>.lua` beside the map (camera-input-cutscenes.md §3.7).
sealed class MapJob : ConversionJob
{
    public static readonly IJobFactory Factory = new MapFactory();

    readonly string map;
    readonly string? bin, preview, script;
    readonly IReadOnlyList<string> cutscenes;
    readonly string? briefings, uiTable;

    MapJob(string map, string? bin, string? preview, string? script, IReadOnlyList<string> cutscenes, string? briefings, string? uiTable,
           IReadOnlyList<string> dependencies)
        : base("map:" + map, new[] { map }.Concat(new[] { bin, preview, script }.OfType<string>()).Concat(cutscenes).ToList())
    {
        this.map = map; this.bin = bin; this.preview = preview; this.script = script; this.cutscenes = cutscenes;
        this.briefings = briefings; this.uiTable = uiTable;
        Dependencies = dependencies;
    }

    public override string Kind => "map";

    public override void Run(ConversionContext ctx)
    {
        var s2m = ctx.Read(map);
        var info = S2mReader.ReadInfo(s2m);
        // the self-check: the whole map parses to its last byte (assets.md §4.2)
        var props = ctx.Shared("property scripts", () => PropertyScripts.Load(ctx.Install.FullPath("game/scripts/properties")));
        S2mReader.Parse(s2m, id => (props.Get("dd", id)?.Int("setLifeTime") ?? -1) >= 0);

        var name = info.Name;
        if (!name.Equals(Path.GetFileNameWithoutExtension(map), StringComparison.OrdinalIgnoreCase))
            ctx.Report.Add("map: internal name differs from the file name", $"{map}: {name}");
        var lang = ctx.Install.Identity.Language;
        bool campaign = info.MapType == 1;
        var files = new SortedDictionary<string, byte[]>(StringComparer.Ordinal)
        {
            [$"world/{name}.s2m"] = s2m,
        };
        if (bin is not null)
        {
            var env = EnvData.ParseBin(ctx.Read(bin)) ?? throw new InvalidDataException($"{bin}: too short");
            files["world/environment.xml"] = Xml(env.ToXml());
        }
        if (preview is not null) files["preview.png"] = MapBridges.PreviewToPng(ctx.Read(preview));
        if (script is not null) ConvertScript(ctx, files, script, $"script/{name}.lua");
        foreach (var c in cutscenes) ConvertScript(ctx, files, c, "script/" + Path.GetFileName(c));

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

        ctx.WriteMap(this, name + ".sadkmap", Zip(files));
    }

    void ConvertScript(ConversionContext ctx, SortedDictionary<string, byte[]> files, string source, string entry)
    {
        var plain = ctx.Read(source);
        files[entry] = MapBridges.ConvertLua(ctx, plain, source);
        files[entry + ".orig"] = plain;
    }

    /// Keys and values of a text table in file order (formats-inventory.md §3.9).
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

    /// Entries in name order with a fixed time, so the archive's bytes depend only on its contents.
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
            var deps = new[] { briefings, ui }.OfType<string>()
                .Concat(install.Files.Select(f => f.Path).Where(p => p.StartsWith("game/scripts/properties/", StringComparison.OrdinalIgnoreCase)))
                .ToList();
            foreach (var map in unclaimed.Where(p => p.EndsWith(".s2m", StringComparison.OrdinalIgnoreCase)).ToList())
            {
                var dir = map[..(map.LastIndexOf('/') + 1)];
                var stem = Path.GetFileNameWithoutExtension(map);
                string? Companion(string ext) => unclaimed.FirstOrDefault(p => p.Equals(dir + stem + ext, StringComparison.OrdinalIgnoreCase));
                var cutscenes = unclaimed.Where(p => p.StartsWith(dir + stem + "_", StringComparison.OrdinalIgnoreCase)
                                                     && p.EndsWith(".lua", StringComparison.OrdinalIgnoreCase)
                                                     && p.LastIndexOf('/') == dir.Length - 1).ToList();
                yield return new MapJob(map, Companion(".bin"), Companion(".bmp"), Companion(".lua"), cutscenes, briefings, ui, deps)
                {
                    Weight = install.Get(map)!.Size,
                };
            }
        }
    }
}

/// The two places the map packager uses other converters.
static class MapBridges
{
    public static byte[] PreviewToPng(byte[] bmp) => throw new NotImplementedException("BMP → PNG: textures branch");

    public static byte[] ConvertLua(ConversionContext ctx, byte[] plain, string source) => throw new NotImplementedException("Lua converter: lua branch");
}
