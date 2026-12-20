using Core.Game.AI;
using Core.Game.Entities;
using Core.Game.Map;
using Core.Game.Military;
using Core.Game.Navy;
using Core.Game.Settlers;
using Core.Game.Statistics;
using Core.Game.Transport;
using Core.Game.Village.Kernels;
using Core.Game.Work;
using Sadk.Engine.Content;
using Sadk.Engine.Registry;
using Sadk.Engine.Simulation;

namespace Core.Game.Village;

/// <remarks>
/// <para>
/// The village's step of the tick (NVillage::System::Update S 0055a640, Building::Update S 0055e2f0; village-buildings.md §3.6,
/// §4), read in Ghidra 2026-10-16, and the services the village asks of the systems beside it (VillageSeams.cs).
/// </para>
/// </remarks>
public sealed partial class VillageSystem
{
    /// <summary>
    /// The systems beside the village it asks, each the first of the world's systems that is one (null: none), taken once at
    /// the set-up (<see cref="Start"/>, when every system of the world exists): the seams of VillageSeams.cs and the systems
    /// the village calls directly.
    /// </summary>
    void ResolveServices()
    {
        // one walk, each service the first system that is one (the update asks every tick: no LINQ iterators)
        IVillageSacrifices? sacrifices = null;
        IVillageAi? ai = null;
        IVillageBatchEditing? batch = null;
        IVillageNavy? navySeam = null;
        TransportSystem? transport = null;
        ResourceSystem? resources = null;
        SettlerSystem? settlers = null;
        MilitarySystem? military = null;
        var systems = World.Systems;
        for (int i = 0; i < systems.Count; i++)
        {
            var s = systems[i];
            sacrifices ??= s as IVillageSacrifices;
            ai ??= s as IVillageAi;
            batch ??= s as IVillageBatchEditing;
            navySeam ??= s as IVillageNavy;
            transport ??= s as TransportSystem;
            resources ??= s as ResourceSystem;
            settlers ??= s as SettlerSystem;
            military ??= s as MilitarySystem;
        }
        Sacrifices = sacrifices;
        Ai = ai;
        batchEditing = batch;
        navy = navySeam;
        TransportSys = transport;
        ResourceSys = resources;
        SettlerSys = settlers;
        MilitarySys = military;
    }

    /// <summary>
    /// The transport (core.game's <see cref="TransportSystem"/>); null without one.
    /// </summary>
    TransportSystem? TransportSys { get; set; }

    /// <summary>
    /// The settlers (core.game's <see cref="SettlerSystem"/>); null without them.
    /// </summary>
    public SettlerSystem? SettlerSys { get; private set; }

    /// <summary>
    /// The computer players' side (<see cref="IVillageAi"/>); null = no computer players.
    /// </summary>
    IVillageAi? Ai { get; set; }

    /// <summary>
    /// The sacrifices' side (<see cref="IVillageSacrifices"/>); null = the defaults of S 006634f0 (factor 1.0, flags 0).
    /// </summary>
    public IVillageSacrifices? Sacrifices { get; private set; }

    /// <summary>
    /// The navy's side (<see cref="IVillageNavy"/>); null = no navy.
    /// </summary>
    IVillageNavy? navy;

    GameConfigDef? gameConfig;
    MilitaryConfigDef? militaryConfig;

    /// <summary>
    /// The registry's game configuration (<c>cfg_*</c>); its constructor defaults without one.
    /// </summary>
    public GameConfigDef GameConfig => gameConfig ??= World.Config<GameConfigDef>(BaseKinds.GameConfigKey) ?? new GameConfigDef();

    /// <summary>
    /// The registry's military configuration (<c>mi_*</c>); its constructor defaults without one.
    /// </summary>
    public MilitaryConfigDef MilitaryConfig => militaryConfig ??= World.Config<MilitaryConfigDef>(BaseKinds.MilitaryConfigKey) ?? new MilitaryConfigDef();

    float nextTickTime;
    int nextTickTimeTick = int.MinValue;

    /// <summary>
    /// <c>GameSystem+0x78</c> (<c>nextTickTime</c>, logic-core.md §3.1) during the current tick: the start clock's value plus the
    /// f32 tick interval (<see cref="GameConfig"/> <c>GameSpeed</c>, <c>cfg_setGameSpeed</c>) once for every tick run since the
    /// start, added one at a time in float32 as the original's loop adds it after each tick. The computer players' clock
    /// (<see cref="ComputerPlayerSystem.Now"/>) and the catapults' fire stamp read it.
    /// </summary>
    public float NextTickTime
    {
        get
        {
            if (nextTickTimeTick == int.MinValue || nextTickTimeTick > World.Tick)
            {
                nextTickTime = World.StartClock.NextTickTime;
                nextTickTimeTick = World.BuiltTick + 1;
            }
            float interval = GameConfig.GameSpeed;
            while (nextTickTimeTick < World.Tick)
            {
                nextTickTime += interval;
                nextTickTimeTick++;
            }
            return nextTickTime;
        }
    }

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
    /// (<see cref="UpdateConstructionSite"/>); finished, in this order: the upgrade (<see cref="VillageUpgrades.Update"/>), the
    /// territory updater, the first-occupancy latch, the worker request, the deposit and hunt searches, a mine's resource
    /// search, the settler spawn, the military's countdown, a store's or barracks' stock keeping, the sacrifice (working mode 9,
    /// <see cref="IVillageSacrifices.UpdateBuilding"/>) and the hit points. The type is read after the upgrade, which may have
    /// replaced it.
    /// [decision: closed — a step of the village's tick, one call per building per tick]
    /// </summary>
    void UpdateBuilding(Building b)
    {
        if (b.Construction.IsUnderConstruction)
        {
            UpdateConstructionSite(b, b.Construction);
            return;
        }
        Upgrades.Update(b);
        var d = b.Definition;
        ActivateIfOccupied(b, World.System<MapSystem>());
        if (b.Production.LatchFirstOccupancy(d.Production.WorkerLimit, IsOccupied(b), b.ProductionEnabled)) RequestAllInputs(b);
        UpdateWorkerRequest(b);
        UpdateDepositSearch(b);
        UpdateHuntTargetSearch(b);
        var work = WorkOf(d);
        if (work.IsMine(d)) UpdateResourceSearch(b);
        UpdateSettlerSpawn(b);
        UpdateMilitary(b);
        if (d.Depot || d.Military.Casern) UpdateStockKeeping(b);
        if (work.IsSacrifice) Sacrifices?.UpdateBuilding(b);
        UpdateHitpoints(b);
    }

    /// <summary>
    /// <c>Building::UpdateWorkerRequest</c> S 0055ccd0: the ticker always ticks; when it fires, the worker count differs from the
    /// type's limit and the building has no open order at all, an order for the type's worker good is created.
    /// [decision: closed — a step of Building::Update in the village's tick, one call per building per tick]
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
    /// <c>Building::UpdateDepositSearch</c> S 0055bfb0: below 100 (the signed <c>CMP 0x64; JL</c> at 0055bfba) the counter goes
    /// up; otherwise it goes to 0 and a building of mode 1 or 2 (<see cref="IWorkBehaviour.LinksDeposit"/>) without a linked
    /// deposit, whose product's mining good has deposits, links the nearest free deposit of that good within its working radius
    /// (the area as <c>work.area</c> answers, <see cref="WorkSearch.Deposit"/>).
    /// [decision: closed — a step of Building::Update in the village's tick; the area is work.area's]
    /// </summary>
    void UpdateDepositSearch(Building b)
    {
        if (b.TickCounter < SearchCounterLimit)
        {
            b.TickCounter++;
            return;
        }
        b.TickCounter = 0;
        var d = b.Definition;
        if (!WorkOf(d).LinksDeposit) return;
        if (MiningGoodOf(d) is not { } mining || mining.Definition is not GoodDef { EnableDeposits: true } || b.Deposit.IsValid) return;
        if (ResourceSys is null) return;
        var area = WorkAreas.Of(b, WorkSearch.Deposit, b.Cell, d.Production.WorkingRadius);
        if (ResourceSys.FindNearestFreeDeposit(area.Center, mining, area.Radius) is not { } found) return;
        b.Deposit = found.Id;
        ResourceSys.Reserve(found, b.Id);
    }

    /// <summary>
    /// <c>Building::UpdateHuntTargetSearch</c> S 0055c050, right after the deposit search: at 0 (just wrapped) a hunter (mode 7,
    /// <see cref="IWorkBehaviour.HuntsAnimal"/>) without a linked animal links the nearest huntable animal within its working radius
    /// (the area as <c>work.area</c> answers, <see cref="WorkSearch.Prey"/>); otherwise the counter goes up. The
    /// two searches together run every 51 ticks, first in the 51st update of the finished branch (§3.9).
    /// [decision: closed — a step of Building::Update in the village's tick; the area is work.area's]
    /// </summary>
    void UpdateHuntTargetSearch(Building b)
    {
        if (b.TickCounter != 0)
        {
            b.TickCounter++;
            return;
        }
        var d = b.Definition;
        if (!WorkOf(d).HuntsAnimal || b.Animal.IsValid) return;
        if (ResourceSys is null) return;
        var area = WorkAreas.Of(b, WorkSearch.Prey, b.Cell, d.Production.WorkingRadius);
        if (ResourceSys.FindNearestHuntableAnimal(b.Owner, OwnerTribe(b), area.Center, area.Radius) is not { } found) return;
        b.Animal = found.Id;
        ResourceSys.LinkHunter(found, b.Id);
    }

    /// <summary>
    /// <c>Building::UpdateResourceSearch</c> S 0055ded0 (mines): its own counter, 101 ticks (below 100 it goes up, the signed
    /// <c>CMP 0x64; JL</c> at 0055df09); with a worker, no linked cell, a
    /// product and not a catapult the nearest cell of the product's mining good within the working radius (the area as
    /// <c>work.area</c> answers, <see cref="WorkSearch.MineCell"/>) is linked; when none
    /// is found, production is on and the productivity is below 0.5, <c>!No resources found.</c> (category 3) is posted or
    /// refreshed at the building.
    /// [decision: closed — a step of Building::Update in the village's tick; the area is work.area's]
    /// </summary>
    void UpdateResourceSearch(Building b)
    {
        if (b.ResourceSearchCounter < SearchCounterLimit)
        {
            b.ResourceSearchCounter++;
            return;
        }
        b.ResourceSearchCounter = 0;
        var d = b.Definition;
        if (b.WorkerCount < 1 || !b.FieldConnection.IsNone || d.Production.Product.Good is null || d.Military.Catapult) return;
        var cell = MapPos.None;
        if (MiningGoodOf(d) is { Id: var type })
        {
            var area = WorkAreas.Of(b, WorkSearch.MineCell, b.Cell, d.Production.WorkingRadius);
            cell = World.System<MapSystem>().FindNearestResourceCell(area.Center, type, area.Radius);
        }
        if (!cell.IsNone)
        {
            b.FieldConnection = cell;
            return;
        }
        // PlayerMessages_FindNearForPlayer S 005c01b0 (type, key and cell, the argument not compared), then
        // Timer_ResetTo600AndRegister S 005c0230 or PlayerMessages_SendToPlayer S 005c00e0: one row per mine, refreshed every 101
        // ticks; GetProductivity S 005373b0 answers -1 for a mine without an entry
        if (b.ProductionEnabled && Productivity.Get(Unique(b)) < ProductivityTable.StartValue)
            World.Emit(new MessagePosted(b.Owner, "!No resources found.", 3, b.Cell) { Args = new[] { b.Definition.Name }, Refresh = true, MatchKeyOnly = true });
    }

    static RegistryEntry? MiningGoodOf(BuildingDef d) =>
        d.Production.Product.Good?.Entry?.Definition is GoodDef product ? product.MiningGood?.Entry : null;

    /// <summary>
    /// <c>SettlerSpawn::Update</c> S 00564780: the spawn cooldown down to 0, the healing timer of stored soldiers +2 and, past the
    /// regeneration rate, their remembered values healed (<see cref="HealStoredSoldiers"/>).
    /// [decision: closed — a step of Building::Update in the village's tick, one call per building per tick]
    /// </summary>
    void UpdateSettlerSpawn(Building b)
    {
        if (b.SpawnCooldown > 0) b.SpawnCooldown--;
        b.RegenTimer += 2;
        HealStoredSoldiers(b);
    }

    /// <summary>
    /// <c>Military::Update</c> S 005609b0 (§3.5): the military's upkeep (<see cref="Garrisons.UpdateBuilding"/>); without a
    /// military only the destroy countdown: a headquarters type skips it; a countdown above 0 goes down by one.
    /// [decision: closed — a step of Building::Update in the village's tick; the military's upkeep is Garrisons.UpdateBuilding]
    /// </summary>
    void UpdateMilitary(Building b)
    {
        if (MilitarySys is { } military)
        {
            military.Garrisons.UpdateBuilding(b);
            return;
        }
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
    /// <c>Hitpoints::Update</c> S 0055b910 (read 2026-10-16): when <c>tick − lastRegenTick &gt;= mi_setRegenerationRate</c> and the
    /// hit points are below the type's <c>health</c>, <c>lastRegenTick = tick</c>; then, unless a cinematic runs
    /// (<c>GameSystem+0xec</c>, <see cref="IVillageSacrifices.CinematicActive"/>), one hit point more and the change handler.
    /// During a cinematic the timer so restarts without the point.
    /// [decision: closed — a step of Building::Update in the village's tick, one call per building per tick]
    /// </summary>
    void UpdateHitpoints(Building b)
    {
        int health = b.Definition.Health;
        if (World.Tick - b.LastRegenTick < MilitaryConfig.RegenerationRate || b.Hitpoints >= health) return;
        b.LastRegenTick = World.Tick;
        if (Sacrifices?.CinematicActive == true) return;
        b.Hitpoints++;
        OnHitpointsChanged(b);
    }

    /// <summary>
    /// <c>Hitpoints::ApplyDamage</c> S 0055b970 (the catapult's hit): the points subtracted, then the change handler.
    /// </summary>
    public void ApplyBuildingDamage(Building b, int damage)
    {
        b.Hitpoints -= damage;
        OnHitpointsChanged(b);
    }

    /// <summary>
    /// <c>Hitpoints::OnChanged</c> S 0055b8b0: the input requests rebalanced when production is on (<c>AdjustInputRequest</c>
    /// S 00565620), the input stock clamped for a type that is not a depot (<c>ClampStockToLimit</c> S 0055b090), and the
    /// building removed below 1 hit point.
    /// [decision: closed — the change handler of ApplyBuildingDamage and the regeneration; a mod changes hit points through ApplyBuildingDamage]
    /// </summary>
    internal void OnHitpointsChanged(Building b)
    {
        FitInputsToLimit(b);
        World.Emit(new HitpointsChanged(b.Id, b.Hitpoints, b.HitpointRatio));
        if (b.Hitpoints < 1) RemoveBuilding(b, true);
    }

    /// <summary>
    /// The first half of <c>Hitpoints::OnChanged</c> S 0055b8b0: the input requests rebalanced when production is on (through
    /// the building's production cycle, <see cref="IProductionCycle.RebalanceInputs"/>), the input stock clamped for a type that
    /// is not a depot, both to the hit-point-scaled stock limit.
    /// [decision: closed — a step of the hit points' change handler and of ChangeType]
    /// </summary>
    internal void FitInputsToLimit(Building b)
    {
        var d = b.Definition;
        if (b.ProductionEnabled) CycleOf(b).RebalanceInputs(ProductionOf(b));
        if (!d.Depot) b.InputStock.ClampEntriesTo(ProductionRules.HpScaledStockLimit(d, b.Hitpoints));
    }

    /// <summary>
    /// A player message (<c>PlayerMessages::Post</c>; <c>refresh</c>: the "post or refresh" variant) with the building type's
    /// name as its argument, at the building's anchor.
    /// </summary>
    public void PostMessage(int player, string key, int category, Building b, bool refresh = false) =>
        World.Emit(new MessagePosted(player, key, category, b.Cell) { Args = new[] { b.Definition.Name }, Refresh = refresh });

    public TribeDef? OwnerTribeDef(Building b) =>
        PlayerTable.IsSlot(b.Owner) ? World.System<PlayerTable>()[b.Owner].Tribe?.Definition as TribeDef : b.Tribe?.Definition as TribeDef;

    public RegistryEntry? OwnerTribe(Building b) => PlayerTable.IsSlot(b.Owner) ? World.System<PlayerTable>()[b.Owner].Tribe : b.Tribe;

    public static ulong Unique(Building b) => unchecked((ulong)b.Id.Value);

    public ProductivityTable Productivity => World.System<StatisticsSystem>().Productivity;
}
