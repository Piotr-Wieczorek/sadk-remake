using System.Xml.Linq;
using Core.Game.Map;
using Core.Game.Village;
using Sadk.Engine;
using Sadk.Engine.Simulation;
using Sadk.Formats.Map;

namespace Core.Game.Navy;

/// <summary>
/// A ship of a map (<see cref="MapShips"/>): the player slot it belongs to and its cell.
/// </summary>
[ModApi(Since = "0.3")]
public readonly record struct MapShip(int Slot, MapPos Cell);

/// <summary>
/// The ships that lie on a map of the remake's format from the start (docs/remake/map-editor.md §6), its section
/// <see cref="SectionId"/>:
/// <code><![CDATA[
/// <Ship slot="0" x="31" y="40"/>
/// ]]></code>
/// in the order they were placed, which gives each player's ships their names. The original's map file holds no ships
/// (<c>GameFile_ResetWorldForMapExport</c> S 005aa150); a map of its own gets them from its script (<c>logic.na_createShip</c>).
/// </summary>
[ModApi(Since = "0.3")]
public static class MapShips
{
    /// <summary>
    /// The map section's id.
    /// </summary>
    public const string SectionId = "core.game.ships";

    internal static MapSectionType Type { get; } = new(SectionId);

    /// <summary>
    /// The ships of a map as its file holds them; none for a map without any, and for a section newer than this game reads.
    /// </summary>
    public static IReadOnlyList<MapShip> Of(S2mMap map) =>
        map.Sections.Find(SectionId) is { } section && section.Version <= Type.Version ? Read(section).ToList() : [];

    internal static IEnumerable<MapShip> Read(MapSection section) =>
        section.Root.Elements("Ship").Select(e => new MapShip((int?)e.Attribute("slot") ?? -1, MapSections.CellOf(e)));

    internal static IEnumerable<XElement> Write(IEnumerable<MapShip> ships) =>
        ships.Select(s => new XElement("Ship", new XAttribute("slot", s.Slot), new XAttribute("x", s.Cell.X), new XAttribute("y", s.Cell.Y)));
}

/// <remarks>
/// The map's own ships (<see cref="MapShips"/>), remake additions: read with the map, kept by the map editor's save, and placed in
/// a new game.
/// </remarks>
public sealed partial class NavySystem : IMapSectionSource
{
    readonly List<MapShip> mapShips = new();

    IReadOnlyList<MapSectionType> IMapSectionSource.SectionTypes => [MapShips.Type];

    IEnumerable<XElement> IMapSectionSource.ExportSection(MapSectionType type) =>
        MapShips.Write(ships.Select(s => new MapShip(s.Owner, s.Movement.Cell)));

    IEnumerable<XElement> IMapSectionSource.MoveSection(MapSection section, IMapMove move) => MapShips.Write(
        MapShips.Read(section).Where(s => move.Cell(s.Cell) is not null).Select(s => s with { Cell = move.Cell(s.Cell)!.Value }));

    void LoadMapShips(WorldBuild build)
    {
        if (build.Section(MapShips.SectionId) is not { } section) return;
        foreach (var s in MapShips.Read(section))
        {
            if (PlayerTable.IsSlot(s.Slot) && Map.InMap(s.Cell)) mapShips.Add(s);
            else build.Warn($"the map's ship at {s.Cell} of player slot {s.Slot} has no place: it is left out");
        }
    }

    /// <summary>
    /// A new game's ships of the map, after its buildings, whose land makes an anchorage of the cell (S 005b9580): in the section's
    /// order, each finished, as <c>logic.na_createShip</c> makes one (<see cref="CreateShip"/> S 005b42f0). One of a slot nobody
    /// plays is left out, and so is one that does not lie on water or lies on another's cell.
    /// [decision: closed — a step of the new game's world build]
    /// </summary>
    void PlaceMapShips(WorldBuild build)
    {
        foreach (var s in mapShips)
        {
            if (!Players.IsActive(s.Slot)) continue;
            if (CanLieAt(s.Cell)) CreateShip(s.Slot, s.Cell);
            else build.Warn($"the map's ship at {s.Cell} of player slot {s.Slot} does not lie on free water: it is left out");
        }
    }

    /// <summary>
    /// Whether a ship may be put on a cell: water without a logic object (<see cref="CoastQueries.IsFreeWaterCell"/> S 0052e360)
    /// and without a ship. [original-bug] S 00604dd0 mode 18: the original's editor asks only for the ship and puts one on land.
    /// </summary>
    public bool CanLieAt(MapPos cell) => Coast.IsFreeWaterCell(cell) && FindShipAtPosition(cell) is null;
}
