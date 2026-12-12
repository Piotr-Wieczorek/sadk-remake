using System.Xml.Linq;
using Sadk.Engine;
using Sadk.Engine.Mods;

namespace Core.MapEditor;

/// <summary>
/// What a map does with a mod (docs/remake/map-editor.md §6.1).
/// </summary>
[ModApi(Since = "0.3")]
public enum MapModUse
{
    /// <summary>
    /// The map says nothing of the mod.
    /// </summary>
    None,

    /// <summary>
    /// A copy of the mod lies in the package and comes with the map.
    /// </summary>
    Carried,

    /// <summary>
    /// The map names the mod, and the player installs it.
    /// </summary>
    Required,
}

/// <summary>
/// The mods of a map as its package holds them (docs/remake/map-editor.md §6.1; assets.md §7.1): the files under <c>mods/</c> and the
/// rows of <c>RequiredMods</c> in <c>map.xml</c>. It does not change: each change gives another one, so the editor undoes one by taking
/// the earlier back (<see cref="EditorSession.SetMods"/>). What is not changed keeps its bytes.
/// </summary>
[ModApi(Since = "0.3")]
public sealed class MapMods
{
    MapMods(IReadOnlyDictionary<string, byte[]> files, IReadOnlyList<MapRequirement> rows)
    {
        Files = files;
        Rows = rows;
        Brings = MapBrings.Read("", "", files, RequiredXml(), []);
    }

    /// <summary>
    /// A map without mods.
    /// </summary>
    public static MapMods None { get; } = new(new Dictionary<string, byte[]>(), []);

    /// <summary>
    /// The mods of a package's bytes.
    /// </summary>
    public static MapMods Read(byte[] package) =>
        new(MapBrings.ModFiles(package), MapBrings.OfPackage("", package).Rows);

    /// <summary>
    /// The package's files under <c>mods/</c>, by their path in it.
    /// </summary>
    public IReadOnlyDictionary<string, byte[]> Files { get; }

    /// <summary>
    /// The rows of <c>RequiredMods</c>, by id: the mods the player needs, and the accepted versions of the carried ones.
    /// </summary>
    public IReadOnlyList<MapRequirement> Rows { get; }

    /// <summary>
    /// The same as the game reads it.
    /// </summary>
    public MapBrings Brings { get; }

    public bool IsEmpty => Files.Count == 0 && Rows.Count == 0;

    /// <summary>
    /// What the map does with the mod of the id.
    /// </summary>
    public MapModUse UseOf(string id) => Carried(id) is not null ? MapModUse.Carried : Rows.Any(r => r.Id == id) ? MapModUse.Required : MapModUse.None;

    /// <summary>
    /// The copy of the id in the package, or null.
    /// </summary>
    public MapMod? Carried(string id) => Brings.Mods.FirstOrDefault(m => m.Source.Id == id);

    /// <summary>
    /// The versions the map accepts of the mod: its row's, or for a copy without one the copy's version alone.
    /// </summary>
    public VersionRange RangeOf(string id) => Rows.FirstOrDefault(r => r.Id == id)?.Range ?? Carried(id)?.Accepts ?? VersionRange.Any;

    /// <summary>
    /// The map with a copy of the mod (<see cref="ModPack.Pack"/>), in place of one it has, and the installed versions that do instead of it.
    /// </summary>
    public MapMods Carry(ModSource mod, VersionRange accepts)
    {
        var files = WithoutCopy(mod.Id);
        files[$"{MapBrings.ModsFolder}{mod.Id}.zip"] = ModPack.Pack(mod);
        return new(files, WithRow(new MapRequirement(mod.Id, accepts, "")));
    }

    /// <summary>
    /// The map without a copy of the mod that names it as one the player installs.
    /// </summary>
    /// <param name="id">the mod</param>
    /// <param name="range">the versions that do</param>
    /// <param name="contentHash">the one content that does (<see cref="ModSource.ContentHash"/>); empty: any</param>
    public MapMods Require(string id, VersionRange range, string contentHash = "") =>
        new(WithoutCopy(id), WithRow(new MapRequirement(id, range, contentHash)));

    /// <summary>
    /// The map with other accepted versions of a mod it has.
    /// </summary>
    public MapMods Accept(string id, VersionRange range, string contentHash = "") =>
        UseOf(id) == MapModUse.None ? this : new(Files, WithRow(new MapRequirement(id, range, contentHash)));

    /// <summary>
    /// The map without the mod.
    /// </summary>
    public MapMods Drop(string id) => new(WithoutCopy(id), Rows.Where(r => r.Id != id).ToList());

    /// <summary>
    /// <c>map.xml</c>'s <c>RequiredMods</c>.
    /// </summary>
    public XElement RequiredXml() => new("RequiredMods", Rows.Select(r => new XElement("Mod", new XAttribute("id", r.Id),
        r.Range.Text is "" or "*" ? null : new XAttribute("version", r.Range.Text),
        r.ContentHash.Length == 0 ? null : new XAttribute("contentHash", r.ContentHash))));

    /// <summary>
    /// Whether both say the same of every mod, with the same bytes.
    /// </summary>
    public bool Same(MapMods other) => ReferenceEquals(this, other)
        || XNode.DeepEquals(RequiredXml(), other.RequiredXml())
        && Files.Count == other.Files.Count
        && Files.All(f => other.Files.TryGetValue(f.Key, out var bytes) && bytes.AsSpan().SequenceEqual(f.Value));

    SortedDictionary<string, byte[]> WithoutCopy(string id)
    {
        var files = new SortedDictionary<string, byte[]>(StringComparer.Ordinal);
        var place = Carried(id)?.Place;
        foreach (var (path, bytes) in Files)
            if (place is null || path != place && !path.StartsWith(place + "/", StringComparison.Ordinal)) files[path] = bytes;
        return files;
    }

    List<MapRequirement> WithRow(MapRequirement row) => Rows.Where(r => r.Id != row.Id).Append(row).OrderBy(r => r.Id, StringComparer.Ordinal).ToList();
}
