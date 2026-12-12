using System.Xml.Linq;
using Sadk.Engine;
using Sadk.Engine.Registry;
using Sadk.Engine.Simulation;

namespace Core.MapEditor;

/// <summary>
/// The map formats in the package and in the registry (docs/remake/map-editor.md §6.4): which format a package's map has, and
/// which registry entries the Original format can hold.
/// <para>
/// <b>In the package</b>: <c>map.xml</c> records the format the editor saved the map in as <c>mapFormat="remake|original"</c>,
/// so a map keeps its format across save and open. A package without the attribute is a converted map of the installation
/// (<c>originalClients="true"</c>, the converter's <c>MapJob</c>), which opens in the Original format, or a package of another
/// writer, which opens in the Remake format. An Original-format package also says <c>originalClients="true"</c>: its map is one
/// the original game loads.
/// </para>
/// </summary>
[ModApi(Since = "0.3")]
public static class MapFormats
{
    /// <summary>
    /// The manifest attribute that records the format.
    /// </summary>
    public const string Attribute = "mapFormat";

    /// <summary>
    /// The attribute's value of a format.
    /// </summary>
    public static string Name(MapFormat format) => format == MapFormat.Original ? "original" : "remake";

    /// <summary>
    /// The format of a package's map from its manifest (null: a new map, the Remake format).
    /// </summary>
    public static MapFormat Of(XElement? manifest)
    {
        if (manifest is null) return MapFormat.Remake;
        if ((string?)manifest.Attribute(Attribute) is { } named)
            return string.Equals(named, "original", StringComparison.OrdinalIgnoreCase) ? MapFormat.Original : MapFormat.Remake;
        return string.Equals((string?)manifest.Attribute("originalClients"), "true", StringComparison.OrdinalIgnoreCase)
            ? MapFormat.Original : MapFormat.Remake;
    }

    /// <summary>
    /// The format of a package's map from its bytes: the manifest's (<see cref="Of(XElement?)"/>), but a map with mods of its own,
    /// required mods or C# scripts is a Remake map whatever the manifest says, since the Original format has no place for them and a save
    /// in it would lose them (docs/remake/map-editor.md §6.4).
    /// </summary>
    public static MapFormat OfPackage(byte[] package) =>
        Sadk.Engine.Mods.MapBrings.OfPackage("", package).Any ? MapFormat.Remake : Of(Manifest(package));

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
    /// Whether the Original format holds a registry entry: one the converted installation defines (the base game's property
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
