using System.Xml.Linq;

namespace Sadk.Engine.Mods;

/// <summary>
/// The code of maps the player allowed (docs/remake/map-editor.md §6.3, mods.md §7.4), by content hash
/// (<see cref="MapBrings.CodeHash"/>): <c>&lt;user data&gt;/map-code.xml</c>. The map's name is kept for the reader of the file; the
/// hash alone counts, so a map whose code changed asks again.
/// </summary>
public sealed class MapConsents
{
    /// <summary>
    /// The file's name in the user's folder.
    /// </summary>
    public const string FileName = "map-code.xml";

    readonly string path;
    readonly Dictionary<string, string> allowed = new(StringComparer.Ordinal);

    MapConsents(string path) => this.path = path;

    /// <summary>
    /// Nothing allowed, and nothing written: a run that answers by its command line alone.
    /// </summary>
    public static MapConsents None() => new("");

    /// <summary>
    /// Reads the file; one that is missing or does not read allows nothing.
    /// </summary>
    public static MapConsents Load(string folder)
    {
        var c = new MapConsents(System.IO.Path.Combine(folder, FileName));
        if (!File.Exists(c.path)) return c;
        try
        {
            foreach (var e in XDocument.Load(c.path).Root?.Elements("Allow") ?? Enumerable.Empty<XElement>())
                if ((string?)e.Attribute("hash") is { Length: > 0 } hash) c.allowed[hash] = (string?)e.Attribute("map") ?? "";
        }
        catch (Exception e) when (e is System.Xml.XmlException or IOException or UnauthorizedAccessException)
        {
            c.allowed.Clear();
        }
        return c;
    }

    /// <summary>
    /// Whether the player allowed the code of this hash.
    /// </summary>
    public bool Allows(string hash) => allowed.ContainsKey(hash);

    /// <summary>
    /// Remembers that the player allowed it; false when the file cannot be written (it then counts for this run).
    /// </summary>
    public bool Allow(string hash, string map)
    {
        if (allowed.TryGetValue(hash, out var name) && name == map) return true;
        allowed[hash] = map;
        if (path.Length == 0) return true;
        try
        {
            Directory.CreateDirectory(System.IO.Path.GetDirectoryName(path)!);
            new XDocument(new XElement("MapCode", allowed.OrderBy(a => a.Value, StringComparer.Ordinal).ThenBy(a => a.Key, StringComparer.Ordinal)
                .Select(a => new XElement("Allow", new XAttribute("hash", a.Key), new XAttribute("map", a.Value))))).Save(path + ".tmp");
            File.Move(path + ".tmp", path, overwrite: true);
            return true;
        }
        catch (Exception e) when (e is IOException or UnauthorizedAccessException) { return false; }
    }
}
