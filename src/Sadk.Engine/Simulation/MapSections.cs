using System.Xml.Linq;
using Sadk.Formats.Map;

namespace Sadk.Engine.Simulation;

/// <summary>
/// A kind of map section a system owns (<see cref="IMapSectionSource"/>): its id and the highest version of its form the system
/// reads, which is the one it writes.
/// </summary>
[ModApi(Since = "0.3")]
public sealed record MapSectionType(string Id, int Version = 1);

/// <summary>
/// A system that keeps something in a map of the remake's format (docs/remake/map-editor.md §6): a mod's layer, objects the
/// original's map file has no place for. The map editor's save asks it for its sections; a world built from the map (a match, the
/// editor, a replay) reads them in the build phase that suits it, with <see cref="WorldBuild.Section"/>:
/// <code><![CDATA[
/// [SimSystem("mymod.beacons")]
/// public sealed class BeaconSystem : SimSystem, IMapSectionSource
/// {
///     static readonly MapSectionType Beacons = new("mymod.beacons");
///     readonly List<MapPos> cells = new();
///
///     public IReadOnlyList<MapSectionType> SectionTypes => [Beacons];
///
///     public override void Build(WorldBuildPhase phase, WorldBuild build)
///     {
///         if (phase != WorldBuildPhase.LoadMap || build.Section(Beacons.Id) is not { } s) return;
///         foreach (var e in s.Root.Elements("Beacon")) cells.Add(new MapPos((int)e.Attribute("x")!, (int)e.Attribute("y")!));
///     }
///
///     public IEnumerable<XElement> ExportSection(MapSectionType type) =>
///         cells.Select(c => new XElement("Beacon", new XAttribute("x", c.X), new XAttribute("y", c.Y)));
/// }
/// ]]></code>
/// A map whose section no system of the mod set owns, or whose form is newer than its owner reads, keeps it unread and unchanged
/// (<see cref="World.KeptSections"/>). A running match never writes sections: its state goes into its save
/// (<see cref="ISaveSection"/>).
/// </summary>
[ModApi(Since = "0.3")]
public interface IMapSectionSource
{
    /// <summary>
    /// The sections this system owns; no two systems of a mod set may name the same id.
    /// </summary>
    IReadOnlyList<MapSectionType> SectionTypes { get; }

    /// <summary>
    /// The content of one of its sections as the world stands, in an order that depends on that state alone; nothing: the map has
    /// no such section.
    /// </summary>
    IEnumerable<XElement> ExportSection(MapSectionType type);

    /// <summary>
    /// The content of one of its sections for the map resized (map-editor.md §3.5): every cell and vertex it names taken to its
    /// place on the new map (<see cref="IMapMove"/>), what falls outside left out. As it is at first, for a section that names
    /// no place.
    /// </summary>
    IEnumerable<XElement> MoveSection(MapSection section, IMapMove move) => section.Root.Elements();
}

/// <summary>
/// Where the places of a map go when it gets another size (<see cref="IMapSectionSource.MoveSection"/>).
/// </summary>
[ModApi(Since = "0.3")]
public interface IMapMove
{
    /// <summary>
    /// The new map's size in cells.
    /// </summary>
    int Width { get; }

    /// <summary>
    /// The new map's size in cells.
    /// </summary>
    int Height { get; }

    /// <summary>
    /// The cell on the new map, or null outside it.
    /// </summary>
    MapPos? Cell(MapPos cell);

    /// <summary>
    /// The vertex on the new map, or null outside it.
    /// </summary>
    FinePos? Vertex(FinePos vertex);

    /// <summary>
    /// The cell of the old map whose value a cell of the new map takes (a grid moved with the map: a declared grid layer,
    /// <see cref="GridLayerStore"/>), or null for land the old map did not have. None by default: such a grid then takes each old
    /// value to where its cell goes (<see cref="Cell"/>).
    /// </summary>
    [ModApi(Since = "0.4")]
    MapPos? SourceCell(MapPos cell) => null;

    /// <summary>
    /// The vertex of the old map whose value a vertex of the new map takes, as <see cref="SourceCell"/>; none by default.
    /// </summary>
    [ModApi(Since = "0.4")]
    FinePos? SourceVertex(FinePos vertex) => null;
}

public sealed partial class World
{
    readonly Dictionary<string, (IMapSectionSource Source, MapSectionType Type, string Owner)> sectionOwners = new(StringComparer.Ordinal);
    readonly List<MapSection> keptSections = new();

    /// <summary>
    /// The sections of the map that this mod set does not read (<see cref="IMapSectionSource"/>): nobody owns them, or their form
    /// is newer than their owner's. What they hold is not in the world; the map's export keeps them unchanged.
    /// </summary>
    [ModApi(Since = "0.3")]
    public IReadOnlyList<MapSection> KeptSections => keptSections;

    /// <summary>
    /// The mod whose system owns a section (<see cref="IMapSectionSource"/>), or null when no loaded mod does: of a section among
    /// <see cref="KeptSections"/>, whether it is newer than its mod reads or its mod is missing.
    /// </summary>
    public string? SectionOwner(string id) => sectionOwners.TryGetValue(id, out var o) ? o.Owner : null;

    /// <summary>
    /// Keeps a section nobody reads in the map, in place of the one of its id, or (null) takes that one out: the map editor's change
    /// of a map to the Original format, and its undo. False, and nothing changed, for a section this mod set does read.
    /// </summary>
    public bool KeepSection(string id, MapSection? section)
    {
        CheckThread();
        if (section is not null && (section.Id != id || Reads(section))) return false;
        // in the order of the map's sections, their ids'
        int at = keptSections.FindIndex(s => string.CompareOrdinal(s.Id, id) >= 0);
        if (at < 0) at = keptSections.Count;
        else if (keptSections[at].Id == id) keptSections.RemoveAt(at);
        if (section is not null) keptSections.Insert(at, section);
        return true;
    }

    // who owns which section, and which of the map's nobody reads
    void FindSectionOwners(S2mMap map)
    {
        for (int i = 0; i < systems.Length; i++)
        {
            if (systems[i] is not IMapSectionSource source) continue;
            foreach (var type in source.SectionTypes)
                if (!sectionOwners.TryAdd(type.Id, (source, type, systemTypes[i].Owner)))
                    throw new InvalidOperationException($"two systems own the map section {type.Id}: {OwnerName(sectionOwners[type.Id].Source)} and {systems[i].Id}");
        }
        // the declared grid layers' sections, one per layer (GridLayerStore.MapSectionOf)
        foreach (var (source, type, owner) in GridLayers.MapSectionSources())
            if (!sectionOwners.TryAdd(type.Id, (source, type, owner)))
                throw new InvalidOperationException($"the map section {type.Id} of a declared grid layer is owned by {OwnerName(sectionOwners[type.Id].Source)} too");
        foreach (var s in map.Sections)
        {
            if (Reads(s)) continue;
            keptSections.Add(s);
            AddBuildWarning(sectionOwners.TryGetValue(s.Id, out var o)
                ? $"the map's section {s} is newer than this version of {o.Owner} reads (v{o.Type.Version}): its content is left out"
                : $"the map's section {s} belongs to {(s.Owner.Length > 0 ? s.Owner : "a mod")}, which is not loaded: its content is left out");
        }
    }

    bool Reads(MapSection s) => sectionOwners.TryGetValue(s.Id, out var o) && s.Version <= o.Type.Version;

    static string OwnerName(IMapSectionSource source) => source is SimSystem s ? s.Id : "a declared grid layer";

    /// <summary>
    /// The section of the map the world is built from that a system asks for (<see cref="WorldBuild.Section"/>).
    /// </summary>
    internal MapSection? ReadableSection(S2mMap map, string id) => map.Sections.Find(id) is { } s && Reads(s) ? s : null;

    /// <summary>
    /// Writes the world's sections into a map record (the map editor's save): each owner's as the world stands, and the kept ones
    /// (<see cref="KeptSections"/>) unchanged, which win over an owner that cannot read them.
    /// </summary>
    public void ExportSections(S2mMap into)
    {
        CheckThread();
        into.Sections.Clear();
        foreach (var (id, (source, type, owner)) in sectionOwners)
            if (source.ExportSection(type).ToList() is { Count: > 0 } content) into.Sections.Put(MapSection.Make(id, owner, type.Version, content));
        into.Sections.PutAll(keptSections);
    }

    /// <summary>
    /// A map's sections for the map of another size: each owner moves its own (<see cref="IMapSectionSource.MoveSection"/>), one
    /// nobody reads stays as it is, its places unmoved.
    /// </summary>
    public IReadOnlyList<MapSection> MoveSections(IEnumerable<MapSection> sections, IMapMove move)
    {
        var moved = new List<MapSection>();
        foreach (var s in sections)
            if (!Reads(s)) moved.Add(s);
            else if (sectionOwners[s.Id] is var o && o.Source.MoveSection(s, move).ToList() is { Count: > 0 } content)
                moved.Add(MapSection.Make(s.Id, o.Owner, s.Version, content));
        return moved;
    }
}
