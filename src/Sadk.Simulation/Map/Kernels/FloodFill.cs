namespace Core.Game.Map.Kernels;

/// <summary>
/// The rules of one flood-fill search (<c>FloodFillSearch::Run_*</c>, map-resources.md §3.13): which cells it may enter
/// and what it does with each entered cell.
/// </summary>
public interface IFloodFillPredicate
{
    /// <summary>
    /// May the search enter <c>to</c> from <c>from</c>? Called with <c>(start, start)</c> first. A rejected cell is not
    /// marked and may be tested again from another neighbour.
    /// </summary>
    bool CanExpand(GridCell from, GridCell to);

    /// <summary>
    /// Visit an entered cell; true stops the search with the result true.
    /// </summary>
    bool Visit(GridCell cell);
}

/// <summary>
/// The original's breadth-first search template (S 00541ec0 and its instances; map-resources.md §2.9, §3.13), with the
/// <c>VisitedGrid</c> of <c>NMap::System +0x40</c>: an int stamp per cell and a generation counter that every search
/// raises first, so the grid is never cleared.
/// <code><![CDATA[
/// generation += 1
/// if !CanExpand(start, start): return false
/// if Visit(start): return true
/// queue = [start]; mark start
/// while queue not empty:
///     c = pop front
///     for n in the neighbours of c in the order SE, E, NE, NW, W, SW, inside the map, not marked:
///         if CanExpand(c, n):
///             if Visit(n): return true
///             push n; mark n
/// return false
/// ]]></code>
/// The neighbour order is the ring of radius 1: one step in direction 4 (SW), then one step in each of the directions
/// 0..5, visiting after every step.
/// </summary>
public sealed class FloodFill
{
    readonly IHexGrid grid;
    readonly int[] stamps;
    readonly Queue<GridCell> queue = new();
    int generation;

    /// <summary>
    /// A search over the grid's cells with its own visited grid.
    /// </summary>
    public FloodFill(IHexGrid grid)
    {
        this.grid = grid;
        stamps = new int[grid.Width * grid.Height];
    }

    /// <summary>
    /// The neighbour order of the flood fills, S 00541ec0: SE, E, NE, NW, W, SW (cells outside the map included; the
    /// search skips them).
    /// </summary>
    public static void Neighbours(IHexGrid grid, GridCell c, Span<GridCell> six)
    {
        var p = grid.Step(c, 4);
        for (int dir = 0; dir < 6; dir++)
        {
            p = grid.Step(p, dir);
            six[dir] = p;
        }
    }

    /// <summary>
    /// Runs one search from <paramref name="start"/>; true when <see cref="IFloodFillPredicate.Visit"/> stopped it.
    /// </summary>
    public bool Run(GridCell start, IFloodFillPredicate predicate) => Run(start, new Dispatched(predicate));

    /// <summary>
    /// <see cref="Run(GridCell, IFloodFillPredicate)"/> with the predicate as a value type: the search is compiled for that
    /// type, so a predicate struct over a sealed class (the computer players' flag search, <c>AiFlagSearch.Direct</c>) is
    /// called without an interface dispatch per cell. The same search, step for step.
    /// </summary>
    public bool Run<TPredicate>(GridCell start, TPredicate predicate) where TPredicate : struct, IFloodFillPredicate
    {
        generation++;
        queue.Clear();
        if (!predicate.CanExpand(start, start)) return false;
        if (predicate.Visit(start)) return true;
        queue.Enqueue(start);
        Mark(start);
        Span<GridCell> six = stackalloc GridCell[6];
        while (queue.Count > 0)
        {
            var c = queue.Dequeue();
            Neighbours(grid, c, six);
            foreach (var n in six)
            {
                if (!grid.InMap(n) || IsMarked(n)) continue;
                if (!predicate.CanExpand(c, n)) continue;
                if (predicate.Visit(n))
                {
                    queue.Clear();
                    return true;
                }
                queue.Enqueue(n);
                Mark(n);
            }
        }
        return false;
    }

    // a predicate of any class, asked through its interface
    readonly struct Dispatched(IFloodFillPredicate inner) : IFloodFillPredicate
    {
        public bool CanExpand(GridCell from, GridCell to) => inner.CanExpand(from, to);

        public bool Visit(GridCell cell) => inner.Visit(cell);
    }

    bool IsMarked(GridCell c) => stamps[c.Y * grid.Width + c.X] == generation;

    void Mark(GridCell c)
    {
        if (grid.InMap(c)) stamps[c.Y * grid.Width + c.X] = generation;
    }
}
