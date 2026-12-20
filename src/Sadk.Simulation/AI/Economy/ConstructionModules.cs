using Core.Game.AI.Construction;
using Core.Game.AI.Save;
using Core.Game.Map;
using Core.Game.Navy;
using Core.Game.Sacrifices;
using Core.Game.Village;
using Sadk.Engine.Simulation;

namespace Core.Game.AI.Economy;

/// <summary>
/// <c>NAI::ForesterConstruction</c> (ai-player.md §3.9; <c>Update</c> S 005a41d0, read 2026-10-16): one cell per update, its
/// foresters switched by the cell's wood, or a forester requested. As an order owner (IOrderOwner face vtable S 007ea750) its
/// id is 4 (<c>Generic_ReturnConst4</c> S 004f2810) and both callbacks only drop its order (S 005a5850).
/// </summary>
public sealed class ForesterConstruction
{
    readonly AiPlayer player;

    internal ForesterConstruction(AiPlayer player) => this.player = player;

    public bool Active { get; private set; }

    /// <summary>
    /// +0x10: the request.
    /// </summary>
    public ConstructionOrder Order { get; } = new();

    /// <summary>
    /// +0x3c: the index of the next cell (creation order).
    /// </summary>
    public uint CellCursor { get; private set; }

    /// <summary>
    /// +0x40: the tribe's forester, the first building whose planting deposit's good has the <see cref="AiGoodRolesDef.Timber"/>
    /// role (S 0059f6f0); −1 for none. Not saved.
    /// </summary>
    public int ForesterType { get; private set; } = -1;


    public ConstructionOrder Request => Order;

    /// <summary>
    /// <c>ForesterConstruction::Activate</c> S 005a4010.
    /// [decision: closed — the player's activation, deactivation and load call it in the original's order (AiPlayer.Activate, Deactivate, Load)]
    /// </summary>
    internal void Activate()
    {
        ResolveType();
        Active = true;
    }

    /// <summary>
    /// <c>AiTribe_FindBuildingPlantingResourceCD6EC133</c>, from <c>Activate</c> and from <c>Load</c> S 005a4080 (not saved).
    /// [decision: closed — the player's activation, deactivation and load call it in the original's order (AiPlayer.Activate, Deactivate, Load)]
    /// </summary>
    void ResolveType() => ForesterType = player.Tribe is { } t ? EconomyTribe.FindPlanterOf(player.Data, t, AiRoleNames.Timber) : -1;

    /// <summary>
    /// The thresholds of S 005a41d0: 10 when the stock of the forester's frame good and its input together reach 40, else 40
    /// (<c>((39 &lt; sum) - 1 &amp; 0x1e) + 10</c>; the profile's <see cref="Sadk.Engine.Content.AiLimitsSection.ForesterLowAmount"/>,
    /// <see cref="Sadk.Engine.Content.AiLimitsSection.ForesterStock"/>, <see cref="Sadk.Engine.Content.AiLimitsSection.ForesterHighAmount"/>).
    /// </summary>
    public static int Threshold(Sadk.Engine.Content.AiLimitsSection limits, int stockSum) => stockSum >= limits.ForesterStock ? limits.ForesterLowAmount : limits.ForesterHighAmount;

    /// <summary>
    /// S 005a41d0: with no order pending, a forester type and <c>forestingEnabled</c>, and at least one cell: the cursor wraps
    /// to 0 past the last cell; <c>P</c> = the forester's first frame-cost good (<c>BuildingProperty</c> +0x58), <c>Q</c> =
    /// the first input of <c>P</c>; the threshold from the player's (first) stock of both (<see cref="Threshold"/>);
    /// <c>A</c> = the cell's amount of <c>Q</c> (<see cref="CellSystem.GetResourceAmountForCell"/>). A cell with foresters (its
    /// consumer list) has every finished one switched off when <c>A</c> is above the threshold and on otherwise (only when its
    /// state differs); a cell without one, with <c>A</c> below the threshold and a production of <c>P</c>, gets a forester
    /// request by cell, priority 50 (<see cref="Sadk.Engine.Content.AiOrdersSection.ForesterPriority"/>). The cursor then advances. [deviation: crash] S 005a41d0: the original reads the cost lists
    /// unchecked; an empty one ends the update here.
    /// </summary>
    public void Update()
    {
        if (Order.IsValid || ForesterType == -1 || !player.ForestingEnabled) return;
        var cells = player.Cells.All;
        if (cells.Count == 0) return;
        if (CellCursor >= (uint)cells.Count) CellCursor = 0;
        var cell = cells[(int)CellCursor];
        var forester = player.Data.Building(ForesterType);
        if (forester is null || forester.Construction.FrameCost.Count == 0) return;
        int planted = AiData.IdOf(forester.Construction.FrameCost[0].Good);
        var pg = player.Data.Good(planted);
        if (pg is null || pg.Costs.Count == 0) return;
        int product = AiData.IdOf(pg.Costs[0].Good);
        int threshold = Threshold(player.Limits, player.Stock(planted) + player.Stock(product));
        int amount = player.Cells.GetResourceAmountForCell(cell, product);
        if (cell.Consumers.Count == 0)
        {
            if (amount < threshold && cell.CountObjectsOfType(planted) != 0) Order.SetCell(ForesterType, cell.Pos, player.Orders.ForesterPriority, player.Now);
        }
        else
        {
            foreach (var b in cell.Consumers.ToList())
            {
                if (b.Village is not { Finished: true } v) continue;
                bool on = !(threshold < amount);
                if (v.Production.Enabled != on) player.Village.SetProductionEnabled(v, on);
            }
        }
        CellCursor++;
    }

    public void OnPlaced(MapPos pos) => Order.Invalidate();

    public void OnOrderFinished(bool couldNotAfford) => Order.Invalidate();

    /// <summary>
    /// <c>ForesterConstruction::Store</c> S 005a4030: the tag <c>AI ForesterConstruction</c> v0, active, the order, the cell cursor
    /// (u32).
    /// [decision: closed — the computer player's save, written and read whole by its system in the original's section order; a mod keeps its own state in its own saved fields]
    /// </summary>
    internal void Save(SaveWriter w)
    {
        w.Section("AI ForesterConstruction", 0);
        w.Bool(Active);
        AiSave.Order(w, Order);
        w.UInt32(CellCursor);
    }

    /// <summary>
    /// <c>ForesterConstruction::Load</c> S 005a4080: the fields of <see cref="Save"/>, then the forester type looked up again.
    /// [decision: closed — the computer player's save, written and read whole by its system in the original's section order; a mod keeps its own state in its own saved fields]
    /// </summary>
    internal void Load(SaveReader r)
    {
        r.Section("AI ForesterConstruction", 0);
        Active = r.Bool();
        AiSave.Order(r, Order);
        CellCursor = r.UInt32();
        ResolveType();
    }
}

/// <summary>
/// <c>NAI::ShipConstruction</c> (ai-player.md §3.9; <c>Update</c> S 005a5d00, read 2026-10-16): a shipyard next to a harbour
/// whose continent has more usable sea routes than own ships. As an order owner (IOrderOwner face vtable S 007ea7d8) its id
/// is 7 (<c>Generic_ReturnConst7</c> S 004f1c40); a placement drops its order (S 005a5850), a failed order also marks the cell
/// at the order position full for the ship good (S 005a59d0).
/// </summary>
public sealed class ShipConstruction
{
    readonly AiPlayer player;

    internal ShipConstruction(AiPlayer player) => this.player = player;

    public bool Active { get; private set; }

    /// <summary>
    /// +0x10: the request.
    /// </summary>
    public ConstructionOrder Order { get; } = new();

    /// <summary>
    /// +0x3c: the tribe's shipyard (<see cref="EconomyTribe.FindBuildingWithRole"/>, <see cref="AiRoleNames.Shipyard"/>), −1 for none. Not saved.
    /// </summary>
    public int ShipyardType { get; private set; } = -1;

    /// <summary>
    /// The good with the <see cref="AiGoodRolesDef.Ship"/> role (the literal 0x1d66b4ae of the original), −1 for none.
    /// </summary>
    public int ShipGood { get; private set; } = -1;


    public ConstructionOrder Request => Order;

    /// <summary>
    /// <c>ShipConstruction::Activate</c> S 005a5830.
    /// [decision: closed — the player's activation, deactivation and load call it in the original's order (AiPlayer.Activate, Deactivate, Load)]
    /// </summary>
    internal void Activate()
    {
        ResolveTypes();
        Active = true;
    }

    /// <summary>
    /// <c>AiTribe_FindBuildingWithSizeBit10</c> and the ship good, from <c>Activate</c> and from <c>Load</c> S 005a58a0 (not
    /// saved).
    /// [decision: closed — the player's activation, deactivation and load call it in the original's order (AiPlayer.Activate, Deactivate, Load)]
    /// </summary>
    void ResolveTypes()
    {
        ShipyardType = player.Tribe is { } t ? EconomyTribe.FindBuildingWithRole(player.Data, t, AiRoleNames.Shipyard) : -1;
        ShipGood = EconomyTribe.FirstGoodWithRole(player.World.Registry, AiRoleNames.Ship);
    }

    /// <summary>
    /// <c>ShipConstruction::Store</c> S 005a5860: the tag <c>AI ShipConstruction</c> v0, active, the order.
    /// [decision: closed — the computer player's save, written and read whole by its system in the original's section order; a mod keeps its own state in its own saved fields]
    /// </summary>
    internal void Save(SaveWriter w)
    {
        w.Section("AI ShipConstruction", 0);
        w.Bool(Active);
        AiSave.Order(w, Order);
    }

    /// <summary>
    /// <c>ShipConstruction::Load</c> S 005a58a0: active, the order, then the shipyard looked up again.
    /// [decision: closed — the computer player's save, written and read whole by its system in the original's section order; a mod keeps its own state in its own saved fields]
    /// </summary>
    internal void Load(SaveReader r)
    {
        r.Section("AI ShipConstruction", 0);
        Active = r.Bool();
        AiSave.Order(r, Order);
        ResolveTypes();
    }

    /// <summary>
    /// S 005a5d00 (every 673 ticks): with no order pending and <c>shipConstructionEnabled</c>, over the cells (creation order)
    /// and each cell's harbours (list order): the AI cell at the harbour flag's position, unless it is marked full for the ship
    /// good; when the usable sea routes on the harbour's continent (<see cref="CountSeaRoutesOnContinent"/>) outnumber the own
    /// ships there (<see cref="CountOwnShipsOnContinent"/>) and the cell has no free production of the ship good: a request by
    /// position (the harbour flag, radius 16, <see cref="Sadk.Engine.Content.AiOrdersSection.ShipyardRadius"/>) for the shipyard, priority 10
    /// (<see cref="Sadk.Engine.Content.AiOrdersSection.ShipyardPriority"/>), and the update ends. [deviation: crash] S 005a5d00:
    /// the original reads the AI cell at the flag unchecked; a flag outside every AI cell is skipped here.
    /// </summary>
    public void Update()
    {
        if (Order.IsValid || !player.ShipConstructionEnabled) return;
        foreach (var cell in player.Cells.All)
            foreach (var h in cell.Harbors.ToList())
            {
                var at = player.Cells.At(GridPos.CellOf(h.Cell));
                if (at is null || at.IsFull(ShipGood)) continue;
                int routes = CountSeaRoutesOnContinent(h.ContinentId);
                int ships = CountOwnShipsOnContinent(h.ContinentId);
                if (ships < routes && !at.HasFreeProductionOfType(ShipGood))
                {
                    Order.SetRing(ShipyardType, h.Cell, player.Orders.ShipyardRadius, player.Orders.ShipyardPriority, player.Now);
                    return;
                }
            }
    }

    /// <summary>
    /// <c>ShipConstruction::CountSeaRoutesOnContinent</c> S 005a5b50: the navy's routes (list order) with a harbour at both
    /// ends, neither end cell a forbidden harbour position of the AI player (§2.5), an end harbour owned by the player, and
    /// the first path cell on the continent.
    /// </summary>
    public int CountSeaRoutesOnContinent(int continent)
    {
        if (!player.World.TryGetSystem<NavySystem>(out var navy)) return 0;
        var map = player.Map;
        int count = 0;
        foreach (var r in navy.Routes)
        {
            if (!r.Linked || r.Path.Count == 0) continue;
            if (player.ForbiddenHarborPositions.Contains(r.Path[0]) || player.ForbiddenHarborPositions.Contains(r.Path[^1])) continue;
            if (!OwnsHarbour(navy, r.HarbourA) && !OwnsHarbour(navy, r.HarbourB)) continue;
            if (map.InMap(r.Path[0]) && map.ContinentAt(r.Path[0]) == continent) count++;
        }
        return count;
    }

    bool OwnsHarbour(NavySystem navy, EntityId id)
    {
        var harbours = navy.Harbours;
        for (int i = 0; i < harbours.Count; i++)
            if (harbours[i].Id == id) return harbours[i].Owner == player.Slot;
        return false;
    }

    /// <summary>
    /// <c>ShipConstruction::CountOwnShipsOnContinent</c> S 005a5a80: the navy's ships of the player whose cell lies on the
    /// continent.
    /// </summary>
    public int CountOwnShipsOnContinent(int continent)
    {
        if (!player.World.TryGetSystem<NavySystem>(out var navy)) return 0;
        var map = player.Map;
        return navy.Ships.Count(s => s.Owner == player.Slot && map.InMap(s.Cell) && map.ContinentAt(s.Cell) == continent);
    }

    public void OnPlaced(MapPos pos) => Order.Invalidate();

    /// <summary>
    /// S 005a59d0: with "no place" (not <paramref name="couldNotAfford"/>), the AI cell at the order's map position is marked
    /// full for the ship good; the order is dropped.
    /// </summary>
    public void OnOrderFinished(bool couldNotAfford)
    {
        if (!couldNotAfford && player.Cells.At(GridPos.CellOf(Order.Pos)) is { } cell) cell.MarkFull(ShipGood, player.Now);
        Order.Invalidate();
    }
}

/// <summary>
/// <c>NAI::ConstructionHunter</c> (ai-player.md §7, end): constructed, activated (its hunter type looked up, S 005a5ec0),
/// registered as an order owner with id 8 (S 005a6030), saved and loaded, but never updated: nothing writes its order, so it
/// never offers a request. Its callback (S 005a60c0, both slots) halves the player's low-res resource annotation at the order
/// position and drops the order; with no request it can never run, and the annotation is the expansion's, so only the drop is
/// kept here.
/// </summary>
public sealed class ConstructionHunter
{
    readonly AiPlayer player;

    internal ConstructionHunter(AiPlayer player) => this.player = player;

    public bool Active { get; private set; }

    public ConstructionOrder Order { get; } = new();

    /// <summary>
    /// +0x3c: the saved u32 (struct name "request priority"); nothing but the ctor writes it.
    /// </summary>
    public uint RequestPriority { get; private set; }

    /// <summary>
    /// +0x40: the tribe's hunter (<see cref="EconomyTribe.FindBuildingWithRole"/>, <see cref="AiRoleNames.Hunter"/>). Not saved.
    /// </summary>
    public int HunterType { get; private set; } = -1;


    public ConstructionOrder Request => Order;

    internal void Activate()
    {
        HunterType = player.Tribe is { } t ? EconomyTribe.FindBuildingWithRole(player.Data, t, AiRoleNames.Hunter) : -1;
        Active = true;
    }

    /// <summary>
    /// <c>ConstructionHunter::Store</c> S 005a5f10: the tag <c>AI ConstructionHunter</c> v0, active, the order, the u32 at +0x3c.
    /// [decision: closed — the computer player's save, written and read whole by its system in the original's section order; a mod keeps its own state in its own saved fields]
    /// </summary>
    internal void Save(SaveWriter w)
    {
        w.Section("AI ConstructionHunter", 0);
        w.Bool(Active);
        AiSave.Order(w, Order);
        w.UInt32(RequestPriority);
    }

    /// <summary>
    /// <c>ConstructionHunter::Load</c> S 005a5f60: the fields of <see cref="Save"/>, then +0x40 looked up again
    /// (<c>AiTribe_FindProducerWithWorkingMode7</c> S 0059f5f0).
    /// [decision: closed — the computer player's save, written and read whole by its system in the original's section order; a mod keeps its own state in its own saved fields]
    /// </summary>
    internal void Load(SaveReader r)
    {
        r.Section("AI ConstructionHunter", 0);
        Active = r.Bool();
        AiSave.Order(r, Order);
        RequestPriority = r.UInt32();
        HunterType = player.Tribe is { } t ? EconomyTribe.FindBuildingWithRole(player.Data, t, AiRoleNames.Hunter) : -1;
    }

    public void OnPlaced(MapPos pos) => Order.Invalidate();

    public void OnOrderFinished(bool couldNotAfford) => Order.Invalidate();
}

/// <summary>
/// The sacrifice site planner (<c>AI ConstructionSacrificeSite</c>; ai-player.md §3.15): its state is only the saved active
/// byte and the tribe's sacrifice good (S 005a1d10, not saved). Its update (S 005a1e30, every 389 ticks) adds the need for a
/// sacrifice building; the sacrifices themselves are the sacrifice manager's (<see cref="Sacrifices.AiSacrificeManager"/>).
/// </summary>
public sealed class SacrificeSitePlanner
{
    readonly AiPlayer player;

    internal SacrificeSitePlanner(AiPlayer player) => this.player = player;

    public bool Active { get; private set; }

    /// <summary>
    /// +0x08: the slot-0 product of the tribe's first working-mode-9 building (<c>AiTribe_GetGoodOfWorkingMode9Building</c>
    /// S 0059f670), −1 for none.
    /// </summary>
    public int SacrificeGood { get; private set; } = -1;

    /// <summary>
    /// <c>AiSacrificeSite_Activate</c> S 005a1d10.
    /// [decision: closed — the player's activation, deactivation and load call it in the original's order (AiPlayer.Activate, Deactivate, Load)]
    /// </summary>
    internal void Activate()
    {
        SacrificeGood = player.Tribe is { } t ? EconomyTribe.SacrificeGood(player.Data, t) : -1;
        Active = true;
    }

    /// <summary>
    /// <c>SacrificeSitePlanner::Store</c> S 005a1d30: the tag <c>AI ConstructionSacrificeSite</c> v1, active.
    /// [decision: closed — the computer player's save, written and read whole by its system in the original's section order; a mod keeps its own state in its own saved fields]
    /// </summary>
    internal void Save(SaveWriter w)
    {
        w.Section("AI ConstructionSacrificeSite", 1);
        w.Bool(Active);
    }

    /// <summary>
    /// <c>SacrificeSitePlanner::Load</c> S 005a1d60: active, then the good looked up again (the version is not read).
    /// [decision: closed — the computer player's save, written and read whole by its system in the original's section order; a mod keeps its own state in its own saved fields]
    /// </summary>
    internal void Load(SaveReader r)
    {
        r.Section("AI ConstructionSacrificeSite");
        Active = r.Bool();
        SacrificeGood = player.Tribe is { } t ? EconomyTribe.SacrificeGood(player.Data, t) : -1;
    }

    /// <summary>
    /// <c>SacrificeSitePlanner::Update</c> S 005a1e30 (every 389 ticks; the saved active byte is not read): with the tribe's
    /// sacrifice good <c>T</c> set or the player's <c>sacrificesEnabled</c>, need creation at stage 4, a tool stock of at least
    /// 10 (<c>NAI_IsCountBelow10</c> S 00582f00) and the game time past the profile's <c>sacrificesStartTime</c> (default
    /// FLT_MAX: never): when the needs of <c>T</c> equal its productions (<see cref="AiPlayer.CountProductionsOfType"/>), are
    /// fewer than the profile's <c>sacrificesLimit</c> and no own sacrifice building is idle (<see cref="HasNoIdleBuilding"/>),
    /// a need of <c>T</c> attached to the first depot of the first AI cell (<see cref="AiPlayer.AddNeedAtFirstDepot"/>); the
    /// construction pipeline builds it. [deviation: crash] S 005a1e30: without a profile, or with the switch on and no sacrifice
    /// good (<c>Player::AddNeed</c> S 005841e0 reads the property of good −1 unchecked), the original faults; nothing here.
    /// </summary>
    public void Update()
    {
        if (SacrificeGood == -1 && !player.SacrificesEnabled) return;
        if (player.NeedCreation.Stage != 4 || player.Stock(player.ToolGood) < 10) return;
        if (player.Profile is not { } profile || !(profile.Sacrifices.StartTime < player.Now)) return;
        if (SacrificeGood == -1) return;
        int needs = player.CountNeedsOfType(SacrificeGood);
        if (needs != player.CountProductionsOfType(SacrificeGood) || needs >= profile.Sacrifices.Limit || !HasNoIdleBuilding()) return;
        player.AddNeedAtFirstDepot(SacrificeGood);
    }

    /// <summary>
    /// <c>SacrificeSitePlanner::HasNoIdleSacrificeBuilding</c> S 005a1da0: no sacrifice building of the player (the village's
    /// list) is occupied (<see cref="VillageSystem.IsOccupied"/>) and ready (state 2).
    /// </summary>
    public bool HasNoIdleBuilding()
    {
        int me = player.GamePlayer.Index;
        foreach (var b in player.Village.SacrificeBuildings)
            if (b.Owner == me && player.Village.IsOccupied(b) && b.Sacrifice.State == VillageSacrifice.Ready) return false;
        return true;
    }
}
