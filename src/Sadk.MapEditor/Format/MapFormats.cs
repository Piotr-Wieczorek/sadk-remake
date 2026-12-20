using System.Xml.Linq;
using Sadk.Engine;
using Sadk.Engine.Registry;
using Sadk.Engine.Mods;
using Sadk.Engine.Simulation;

namespace Core.MapEditor;

/// <summary>
/// The map formats (docs/remake/map-editor.md §6.4): the registry of the formats the editor saves in (<see cref="MapFormat"/>),
/// which format a package's map has, and which registry entries a format without mods' entries can hold.
/// <para>
/// <b>In the package</b>: <c>map.xml</c> records the format the editor saved the map in as <c>mapFormat="&lt;id&gt;"</c>, so a
/// map keeps its format across save and open. A package without the attribute is a converted map of the installation
/// (<c>originalClients="true"</c>, the converter's <c>MapJob</c>), which opens in the Original format, or a package of another
/// writer, which opens in the default format. A package of a format whose map the original loads says
/// <c>originalClients="true"</c> too (<see cref="MapFormat.OriginalClients"/>).
/// </para>
/// <code><![CDATA[
/// ctx.Register(MapFormats.Registry, new MapFormat("mymod.dng", "!mymod.format.dng", 300) { Write = save => MyDngFiles.Saving(save) });
/// ]]></code>
/// </summary>
[ModApi(Since = "0.3")]
public static class MapFormats
{
    /// <summary>
    /// The formats File, Set map format offers, in their order: core.mapeditor's Remake and Original
    /// (<see cref="MapFormat.Remake"/>, <see cref="MapFormat.Original"/>), a mod's.
    /// </summary>
    [ModApi(Since = "0.4")]
    public static readonly RegistryKey<MapFormat> Registry = EditorEntries.Key<MapFormat>("core.mapeditor.formats");

    /// <summary>
    /// The id of the Remake format, the default: a new map's, and a package's whose format nobody registered.
    /// </summary>
    [ModApi(Since = "0.4")]
    public const string RemakeId = "remake";

    /// <summary>
    /// The id of the Original format: a converted map's of the installation.
    /// </summary>
    [ModApi(Since = "0.4")]
    public const string OriginalId = "original";

    /// <summary>
    /// core.mapeditor's formats, as it registers them.
    /// </summary>
    [ModApi(Since = "0.4")]
    public static IReadOnlyList<MapFormat> Own { get; } = [MapFormat.Remake, MapFormat.Original];

    /// <summary>
    /// The format of a new map: the one registered as <see cref="RemakeId"/>, core.mapeditor's Remake format without one.
    /// </summary>
    [ModApi(Since = "0.4")]
    public static MapFormat Default => Registry.Get(RemakeId) ?? MapFormat.Remake;

    /// <summary>
    /// The format of an id (the letters' case ignored), or null when none is registered under it.
    /// </summary>
    [ModApi(Since = "0.4")]
    public static MapFormat? Find(string? id)
    {
        if (id is null) return null;
        if (Registry.Get(id) is { } exact) return exact;
        foreach (var f in Registry.All())
            if (string.Equals(f.Id, id, StringComparison.OrdinalIgnoreCase)) return f;
        return null;
    }

    /// <summary>
    /// The manifest attribute that records the format.
    /// </summary>
    public const string Attribute = "mapFormat";

    /// <summary>
    /// The format of a package's map from its manifest (null: a new map, <see cref="Default"/>): the one its <c>mapFormat</c> names
    /// (the default when nobody registered it); without the attribute the Original format for a package the original loads, else the
    /// default.
    /// </summary>
    public static MapFormat Of(XElement? manifest)
    {
        if (manifest is null) return Default;
        if ((string?)manifest.Attribute(Attribute) is { } named) return Find(named) ?? Default;
        return string.Equals((string?)manifest.Attribute("originalClients"), "true", StringComparison.OrdinalIgnoreCase)
            ? Find(OriginalId) ?? MapFormat.Original : Default;
    }

    /// <summary>
    /// The format of a package's map from its bytes: the manifest's (<see cref="Of(XElement?)"/>), but a map with mods of its own
    /// or required mods in a format without mods, or C# scripts in one without scripts, is a map of the default format whatever
    /// the manifest says, since a save in that format would lose them (docs/remake/map-editor.md §6.4).
    /// </summary>
    public static MapFormat OfPackage(byte[] package)
    {
        var format = Of(Manifest(package));
        var brings = Sadk.Engine.Mods.MapBrings.OfPackage("", package);
        bool lost = (brings.Mods.Count > 0 || brings.Required.Count > 0 || brings.Problems.Count > 0) && !format.Mods
            || brings.Scripts.Count > 0 && !format.Scripts;
        return lost ? Default : format;
    }

    /// <summary>
    /// What a package of a format keeps of the files it carries over (<see cref="MapPackages.Companions"/>): without the map's own
    /// assets (<c>assets/</c>) in a format without own content, without the bundled mods (<c>mods/</c>) in one without mods, and
    /// the environment reduced to what the original's <c>.bin</c> holds in one without the environment's additions
    /// (<see cref="OriginalFiles.Environment"/>), so the remake plays the map as that format has it.
    /// </summary>
    [ModApi(Since = "0.4")]
    public static SortedDictionary<string, byte[]> Kept(IReadOnlyDictionary<string, byte[]> companions, MapFormat format)
    {
        var kept = new SortedDictionary<string, byte[]>(StringComparer.Ordinal);
        foreach (var (path, bytes) in companions)
        {
            if (!format.OwnContent && path.StartsWith("assets/", StringComparison.Ordinal)) continue;
            if (!format.Mods && path.StartsWith("mods/", StringComparison.Ordinal)) continue;
            kept[path] = path == "world/environment.xml" && !format.EnvironmentAdditions ? OriginalFiles.Environment(bytes) : bytes;
        }
        return kept;
    }

    /// <summary>
    /// The manifest of a package's bytes, or null when it has none.
    /// </summary>
    public static XElement? Manifest(byte[] package)
    {
        using var zip = new System.IO.Compression.ZipArchive(new MemoryStream(package), System.IO.Compression.ZipArchiveMode.Read);
        if (zip.GetEntry("map.xml") is not { } e) return null;
        using var s = e.Open();
        return XDocument.Load(s).Root;
    }

    /// <summary>
    /// Whether a format without mods' entries (<see cref="MapFormat.ModEntries"/>, the Original format) holds a registry entry: one the converted installation defines (the base game's property
    /// scripts run by a built-in mod), not one a mod brings. Such an entry has the original's id
    /// (<see cref="RegistryEntry.OriginalId"/>) and an owner that is the engine or a built-in mod of the match set (one that
    /// does not extend the original's simulation, <see cref="SimulationCatalog.ExtendedBy"/>). Without a catalog every entry
    /// with an original id counts. A mod that changes a base entry's values keeps it the base game's: the map stores the id,
    /// which the original resolves to its own record.
    /// </summary>
    public static bool InOriginal(RegistryEntry entry, SimulationCatalog? catalog)
    {
        if (entry.OriginalId is null) return false;
        if (catalog is null) return true;
        if (entry.Owner == SimulationCatalog.EngineOwner) return true;
        if (catalog.ExtendedBy.Contains(entry.Owner)) return false;
        return catalog.MatchSet.Count == 0 || catalog.MatchSet.Any(m => m.Id == entry.Owner);
    }
}
