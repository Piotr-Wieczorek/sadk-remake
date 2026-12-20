using Core.Game.AI;
using Core.Game.Logic;
using Core.Game.Map;
using Core.Game.Military;
using Core.Game.Navy;
using Core.Game.Net;
using Core.Game.Settlers;
using Core.Game.Transport;
using Core.Game.Village.Kernels;
using Sadk.Engine.Content;
using Sadk.Engine.Registry;
using Sadk.Engine.Simulation;

namespace Core.Game.Village;

/// <remarks>
/// <para>
/// Demolition and removal (village-buildings.md §3.5, §3.17), read in Ghidra 2026-10-16: DestroyBuilding S 0055a7a0,
/// RemoveBuilding S 00559db0, Building::dtor S 0055ce70, Village_SpillBuildingGoodsOnRemoval S 005594e0, CreateRemains S
/// 005598a0, Remains::ctor S 00564210, RemoveRemains S 00558ec0.
/// </para>
/// </remarks>
public sealed partial class VillageSystem
{
    readonly SortedDictionary<EntityId, Remains> remains = new();
    List<EntityId> removedAttackers = new();

    /// <summary>
    /// +0x90 <c>remainsByUnique</c>: the remains in ascending id.
    /// </summary>
    public IReadOnlyCollection<Remains> AllRemains => remains.Values;

    /// <summary>
    /// <c>System::DestroyBuilding</c> S 0055a7a0 (command 0x20003): nothing while a destroy countdown runs; a building that is
    /// the target of a fight starts the countdown of <c>mi_setActionsInFightDelayTime</c>; any other is removed with spilling.
    /// </summary>
    public void DestroyBuilding(Building b)
    {
        if (b.DestroyCountdown >= 0) return;
        if (b.Fight.IsValid)
        {
            b.DestroyCountdown = MilitaryConfig.ActionsInFightDelayTime;
            return;
        }
        RemoveBuilding(b, true);
    }

    /// <summary>
    /// <c>System::RemoveBuilding(unique, spill)</c> S 00559db0, inside a map-update bracket:
    /// <list type="number">
    /// <item><description>remains are left by a finished building whose type has <c>remains</c>; such a <c>depot</c> or
    /// <c>casern</c> releases its stored settlers when spilling and skips the spill otherwise;</description></item>
    /// <item><description>with spilling, a type with remains, or a ship-building site whose construction still references its
    /// ship, that is not a headquarters type spills its goods onto the entrance flag (<see cref="SpillGoods"/>);</description></item>
    /// <item><description>the building leaves the indexes, the id map and the vector and is destroyed
    /// (<see cref="DestroyComponents"/>);</description></item>
    /// <item><description>with remains and spilling, the remains are created (<see cref="CreateRemains"/>);</description></item>
    /// <item><description>the construction flags within radius 4 of the anchor invalidated;</description></item>
    /// <item><description>the flag at the anchor stepped in direction 1 removed when it can be (<see cref="RemoveEntranceFlagIfUnused"/>).</description></item>
    /// </list>
    /// The batch-editing branch (spilling off, <c>destroyed</c> set) and the selection belong to the editor and the UI.
    /// </summary>
    public void RemoveBuilding(Building b, bool spill)
    {
        if (!byId.ContainsKey(b.Id)) return;
        var map = World.System<MapSystem>();
        var batch = World.MapBatch;
        batch.Begin();
        var d = b.Definition;
        var remainsType = d.Remains?.Entry;
        bool leaveRemains = b.Finished && remainsType is not null;
        bool skipSpill = false;
        if (leaveRemains && (d.Depot || d.Military.Casern))
        {
            if (!spill) skipSpill = true;
            else ReleaseAllStockedSettlers(b);
        }
        if (!skipSpill && spill && (remainsType is not null || SiteShip(b) is not null) && !IsHeadquartersType(d)) SpillGoods(b);
        UnindexBuilding(b);
        byId.Remove(b.Id);
        buildings.Remove(b);
        var (cell, type, size, variant, tribe) = (b.Cell, b.Type, d.Size, b.VariantKey, b.Tribe);
        DestroyComponents(b, map, leaveRemains && spill);
        if (leaveRemains && spill) CreateRemains(remainsType!, type, cell, size, variant, tribe, map);
        batch.InvalidateConstructionAround(cell, map.Width, map.Height);
        RemoveEntranceFlagIfUnused(HexGrid.Step(cell, 1), b.Owner, map);
        batch.End();
    }

    /// <summary>
    /// <c>NVillage::System::UnindexBuilding</c> S 00558f80: the building out of every category list.
    /// [decision: closed — the category lists are a cache of the buildings' types, kept by PlaceBuilding, ChangeType and RemoveBuilding]
    /// </summary>
    void UnindexBuilding(Building b)
    {
        depotBuildings.Remove(b);
        territoryBuildings.Remove(b);
        catapultBuildings.Remove(b);
        casernBuildings.Remove(b);
        sacrificeBuildings.Remove(b);
    }

    /// <summary>
    /// <c>Building::dtor</c> S 0055ce70: the "building removed" event first; the linked deposit and animal released; the entrance
    /// flag's building reference cleared; the anchor's object mark and the blocking (bit 0x1 on the anchor, 0x100 on the
    /// footprint of the blocked size mask, <see cref="Building.BlockingSize"/>) cleared; every order cancelled (last to first);
    /// the computer players told (<c>AIPlayers_NotifyBuildingRemoved</c> S 0053bdf0, <see cref="IVillageAi"/>); then the
    /// components: the depot's returning packages released (<see cref="TransportSystem.ReleaseReturningPackages"/>) and its
    /// requests destroyed (<see cref="WareRequests.Destroy"/>), the builder released, the workers released
    /// (<c>ReleaseAllWorkers</c> S 0055b620), the territory updater's destructor (<see cref="RemoveTerritory"/>: the territory
    /// given back), the ordering component's home settlers unlinked (<see cref="VillageHomes.ReleaseHomeSettlers"/>), the sacrifice's
    /// research reference and component (<see cref="IVillageSacrifices.OnBuildingDestroyed"/>); last the remake's components
    /// (mods.md §14.2), which have no counterpart in the original.
    /// <para>
    /// The military's part (<see cref="MilitarySystem.BuildingRemoved"/>: the projectile links, which the original unlinks before the
    /// computer players are told, and <c>Military::dtor</c> S 005606f0, which the original runs after the territory updater's
    /// destructor) runs before the components here. The move is not observable: [known] none of the component destructors between
    /// them reads military, fight, garrison or projectile state (<c>Building::dtor</c> S 0055ce70; <c>Depot::dtor</c> S 0055af70,
    /// <c>Construction::dtor</c> S 0055e8c0, <c>ReleaseAllWorkers</c> S 0055b620, <c>TerritoryUpdater::dtor</c> S 00565270, which
    /// reads only the property's territory range; <c>NAI::Player::OnBuildingRemoved</c> S 005836d0), and <c>Military::dtor</c>
    /// S 005606f0 reads none of theirs. The fight's phase there is evaluated with the building being removed, which the original
    /// still reaches through the fight's target reference (<see cref="MilitarySystem.BuildingRemoved"/>).
    /// </para>
    /// [decision: closed — a step of RemoveBuilding, which a mod calls]
    /// </summary>
    void DestroyComponents(Building b, MapSystem map, bool leavesRemains)
    {
        World.Emit(new BuildingRemoved(b.Id, b.Type, b.Owner, b.Cell, b.FinePos,
            b.RemovalReason ?? (b.Destroyed ? RemoveReason.Destroyed : RemoveReason.Removed), leavesRemains, b.Destroyed, b.Tribe));
        b.MarkedOutsideTerritory = true;
        Transport.DetachAllSettlers(b);
        if (b.Deposit.IsValid && ResourceSys?.DepositById(b.Deposit) is { } deposit) ResourceSys.Release(deposit);
        if (b.Animal.IsValid && ResourceSys?.AnimalById(b.Animal) is { } animal) ResourceSys.UnlinkHunter(b.Id, animal, true);
        b.Deposit = b.Animal = EntityId.None;
        if (EntranceFlagOf(b) is { } flag && flag.Building == b.Id) flag.Building = EntityId.None;
        if (map.InMap(b.Cell))
        {
            if (map.ObjectAt(b.Cell, EntityKind.Building) == b.Id) map.ClearObject(b.Cell, EntityKind.Building);
            map.ClearBits(b.Cell, GridBits.Blocked);
        }
        foreach (var c in map.PlacementClasses.Footprint(b.Cell, b.BlockingSize))
            if (map.InMap(c)) map.ClearBits(c, GridBits.Building);
        CancelAllOrders(b);
        Ai?.BuildingRemoved(b);
        removedAttackers = MilitarySys?.BuildingRemoved(b) ?? new List<EntityId>();
        // Depot::dtor S 0055af70: the returning packages (ReturningGoodSystem::dtor S 0055f330), then the requests
        // (NeedGoods::dtor S 0064e900)
        TransportSys?.ReleaseReturningPackages(b);
        b.Requests.Destroy();
        ReleaseBuilder(b);
        // NVillage::Construction::dtor S 0055e8c0: a ship-building site erases the ship it still references
        if (map.PlacementClasses.ClassOf(b.Definition).ShipSite) navy?.ShipSiteRemoved(b);
        foreach (var w in b.WorkerSlots.ToArray())
            if (w.IsValid) UnlinkWorker(b, w);
        RemoveTerritory(b, map);
        // Building::dtor S 0055ce70 destroys the ordering component (BuildingOrderingComp::Destroy S 00563c10) after the
        // territory updater, the military and the upgrade
        Homes.ReleaseHomeSettlers(b);
        Sacrifices?.OnBuildingDestroyed(b);
        DropComponents(b);
    }

    /// <summary>
    /// <c>CreateRemains</c> S 005598a0 with <c>Remains::ctor</c> S 00564210: a new id, the footprint blocked with the building's
    /// size mask, the burning time of the remains type, the "remains added" event; then the construction flags within radius 4
    /// invalidated.
    /// [decision: closed — a step of RemoveBuilding, which a mod calls; the remains' moments are RemainsAdded and RemainsRemoved]
    /// </summary>
    void CreateRemains(RegistryEntry type, RegistryEntry? buildingType, MapPos cell, int size, int variant, RegistryEntry? tribe, MapSystem map)
    {
        var r = new Remains
        {
            Type = type, TypeId = type.Id, Owner = -1, Cell = cell, FinePos = cell.SampleVertex, BuildingType = buildingType,
            VariantKey = variant, Tribe = tribe, Size = size,
        };
        r.Id = World.Ids.NewId();
        SetBlocking(cell, size, map, true);
        r.BurnTicks = r.Definition?.BurningTime ?? 0;
        remains[r.Id] = r;
        World.Emit(r.Added(AddReason.Placed));
        World.MapBatch.InvalidateConstructionAround(cell, map.Width, map.Height);
    }

    /// <summary>
    /// <c>RemoveRemains</c> S 00558ec0: the remains destroyed (footprint unblocked, "remains destroyed"); a remains type with a
    /// doodad after finishing leaves it on the cell (all three are commented out in the shipped <c>remains.lua</c>;
    /// [TODO] S 00558ec0: that doodad is not placed, a remains type with one is reported); the construction flags within
    /// radius 4 invalidated.
    /// </summary>
    public void RemoveRemains(Remains r)
    {
        var map = World.System<MapSystem>();
        remains.Remove(r.Id);
        SetBlocking(r.Cell, r.Size, map, false);
        World.Emit(r.Removed(RemoveReason.Expired));
        if (r.Definition?.DoodadAfterFinished is not null) Warn($"remains {r.Type?.Key}: the doodad after finishing is not placed yet");
        World.MapBatch.InvalidateConstructionAround(r.Cell, map.Width, map.Height);
    }

    /// <summary>
    /// <c>Blocking::Set</c> / <c>BlockingState_Clear</c>: bit 0x1 on the anchor, 0x100 on every in-map footprint cell.
    /// </summary>
    internal static void SetBlocking(MapPos cell, int size, MapSystem map, bool set)
    {
        if (map.InMap(cell))
        {
            if (set) map.SetBits(cell, GridBits.Blocked);
            else map.ClearBits(cell, GridBits.Blocked);
        }
        foreach (var c in map.PlacementClasses.Footprint(cell, size))
            if (map.InMap(c))
            {
                if (set) map.SetBits(c, GridBits.Building);
                else map.ClearBits(c, GridBits.Building);
            }
    }

    /// <summary>
    /// The last step of <c>RemoveBuilding</c> S 00559db0: the owner's flag on the cell removed (<c>NNet::System::RemoveFlag</c>
    /// S 00665c10) when <c>Flag::CanBeRemoved</c> S 0066a350 holds (remove block reason 0), all its package stacks are empty and
    /// it has no street link.
    /// [decision: closed — a step of RemoveBuilding, which a mod calls]
    /// </summary>
    void RemoveEntranceFlagIfUnused(MapPos cell, int owner, MapSystem map)
    {
        if (!map.InMap(cell) || !World.TryGetSystem<StreetNetSystem>(out var streets)) return;
        if (streets.FindFlagAt(owner, cell) is { } flag && streets.RemoveBlockReason(flag) == 0 && flag.Stacks.IsEmpty && flag.Links.Count == 0)
            streets.RemoveFlag(flag.Id);
    }

    /// <summary>
    /// <c>Village_SpillBuildingGoodsOnRemoval</c> S 005594e0, only with a valid entrance flag: the refund of the building's own
    /// construction (<see cref="RemovalSpill.CollectReturnedGoods"/>, halved for the owner tribe's goods; for a construction that
    /// still references a ship, <c>CollectReturnedGoods</c> S 0055e510 takes the ship's remaining values, <c>+0x48</c> for the cost
    /// list and <c>+0x4c</c> for the frame cost, <see cref="SiteShip"/>), the unused site stock of an effective construction with
    /// work left, every plain ware of the output and then the input stock, spilled onto the flag until a good finds it full
    /// (<see cref="RemovalSpill.Spill"/>); then <see cref="GoodsSpilled"/>, made while wanted.
    /// [decision: closed — a step of RemoveBuilding(spill: true), which a mod calls; the moment is GoodsSpilled]
    /// </summary>
    void SpillGoods(Building b)
    {
        if (EntranceFlagOf(b) is not { } flag) return;
        var type = OwnSiteType(b);
        var (remainingA, remainingB) = SiteShip(b) is { } ship ? (ship.RemainingMain, ship.RemainingFrame) : (b.Construction.RemainingA, b.Construction.RemainingB);
        var refund = RemovalSpill.CollectReturnedGoods(type.Construction.FrameCost, type.Construction.Cost, remainingA, remainingB);
        var site = b.EffectiveConstruction;
        var tribe = OwnerTribeDef(b) ?? new TribeDef();
        var goods = RemovalSpill.CollectGoods(refund, tribe, site.IsUnderConstruction ? site.Stock : null, b.OutputStock, b.InputStock);
        var collected = World.Wants<GoodsSpilled>() ? RemovalSpill.Amounts(goods) : null;
        RemovalSpill.Spill(goods, g => TransportSys is null || flag.Stacks.IsFullForGood(g), g => TransportSys!.PutPackageOnFlag(flag, g));
        if (collected is not null) EmitSpilled(b, flag, collected, goods, false);
    }

    /// <summary>
    /// <see cref="GoodsSpilled"/> of a spill: <paramref name="collected"/> the counts before it, <paramref name="left"/> what
    /// <see cref="RemovalSpill.Spill"/> left in the map (lost).
    /// </summary>
    internal void EmitSpilled(Building b, Flag flag, IReadOnlyList<(RegistryEntry Good, int Amount)> collected, SortedDictionary<RegistryEntry, int> left, bool upgrade)
    {
        var placed = new List<(RegistryEntry, int)>();
        var lost = new List<(RegistryEntry, int)>();
        foreach (var (good, n) in collected)
        {
            int rest = left.TryGetValue(good, out int r) ? r : 0;
            if (n - rest > 0) placed.Add((good, n - rest));
            if (rest > 0) lost.Add((good, rest));
        }
        World.Emit(new GoodsSpilled(b.Id, b.Owner, flag.Id, placed, lost, upgrade));
    }

    /// <summary>
    /// The ship the building's construction references (<c>Construction +0x50</c>, a ship-building site while its ship is being
    /// built; the navy's <see cref="IVillageNavy.SiteShip"/>), null without one. The construction info box reads it for its
    /// progress (<c>InfoBoxConstruction::Update</c> S 006397e0).
    /// </summary>
    public (float RemainingMain, float RemainingFrame)? SiteShip(Building b) => navy?.SiteShip(b);

    /// <summary>
    /// <c>SettlerSpawn::ReleaseAllStockedSettlers</c> S 00564f40: the spawn busy, <c>FillDefaultSettlers</c> S 005646e0 (the
    /// tribe's second carrier made from its cost list while the stock can afford it), then one settler per unit of every
    /// settler good of the output stock at the entrance, each entry zeroed.
    /// [decision: closed — a step of RemoveBuilding, which a mod calls]
    /// </summary>
    void ReleaseAllStockedSettlers(Building b)
    {
        b.SpawnBusy = true;
        if (OwnerTribeDef(b)?.SecondCarrier?.Entry is { Definition: GoodDef carrier } second && carrier.Costs.Count > 0)
            while (b.OutputStock.CanAffordCost(carrier.Costs)) b.OutputStock.ExchangeCostForGood(second, carrier.Costs);
        foreach (var (good, n) in b.OutputStock.CopyEntries().Entries)
        {
            if (good.Definition is not GoodDef { Type: GoodType.Settler }) continue;
            for (int i = 0; i < n; i++) SpawnSettlerOfGood(b, good);
            b.OutputStock.RemoveEntry(good, n);
        }
        b.SpawnBusy = false;
    }
}
