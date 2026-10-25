using Sadk.Engine.Simulation;

namespace Core.Game.Map.Kernels;

/// <summary>
/// The state of an <see cref="AStar"/> search, the original's numbers (<c>NMap::AStar +0x18</c>, map-resources.md §2.8).
/// </summary>
public enum AStarState
{
    Idle = 0,
    Ready = 1,
    Found = 2,
    NoPath = 3,
    Searching = 4,
}

/// <summary>
/// The ends of a search: <see cref="From"/> is the walker's start, <see cref="To"/> its destination. The search itself runs
/// from <see cref="To"/> toward <see cref="From"/> (map-resources.md §3.12).
/// </summary>
public readonly record struct AStarQuery(GridCell From, GridCell To);

/// <summary>
/// The three virtual slots of <c>NMap::AStar</c> a derived search overrides (vtable S 007f89c8, map-resources.md §2.8):
/// the free walkers' base cost (<see cref="FreeWalkStepCost"/>), animals, streets and ships each bring their own.
/// </summary>
public interface IAStarStepCost
{
    /// <summary>
    /// Slot 0, <c>CanSearch(from, to, arg)</c>; false ends the search with <see cref="AStarState.NoPath"/>.
    /// </summary>
    bool CanSearch(AStarQuery query, int arg);

    /// <summary>
    /// Slot 2, <c>PrepareSearch()</c>, called before the lists are reset (not for neighbouring ends).
    /// </summary>
    void PrepareSearch(AStarQuery query);

    /// <summary>
    /// Slot 1, <c>GetStepCost(a, b, arg)</c>: the cost of entering <c>b</c> from <c>a</c> while the search expands from
    /// <see cref="AStarQuery.To"/>; negative = the step is not allowed.
    /// </summary>
    int GetStepCost(AStarQuery query, GridCell a, GridCell b, int arg);
}

/// <summary>
/// The base step cost <c>NMap::AStar::GetStepCost(a, b, ignoreBlocking)</c> S 00676840 (map-resources.md §3.12), the one
/// free-walking settlers use: −1 when <c>b</c> is not walkable and is not the search's <see cref="AStarQuery.From"/>
/// (the test is skipped when <c>arg</c>, the walk's <c>astarMode</c>, is non-zero); else 3, or 4 / 5 / 7 when the slope
/// class from <c>a</c> to <c>b</c> is −1 / −2 / −3 (the walker goes from <c>b</c> up to <c>a</c>; −4 costs 3 as read);
/// +2 when <c>b</c> has the deposit bit 0x80. <c>CanSearch</c> is always true (S 0041eca0) and <c>PrepareSearch</c> empty
/// (S 005657b0).
/// </summary>
public sealed class FreeWalkStepCost(IHexGrid grid, IWalkTerrain terrain) : IAStarStepCost
{
    public bool CanSearch(AStarQuery query, int arg) => true;

    public void PrepareSearch(AStarQuery query) { }

    public int GetStepCost(AStarQuery query, GridCell a, GridCell b, int arg)
    {
        if (arg == 0 && !terrain.IsWalkable(b) && b != query.From) return -1;
        int cost = SlopeRules.CellSlopeClass(grid, terrain, a, b) switch
        {
            -3 => 7,
            -2 => 5,
            -1 => 4,
            _ => 3,
        };
        if (terrain.HasDepositBit(b)) cost += 2;
        return cost;
    }
}

/// <summary>
/// <c>NMap::AStar</c> (map-resources.md §2.8, §3.12): the original's search with its exact open-list order, so that the
/// path built from it, and the random draws of the build, are the original's.
/// <list type="bullet">
/// <item><c>FindPath(from, to, arg)</c> S 00676900: <c>CanSearch</c> false → <see cref="AStarState.NoPath"/>; neighbouring
/// ends → <see cref="AStarState.Found"/> without a search; else the open list starts with the node of <b>to</b>
/// (<c>g = 0</c>, <c>h = f = HexDistance(to, from)</c>) and <c>Step</c> runs until it stops.</item>
/// <item><c>Step</c> S 00676700: pop the front node; for directions 0..5 the in-map neighbours with a non-negative step
/// cost are pushed or improved (<c>PushOrImprove</c> S 0067bef0), and the search stops <b>the moment <c>from</c> is
/// reached</b>, not when it is popped.</item>
/// <item>The open list is sorted by ascending <c>f = g + h</c>; a node goes before the first node with a greater
/// <c>f</c>, so equal <c>f</c> are first in, first out, and an improved node is taken out and re-inserted the same way
/// (<c>AStarNodeList_InsertSorted</c> S 0067c560, <c>UpdateG</c> S 0067c650). This order is kept here as a priority
/// queue on <c>(f, insertion number)</c>, which pops the same node as the original's list.</item>
/// </list>
/// </summary>
public sealed class AStar
{
    readonly IHexGrid grid;
    readonly int[] bestG;
    // the open list: priority (f, insertion number); a cell's entry is current while openSeq[cell] equals its number
    readonly PriorityQueue<int, (int F, long Seq)> open = new();
    readonly long[] openSeq;
    readonly List<int> touched = new();
    int openCount;
    long nextSeq;
    IAStarStepCost? cost;
    int arg;

    /// <summary>
    /// A search over the grid's cells (<c>NMap::AStar::Init(width, height)</c> S 006766c0 allocates the per-cell grid).
    /// </summary>
    public AStar(IHexGrid grid)
    {
        this.grid = grid;
        bestG = new int[grid.Width * grid.Height];
        openSeq = new long[bestG.Length];
        Array.Fill(bestG, -1);
        Array.Fill(openSeq, -1L);
        State = AStarState.Ready;
    }

    /// <summary>
    /// The state after the last <see cref="FindPath"/>.
    /// </summary>
    public AStarState State { get; private set; }

    /// <summary>
    /// The ends of the last search.
    /// </summary>
    public AStarQuery Query { get; private set; }

    /// <summary>
    /// Nodes popped from the open list in the last search (for tests and profiling).
    /// </summary>
    public int Expanded { get; private set; }

    int Index(GridCell c) => c.Y * grid.Width + c.X;

    /// <summary>
    /// The best cost found for a cell in the last search, −1 when it was not reached; 0 at <see cref="AStarQuery.To"/>.
    /// </summary>
    public int BestG(GridCell c) => grid.InMap(c) ? bestG[Index(c)] : -1;

    /// <summary>
    /// <c>NMap::AStar::FindPath(from, to, arg)</c> S 00676900.
    /// </summary>
    public AStarState FindPath(GridCell from, GridCell to, IAStarStepCost stepCost, int searchArg)
    {
        var query = new AStarQuery(from, to);
        if (!stepCost.CanSearch(query, searchArg)) return State = AStarState.NoPath;
        State = AStarState.Searching;
        Query = query;
        Expanded = 0;
        if (grid.Distance(to, from) == 1) return State = AStarState.Found;
        stepCost.PrepareSearch(query);
        cost = stepCost;
        arg = searchArg;
        Reset();
        Insert(to, 0, grid.Distance(to, from));
        bestG[Index(to)] = 0;
        while (Step()) { }
        cost = null;
        return State;
    }

    void Reset()
    {
        // AStarNodeLists::Reset: bestG = -1 everywhere, both lists emptied (only the cells written last time are cleared)
        foreach (int i in touched)
        {
            bestG[i] = -1;
            openSeq[i] = -1;
        }
        touched.Clear();
        open.Clear();
        openCount = 0;
    }

    void Insert(GridCell c, int g, int h)
    {
        int i = Index(c);
        if (bestG[i] < 0 && openSeq[i] < 0) touched.Add(i);
        if (openSeq[i] < 0) openCount++;
        openSeq[i] = nextSeq;
        open.Enqueue(i, (g + h, nextSeq));
        nextSeq++;
    }

    // NMap::AStar::Step S 00676700
    bool Step()
    {
        if (openCount == 0)
        {
            State = AStarState.NoPath;
            return false;
        }
        int ci;
        while (true)
        {
            open.TryDequeue(out ci, out var pri);
            if (openSeq[ci] == pri.Seq) break; // a stale entry of a node that was re-inserted
        }
        openSeq[ci] = -1;
        openCount--;
        Expanded++;
        var cur = new GridCell(ci % grid.Width, ci / grid.Width);
        int curG = bestG[ci];
        var from = Query.From;
        for (int dir = 0; dir < 6; dir++)
        {
            var n = grid.Step(cur, dir);
            if (!grid.InMap(n)) continue;
            int c = cost!.GetStepCost(Query, cur, n, arg);
            if (c < 0) continue;
            PushOrImprove(n, curG + c, grid.Distance(n, from));
            if (n == from)
            {
                State = AStarState.Found;
                return false;
            }
        }
        return true;
    }

    // AStarNodeLists::PushOrImprove S 0067bef0
    void PushOrImprove(GridCell n, int g, int h)
    {
        int i = Index(n);
        if (bestG[i] >= 0 && bestG[i] <= g) return;
        // not reached yet; or improved: an open node is re-inserted with the new g (UpdateG keeps h, which is the same
        // HexDistance), a closed node is taken from the closed list and inserted
        Insert(n, g, h);
        bestG[i] = g;
    }

    /// <summary>
    /// <c>AStarNodeLists::GetDescentDirections(cell)</c> S 0067c0e0: <c>m</c> = the smallest best cost among the in-map
    /// neighbours with <c>0 &lt;= bestG &lt;= bestG[cell] − 1</c>; the result is the set of directions (bit <c>d</c> of
    /// <paramref name="mask"/>) whose neighbour has <c>bestG == m</c>, and their number. Empty when
    /// <c>bestG[cell] &lt;= 0</c>.
    /// </summary>
    public int GetDescentDirections(GridCell cell, out int mask)
    {
        mask = 0;
        int own = BestG(cell);
        if (own <= 0) return 0;
        int m = own - 1;
        for (int dir = 0; dir < 6; dir++)
        {
            int g = BestG(grid.Step(cell, dir));
            if (g >= 0 && g <= m) m = g;
        }
        int count = 0;
        for (int dir = 0; dir < 6; dir++)
        {
            var n = grid.Step(cell, dir);
            if (grid.InMap(n) && bestG[Index(n)] == m)
            {
                mask |= 1 << dir;
                count++;
            }
        }
        return count;
    }

    /// <summary>
    /// <c>NMap::AStar::BuildPath(out, randomize)</c> S 00676d10: the found path <c>[from, ..., to]</c> after a search that
    /// ended in <see cref="AStarState.Found"/>.
    /// <para>
    /// Neighbouring ends give <c>[from, to]</c> with no draw. Otherwise <c>dir</c> starts at 0, or at
    /// <c>rng % 6</c> (one draw) when randomised; at every cell, if <c>dir</c> is not among the descent directions, it
    /// becomes the lowest of them, or, randomised, the <c>(rng % count + 1)</c>-th in ascending order (one draw, also
    /// when there is only one); then one step in <c>dir</c>. A direction is kept as long as it still descends.
    /// </para>
    /// </summary>
    public void BuildPath(List<GridCell> outPath, bool randomize, SimRandom rng)
    {
        outPath.Clear();
        var (from, to) = Query;
        outPath.Add(from);
        if (grid.Distance(to, from) == 1)
        {
            outPath.Add(to);
            return;
        }
        int dir = 0;
        if (randomize) dir = (int)(rng.Next() % 6);
        var p = from;
        do
        {
            int count = GetDescentDirections(p, out int mask);
            if ((mask & (1 << dir)) == 0)
            {
                // the original divides by the count (randomised) or keeps the direction (not); either way an empty set
                // means the search did not reach this cell
                if (count == 0) throw new InvalidOperationException($"no descent from {p}: BuildPath without a found path");
                int pick = randomize ? (int)(rng.Next() % (uint)count) + 1 : 1;
                for (int scan = 0; pick > 0 && scan < 6; scan++)
                    if ((mask & (1 << scan)) != 0)
                    {
                        pick--;
                        dir = scan;
                    }
            }
            p = grid.Step(p, dir);
            outPath.Add(p);
        }
        while (p != to);
    }

    /// <summary>
    /// <c>NMap::AStar::BuildPathReversed</c> S 00676e80: the cells of <see cref="BuildPath"/> in the order
    /// <c>[to, ..., from]</c>, the order in which the free walkers store their path.
    /// <para>
    /// As in the original, neighbouring ends <b>append</b> <c>[to, from]</c> to whatever <paramref name="outPath"/>
    /// holds, while a searched path replaces its contents.
    /// </para>
    /// </summary>
    public void BuildPathReversed(List<GridCell> outPath, bool randomize, SimRandom rng)
    {
        var (from, to) = Query;
        if (grid.Distance(to, from) == 1)
        {
            outPath.Add(to);
            outPath.Add(from);
            return;
        }
        BuildPath(scratch, randomize, rng);
        outPath.Clear();
        for (int i = scratch.Count - 1; i >= 0; i--) outPath.Add(scratch[i]);
    }

    readonly List<GridCell> scratch = new();
}
