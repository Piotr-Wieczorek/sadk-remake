using Core.Game.Map;
using Core.Game.Map.Kernels;
using Sadk.Engine.Simulation;

namespace Core.Game.Settlers.Kernels;

/// <summary>
/// The kernels' cells and vertices as the save's records (<c>ai::map::MapPos::Store</c>, the tag <c>PatternCursor</c>;
/// <c>ai::map::FinePos::Store</c>, the tag <c>ElevationCursor</c>).
/// </summary>
internal static class KernelSave
{
    public static void Cell(this SaveWriter w, GridCell c) => w.Cell(MapGrid.Of(c));

    public static void Fine(this SaveWriter w, FinePoint p) => w.Fine(MapGrid.Of(p));

    public static GridCell GridCell(this SaveReader r) => MapGrid.Of(r.Cell());

    public static FinePoint FinePoint(this SaveReader r) => MapGrid.Of(r.Fine());

    /// <summary>
    /// <c>NSettlers::Animation::Store</c> S 0065f0c0: the tag <c>SettlersAnimation</c> v1, float remaining, float total, int
    /// kind.
    /// </summary>
    public static void SaveTimer(this SaveWriter w, ActionTimer t)
    {
        w.Section("SettlersAnimation", 1);
        w.Single(t.Remaining);
        w.Single(t.Total);
        w.Int32(t.Kind);
    }

    /// <summary>
    /// <c>Animation::Load</c> S 0065f110: <c>total</c> is read only with version 1; any other version takes
    /// <c>total = remaining</c>. No event (<see cref="ActionTimer.Restore"/>).
    /// </summary>
    public static void LoadTimer(this SaveReader r, ActionTimer t)
    {
        int v = r.Section("SettlersAnimation", 0, 1);
        float remaining = r.Single();
        float total = v == 1 ? r.Single() : remaining;
        t.Restore(r.Int32(), remaining, total);
    }

    /// <summary>
    /// The interpolator's store (the tag <c>Movement Interpolator</c> v0): floats progress, carry-over, step rate, raw bits.
    /// </summary>
    public static void SaveInterpolator(this SaveWriter w, Interpolator i)
    {
        w.Section("Movement Interpolator", 0);
        w.Single(i.Progress);
        w.Single(i.CarryOver);
        w.Single(i.StepRate);
    }

    public static void LoadInterpolator(this SaveReader r, Interpolator i)
    {
        r.Section("Movement Interpolator", 0);
        float progress = r.Single(), carry = r.Single();
        i.Restore(progress, carry, r.Single());
    }
}

public abstract partial class ReversedPath<T>
{
    internal List<T> RawCells => cells;

    internal void Restore(bool active, bool valid, int index)
    {
        Active = active;
        Valid = valid;
        Index = index;
    }
}

public sealed partial class RoughPath
{
    /// <summary>
    /// <c>NMovement::Path::Store</c> S 00774c70: the tag <c>Path</c> v0, int mode, the target cell, the free path (the tag
    /// <c>Movement Free Path</c> v0: byte <c>astarMode</c>, then <c>PathBase::Store</c> S 00772cc0: the tag
    /// <c>Movement Path Base</c> v1, byte active, and only when active the cell vector, byte valid, uint index, byte
    /// newPath), then the street path (<see cref="StreetPath.Save"/>).
    /// </summary>
    internal void Save(SaveWriter w)
    {
        w.Section("Path", 0);
        w.Int32((int)Mode);
        w.Cell(Target);
        w.Section("Movement Free Path", 0);
        w.Bool(Free.AstarMode);
        w.Section("Movement Path Base", 1);
        w.Bool(Free.Active);
        if (Free.Active)
        {
            w.Count(Free.RawCells.Count);
            foreach (var c in Free.RawCells) w.Cell(c);
            w.Bool(Free.Valid);
            w.UInt32(unchecked((uint)Free.Index));
            w.Bool(Free.NewPath);
        }
        Street.Save(w);
    }

    /// <summary>
    /// The load (<c>PathBase::Load</c> S 00772e40 reads the four fields also with version 0, whatever <c>active</c> is).
    /// </summary>
    internal void Load(SaveReader r)
    {
        r.Section("Path", 0);
        Mode = (PathMode)r.Int32();
        Target = r.GridCell();
        r.Section("Movement Free Path", 0);
        Free.AstarMode = r.Bool();
        int v = r.Section("Movement Path Base", 0, 1);
        bool active = r.Bool();
        var cells = Free.RawCells;
        cells.Clear();
        bool valid = false, newPath = false;
        int index = 0;
        if (active || v == 0)
        {
            int n = r.Count(20);
            for (int i = 0; i < n; i++) cells.Add(r.GridCell());
            valid = r.Bool();
            index = unchecked((int)r.UInt32());
            newPath = r.Bool();
        }
        Free.Restore(active, valid, index);
        Free.NewPath = newPath;
        Street.Load(r);
    }
}

public sealed partial class StreetPath
{
    /// <summary>
    /// <c>NMovement::StreetPath::Store</c> S 007743c0: the tag <c>Movement Street Path</c> v0, bytes active, route valid,
    /// finished, uint index, the target cell, the cell vector, the current street reference, bytes replan pending and no
    /// replan at flags. The leg buffer is scratch. [decision: closed — the save format of a settler's path]
    /// </summary>
    internal void Save(SaveWriter w)
    {
        w.Section("Movement Street Path", 0);
        w.Bool(Active);
        w.Bool(RouteValid);
        w.Bool(Finished);
        w.UInt32(unchecked((uint)Index));
        w.Cell(Target);
        w.Count(cells.Count);
        foreach (var c in cells) w.Cell(c);
        w.Unique(CurrentStreet);
        w.Bool(ReplanPending);
        w.Bool(NoReplanAtFlags);
    }

    /// <summary>
    /// [decision: closed — the load path of a settler's path]
    /// </summary>
    internal void Load(SaveReader r)
    {
        r.Section("Movement Street Path", 0);
        Active = r.Bool();
        RouteValid = r.Bool();
        Finished = r.Bool();
        Index = unchecked((int)r.UInt32());
        Target = r.GridCell();
        cells.Clear();
        int n = r.Count(20);
        for (int i = 0; i < n; i++) cells.Add(r.GridCell());
        // a valid route walks its cells by the index (PopNextCell); a damaged save would index outside them at run time. An invalid
        // route keeps whatever index its last plan left (ComputeRoute S 007741e0)
        if (RouteValid && (Index < -1 || Index > cells.Count)) throw r.Fail($"a street path's index {Index} for {cells.Count} cells");
        CurrentStreet = r.Unique().Value;
        ReplanPending = r.Bool();
        NoReplanAtFlags = r.Bool();
    }
}

public sealed partial class RoughMover
{
    /// <summary>
    /// <c>NMovement::Rough::Store</c> S 00773b20: the tag <c>Movement Rough</c> v0, byte moving, the step, requested, current
    /// and final cells, the path.
    /// </summary>
    internal void Save(SaveWriter w)
    {
        w.Section("Movement Rough", 0);
        w.Bool(Moving);
        w.Cell(StepCell);
        w.Cell(RequestedCell);
        w.Cell(CurrentCell);
        w.Cell(FinalTarget);
        Path.Save(w);
    }

    internal void Load(SaveReader r)
    {
        r.Section("Movement Rough", 0);
        Moving = r.Bool();
        StepCell = r.GridCell();
        RequestedCell = r.GridCell();
        CurrentCell = r.GridCell();
        FinalTarget = r.GridCell();
        Path.Load(r);
    }
}

public sealed partial class FineMover
{
    /// <summary>
    /// <c>NMovement::Fine::Store</c> S 00773f80, without a tag: byte moving, the step, requested, current and final
    /// vertices, then <c>FinePath::Store</c> S 00774de0 (the tag <c>Movement Fine Path</c> v0: byte has-path, the vertex
    /// vector, byte valid, uint index).
    /// </summary>
    internal void Save(SaveWriter w)
    {
        w.Bool(Moving);
        w.Fine(StepPos);
        w.Fine(RequestedPos);
        w.Fine(CurrentPos);
        w.Fine(FinalTarget);
        w.Section("Movement Fine Path", 0);
        w.Bool(Path.Active);
        w.Count(Path.RawCells.Count);
        foreach (var p in Path.RawCells) w.Fine(p);
        w.Bool(Path.Valid);
        w.UInt32(unchecked((uint)Path.Index));
    }

    internal void Load(SaveReader r)
    {
        Moving = r.Bool();
        StepPos = r.FinePoint();
        RequestedPos = r.FinePoint();
        CurrentPos = r.FinePoint();
        FinalTarget = r.FinePoint();
        r.Section("Movement Fine Path", 0);
        bool active = r.Bool();
        var cells = Path.RawCells;
        cells.Clear();
        int n = r.Count(20);
        for (int i = 0; i < n; i++) cells.Add(r.FinePoint());
        bool valid = r.Bool();
        Path.Restore(active, valid, unchecked((int)r.UInt32()));
    }
}

public partial class Movement
{
    /// <summary>
    /// <c>ai::movement::Movement::Store</c> S 00773010: the tag <c>MovementMovement</c> v1, the rough mover, the fine mover,
    /// the interpolator, uint stop distance, the fine position, byte hold step, the cell.
    /// </summary>
    internal void SaveMovement(SaveWriter w)
    {
        w.Section("MovementMovement", 1);
        Rough.Save(w);
        Fine.Save(w);
        w.SaveInterpolator(Interpolator);
        w.UInt32(unchecked((uint)StopDistance));
        w.Fine(FinePos);
        w.Bool(HoldStep);
        w.Cell(Cell);
    }

    /// <summary>
    /// <c>Movement::Load</c> S 00773280: version 0 has no cell and derives it (path mode 0: from the fine position, after
    /// taking the fine mover's position when a fine move is active; other modes: the rough mover's cell and its centre).
    /// </summary>
    internal void LoadMovement(SaveReader r)
    {
        int v = r.Section("MovementMovement", 0, 1);
        Rough.Load(r);
        Fine.Load(r);
        r.LoadInterpolator(Interpolator);
        StopDistance = unchecked((int)r.UInt32());
        FinePos = r.FinePoint();
        HoldStep = r.Bool();
        if (v > 0)
        {
            Cell = r.GridCell();
            return;
        }
        if (Rough.Path.Mode == PathMode.None)
        {
            if (Fine.Moving) FinePos = Fine.CurrentPos;
            Cell = World.Grid.CellOf(FinePos);
        }
        else
        {
            Cell = Rough.CurrentCell;
            FinePos = World.Grid.CenterOf(Cell);
        }
    }
}

public sealed partial class SettlerMovement
{
    /// <summary>
    /// <c>ai::settlers::SettlerMovement::Store</c> S 006576d0: the tag <c>Settlers Movement</c> v2, the base movement, int
    /// <c>streetMode</c>, only in street mode or with <c>streetMode == 1</c> the route target, next flag, next waypoint and
    /// byte <c>routeEndRequested</c>, the wait flag and ship references, <c>WaitForShip</c> (the tag
    /// <c>Movie WaitForShip</c> v0; its <c>MoveToPosition</c> and <c>ReturnToLogicGrid</c> store nothing; the step),
    /// <c>ReturnToLogicGrid</c> (nothing), the parking cell and spot, ints flag wait state and ticks, uint street stop
    /// distance.
    /// <para>
    /// The remake's own, in the settler's tail (<paramref name="tail"/>, <see cref="SaveWriter.Tail"/>): the wait flag's cell
    /// (the original resolves the flag reference), and when the original leaves the four route fields out, the four route
    /// fields (a value left from an earlier street walk; the original's <c>PostLoad</c> S 00657960 patches these instead,
    /// <see cref="PostLoadOfOriginal"/>).
    /// </para>
    /// </summary>
    internal void Save(SaveWriter w, SaveWriter tail)
    {
        w.Section("Settlers Movement", 2);
        SaveMovement(w);
        w.Int32(StreetMode);
        bool route = Rough.Path.Mode == PathMode.Street || StreetMode == 1;
        if (route) SaveRoute(w);
        w.Unique(WaitFlag);
        w.Unique(Ship);
        w.Section("Movie WaitForShip", 0);
        w.Int32(WaitForShipStep);
        w.Cell(ParkingCell);
        w.Fine(ParkingSpot);
        w.Int32(FlagWaitState);
        w.Int32(FlagWaitTicks);
        w.UInt32(unchecked((uint)StreetStopDistance));
        tail.Cell(WaitFlagCell);
        if (!route) SaveRoute(tail);
    }

    void SaveRoute(SaveWriter w)
    {
        w.Cell(RouteTarget);
        w.Cell(NextFlag);
        w.Cell(NextWaypoint);
        w.Bool(RouteEndRequested);
    }

    void LoadRoute(SaveReader r)
    {
        RouteTarget = r.GridCell();
        NextFlag = r.GridCell();
        NextWaypoint = r.GridCell();
        RouteEndRequested = r.Bool();
    }

    /// <summary>
    /// <c>SettlerMovement::Load</c> S 006577e0 for the current version (2); the remake's own fields from the settler's tail
    /// (<paramref name="tail"/>), null for one of the original's saves (its post-load then sets them,
    /// <see cref="PostLoadOfOriginal"/>).
    /// </summary>
    internal void Load(SaveReader r, SaveReader? tail)
    {
        r.Section("Settlers Movement", 2);
        LoadMovement(r);
        StreetMode = r.Int32();
        bool route = Rough.Path.Mode == PathMode.Street || StreetMode == 1;
        if (route) LoadRoute(r);
        WaitFlag = r.Unique().Value;
        Ship = r.Unique().Value;
        r.Section("Movie WaitForShip", 0);
        WaitForShipStep = r.Int32();
        ParkingCell = r.GridCell();
        ParkingSpot = r.FinePoint();
        FlagWaitState = r.Int32();
        FlagWaitTicks = r.Int32();
        StreetStopDistance = unchecked((int)r.UInt32());
        LoadedWithoutTail = tail is null;
        if (tail is not null)
        {
            WaitFlagCell = tail.GridCell();
            if (!route) LoadRoute(tail);
        }
        RenderDirty = Interpolator.Progress > 0f;
    }

    /// <summary>
    /// <c>SettlerMovement::PostLoad</c> S 00657960 for a save of the original, which carries neither the wait flag's cell nor,
    /// off a street walk, the route fields: standing still (interpolator progress not above 0) the route-end request is
    /// cleared; in a step of a street walk a route target left unset (x −1) becomes the rough mover's final target; the wait
    /// flag's reference is resolved (here: its cell, <paramref name="flagCell"/>). The route fields a save of the original
    /// leaves out stay the constructor's, as in the original after its load. The original also marks the walker for its
    /// render update (set by <see cref="Load"/>) and resolves the ship reference (an id here).
    /// </summary>
    internal void PostLoadOfOriginal(Func<long, GridCell?> flagCell)
    {
        LoadedWithoutTail = false;
        PostLoadOfOriginalFields(flagCell);
    }

    /// <summary>
    /// Whether the last <see cref="Load"/> had no tail (one of the original's saves): its post-load sets the remake's own fields
    /// (<see cref="PostLoadOfOriginal"/>).
    /// </summary>
    internal bool LoadedWithoutTail { get; private set; }

    void PostLoadOfOriginalFields(Func<long, GridCell?> flagCell)
    {
        if (!(Interpolator.Progress > 0f)) RouteEndRequested = false;
        else if (Rough.Path.Mode == PathMode.Street && RouteTarget.X == -1) RouteTarget = Rough.FinalTarget;
        WaitFlagCell = WaitFlag >= 0 && flagCell(WaitFlag) is { } cell ? cell : GridCell.None;
    }
}
