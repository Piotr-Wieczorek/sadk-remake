using System.Xml.Linq;
using Core.Game.Map;
using Sadk.Engine;
using Sadk.Engine.Content;
using Sadk.Engine.Registry;
using Sadk.Engine.Simulation;
using Sadk.Formats.Map;

namespace Core.Game.Village;

/// <summary>
/// A building of a map (<see cref="MapBuildings"/>): its type's key in the registry, the player slot it belongs to and its anchor.
/// </summary>
[ModApi(Since = "0.3")]
public readonly record struct MapBuilding(string Type, int Slot, MapPos Cell);

/// <summary>
/// The buildings that stand on a map of the remake's format from the start (docs/remake/map-editor.md §6), its section
/// <see cref="SectionId"/>:
/// <code><![CDATA[
/// <Building type="castle" slot="0" x="31" y="40"/>
/// ]]></code>
/// in the order they were placed, which is the order a new game places them in. The original's map file holds no buildings
/// (<c>GameFile_ResetWorldForMapExport</c> S 005aa150).
/// </summary>
[ModApi(Since = "0.3")]
public static class MapBuildings
{
    /// <summary>
    /// The map section's id.
    /// </summary>
    public const string SectionId = "core.game.buildings";

    internal static MapSectionType Type { get; } = new(SectionId);

    /// <summary>
    /// The buildings of a map as its file holds them, of types the registry has or not; none for a map without any, and for a
    /// section newer than this game reads.
    /// </summary>
    public static IReadOnlyList<MapBuilding> Of(S2mMap map) =>
        map.Sections.Find(SectionId) is { } section && section.Version <= Type.Version ? Read(section).ToList() : [];

    internal static IEnumerable<MapBuilding> Read(MapSection section) =>
        section.Root.Elements("Building").Select(e => new MapBuilding((string?)e.Attribute("type") ?? "", (int?)e.Attribute("slot") ?? -1, MapSections.CellOf(e)));

    internal static IEnumerable<XElement> Write(IEnumerable<MapBuilding> buildings) =>
        buildings.Select(b => new XElement("Building", new XAttribute("type", b.Type), new XAttribute("slot", b.Slot),
            new XAttribute("x", b.Cell.X), new XAttribute("y", b.Cell.Y)));
}

/// <summary>
/// What the map sections of core.game's objects share.
/// </summary>
static class MapSections
{
    internal static MapPos CellOf(XElement e) => new((int?)e.Attribute("x") ?? -1, (int?)e.Attribute("y") ?? -1);
}

/// <remarks>
/// The map's own buildings (<see cref="MapBuildings"/>), remake additions: read with the map, kept by the map editor's save, and
/// placed in a new game.
/// </remarks>
public sealed partial class VillageSystem : IMapSectionSource
{
    // the section as the map holds it: what the registry knows, in its order, and what it lacks
    readonly List<(MapBuilding Building, RegistryEntry Type)> mapBuildings = new();
    readonly List<MapBuilding> unknownMapBuildings = new();

    IReadOnlyList<MapSectionType> IMapSectionSource.SectionTypes => [MapBuildings.Type];

    /// <summary>
    /// The buildings of the map whose type the registry lacks (a mod's that is not loaded): not on the map, and kept in its section.
    /// </summary>
    [ModApi(Since = "0.3")]
    public IReadOnlyList<MapBuilding> UnknownMapBuildings => unknownMapBuildings;

    /// <summary>
    /// The map's buildings as the world stands (set-up mode) with the unknown ones after them; a world that is played never
    /// writes the section.
    /// </summary>
    IEnumerable<XElement> IMapSectionSource.ExportSection(MapSectionType type) => MapBuildings.Write(
        buildings.Where(b => b.Type is not null).Select(b => new MapBuilding(b.Type!.Key, b.Owner, b.Cell)).Concat(unknownMapBuildings));

    IEnumerable<XElement> IMapSectionSource.MoveSection(MapSection section, IMapMove move) => MapBuildings.Write(
        MapBuildings.Read(section).Where(b => move.Cell(b.Cell) is not null).Select(b => b with { Cell = move.Cell(b.Cell)!.Value }));

    void LoadMapBuildings(WorldBuild build)
    {
        if (build.Section(MapBuildings.SectionId) is not { } section) return;
        var map = build.World.System<MapSystem>();
        foreach (var b in MapBuildings.Read(section))
        {
            if (!PlayerTable.IsSlot(b.Slot) || !map.InMap(b.Cell)) build.Warn($"the map's building {b.Type} at {b.Cell} of player slot {b.Slot} has no place: it is left out");
            else if (build.Registry.TryGet(BaseKinds.Building, b.Type, out var type)) mapBuildings.Add((b, type));
            else
            {
                unknownMapBuildings.Add(b);
                build.Warn($"the map's building {b.Type} at {b.Cell} is of a type this mod set does not have: it is left out");
            }
        }
    }

    /// <summary>
    /// The anchor of the headquarters (<see cref="IsHeadquartersType"/>) a player slot has on the map (<see cref="MapBuildings"/>),
    /// the first one; null without one. A new game gives such a player no other.
    /// </summary>
    internal MapPos? MapHeadquarters(int slot)
    {
        foreach (var (b, type) in mapBuildings)
            if (b.Slot == slot && type.Definition is BuildingDef d && IsHeadquartersType(d)) return b.Cell;
        return null;
    }

    /// <summary>
    /// The ground's part of the placement check of a map's building, the same for the map editor
    /// (<see cref="Editing.MapEditing.CheckBuilding"/>) and a new game's map buildings (<see cref="PlaceMapBuildings"/>): the
    /// anchor, every cell of the footprint and the entrance's flag cell in the map, and the ground taking a building of the
    /// type wherever the player's land reaches (<see cref="GameQuery.AllOwnedBy"/>, the border allowed for a building that
    /// brings its own land). The land and tribe rules are the editor's: at a new game's start a building may be placed before
    /// its player's land reaches it.
    /// </summary>
    internal Editing.BuildingCheck CheckGround(BuildingDef d, int slot, MapPos cell)
    {
        var map = World.System<MapSystem>();
        if (!map.InMap(cell) || !map.InMap(HexGrid.Step(cell, 1))) return Editing.BuildingCheck.OutsideMap;
        foreach (var c in map.PlacementClasses.Footprint(cell, d.Size))
            if (!map.InMap(c)) return Editing.BuildingCheck.OutsideMap;
        return GameQuery.AllOwnedBy(map, slot).CanPlaceBuildingTypeAt(d, cell, slot, allowBorder: d.Military.TerritoryBuilding)
            ? Editing.BuildingCheck.Ok : Editing.BuildingCheck.NoRoom;
    }

    /// <summary>
    /// A new game's buildings of the map, after the players and their start buildings: in the section's order, each through
    /// <see cref="PlaceBuilding"/> as batch editing places and staffs it (<see cref="PlaceBatchEdited"/>), on the ground as the map
    /// has it. One of a slot nobody plays is left out, and so is one on another building's cells. The order and the ids come from
    /// the map and the setup alone.
    /// </summary>
    void PlaceMapBuildings()
    {
        if (mapBuildings.Count == 0) return;
        var players = World.System<PlayerTable>();
        foreach (var (b, type) in mapBuildings)
            if (players.IsActive(b.Slot)) PlaceOfMap(players[b.Slot], type, b.Cell, Placing.MapStart);
        // a building placed before its player's land reached it is judged by the land as it is now
        foreach (var b in buildings) b.MarkedOutsideTerritory = false;
        MarkBuildingsOutsideTerritoryNear(new MapPos(0, 0), int.MaxValue);
        foreach (var p in players.ActivePlayers) RecountStocks(p);
    }

    // a building of the map's section on the ground as it is; null when another stands on its cells or the ground does not
    // take it (CheckGround: a map edited elsewhere, or ground changed under it)
    Building? PlaceOfMap(Player owner, RegistryEntry type, MapPos cell, Placing how)
    {
        var map = World.System<MapSystem>();
        var d = (BuildingDef)type.Definition;
        foreach (var c in map.PlacementClasses.Footprint(cell, d.Size))
            if (map.InMap(c) && map.HasBits(c, GridBits.Building))
            {
                Warn($"the map's building {type.Key} at {cell} stands on another one's cells: it is left out");
                return null;
            }
        if (CheckGround(d, owner.Index, cell) is var check and not Editing.BuildingCheck.Ok)
        {
            Warn($"the map's building {type.Key} at {cell} of player slot {owner.Index} does not fit the ground ({check}): it is left out");
            return null;
        }
        (placing, map.KeepsGround) = (how, true);
        try { return PlaceBuilding(owner, type, cell); }
        finally { (placing, map.KeepsGround) = (Placing.Play, false); }
    }
}
