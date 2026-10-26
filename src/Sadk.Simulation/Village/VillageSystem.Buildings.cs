using Core.Game.Map;
using Core.Game.Military;
using Core.Game.Military.Barracks;
using Core.Game.Village.Orders;
using Sadk.Engine.Content;
using Sadk.Engine.Simulation;

namespace Core.Game.Village;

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
    /// is marked; the village's update removes it (<see cref="Update()"/>).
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
    /// <c>NVillage::System</c>'s part of the lockstep checksum (village-buildings.md §7): the buildings in vector order, each
    /// its type id, owner and <c>Building::StoreForChecksum</c> S 0055c690 body in its order (the components that exist; the
    /// original's section tags are left out, the remake's checksum is its own form); then the remains in ascending id and the
    /// settler orders in vector order.
    /// <list type="number">
    /// <item><description>unique, position; ticker; depot (byte +8, input stock, output stock, requests, the returning packages
    /// <see cref="Building.ReturningPackages"/>, the settler references <see cref="Building.DepotSettlers"/>, as
    /// <c>Depot::StoreUntagged</c> S 0055ae70 writes them); workers (count,
    /// the valid slots); deposit and animal references; construction (remainingA, remainingB, builder, site stock, type,
    /// aborted); production (enabled, running);</description></item>
    /// <item><description>reserved +0x38, <c>variantKey</c>, the entrance flag; settler spawn (cooldown, regeneration timer);
    /// field connection; territory updater; order container (the order ids); <c>initialInputsRequested</c>;</description></item>
    /// <item><description>military (<see cref="WriteMilitary"/>, with the catapult); good flags; the two search counters; upgrade
    /// (<see cref="WriteUpgradeChecksum"/>); the ordering component's home settlers (<see cref="Building.HomeSettlers"/>,
    /// <c>BuildingOrderingComp</c> +4 through S 00563c00); hit points; the soldier training of a <c>casern</c> type
    /// (<see cref="SoldierTraining.WriteChecksum"/>); for working mode 9 the sacrifice component and the research reference
    /// (<see cref="Building.WriteSacrificeChecksum"/>); the outside mark.</description></item>
    /// </list>
    /// </summary>
    public override void WriteChecksum(ChecksumWriter w)
    {
        w.Int32(buildings.Count);
        foreach (var b in buildings)
        {
            w.Int32(b.TypeId);
            w.Int32(b.Owner);
            w.Int64(b.Id.Value);
            w.Int32(b.Cell.X);
            w.Int32(b.Cell.Y);
            b.Ticker.WriteChecksum(w);
            w.Bool(b.DepotFlag08);
            b.InputStock.WriteChecksum(w);
            b.OutputStock.WriteChecksum(w);
            w.Int32(b.Requests.Count);
            foreach (var r in b.Requests.All)
            {
                Logic.GoodOrder.WriteId(w, r.Good);
                w.Int64(r.Package.Value);
            }
            w.Int32(b.ReturningPackages.Count);
            foreach (var id in b.ReturningPackages) w.Int64(id.Value);
            // Depot::StoreUntagged S 0055ae70: the settler references (+0x74) last
            w.Int32(b.DepotSettlers.Count);
            foreach (var id in b.DepotSettlers) w.Int64(id.Value);
            w.Int32(b.WorkerCount);
            foreach (var s in b.WorkerSlots)
                if (s.IsValid) w.Int64(s.Value);
            w.Int64(b.Deposit.Value);
            w.Int64(b.Animal.Value);
            w.Single(b.Construction.RemainingA);
            w.Single(b.Construction.RemainingB);
            w.Int64(b.OwnBuilder.Value);
            b.Construction.Stock.WriteChecksum(w);
            w.Int32(b.ConstructionType?.Id ?? -1);
            w.Bool(b.Construction.Paused);
            w.Bool(b.Production.Enabled);
            w.Bool(b.Production.CycleRunning);
            w.Int32(0);
            w.Int32(b.VariantKey);
            w.Int64(b.EntranceFlag.Value);
            w.Int32(b.SpawnCooldown);
            w.Int32(b.RegenTimer);
            w.Int32(b.FieldConnection.X);
            w.Int32(b.FieldConnection.Y);
            w.Bool(b.TerritoryActive);
            w.Int32(b.Orders.Count);
            foreach (var o in b.Orders) w.Int64(o.Id.Value);
            w.Bool(b.Production.InitialInputsRequested);
            WriteMilitary(w, b);
            w.Int32(b.GoodFlags.Count);
            foreach (var (good, enabled) in b.GoodFlags)
            {
                Logic.GoodOrder.WriteId(w, good);
                w.Bool(enabled);
            }
            w.Int32(b.TickCounter);
            w.Int32(b.ResourceSearchCounter);
            WriteUpgradeChecksum(b, w);
            w.Int32(b.HomeSettlers.Count);
            foreach (var id in b.HomeSettlers) w.Int64(id.Value);
            w.Int32(b.Hitpoints);
            if (b.Definition.Military.Casern) b.Training?.WriteChecksum(w);
            if (b.Definition.Production.WorkingMode == BuildingWorkingMode.Sacrifice) b.WriteSacrificeChecksum(w);
            w.Bool(b.MarkedOutsideTerritory);
        }
        w.Int32(remains.Count);
        foreach (var r in remains.Values)
        {
            w.Int32(r.TypeId);
            w.Int32(r.BuildingType?.Id ?? -1);
            w.Int64(r.Id.Value);
            w.Int32(r.Cell.X);
            w.Int32(r.Cell.Y);
            w.Int32(r.BurnTicks);
            w.Int32(r.Size);
            w.Int32(r.VariantKey);
        }
        WriteOrders(w);
    }

    /// <summary>
    /// <c>NVillage::Military::Store</c> S 005603f0 (<c>Village Military</c> v9, military.md §7) in place 4 for every type: the
    /// garrison, the attackers, distance A, the cooldown, the defenders, the kind, the fight, the destroy countdown, distance B,
    /// the defence fraction, 3 and the three slots (waiting soldiers, orders, load weight), the unconnected counter; then the
    /// catapult (<c>Village Catapult</c> S 00567770: target, aim, the two stamps, direction, pending direction, projectile, seed).
    /// </summary>
    static void WriteMilitary(ChecksumWriter w, Building b)
    {
        var m = b.Military;
        w.Int32(m.Garrison.Count);
        foreach (var id in m.Garrison) w.Int64(id.Value);
        w.Int32(m.Attackers.Count);
        foreach (var id in m.Attackers) w.Int64(id.Value);
        w.Int32(m.EnemyDistanceA);
        w.Int32(m.CooldownTicks);
        w.Int32(m.Defenders.Count);
        foreach (var id in m.Defenders) w.Int64(id.Value);
        w.Int32(b.SoldierKind);
        w.Int64(b.Fight.Value);
        w.Int32(b.DestroyCountdown);
        w.Int32(m.EnemyDistanceB);
        w.Single(m.DefenceFraction);
        w.UInt32(3);
        foreach (var slot in m.Slots)
        {
            w.Int32(slot.Waiting.Count);
            foreach (var id in slot.Waiting) w.Int64(id.Value);
            w.Int32(slot.Orders.Count);
            foreach (var o in slot.Orders) w.Int64(o.Id.Value);
            w.Single(slot.LoadWeight);
        }
        w.Int32(m.UnconnectedTicks);
        var c = m.Catapult;
        w.Int32(c.Target.X); w.Int32(c.Target.Y);
        w.Int32(c.Aim.X); w.Int32(c.Aim.Y);
        w.Single(c.RotationStartStamp);
        w.Single(c.LastFireStamp);
        w.Int32(c.Direction);
        w.Int32(c.PendingDirection);
        w.Int64(c.Projectile.Value);
        w.Int32(c.TargetSeed);
    }

    public override void WriteState(ChecksumWriter w)
    {
        w.Bool(Initialized);
        WriteChecksum(w);
        foreach (var b in buildings)
        {
            w.Int32(b.Entrance.X);
            w.Int32(b.Entrance.Y);
            w.Int32(b.LastRegenTick);
            w.Int32(b.InputStock.TotalUnits);
            w.Int32(b.OutputStock.TotalUnits);
            w.Bool(b.SpawnBusy);
            w.Bool(b.Destroyed);
            foreach (var (good, values) in b.WoundedMemory)
            {
                Logic.GoodOrder.WriteId(w, good);
                w.Int32(values.Count);
                foreach (int v in values) w.Int32(v);
            }
            if (b.Definition.Production.WorkingMode == BuildingWorkingMode.Sacrifice) b.WriteSacrificeState(w);
        }
    }
}
