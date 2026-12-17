using Core.Game.Map;
using Core.Game.Net;
using Sadk.Engine.Simulation;

namespace Core.Game.Editing;

/// <summary>
/// Routes, "Recompute all paths" (map-editor.md §4.3, Routes; <see cref="MapEditing.RecomputeRoutes"/>): the DnG map converter's
/// route generator (DnG-AdK-Mapedit, <c>HexPathfinding.cs</c>, <c>HexPathfinder.SolveMultiPathfinding</c>, S2-modders), ported
/// step by step, which lays all of a map's connections together, so that no two share a cell, at the least total cost it finds.
/// <list type="bullet">
/// <item><b>The cells.</b> DnG's land (impassable) is a cell whose sample vertex is at or above the water level, or that holds a
/// spawn point or a blocking doodad (its logic-object bit; DnG sets their height to 0): here a cell that is not free water (water
/// 0x4 without a logic object 0x400), as <see cref="RouteSearch"/> reads it. The start and target of every other connection are
/// impassable, a connection's own target always enterable, its own start never entered again. Nothing else on the map stops a
/// route: the routes being laid again ignore their old cells, and a harbour exit without a route is a cell like any other, as a
/// buoy spot without a connection does not exist for DnG.</item>
/// <item><b>The costs</b> (<see cref="RouteCosts"/>, the values DnG's constants have): each cell entered costs
/// <see cref="RouteCosts.Base"/>; <see cref="RouteCosts.Shallow"/> in shallow water (the game's shallow-water rule, as
/// <see cref="RouteSearch"/>) or next to land, <see cref="RouteCosts.Coast"/> more next to land; <see cref="RouteCosts.Edge"/>
/// within <see cref="RouteCosts.EdgeMargin"/> cells of the edge; <see cref="RouteCosts.ForeignEnd"/> on or next to the start or
/// target of another connection (never next to an exit without a route); <see cref="RouteCosts.Turn"/> for each change of
/// direction. No straightening afterwards: the paths are the search's own, as DnG lays them.</item>
/// <item><b>The search</b>, as DnG's: (1) greedy routing, one connection after the other with the cells of those before
/// reserved, in several orders (the given one, shortest first, longest first, eight shuffles from DnG's seed), the best kept,
/// then up to three times with the failed connections first; (2) negotiated congestion (PathFinder): every path routed with
/// overlaps allowed at a rising price, up to 40 rounds, then made legal (the paths with fewest conflicts kept, the rest routed
/// again around them); (3) each of the two results polished by rip-up-and-reroute of one path at a time (up to 100 passes),
/// the better one then also by pairs of paths within two cells of each other routed again together in both orders (up to 3
/// passes). Results compare by the number of failed connections (a failure costs 1 000 000), then the total cost.</item>
/// </list>
/// DnG's shuffles come from <c>new Random(12345)</c>; the remake draws the same numbers from a port of that generator (.NET's
/// seeded <c>Random</c>, Knuth's subtractive generator), so its orders are DnG's. The connections come in the map's route
/// order (DnG: the harbours' list order, buoy 1 before buoy 2), which decides the identity order and ties.
/// </summary>
internal sealed class JointRouteSearch
{
    const long FailurePenalty = 1_000_000;
    const double InitialPresentFactor = 0.5;
    const double PresentFactorGrowth = 1.5;
    const double HistoryIncrement = 1.0;
    const int MaxRerouteIterations = 100;
    const int RandomRestarts = 8;
    const int MaxNegotiationIterations = 40;
    const int MaxPairwisePasses = 3;
    const int Seed = 12345;

    // DnG's direction order (0 E, 1 SE, 2 SW, 3 W, 4 NW, 5 NE) on the odd-r grid, as (dx, dy) for even and odd rows; the order
    // decides which of equally cheap ways the search keeps
    static readonly (int Dx, int Dy)[] EvenSteps = [(1, 0), (0, 1), (-1, 1), (-1, 0), (-1, -1), (0, -1)];
    static readonly (int Dx, int Dy)[] OddSteps = [(1, 0), (1, 1), (0, 1), (-1, 0), (0, -1), (1, -1)];

    readonly RouteCosts costs;
    readonly int width, height;
    readonly (MapPos Source, MapPos Target)[] connections;
    readonly bool[] land;
    readonly int[] staticCost;
    readonly bool[] endpoint;
    readonly int[] zoneCount;     // per cell: how many endpoints lie on it or next to it

    // the search's state arrays, one slot per cell and entry direction (−1..5), valid where their stamp is the search's
    readonly double[] g;
    readonly int[] parent;
    readonly int[] seen;
    readonly int[] closed;
    int stamp;

    // a path: its cells and the direction each was entered in (−1 for the start); empty when there is no way
    sealed class Path(List<MapPos> cells, List<int> headings)
    {
        public static readonly Path None = new([], []);
        public readonly List<MapPos> Cells = cells;
        public readonly List<int> Headings = headings;
        public int Count => Cells.Count;
    }

    sealed class Candidate(Path[] paths, long score, int failed)
    {
        public Path[] Paths { get; } = paths;
        public long Score { get; } = score;
        public int Failed { get; } = failed;
    }

    /// <param name="map">the map</param>
    /// <param name="costs">the costs</param>
    /// <param name="maxDepth">the deepest water a waterway may be built in (the shallow-water rule)</param>
    /// <param name="connections">the start and target cell of every connection</param>
    public JointRouteSearch(MapSystem map, RouteCosts costs, int maxDepth, IReadOnlyList<(MapPos Source, MapPos Target)> connections)
    {
        this.costs = costs;
        width = map.Width;
        height = map.Height;
        this.connections = connections.ToArray();
        int cells = width * height;
        land = new bool[cells];
        for (int y = 0; y < height; y++)
            for (int x = 0; x < width; x++)
                land[y * width + x] = (map.GridStateAt(new MapPos(x, y)) & (GridBits.Water | GridBits.LogicObject)) != GridBits.Water;
        staticCost = new int[cells];
        for (int y = 0; y < height; y++)
            for (int x = 0; x < width; x++)
            {
                var c = new MapPos(x, y);
                bool coast = false;
                for (int dir = 0; dir < 6 && !coast; dir++)
                    if (Neighbour(c, dir) is var n && InMap(n) && land[Index(n)]) coast = true;
                int cost = 0;
                if (coast || StreetRules.IsShallowWaterCell(map, c, maxDepth)) cost += costs.Shallow;
                if (coast) cost += costs.Coast;
                int m = costs.EdgeMargin;
                if (x < m || y < m || x >= width - m || y >= height - m) cost += costs.Edge;
                staticCost[Index(c)] = cost;
            }
        endpoint = new bool[cells];
        foreach (var (s, t) in this.connections)
        {
            if (InMap(s)) endpoint[Index(s)] = true;
            if (InMap(t)) endpoint[Index(t)] = true;
        }
        zoneCount = new int[cells];
        for (int i = 0; i < cells; i++)
        {
            if (!endpoint[i]) continue;
            var e = new MapPos(i % width, i / width);
            zoneCount[i]++;
            for (int dir = 0; dir < 6; dir++)
                if (Neighbour(e, dir) is var n && InMap(n)) zoneCount[Index(n)]++;
        }
        g = new double[cells * 7];
        parent = new int[cells * 7];
        seen = new int[cells * 7];
        closed = new int[cells * 7];
    }

    bool InMap(MapPos c) => c.X >= 0 && c.Y >= 0 && c.X < width && c.Y < height;

    int Index(MapPos c) => c.Y * width + c.X;

    static MapPos Neighbour(MapPos c, int dir)
    {
        var (dx, dy) = ((c.Y & 1) != 0 ? OddSteps : EvenSteps)[dir];
        return new MapPos(c.X + dx, c.Y + dy);
    }

    // DnG's GetDistance (odd-r to cube coordinates), the search's heuristic
    static int Distance(MapPos a, MapPos b)
    {
        int qa = a.X - (a.Y - (Math.Abs(a.Y) % 2)) / 2, qb = b.X - (b.Y - (Math.Abs(b.Y) % 2)) / 2;
        int sa = -qa - a.Y, sb = -qb - b.Y;
        return (Math.Abs(qa - qb) + Math.Abs(a.Y - b.Y) + Math.Abs(sa - sb)) / 2;
    }

    /// <summary>
    /// The paths, one per connection in the given order: the cells from start to target, or null where there is no way.
    /// </summary>
    public List<MapPos>?[] Solve()
    {
        int n = connections.Length;
        if (n == 0) return [];

        // stage 1: greedy routing in several orders
        var orders = BuildOrders();
        var best = MakeCandidate(GreedyRoute(orders[0]));
        for (int k = 1; k < orders.Count; k++)
        {
            var candidate = MakeCandidate(GreedyRoute(orders[k]));
            if (candidate.Score < best.Score) best = candidate;
        }
        for (int k = 0; k < 3 && best.Failed > 0; k++)
        {
            var previous = best;
            int[] failedFirst = Enumerable.Range(0, n).OrderBy(i => previous.Paths[i].Count == 0 ? 0 : 1).ToArray();
            var candidate = MakeCandidate(GreedyRoute(failedFirst));
            if (candidate.Score >= best.Score) break;
            best = candidate;
        }

        // stage 2: negotiated congestion
        var negotiated = MakeCandidate(Legalize(NegotiatedRoute()));

        // stage 3: polish
        Polish(best.Paths, 0);
        best = MakeCandidate(best.Paths);
        Polish(negotiated.Paths, 0);
        negotiated = MakeCandidate(negotiated.Paths);
        if (negotiated.Score < best.Score) best = negotiated;
        Polish(best.Paths, MaxPairwisePasses);

        return best.Paths.Select(p => p.Count == 0 ? null : p.Cells.ToList()).ToArray();
    }

    Candidate MakeCandidate(Path[] paths)
    {
        long score = 0;
        int failed = 0;
        for (int i = 0; i < paths.Length; i++)
        {
            score += ScorePath(i, paths[i]);
            if (paths[i].Count == 0) failed++;
        }
        return new Candidate(paths, score, failed);
    }

    // ── stage 1 ──────────────────────────────────────────────────────────────────────────────────────────────────────────

    int ConnectionDistance(int i) => Distance(connections[i].Source, connections[i].Target);

    List<int[]> BuildOrders()
    {
        int n = connections.Length;
        int[] identity = Enumerable.Range(0, n).ToArray();
        List<int[]> orders =
        [
            identity,
            identity.OrderBy(ConnectionDistance).ToArray(),
            identity.OrderByDescending(ConnectionDistance).ToArray(),
        ];
        var rng = new SeededRandom(Seed);
        for (int k = 0; k < RandomRestarts; k++)
        {
            int[] order = (int[])identity.Clone();
            for (int i = n - 1; i > 0; i--)
            {
                int j = rng.Next(i + 1);
                (order[i], order[j]) = (order[j], order[i]);
            }
            orders.Add(order);
        }
        return orders;
    }

    Path[] GreedyRoute(int[] order)
    {
        var paths = new Path[connections.Length];
        var reserved = new bool[width * height];
        foreach (int i in order)
        {
            var path = FindPath(i, reserved, null, null, 0);
            paths[i] = path;
            Reserve(path, reserved);
        }
        return paths;
    }

    // ── stage 2 ──────────────────────────────────────────────────────────────────────────────────────────────────────────

    Path[] NegotiatedRoute()
    {
        int n = connections.Length;
        var paths = new Path[n];
        for (int i = 0; i < n; i++) paths[i] = Path.None;
        var occupancy = new int[width * height];
        var history = new double[width * height];
        var overused = new bool[width * height];
        var overusedList = new List<int>();
        double presentFactor = InitialPresentFactor;
        for (int iter = 0; iter < MaxNegotiationIterations; iter++)
        {
            for (int i = 0; i < n; i++)
            {
                AddOccupancy(paths[i], occupancy, -1);
                paths[i] = FindPath(i, null, occupancy, history, presentFactor);
                AddOccupancy(paths[i], occupancy, +1);
            }
            overusedList.Clear();
            foreach (var path in paths)
                foreach (var c in path.Cells)
                {
                    int k = Index(c);
                    if (!endpoint[k] && occupancy[k] > 1 && !overused[k])
                    {
                        overused[k] = true;
                        overusedList.Add(k);
                    }
                }
            if (overusedList.Count == 0) break;
            foreach (int k in overusedList)
            {
                history[k] += HistoryIncrement * (occupancy[k] - 1);
                overused[k] = false;
            }
            presentFactor *= PresentFactorGrowth;
        }
        return paths;
    }

    // a possibly overlapping solution made legal: the paths with the fewest conflicts kept while they hit no kept path, the
    // others routed again around those kept
    Path[] Legalize(Path[] paths)
    {
        int n = paths.Length;
        var occupancy = new int[width * height];
        foreach (var path in paths) AddOccupancy(path, occupancy, +1);
        int ConflictCount(int i) => paths[i].Cells.Count(c => !endpoint[Index(c)] && occupancy[Index(c)] > 1);
        int[] order = Enumerable.Range(0, n).OrderBy(ConflictCount).ThenBy(i => i).ToArray();
        var result = new Path[n];
        var reserved = new bool[width * height];
        foreach (int i in order)
        {
            var path = paths[i];
            // no way even with overlaps allowed: there is none at all
            if (path.Count >= 2 && path.Cells.Any(c => reserved[Index(c)])) path = FindPath(i, reserved, null, null, 0);
            result[i] = path;
            Reserve(path, reserved);
        }
        return result;
    }

    // ── stage 3 ──────────────────────────────────────────────────────────────────────────────────────────────────────────

    void Polish(Path[] paths, int pairwisePasses)
    {
        var reserved = new bool[width * height];
        foreach (var path in paths) Reserve(path, reserved);
        RerouteSingles(paths, reserved);
        if (pairwisePasses <= 0 || paths.Length < 2) return;
        // a connection without a way even on an empty map is never worth trying again
        var impossible = new bool[paths.Length];
        for (int i = 0; i < paths.Length; i++)
            if (paths[i].Count == 0) impossible[i] = FindPath(i, null, null, null, 0).Count == 0;
        for (int pass = 0; pass < pairwisePasses; pass++)
        {
            if (!ReroutePairs(paths, reserved, impossible)) break;
            RerouteSingles(paths, reserved);
        }
    }

    // each path ripped up alone and routed again, kept when strictly cheaper
    void RerouteSingles(Path[] paths, bool[] reserved)
    {
        bool improved = true;
        int iter = 0;
        while (improved && iter < MaxRerouteIterations)
        {
            improved = false;
            iter++;
            for (int i = 0; i < paths.Length; i++)
            {
                var oldPath = paths[i];
                Release(oldPath, reserved);
                var newPath = FindPath(i, reserved, null, null, 0);
                if (ScorePath(i, newPath) < ScorePath(i, oldPath))
                {
                    paths[i] = newPath;
                    improved = true;
                }
                Reserve(paths[i], reserved);
            }
        }
    }

    // two interacting paths ripped up together and routed again in both orders, the better kept when their joint cost drops
    bool ReroutePairs(Path[] paths, bool[] reserved, bool[] impossible)
    {
        bool any = false;
        for (int i = 0; i < paths.Length; i++)
            for (int j = i + 1; j < paths.Length; j++)
            {
                if (impossible[i] || impossible[j]) continue;
                bool eligible = paths[i].Count == 0 || paths[j].Count == 0 || PathsInteract(paths[i], paths[j]);
                if (!eligible) continue;
                var oldI = paths[i];
                var oldJ = paths[j];
                long oldScore = ScorePath(i, oldI) + ScorePath(j, oldJ);
                Release(oldI, reserved);
                Release(oldJ, reserved);
                var (iFirst, jSecond) = RoutePair(i, j, reserved);
                long score1 = ScorePath(i, iFirst) + ScorePath(j, jSecond);
                var (jFirst, iSecond) = RoutePair(j, i, reserved);
                long score2 = ScorePath(i, iSecond) + ScorePath(j, jFirst);
                if (score1 < oldScore && score1 <= score2)
                {
                    paths[i] = iFirst;
                    paths[j] = jSecond;
                    any = true;
                }
                else if (score2 < oldScore)
                {
                    paths[i] = iSecond;
                    paths[j] = jFirst;
                    any = true;
                }
                Reserve(paths[i], reserved);
                Reserve(paths[j], reserved);
            }
        return any;
    }

    (Path First, Path Second) RoutePair(int first, int second, bool[] reserved)
    {
        var firstPath = FindPath(first, reserved, null, null, 0);
        Reserve(firstPath, reserved);
        var secondPath = FindPath(second, reserved, null, null, 0);
        Release(firstPath, reserved);
        return (firstPath, secondPath);
    }

    // whether the two paths come within two cells of each other (on the grid without its edge, as DnG's sets of neighbours)
    static bool PathsInteract(Path a, Path b)
    {
        foreach (var x in a.Cells)
            foreach (var y in b.Cells)
                if (Distance(x, y) <= 2) return true;
        return false;
    }

    // ── reservations (an endpoint is never reserved: it is shut to the other connections anyway) ────────────────────────

    void Reserve(Path path, bool[] reserved)
    {
        foreach (var c in path.Cells)
            if (!endpoint[Index(c)]) reserved[Index(c)] = true;
    }

    void Release(Path path, bool[] reserved)
    {
        foreach (var c in path.Cells)
            if (!endpoint[Index(c)]) reserved[Index(c)] = false;
    }

    void AddOccupancy(Path path, int[] occupancy, int delta)
    {
        foreach (var c in path.Cells)
            if (!endpoint[Index(c)]) occupancy[Index(c)] += delta;
    }

    // ── one path ─────────────────────────────────────────────────────────────────────────────────────────────────────────

    // whether the cell lies on or next to the start or target of another connection than the index's
    bool InForeignZone(int index, MapPos c)
    {
        int count = zoneCount[Index(c)];
        if (count == 0) return false;
        var (s, t) = connections[index];
        if (Distance(s, c) <= 1) count--;
        if (t != s && Distance(t, c) <= 1) count--;
        return count > 0;
    }

    // entering a cell, the turn aside: the base, the cell's own costs and the foreign endpoints'
    int StepCost(int index, MapPos c) =>
        costs.Base + staticCost[Index(c)] + (InForeignZone(index, c) ? costs.ForeignEnd : 0);

    // DnG's FindPath: an A* over a cell and the direction it was entered in. Hard (reserved given): the cells of other paths
    // are shut. Soft (occupancy and history given): they may be shared at a price. Land, the other connections' endpoints and
    // the path's own start are always shut, its own target always open.
    Path FindPath(int index, bool[]? reserved, int[]? occupancy, double[]? history, double presentFactor)
    {
        var (source, target) = connections[index];
        if (!InMap(source) || !InMap(target)) return Path.None;
        stamp++;
        int State(MapPos c, int h) => Index(c) * 7 + h + 1;
        MapPos CellOf(int s) => new(s / 7 % width, s / 7 / width);
        var open = new PriorityQueue<int, double>();
        int start = State(source, -1);
        g[start] = 0;
        seen[start] = stamp;
        parent[start] = -1;
        open.Enqueue(start, Distance(source, target));
        int end = -1;
        while (open.TryDequeue(out int current, out _))
        {
            if (closed[current] == stamp) continue;
            closed[current] = stamp;
            var cell = CellOf(current);
            if (cell == target)
            {
                end = current;
                break;
            }
            int heading = current % 7 - 1;
            double currentG = g[current];
            for (int dir = 0; dir < 6; dir++)
            {
                var n = Neighbour(cell, dir);
                if (!InMap(n) || n == source) continue;
                int k = Index(n);
                if (n != target && (land[k] || endpoint[k] || reserved?[k] == true)) continue;
                double moveCost = StepCost(index, n);
                if (history is not null) moveCost += history[k];
                if (occupancy is not null && !endpoint[k]) moveCost *= 1.0 + presentFactor * occupancy[k];
                if (heading != -1 && heading != dir) moveCost += costs.Turn;
                double tentative = currentG + moveCost;
                int next = State(n, dir);
                if (closed[next] == stamp) continue;
                if (seen[next] != stamp || tentative < g[next])
                {
                    seen[next] = stamp;
                    g[next] = tentative;
                    parent[next] = current;
                    open.Enqueue(next, tentative + Distance(n, target));
                }
            }
        }
        if (end < 0) return Path.None;
        var cells = new List<MapPos>();
        var headings = new List<int>();
        for (int s = end; s >= 0; s = parent[s])
        {
            cells.Add(CellOf(s));
            headings.Add(s % 7 - 1);
        }
        cells.Reverse();
        headings.Reverse();
        return new Path(cells, headings);
    }

    // a path's real cost, without the congestion terms; no way costs the failure penalty
    long ScorePath(int index, Path path)
    {
        if (path.Count == 0) return FailurePenalty;
        long total = 0;
        for (int i = 1; i < path.Count; i++)
        {
            long moveCost = StepCost(index, path.Cells[i]);
            int previous = path.Headings[i - 1];
            if (previous != -1 && previous != path.Headings[i]) moveCost += costs.Turn;
            total += moveCost;
        }
        return total;
    }

    /// <summary>
    /// .NET's seeded <c>System.Random(seed)</c> (the generator a seed selects, <c>Net5CompatSeedImpl</c>: Knuth's subtractive
    /// generator), so that the shuffles are DnG's; integer arithmetic but for <see cref="Next"/>'s scaling, which is exact IEEE
    /// double arithmetic on every machine.
    /// </summary>
    sealed class SeededRandom
    {
        readonly int[] seedArray = new int[56];
        int inext, inextp;

        public SeededRandom(int seed)
        {
            int subtraction = seed == int.MinValue ? int.MaxValue : Math.Abs(seed);
            int mj = 161803398 - subtraction;
            seedArray[55] = mj;
            int mk = 1;
            int ii = 0;
            for (int i = 1; i < 55; i++)
            {
                if ((ii += 21) >= 55) ii -= 55;
                seedArray[ii] = mk;
                mk = mj - mk;
                if (mk < 0) mk += int.MaxValue;
                mj = seedArray[ii];
            }
            for (int k = 1; k < 5; k++)
                for (int i = 1; i < 56; i++)
                {
                    int n = i + 30;
                    if (n >= 55) n -= 55;
                    seedArray[i] -= seedArray[1 + n];
                    if (seedArray[i] < 0) seedArray[i] += int.MaxValue;
                }
            inext = 0;
            inextp = 21;
        }

        int InternalSample()
        {
            int locINext = inext;
            if (++locINext >= 56) locINext = 1;
            int locINextp = inextp;
            if (++locINextp >= 56) locINextp = 1;
            int retVal = seedArray[locINext] - seedArray[locINextp];
            if (retVal == int.MaxValue) retVal--;
            if (retVal < 0) retVal += int.MaxValue;
            seedArray[locINext] = retVal;
            inext = locINext;
            inextp = locINextp;
            return retVal;
        }

        /// <summary>A number in [0, max).</summary>
        public int Next(int max) => (int)(InternalSample() * (1.0 / int.MaxValue) * max);
    }
}
