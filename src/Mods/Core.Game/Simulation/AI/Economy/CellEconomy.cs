using Sadk.Engine.Content;
using Sadk.Engine.Simulation;

namespace Core.Game.AI;

// The cell system's two economy steps (ai-player.md §3.2, read 2026-10-16): CellDepotCreation (every 1423 ticks) and
// CellClearing (every 53 ticks), both order owners of the construction system, and the resource amount of a cell that
// CellClearing and ForesterConstruction read (CellSystem::GetResourceAmountForCell S 0058a990).
public sealed partial class CellSystem
{
    CellDepotCreation? depotCreation;
    CellClearing? clearing;

    /// <summary>
    /// +0x48: CellDepotCreation.
    /// </summary>
    public CellDepotCreation DepotCreation => depotCreation ??= new CellDepotCreation(this);

    /// <summary>
    /// +0xac: CellClearing.
    /// </summary>
    public CellClearing Clearing => clearing ??= new CellClearing(this);

    /// <summary>
    /// <c>CellSystem::Activate</c> S 0058a890: CellDepotCreation (its depot type looked up) and CellClearing (its cursor reset,
    /// its two producer types looked up) activated.
    /// </summary>
    partial void ActivateEconomySteps()
    {
        DepotCreation.Activate();
        Clearing.Activate();
    }

    partial void UpdateDepotCreation() => DepotCreation.Update();

    partial void UpdateClearing() => Clearing.Update();

    partial void WriteDepotCreation(ChecksumWriter w) => DepotCreation.Write(w);

    partial void WriteClearing(ChecksumWriter w) => Clearing.Write(w);

    /// <summary>
    /// <c>CellSystem::GetResourceAmountForCell(cell, resource)</c> S 0058a990: the amount of the resource on the cell's element
    /// of the shared low-res resource map (the element of the cell's own coordinates, 16 x 16 map cells), counting only the
    /// entries of source kind 2 (resource objects standing on the map) whose area id is the continent of the cell's centre
    /// (<c>ResourceMapElements::GetAmount(resource, continent, 2)</c> S 0059c240). The low-res resource map belongs to the
    /// expansion (Expansion/): this side computes nothing and answers 0 until <see cref="ResourceAmountForCell"/> is
    /// implemented there.
    /// </summary>
    public int GetResourceAmountForCell(AiCell cell, int resource)
    {
        int amount = 0;
        ResourceAmountForCell(cell, resource, ref amount);
        return amount;
    }

    /// <summary>
    /// The seam for <see cref="GetResourceAmountForCell"/>: the expansion's low-res resource map implements it (Expansion/),
    /// summing the amounts of the cell's element entries with the resource id, source kind 2 and the area id of the cell
    /// centre's continent (S 0058a990 → S 0059c240).
    /// </summary>
    partial void ResourceAmountForCell(AiCell cell, int resource, ref int amount);
}

/// <summary>
/// <c>NAI::CellDepotCreation</c> (ctor S 0059e3d0; ai-player.md §3.2): orders the tribe's plain depot type into the cell that
/// has waited longest without one. As an order owner (IOrderOwner face vtable S 007ea58c) its id is 1
/// (<c>Generic_ReturnTrue</c> S 00416490 in slot 3) and both callbacks only drop its order
/// (<c>NAI_OrderOwnerFace_InvalidateOrder_0C</c> S 005a5850).
/// </summary>
public sealed class CellDepotCreation : IOrderOwner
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
    /// +0x3c: the tribe's plain depot type (<see cref="EconomyTribe.FindPlainDepot"/>), −1 for none. Not saved: looked up again
    /// by <c>Activate</c>.
    /// </summary>
    public int DepotType { get; private set; } = -1;

    public int OwnerId => 1;

    public ConstructionOrder Request => Order;

    /// <summary>
    /// <c>CellDepotCreation::Activate</c> S 0059e300.
    /// </summary>
    internal void Activate()
    {
        ResolveDepotType();
        Active = true;
    }

    /// <summary>
    /// <c>AiTribe_FindPlainDepotBuilding</c>, from <c>Activate</c> and from <c>Load</c> S 0059e380 (the type is not saved).
    /// </summary>
    void ResolveDepotType() => DepotType = cells.Player.Tribe is { } t ? EconomyTribe.FindPlainDepot(t) : -1;

    /// <summary>
    /// <c>CellDepotCreation::Update</c> S 0059e4c0: only while no order is pending. Among the cells (creation order) whose
    /// no-depot trigger is armed and whose demolish trigger is off, the one with the earliest trigger time strictly before
    /// now (the best starts at now; strict, so the first of equal times wins) gets a request by cell for the depot type,
    /// priority 15, and its no-depot trigger's clock restarts (<c>Trigger::ResetStartTime</c> S 005a7980: the start time only).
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
        Order.SetCell(DepotType, best.Pos, 15, now);
        best.NoDepotTrigger.StartTime = now;
    }

    public void OnPlaced(MapPos pos) => Order.Invalidate();

    public void OnOrderFinished(bool couldNotAfford) => Order.Invalidate();

    /// <summary>
    /// <c>CellDepotCreation::Store</c> S 0059e340: active, the order.
    /// </summary>
    internal void Write(ChecksumWriter w)
    {
        w.Bool(Active);
        Order.Write(w);
    }

    /// <summary>
    /// <c>CellDepotCreation::Store</c> S 0059e340: the tag <c>Ai CellDepotCreation</c> v0, active, the order.
    /// </summary>
    internal void Save(SaveWriter w)
    {
        w.Section("Ai CellDepotCreation", 0);
        w.Bool(Active);
        AiSave.Order(w, Order);
    }

    /// <summary>
    /// <c>CellDepotCreation::Load</c> S 0059e380: active, the order, then the depot type looked up again.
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
public sealed class CellClearing : IOrderOwner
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

    public int OwnerId => 6;

    public ConstructionOrder Request => Order;

    /// <summary>
    /// <c>CellClearing::Activate</c> S 0059d490: the cursor reset (<c>AiCellPair_Reset</c> S 005a7e70), the producers looked up,
    /// enabled and active.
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
    /// </summary>
    void ResolveProducers()
    {
        var player = cells.Player;
        if (player.Tribe is not { } t) return;
        ProducerA = EconomyTribe.FindProducerOfResource(player.Data, t, BuildingWorkingMode.Mining, r => r.Timber);
        ProducerB = EconomyTribe.FindProducerOfResource(player.Data, t, BuildingWorkingMode.Mining, r => r.Stone);
    }

    /// <summary>
    /// <c>CellClearing::Update</c> S 0059d500: only with no order pending, <see cref="Enabled"/>, <c>expansionEnabled</c> and a
    /// tool stock of at least 10 (<c>NAI_IsCountBelow10</c> S 00582f00). The cursor advances (so a gated call does not move
    /// it); at a position with an AI cell, with <c>n</c> = the cell's productions of the producer's slot-0 product and
    /// <c>A</c> = the cell's amount of that product's mining good (<see cref="CellSystem.GetResourceAmountForCell"/>):
    /// <code><![CDATA[
    /// B: n < 2 and A > 5n      -> request B by cell, priority 10, and stop
    /// A: n < 2 and A > 5n + 5  -> request A by cell, priority 10
    /// ]]></code>
    /// </summary>
    public void Update()
    {
        var player = cells.Player;
        if (Order.IsValid || !Enabled || !player.ExpansionEnabled || player.Stock(player.ToolGood) < 10) return;
        Cursor.Advance();
        if (cells.At(Cursor.Pos) is not { } cell) return;
        if (Wants(cell, ProducerB, 0))
        {
            Order.SetCell(ProducerB, Cursor.Pos, 10, player.Now);
            return;
        }
        if (Wants(cell, ProducerA, 5)) Order.SetCell(ProducerA, Cursor.Pos, 10, player.Now);
    }

    bool Wants(AiCell cell, int producer, int extra)
    {
        if (producer == -1 || cells.Player.Data.Building(producer) is not { } bp) return false;
        int product = AiData.Product0(bp);
        int n = cell.CountObjectsOfType(product);
        if (n >= 2) return false;
        int amount = cells.GetResourceAmountForCell(cell, EconomyTribe.MiningGood(cells.Player.Data, product));
        return n * 5 + extra < amount;
    }

    public void OnPlaced(MapPos pos) => Order.Invalidate();

    public void OnOrderFinished(bool couldNotAfford) => Order.Invalidate();

    /// <summary>
    /// <c>CellClearing::Store</c> S 0059d630: active, the cursor, the order, enabled.
    /// </summary>
    internal void Write(ChecksumWriter w)
    {
        w.Bool(Active);
        Cursor.Write(w);
        Order.Write(w);
        w.Bool(Enabled);
    }

    /// <summary>
    /// <c>CellClearing::Store</c> S 0059d630: the tag <c>AI CellClearing</c> v0, active, the cursor, the order, enabled.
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
