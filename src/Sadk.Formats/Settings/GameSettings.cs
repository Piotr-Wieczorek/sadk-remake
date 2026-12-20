using System.Globalization;
using System.Xml.Linq;
using Sadk.Formats.Container;
using Sadk.Formats.Install;

namespace Sadk.Formats.Settings;

/// <summary>
/// The presentation settings a map view needs, read from the XML files of <c>data/game/settings</c>
/// (sadk-resurrected/docs/sim/rendering.md §6). <c>[data]</c> in a path is <c>data/game</c>.
/// <para>
/// Every value comes from the files. Where an attribute is absent, a value applies only when it is the original
/// executable's own default, cited with its address; otherwise the value stays absent (null, or -1 for an index) and
/// <see cref="Problems"/> names it, so the renderer reports it and does without, instead of drawing with a value the
/// data never gave.
/// </para>
/// </summary>
public sealed partial class GameSettings
{
    /// <summary>
    /// <c>&lt;install&gt;/data/game</c>, the folder <c>[data]</c> stands for.
    /// </summary>
    public string GameData { get; }

    /// <summary>
    /// The settings files that were not there.
    /// </summary>
    public List<string> Missing { get; } = new();

    /// <summary>
    /// Attributes the renderer needs that the files do not give and the original has no default for
    /// (<c>graphics.xml: &lt;Map scaling&gt;</c>, <c>graphics.xml: WaterProperty Default: waterColor</c>, ...).
    /// </summary>
    public List<string> Problems { get; } = new();

    GameSettings(string gameData) => GameData = gameData;

    readonly Dictionary<string, object> sections = new(StringComparer.Ordinal);

    /// <summary>
    /// What the section readers read (<see cref="GameSettingsSection"/>), by the section's name: a mod's own elements of the
    /// settings files.
    /// </summary>
    [Sadk.Engine.ModApi(Since = "0.4")]
    public IReadOnlyDictionary<string, object> Sections => sections;

    /// <summary>
    /// The value a section reader read under a name, or null when it read none or one of another type.
    /// </summary>
    [Sadk.Engine.ModApi(Since = "0.4")]
    public T? Section<T>(string name) where T : class => sections.GetValueOrDefault(name) as T;

    /// <summary>
    /// The settings files of an installation's <c>data</c> folder (encrypted or plain).
    /// </summary>
    public static GameSettings Load(string dataFolder)
    {
        var gameData = Path.Combine(dataFolder, "game");
        return Load(name => Xml(Path.Combine(gameData, "settings", name)), gameData);
    }

    /// <summary>
    /// The settings from documents the caller provides by file name (<c>graphics.xml</c>, <c>terrain_static_data.xml</c>,
    /// <c>map_objects.xml</c>, <c>animals.xml</c>, <c>buildings.xml</c>, <c>local_enviroment.xml</c>): the game passes its mod set's
    /// merged and patched presentation documents (<c>game/settings/&lt;name&gt;</c>). A file the function does not have (null)
    /// reads as empty, so its defaults apply; <c>Missing</c> names it. <c>gameData</c> is only for <c>Resolve</c>.
    /// <para>
    /// <paramref name="readers"/> read sections of their own after the original's, each from its file's document
    /// (<see cref="Sections"/>); a reader that throws is a problem (<see cref="Problems"/>) and reads nothing.
    /// </para>
    /// </summary>
    public static GameSettings Load(Func<string, XDocument?> documents, string gameData = "", IEnumerable<GameSettingsSection>? readers = null)
    {
        var s = new GameSettings(gameData);
        XDocument Doc(string name)
        {
            if (documents(name) is { Root: not null } d) return d;
            s.Missing.Add(name);
            return new XDocument(new XElement("Missing"));
        }

        var graphics = Doc("graphics.xml");
        s.ReadGraphics(graphics);
        s.ReadDaytime(graphics);
        s.ReadTerrainPatterns(Doc("terrain_static_data.xml"));
        s.ReadLandscapeElements(Doc("map_objects.xml"));
        s.ReadAnimals(Doc("animals.xml"));
        s.ReadBuildings(Doc("buildings.xml"));
        s.ReadEnvironment(Doc("local_enviroment.xml"));
        foreach (var reader in readers ?? Array.Empty<GameSettingsSection>())
        {
            try
            {
                if (reader.Read(Doc(reader.File)) is { } value) s.sections[reader.Name] = value;
            }
            catch (Exception e) when (e is FormatException or InvalidDataException or InvalidOperationException or ArgumentException)
            {
                s.Problems.Add($"{reader.File}: section {reader.Name}: {e.Message}");
            }
        }
        return s;
    }

    /// <summary>
    /// The file under data/game an original reference names (<see cref="OriginalReference.Readings"/>):
    /// <c>[data]\map\textures\x.dds</c> → <c>&lt;GameData&gt;/map/textures/x.dds</c>, matched without regard to case; the
    /// last reading's path when no reading is a file.
    /// </summary>
    public string Resolve(string path)
    {
        string? last = null;
        foreach (var p in OriginalReference.Readings(path))
        {
            var full = Path.Combine(GameData, p.Replace('/', Path.DirectorySeparatorChar));
            if (File.Exists(full)) return full;
            if (FindIgnoringCase(GameData, p.Split('/')) is { } found) return found;
            last = full;
        }
        return last!;
    }

    /// <summary>
    /// The data names files without regard to case (Windows); on other systems each part is matched.
    /// </summary>
    static string? FindIgnoringCase(string dir, string[] parts)
    {
        foreach (var part in parts)
        {
            if (part.Length == 0) continue;
            var next = Directory.Exists(dir)
                ? Directory.EnumerateFileSystemEntries(dir).FirstOrDefault(e => string.Equals(Path.GetFileName(e), part, StringComparison.OrdinalIgnoreCase))
                : null;
            if (next is null) return null;
            dir = next;
        }
        return File.Exists(dir) ? dir : null;
    }

    internal static XDocument Xml(string path) => ParseXml(SadkContainer.ReadFile(path));

    /// <summary>
    /// A settings file's plain bytes as XML: Latin-1 text, a leading UTF-8 byte-order mark skipped.
    /// </summary>
    public static XDocument ParseXml(byte[] plain)
    {
        var text = System.Text.Encoding.Latin1.GetString(plain);
        if (text.StartsWith("ï»¿")) text = text[3..];               // UTF-8 BOM read as Latin-1
        return XDocument.Parse(text);
    }

    /// <summary>
    /// The numbers of an attribute value, separated by white space; null when one of them is not a number.
    /// </summary>
    internal static float[]? TryFloats(string s)
    {
        var parts = s.Split((char[]?)null, StringSplitOptions.RemoveEmptyEntries);
        var numbers = new float[parts.Length];
        for (int i = 0; i < parts.Length; i++)
            if (!float.TryParse(parts[i], NumberStyles.Float, CultureInfo.InvariantCulture, out numbers[i])) return null;
        return numbers;
    }

    /// <summary>
    /// The numbers of an attribute value, separated by white space; a <see cref="FormatException"/> when one is not a number.
    /// </summary>
    internal static float[] Floats(string s) => TryFloats(s) ?? throw new FormatException($"not a list of numbers: \"{s}\"");

    static float Num(XElement e, string a, float def) => e.Attribute(a) is { } v ? Floats(v.Value)[0] : def;

    /// <summary>
    /// The first <c>n</c> numbers of an attribute; null when it is absent or has fewer.
    /// </summary>
    static float[]? Opt(XElement e, string a, int n) =>
        e.Attribute(a) is { } v && Floats(v.Value) is { } f && f.Length >= n ? f[..n] : null;

    static float? Opt(XElement e, string a) => Opt(e, a, 1)?[0];
    static bool Bool(XElement e, string a) => e.Attribute(a)?.Value.Trim().Equals("true", StringComparison.OrdinalIgnoreCase) == true;
    static float[] Vec(XElement e, string a, params float[] def)
    {
        if (e.Attribute(a) is not { } v) return def;
        var f = Floats(v.Value);
        return f.Length >= def.Length ? f : f.Concat(def.Skip(f.Length)).ToArray();
    }
}

/// <summary>
/// A reader of a section of the original's settings files that the original does not read (docs/remake/assets.md §6.1): a
/// mod's own element of <c>graphics.xml</c>, a file of its own beside them. <see cref="GameSettings.Load(Func{string, XDocument?}, string, IEnumerable{GameSettingsSection}?)"/>
/// hands it the merged and patched document of <see cref="File"/> (an empty one when there is none) and keeps what it returns
/// under <see cref="Name"/> (<see cref="GameSettings.Section{T}"/>); null keeps nothing.
/// <code><![CDATA[
/// new GameSettingsSection("mymod.mist", "graphics.xml", doc => doc.Root?.Element("MyModMist") is { } e ? new Mist(e) : null)
/// ]]></code>
/// </summary>
/// <param name="Name">the section's name: a mod's starts with its id</param>
/// <param name="File">the settings file it reads (<c>graphics.xml</c>), by its name in <c>game/settings</c></param>
/// <param name="Read">what it makes of the document</param>
[Sadk.Engine.ModApi(Since = "0.4")]
public sealed record GameSettingsSection(string Name, string File, Func<XDocument, object?> Read);
