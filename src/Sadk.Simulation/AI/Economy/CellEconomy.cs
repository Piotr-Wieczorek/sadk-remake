using Core.Game.AI.Construction;
using Core.Game.AI.Save;
using Sadk.Engine.Content;
using Sadk.Engine.Simulation;

namespace Core.Game.AI.Economy;

/// <summary>
/// <c>NAI::CellDepotCreation</c> (ctor S 0059e3d0; ai-player.md §3.2): orders the tribe's plain depot type into the cell that
/// has waited longest without one. As an order owner (IOrderOwner face vtable S 007ea58c) its id is 1
/// (<c>Generic_ReturnTrue</c> S 00416490 in slot 3) and both callbacks only drop its order
/// (<c>NAI_OrderOwnerFace_InvalidateOrder_0C</c> S 005a5850).
/// </summary>
public sealed class CellDepotCreation
{
    readonly CellSystem cells;

    internal CellDepotCreation(CellSystem cells) => this.cells = cells;

    /// <summary>
    /// +0x0c.
    /// </summary>
    public bool Active { get; private set; }

    /// <summary>
    /// +0x10: the request.
    /// </summary>
    public ConstructionOrder Order { get; } = new();

    /// <summary>
    /// +0x3c: the tribe's plain depot type (<see cref="EconomyTribe.FindBuildingWithRole"/>, <see cref="AiRoleNames.PlainDepot"/>), −1 for none. Not saved: looked up again
    /// by <c>Activate</c>.
    /// </summary>
    public int DepotType { get; private set; } = -1;


    public ConstructionOrder Request => Order;

    /// <summary>
    /// <c>CellDepotCreation::Activate</c> S 0059e300.
    /// [decision: closed — the player's activation, deactivation and load call it in the original's order (AiPlayer.Activate, Deactivate, Load)]
    /// </summary>
    internal void Activate()
    {
        ResolveDepotType();
        Active = true;
    }

    /// <summary>
    /// <c>AiTribe_FindPlainDepotBuilding</c>, from <c>Activate</c> and from <c>Load</c> S 0059e380 (the type is not saved).
    /// [decision: closed — the player's activation, deactivation and load call it in the original's order (AiPlayer.Activate, Deactivate, Load)]
    /// </summary>
    void ResolveDepotType() => DepotType = cells.Player.Tribe is { } t ? EconomyTribe.FindBuildingWithRole(cells.Player.Data, t, AiRoleNames.PlainDepot) : -1;

    /// <summary>
    /// <c>CellDepotCreation::Update</c> S 0059e4c0: only while no order is pending. Among the cells (creation order) whose
    /// no-depot trigger is armed and whose demolish trigger is off, the one with the earliest trigger time strictly before
    /// now (the best starts at now; strict, so the first of equal times wins) gets a request by cell for the depot type,
    /// priority 15 (<see cref="Sadk.Engine.Content.AiOrdersSection.DepotPriority"/>), and its no-depot trigger's clock restarts (<c>Trigger::ResetStartTime</c> S 005a7980: the start time only).
    /// The original requests type −1 when the tribe has no plain depot, which is no request.
    /// </summary>
    public void Update()
    {
        if (Order.IsValid) return;
        float now = cells.Player.Now, earliest = now;
        AiCell? best = null;
        foreach (var c in cells.All)
            if (c.NoDepotTrigger.Active && !c.DemolishTrigger.Active && c.NoDepotTrigger.StartTime < earliest)
            {
                earliest = c.NoDepotTrigger.StartTime;
                best = c;
            }
        if (best is null) return;
        Order.SetCell(DepotType, best.Pos, cells.Player.Orders.DepotPriority, now);
        best.NoDepotTrigger.StartTime = now;
    }

    public void OnPlaced(MapPos pos) => Order.Invalidate();

    public void OnOrderFinished(bool couldNotAfford) => Order.Invalidate();

    /// <summary>
    /// <c>CellDepotCreation::Store</c> S 0059e340: the tag <c>Ai CellDepotCreation</c> v0, active, the order.
    /// [decision: closed — the computer player's save, written and read whole by its system in the original's section order; a mod keeps its own state in its own saved fields]
    /// </summary>
    internal void Save(SaveWriter w)
    {
        w.Section("Ai CellDepotCreation", 0);
        w.Bool(Active);
        AiSave.Order(w, Order);
    }

    /// <summary>
    /// <c>CellDepotCreation::Load</c> S 0059e380: active, the order, then the depot type looked up again.
    /// [decision: closed — the computer player's save, written and read whole by its system in the original's section order; a mod keeps its own state in its own saved fields]
    /// </summary>
    internal void Load(SaveReader r)
    {
        r.Section("Ai CellDepotCreation", 0);
        Active = r.Bool();
        AiSave.Order(r, Order);
        ResolveDepotType();
    }
}

/// <summary>
/// <c>NAI::CellClearing</c> (ctor S 0059d760; ai-player.md §3.2): sweeps the AI-cell positions row by row and orders the
/// tribe's stone gatherer or woodcutter into a cell whose resource objects outnumber its producers. As an order owner
/// (IOrderOwner face vtable S 007ea510) its id is 6 (<c>Generic_ReturnConst6</c> S 004f23f0) and both callbacks only drop its
/// order (<c>Generic_ResetOrderAt24</c> S 0059d620).
/// </summary>
public sealed class CellClearing
{
    readonly CellSystem cells;

    internal CellClearing(CellSystem cells) => this.cells = cells;

    /// <summary>
    /// +0x0c.
    /// </summary>
    public bool Active { get; private set; }

    /// <summary>
    /// +0x10: the cursor over the AI-cell positions of the map.
    /// </summary>
    public MinMaxCellIterator Cursor { get; } = new();

    /// <summary>
    /// +0x28: the request.
    /// </summary>
    public ConstructionOrder Order { get; } = new();

    /// <summary>
    /// +0x54: set by the ctor and by <c>Activate</c>; nothing clears it.
    /// </summary>
    public bool Enabled { get; private set; } = true;

    /// <summary>
    /// +0x58 / +0x5c: the tribe's woodcutter (A) and stone gatherer (B): the first working-mode-1 producers whose product's
    /// mining good has the <see cref="AiGoodRolesDef.Timber"/> resp. <see cref="AiGoodRolesDef.Stone"/> role
    /// (S 0059f9d0, S 0059fa60). Not saved.
    /// </summary>
    public int ProducerA { get; private set; } = -1;

    /// <inheritdoc cref="ProducerA"/>
    public int ProducerB { get; private set; } = -1;


    public ConstructionOrder Request => Order;

    /// <summary>
    /// <c>CellClearing::Activate</c> S 0059d490: the cursor reset (<c>AiCellPair_Reset</c> S 005a7e70), the producers looked up,
    /// enabled and active.
    /// [decision: closed — the player's activation, deactivation and load call it in the original's order (AiPlayer.Activate, Deactivate, Load)]
    /// </summary>
    internal void Activate()
    {
        var player = cells.Player;
        Cursor.Init(player.Map.Width, player.Map.Height);
        ResolveProducers();
        Enabled = true;
        Active = true;
    }

    /// <summary>
    /// The two producer lookups of <c>Activate</c>, also run by <c>Load</c> S 0059d680 (the types are not saved).
    /// [decision: closed — the player's activation, deactivation and load call it in the original's order (AiPlayer.Activate, Deactivate, Load)]
    /// </summary>
    void ResolveProducers()
    {
        var player = cells.Player;
        if (player.Tribe is not { } t) return;
        ProducerA = EconomyTribe.FindProducerOfResource(player.Data, t, AiRoleNames.Gatherer, AiRoleNames.Timber);
        ProducerB = EconomyTribe.FindProducerOfResource(player.Data, t, AiRoleNames.Gatherer, AiRoleNames.Stone);
    }

    /// <summary>
    /// <c>CellClearing::Update</c> S 0059d500: only with no order pending, <see cref="Enabled"/>, <c>expansionEnabled</c> and a
    /// tool stock of at least 10 (<c>NAI_IsCountBelow10</c> S 00582f00, <see cref="Sadk.Engine.Content.AiLimitsSection.ToolStock"/>). The cursor advances (so a gated call does not move
    /// it); at a position with an AI cell, with <c>n</c> = the cell's productions of the producer's slot-0 product and
    /// <c>A</c> = the cell's amount of that product's mining good (<see cref="CellSystem.GetResourceAmountForCell"/>):
    /// <code><![CDATA[
    /// B: n < 2 and A > 5n      -> request B by cell, priority 10, and stop
    /// A: n < 2 and A > 5n + 5  -> request A by cell, priority 10
    /// ]]></code>
    /// with 2, 5, 5 and 10 the profile's (<see cref="Sadk.Engine.Content.AiLimitsSection.ClearingProducers"/>,
    /// <see cref="Sadk.Engine.Content.AiLimitsSection.ClearingAmountPerProducer"/>, <see cref="Sadk.Engine.Content.AiLimitsSection.ClearingTimberExtra"/>,
    /// <see cref="Sadk.Engine.Content.AiOrdersSection.ClearingPriority"/>).
    /// </summary>
    public void Update()
    {
        var player = cells.Player;
        if (Order.IsValid || !Enabled || !player.ExpansionEnabled || player.Stock(player.ToolGood) < player.Limits.ToolStock) return;
        Cursor.Advance();
        if (cells.At(Cursor.Pos) is not { } cell) return;
        if (Wants(cell, ProducerB, 0))
        {
            Order.SetCell(ProducerB, Cursor.Pos, player.Orders.ClearingPriority, player.Now);
            return;
        }
        if (Wants(cell, ProducerA, player.Limits.ClearingTimberExtra)) Order.SetCell(ProducerA, Cursor.Pos, player.Orders.ClearingPriority, player.Now);
    }

    bool Wants(AiCell cell, int producer, int extra)
    {
        if (producer == -1 || cells.Player.Data.Building(producer) is not { } bp) return false;
        int product = AiData.Product0(bp);
        int n = cell.CountObjectsOfType(product);
        var limits = cells.Player.Limits;
        if (n >= limits.ClearingProducers) return false;
        int amount = cells.GetResourceAmountForCell(cell, EconomyTribe.MiningGood(cells.Player.Data, product));
        return n * limits.ClearingAmountPerProducer + extra < amount;
    }

    public void OnPlaced(MapPos pos) => Order.Invalidate();

    public void OnOrderFinished(bool couldNotAfford) => Order.Invalidate();

    /// <summary>
    /// <c>CellClearing::Store</c> S 0059d630: the tag <c>AI CellClearing</c> v0, active, the cursor, the order, enabled.
    /// [decision: closed — the computer player's save, written and read whole by its system in the original's section order; a mod keeps its own state in its own saved fields]
    /// </summary>
    internal void Save(SaveWriter w)
    {
        w.Section("AI CellClearing", 0);
        w.Bool(Active);
        AiSave.Iterator(w, Cursor);
        AiSave.Order(w, Order);
        w.Bool(Enabled);
    }

    /// <summary>
    /// <c>CellClearing::Load</c> S 0059d680: the fields of <see cref="Save"/>, then the two producers looked up again.
    /// [decision: closed — the computer player's save, written and read whole by its system in the original's section order; a mod keeps its own state in its own saved fields]
    /// </summary>
    internal void Load(SaveReader r)
    {
        r.Section("AI CellClearing", 0);
        Active = r.Bool();
        AiSave.Iterator(r, Cursor);
        AiSave.Order(r, Order);
        Enabled = r.Bool();
        ResolveProducers();
    }
}
