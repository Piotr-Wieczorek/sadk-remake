using Sadk.Engine;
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
[ModApi(Since = "0.4")]
public readonly record struct AStarQuery(GridCell From, GridCell To);

/// <summary>
/// The three virtual slots of <c>NMap::AStar</c> a derived search overrides (vtable S 007f89c8, map-resources.md §2.8):
/// the free walkers' base cost (<see cref="FreeWalkStepCost"/>), animals, streets and ships each bring their own.
/// </summary>
[ModApi(Since = "0.4")]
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
/// (S 005657b0). The costs are read from the terrain world's <c>terrain.walk</c> table (<see cref="TerrainWalk"/>), the
/// original's numbers above unless a mod layers the rule.
/// </summary>
public sealed class FreeWalkStepCost(IHexGrid grid, IWalkTerrain terrain) : IAStarStepCost
{
    // the terrain world's terrain.walk table, read once
    readonly TerrainWalk walk = terrain.Walk;

    /// <summary>
    /// The cheapest step of the original's table: 3, on level ground without the deposit bit (a world's table:
    /// <see cref="TerrainWalk.MinStepCost"/>).
    /// </summary>
    public const int MinStepCost = 3;

    /// <summary>
    /// The dearest step of the original's table: 9, slope class −3 (7) onto a cell with the deposit bit (+2) (a world's table:
    /// <see cref="TerrainWalk.MaxStepCost"/>).
    /// </summary>
    public const int MaxStepCost = 9;

    public bool CanSearch(AStarQuery query, int arg) => true;

    public void PrepareSearch(AStarQuery query) { }

    public int GetStepCost(AStarQuery query, GridCell a, GridCell b, int arg)
    {
        if (arg == 0 && !terrain.IsWalkable(b) && b != query.From) return -1;
        return walk.StepCost(SlopeRules.CellSlopeClass(grid, terrain, a, b), terrain.HasDepositBit(b));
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
/// (<c>AStarNodeList_InsertSorted</c> S 0067c560, <c>UpdateG</c> S 0067c650). This order is kept here as a queue per
/// <c>f</c>, which pops the same node as the original's list.</item>
/// <item>The step cost of a cell already reached at no more than the popped node's cost is not asked again, as no answer could
/// improve it. A step cost that remembers something while it is asked (<c>StreetPathAnalyzer</c> latches a street) was asked
/// about that cell when it was reached; the start node alone was not, so it is still asked.</item>
/// </list>
/// </summary>
public sealed class AStar
{
    // what a search knows of a cell; a search forgets the one before by taking the next number
    internal struct Node
    {
        // the search that reached the cell
        public int Search;
        public int BestG;
        // its entry in the open list, -1 when it is not open
        public int Entry;
    }

    readonly IHexGrid grid;
    readonly int width, height;
    readonly AStarNodes store;
    readonly Node[] nodes;
    // the store's number of this searcher's last search, 0 before its first
    int search;
    // the f from which the search gives up (FindPath's bound), int.MaxValue for none
    int fLimit = int.MaxValue;
    // the open list: per f a queue of entries (first and last, as entry + 1, 0 for none), between the lowest and the highest f.
    // An improved node gets a new entry; its old one is passed over when its turn comes
    int[] first = new int[256], last = new int[256];
    int lowest, highest = -1;
    int[] entryCell = new int[256], entryNext = new int[256];
    int entries, openCount;
    // the entries with an f the queues do not go up to, which only a mod's step costs reach
    readonly PriorityQueue<int, (int F, int Entry)> far = new();
    const int FarF = 1 << 16;
    IAStarStepCost? cost;
    int arg;

    // HexGrid's steps 0..5, first the even rows', then the odd rows'
    static readonly int[] StepX = Enumerable.Range(0, 12).Select(i => HexGrid.Offset(i % 6, i >= 6).Dx).ToArray(),
        StepY = Enumerable.Range(0, 6).Select(dir => HexGrid.Offset(dir, false).Dy).ToArray();

    /// <summary>
    /// A search over the grid's cells with a per-cell grid of its own (<c>NMap::AStar::Init(width, height)</c> S 006766c0
    /// allocates it).
    /// </summary>
    public AStar(IHexGrid grid) : this(grid, new AStarNodes(grid)) { }

    /// <summary>
    /// A search over the grid's cells on a per-cell grid it shares with other searches (<see cref="AStarNodes"/>): each of
    /// them reads its cells (<see cref="BuildPath"/>, <see cref="BestG"/>) before the next search over the store begins, and
    /// one that reads later is told so (<see cref="InvalidOperationException"/>) instead of reading another search's cells.
    /// </summary>
    /// <exception cref="ArgumentException">the store is not the grid's size</exception>
    public AStar(IHexGrid grid, AStarNodes nodes)
    {
        this.grid = grid;
        (width, height) = (grid.Width, grid.Height);
        if (nodes.Cells != width * height) throw new ArgumentException($"a store of {nodes.Cells} cells for a grid of {width * height}", nameof(nodes));
        store = nodes;
        this.nodes = nodes.Nodes;
        State = AStarState.Ready;
    }

    /// <summary>
    /// The state after the last <see cref="FindPath(GridCell, GridCell, IAStarStepCost, int, int)"/>.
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

    int Index(GridCell c) => c.Y * width + c.X;

    /// <summary>
    /// The best cost found for a cell in the last search, −1 when it was not reached; 0 at <see cref="AStarQuery.To"/>.
    /// </summary>
    /// <exception cref="InvalidOperationException">another search over the shared cells (<see cref="AStarNodes"/>) began since</exception>
    public int BestG(GridCell c)
    {
        if (search != store.Search)
        {
            // before its first search no cell is reached
            if (search == 0) return -1;
            throw new InvalidOperationException("another search over the shared cells began since this one: a search's cells are read before the next search (AStarNodes)");
        }
        if (!grid.InMap(c)) return -1;
        ref readonly var n = ref nodes[Index(c)];
        return n.Search == search ? n.BestG : -1;
    }

    /// <summary>
    /// <c>NMap::AStar::FindPath(from, to, arg)</c> S 00676900.
    /// </summary>
    public AStarState FindPath(GridCell from, GridCell to, IAStarStepCost stepCost, int searchArg) =>
        FindPath(from, to, stepCost, searchArg, int.MaxValue);

    /// <summary>
    /// <see cref="FindPath(GridCell, GridCell, IAStarStepCost, int)"/> that gives up with <see cref="AStarState.NoPath"/> when the
    /// node to expand next has <c>f = g + h</c> of <paramref name="limit"/> or more. The original's search has no such bound
    /// (its third argument is the step cost's); a caller that sets one shows that every path found beyond it would be refused
    /// anyway (the construction place search, <c>SearchConstructionPlace.SearchLimit</c>). Up to the bound the search is the
    /// same, node for node: with step costs of 1 or more the expanded <c>f</c> never decreases (the hex distance changes by
    /// at most 1 a step), so the nodes left when it gives up are those a search to the end would expand after it.
    /// </summary>
    public AStarState FindPath(GridCell from, GridCell to, IAStarStepCost stepCost, int searchArg, int limit)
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
        fLimit = limit;
        Reset();
        Insert(Index(to), 0, grid.Distance(to, from));
        while (Step()) { }
        cost = null;
        return State;
    }

    void Reset()
    {
        // AStarNodeLists::Reset: bestG = -1 everywhere, both lists emptied: the store's next number
        if (++store.Search == int.MaxValue)
        {
            Array.Clear(nodes);
            store.Search = 1;
        }
        search = store.Search;
        if (highest >= 0)
        {
            Array.Clear(first, 0, highest + 1);
            Array.Clear(last, 0, highest + 1);
        }
        far.Clear();
        lowest = 0;
        highest = -1;
        entries = openCount = 0;
    }

    // the node into the open list behind every node of the same f
    void Insert(int cell, int g, int h)
    {
        ref var n = ref nodes[cell];
        if (n.Search != search)
        {
            n.Search = search;
            n.Entry = -1;
        }
        if (n.Entry < 0) openCount++;
        n.BestG = g;
        n.Entry = entries;
        if (entries == entryCell.Length)
        {
            Array.Resize(ref entryCell, entries * 2);
            Array.Resize(ref entryNext, entries * 2);
        }
        entryCell[entries] = cell;
        entryNext[entries] = 0;
        int f = g + h;
        if ((uint)f >= FarF)
        {
            far.Enqueue(entries, (f, entries));
            entries++;
        }
        else
        {
            if (f >= first.Length)
            {
                int length = Math.Max(f + 1, first.Length * 2);
                Array.Resize(ref first, length);
                Array.Resize(ref last, length);
            }
            entries++;
            if (last[f] == 0) first[f] = entries;
            else entryNext[last[f] - 1] = entries;
            last[f] = entries;
            if (f < lowest) lowest = f;
            if (f > highest) highest = f;
        }
    }

    // the front node out of the open list, which is not empty
    int Pop()
    {
        while (true)
        {
            while (lowest <= highest && first[lowest] == 0) lowest++;
            int e;
            if (lowest <= highest)
            {
                e = first[lowest] - 1;
                if ((first[lowest] = entryNext[e]) == 0) last[lowest] = 0;
            }
            else e = far.Dequeue();
            int cell = entryCell[e];
            if (nodes[cell].Entry != e) continue;       // an old entry of a node that was re-inserted
            nodes[cell].Entry = -1;
            openCount--;
            return cell;
        }
    }

    /// <summary>
    /// NMap::AStar::Step S 00676700.
    /// [decision: closed — a step of the search, the hot loop of every path; its step costs are terrain.walk's]
    /// </summary>
    bool Step()
    {
        if (openCount == 0)
        {
            State = AStarState.NoPath;
            return false;
        }
        int ci = Pop();
        var query = Query;
        var (from, to) = query;
        var cur = new GridCell(ci % width, ci / width);
        int curG = nodes[ci].BestG, start = Index(to), odd = (cur.Y & 1) * 6;
        // the caller's bound (FindPath's limit): the node's f is its entry's, g + the distance to From
        if (fLimit != int.MaxValue && curG + HexGrid.Distance(MapGrid.Of(cur), MapGrid.Of(from)) >= fLimit)
        {
            State = AStarState.NoPath;
            return false;
        }
        Expanded++;
        for (int dir = 0; dir < 6; dir++)
        {
            int x = cur.X + StepX[odd + dir], y = cur.Y + StepY[dir];
            if ((uint)x >= (uint)width || (uint)y >= (uint)height) continue;
            int i = y * width + x;
            ref readonly var node = ref nodes[i];
            bool reached = node.Search == search;
            if (reached && node.BestG <= curG && i != start) continue;
            var n = new GridCell(x, y);
            int c = cost!.GetStepCost(query, cur, n, arg);
            if (c < 0) continue;
            // AStarNodeLists::PushOrImprove S 0067bef0. Not reached yet; or improved: an open node is re-inserted with the new g
            // (UpdateG keeps h, which is the same HexDistance), a closed node is taken from the closed list and inserted
            if (!reached || node.BestG > curG + c) Insert(i, curG + c, HexGrid.Distance(MapGrid.Of(n), MapGrid.Of(from)));
            if (n == from)
            {
                State = AStarState.Found;
                return false;
            }
        }
        return true;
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
            if (BestG(grid.Step(cell, dir)) == m)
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
    /// <exception cref="InvalidOperationException">the found search does not descend to its end (<see cref="TryBuildPath"/>)</exception>
    public void BuildPath(List<GridCell> outPath, bool randomize, SimRandom rng)
    {
        if (!TryBuildPath(outPath, randomize, rng))
            throw new InvalidOperationException($"no descent from {Query.From} to {Query.To}: BuildPath without a found path");
    }

    /// <summary>
    /// <see cref="BuildPath"/>, false instead of a throw when the search does not descend to its end: a cell on the way
    /// without a descent, or a walk longer than the grid has cells (the original divides by zero or walks on without a bound).
    /// A found search always descends, unless a mod's step cost (<see cref="IAStarStepCost"/>) answered differently between
    /// the searches that reached the cells; then the path is "not found". The draws made before the failure stay drawn, the
    /// same on every machine.
    /// </summary>
    public bool TryBuildPath(List<GridCell> outPath, bool randomize, SimRandom rng)
    {
        outPath.Clear();
        var (from, to) = Query;
        outPath.Add(from);
        if (grid.Distance(to, from) == 1)
        {
            outPath.Add(to);
            return true;
        }
        int dir = 0, guard = grid.Width * grid.Height;
        if (randomize) dir = (int)(rng.Next() % 6);
        var p = from;
        do
        {
            int count = GetDescentDirections(p, out int mask);
            if ((mask & (1 << dir)) == 0)
            {
                // the original divides by the count (randomised) or keeps the direction (not); either way an empty set
                // means the search did not reach this cell
                if (count == 0) return false;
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
            if (--guard < 0) return false;
        }
        while (p != to);
        return true;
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

/// <summary>
/// The per-cell grid of A* searches over one grid (12 bytes a cell), which searches that never overlap share instead of one
/// each (<see cref="AStar(IHexGrid, AStarNodes)"/>; the map's <c>MapSystem.SearchNodes</c>): a search takes the store's next
/// number, so the cells another search reached read as not reached, as on a grid of its own. A search is over once its
/// caller has read its path; the next search over the store, by any searcher, begins a new one.
/// </summary>
public sealed class AStarNodes
{
    /// <summary>
    /// A store for the grid's cells, every cell not reached.
    /// </summary>
    public AStarNodes(IHexGrid grid)
    {
        Cells = grid.Width * grid.Height;
        Nodes = new AStar.Node[Cells];
    }

    /// <summary>
    /// The cells the store holds (the grid's width times its height).
    /// </summary>
    public int Cells { get; }

    internal readonly AStar.Node[] Nodes;

    // the number of the last search begun over the store (the search marks of its cells)
    internal int Search = 1;
}
