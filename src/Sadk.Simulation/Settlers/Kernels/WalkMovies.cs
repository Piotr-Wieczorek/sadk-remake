using Sadk.Engine;
using Core.Game.Map.Kernels;

namespace Core.Game.Settlers.Kernels;

/// <summary>
/// <c>NMovie::MoveToPosition</c> (vftable S 0083451c): a free walk to a cell, <c>MoveToCell(cell, astarMode false)</c>
/// (S 00777ac0); finished when the movement is not busy (S 00777c50).
/// </summary>
/// <remarks>
/// <para>
/// The leaf walks finish when the movement is not busy (SettlerMovement::IsBusy false: S 00777c50, S 007780f0, the forwarding
/// Update S 00777590 of MoveToWorkingPlace) and keep no state of their own (settlers-jobs.md §3.5.5).
/// </para>
/// </remarks>
[ModApi]
public sealed class MoveToPosition(SettlerCore owner) : Movie(owner), IArgMovie<GridCell>
{
    /// <summary>
    /// Starts the walk; false when it cannot start.
    /// </summary>
    public bool Start(GridCell target) => Owner.Movement.MoveToCell(target, false);

    /// <inheritdoc/>
    public override bool Update() => !Owner.Movement.IsBusy;
}

/// <summary>
/// <c>NMovie::MoveToFinePosition</c> (vftable S 00834774): <c>MoveToFinePos(pos)</c> (S 00779630); finished when the
/// movement is not busy.
/// </summary>
[ModApi]
public sealed class MoveToFinePosition(SettlerCore owner) : Movie(owner), IArgMovie<FinePoint>
{
    /// <summary>
    /// Starts the fine walk; false when it cannot start.
    /// </summary>
    public bool Start(FinePoint target) => Owner.Movement.MoveToFinePos(target);

    /// <inheritdoc/>
    public override bool Update() => !Owner.Movement.IsBusy;
}

/// <summary>
/// <c>NMovie::ReturnToLogicGrid</c> (vftable S 008345bc): <c>Start</c> S 00777c70 clears a set stop distance and fine-walks
/// to the centre of the rough mover's current cell (the cell of the last cell-grid walk) when that cell is inside the map,
/// else to the centre of the logic cell; finished when the movement is not busy.
/// </summary>
[ModApi]
public sealed class ReturnToLogicGrid(SettlerCore owner) : Movie(owner)
{
    /// <inheritdoc/>
    public override bool Start()
    {
        var m = Owner.Movement;
        if (m.HasStopDistance) m.ClearStopDistance();
        var rough = m.Rough.CurrentCell;
        return m.World.Grid.InMap(rough) ? m.MoveToCellCenter(rough) : m.MoveToCellCenter(m.Cell);
    }

    /// <inheritdoc/>
    public override bool Update() => !Owner.Movement.IsBusy;
}

/// <summary>
/// <c>NMovie::MoveToStreetPosition</c> (S 007780e0, <c>Update</c> S 007780f0) and <c>MoveToWorkingPlace</c> (S 007775a0,
/// S 00777590): a street walk (<c>StartStreetMoveTo</c>) to the owner's virtual target cell (slot 11: a worker's
/// workplace flag, a builder's site flag, a carrier's waiting cell <c>Street +0x28</c>), or to a given cell; finished when
/// the movement is not busy.
/// </summary>
public sealed class MoveToStreetPosition(SettlerCore owner, Func<GridCell> workingPlaceCell) : Movie(owner), IArgMovie<GridCell>
{
    /// <summary>
    /// Street-walks to the owner's virtual target cell.
    /// </summary>
    public override bool Start() => Owner.Movement.StartStreetMoveTo(workingPlaceCell());

    /// <summary>
    /// Street-walks to <paramref name="target"/>.
    /// </summary>
    public bool Start(GridCell target) => Owner.Movement.StartStreetMoveTo(target);

    /// <inheritdoc/>
    public override bool Update() => !Owner.Movement.IsBusy;
}

/// <summary>
/// <c>NMovie::LeaveBuilding</c> (<c>Start</c> S 00776f40, <c>Update</c> S 00776eb0; settlers-jobs.md §3.5.5):
/// <list type="bullet">
/// <item>A worker at its idle position runs its leave-from-idle movie (step 1; given by the integration with the idle test,
/// null for other settlers).</item>
/// <item>Otherwise <c>F</c> = the cell one step in direction 1: the owner's flag on <c>F</c> → free-walk there (step 0x20).
/// Else for <c>d</c> = 0, 1, 2: the owner's flag on the neighbour of <c>F</c> in direction <c>d</c> → free-walk one step in
/// direction <c>d</c> from the current cell (step 0x21), then, when idle, one more in direction 1 (step 0x20). None:
/// walk to <c>F</c> (step 0x20). All walks pass <c>astarMode</c> true.</item>
/// <item>Finished when the movement is idle in step 0x20.</item>
/// </list>
/// </summary>
public sealed partial class LeaveBuilding(SettlerCore owner, IFlagWorld flags, Movie? leaveFromIdle = null, Func<bool>? atIdlePosition = null)
    : MoviePackage(owner)
{
    /// <inheritdoc/>
    public override bool Start()
    {
        if (leaveFromIdle is not null && atIdlePosition is not null && atIdlePosition())
            return StartStep(leaveFromIdle, MovieSteps.LeaveFromIdleSpot);
        var m = Owner.Movement;
        var grid = m.World.Grid;
        var front = grid.Step(m.Cell, 1);
        if (flags.OwnFlagAt(Owner, front) >= 0)
        {
            CurrentStep = MovieSteps.LeaveStraight;
            return m.MoveToCell(front, true);
        }
        for (int d = 0; d < 3; d++)
        {
            if (flags.OwnFlagAt(Owner, grid.Step(front, d)) < 0) continue;
            CurrentStep = MovieSteps.LeaveSideways;
            return m.MoveToCell(grid.Step(m.Cell, d), true);
        }
        CurrentStep = MovieSteps.LeaveStraight;
        return m.MoveToCell(front, true);
    }

    /// <inheritdoc/>
    public override bool Update()
    {
        if (CurrentStep == MovieSteps.LeaveFromIdleSpot) return leaveFromIdle!.Update();
        var m = Owner.Movement;
        if (m.IsBusy) return false;
        if (CurrentStep != MovieSteps.LeaveSideways) return true;
        CurrentStep = MovieSteps.LeaveStraight;
        m.MoveToCell(m.World.Grid.Step(m.Cell, 1), true);
        return false;
    }
}

/// <summary>
/// <c>NMovie::EnterBuilding</c> (<c>Start</c> S 00777500, <c>Update</c> S 00778c20; settlers-jobs.md §3.5.5): <c>Start</c>
/// fails when a building stands on the settler's cell, else free-walks one step in direction 4. <c>Update</c>, when the
/// movement is idle: state 0 — the building on the cell; with a door offset direction one more step that way (state 1),
/// else the owner is notified (virtual slot 8) and the movie finishes; no building: finished without notification. State 1
/// — notify with the building one step in direction 1, if any; finished. Both walks pass <c>astarMode</c> true.
/// </summary>
public sealed partial class EnterBuilding(SettlerCore owner, IBuildingWorld buildings) : Movie(owner)
{
    /// <summary>
    /// <c>+0x08</c>: 0 walking in, 1 walking through the door offset.
    /// </summary>
    public int State { get; private set; }

    /// <inheritdoc/>
    public override bool Start()
    {
        State = 0;
        var m = Owner.Movement;
        if (buildings.BuildingAt(m.Cell) >= 0) return false;
        return m.MoveToCell(m.World.Grid.Step(m.Cell, 4), true);
    }

    /// <inheritdoc/>
    public override bool Update()
    {
        var m = Owner.Movement;
        if (m.IsBusy) return false;
        if (State == 0)
        {
            long b = buildings.BuildingAt(m.Cell);
            if (b >= 0)
            {
                int dir = buildings.EntranceDirection(b);
                if (dir >= 0)
                {
                    m.MoveToCell(m.World.Grid.Step(m.Cell, dir), true);
                    State = 1;
                    return false;
                }
                buildings.OnEnteredBuilding(Owner, b);
            }
            return true;
        }
        long door = buildings.BuildingAt(m.World.Grid.Step(m.Cell, 1));
        if (door >= 0) buildings.OnEnteredBuilding(Owner, door);
        return true;
    }
}

/// <summary>
/// <c>NMovie::GoToWorkingPlace</c> (<c>Start</c> S 00779e70, <c>Update</c> S 00779f20): step 2 = the street walk to the
/// owner's virtual target cell; when it ends, a settler not exactly at its stop distance from the route target
/// (<c>IsAtStopDistance</c>; with none: not standing on the target) finishes the movie, otherwise step 3 =
/// <see cref="EnterBuilding"/>, finished when that is.
/// </summary>
public sealed partial class GoToWorkingPlace(SettlerCore owner, MoveToStreetPosition moveToWorkingPlace, EnterBuilding enterBuilding)
    : MoviePackage(owner)
{
    /// <inheritdoc/>
    public override bool Start() => StartStep(moveToWorkingPlace, MovieSteps.WalkToWorkingPlace);

    /// <inheritdoc/>
    public override bool Update()
    {
        if (CurrentStep == MovieSteps.WalkToWorkingPlace)
        {
            if (moveToWorkingPlace.Update())
            {
                if (!Owner.Movement.IsAtStopDistance()) return true;
                StartStep(enterBuilding, MovieSteps.EnterBuilding);
            }
            return false;
        }
        return CurrentStep == MovieSteps.EnterBuilding && enterBuilding.Update();
    }
}
