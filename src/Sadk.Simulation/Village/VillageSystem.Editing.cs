using Core.Game.Map;
using Core.Game.Net;
using Sadk.Engine.Content;
using Sadk.Engine.Registry;
using Sadk.Engine.Simulation;

namespace Core.Game.Village;

/// <remarks>
/// The buildings of the map editor's world (docs/remake/map-editor.md §5, §6): real buildings, placed by the game's own
/// <see cref="PlaceBuilding"/> in the original's batch editing, with their cells, their flag, the levelled ground and their
/// player's land; remake additions.
/// </remarks>
public sealed partial class VillageSystem
{
    /// <summary>
    /// How <see cref="PlaceBuilding"/> places now.
    /// </summary>
    enum Placing
    {
        /// <summary>As a match does.</summary>
        Play,

        /// <summary>A building of the map at a new game's start: as batch editing does, complete and staffed.</summary>
        MapStart,

        /// <summary>In the map editor's world: complete, with its land, and nobody in it.</summary>
        SetUp,
    }

    Placing placing;

    /// <summary>
    /// The map's buildings placed in the map editor's world when it is made, on the ground as the map has it.
    /// </summary>
    internal void PlaceMapBuildingsForEditing()
    {
        var players = World.System<PlayerTable>();
        foreach (var (b, type) in mapBuildings)
            World.Ids.ForSetUp(() => PlaceOfMap(players[b.Slot], type, b.Cell, Placing.SetUp));
    }

    /// <summary>
    /// A building placed in the map editor's world (<see cref="PlaceBuilding"/> in batch editing), the ground levelled for it as a
    /// match levels it. Its id and its flag's are of the range the map does not count (<see cref="UniqueIds.ForSetUp"/>).
    /// </summary>
    internal Building PlaceForEditing(int slot, RegistryEntry type, MapPos cell)
    {
        placing = Placing.SetUp;
        try { return World.Ids.ForSetUp(() => PlaceBuilding(World.System<PlayerTable>()[slot], type, cell)); }
        finally { placing = Placing.Play; }
    }

    /// <summary>
    /// The set-up's part of <see cref="PlaceBatchEdited"/>: the land (<c>TerritoryUpdater::Activate</c> S 00565350 without the
    /// owner's sight and the contacts between players, which belong to a match) and the finished construction. The worker, the
    /// soldier and the first stock of the original's batch editing come when a match places the building
    /// (<see cref="PlaceMapBuildings"/>): the section holds none of them.
    /// </summary>
    void PlaceSetUp(Building b, MapSystem map)
    {
        if (b.Definition.Military.TerritoryRange > 0) map.AddTerritorySource(b.Cell, b.TerritoryRange, b.Owner, false);
        b.TerritoryActive = true;
        CompleteConstruction(b);
    }

    /// <summary>
    /// Takes a building off the map editor's world, as the original's removal in batch editing leaves it (S 00559db0 with
    /// <c>destroyed</c> set: nothing spilled, no remains, the settlers deleted, of which there are none here): its flag, its cells,
    /// its land. The object keeps its state for <see cref="ReattachBuilding"/>.
    /// </summary>
    internal void DetachBuilding(Building b)
    {
        var map = World.System<MapSystem>();
        byId.Remove(b.Id);
        buildings.Remove(b);
        UnindexBuilding(b);
        World.Emit(Removal(b, RemoveReason.Detached));
        if (EntranceFlagOf(b) is { } flag && World.TryGetSystem<StreetNetSystem>(out var net)) net.DetachFlag(flag);
        if (map.ObjectAt(b.Cell, CellLayer.Building) == b.Id) map.ClearObject(b.Cell, CellLayer.Building);
        SetBlocking(b.Cell, b.Definition.Size, map, false);
        // the pattern under the anchor may be a blocked one by now
        if (IsPatternBlocked(map, b.Cell)) map.SetBits(b.Cell, GridBits.Blocked);
        if (b.TerritoryRange > 0) map.RemoveTerritorySource(b.Cell, b.TerritoryRange);
        World.MapBatch.InvalidateConstructionAround(b.Cell, map.Width, map.Height);
    }

    /// <summary>
    /// Puts a building back that <see cref="DetachBuilding"/> took off: the same object, id, flag and place in the order.
    /// </summary>
    internal void ReattachBuilding(Building b, Flag? flag, int index)
    {
        var map = World.System<MapSystem>();
        SetBlocking(b.Cell, b.Definition.Size, map, true);
        if (b.TerritoryRange > 0) map.AddTerritorySource(b.Cell, b.TerritoryRange, b.Owner, false);
        map.SetObject(b.Cell, CellLayer.Building, b.Id);
        byId[b.Id] = b;
        buildings.Insert(Math.Clamp(index, 0, buildings.Count), b);
        foreach (var list in new[] { depotBuildings, territoryBuildings, catapultBuildings, casernBuildings, sacrificeBuildings }) list.Clear();
        foreach (var each in buildings) IndexBuilding(each);
        World.Emit(b.Added(AddReason.Reattached));
        if (flag is not null && World.TryGetSystem<StreetNetSystem>(out var net)) net.ReattachFlag(flag);
        World.MapBatch.InvalidateConstructionAround(b.Cell, map.Width, map.Height);
    }

    /// <summary>
    /// The flag of a building, for <see cref="ReattachBuilding"/>.
    /// </summary>
    internal Flag? FlagForEditing(Building b) => EntranceFlagOf(b);

    /// <summary>
    /// Announces a player's buildings and their flags anew, for a look that changed with the player's colour.
    /// </summary>
    internal void AnnounceAgain(int slot)
    {
        World.TryGetSystem<StreetNetSystem>(out var net);
        foreach (var b in buildings)
        {
            if (b.Owner != slot) continue;
            World.Emit(Removal(b, RemoveReason.Reannounced));
            World.Emit(b.Added(AddReason.Reannounced));
            if (EntranceFlagOf(b) is { } flag) net?.AnnounceAgain(flag);
        }
    }

    static BuildingRemoved Removal(Building b, RemoveReason reason) =>
        new(b.Id, b.Type, b.Owner, b.Cell, b.FinePos, reason, LeavesRemains: false, Destroyed: false, b.Tribe);

    /// <summary>
    /// The map part's grid bits without the buildings (<see cref="Editing.EditorWorlds.ExportMap"/>): each anchor blocked only when
    /// its pattern blocks it. The cells' own bit (0x100) is one of <see cref="MapSystem.PlayedBits"/>.
    /// </summary>
    internal void ClearMarks(uint[] gridStates, MapSystem map)
    {
        foreach (var b in buildings)
            if (map.InMap(b.Cell) && !IsPatternBlocked(map, b.Cell)) gridStates[b.Cell.Y * map.Width + b.Cell.X] &= ~GridBits.Blocked;
    }

    bool IsPatternBlocked(MapSystem map, MapPos c) =>
        World.Registry is { } r && r.TryGetById(BaseKinds.Pattern, map.PatternAt(c), out var e) && e.Definition is PatternDef { Blocked: true };
}
