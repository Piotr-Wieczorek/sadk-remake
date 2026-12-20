using Core.Game.AI.Save;
using Core.Game.Village;
using Sadk.Engine.Simulation;

namespace Core.Game.AI.Construction;

/// <summary>
/// <c>ConstructionOrder</c> (ai-player.md §7; <c>Store</c> S 005a1690): one construction request of an order owner: by cell
/// (mode 0) or by map position and radius (mode 1), the building type (−1 = no request), priority and timestamp (game time).
/// </summary>
[Sadk.Engine.ModApi(Since = "0.4")]
public sealed class ConstructionOrder
{
    /// <summary>
    /// 0 by cell, 1 by position; the constructor S 005a17a0 starts it at 1, with the cell and the position (−1, −1), radius,
    /// priority and timestamp 0 and no building type.
    /// </summary>
    public int Mode { get; set; } = 1;
    public GridPos CellPos { get; set; } = GridPos.None;
    public MapPos Pos { get; set; } = MapPos.None;
    public int Radius { get; set; }
    public int BuildingType { get; set; } = -1;
    public int Priority { get; set; }
    public float Timestamp { get; set; }

    public bool IsValid => BuildingType != -1;

    /// <summary>
    /// <c>ConstructionOrder::Invalidate</c>: no request.
    /// </summary>
    public void Invalidate() => BuildingType = -1;

    /// <summary>
    /// <c>ConstructionOrder::InitAtCell</c> S 005a17e0: a request by cell (mode 0); the map position and radius are left as they
    /// were.
    /// </summary>
    public void SetCell(int type, GridPos cell, int priority, float now)
    {
        Mode = 0;
        CellPos = cell;
        BuildingType = type;
        Priority = priority;
        Timestamp = now;
    }

    /// <summary>
    /// <c>ConstructionOrder::InitAtPos</c> S 005a1650: a request by map position and radius (mode 1); the cell position is left
    /// as it was.
    /// </summary>
    public void SetRing(int type, MapPos pos, int radius, int priority, float now)
    {
        Mode = 1;
        Pos = pos;
        Radius = radius;
        BuildingType = type;
        Priority = priority;
        Timestamp = now;
    }

    public void CopyFrom(ConstructionOrder o)
    {
        Mode = o.Mode;
        CellPos = o.CellPos;
        Pos = o.Pos;
        Radius = o.Radius;
        BuildingType = o.BuildingType;
        Priority = o.Priority;
        Timestamp = o.Timestamp;
    }
}

/// <summary>
/// <c>NAI::ConstructionSystem</c> (ai-player.md §3.5): the registered order owners (<see cref="IAiOrderOwner"/>), the one active order with its
/// <see cref="BuildingConstruction"/>, the back-off, and the periodic street, forester, ship and sacrifice-site modules
/// (<c>ConstructionSystem::Tick</c> S 00592210, read 2026-10-16).
/// </summary>
public sealed partial class ConstructionSystem
{
    readonly List<IAiOrderOwner> owners = new();

    internal ConstructionSystem(AiPlayer player)
    {
        Player = player;
        Building = new BuildingConstruction(player);
        CreateStreetModules();
        CreateEconomyModules();
    }

    public AiPlayer Player { get; }

    public bool Active { get; private set; }

    /// <summary>
    /// +0x1c: the order taken from the winning owner.
    /// </summary>
    public ConstructionOrder Order { get; } = new();

    /// <summary>
    /// +0x48: the id of the owner whose order is active, 0 for none.
    /// </summary>
    public int ActiveOwnerId { get; private set; }

    public BuildingConstruction Building { get; }

    /// <summary>
    /// +0x270 / +0x26c.
    /// </summary>
    public int BackoffCounter { get; private set; }

    public int BackoffLimit { get; private set; }

    /// <summary>
    /// The order owners this player polls, in their order (<see cref="RegisterOrderOwners"/>).
    /// </summary>
    public IReadOnlyList<IAiOrderOwner> Owners => owners;

    /// <summary>
    /// <c>ConstructionSystem::Activate</c> S 00592a20: active; ForesterConstruction, ShipConstruction and ConstructionHunter
    /// activated (their registration as the first order owners is <see cref="RegisterOrderOwners"/>).
    /// [decision: closed — the player's activation, deactivation and load call it in the original's order (AiPlayer.Activate, Deactivate, Load)]
    /// </summary>
    internal void Activate()
    {
        Active = true;
        ActivateEconomyModules();
        ActivateStreetModules();
    }

    /// <summary>
    /// The order owners registered, one path for a new player and a loaded one (<see cref="AiOrderOwnerNames.Base"/>): the
    /// forester, ship and hunter constructions while the system is active (<c>ConstructionSystem::Activate</c> S 00592a20,
    /// <c>ConstructionSystem::Load</c> S 00592860), then the needs' construction, the cells' depot creation and clearing and
    /// the military's building creation, catapults and casern (<c>Player::Activate</c> S 00582870, <c>Player::Load</c>), each as
    /// the mod set registers it under its name; then the owners the profile adds (<see cref="Sadk.Engine.Content.AiProfileDef.OrderOwners"/>) in
    /// its order, those this match switched off left out. A registration has no effect of its own, so the original's
    /// interleaving with the modules' activation is not observable; a second activation registers the list anew (the original
    /// appends the nine again, which no score can tell from one list: a later equal score never wins).
    /// [decision: closed — the player's activation and load, which register the list whole; a mod's owner is a piece the profile lists]
    /// </summary>
    internal void RegisterOrderOwners()
    {
        owners.Clear();
        var table = Player.System.OrderOwnerTable;
        for (int i = Active ? 0 : ComputerPlayerSystem.ConstructionOwnedOwners; i < table.Length; i++) owners.Add(table[i]);
        if (Player.Profile is not { } profile) return;
        foreach (var use in profile.OrderOwners)
            if (Player.World.Named.TryGet<IAiOrderOwner>(AiOrderOwnerNames.Registry, use.Use, out var added)) owners.Add(added);
    }

    // the first owner with the active order's id
    IAiOrderOwner? ActiveOwner()
    {
        foreach (var o in owners)
            if (o.Id == ActiveOwnerId) return o;
        return null;
    }

    /// <summary>
    /// The orders of <c>ConstructionSystem::Tick(t)</c> S 00592210, after its modules (the streets (7), street optimiser (67),
    /// route optimiser (37), foresters (3), ships (673) and sacrifice site (389), each a step of its own: row 7 of
    /// <c>Player::Update</c> runs the construction as the steps of <see cref="AiTaskNames.StepsOf"/>): every 600 the back-off
    /// reset; without an active order, every 50: a back-off step, or, with the tool in stock, every owner polled
    /// (<see cref="ConsiderRequest"/>) and the winner started; with an active order, every <c>constructionTicker</c>: one step of
    /// <see cref="BuildingConstruction.Update"/>, states 4 and 5 report <c>OnOrderFinished(state != 5)</c>, state 6 reports the
    /// position and raises the back-off limit to <c>2n + 2</c> (<see cref="AiTaskNames.ConstructionOrders"/>).
    /// </summary>
    public void UpdateOrders(uint t)
    {
        if (AiPlayer.Due(t, Player.Periods.ConstructionBackoffReset)) BackoffCounter = BackoffLimit = 0;
        if (ActiveOwnerId == 0)
        {
            if (!AiPlayer.Due(t, Player.Periods.Construction)) return;
            if (BackoffCounter < BackoffLimit)
            {
                BackoffCounter++;
                return;
            }
            if (Player.Stock(Player.ToolGood) == 0) return;
            float best = 0f;
            for (int i = 0; i < owners.Count; i++) ConsiderRequest(owners[i], ref best);
            if (ActiveOwnerId != 0) Building.Start(Order);
            return;
        }
        // [deviation: crash] S 00592210: the original divides by the profile's ticker unguarded (a ticker of 0 crashes there, §4)
        int ticker = Player.Profile?.ConstructionTicker ?? 1;
        if (ticker == 0 || t % (uint)ticker != 0) return;
        Building.Update();
        int state = Building.State;
        if (state is BuildingConstruction.States.CannotAfford or BuildingConstruction.States.NoPlace)
        {
            ActiveOwner()?.Finished(Player, state != BuildingConstruction.States.NoPlace);
            Finish();
        }
        else if (state == BuildingConstruction.States.Placed)
        {
            ActiveOwner()?.Placed(Player, Building.Result);
            Finish();
            BackoffLimit = BackoffLimit * 2 + 2;
        }
    }

    void Finish()
    {
        Building.Stop();
        Order.Invalidate();
        ActiveOwnerId = 0;
    }

    /// <summary>
    /// <c>ConstructionSystem::ConsiderNeedRequest</c> S 00592070: a valid request scores <c>(now − timestamp) · priority</c>
    /// (float); a score strictly above the best copies the request and makes its owner the active one.
    /// [decision: closed — a step of the poll in <see cref="UpdateOrders"/>; the request and its priority are the owner's (<see cref="IAiOrderOwner.RequestOf"/>)]
    /// </summary>
    void ConsiderRequest(IAiOrderOwner owner, ref float best)
    {
        var r = owner.RequestOf(Player);
        if (!r.IsValid) return;
        float score = (Player.Now - r.Timestamp) * r.Priority;
        if (!(best < score)) return;
        Order.CopyFrom(r);
        ActiveOwnerId = owner.Id;
        best = score;
    }

    /// <summary>
    /// <c>ConstructionSystem::Store</c> S 00591f70: the tag <c>Ai ConstructionSystem</c> v4; active; the order; the active owner;
    /// BuildingConstruction; StreetConstruction; ForesterConstruction; StreetOptimizer; StreetRouteOptimizer; ShipConstruction;
    /// ConstructionHunter; the sacrifice site. The back-off pair is not part of it (the remake keeps it in its extension,
    /// <see cref="AiRemakeStateSystem"/>).
    /// [decision: closed — the computer player's save, written and read whole by its system in the original's section order; a mod keeps its own state in its own saved fields]
    /// </summary>
    internal void Save(SaveWriter w)
    {
        w.Section("Ai ConstructionSystem", 4);
        w.Bool(Active);
        AiSave.Order(w, Order);
        w.Int32(ActiveOwnerId);
        Building.Save(w);
        SaveStreetConstruction(w);
        SaveForester(w);
        SaveStreetOptimizers(w);
        SaveShips(w);
        SaveHunter(w);
        SaveSacrificeSite(w);
    }

    /// <summary>
    /// <c>ConstructionSystem::Load</c> S 00592860: the fields of <see cref="Save"/>; a module the version does not hold
    /// (ShipConstruction before 1, ConstructionHunter before 2, the sacrifice site before 4) is activated instead when the player
    /// is active; the order owners are registered by the player's load at its end (<see cref="RegisterOrderOwners"/>). The
    /// back-off pair keeps the constructor's 0 (a save of the original does not hold it).
    /// [decision: closed — the computer player's save, written and read whole by its system in the original's section order; a mod keeps its own state in its own saved fields]
    /// </summary>
    internal void Load(SaveReader r, bool playerActive)
    {
        owners.Clear();
        int v = r.Section("Ai ConstructionSystem", 0, 1, 2, 3, 4);
        Active = r.Bool();
        AiSave.Order(r, Order);
        ActiveOwnerId = r.Int32();
        Building.Load(r);
        LoadStreetConstruction(r);
        LoadForester(r);
        LoadStreetOptimizers(r);
        LoadShipsHunterSacrifice(r, v, playerActive);
        BackoffCounter = BackoffLimit = 0;
    }

    /// <summary>
    /// The remake's extension (<see cref="AiRemakeStateSystem"/>): the back-off pair, which the original does not save.
    /// </summary>
    public void SetBackoff(int counter, int limit)
    {
        BackoffCounter = counter;
        BackoffLimit = limit;
    }
}

/// <summary>
/// <c>NAI::BuildingConstruction</c> (ai-player.md §3.5; <c>Update</c> S 005a1ac0, read 2026-10-16): the state machine of the
/// active order. 1 check cost, 2 searching, 3 place, 4 cannot afford, 5 no place, 6 placed.
/// </summary>
public sealed class BuildingConstruction
{
    readonly AiPlayer player;

    internal BuildingConstruction(AiPlayer player)
    {
        this.player = player;
        Search = new SearchConstructionPlace(player);
    }

    /// <summary>
    /// The states of <c>BuildingConstruction</c> (S 005a1ac0, ai-player.md §3.5; the original names none): idle, the cost check,
    /// the place search, the placement, and the three ends: the cost could not be afforded, no place was found, the building was
    /// placed.
    /// </summary>
    public static class States
    {
        public const int Idle = 0, CheckCost = 1, Searching = 2, Place = 3, CannotAfford = 4, NoPlace = 5, Placed = 6;
    }

    public bool Active { get; private set; }

    public int State { get; private set; }

    public ConstructionOrder Order { get; } = new();

    public SearchConstructionPlace Search { get; }

    /// <summary>
    /// +0xa0: the found site.
    /// </summary>
    public MapPos Result { get; private set; } = MapPos.None;

    internal void Start(ConstructionOrder order)
    {
        Order.CopyFrom(order);
        Active = true;
        State = States.CheckCost;
        Result = MapPos.None;
    }

    internal void Stop()
    {
        Active = false;
        State = States.Idle;
        Order.Invalidate();
        Search.Reset();
    }

    /// <summary>
    /// S 005a1ac0. State 1: the player's stock must hold the frame cost and the cost both twice (the cost set is the frame cost,
    /// plus the frame cost, plus the cost twice); then a cell search (mode 0; state 5 when the AI cell is gone) or a ring search
    /// (mode 1), state 2; else state 4. State 2: one search step while the search has candidates; at its end the best cell is
    /// the result and the state 3 (found) or 5. State 3: the type still fits the construction flags there: the village places
    /// the building (<see cref="VillageSystem.PlaceBuilding"/>), state 6; else back to 1.
    /// [decision: closed — a step of the computer player's tasks in the original's order; a mod wraps or replaces the task by its name (ai.task)]
    /// </summary>
    internal void Update()
    {
        switch (State)
        {
            case States.CheckCost:
            {
                var type = player.Data.Building(Order.BuildingType);
                if (type is null || !player.StockHasCost(type, 2))
                {
                    State = States.CannotAfford;
                    return;
                }
                if (Order.Mode == 0)
                {
                    if (player.Cells.At(Order.CellPos) is null)
                    {
                        State = States.NoPlace;
                        return;
                    }
                    Search.StartCellSearch(Order.BuildingType, Order.CellPos);
                }
                else Search.StartRingSearch(Order.BuildingType, Order.Pos, Order.Radius);
                State = States.Searching;
                return;
            }
            case States.Searching:
                if (Search.HasCellsToEvaluate)
                {
                    Search.Update();
                    return;
                }
                Result = Search.BestCell;
                Search.Reset();
                State = Result.X == -1 ? States.NoPlace : States.Place;
                return;
            case States.Place:
                if (player.Data.BuildingEntry(Order.BuildingType) is { } entry && SearchConstructionPlace.FitsCellFlags(player, Order.BuildingType, Result))
                {
                    player.Village.PlaceBuilding(player.GamePlayer, entry, Result);
                    State = States.Placed;
                    return;
                }
                State = States.CheckCost;
                return;
        }
    }

    /// <summary>
    /// <c>BuildingConstruction::Store</c> S 005a1900: the tag <c>AI BuildingConstruction</c> v0; active; state; the order; the
    /// search; the result.
    /// [decision: closed — the computer player's save, written and read whole by its system in the original's section order; a mod keeps its own state in its own saved fields]
    /// </summary>
    internal void Save(SaveWriter w)
    {
        w.Section("AI BuildingConstruction", 0);
        w.Bool(Active);
        w.Int32(State);
        AiSave.Order(w, Order);
        Search.Save(w);
        w.Cell(Result);
    }

    /// <summary>
    /// <c>BuildingConstruction::Load</c> S 005a1960, the mirror of <see cref="Save"/>.
    /// [decision: closed — the computer player's save, written and read whole by its system in the original's section order; a mod keeps its own state in its own saved fields]
    /// </summary>
    internal void Load(SaveReader r)
    {
        r.Section("AI BuildingConstruction", 0);
        Active = r.Bool();
        State = r.Int32();
        AiSave.Order(r, Order);
        Search.Load(r);
        Result = r.Cell();
    }
}
