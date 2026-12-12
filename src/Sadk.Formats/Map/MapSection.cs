using System.Collections;
using System.Text;
using System.Xml;
using System.Xml.Linq;

namespace Sadk.Formats.Map;

/// <summary>
/// A section of a map in the remake's format (docs/remake/map-editor.md §6): what the <c>.s2m</c> has no room for, one file of the
/// package each (<c>world/sections/&lt;id&gt;.xml</c>), named, versioned and owned by a system of the simulation:
/// <code><![CDATA[
/// <Section owner="core.game" version="1">
///   <FixedTribe slot="0"/>
/// </Section>
/// ]]></code>
/// A section keeps the bytes it was read from, so one that nobody present owns is written back as it was.
/// </summary>
public sealed class MapSection
{
    /// <summary>
    /// The folder of the sections in a map package.
    /// </summary>
    public const string Folder = "world/sections/";

    const string Extension = ".xml";

    MapSection(string id, byte[] bytes, XElement root)
    {
        Id = id;
        Bytes = bytes;
        Root = root;
        Owner = (string?)root.Attribute("owner") ?? "";
        Version = (int?)root.Attribute("version") ?? 1;
    }

    /// <summary>
    /// A section made from its content.
    /// </summary>
    /// <param name="id">the section's name, also its file's: letters, digits, <c>.</c>, <c>-</c> and <c>_</c></param>
    /// <param name="owner">the id of the mod whose system owns it, named to a player who does not have it</param>
    /// <param name="version">the version of its form</param>
    /// <param name="content">its elements</param>
    public static MapSection Make(string id, string owner, int version, IEnumerable<XElement> content)
    {
        if (!IsId(id)) throw new ArgumentException($"\"{id}\" is no name of a map section (letters, digits, '.', '-', '_')", nameof(id));
        var root = new XElement("Section", new XAttribute("owner", owner), new XAttribute("version", version), content);
        using var ms = new MemoryStream();
        using (var w = XmlWriter.Create(ms, new XmlWriterSettings { Indent = true, Encoding = new UTF8Encoding(false), NewLineChars = "\n" }))
            new XDocument(root).Save(w);
        return new MapSection(id, ms.ToArray(), root);
    }

    /// <summary>
    /// The section of a package's file, or null when the path is no section's; an <see cref="InvalidDataException"/> when the file
    /// is not one.
    /// </summary>
    public static MapSection? Read(string path, Func<byte[]> read)
    {
        if (IdOf(path) is not { } id) return null;
        var bytes = read();
        try
        {
            // maps come from anyone: no document type, so no entities to expand
            using var r = XmlReader.Create(new MemoryStream(bytes), new XmlReaderSettings { DtdProcessing = DtdProcessing.Prohibit, XmlResolver = null });
            var root = XDocument.Load(r).Root!;
            if (root.Name != "Section") throw new InvalidDataException($"{path}: its root is <{root.Name}>, not <Section>");
            return new MapSection(id, bytes, root);
        }
        catch (Exception e) when (e is XmlException or FormatException) { throw new InvalidDataException($"{path}: {e.Message}", e); }
    }

    /// <summary>
    /// The id of the section a package path holds, or null for another file.
    /// </summary>
    public static string? IdOf(string path) =>
        path.StartsWith(Folder, StringComparison.OrdinalIgnoreCase) && path.EndsWith(Extension, StringComparison.OrdinalIgnoreCase)
        && path[Folder.Length..^Extension.Length] is var id && IsId(id) ? id : null;

    static bool IsId(string id) => id.Length > 0 && id.All(c => char.IsAsciiLetterOrDigit(c) || c is '.' or '-' or '_');

    /// <summary>
    /// The section's name, unique in a map: <c>&lt;mod id&gt;.&lt;name&gt;</c>.
    /// </summary>
    public string Id { get; }

    /// <summary>
    /// The id of the mod whose system wrote it; empty when the file names none.
    /// </summary>
    public string Owner { get; }

    /// <summary>
    /// The version of its form (1 when the file names none).
    /// </summary>
    public int Version { get; }

    /// <summary>
    /// The root element <c>Section</c>; not to be changed.
    /// </summary>
    public XElement Root { get; }

    /// <summary>
    /// The file's bytes.
    /// </summary>
    public byte[] Bytes { get; }

    /// <summary>
    /// The path of its file in a map package.
    /// </summary>
    public string Path => Folder + Id + Extension;

    public override string ToString() => $"{Id} v{Version}";
}

/// <summary>
/// The sections of a map (<see cref="S2mMap.Sections"/>), one of each id, in the order of their ids, so the same sections give
/// the same package and the same hash.
/// </summary>
public sealed class MapSectionList : IReadOnlyCollection<MapSection>
{
    readonly SortedDictionary<string, MapSection> byId = new(StringComparer.Ordinal);

    public int Count => byId.Count;

    /// <summary>
    /// The section of an id, or null.
    /// </summary>
    public MapSection? Find(string id) => byId.GetValueOrDefault(id);

    /// <summary>
    /// Puts a section in, in place of one of its id.
    /// </summary>
    public void Put(MapSection section) => byId[section.Id] = section;

    /// <summary>
    /// Puts every section of another list in.
    /// </summary>
    public void PutAll(IEnumerable<MapSection> sections)
    {
        foreach (var s in sections) Put(s);
    }

    public bool Remove(string id) => byId.Remove(id);

    public void Clear() => byId.Clear();

    public IEnumerator<MapSection> GetEnumerator() => byId.Values.GetEnumerator();

    IEnumerator IEnumerable.GetEnumerator() => GetEnumerator();
}
