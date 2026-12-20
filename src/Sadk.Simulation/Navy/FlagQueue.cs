using Core.Game.Map;
using Core.Game.Map.Kernels;
using Core.Game.Net;
using Core.Game.Settlers;
using Core.Game.Settlers.Kernels;
using Sadk.Engine.Simulation;

namespace Core.Game.Navy;

/// <summary>
/// The flag queue (settlers-jobs.md §3.8.5, §3.8.6; streets-transport.md §3.13): settlers that wait at a flag, in the flag's
/// waiting list (<c>Flag +0x188</c>) with a parking spot from its <c>FlagParking</c> (<c>Flag +0x19c</c>), until a ship takes
/// them (<c>NavyCargo::LoadAtHarbor</c>, <see cref="ShipCargo.LoadAtHarbour"/>) or their route changes. The street walk kernel calls it at the
/// original's points (<see cref="IFlagQueue"/>); the street net hands it out (<see cref="ISettlerStreets.FlagQueue"/>).
/// <para>
/// Read 2026-10-16: <c>AdvanceStreetRoute</c> S 00657b80, <c>StreetLink_LinkWaitingSettler</c> S 0053c780 /
/// <c>UnlinkWaitingSettler</c> S 0053c7b0, <c>BeginWaitAtFlag</c> S 006571e0, <c>DetachFromFlag</c> S 006575c0,
/// <c>SettlerMovement::Update</c> S 00658140, <c>IsWaitFlagShipDockFlag</c> S 00657160, <c>NMovie::WaitForShip</c> (Start
/// S 00777190, Update S 00777240), <c>FlagParking::FindFreeSpot</c> S 0066d390 / <c>OccupySpot</c> S 0066d480 /
/// <c>ReleaseSpot</c> S 0066d0d0, <c>FreeSpotSearch</c> (<c>Init</c> S 00671730, <c>IsInRange</c> S 006716e0,
/// <c>VisitCell</c> S 00671790), <c>FloodFillSearch::Run_FreeSpot</c> S 0066d190,
/// <c>GameQuery::IsCellFreeOfObjectsAndStreets</c> S 0052e090, <c>SettlerMovement::Destruct</c> S 00657050.
/// </para>
/// </summary>
public sealed class FlagQueue : IFlagQueue
{
    /// <summary>
    /// <c>FlagParking::FindFreeSpot</c>: the search radius around the flag (the constant passed to <c>FreeSpotSearch::Init</c>).
    /// </summary>
    public const int ParkingRadius = 10;

    /// <summary>
    /// <c>NMovie::WaitForShip</c> steps (settlers-jobs.md §2.10): the start check, the walk to the parking cell, the fine walk to
    /// the spot, the wait, the return to the cell grid, the walk back to the flag.
    /// </summary>
    public const int StepStart = 0x0f, StepToParkingCell = 0x16, StepToParkingSpot = 0x19, StepWait = 0x14,
        StepReturnToGrid = 0x0e, StepToFlag = 0x18;

    readonly World world;
    FloodFill? flood;

    /// <summary>
    /// The queue of the world's street net.
    /// </summary>
    public FlagQueue(World world) => this.world = world;

    StreetNetSystem Net => world.System<StreetNetSystem>();

    MapSystem Map => world.System<MapSystem>();

    NavySystem? Navy => world.TryGetSystem<NavySystem>(out var n) ? n : null;

    SettlerSystem? Settlers => world.TryGetSystem<SettlerSystem>(out var s) ? s : null;

    FloodFill Flood => flood ??= new FloodFill(Map.Grid);

    // ── Entering the queue ─────────────────────────────────────────────────────────────────────────────────────────

    /// <inheritdoc/>
    public bool TryQueueAtRouteTarget(SettlerMovement walker)
    {
        // the owner's slot 1 (S 006567d0): its ship reference (+0xf8) is valid
        if (walker.Owner is not Settler owner || !owner.Ship.IsValid) return false;
        if (Net.FlagAt(MapGrid.Of(walker.Cell)) is not { } flag) return false;
        LinkWaitingSettler(flag, owner);
        return true;
    }

    /// <inheritdoc/>
    public bool TryQueueForShip(SettlerMovement walker)
    {
        if (walker.Owner is not Settler owner) return false;
        var net = Net;
        if (net.FlagAt(MapGrid.Of(walker.Cell)) is not { } flag || !flag.Harbour.IsValid || walker.NextFlag.IsNone) return false;
        if (net.FlagAt(MapGrid.Of(walker.NextFlag)) is not { } next || !next.Harbour.IsValid) return false;
        // NNet::Flag::FindShortestLinkToFlag(next, flag); [deviation: crash]: the original reads the link's street unchecked
        if (next.FindShortestLinkToFlag(flag) is not { } street || !street.ShipRoute.IsValid) return false;
        LinkWaitingSettler(flag, owner);
        return true;
    }

    /// <summary>
    /// <c>StreetLink_LinkWaitingSettler(flag, settler)</c> S 0053c780: the settler appended to the flag's waiting list, then
    /// <c>BeginWaitAtFlag</c> S 006571e0: the wait flag set, a parking spot drawn (<see cref="FindFreeSpot"/>, one random draw)
    /// and marked occupied (<c>OccupySpot</c>: appended, even the invalid spot of a failed search), then the wait state.
    /// </summary>
    public void LinkWaitingSettler(Flag flag, Settler settler)
    {
        flag.WaitingSettlers.Add(settler.Id);
        var m = settler.Movement;
        // the cell is written only when a spot was found (FindFreeSpot's out cell); the fine spot always
        var (spot, cell) = FindFreeSpot(flag);
        if (!cell.IsNone) m.ParkingCell = cell;
        m.ParkingSpot = spot;
        flag.Parking.Add(MapGrid.Of(spot));
        m.BeginWaitAtFlag(flag.Id.Value, MapGrid.Of(flag.Cell));
    }

    /// <summary>
    /// <c>StreetLink_UnlinkWaitingSettler(flag, settler)</c> S 0053c7b0: out of the flag's waiting list, then
    /// <c>DetachFromFlag</c> S 006575c0: the parking spot given back (<c>ReleaseSpot</c>: the entry overwritten by the last one),
    /// the movement's wait fields cleared, wait state 0.
    /// </summary>
    public static void UnlinkWaitingSettler(Flag flag, Settler settler)
    {
        flag.WaitingSettlers.Remove(settler.Id);
        var m = settler.Movement;
        ReleaseSpot(flag, MapGrid.Of(m.ParkingSpot));
        m.DetachFromFlag();
    }

    // FlagParking::ReleaseSpot S 0066d0d0: the found entry overwritten by the last, the vector shortened
    // [decision: closed — a step of the flag queue's detach (DetachFromFlag)]
    static void ReleaseSpot(Flag flag, FinePos spot)
    {
        var list = flag.Parking;
        int i = list.IndexOf(spot);
        if (i < 0) return;
        list[i] = list[^1];
        list.RemoveAt(list.Count - 1);
    }

    // ── The parking spot ───────────────────────────────────────────────────────────────────────────────────────────

    /// <summary>
    /// <c>FlagParking::FindFreeSpot</c> S 0066d390: a flood fill from the flag's cell over walkable cells within
    /// <see cref="ParkingRadius"/> of it (<c>FreeSpotSearch::IsInRange</c>); every cell free of objects and streets offers its
    /// fine positions on rings 0..2 around its centre that are inside the fine grid and not occupied, counted from 0 over the
    /// whole search. <c>FreeSpotSearch::Init</c> S 00671730 draws once: the candidate taken is
    /// <c>n = (rand % 4) * 3 + (tick &amp; 7)</c> (C signed remainder). The first candidate is kept until the n-th replaces it;
    /// the search ends once more than n were counted. With n or fewer the result is the invalid spot (−1, −1) and no cell,
    /// although candidates existed.
    /// </summary>
    public (FinePoint Spot, GridCell Cell) FindFreeSpot(Flag flag)
    {
        int rnd = unchecked((int)world.Random.Next());
        var search = new FreeSpotSearch(this, flag, MapGrid.Of(flag.Cell), rnd % 4 * 3 + (world.Tick & 7));
        return Flood.Run(search.Centre, search) ? (search.BestSpot, search.BestCell) : (new FinePoint(-1, -1), GridCell.None);
    }

    /// <summary>
    /// <c>GameQuery::IsCellFreeOfObjectsAndStreets</c> S 0052e090: nothing in object layer 0 and none of the grid bits blocked,
    /// street, water, cliff, deposit, building, logic object, ship ground.
    /// </summary>
    public bool IsCellFreeOfObjectsAndStreets(MapPos cell)
    {
        var map = Map;
        if (map.ObjectAt(cell, EntityKind.Flag).IsValid) return false;
        uint blocking = GridBits.Blocked | GridBits.Street | GridBits.Water | GridBits.Cliff | GridBits.Deposit | GridBits.Building
            | GridBits.LogicObject | GridBits.ShipGround;
        return (map.GridStateAt(cell) & blocking) == 0;
    }

    // FreeSpotSearch (S 00671730, S 006716e0, S 00671790)
    sealed class FreeSpotSearch(FlagQueue queue, Flag flag, GridCell centre, int skip) : IFloodFillPredicate
    {
        int skipCounter = skip;

        public GridCell Centre { get; } = centre;

        public FinePoint BestSpot { get; private set; } = new(-1, -1);

        public GridCell BestCell { get; private set; } = GridCell.None;

        public bool CanExpand(GridCell from, GridCell to) =>
            from == to || (queue.Map.Grid.IsWalkable(to) && queue.Map.Grid.Distance(to, Centre) <= ParkingRadius);

        // the spiral of VisitCell: the centre, then per ring one step in direction 4 and `ring` steps in each direction 0..5,
        // testing before every step (rings 1 and 2 end on their start position)
        public bool Visit(GridCell cell)
        {
            if (!queue.IsCellFreeOfObjectsAndStreets(MapGrid.Of(cell))) return skipCounter < 0;
            var grid = queue.Map.Grid;
            var p = grid.CenterOf(cell);
            Test(p, cell);
            for (int ring = 1; ring <= 2; ring++)
            {
                p = grid.Step(p, 4);
                for (int dir = 0; dir < 6; dir++)
                    for (int step = 0; step < ring; step++)
                    {
                        p = grid.Step(p, dir);
                        Test(p, cell);
                    }
            }
            return skipCounter < 0;
        }

        void Test(FinePoint p, GridCell cell)
        {
            var grid = queue.Map.Grid;
            if (p.X < 0 || p.Y < 0 || p.X >= grid.FineWidth || p.Y >= grid.FineHeight) return;
            if (flag.Parking.Contains(MapGrid.Of(p))) return;
            if (BestCell.IsNone || skipCounter == 0)
            {
                BestSpot = p;
                BestCell = cell;
            }
            skipCounter--;
        }
    }

    // ── Waiting ────────────────────────────────────────────────────────────────────────────────────────────────────

    /// <inheritdoc/>
    public void UpdateQueued(SettlerMovement walker)
    {
        var flag = Net.FlagById(new EntityId(walker.WaitFlag));
        switch (walker.FlagWaitState)
        {
            case 2:
                walker.FlagWaitTicks++;
                if (flag is not null && flag.WaitingSettlers.Count > 1 && walker.FlagWaitTicks > 10)
                {
                    walker.FlagWaitState = 3;
                    // NMovie::WaitForShip::Start S 00777190
                    walker.WaitForShipStep = StepStart;
                }
                return;
            case 3:
            {
                var owner = walker.Owner as Settler;
                bool atDock = owner is not null && owner.Ship.IsValid && IsWaitFlagShipDockFlag(walker, owner);
                if (!atDock && owner is not null && unchecked(owner.IdLo + (uint)world.Tick) % 23 == 0)
                {
                    var previous = walker.NextFlag;
                    walker.PlanStreetRoute();
                    if (walker.NextFlag.IsNone || walker.NextFlag != previous)
                    {
                        walker.FlagWaitState = 5;
                        new ReturnToLogicGrid(owner).Start();
                        return;
                    }
                }
                if (UpdateWaitForShip(walker)) walker.FlagWaitState = 7;
                return;
            }
            case 5:
                walker.FlagWaitState = 6;
                walker.MoveToCell(walker.WaitFlagCell, true);
                return;
            case 6:
                walker.FlagWaitState = 0;
                walker.Abort();
                return;
        }
    }

    /// <summary>
    /// <c>SettlerMovement::IsWaitFlagShipDockFlag</c> S 00657160: the ship of the settler's ship link (<c>+0xf8</c>) has a
    /// harbour (<c>Movement +0x60</c>) whose flag is the flag the walker waits at.
    /// [decision: closed — a step of the flag queue's update (SettlerMovement::Update), one call per waiting settler per tick]
    /// </summary>
    bool IsWaitFlagShipDockFlag(SettlerMovement walker, Settler owner) =>
        Navy is { } navy && navy.ShipById(owner.Ship) is { } ship && navy.HarbourById(ship.Movement.TargetHarbour) is { } h
        && h.Flag.Value == walker.WaitFlag;

    /// <summary>
    /// <c>NMovie::WaitForShip::Update</c> S 00777240, true when finished. The steps test the interpolator directly (a queued
    /// walker is always busy): 0x0f no parking cell → finished, else the walk to the parking cell (stop distance 1 when it
    /// started) → 0x16; arrived → stop distance cleared, fine walk to the parking spot → 0x19; arrived → 0x14; the parking cell
    /// released (<see cref="SettlerMovement.RecallFromParkingCell"/>) → <c>ReturnToLogicGrid</c> → 0x0e; arrived → the free path's
    /// A* byte set and the walk to the flag's cell → 0x18; arrived → finished.
    /// [decision: closed — a step of the flag queue's update (SettlerMovement::Update), one call per waiting settler per tick]
    /// </summary>
    static bool UpdateWaitForShip(SettlerMovement m)
    {
        bool still = !m.Interpolator.IsMoving;
        switch (m.WaitForShipStep)
        {
            case StepReturnToGrid:
                if (still)
                {
                    m.Rough.Path.Free.AstarMode = true;
                    m.WaitForShipStep = StepToFlag;
                    m.MoveToCell(m.WaitFlagCell, false);
                }
                return false;
            case StepStart:
                if (m.ParkingCell.X == -1) return true;
                m.WaitForShipStep = StepToParkingCell;
                if (m.MoveToCell(m.ParkingCell, false)) m.SetStopDistance(1);
                return false;
            case StepWait:
                if (m.ParkingCell.X == -1)
                {
                    m.WaitForShipStep = StepReturnToGrid;
                    if (m.Owner is { } owner) new ReturnToLogicGrid(owner).Start();
                }
                return false;
            case StepToParkingCell:
                if (still)
                {
                    m.ClearStopDistance();
                    m.MoveToFinePos(m.ParkingSpot);
                    m.WaitForShipStep = StepToParkingSpot;
                }
                return false;
            case StepToFlag:
                return still;
            case StepToParkingSpot:
                if (still) m.WaitForShipStep = StepWait;
                return false;
        }
        return false;
    }

    // ── Leaving ────────────────────────────────────────────────────────────────────────────────────────────────────

    /// <inheritdoc/>
    public void LeaveQueue(SettlerMovement walker)
    {
        if (walker.Owner is not Settler owner) return;
        if (Net.FlagById(new EntityId(walker.WaitFlag)) is { } flag) UnlinkWaitingSettler(flag, owner);
        else walker.DetachFromFlag();
        if (walker.Ship >= 0 && Navy?.ShipById(new EntityId(walker.Ship)) is { } ship) ShipCargo.UnlinkCargoSettler(ship, owner);
    }

    /// <inheritdoc/>
    public void SettlerDestroyed(SettlerMovement walker)
    {
        if (walker.Owner is not Settler owner) return;
        Navy?.ReleaseShipLink(owner);
        if (walker.IsQueued)
        {
            if (Net.FlagById(new EntityId(walker.WaitFlag)) is { } flag) UnlinkWaitingSettler(flag, owner);
            else walker.DetachFromFlag();
        }
        if (walker.Ship >= 0 && Navy?.ShipById(new EntityId(walker.Ship)) is { } ship) ShipCargo.UnlinkCargoSettler(ship, owner);
    }

    /// <summary>
    /// The queue part of <c>NNet::Flag::dtor</c> S 0066a8d0: every settler in the flag's waiting list unlinked
    /// (<see cref="UnlinkWaitingSettler"/>); its ship link and street mode stay.
    /// </summary>
    public void FlagDestroyed(Flag flag)
    {
        foreach (var id in flag.WaitingSettlers.ToArray())
            if (Settlers?.ById(id) is { } settler) UnlinkWaitingSettler(flag, settler);
        flag.WaitingSettlers.Clear();
    }
}
