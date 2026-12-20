using Core.Game.Map.Kernels;

namespace Core.Game.Settlers.Kernels;

/// <summary>
/// <c>NMovement::PathBase</c> (S 00772ec0; settlers-jobs.md §3.8.2): a path stored <b>target first</b>
/// (<c>[to, ..., from]</c>) and consumed from the back. After a build <see cref="Index"/> is <c>count − 1</c>, the
/// <c>from</c> end; <see cref="PopNextCell"/> decrements it before reading, so while the walker walks toward element
/// <c>k</c> the index is <c>k</c>, the number of steps left after the current one, which is the "remaining distance"
/// the stop distance is compared with.
/// </summary>
public abstract partial class ReversedPath<T> where T : struct
{
    /// <summary>
    /// The cells, target first. A build does not clear it in every case (see the derived classes); a reset does.
    /// </summary>
    protected readonly List<T> cells = new();

    /// <summary>
    /// The stored cells, target first.
    /// </summary>
    public IReadOnlyList<T> Cells => cells;

    /// <summary>
    /// <c>+0x18</c>: the element walked toward; the steps left after the current one.
    /// </summary>
    public int Index { get; protected set; }

    /// <summary>
    /// <c>+0x1c</c>: a path was built.
    /// </summary>
    public bool Valid { get; protected set; }

    /// <summary>
    /// <c>+0x04</c>: set by a build, cleared by <see cref="Reset"/>.
    /// </summary>
    public bool Active { get; protected set; }

    /// <summary>
    /// The walk may go on after the current step: valid and the index not 0 (<c>Rough::UpdateStep</c>,
    /// <c>Fine::UpdateStep</c>).
    /// </summary>
    public bool CanContinue => Valid && Index != 0;

    /// <summary>
    /// <c>PathBase::PopNextCell</c> S 00772e20: <c>--index</c>, then the element at the index.
    /// </summary>
    public T PopNextCell()
    {
        Index--;
        return cells[Index];
    }

    /// <summary>
    /// Marks a successful build: <c>index = count − 1</c> (−1 when empty), valid.
    /// </summary>
    protected void AcceptBuild()
    {
        Index = cells.Count - 1;
        Valid = true;
    }

    /// <summary>
    /// <c>PathBase::Reset</c> S 00772d30: cells erased, not valid, index 0, the subclass hook, not active.
    /// </summary>
    public virtual void Reset()
    {
        cells.Clear();
        Valid = false;
        Index = 0;
        Active = false;
    }
}

/// <summary>
/// <c>NMovement::FreePath</c> (ctor S 007750d0; settlers-jobs.md §3.8.3, map-resources.md §3.12): the A* path of a free
/// walk, with its <see cref="AstarMode"/> byte.
/// </summary>
public sealed class FreePath : ReversedPath<GridCell>
{
    /// <summary>
    /// <c>+0x20</c> (<c>movement +0x70</c>): the <c>ignoreBlocking</c> argument of the step cost. Set by
    /// <c>MoveToCell(cell, true)</c> (a false argument does not write it) or directly by a movie; cleared by
    /// <see cref="Reset"/> (vtable slot 7, S 007750f0), so a set byte lasts for one walk.
    /// </summary>
    public bool AstarMode { get; set; }

    /// <summary>
    /// <c>+0x1d</c>: a build succeeded; cleared at every completed step (<c>PathBase::ClearNewPath</c> S 00772c40).
    /// </summary>
    public bool NewPath { get; internal set; }

    /// <summary>
    /// <c>PathBase::Build</c> S 00772c50 with <c>FreePath::FindPath</c> S 00775170: active; the "prepare" slot of the free
    /// path is a no-op (S 00472360), so the cell vector is <b>not</b> cleared here: the building-to-flag shortcut and
    /// neighbouring ends append to it, a searched path replaces it (<c>BuildPathReversed</c>). The movers reset the path at
    /// the end of every walk, so it is only non-empty when a walk is started over a running one.
    /// </summary>
    public void Build(GridCell from, GridCell to, FreePathFinder finder)
    {
        Active = true;
        Valid = false;
        if (!finder.FindPath(from, to, AstarMode, cells)) return;
        NewPath = true;
        AcceptBuild();
    }

    /// <inheritdoc/>
    public override void Reset()
    {
        cells.Clear();
        Valid = false;
        Index = 0;
        NewPath = false;
        AstarMode = false; // the subclass hook, slot 7
        Active = false;
    }
}

/// <summary>
/// <c>NMovement::FinePath</c> (settlers-jobs.md §3.8.4): a straight line on the fine grid, no obstacle test.
/// </summary>
public sealed class FinePath : ReversedPath<FinePoint>
{
    /// <summary>
    /// <c>FinePath::SetTarget(from, to)</c> S 00774f10: not valid; if <c>to</c> is inside the fine grid, the list is
    /// <c>to</c>, then from <c>to</c> one fine step at a time in <c>GetHexDirectionTo(pos, from)</c> until <c>from</c>,
    /// stored target first; index <c>count − 1</c>. As in the original the list is appended to, not cleared (a fine walk
    /// started over a running one keeps the old cells below the new ones). [deviation: crash] S 00774f10: the original walks
    /// until it reaches <c>from</c>, forever for a <c>from</c> the steps never reach (off the fine grid); the remake stops after
    /// twice the hex distance and more than any walk on the grid takes, leaves the path not valid and takes back the cells it added.
    /// </summary>
    public void SetTarget(IHexGrid grid, FinePoint from, FinePoint to)
    {
        Active = true;
        Valid = false;
        if (!grid.InFineGrid(to)) return;
        int before = cells.Count, steps = 2 * grid.Distance(to, from) + 2;
        cells.Add(to);
        var walk = to;
        while (walk != from)
        {
            if (steps-- <= 0)
            {
                cells.RemoveRange(before, cells.Count - before);
                return;
            }
            walk = grid.Step(walk, grid.DirectionTo(walk, from));
            cells.Add(walk);
        }
        AcceptBuild();
    }
}

/// <summary>
/// The result of <c>ai::movement::StreetRoutePlan::Plan</c> S 007735b0 (settlers-jobs.md §3.8.5): the kind of the next
/// leg and its end cell. Kinds: 0 both ends on the same street; 1 the start on a street, <see cref="Next"/> = the flag to
/// walk to; 2 the end on a street, next = the end cell; 3 the start on a flag, next = the second flag of the path.
/// </summary>
public readonly record struct StreetRoutePlan(bool Planned, int Kind, GridCell Next)
{
    /// <summary>
    /// No route.
    /// </summary>
    public static StreetRoutePlan None => new(false, -1, GridCell.None);
}

/// <summary>
/// The street net as a street walk sees it, implemented by the integration on <c>NNet</c> for one owner player
/// (streets-transport.md; settlers-jobs.md §3.8.5).
/// </summary>
public interface IStreetNetwork
{
    /// <summary>
    /// <c>StreetRoutePlan::Plan(player, from, to, excludeStreet)</c> S 007735b0: the next leg from <paramref name="from"/>
    /// toward <paramref name="to"/>; <paramref name="currentStreet"/> is the walker's own street (its id, −1 none), which the
    /// search prefers (<c>StreetPathFinder.Search</c>, kind 1, preferred street costs 1).
    /// </summary>
    StreetRoutePlan Plan(GridCell from, GridCell to, long currentStreet);

    /// <summary>
    /// The cells of one leg, <c>StreetPath::ComputeRoute</c> S 007741e0 (its plan and the <c>Street</c> sub-path
    /// functions): written into <paramref name="cells"/> in walking order, starting with <paramref name="from"/> itself and
    /// ending with the leg's last cell; false when no leg can be planned.
    /// </summary>
    bool ComputeLeg(GridCell from, GridCell waypoint, long currentStreet, List<GridCell> cells);

    /// <summary>
    /// The cells of <see cref="ComputeLeg"/> <b>appended</b> to <paramref name="cells"/> leg end first (the order a
    /// <see cref="StreetPath"/> keeps them in); nothing appended when no leg can be planned. A network that can write them in
    /// that order spares the street walk a copy per leg.
    /// </summary>
    bool AppendLegReversed(GridCell from, GridCell waypoint, long currentStreet, List<GridCell> cells)
    {
        var leg = new List<GridCell>();
        if (!ComputeLeg(from, waypoint, currentStreet, leg)) return false;
        for (int i = leg.Count - 1; i >= 0; i--) cells.Add(leg[i]);
        return true;
    }

    /// <summary>
    /// The street bit <c>GridStates &amp; 0x2</c>.
    /// </summary>
    bool HasStreetBit(GridCell c);

    /// <summary>
    /// A flag of the owner player stands on the cell (<c>NNet::System::FindFlagAt</c>).
    /// </summary>
    bool HasOwnFlag(GridCell c);
}

/// <summary>
/// <c>NMovement::StreetPath</c> (settlers-jobs.md §3.8.5): the cells of one street leg, stored leg end first and consumed
/// from the back like a <see cref="ReversedPath{T}"/>.
/// </summary>
public sealed partial class StreetPath
{
    readonly List<GridCell> cells = new();

    /// <summary>
    /// The leg's cells, leg end first.
    /// </summary>
    public IReadOnlyList<GridCell> Cells => cells;

    /// <summary>
    /// <c>+0x0c</c>: the element walked toward.
    /// </summary>
    public int Index { get; private set; }

    /// <summary>
    /// <c>+0x08</c>: set by <see cref="SetTarget"/>, cleared by <see cref="Reset"/>.
    /// </summary>
    public bool Active { get; private set; }

    /// <summary>
    /// <c>+0x09</c>: the last route computation succeeded.
    /// </summary>
    public bool RouteValid { get; private set; }

    /// <summary>
    /// <c>+0x0a</c>: the step toward <see cref="Target"/> has begun; the leg ends when it completes.
    /// </summary>
    public bool Finished { get; private set; }

    /// <summary>
    /// <c>+0x10</c>: the leg's target, the waypoint of <c>StartRoughMove</c>.
    /// </summary>
    public GridCell Target { get; private set; } = GridCell.None;

    /// <summary>
    /// <c>+0x28</c> (<c>movement +0xa0</c>): the street the walker serves (a carrier's street), its id or −1.
    /// </summary>
    public long CurrentStreet { get; set; } = -1;

    /// <summary>
    /// <c>+0x49</c> (<c>movement +0xc1</c>): set by <c>CancelRoute</c>; no replanning at flags, and the walk stops on the
    /// first cell with a flag of the owner. Cleared by <see cref="Reset"/>, so it lasts to the end of the leg.
    /// </summary>
    public bool NoReplanAtFlags { get; set; }

    /// <summary>
    /// <c>+0x48</c>, returned by <c>Rough::UpdateStep</c> for a street step (S 00773d37) and saved (<c>StreetPath::Store</c>
    /// S 007743c0). [known] Only 0 is ever written: <c>StreetPath::ctor</c> S 00774950 (at 007749b7), the no-replan exits of
    /// <c>ReplanFromCurrentCell</c> S 007746a0 (at 00774764) and the load; <c>ComputeRoute</c> S 007741e0 does not touch it. So
    /// it is always false: a street step never reports a new path (the presentation's "path changed" comes from the real
    /// callback sites, such as <c>Carrier::AssignToStreet</c>).
    /// </summary>
    public bool ReplanPending { get; private set; }

    /// <summary>
    /// <c>StreetPath::SetTarget</c> S 00774390: active, target, not finished, then <see cref="ComputeRoute"/>.
    /// </summary>
    public void SetTarget(GridCell from, GridCell to, IStreetNetwork net)
    {
        Active = true;
        Target = to;
        Finished = false;
        ComputeRoute(from, net);
    }

    /// <summary>
    /// <c>StreetPath::ComputeRoute</c> S 007741e0: not valid; on a planned leg the cells (leg end first) are <b>appended</b> to
    /// the cells (the street getters S 00669900, S 006699f0, S 00669760 and the segment copy push back; only
    /// <see cref="ReplanFromCurrentCell"/> and <see cref="Reset"/> empty the vector), index <c>count − 1</c> (the start cell
    /// of the new leg), valid. A failed plan leaves the cells and the index as they are.
    /// [decision: closed — a step of the street path's start; its costs are net.routing's]
    /// </summary>
    void ComputeRoute(GridCell from, IStreetNetwork net)
    {
        RouteValid = false;
        if (!net.AppendLegReversed(from, Target, CurrentStreet, cells)) return;
        Index = cells.Count - 1;
        RouteValid = true;
    }

    /// <summary>
    /// <c>StreetPath::CanAdvance</c> S 007747b0: valid, not finished, and the cell at the index, the cell just reached
    /// (or the start cell when a leg starts), still has the street bit; with <see cref="NoReplanAtFlags"/> also no flag of
    /// the owner on it. A street torn up under a walker so stops it on the first cell that lost the bit.
    /// </summary>
    public bool CanAdvance(IStreetNetwork net)
    {
        bool ok = RouteValid && !Finished && Index >= 0 && Index < cells.Count && net.HasStreetBit(cells[Index]);
        if (NoReplanAtFlags && ok) ok = !net.HasOwnFlag(cells[Index]);
        return ok;
    }

    /// <summary>
    /// <c>StreetPath::PopNextCell</c> S 00774770: <c>--index</c>, the cell there; reaching <see cref="Target"/> sets
    /// <see cref="Finished"/>.
    /// </summary>
    public GridCell PopNextCell()
    {
        Index--;
        var c = cells[Index];
        if (c == Target) Finished = true;
        return c;
    }

    /// <summary>
    /// <c>StreetPath::ReplanFromCurrentCell</c> S 007746a0, run at every completed step: at the leg's end (index 0) before
    /// the target, the route is computed again from that cell; on the way (index &gt; 0), not finished and replanning
    /// allowed, a flag of the owner on the reached cell recomputes the route from there; otherwise nothing.
    /// </summary>
    public void ReplanFromCurrentCell(IStreetNetwork net)
    {
        if (cells.Count == 0)
        {
            // [deviation: crash] S 007746a0: only reachable with an emptied street path under a running step; the original
            // would read past the vector
            ReplanPending = false;
            return;
        }
        if (Index == 0)
        {
            if (!Finished)
            {
                var from = cells[0];
                cells.Clear();
                ComputeRoute(from, net);
                return;
            }
        }
        else if (!Finished && !NoReplanAtFlags && net.HasOwnFlag(cells[Index]))
        {
            var from = cells[Index];
            cells.Clear();
            ComputeRoute(from, net);
            return;
        }
        ReplanPending = false;
    }

    /// <summary>
    /// <c>StreetPath::TruncateAtNextFlag</c> S 00774450 (a carrier put on another street mid-walk,
    /// <c>Carrier::AssignToStreet</c> S 0065b150): from the index toward the leg end (index 0), the first cell with a flag of
    /// the owner; the cells beyond it are erased from the front, the index moving with them, so the route ends at that flag.
    /// Nothing when there is no such flag or the index is negative.
    /// </summary>
    public void TruncateAtNextFlag(IStreetNetwork net)
    {
        int i = Index;
        if (i < 0 || i >= cells.Count) return;
        while (!net.HasOwnFlag(cells[i]))
            if (--i < 0) return;
        for (; i > 0; i--)
        {
            Index--;
            cells.RemoveAt(0);
        }
    }

    /// <summary>
    /// <c>StreetPath::TrimBehindPreviousFlag</c> S 00774500: behind the index (toward the leg start), the first cell with a flag
    /// of the owner; the cells behind it are popped from the back, so the route starts at that flag. Nothing when there is
    /// none.
    /// </summary>
    public void TrimBehindPreviousFlag(IStreetNetwork net)
    {
        for (int i = Index + 1; i < cells.Count; i++)
        {
            if (!net.HasOwnFlag(cells[i])) continue;
            while (cells.Count - 1 > i) cells.RemoveAt(cells.Count - 1);
            return;
        }
    }

    /// <summary>
    /// <c>StreetPath::GetRemainingDistance</c> S 00774850: when the leg ends at its target, the cells left (the index);
    /// otherwise <c>HexDistance(cell at the index, target) + 10</c>.
    /// </summary>
    public int GetRemainingDistance(IHexGrid grid) =>
        cells.Count > 0 && cells[0] == Target ? Index : grid.Distance(cells[Index], Target) + 10;

    /// <summary>
    /// <c>StreetPath::Reset</c> S 00774620: no target, no cells, not active, replanning allowed, not valid, not finished.
    /// The street reference is kept.
    /// </summary>
    public void Reset()
    {
        Target = GridCell.None;
        cells.Clear();
        Active = false;
        NoReplanAtFlags = false;
        RouteValid = false;
        Finished = false;
    }
}

/// <summary>
/// The path mode of a cell-grid mover (<c>NMovement::Path +0x04</c>, <c>movement +0x44</c>).
/// </summary>
public enum PathMode
{
    None = 0,
    Free = 1,
    Street = 2,
}

/// <summary>
/// <c>NMovement::Path</c> (<c>Rough +0x30</c>, <c>movement +0x40</c>): the free or the street path, selected by
/// <see cref="Mode"/>; the mode is kept by <see cref="Reset"/>.
/// </summary>
public sealed partial class RoughPath
{
    /// <summary>
    /// <c>+0x04</c>: which path the mover follows. A change calls the walker's <see cref="Movement.Moved"/>.
    /// </summary>
    public PathMode Mode
    {
        get => mode;
        set
        {
            if (mode == value) return;
            mode = value;
            Owner?.Moved?.Invoke();
        }
    }

    PathMode mode;

    /// <summary>
    /// The movement the path belongs to (set by its <see cref="RoughMover"/>), whose <see cref="Movement.Changed"/> a change of
    /// <see cref="Mode"/> calls.
    /// </summary>
    internal Movement? Owner { get; set; }

    /// <summary>
    /// <c>+0x08</c>: the target of the current walk or leg, (−1, −1) after a reset.
    /// </summary>
    public GridCell Target { get; private set; } = GridCell.None;

    /// <summary>
    /// <c>+0x10</c>: the free path.
    /// </summary>
    public FreePath Free { get; } = new();

    /// <summary>
    /// <c>+0x38</c>: the street path.
    /// </summary>
    public StreetPath Street { get; } = new();

    /// <summary>
    /// The path the mover follows is running: the street path's <c>active</c> in street mode, else the free path's
    /// (<c>movement +0x80</c> / <c>+0x54</c>, read by <c>Movement_Update</c>).
    /// </summary>
    public bool IsActive => Mode == PathMode.Street ? Street.Active : Free.Active;

    /// <summary>
    /// <c>Path::SetTarget</c> S 00774b00: the target, then the free path's build (mode 1) or the street path's.
    /// </summary>
    public void SetTarget(GridCell from, GridCell to, FreePathFinder finder, IStreetNetwork? net)
    {
        Target = to;
        if (Mode == PathMode.Free) Free.Build(from, to, finder);
        else Street.SetTarget(from, to, net ?? throw new InvalidOperationException("a street walk without a street network"));
    }

    /// <summary>
    /// <c>Path::PopNextCell</c> S 00774b50.
    /// </summary>
    public GridCell PopNextCell() => Mode == PathMode.Free ? Free.PopNextCell() : Street.PopNextCell();

    /// <summary>
    /// <c>Path::GetRemainingDistance</c> S 007730c0: the street rule in street mode, else the free path's index.
    /// </summary>
    public int GetRemainingDistance(IHexGrid grid) => Mode == PathMode.Street ? Street.GetRemainingDistance(grid) : Free.Index;

    /// <summary>
    /// <c>Path::Reset</c> S 00774c50: target (−1, −1), then the free path's reset in mode 1, else the street path's. The mode
    /// is kept.
    /// </summary>
    public void Reset()
    {
        Target = GridCell.None;
        if (Mode == PathMode.Free) Free.Reset();
        else Street.Reset();
    }
}
