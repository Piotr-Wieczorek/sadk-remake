using Sadk.Engine.Content;
using Sadk.Engine.Simulation;

namespace Core.Game;

// The village's buildings (NVillage::System, 0xc0 bytes, village-buildings.md §2.2): the vector in insertion order (the update
// and save order), the id map and the category lists, with the lookups the map and the predicates ask of it.
public sealed partial class VillageSystem : IEntityProvider
{
    readonly List<Building> buildings = new();
    readonly SortedDictionary<EntityId, Building> byId = new();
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
    /// +0x3c: the buildings whose type has <c>territoryBuilding</c>.
    /// </summary>
    public IReadOnlyList<Building> TerritoryBuildings => territoryBuildings;

    /// <summary>
    /// +0x74: the buildings whose type has <c>casern</c>.
    /// </summary>
    public IReadOnlyList<Building> CasernBuildings => casernBuildings;

    /// <summary>
    /// +0xbc: set by <c>Init</c> S 00557610 at the set-up; never read otherwise (village-buildings.md §2.2).
    /// </summary>
    public bool Initialized { get; private set; }

    public override void Start(MatchSetup setup) => Initialized = true;

    /// <summary>
    /// +0x14: the building with an id, or null.
    /// </summary>
    public Building? ById(EntityId id) => byId.GetValueOrDefault(id);

    /// <summary>
    /// The building anchored on a cell (object layer 1; <c>FindBuildingAtOrNearest(cell, 0)</c> S 00558890), or null.
    /// </summary>
    public Building? BuildingAt(MapPos cell)
    {
        var map = World.System<MapSystem>();
        return map.InMap(cell) ? ById(map.ObjectAt(cell, CellLayer.Building)) : null;
    }

    /// <summary>
    /// <c>NVillage::System::IndexBuilding</c> S 00559940: the building into every category list its type selects.
    /// </summary>
    void IndexBuilding(Building b)
    {
        var d = b.Definition;
        if (d.Depot) depotBuildings.Add(b);
        if (d.Military.TerritoryBuilding) territoryBuildings.Add(b);
        if (d.Military.Catapult) catapultBuildings.Add(b);
        if (d.Military.Casern) casernBuildings.Add(b);
        if (d.Production.WorkingMode == BuildingWorkingMode.Sacrifice) sacrificeBuildings.Add(b);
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
    /// is marked; the village's update removes it (not built yet).
    /// </summary>
    internal void MarkBuildingsOutsideTerritoryNear(MapPos pos, int radius)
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
    /// The buildings in vector order in the remake's canonical form (id, type, owner, anchor, the construction's fractions,
    /// pause and site stock, the depot's stocks and request count, the territory latch, the soldier kind, the outside mark);
    /// the original's <c>StoreForChecksum</c> order (village-buildings.md §7) is not followed yet.
    /// </summary>
    public override void WriteChecksum(ChecksumWriter w)
    {
        w.Int32(buildings.Count);
        foreach (var b in buildings)
        {
            w.Int64(b.Id.Value);
            w.Int32(b.TypeId);
            w.Int32(b.Owner);
            w.Int32(b.Cell.X);
            w.Int32(b.Cell.Y);
            w.Single(b.Construction.RemainingA);
            w.Single(b.Construction.RemainingB);
            w.Bool(b.Construction.Paused);
            b.Construction.Stock.WriteChecksum(w);
            b.InputStock.WriteChecksum(w);
            b.OutputStock.WriteChecksum(w);
            w.Int32(b.NeedGoods.Count);
            w.Bool(b.TerritoryActive);
            w.Int32(b.SoldierKind);
            w.Bool(b.MarkedOutsideTerritory);
            w.Int64(b.EntranceFlag.Value);
        }
    }

    public override void WriteState(ChecksumWriter w)
    {
        w.Bool(Initialized);
        WriteChecksum(w);
        foreach (var b in buildings)
        {
            w.Int32(b.VariantKey);
            w.Int32(b.Entrance.X);
            w.Int32(b.Entrance.Y);
            foreach (var g in b.NeedGoods) w.Int32(g.OriginalId ?? -1);
            w.Single(b.Productivity);
            w.Int32(b.Ticker.Elapsed);
        }
    }
}
