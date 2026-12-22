using Core.Game.Map.Kernels;

namespace Core.Game.Settlers.Kernels;

/// <summary>
/// The flag queue and the ship side of a street walk (settlers-jobs.md §3.8.5, §3.8.6), implemented by the integration on
/// the street net and the navy: the kernel calls these at the original's points and keeps the fields the busy test reads.
/// </summary>
public interface IFlagQueue
{
    /// <summary>
    /// Rule 1 of <c>AdvanceStreetRoute</c> (S 00657b80): the walker stands on its route target; when the owner's virtual
    /// slot 1 agrees (its ship reference is valid) and a flag is on the cell, link it into the flag's waiter list
    /// (<c>StreetLink_LinkWaitingSettler</c>, which calls <see cref="SettlerMovement.BeginWaitAtFlag"/>) and return true.
    /// </summary>
    bool TryQueueAtRouteTarget(SettlerMovement walker);

    /// <summary>
    /// The ship case of rule 2: a flag with a valid harbour reference on the walker's cell, a next flag
    /// (<see cref="SettlerMovement.NextFlag"/>) with a harbour, and the shortest link between them a street with a ship
    /// route (<c>Street +0xe8</c>): link the walker into the current flag's waiter list and return true.
    /// </summary>
    bool TryQueueForShip(SettlerMovement walker);

    /// <summary>
    /// The queued branch of <c>SettlerMovement::Update</c> (S 00658140) once no move is running: the
    /// <see cref="SettlerMovement.FlagWaitState"/> machine (2 count ticks, more than one waiter after more than 10 ticks
    /// starts <c>WaitForShip</c> → 3; 3 replans when <c>(idLo + tick) % 23 == 0</c> and leaves through
    /// <c>ReturnToLogicGrid</c> → 5 when the next flag changed, → 7 when <c>WaitForShip</c> finished; 5 → 6 with a free
    /// walk (<c>astarMode</c> true) to the flag's cell; 6 → 0 and <see cref="SettlerMovement.Abort"/>).
    /// </summary>
    void UpdateQueued(SettlerMovement walker);

    /// <summary>
    /// <c>Abort</c>: unlink the walker from the flag's waiter list and, with a valid ship reference, from the ship's cargo
    /// list. The kernel clears <see cref="SettlerMovement.WaitFlag"/> and <see cref="SettlerMovement.Ship"/> afterwards.
    /// </summary>
    void LeaveQueue(SettlerMovement walker);

    /// <summary>
    /// The settler is destroyed (the base destructor S 006568b0 and <c>SettlerMovement::Destruct</c> S 00657050): its ship
    /// link (<c>Settler +0xf8</c>) released, then the walker unlinked from the flag it waits at and from the ship's cargo.
    /// </summary>
    void SettlerDestroyed(SettlerMovement walker);
}

/// <summary>
/// <c>ai::settlers::SettlerMovement</c> (0x1d8, ctor S 00657a80; settlers-jobs.md §2.9, §3.8): a settler's
/// <see cref="Movement"/> plus street routes, the flag queue fields and the walk starts the movies use.
/// <list type="bullet">
/// <item>Every walk start first leaves fine mode and stops the path mode (<c>ClearPosC8</c>, <c>StopMode40_Clear10</c>);
/// cell walks reset the owner's action timer (<c>StartRoughMove</c> S 00657480) whether or not the walk starts, fine walks
/// reset it too (<c>MoveToFinePos</c> S 006574d0).</item>
/// <item>A street walk is planned one leg at a time (<see cref="AdvanceStreetRoute"/>); each leg is a new rough walk, so
/// the carry restarts at every flag.</item>
/// </list>
/// </summary>
public sealed partial class SettlerMovement : Movement
{
    /// <summary>
    /// The movement of a settler created on <paramref name="cell"/>; walk starts reset <paramref name="ownerTimer"/>.
    /// </summary>
    public SettlerMovement(WalkWorld world, Func<float> speed, GridCell cell, ActionTimer ownerTimer)
        : base(world, speed, cell)
    {
        OwnerTimer = ownerTimer;
    }

    /// <summary>
    /// The owner's action timer (<c>Settler +0x18</c>).
    /// </summary>
    public ActionTimer OwnerTimer { get; }

    /// <summary>
    /// <c>+0x130</c>: the settler that owns the movement (set by <see cref="SettlerCore"/>).
    /// </summary>
    public SettlerCore? Owner { get; internal set; }

    /// <summary>
    /// The flag queue and ship side; null = this walker never queues.
    /// </summary>
    public IFlagQueue? FlagQueue { get; set; }

    /// <summary>
    /// Called where the original notifies the render scene of a new path (<c>NotifySettler_Slot5C</c>): presentation only.
    /// </summary>
    public Action<SettlerMovement>? PathChanged { get; set; }

    /// <summary>
    /// <c>+0x134</c>: presentation only.
    /// </summary>
    public bool RenderDirty { get; set; }

    /// <summary>
    /// <c>+0x138</c>: the final cell of a street walk.
    /// </summary>
    public GridCell RouteTarget { get; set; } = GridCell.None;

    /// <summary>
    /// <c>+0x140</c>: the next flag on the route, none for the last leg (kinds 0 and 2).
    /// </summary>
    public GridCell NextFlag { get; private set; } = GridCell.None;

    /// <summary>
    /// <c>+0x148</c>: the cell the current leg walks to.
    /// </summary>
    public GridCell NextWaypoint { get; private set; } = GridCell.None;

    /// <summary>
    /// <c>+0x150</c>: stop at the end of the current leg.
    /// </summary>
    public bool RouteEndRequested { get; set; }

    /// <summary>
    /// <c>+0x154</c>: 1 = was street-walking when it started to wait at a flag.
    /// </summary>
    public int StreetMode { get; set; }

    /// <summary>
    /// <c>+0x158</c>: the flag the walker is queued at (its id), −1 = not queued. A change calls <see cref="Movement.Changed"/>.
    /// </summary>
    public long WaitFlag
    {
        get => waitFlag;
        set
        {
            if (waitFlag == value) return;
            waitFlag = value;
            Changed?.Invoke();
        }
    }

    long waitFlag = -1;

    /// <summary>
    /// The cell of <see cref="WaitFlag"/> (<c>flag +0x28</c>), from which a queued walker plans.
    /// </summary>
    public GridCell WaitFlagCell { get; set; } = GridCell.None;

    /// <summary>
    /// <c>+0x178</c>: the ship the walker rides (its id), −1 = none. A change calls <see cref="Movement.Changed"/>.
    /// </summary>
    public long Ship
    {
        get => ship;
        set
        {
            if (ship == value) return;
            ship = value;
            Changed?.Invoke();
        }
    }

    long ship = -1;

    /// <summary>
    /// <c>+0x1bc</c>: the cell of the parking place at the flag (<c>FlagParking::FindFreeSpot</c>), (−1, −1) none.
    /// </summary>
    public GridCell ParkingCell { get; set; } = GridCell.None;

    /// <summary>
    /// <c>+0x1c4</c>: the fine position of the parking place, (−1, −1) none.
    /// </summary>
    public FinePoint ParkingSpot { get; set; } = new(-1, -1);

    /// <summary>
    /// The step of the <c>WaitForShip</c> movie (<c>+0x198</c>, its <c>Package</c> step at <c>+0x1a0</c>), run by the flag
    /// queue (<see cref="IFlagQueue.UpdateQueued"/>); 0 before its first start.
    /// </summary>
    public int WaitForShipStep { get; set; }

    /// <summary>
    /// <c>+0x1cc</c>: 0 none, 2 queued, 3 parked, 4 aboard a ship, 5/6 leaving the queue, 7 done. A change calls
    /// <see cref="Movement.Changed"/>.
    /// </summary>
    public int FlagWaitState
    {
        get => flagWaitState;
        set
        {
            if (flagWaitState == value) return;
            flagWaitState = value;
            Changed?.Invoke();
        }
    }

    int flagWaitState;

    /// <summary>
    /// <c>+0x1d0</c>.
    /// </summary>
    public int FlagWaitTicks { get; set; }

    /// <summary>
    /// <c>+0x1d4</c>: the stop distance while on a street route.
    /// </summary>
    public int StreetStopDistance { get; set; }

    /// <summary>
    /// Queued at a flag: the wait flag reference is valid.
    /// </summary>
    public bool IsQueued => WaitFlag >= 0;

    /// <summary>
    /// Aboard: a valid ship reference and <see cref="FlagWaitState"/> 4.
    /// </summary>
    public bool IsAboard => Ship >= 0 && FlagWaitState == 4;

    /// <summary>
    /// <c>SettlerMovement::IsBusy</c> S 00657570: queued, aboard, or <c>progress &gt;= 0</c>. Leaf walk movies are finished
    /// when this is false.
    /// </summary>
    [Sadk.Engine.ModApi(Since = "0.4")]
    public bool IsBusy => IsQueued || IsAboard || Interpolator.IsMoving;

    // SettlerMovement::ClearPosC8 S 00772f80 and StopMode40_Clear10 S 00772ff0, the prologue of every walk start
    void LeaveCurrentModes()
    {
        if (Fine.Moving) Fine.ClearCurrentCell();
        if (Rough.Path.Mode == PathMode.Street) StopPathMode();
        if (Rough.Path.Mode == PathMode.Free) StopPathMode();
    }

    void StopPathMode()
    {
        Rough.Path.Mode = PathMode.None;
        Rough.Moving = false;
    }

    // StartMode1_From128 S 00772fc0 / StartMode2_From128 S 00772f90
    void SeatRough(PathMode mode)
    {
        HoldStep = false;
        Rough.SetCurrentCell(Cell);
        Rough.Path.Mode = mode;
    }

    /// <summary>
    /// <c>SettlerMovement::StartRoughMove(target)</c> S 00657480: reset the owner's action timer, start the rough move;
    /// on success mark the path changed.
    /// </summary>
    public bool StartRoughMove(GridCell target)
    {
        OwnerTimer.Reset();
        if (!Rough.StartMoveTo(target)) return false;
        RenderDirty = true;
        PathChanged?.Invoke(this);
        return true;
    }

    /// <summary>
    /// <c>SettlerMovement::MoveToCell(cell, astarMode)</c> S 00658000: leave the current modes; already on the cell →
    /// true; a true <paramref name="astarMode"/> sets the free path's byte (false does not write it); free path mode on the
    /// logic cell; <see cref="StartRoughMove"/>.
    /// </summary>
    public bool MoveToCell(GridCell cell, bool astarMode)
    {
        LeaveCurrentModes();
        if (Cell == cell) return true;
        if (astarMode) Rough.Path.Free.AstarMode = true;
        SeatRough(PathMode.Free);
        return StartRoughMove(cell);
    }

    /// <summary>
    /// <c>SettlerMovement::MoveToFinePos(pos)</c> S 006574d0: reset the owner's action timer, leave the current modes; if
    /// not already at <paramref name="pos"/>: fine mode on the current fine position and a straight fine walk (false when
    /// it cannot start; fine mode then stays set). Already there: fine mode stays off, true.
    /// </summary>
    public bool MoveToFinePos(FinePoint pos)
    {
        OwnerTimer.Reset();
        LeaveCurrentModes();
        if (FinePos != pos)
        {
            HoldStep = false;
            Fine.SetCurrentCell(FinePos);
            if (!Fine.StartMoveTo(pos)) return false;
            RenderDirty = true;
            PathChanged?.Invoke(this);
        }
        return true;
    }

    /// <summary>
    /// <c>SettlerMovement::MoveToCellCenter(cell)</c> S 00657f10: <see cref="MoveToFinePos"/> to the cell's centre.
    /// </summary>
    public bool MoveToCellCenter(GridCell cell) => MoveToFinePos(World.Grid.CenterOf(cell));

    /// <summary>
    /// <c>SettlerMovement::StopAndIsCellCentered</c> S 00657ea0: leave the current modes (a running step is not reset), then
    /// whether the fine position is the centre of the logic cell.
    /// </summary>
    public bool StopAndIsCellCentered()
    {
        LeaveCurrentModes();
        return FinePos == World.Grid.CenterOf(Cell);
    }

    /// <summary>
    /// <c>SettlerMovement::StartStreetMoveTo(target)</c> S 00657f50: leave the current modes, street path mode on the logic
    /// cell, route target, <see cref="AdvanceStreetRoute"/>. A walker already on <paramref name="target"/> gets true; when the
    /// route call returned false the route target and the modes are cleared first.
    /// </summary>
    public bool StartStreetMoveTo(GridCell target)
    {
        LeaveCurrentModes();
        SeatRough(PathMode.Street);
        RouteTarget = target;
        bool result = AdvanceStreetRoute();
        if (Cell == target)
        {
            if (!result)
            {
                RouteTarget = GridCell.None;
                LeaveCurrentModes();
            }
            result = true;
        }
        return result;
    }

    /// <summary>
    /// <c>SettlerMovement::AdvanceStreetRoute</c> S 00657b80, at a walk start and whenever a leg ends: on the route target
    /// (or with <see cref="RouteEndRequested"/>) only the queue at the target can follow; otherwise, unless the walker
    /// stands exactly at its street stop distance from the target, plan the next leg, take the ship queue if it applies,
    /// and start the rough move to the next waypoint. True when it queued or started a walk.
    /// </summary>
    public bool AdvanceStreetRoute()
    {
        if (Cell == RouteTarget || RouteEndRequested)
        {
            if (Cell == RouteTarget && FlagQueue?.TryQueueAtRouteTarget(this) == true) return true;
        }
        else if (StreetStopDistance == 0 || World.Grid.Distance(Cell, RouteTarget) != StreetStopDistance)
        {
            PlanStreetRoute();
            if (FlagQueue?.TryQueueForShip(this) == true) return true;
            if (!NextWaypoint.IsNone) return StartRoughMove(NextWaypoint);
        }
        return false;
    }

    /// <summary>
    /// <c>SettlerMovement::PlanStreetRoute</c> S 00657360: plan from the flag the walker waits at, or else from its cell,
    /// to <see cref="RouteTarget"/>. Kinds 1 and 3 set next flag and next waypoint to the plan's cell; kinds 0 and 2 only
    /// the waypoint; failure clears both.
    /// </summary>
    public void PlanStreetRoute()
    {
        var from = IsQueued ? WaitFlagCell : Cell;
        var net = Streets ?? throw new InvalidOperationException("a street walk without a street network");
        var plan = net.Plan(from, RouteTarget, Rough.Path.Street.CurrentStreet);
        if (!plan.Planned)
        {
            NextFlag = GridCell.None;
            NextWaypoint = GridCell.None;
        }
        else if (plan.Kind is 1 or 3)
        {
            NextFlag = plan.Next;
            NextWaypoint = plan.Next;
        }
        else
        {
            NextFlag = GridCell.None;
            NextWaypoint = plan.Next;
        }
    }

    /// <summary>
    /// The next flag of the route is the route target (<c>IsNextFlagRouteTarget</c>): the leg in progress is the last one
    /// to a flag.
    /// </summary>
    public bool IsNextFlagRouteTarget => !NextFlag.IsNone && RouteTarget == NextFlag;

    /// <summary>
    /// <c>SettlerMovement::HasStopDistance</c> S 006572d0: the active stop distance (street mode: the street one) is set.
    /// </summary>
    public bool HasStopDistance => (Rough.Path.Mode == PathMode.Street ? StreetStopDistance : StopDistance) != 0;

    /// <summary>
    /// <c>SettlerMovement::SetStopDistance(n)</c> S 00657640: street mode writes <see cref="StreetStopDistance"/>, and the
    /// base stop distance as well when the next flag is the route target; other modes the base stop distance.
    /// </summary>
    public void SetStopDistance(int n)
    {
        if (Rough.Path.Mode != PathMode.Street)
        {
            StopDistance = n;
            return;
        }
        StreetStopDistance = n;
        if (IsNextFlagRouteTarget) StopDistance = n;
    }

    /// <summary>
    /// <c>SettlerMovement::ClearStopDistance</c> S 00657680: zeroes the fields <see cref="SetStopDistance"/> writes.
    /// </summary>
    public void ClearStopDistance()
    {
        if (Rough.Path.Mode != PathMode.Street)
        {
            StopDistance = 0;
            return;
        }
        StreetStopDistance = 0;
        if (IsNextFlagRouteTarget) StopDistance = 0;
    }

    /// <summary>
    /// <c>SettlerMovement::IsAtStopDistance</c> S 006572f0: street mode <c>HexDistance(routeTarget, cell) ==
    /// streetStopDistance</c> (so with no stop distance: standing on the target); otherwise the mover's test.
    /// </summary>
    public bool IsAtStopDistance() =>
        Rough.Path.Mode == PathMode.Street
            ? World.Grid.Distance(RouteTarget, Cell) == StreetStopDistance
            : IsAtStopDistanceOfMover();

    /// <summary>
    /// <c>SettlerMovement::CancelRoute</c> S 006583d0: neither queued nor aboard → the street path stops at the next flag of
    /// the owner (<see cref="StreetPath.NoReplanAtFlags"/>) and no further leg starts (<see cref="RouteEndRequested"/>);
    /// queued or aboard → <see cref="Abort"/>.
    /// </summary>
    public void CancelRoute()
    {
        if (!IsQueued && !IsAboard)
        {
            Rough.Path.Street.NoReplanAtFlags = true;
            RouteEndRequested = true;
            return;
        }
        Abort();
    }

    /// <summary>
    /// <c>SettlerMovement::Abort</c> S 00658070: stop a running move (fine or rough), leave the flag queue (and the ship's
    /// cargo list), clear a set stop distance, <see cref="StreetMode"/>, <see cref="RouteEndRequested"/> and the render flag.
    /// </summary>
    public void Abort()
    {
        if (Interpolator.IsMoving)
        {
            if (!Fine.Moving) Rough.Stop();
            else Fine.Stop();
        }
        if (IsQueued)
        {
            FlagQueue?.LeaveQueue(this);
            WaitFlag = -1;
            WaitFlagCell = GridCell.None;
            Ship = -1;
        }
        if (HasStopDistance) ClearStopDistance();
        StreetMode = 0;
        RouteEndRequested = false;
        RenderDirty = false;
    }

    /// <summary>
    /// <c>SettlerMovement::BeginWaitAtFlag(flag)</c> S 006571e0, called by the flag when it links the walker into its waiter
    /// list: the wait flag, <see cref="FlagWaitState"/> 2, <see cref="FlagWaitTicks"/> 0; a street walker remembers
    /// <see cref="StreetMode"/> 1 and leaves the street path mode; with no path mode and no fine move
    /// <see cref="StreetMode"/> becomes 0; a free walker keeps it. The parking spot (<c>FlagParking::FindFreeSpot</c>, one
    /// random draw, and <c>OccupySpot</c>) is the caller's, taken before this call as in the original.
    /// </summary>
    public void BeginWaitAtFlag(long flag, GridCell flagCell)
    {
        WaitFlag = flag;
        WaitFlagCell = flagCell;
        if (Rough.Path.Mode == PathMode.Street)
        {
            StreetMode = 1;
            StopPathMode();
        }
        else if (Rough.Path.Mode != PathMode.Free && !Fine.Moving)
        {
            StreetMode = 0;
        }
        FlagWaitTicks = 0;
        FlagWaitState = 2;
    }

    /// <summary>
    /// The movement's half of <c>SettlerMovement::DetachFromFlag</c> S 006575c0 (the flag gives the parking spot back first,
    /// <c>FlagParking::ReleaseSpot</c> S 0066d0d0): the wait flag reference cleared, parking spot and cell (−1, −1),
    /// <see cref="FlagWaitState"/> 0.
    /// </summary>
    public void DetachFromFlag()
    {
        WaitFlag = -1;
        WaitFlagCell = GridCell.None;
        ParkingSpot = new FinePoint(-1, -1);
        ParkingCell = GridCell.None;
        FlagWaitState = 0;
    }

    /// <summary>
    /// <c>SettlerMovement::RecallFromParkingCell</c> S 00657330 (the call-out of <c>NavyCargo::LoadAtHarbor</c>): the parking cell
    /// released (−1, −1; the fine spot stays taken), wait state 2 becomes 7. A parked walker's <c>WaitForShip</c> then walks
    /// back to the flag.
    /// </summary>
    public void RecallFromParkingCell()
    {
        ParkingCell = GridCell.None;
        if (FlagWaitState == 2) FlagWaitState = 7;
    }

    /// <summary>
    /// The movement's half of <c>SettlerMovement::EnterShip(ship, unlinkFromFlag)</c> S 00657cd0 (the flag unlink comes first): a
    /// running move stopped (rough or fine), the path modes left, a set stop distance cleared, <see cref="FlagWaitState"/> 4. The
    /// ship reference and <see cref="StreetMode"/> are not touched: the cargo links the ship, and <c>DisembarkAt</c> restarts a
    /// street walk from the street mode.
    /// </summary>
    public void EnterShip()
    {
        if (Interpolator.IsMoving)
        {
            if (!Fine.Moving) Rough.Stop();
            else Fine.Stop();
        }
        LeaveCurrentModes();
        if (HasStopDistance) ClearStopDistance();
        FlagWaitState = 4;
    }

    /// <summary>
    /// The street restart of <c>SettlerMovement::DisembarkAt</c> S 00657d90: street path mode on the logic cell
    /// (<c>StartMode2_From128</c> S 00772f90), then <see cref="AdvanceStreetRoute"/> toward the kept route target.
    /// </summary>
    public bool RestartStreetRoute()
    {
        SeatRough(PathMode.Street);
        return AdvanceStreetRoute();
    }

    /// <summary>
    /// <c>SettlerMovement::Update</c> S 00658140, step 2 of <c>Settler::Update</c>. Not queued and not aboard, while moving:
    /// <see cref="Movement.UpdateMovement"/>; when that stopped the mover, a street walk continues with
    /// <see cref="AdvanceStreetRoute"/> (in the same tick, so the next leg's first advance is in the next tick), copying the
    /// street stop distance to the base one when the new leg is the last to a flag; otherwise the end request and the
    /// render flag are cleared. Queued: a running move is finished first, then <see cref="IFlagQueue.UpdateQueued"/>.
    /// </summary>
    public void Update()
    {
        if (!IsQueued)
        {
            if (IsAboard || !Interpolator.IsMoving) return;
            if (UpdateMovement()) PathChanged?.Invoke(this);
            if (Interpolator.IsMoving) return;
            if (Rough.Path.Mode == PathMode.Street && AdvanceStreetRoute())
            {
                if (Rough.Path.Mode == PathMode.Street && IsNextFlagRouteTarget && HasStopDistance)
                    StopDistance = StreetStopDistance;
            }
            else
            {
                RouteEndRequested = false;
                RenderDirty = false;
            }
            return;
        }
        if (Interpolator.IsMoving)
        {
            if (UpdateMovement()) PathChanged?.Invoke(this);
            if (Interpolator.IsMoving) return;
        }
        FlagQueue?.UpdateQueued(this);
    }
}
