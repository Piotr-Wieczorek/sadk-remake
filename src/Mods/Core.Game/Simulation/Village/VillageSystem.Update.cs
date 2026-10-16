using Core.Game.Village.Kernels;
using Sadk.Engine.Content;
using Sadk.Engine.Registry;
using Sadk.Engine.Simulation;

namespace Core.Game;

// The village's step of the tick (NVillage::System::Update S 0055a640, Building::Update S 0055e2f0; village-buildings.md §3.6,
// §4), read in Ghidra 2026-10-16, and the services the village asks of the systems beside it (VillageSeams.cs).
public sealed partial class VillageSystem
{
    bool servicesResolved;
    IVillageNet? net;
    IVillageTransport? transport;
    IVillageResources? resources;
    IVillageSacrifices? sacrifices;

    void ResolveServices()
    {
        if (servicesResolved) return;
        servicesResolved = true;
        var systems = World.Systems;
        net = systems.OfType<IVillageNet>().FirstOrDefault();
        transport = systems.OfType<IVillageTransport>().FirstOrDefault();
        resources = systems.OfType<IVillageResources>().FirstOrDefault();
        sacrifices = systems.OfType<IVillageSacrifices>().FirstOrDefault();
    }

    /// <summary>
    /// The street net's side (<see cref="IVillageNet"/>); null = two different flags are never connected.
    /// </summary>
    public IVillageNet? Net
    {
        get
        {
            ResolveServices();
            return net;
        }
    }

    /// <summary>
    /// The transport's side (<see cref="IVillageTransport"/>); null = no package is made, every flag counts as full.
    /// </summary>
    public IVillageTransport? Transport
    {
        get
        {
            ResolveServices();
            return transport;
        }
    }

    /// <summary>
    /// The resources' side (<see cref="IVillageResources"/>); null = nothing is found.
    /// </summary>
    public IVillageResources? Resources
    {
        get
        {
            ResolveServices();
            return resources;
        }
    }

    /// <summary>
    /// The sacrifices' side (<see cref="IVillageSacrifices"/>); null = the defaults of S 006634f0 (factor 1.0, flags 0).
    /// </summary>
    public IVillageSacrifices? Sacrifices
    {
        get
        {
            ResolveServices();
            return sacrifices;
        }
    }

    GameConfigDef? gameConfig;
    MilitaryConfigDef? militaryConfig;

    /// <summary>
    /// The registry's game configuration (<c>cfg_*</c>); its constructor defaults without one.
    /// </summary>
    public GameConfigDef GameConfig => gameConfig ??= World.Registry is { } r && r.TryGet(BaseKinds.Config, BaseKinds.GameConfigKey, out var e)
        && e.Definition is GameConfigDef c ? c : new GameConfigDef();

    /// <summary>
    /// The registry's military configuration (<c>mi_*</c>); its constructor defaults without one.
    /// </summary>
    public MilitaryConfigDef MilitaryConfig => militaryConfig ??= World.Registry is { } r && r.TryGet(BaseKinds.Config, BaseKinds.MilitaryConfigKey, out var e)
        && e.Definition is MilitaryConfigDef c ? c : new MilitaryConfigDef();

    /// <summary>
    /// <c>NVillage::System::Update</c> S 0055a640 (§4): every building in vector order is updated unless it is marked outside its
    /// territory, then removed with spilling when its destroy countdown is 0 or it is marked, the loop going on with the
    /// building that moved into its place; then the remains in ascending id lose a tick and go below 1; then the settler orders
    /// are matched (<see cref="UpdateOrders"/>).
    /// </summary>
    public override void Update()
    {
        ResolveServices();
        for (int i = 0; i < buildings.Count;)
        {
            var b = buildings[i];
            if (!b.MarkedOutsideTerritory) UpdateBuilding(b);
            if (b.DestroyCountdown == 0 || b.MarkedOutsideTerritory)
            {
                if (byId.ContainsKey(b.Id)) RemoveBuilding(b, true);
                continue;
            }
            i++;
        }
        foreach (var r in remains.Values.ToArray())
            if (--r.BurnTicks < 1) RemoveRemains(r);
        UpdateOrders();
    }

    /// <summary>
    /// <c>Building::Update</c> S 0055e2f0: under construction (the building's own construction) only the builder request
    /// (<see cref="UpdateConstructionSite"/>); finished, in this order: the upgrade (not built), the territory updater, the
    /// first-occupancy latch, the worker request, the deposit and hunt searches, a mine's resource search, the settler spawn,
    /// the military's countdown, a store's or barracks' stock keeping, the sacrifice (not built) and the hit points.
    /// </summary>
    void UpdateBuilding(Building b)
    {
        if (b.Construction.IsUnderConstruction)
        {
            UpdateConstructionSite(b);
            return;
        }
        var d = b.Definition;
        ActivateIfOccupied(b, World.System<MapSystem>());
        if (b.Production.LatchFirstOccupancy(d.Production.WorkerLimit, IsOccupied(b))) RequestAllInputs(b);
        UpdateWorkerRequest(b);
        UpdateDepositSearch(b);
        UpdateHuntTargetSearch(b);
        if (ProductionRules.IsMine(d)) UpdateResourceSearch(b);
        UpdateSettlerSpawn(b);
        UpdateMilitary(b);
        if (d.Depot || d.Military.Casern) UpdateStockKeeping(b);
        UpdateHitpoints(b);
    }

    /// <summary>
    /// <c>Building::UpdateWorkerRequest</c> S 0055ccd0: the ticker always ticks; when it fires, the worker count differs from the
    /// type's limit and the building has no open order at all, an order for the type's worker good is created.
    /// </summary>
    void UpdateWorkerRequest(Building b)
    {
        var d = b.Definition;
        if (BuildingTimings.WorkerRequestDue(b.Ticker, b.WorkerCount, d.Production.WorkerLimit, b.Orders.Count > 0)
            && d.Production.Worker?.Entry is { } worker)
            CreateBuildingOrder(b, worker);
    }

    /// <summary>
    /// The value of the search counter at which the deposit search runs and the mine's resource search period (S 0055bfb0,
    /// S 0055ded0).
    /// </summary>
    public static int SearchCounterLimit => 100;

    /// <summary>
    /// <c>Building::UpdateDepositSearch</c> S 0055bfb0: at 100 the counter goes to 0 and a building of mode 1 or 2 without a
    /// linked deposit, whose product's mining good has deposits, links the nearest free deposit of that good within its working
    /// radius; otherwise the counter goes up.
    /// </summary>
    void UpdateDepositSearch(Building b)
    {
        if (b.TickCounter != SearchCounterLimit)
        {
            b.TickCounter++;
            return;
        }
        b.TickCounter = 0;
        var d = b.Definition;
        if (d.Production.WorkingMode is not (BuildingWorkingMode.Mining or BuildingWorkingMode.Farming)) return;
        if (MiningGoodOf(d) is not { } mining || mining.Definition is not GoodDef { EnableDeposits: true } || b.Deposit.IsValid) return;
        var found = Resources?.FindNearestFreeDeposit(b.Cell, mining, d.Production.WorkingRadius) ?? EntityId.None;
        if (!found.IsValid) return;
        b.Deposit = found;
        Resources!.SetDepositOwner(found, b.Id);
    }

    /// <summary>
    /// <c>Building::UpdateHuntTargetSearch</c> S 0055c050, right after the deposit search: at 0 (just wrapped) a hunter (mode 7)
    /// without a linked animal links the nearest huntable animal within its working radius; otherwise the counter goes up. The
    /// two searches together run every 51 ticks, first in the 51st update of the finished branch (§3.9).
    /// </summary>
    void UpdateHuntTargetSearch(Building b)
    {
        if (b.TickCounter != 0)
        {
            b.TickCounter++;
            return;
        }
        var d = b.Definition;
        if (d.Production.WorkingMode != BuildingWorkingMode.Hunting || b.Animal.IsValid) return;
        var found = Resources?.FindNearestHuntableAnimal(b.Owner, OwnerTribe(b), b.Cell, d.Production.WorkingRadius) ?? EntityId.None;
        if (!found.IsValid) return;
        b.Animal = found;
        Resources!.SetAnimalHunter(found, b.Id);
    }

    /// <summary>
    /// <c>Building::UpdateResourceSearch</c> S 0055ded0 (mines): its own counter, 101 ticks; with a worker, no linked cell, a
    /// product and not a catapult the nearest cell of the product's mining good within the working radius is linked; when none
    /// is found, production is on and the productivity is below 0.5, <c>!No resources found.</c> (category 3) is posted or
    /// refreshed at the building.
    /// </summary>
    void UpdateResourceSearch(Building b)
    {
        if (b.ResourceSearchCounter != SearchCounterLimit)
        {
            b.ResourceSearchCounter++;
            return;
        }
        b.ResourceSearchCounter = 0;
        var d = b.Definition;
        if (b.WorkerCount < 1 || !b.FieldConnection.IsNone || d.Production.Product.Good is null || d.Military.Catapult) return;
        var cell = MiningGoodOf(d) is { } mining ? Resources?.FindResourceCell(b.Cell, mining, d.Production.WorkingRadius) ?? MapPos.None : MapPos.None;
        if (!cell.IsNone)
        {
            b.FieldConnection = cell;
            return;
        }
        if (b.Production.Enabled && Productivity.TryGet(Unique(b), out float p) && p < ProductivityTable.StartValue)
            PostMessage(b.Owner, "!No resources found.", 3, b, refresh: true);
    }

    static RegistryEntry? MiningGoodOf(BuildingDef d) =>
        d.Production.Product.Good?.Entry?.Definition is GoodDef product ? product.MiningGood?.Entry : null;

    /// <summary>
    /// <c>SettlerSpawn::Update</c> S 00564780: the spawn cooldown down to 0, the healing timer of stored soldiers +2 (the soldiers'
    /// remembered values come with the military).
    /// </summary>
    static void UpdateSettlerSpawn(Building b)
    {
        if (b.SpawnCooldown > 0) b.SpawnCooldown--;
        b.RegenTimer += 2;
    }

    /// <summary>
    /// The destroy countdown of <c>Military::Update</c> S 005609b0 (§3.5): a headquarters type skips it; a countdown above 0
    /// goes down by one. The garrison, the soldier exchange and the messages come with the military.
    /// </summary>
    void UpdateMilitary(Building b)
    {
        if (IsHeadquartersType(b.Definition)) return;
        if (b.DestroyCountdown == 0)
        {
            PostMessage(b.Owner, "!Military Building Destruction executed", 1, b);
            return;
        }
        if (b.DestroyCountdown > 0) b.DestroyCountdown--;
    }

    /// <summary>
    /// The headquarters type test (S 00532960 and the destroy block reason S 0055cd40): <c>depot</c>, <c>casern</c> and
    /// <c>territoryBuilding</c>.
    /// </summary>
    public static bool IsHeadquartersType(BuildingDef d) => d.Depot && d.Military.Casern && d.Military.TerritoryBuilding;

    /// <summary>
    /// <c>Hitpoints::Update</c> S 0055b910: when <c>tick − lastRegenTick &gt;= mi_setRegenerationRate</c> and the hit points are
    /// below the type's <c>health</c>, <c>lastRegenTick = tick</c> and one hit point more, then the change handler.
    /// </summary>
    void UpdateHitpoints(Building b)
    {
        int health = b.Definition.Health;
        if (World.Tick - b.LastRegenTick < MilitaryConfig.RegenerationRate || b.Hitpoints >= health) return;
        b.LastRegenTick = World.Tick;
        b.Hitpoints++;
        OnHitpointsChanged(b);
    }

    /// <summary>
    /// <c>Hitpoints::OnChanged</c> S 0055b8b0: the input requests rebalanced when production is on (<c>AdjustInputRequest</c>
    /// S 00565620), the input stock clamped for a type that is not a depot (<c>ClampStockToLimit</c> S 0055b090), and the
    /// building removed below 1 hit point.
    /// </summary>
    void OnHitpointsChanged(Building b)
    {
        var d = b.Definition;
        if (b.Production.Enabled) RebalanceInputRequests(b);
        if (!d.Depot) b.InputStock.ClampEntriesTo(ProductionRules.HpScaledStockLimit(d, b.Hitpoints));
        World.Emit(new HitpointsChanged(b.Id, b.Hitpoints, b.HitpointRatio));
        if (b.Hitpoints < 1) RemoveBuilding(b, true);
    }

    /// <summary>
    /// <c>RebalanceInputRequests</c> → <c>AdjustInputRequest</c> S 00565620 per recipe good: above the scaled limit the surplus
    /// is cancelled from the open requests, then moved from the input to the output stock; below it the difference is
    /// requested.
    /// </summary>
    void RebalanceInputRequests(Building b)
    {
        var d = b.Definition;
        if (d.Military.Casern || d.Production.IgnoreGoodCosts) return;
        int limit = ProductionRules.HpScaledStockLimit(d, b.Hitpoints);
        foreach (var entry in ProductionRules.RecipeOf(d))
        {
            if (entry.Good?.Entry is not { } good) continue;
            int have = b.InputStock.GetCount(good) + b.Requests.CountRequested(good);
            if (have > limit)
            {
                int surplus = have - limit;
                while (surplus > 0 && b.Requests.CancelRequest(good)) surplus--;
                if (surplus > 0) b.InputStock.TransferEntry(b.OutputStock, good, surplus);
            }
            else if (have < limit)
                for (int i = have; i < limit; i++) b.Requests.AddRequest(good);
        }
    }

    /// <summary>
    /// A player message (<c>PlayerMessages::Post</c>; <c>refresh</c>: the "post or refresh" variant) with the building type's
    /// name as its argument, at the building's anchor.
    /// </summary>
    void PostMessage(int player, string key, int category, Building b, bool refresh = false) =>
        World.Emit(new MessagePosted(player, key, category, new[] { b.Definition.Name }, b.Cell, refresh));

    TribeDef? OwnerTribeDef(Building b) =>
        PlayerTable.IsSlot(b.Owner) ? World.System<PlayerTable>()[b.Owner].Tribe?.Definition as TribeDef : b.Tribe?.Definition as TribeDef;

    RegistryEntry? OwnerTribe(Building b) => PlayerTable.IsSlot(b.Owner) ? World.System<PlayerTable>()[b.Owner].Tribe : b.Tribe;

    static ulong Unique(Building b) => unchecked((ulong)b.Id.Value);

    ProductivityTable Productivity => World.System<StatisticsSystem>().Productivity;
}
