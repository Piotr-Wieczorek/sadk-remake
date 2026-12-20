using System.Xml.Linq;
using Core.Game.Map;
using Core.Game.Village;
using Sadk.Engine;
using Sadk.Engine.Content;
using Sadk.Engine.Registry;
using Sadk.Engine.Simulation;
using Sadk.Formats.Map;

namespace Core.Game.Chests;

/// <summary>
/// A chest of a map (<see cref="MapChests"/>): the key of the good in it, how many, and its cell.
/// </summary>
[ModApi(Since = "0.3")]
public readonly record struct MapChest(string Good, int Amount, MapPos Cell);

/// <summary>
/// The chests that stand on a map of the remake's format from the start (docs/remake/map-editor.md §6), its section
/// <see cref="SectionId"/>:
/// <code><![CDATA[
/// <Chest good="board" amount="10" x="31" y="40"/>
/// ]]></code>
/// in the order they were placed. The original's map file holds no chests (<c>GameFile_ResetWorldForMapExport</c> S 005aa150); a
/// map of its own gets them from its script (<c>logic.map_createChest</c>).
/// </summary>
[ModApi(Since = "0.3")]
public static class MapChests
{
    /// <summary>
    /// The map section's id.
    /// </summary>
    public const string SectionId = "core.game.chests";

    internal static MapSectionType Type { get; } = new(SectionId);

    /// <summary>
    /// The chests of a map as its file holds them, with goods the registry has or not; none for a map without any, and for a
    /// section newer than this game reads.
    /// </summary>
    public static IReadOnlyList<MapChest> Of(S2mMap map) =>
        map.Sections.Find(SectionId) is { } section && section.Version <= Type.Version ? Read(section).ToList() : [];

    internal static IEnumerable<MapChest> Read(MapSection section) => section.Root.Elements("Chest")
        .Select(e => new MapChest((string?)e.Attribute("good") ?? "", (int?)e.Attribute("amount") ?? 0, MapSections.CellOf(e)));

    internal static IEnumerable<XElement> Write(IEnumerable<MapChest> chests) =>
        chests.Select(c => new XElement("Chest", new XAttribute("good", c.Good), new XAttribute("amount", c.Amount),
            new XAttribute("x", c.Cell.X), new XAttribute("y", c.Cell.Y)));
}

/// <remarks>
/// The map's own chests (<see cref="MapChests"/>), remake additions: read with the map, kept by the map editor's save, and placed
/// in a new game.
/// </remarks>
public sealed partial class ChestSystem : IMapSectionSource
{
    // the section as the map holds it: what the registry knows, in its order, and what it lacks
    readonly List<(MapChest Chest, RegistryEntry Good)> mapChests = new();
    readonly List<MapChest> unknownMapChests = new();

    IReadOnlyList<MapSectionType> IMapSectionSource.SectionTypes => [MapChests.Type];

    /// <summary>
    /// The chests of the map whose good the registry lacks (a mod's that is not loaded): not on the map, and kept in its section.
    /// </summary>
    [ModApi(Since = "0.3")]
    public IReadOnlyList<MapChest> UnknownMapChests => unknownMapChests;

    IEnumerable<XElement> IMapSectionSource.ExportSection(MapSectionType type)
    {
        var known = new List<MapChest>();
        foreach (var c in chests)
            if (World.Registry is { } r && r.TryGetById(BaseKinds.Good, c.GoodId, out var good)) known.Add(new MapChest(good.Key, c.GoodCount, c.Cell));
        return MapChests.Write(known.Concat(unknownMapChests));
    }

    IEnumerable<XElement> IMapSectionSource.MoveSection(MapSection section, IMapMove move) => MapChests.Write(
        MapChests.Read(section).Where(c => move.Cell(c.Cell) is not null).Select(c => c with { Cell = move.Cell(c.Cell)!.Value }));

    void LoadMapChests(WorldBuild build)
    {
        if (build.Section(MapChests.SectionId) is not { } section) return;
        var map = build.World.System<MapSystem>();
        foreach (var c in MapChests.Read(section))
        {
            if (!map.InMap(c.Cell)) build.Warn($"the map's chest of {c.Good} at {c.Cell} has no place: it is left out");
            else if (build.Registry.TryGet(BaseKinds.Good, c.Good, out var good)) mapChests.Add((c, good));
            else
            {
                unknownMapChests.Add(c);
                build.Warn($"the map's chest at {c.Cell} holds {c.Good}, a good this mod set does not have: it is left out");
            }
        }
    }

    /// <summary>
    /// A new game's chests of the map, after its buildings and before a network match distributes its own: in the section's order,
    /// each as <c>logic.map_createChest</c> makes one (S 005ad740: <see cref="AddChest(int, MapPos)"/> S 0052d560,
    /// <see cref="Chest.SetContentGood"/> S 005391e0). One under a building, or on another's cell, is left out.
    /// </summary>
    void PlaceMapChests(WorldBuild? build)
    {
        var map = World.System<MapSystem>();
        foreach (var (c, good) in mapChests)
        {
            if (FindAt(c.Cell) is not null || map.HasBits(c.Cell, GridBits.Building))
                build?.Warn($"the map's chest of {c.Good} at {c.Cell} stands on a building's or another chest's cell: it is left out");
            else AddChest(Chest.GoodsContent, c.Cell).SetContentGood(good.Id, c.Amount);
        }
    }
}
