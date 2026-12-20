using Core.Game.Map.Kernels;

namespace Core.Game.Settlers.Kernels;

/// <summary>
/// What every walker of one world shares: the grid, the terrain and the free-path search with the world's generator.
/// </summary>
public sealed class WalkWorld(IHexGrid grid, IWalkTerrain terrain, FreePathFinder freePaths)
{
    /// <summary>
    /// The hex geometry.
    /// </summary>
    public IHexGrid Grid { get; } = grid;

    /// <summary>
    /// Walkability, water, deposit bits and heights.
    /// </summary>
    public IWalkTerrain Terrain { get; } = terrain;

    /// <summary>
    /// The free walkers' path search (the shared <c>NMap::AStar</c>).
    /// </summary>
    public FreePathFinder FreePaths { get; } = freePaths;
}

/// <summary>
/// <c>NMovement::Rough</c> (<c>movement +0x10</c>; settlers-jobs.md §3.8.2): the cell-grid mover.
/// </summary>
public sealed partial class RoughMover
{
    readonly Movement m;

    internal RoughMover(Movement movement)
    {
        m = movement;
        Path.Owner = movement;
    }

    /// <summary>
    /// <c>+0x0c</c>: set when placed on a cell by a walk start, cleared when a walk is stopped for another one.
    /// </summary>
    public bool Moving { get; internal set; }

    /// <summary>
    /// <c>+0x10</c>: the cell the current step starts from.
    /// </summary>
    public GridCell StepCell { get; private set; }

    /// <summary>
    /// <c>+0x18</c>: the cell the current step goes to.
    /// </summary>
    public GridCell RequestedCell { get; private set; }

    /// <summary>
    /// <c>+0x20</c> (<c>movement +0x30</c>): the cell reached last; changes only when a step completes.
    /// </summary>
    public GridCell CurrentCell { get; private set; }

    /// <summary>
    /// <c>+0x28</c> (<c>movement +0x38</c>): the target of the current walk or leg.
    /// </summary>
    public GridCell FinalTarget { get; private set; } = GridCell.None;

    /// <summary>
    /// <c>+0x30</c> (<c>movement +0x40</c>): the free or street path.
    /// </summary>
    public RoughPath Path { get; } = new();

    /// <summary>
    /// <c>Rough::SetCurrentCell</c> S 007739e0: current and step cell, moving.
    /// </summary>
    public void SetCurrentCell(GridCell c)
    {
        CurrentCell = c;
        StepCell = c;
        Moving = true;
    }

    bool PathCanContinue() =>
        Path.Mode == PathMode.Street ? Path.Street.CanAdvance(m.Streets!) : Path.Free.CanContinue;

    /// <summary>
    /// <c>Rough::StartMoveTo(target)</c> S 00773c10: already there → only the requested cell, false. Else plan the path;
    /// when it can go on, zero the interpolator (the carry does not cross walks), store the final target and pop cells
    /// until a step of non-zero distance begins; true. Otherwise reset the path; false.
    /// </summary>
    public bool StartMoveTo(GridCell target)
    {
        var cur = CurrentCell;
        if (m.World.Grid.Distance(target, cur) == 0)
        {
            RequestedCell = target;
            return false;
        }
        Path.SetTarget(cur, target, m.World.FreePaths, m.Streets);
        if (!PathCanContinue())
        {
            Path.Reset();
            return false;
        }
        m.Interpolator.Zero();
        FinalTarget = target;
        while (!BeginStep(Path.PopNextCell())) { }
        return true;
    }

    /// <summary>
    /// <c>Rough::BeginStep(next)</c> S 00773a40: <c>progress = carry</c>; the step goes from the current cell to
    /// <paramref name="next"/>; false for distance 0; else the step rate of <see cref="StepRate.Cell"/> with the land
    /// slope factor and the walker's speed.
    /// </summary>
    bool BeginStep(GridCell next)
    {
        m.Interpolator.SyncValue();
        StepCell = CurrentCell;
        RequestedCell = next;
        int dist = m.World.Grid.Distance(RequestedCell, StepCell);
        if (dist == 0) return false;
        float speed = m.Speed();
        float factor = m.World.Terrain.Walk.CellStepFactor(m.World.Grid, m.World.Terrain, StepCell, RequestedCell);
        if (m.StepSpeed is { } adjust) (factor, speed) = adjust(false, factor, speed);
        m.Interpolator.StepRate = StepRate.Cell(dist, factor, speed);
        return true;
    }

    /// <summary>
    /// <c>Rough::UpdateStep(hold)</c> S 00773cd0: advance; unless <c>progress &gt; 1</c>, nothing more. Else commit the
    /// step (<see cref="CurrentCell"/> = the requested cell), let the path react (free: clear "new path"; street:
    /// <c>ReplanFromCurrentCell</c>), and when the path can go on and not holding begin the next step; otherwise reset
    /// interpolator and path (the walk ends). Returns the "path changed" flag for the presentation.
    /// </summary>
    public bool UpdateStep(bool hold)
    {
        m.Interpolator.Advance();
        if (m.Interpolator.Progress <= 1f) return false;
        CurrentCell = RequestedCell;
        if (Path.Mode == PathMode.Free) Path.Free.NewPath = false;
        else if (m.Streets is { } net) Path.Street.ReplanFromCurrentCell(net);
        if (PathCanContinue() && !hold)
        {
            BeginStep(Path.PopNextCell());
            return Path.Mode != PathMode.Street ? Path.Free.NewPath : Path.Street.ReplanPending;
        }
        m.Interpolator.Reset();
        Path.Reset();
        return false;
    }

    /// <summary>
    /// <c>Rough::Stop</c> S 00773a20: immediate; interpolator reset, path emptied, the cells stay.
    /// </summary>
    public void Stop()
    {
        m.Interpolator.Reset();
        Path.Reset();
    }
}

/// <summary>
/// <c>NMovement::Fine</c> (<c>movement +0xc8</c>; settlers-jobs.md §3.8.4): the fine-grid mover. Its <see cref="Moving"/>
/// byte (<c>movement +0xd4</c>) selects the fine branch of the movement update and stays set after a fine walk ends: the
/// <b>fine-mode latch</b>, cleared by the next walk start of any kind.
/// </summary>
public sealed partial class FineMover
{
    readonly Movement m;

    internal FineMover(Movement movement) => m = movement;

    /// <summary>
    /// <c>+0x0c</c> (<c>movement +0xd4</c>): fine mode. A change is a change of the walker's motion sample
    /// (<see cref="Movement.Moved"/>).
    /// </summary>
    public bool Moving
    {
        get => moving;
        private set
        {
            if (moving == value) return;
            moving = value;
            m.Moved?.Invoke();
        }
    }

    bool moving;

    /// <summary>
    /// <c>+0x10</c>: the fine position the current step starts from.
    /// </summary>
    public FinePoint StepPos { get; private set; }

    /// <summary>
    /// <c>+0x18</c>: the fine position the current step goes to.
    /// </summary>
    public FinePoint RequestedPos { get; private set; }

    /// <summary>
    /// <c>+0x20</c> (<c>movement +0xe8</c>): the fine position reached last; (−1, −1) when fine mode is cleared.
    /// </summary>
    public FinePoint CurrentPos { get; private set; } = new(-1, -1);

    /// <summary>
    /// <c>+0x28</c> (<c>movement +0xf0</c>): the target of the current fine walk.
    /// </summary>
    public FinePoint FinalTarget { get; private set; } = new(-1, -1);

    /// <summary>
    /// The straight fine path.
    /// </summary>
    public FinePath Path { get; } = new();

    /// <summary>
    /// <c>Fine::SetCurrentCell</c> S 00773e70: fine mode on, current and step position.
    /// </summary>
    public void SetCurrentCell(FinePoint p)
    {
        Moving = true;
        CurrentPos = p;
        StepPos = p;
    }

    /// <summary>
    /// <c>Fine::ClearCurrentCell</c> S 00774040: fine mode off, current position (−1, −1).
    /// </summary>
    public void ClearCurrentCell()
    {
        Moving = false;
        CurrentPos = new FinePoint(-1, -1);
    }

    /// <summary>
    /// <c>Fine::StartMoveTo(target)</c> S 00774050: already there → only the requested position, false. Else build the
    /// straight path; when it is valid with a step, zero the interpolator, store the target and pop until a step of
    /// non-zero distance begins; true. Otherwise reset the path; false.
    /// </summary>
    public bool StartMoveTo(FinePoint target)
    {
        var cur = CurrentPos;
        if (m.World.Grid.Distance(target, cur) == 0)
        {
            RequestedPos = target;
            return false;
        }
        Path.SetTarget(m.World.Grid, cur, target);
        if (!Path.CanContinue)
        {
            Path.Reset();
            return false;
        }
        m.Interpolator.Zero();
        FinalTarget = target;
        while (!BeginStep(Path.PopNextCell())) { }
        return true;
    }

    // Fine::BeginStep S 00773ec0
    bool BeginStep(FinePoint next)
    {
        m.Interpolator.SyncValue();
        StepPos = CurrentPos;
        RequestedPos = next;
        int dist = m.World.Grid.Distance(RequestedPos, StepPos);
        if (dist == 0) return false;
        float speed = m.Speed();
        float factor = m.World.Terrain.Walk.FineStepFactor(m.World.Terrain, StepPos, RequestedPos);
        if (m.StepSpeed is { } adjust) (factor, speed) = adjust(true, factor, speed);
        m.Interpolator.StepRate = StepRate.Fine(dist, factor, speed);
        return true;
    }

    /// <summary>
    /// <c>Fine::UpdateStep(hold)</c> S 007740f0: advance; at <c>progress &gt; 1</c> commit the position, then the next
    /// step when the path has one and not holding, else reset interpolator and path. Always false.
    /// </summary>
    public bool UpdateStep(bool hold)
    {
        m.Interpolator.Advance();
        if (m.Interpolator.Progress > 1f)
        {
            CurrentPos = RequestedPos;
            if (Path.CanContinue && !hold)
            {
                BeginStep(Path.PopNextCell());
                return false;
            }
            m.Interpolator.Reset();
            Path.Reset();
        }
        return false;
    }

    /// <summary>
    /// <c>Fine::Stop</c> S 00773ea0: interpolator reset, path emptied; fine mode and position stay.
    /// </summary>
    public void Stop()
    {
        m.Interpolator.Reset();
        Path.Reset();
    }
}

/// <summary>
/// <c>ai::movement::Movement</c> (0x130; settlers-jobs.md §2.9, §3.8.2): one interpolator shared by a cell-grid mover and
/// a fine-grid mover, the stop distance, the hold byte and the walker's logic cell and fine position.
/// <para>
/// The logic cell and the fine position change only when a step completes; between, only the interpolator's progress
/// changes, which the presentation interpolates.
/// </para>
/// </summary>
public partial class Movement
{
    /// <summary>
    /// A movement on <paramref name="cell"/>; <paramref name="speed"/> returns the walker's base speed scaled for its owner
    /// (<c>cfg SettlerSpeed</c> times the sacrifice factor of its kind), asked at every step start.
    /// </summary>
    public Movement(WalkWorld world, Func<float> speed, GridCell cell)
    {
        World = world;
        Speed = speed;
        Rough = new RoughMover(this);
        Fine = new FineMover(this);
        Interpolator.MovingChanged = OnInterpolatorMovingChanged;
        SetCellPosition(cell);
    }

    void OnInterpolatorMovingChanged() => Changed?.Invoke();

    /// <summary>
    /// Called where the walker's state that the presentation draws and reads besides the motion changes
    /// (docs/remake/sim-boundary.md §4.4): its cell, the start and the end of the movement, and in a
    /// <see cref="SettlerMovement"/> the flag queue and the ship. The settler marks itself and its render inputs for the
    /// announcement after the tick (<c>SettlerSystem.MarkRenderInputs</c>). Presentation bookkeeping: the simulation's results
    /// do not depend on it.
    /// </summary>
    internal Action? Changed { get; set; }

    /// <summary>
    /// Called where only the walker's motion sample changes (its fine position, fine mode, the path mode): the settler marks
    /// itself for the next collection without its render inputs (<c>SettlerSystem.MarkMotion</c>). Bookkeeping as
    /// <see cref="Changed"/>.
    /// </summary>
    internal Action? Moved { get; set; }

    /// <summary>
    /// The world's shared walking services.
    /// </summary>
    public WalkWorld World { get; }

    /// <summary>
    /// The scaled base speed, asked at every step start.
    /// </summary>
    public Func<float> Speed { get; }

    /// <summary>
    /// The street net of the walker's owner, needed for street walks.
    /// </summary>
    public IStreetNetwork? Streets { get; set; }

    /// <summary>
    /// The step's slope factor and speed as the walker's rule gives them (the settler's: <c>movement.stepSpeed</c>,
    /// <see cref="IStepSpeedRule"/>), asked at every step start with the original's two; null: those unchanged.
    /// </summary>
    public StepSpeedAdjust? StepSpeed { get; set; }

    /// <summary>
    /// The form of <see cref="StepSpeed"/>: a fine step or a cell step, the original's slope factor and speed; the two the
    /// step uses.
    /// </summary>
    public delegate (float SlopeFactor, float Speed) StepSpeedAdjust(bool fine, float slopeFactor, float speed);

    /// <summary>
    /// <c>+0x00</c>.
    /// </summary>
    public Interpolator Interpolator { get; } = new();

    /// <summary>
    /// <c>+0x10</c>.
    /// </summary>
    public RoughMover Rough { get; }

    /// <summary>
    /// <c>+0xc8</c>.
    /// </summary>
    public FineMover Fine { get; }

    /// <summary>
    /// <c>+0x118</c>: stop when fewer cells (fine steps in fine mode) than this remain; 0 = walk to the end.
    /// </summary>
    public int StopDistance { get; set; }

    /// <summary>
    /// <c>+0x11c</c>: the position in fine units. A change calls <see cref="Moved"/>.
    /// </summary>
    public FinePoint FinePos
    {
        get => finePos;
        set
        {
            if (finePos == value) return;
            finePos = value;
            Moved?.Invoke();
        }
    }

    FinePoint finePos;

    /// <summary>
    /// <c>+0x124</c>: finish the current step, then stop.
    /// </summary>
    public bool HoldStep { get; set; }

    /// <summary>
    /// <c>+0x128</c>: the logic cell. A change calls <see cref="Changed"/>.
    /// </summary>
    public GridCell Cell
    {
        get => logicCell;
        set
        {
            if (logicCell == value) return;
            logicCell = value;
            Changed?.Invoke();
        }
    }

    GridCell logicCell;

    /// <summary>
    /// Fine mode (<c>+0xd4</c>), the latch of <see cref="FineMover"/>.
    /// </summary>
    public bool FineMode => Fine.Moving;

    /// <summary>
    /// <c>Movement::SetCellPosition(cell)</c> S 00773210: puts the walker on a cell, both movers seated there and not
    /// moving.
    /// </summary>
    public void SetCellPosition(GridCell c)
    {
        Cell = c;
        FinePos = World.Grid.CenterOf(c);
        Rough.SetCurrentCell(c);
        Rough.Moving = false;
        Fine.SetCurrentCell(FinePos);
        Fine.ClearCurrentCell();
    }

    /// <summary>
    /// <c>Movement_Update</c> S 007730e0, once per tick: nothing while not moving. Cell mode: the rough step, then cell and
    /// fine position from the rough current cell; unless holding, with a stop distance and a running path whose remaining
    /// distance is below it, the rough move stops at once. Fine mode: the fine step, fine position and the cell derived from
    /// it; unless holding, the fine move stops when the fine path's index is below the stop distance. The stop test runs
    /// after every step update, also on ticks without a completed step. Returns the presentation's "path changed".
    /// </summary>
    public bool UpdateMovement()
    {
        if (!Interpolator.IsMoving) return false;
        bool result;
        if (!Fine.Moving)
        {
            result = Rough.UpdateStep(HoldStep);
            Cell = Rough.CurrentCell;
            FinePos = World.Grid.CenterOf(Cell);
            if (!HoldStep && StopDistance != 0 && Rough.Path.IsActive
                && (uint)Rough.Path.GetRemainingDistance(World.Grid) < (uint)StopDistance)
                Rough.Stop();
        }
        else
        {
            result = Fine.UpdateStep(HoldStep);
            FinePos = Fine.CurrentPos;
            Cell = World.Grid.CellOf(FinePos);
            if (!HoldStep && StopDistance != 0 && (uint)Fine.Path.Index < (uint)StopDistance)
                Fine.Stop();
        }
        return result;
    }

    /// <summary>
    /// <c>Movement_IsAtStopDistance</c> S 00772f10: in fine mode <c>HexDistance(fine target, fine position) ==
    /// stopDistance</c>; with a rough path mode the same on the rough mover; otherwise true.
    /// </summary>
    public bool IsAtStopDistanceOfMover()
    {
        if (Fine.Moving) return World.Grid.Distance(Fine.FinalTarget, Fine.CurrentPos) == StopDistance;
        if (Rough.Path.Mode != PathMode.None) return World.Grid.Distance(Rough.FinalTarget, Rough.CurrentCell) == StopDistance;
        return true;
    }
}
