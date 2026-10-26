using Core.Game.AI.Save;
using Core.Game.Village;
using Sadk.Engine.Simulation;

namespace Core.Game.AI.Construction;

/// <summary>
/// <c>ConstructionOrder</c> (ai-player.md §7; <c>Store</c> S 005a1690): one construction request of an order owner: by cell
/// (mode 0) or by map position and radius (mode 1), the building type (−1 = no request), priority and timestamp (game time).
/// </summary>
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

    public void Write(ChecksumWriter w)
    {
        w.Int32(Mode);
        AiState.Pos(w, CellPos);
        AiState.Pos(w, Pos);
        w.Int32(Radius);
        w.Int32(BuildingType);
        w.Int32(Priority);
        w.Single(Timestamp);
    }
}

/// <summary>
/// An order owner of the construction system (<c>IOrderOwner</c>; ai-player.md §3.5): it offers at most one request, is told
/// the result, and answers its id (vtable +0xc).
/// </summary>
public interface IOrderOwner
{
    /// <summary>
    /// Slot +0xc: the owner's id (the construction system's <c>activeNeedId</c>; never 0).
    /// </summary>
    int OwnerId { get; }

    /// <summary>
    /// Slot 0: the pending request (<see cref="ConstructionOrder.IsValid"/> false for none).
    /// </summary>
    ConstructionOrder Request { get; }

    /// <summary>
    /// Slot +4: the building was placed at <c>pos</c>.
    /// </summary>
    void OnPlaced(MapPos pos);

    /// <summary>
    /// Slot +8: the order ended without a placement; <c>couldNotAfford</c> = state 4 (true) or 5 "no place" (false).
    /// </summary>
    void OnOrderFinished(bool couldNotAfford);
}

/// <summary>
/// <c>NAI::ConstructionSystem</c> (ai-player.md §3.5): the registered order owners, the one active order with its
/// <see cref="BuildingConstruction"/>, the back-off, and the periodic street, forester, ship and sacrifice-site modules
/// (<c>ConstructionSystem::Tick</c> S 00592210, read 2026-10-16).
/// </summary>
public sealed partial class ConstructionSystem
{
    readonly List<IOrderOwner> owners = new();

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

    public IReadOnlyList<IOrderOwner> Owners => owners;

    /// <summary>
    /// StreetConstruction, StreetOptimizer, StreetRouteOptimizer (Streets/).
    /// </summary>
    partial void CreateStreetModules();

    /// <summary>
    /// ForesterConstruction, ShipConstruction, ConstructionHunter, the sacrifice site (Economy/).
    /// </summary>
    partial void CreateEconomyModules();

    /// <summary>
    /// <c>ConstructionSystem::Activate</c> S 00592a20: active; ForesterConstruction, ShipConstruction and ConstructionHunter
    /// activated and registered as order owners first.
    /// </summary>
    internal void Activate()
    {
        Active = true;
        ActivateEconomyModules();
        ActivateStreetModules();
    }

    /// <summary>
    /// ForesterConstruction, ShipConstruction and ConstructionHunter activated and registered as order owners, in this order
    /// (Economy/).
    /// </summary>
    partial void ActivateEconomyModules();

    /// <summary>
    /// The street modules activated (Streets/).
    /// </summary>
    partial void ActivateStreetModules();

    public void RegisterOrderOwner(IOrderOwner owner) => owners.Add(owner);

    /// <summary>
    /// <c>ConstructionSystem::Tick(t)</c> S 00592210: streets (7), street optimiser (67), route optimiser (37), foresters (3),
    /// ships (673), sacrifice site (389); every 600 the back-off reset; without an active order, every 50: a back-off step, or,
    /// with the tool in stock, every owner polled (<see cref="ConsiderRequest"/>) and the winner started; with an active order,
    /// every <c>constructionTicker</c>: one step of <see cref="BuildingConstruction.Update"/>, states 4 and 5 report
    /// <c>OnOrderFinished(state != 5)</c>, state 6 reports the position and raises the back-off limit to <c>2n + 2</c>.
    /// </summary>
    internal void Tick(uint t)
    {
        UpdateStreets(t);
        UpdateEconomyModules(t);
        if (t % 600 == 0) BackoffCounter = BackoffLimit = 0;
        if (ActiveOwnerId == 0)
        {
            if (t % 50 != 0) return;
            if (BackoffCounter < BackoffLimit)
            {
                BackoffCounter++;
                return;
            }
            if (Player.Stock(Player.ToolGood) == 0) return;
            float best = 0f;
            foreach (var owner in owners) ConsiderRequest(owner, ref best);
            if (ActiveOwnerId != 0) Building.Start(Order);
            return;
        }
        // [deviation: crash] S 00592210: the original divides by the profile's ticker unguarded (a ticker of 0 crashes there, §4)
        int ticker = Player.Profile?.ConstructionTicker ?? 1;
        if (ticker == 0 || t % (uint)ticker != 0) return;
        Building.Update();
        int state = Building.State;
        if (state is 4 or 5)
        {
            owners.FirstOrDefault(o => o.OwnerId == ActiveOwnerId)?.OnOrderFinished(state != 5);
            Finish();
        }
        else if (state == 6)
        {
            owners.FirstOrDefault(o => o.OwnerId == ActiveOwnerId)?.OnPlaced(Building.Result);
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
    /// StreetConstruction (7), StreetOptimizer (67), StreetRouteOptimizer (37), each with its profile switch (Streets/).
    /// </summary>
    partial void UpdateStreets(uint t);

    /// <summary>
    /// ForesterConstruction (3), ShipConstruction (673), the sacrifice site planner (389) (Economy/).
    /// </summary>
    partial void UpdateEconomyModules(uint t);

    /// <summary>
    /// <c>ConstructionSystem::ConsiderNeedRequest</c> S 00592070: a valid request scores <c>(now − timestamp) · priority</c>
    /// (float); a score strictly above the best copies the request and makes its owner the active one.
    /// </summary>
    void ConsiderRequest(IOrderOwner owner, ref float best)
    {
        var r = owner.Request;
        if (!r.IsValid) return;
        float score = (Player.Now - r.Timestamp) * r.Priority;
        if (!(best < score)) return;
        Order.CopyFrom(r);
        ActiveOwnerId = owner.OwnerId;
        best = score;
    }

    /// <summary>
    /// <c>ConstructionSystem::Store</c> S 00591f70: active; the order; the active owner; BuildingConstruction; StreetConstruction;
    /// ForesterConstruction; StreetOptimizer; StreetRouteOptimizer; ShipConstruction; ConstructionHunter; sacrifice site.
    /// [known] S 00591f70 / <c>Load</c> S 00592860: the back-off pair (+0x270 counter, +0x26c limit; <c>Tick</c> S 00592210) is
    /// neither stored nor loaded; it is written here only for the state fence.
    /// </summary>
    internal void Write(ChecksumWriter w)
    {
        w.Bool(Active);
        Order.Write(w);
        w.Int32(ActiveOwnerId);
        Building.Write(w);
        WriteStreetConstruction(w);
        WriteForester(w);
        WriteStreetOptimizers(w);
        WriteShipHunterSacrifice(w);
        w.Int32(BackoffCounter);
        w.Int32(BackoffLimit);
    }

    /// <summary>
    /// <c>ConstructionSystem::Store</c> S 00591f70: the tag <c>Ai ConstructionSystem</c> v4; active; the order; the active owner;
    /// BuildingConstruction; StreetConstruction; ForesterConstruction; StreetOptimizer; StreetRouteOptimizer; ShipConstruction;
    /// ConstructionHunter; the sacrifice site. The back-off pair is not part of it (the remake keeps it in its extension,
    /// <see cref="AiRemakeStateSystem"/>).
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
    /// is active; then, when the system is active, ForesterConstruction, ShipConstruction and ConstructionHunter are registered as
    /// order owners, in that order. The back-off pair keeps the constructor's 0 (a save of the original does not hold it).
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
        if (Active) RegisterEconomyOwners();
    }

    /// <summary>
    /// The remake's extension (<see cref="AiRemakeStateSystem"/>): the back-off pair, which the original does not save.
    /// </summary>
    internal void SetBackoff(int counter, int limit)
    {
        BackoffCounter = counter;
        BackoffLimit = limit;
    }

    partial void SaveStreetConstruction(SaveWriter w);
    partial void SaveForester(SaveWriter w);
    partial void SaveStreetOptimizers(SaveWriter w);
    partial void SaveShips(SaveWriter w);
    partial void SaveHunter(SaveWriter w);
    partial void SaveSacrificeSite(SaveWriter w);
    partial void LoadStreetConstruction(SaveReader r);
    partial void LoadForester(SaveReader r);
    partial void LoadStreetOptimizers(SaveReader r);
    partial void LoadShipsHunterSacrifice(SaveReader r, int version, bool playerActive);
    partial void RegisterEconomyOwners();

    /// <summary>
    /// StreetConstruction (Streets/).
    /// </summary>
    partial void WriteStreetConstruction(ChecksumWriter w);

    /// <summary>
    /// ForesterConstruction (Economy/).
    /// </summary>
    partial void WriteForester(ChecksumWriter w);

    /// <summary>
    /// StreetOptimizer, StreetRouteOptimizer (Streets/).
    /// </summary>
    partial void WriteStreetOptimizers(ChecksumWriter w);

    /// <summary>
    /// ShipConstruction, ConstructionHunter, sacrifice site (Economy/).
    /// </summary>
    partial void WriteShipHunterSacrifice(ChecksumWriter w);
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
        State = 1;
        Result = MapPos.None;
    }

    internal void Stop()
    {
        Active = false;
        State = 0;
        Order.Invalidate();
        Search.Reset();
    }

    /// <summary>
    /// S 005a1ac0. State 1: the player's stock must hold the frame cost and the cost both twice (the cost set is the frame cost,
    /// plus the frame cost, plus the cost twice); then a cell search (mode 0; state 5 when the AI cell is gone) or a ring search
    /// (mode 1), state 2; else state 4. State 2: one search step while the search has candidates; at its end the best cell is
    /// the result and the state 3 (found) or 5. State 3: the type still fits the construction flags there: the village places
    /// the building (<see cref="VillageSystem.PlaceBuilding"/>), state 6; else back to 1.
    /// </summary>
    internal void Update()
    {
        switch (State)
        {
            case 1:
            {
                var type = player.Data.Building(Order.BuildingType);
                if (type is null || !player.StockHasAll(AiData.CostSet(type, 2)))
                {
                    State = 4;
                    return;
                }
                if (Order.Mode == 0)
                {
                    if (player.Cells.At(Order.CellPos) is null)
                    {
                        State = 5;
                        return;
                    }
                    Search.StartCellSearch(Order.BuildingType, Order.CellPos);
                }
                else Search.StartRingSearch(Order.BuildingType, Order.Pos, Order.Radius);
                State = 2;
                return;
            }
            case 2:
                if (Search.HasCellsToEvaluate)
                {
                    Search.Update();
                    return;
                }
                Result = Search.BestCell;
                Search.Reset();
                State = Result.X == -1 ? 5 : 3;
                return;
            case 3:
                if (player.Data.BuildingEntry(Order.BuildingType) is { } entry && SearchConstructionPlace.FitsCellFlags(player, Order.BuildingType, Result))
                {
                    player.Village.PlaceBuilding(player.GamePlayer, entry, Result);
                    State = 6;
                    return;
                }
                State = 1;
                return;
        }
    }

    /// <summary>
    /// <c>BuildingConstruction::Store</c> S 005a1900: the tag <c>AI BuildingConstruction</c> v0; active; state; the order; the
    /// search; the result.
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

    /// <summary>
    /// <c>BuildingConstruction::Store</c> S 005a1900: active, state, the order, the search, the result.
    /// </summary>
    internal void Write(ChecksumWriter w)
    {
        w.Bool(Active);
        w.Int32(State);
        Order.Write(w);
        Search.Write(w);
        AiState.Pos(w, Result);
    }
}
