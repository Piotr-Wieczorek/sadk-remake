using Core.Game.Entities;
using Core.Game.Map;
using Core.Game.Military;
using Core.Game.Military.Barracks;
using Core.Game.Village.Orders;
using Sadk.Engine;
using Sadk.Engine.Content;
using Sadk.Engine.Registry;
using Sadk.Engine.Simulation;

namespace Core.Game.Village;

/// <remarks>
/// <para>
/// The village's buildings (NVillage::System, 0xc0 bytes, village-buildings.md §2.2): the vector in insertion order (the update
/// and save order), the id map and the category lists, with the lookups the map and the predicates ask of it.
/// </para>
/// </remarks>
public sealed partial class VillageSystem : IEntityProvider
{
    readonly List<Building> buildings = new();
    readonly IdMap<Building> byId = new();
    readonly List<Building> depotBuildings = new(), territoryBuildings = new(), catapultBuildings = new(), casernBuildings = new(),
        sacrificeBuildings = new();

    /// <summary>
    /// +0x04: every building in insertion order.
    /// </summary>
    public IReadOnlyList<Building> Buildings => buildings;

    /// <summary>
    /// +0x20: the buildings whose type has <c>depot</c>, in insertion order.
    /// </summary>
    public IReadOnlyList<Building> DepotBuildings => depotBuildings;

    /// <summary>
    /// <c>NVillage::System::FindCompletedBuildingOfPlayerInList20</c> S 00558730: the first building of
    /// <see cref="DepotBuildings"/> owned by the player whose two remaining construction values are both ≤ 0
    /// (<see cref="Building.Finished"/>), in the list's order; null when there is none.
    /// </summary>
    public Building? FirstFinishedDepot(int player)
    {
        foreach (var b in depotBuildings)
            if (b.Owner == player && b.Finished) return b;
        return null;
    }

    /// <summary>
    /// +0x3c: the buildings whose type has <c>territoryBuilding</c>.
    /// </summary>
    public IReadOnlyList<Building> TerritoryBuildings => territoryBuildings;

    /// <summary>
    /// +0x58: the buildings whose type has <c>catapult</c>.
    /// </summary>
    public IReadOnlyList<Building> CatapultBuildings => catapultBuildings;

    /// <summary>
    /// +0x74: the buildings whose type has <c>casern</c>.
    /// </summary>
    public IReadOnlyList<Building> CasernBuildings => casernBuildings;

    /// <summary>
    /// +0xbc: set by <c>Init</c> S 00557610 at the set-up; never read otherwise (village-buildings.md §2.2).
    /// </summary>
    public bool Initialized { get; private set; }

    public override void Start(MatchSetup setup)
    {
        ResolveServices();
        CreateServices();
        ResolveWorkBehaviours();
        ResolveComponentTypes();
        Initialized = true;
    }

    /// <summary>
    /// +0x14: the building with an id, or null.
    /// </summary>
    [ModApi]
    public Building? ById(EntityId id) => byId.GetValueOrDefault(id);

    /// <summary>
    /// The cell of a building's entrance flag; <see cref="MapPos.None"/> without one.
    /// </summary>
    public MapPos EntranceFlagCell(Building b) => EntranceFlagOf(b)?.Cell ?? MapPos.None;

    /// <summary>
    /// The building anchored on a cell (object layer 1; <c>FindBuildingAtOrNearest(cell, 0)</c> S 00558890), or null.
    /// </summary>
    public Building? BuildingAt(MapPos cell)
    {
        var map = World.System<MapSystem>();
        return map.InMap(cell) ? ById(map.ObjectAt(cell, EntityKind.Building)) : null;
    }

    /// <summary>
    /// <c>NVillage::System::IndexBuilding</c> S 00559940: the building into every category list its type selects.
    /// [decision: closed — the category lists are a cache of the buildings' types, kept by PlaceBuilding, ChangeType and RemoveBuilding]
    /// </summary>
    void IndexBuilding(Building b)
    {
        var d = b.Definition;
        if (d.Depot) depotBuildings.Add(b);
        if (d.Military.TerritoryBuilding) territoryBuildings.Add(b);
        if (d.Military.Catapult) catapultBuildings.Add(b);
        if (d.Military.Casern) casernBuildings.Add(b);
        if (WorkOf(d).IsSacrifice) sacrificeBuildings.Add(b);
    }

    /// <summary>
    /// <c>Territory_CollectSources(pos, radius)</c> S 0067a030 (read 2026-10-16) with <c>CollectBuildingsInRadius</c> S 00559820:
    /// the buildings within <c>radius · 3</c> of <c>pos</c>, in vector order, except one anchored on <c>pos</c>, whose territory
    /// range (<see cref="Building.TerritoryRange"/>) is above 0 and whose territory updater is active.
    /// </summary>
    public void CollectTerritorySources(MapPos pos, int radius, List<TerritorySource> into)
    {
        long reach = (long)radius * 3;
        foreach (var b in buildings)
        {
            if (HexGrid.Distance(b.Cell, pos) > reach || b.Cell == pos) continue;
            int range = b.TerritoryRange;
            if (range > 0 && b.TerritoryActive) into.Add(new TerritorySource(b.Cell, b.Owner, range));
        }
    }

    /// <summary>
    /// <c>NVillage::System::MarkBuildingsOutsideTerritoryNear(pos, radius)</c> S 00558170 (read 2026-10-16): every building of the
    /// vector nearer than <c>radius</c> with a footprint cell that is not a territory cell of its owner
    /// (<c>Building::IsFootprintOutsideTerritory</c> S 0055c0b0: <c>IsPlayerTerritoryCell</c> without water or border allowance)
    /// is marked; the village's update removes it (<see cref="Update()"/>).
    /// </summary>
    public void MarkBuildingsOutsideTerritoryNear(MapPos pos, int radius)
    {
        var q = World.System<MapSystem>().Query;
        foreach (var b in buildings)
        {
            if (HexGrid.Distance(b.Cell, pos) >= radius) continue;
            foreach (var c in b.FootprintCells)
                if (!q.IsPlayerTerritoryCell(c, b.Owner, false, false))
                {
                    b.MarkedOutsideTerritory = true;
                    break;
                }
        }
    }

    public bool TryGetEntity(EntityId id, out object entity)
    {
        if (byId.TryGetValue(id, out var b))
        {
            entity = b;
            return true;
        }
        entity = null!;
        return false;
    }

    public void Query(EntityKind kind, GridRect cells, ICollection<EntityId> into)
    {
        if (kind != EntityKind.Building) return;
        foreach (var b in byId.Values)
            if (cells.Contains(b.Cell)) into.Add(b.Id);
    }

    /// <summary>
    /// A building's type replaced in place, as an upgrade's completion does it (<see cref="VillageUpgrades.ChangeType"/>:
    /// <c>Building::SetType</c> S 0055c110, then the hit points rescaled to the new type): the same id, stocks, workers and
    /// construction; <see cref="BuildingRemoved"/> then <see cref="BuildingAdded"/> with <see cref="AddReason.TypeChanged"/>
    /// in the same tick; the territory, the input requests and stock and the components follow the new type. A building
    /// without hit points (health 0, as the original's non-military types) takes the new type's health. A running upgrade is
    /// not looked at.
    /// </summary>
    [ModApi]
    public void ChangeType(Building b, RegistryEntry type) => Upgrades.ChangeType(b, type);
}
