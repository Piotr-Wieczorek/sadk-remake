using Core.Game.Map.Kernels;
using Core.Game.Settlers.Kernels;
using Sadk.Engine.Simulation;

namespace Sadk.Tests.Simulation.Kernels;

/// <summary>
/// The free walkers' path search against map-resources.md §3.12 and settlers-jobs.md §3.8.3: the start node built from
/// <c>to</c>, FIFO among equal <c>f</c>, the stop when <c>from</c> is first reached, <c>BuildPathReversed</c>'s draws.
/// </summary>
public sealed class AStarTests
{
    // a mod's step cost that flips its answer between asks: every second answer is 0, so neighbours can end with the same cost
    // and the found search does not descend to its end; with zeroOnly every answer is 0
    sealed class FlippingStepCost(bool zeroOnly) : IAStarStepCost
    {
        int asks;

        public bool CanSearch(AStarQuery query, int arg) => true;

        public void PrepareSearch(AStarQuery query) { }

        public int GetStepCost(AStarQuery query, GridCell a, GridCell b, int arg) => zeroOnly || asks++ % 2 == 1 ? 0 : 3;
    }

    /// <summary>
    /// A found search whose costs do not descend to its end (a mod's step cost that answers 0, or flips between asks) builds no
    /// path: <see cref="AStar.TryBuildPath"/> answers false, within as many steps as the grid has cells, instead of dividing by
    /// zero or walking on; <see cref="AStar.BuildPath"/> keeps its throw for the callers that rely on a found path.
    /// </summary>
    [Fact]
    public void AStepCostThatFlipsItsAnswerGivesNoPathInsteadOfAThrow()
    {
        var w = new KernelWorld(width: 12, height: 12);
        var search = w.Walk.FreePaths.Search;
        var path = new List<GridCell>();
        Assert.Equal(AStarState.Found, search.FindPath(new GridCell(1, 1), new GridCell(8, 6), new FlippingStepCost(zeroOnly: true), 0));
        Assert.False(search.TryBuildPath(path, true, w.Random));
        Assert.Throws<InvalidOperationException>(() => search.BuildPath(path, false, w.Random));
        // flipping: a path is built or none is, never a throw or an endless walk
        for (int y = 2; y < 10; y++)
        {
            if (search.FindPath(new GridCell(1, 1), new GridCell(9, y), new FlippingStepCost(zeroOnly: false), 0) != AStarState.Found) continue;
            if (search.TryBuildPath(path, true, w.Random))
            {
                Assert.Equal(new GridCell(1, 1), path[0]);
                Assert.Equal(new GridCell(9, y), path[^1]);
            }
        }
    }

    [Fact]
    // two searches on one per-cell grid (AStarNodes): each reads as on a grid of its own as long as it reads before the next
    // search over the store; one that reads after another search began is told so instead of reading that search's cells
    public void SearchesOnSharedNodesReadTheirOwnCellsOrAreTold()
    {
        var w = new KernelWorld(width: 9, height: 9);
        var cost = new FreeWalkStepCost(w.Grid, w.Terrain);
        var own = new AStar(w.Grid);
        var nodes = new AStarNodes(w.Grid);
        var a = new AStar(w.Grid, nodes);
        var b = new AStar(w.Grid, nodes);
        Assert.Equal(-1, a.BestG(new GridCell(4, 4)));                   // before its first search no cell is reached
        var cells = Enumerable.Range(0, 81).Select(i => new GridCell(i % 9, i / 9)).ToList();
        Assert.Equal(AStarState.Found, own.FindPath(new GridCell(0, 0), new GridCell(6, 5), cost, 0));
        Assert.Equal(AStarState.Found, a.FindPath(new GridCell(0, 0), new GridCell(6, 5), cost, 0));
        Assert.Equal(cells.Select(own.BestG), cells.Select(a.BestG));
        var path = new List<GridCell>();
        var ownPath = new List<GridCell>();
        own.BuildPath(ownPath, false, w.Random);
        a.BuildPath(path, false, w.Random);
        Assert.Equal(ownPath, path);
        // b searches elsewhere: its cells are its own, and a may no longer read
        Assert.Equal(AStarState.Found, own.FindPath(new GridCell(8, 8), new GridCell(2, 7), cost, 0));
        Assert.Equal(AStarState.Found, b.FindPath(new GridCell(8, 8), new GridCell(2, 7), cost, 0));
        Assert.Equal(cells.Select(own.BestG), cells.Select(b.BestG));
        Assert.Throws<InvalidOperationException>(() => a.BestG(new GridCell(1, 1)));
        Assert.Throws<InvalidOperationException>(() => a.BuildPath(path, false, w.Random));
        Assert.Throws<ArgumentException>(() => new AStar(new KernelWorld(width: 5, height: 5).Grid, nodes));
    }

    [Fact]
    public void AnOpenFieldPathByHand()
    {
        // from (0,0) to (2,0). The search starts at to = (2,0): its in-map neighbours (3,0) f6, (1,0) f4, (1,1) f5,
        // (2,1) f6 go in by f, (2,1) after (3,0) (equal f, first in first out). Popping (1,0) reaches (0,0) = from: found,
        // after two pops. bestG: (2,0) 0, the four neighbours 3, (0,0) 6.
        var w = new KernelWorld(width: 5, height: 5);
        var search = w.Walk.FreePaths.Search;
        Assert.Equal(AStarState.Found, search.FindPath(new GridCell(0, 0), new GridCell(2, 0), new FreeWalkStepCost(w.Grid, w.Terrain), 0));
        Assert.Equal(2, search.Expanded);
        Assert.Equal(new[] { 0, 3, 3, 3, 3, 6, -1 },
            new[] { (2, 0), (3, 0), (1, 0), (1, 1), (2, 1), (0, 0), (0, 1) }.Select(c => search.BestG(new GridCell(c.Item1, c.Item2))).ToArray());
        // the build from (0,0): first draw 1257492815 % 6 = 5; 5 does not descend (only direction 0 does) → second draw,
        // pick 1 of 1 → 0; at (1,0) direction 0 still descends → no draw. Two draws.
        var path = new List<GridCell>();
        search.BuildPathReversed(path, true, w.Random);
        Assert.Equal(new[] { new GridCell(2, 0), new GridCell(1, 0), new GridCell(0, 0) }, path);
        Assert.Equal(2, w.Random.Draws);
        Assert.Equal(1257492815u % 6, 5u);
    }

    [Fact]
    public void ACorridorWithATurnDrawsOncePlusOncePerDirectionChange()
    {
        // a forced path: east along row 4 from (1,4) to (4,4), then north-east (direction 1) to (5,1)
        var w = new KernelWorld(width: 8, height: 6);
        var cells = new List<GridCell> { new(1, 4), new(2, 4), new(3, 4), new(4, 4) };
        var c = new GridCell(4, 4);
        for (int i = 0; i < 3; i++) cells.Add(c = w.Grid.Step(c, 1));
        w.Terrain.OnlyWalkable(cells);
        var target = cells[^1];
        Assert.Equal(new GridCell(5, 1), target);
        var finder = w.Walk.FreePaths;
        var path = new List<GridCell>();
        Assert.True(finder.FindPath(cells[0], target, false, path));
        cells.Reverse();
        Assert.Equal(cells, path);
        // the initial draw gives 5 (not descending) → a draw; the turn from 0 to 1 → a draw: three in all
        Assert.Equal(3, w.Random.Draws);
    }

    [Fact]
    public void NeighbouringEndsNeedNoSearchNoStepCostAndNoDraw()
    {
        var w = new KernelWorld(width: 6, height: 6);
        var from = new GridCell(2, 2);
        var to = w.Grid.Step(from, 5);
        w.Terrain.Blocked.Add(to); // even a blocked neighbour: FindPath does not ask the step cost for adjacent ends
        var path = new List<GridCell>();
        Assert.True(w.Walk.FreePaths.FindPath(from, to, false, path));
        Assert.Equal(new[] { to, from }, path);
        Assert.Equal(0, w.Random.Draws);
        Assert.Equal(0, w.Walk.FreePaths.Search.Expanded);
    }

    [Fact]
    public void TheBuildingToOwnFlagStepDrawsNothing()
    {
        var w = new KernelWorld(width: 6, height: 6);
        var anchor = new GridCell(2, 3);
        var flag = w.Objects.AddBuildingWithFlag(w.Grid, anchor, building: 100, flag: 200);
        var finder = w.Walk.FreePaths;
        Assert.True(finder.IsBuildingToOwnFlagStep(anchor, flag));
        Assert.True(finder.IsBuildingToOwnFlagStep(flag, anchor));
        var path = new List<GridCell>();
        Assert.True(finder.FindPath(anchor, flag, false, path));
        Assert.Equal(new[] { flag, anchor }, path);
        path.Clear();
        Assert.True(finder.FindPath(flag, anchor, false, path));
        Assert.Equal(new[] { anchor, flag }, path);
        Assert.Equal(0, w.Random.Draws);
        // a flag that is not the building's own takes the search
        w.Objects.OwnFlag[100] = 999;
        Assert.False(finder.IsBuildingToOwnFlagStep(anchor, flag));
    }

    [Fact]
    public void AstarModeLetsThePathCrossBlockedCells()
    {
        // a wall across the map with no gap: only astarMode (ignoreBlocking) finds a way
        var w = new KernelWorld(width: 8, height: 7);
        for (int y = 0; y < 7; y++) w.Terrain.Blocked.Add(new GridCell(4, y));
        var from = new GridCell(1, 3);
        var to = new GridCell(6, 3);
        var path = new List<GridCell>();
        Assert.False(w.Walk.FreePaths.FindPath(from, to, false, path));
        Assert.Equal(AStarState.NoPath, w.Walk.FreePaths.Search.State);
        Assert.True(w.Walk.FreePaths.FindPath(from, to, true, path));
        Assert.Equal(new[] { to }, path.Take(1));
        Assert.Equal(from, path[^1]);
        Assert.Contains(path, c => c.X == 4);
        // the walker's start (the search's From) is exempt from the walkability test
        w.Terrain.Blocked.Add(from);
        Assert.True(w.Walk.FreePaths.FindPath(from, new GridCell(1, 6), false, path));
    }

    [Fact]
    public void StepCostsFollowTheSlopeClassAndDepositBit()
    {
        var w = new KernelWorld(width: 6, height: 3);
        var cost = new FreeWalkStepCost(w.Grid, w.Terrain);
        var q = new AStarQuery(new GridCell(0, 0), new GridCell(5, 0));
        var a = new GridCell(3, 0);
        var b = new GridCell(2, 0);
        foreach (var (drop, expected) in new[] { (0, 3), (-300, 4), (-700, 5), (-1500, 7), (-2500, 3), (300, 3) })
        {
            w.Terrain.Height = v => v.X == 8 ? drop : 0; // b's centre is vertex (8, 0)
            Assert.Equal(expected, cost.GetStepCost(q, a, b, 0));
        }
        w.Terrain.Height = _ => 0;
        w.Terrain.Deposits.Add(b);
        Assert.Equal(5, cost.GetStepCost(q, a, b, 0));
        w.Terrain.Blocked.Add(b);
        Assert.Equal(-1, cost.GetStepCost(q, a, b, 0));
        Assert.Equal(5, cost.GetStepCost(q, a, b, 1));
        Assert.Equal(5, cost.GetStepCost(new AStarQuery(b, q.To), a, b, 0)); // b is the search's from
    }

    [Fact]
    public void TheSearchMatchesALiteralPortOfTheOriginalsListOnRandomMaps()
    {
        int compared = 0;
        for (int map = 0; map < 40; map++)
        {
            var gen = new Random(1000 + map);
            var w = new KernelWorld(width: 14, height: 11, seed: (uint)(0x5432ACE0 + map));
            for (int y = 0; y < 11; y++)
                for (int x = 0; x < 14; x++)
                {
                    if (gen.NextDouble() < 0.28) w.Terrain.Blocked.Add(new GridCell(x, y));
                    if (gen.NextDouble() < 0.1) w.Terrain.Deposits.Add(new GridCell(x, y));
                }
            var heights = new int[(4 * 14 + 1) * (4 * 11 + 1)];
            for (int i = 0; i < heights.Length; i++) heights[i] = gen.Next(-1600, 1600);
            w.Terrain.Height = v => heights[v.Y * (4 * 14 + 1) + v.X];
            var reference = new ReferenceAStar(w.Grid, w.Terrain, new SimRandom((uint)(0x5432ACE0 + map)));
            for (int pair = 0; pair < 12; pair++)
            {
                var from = new GridCell(gen.Next(14), gen.Next(11));
                var to = new GridCell(gen.Next(14), gen.Next(11));
                if (from == to) continue;
                bool astarMode = pair % 4 == 3;
                var path = new List<GridCell>();
                bool found = w.Walk.FreePaths.FindPath(from, to, astarMode, path);
                var expected = reference.FindPathReversed(from, to, astarMode);
                Assert.Equal(expected is not null, found);
                if (expected is not null) Assert.Equal(expected, path);
                Assert.Equal(reference.Random.Draws, w.Random.Draws);
                compared++;
            }
        }
        Assert.True(compared > 400);
    }

    /// <summary>
    /// Step costs as a mod may give them: so large that <c>f</c> leaves the queues the search keeps per <c>f</c>, and a
    /// step for free.
    /// </summary>
    [Theory]
    [InlineData(0)]
    [InlineData(400)]
    [InlineData(30000)]
    public void AModsStepCostsKeepTheOriginalsOrder(int factor)
    {
        for (int map = 0; map < 12; map++)
        {
            var gen = new Random(50 + map);
            var w = new KernelWorld(width: 14, height: 11);
            for (int y = 0; y < 11; y++)
                for (int x = 0; x < 14; x++)
                {
                    if (gen.NextDouble() < 0.2) w.Terrain.Blocked.Add(new GridCell(x, y));
                    if (gen.NextDouble() < 0.3) w.Terrain.Deposits.Add(new GridCell(x, y));
                }
            var reference = new ReferenceAStar(w.Grid, w.Terrain, new SimRandom(1)) { Factor = factor };
            var search = new AStar(w.Grid);
            var cost = new Scaled(new FreeWalkStepCost(w.Grid, w.Terrain), factor);
            for (int pair = 0; pair < 12; pair++)
            {
                var from = new GridCell(gen.Next(14), gen.Next(11));
                var to = new GridCell(gen.Next(14), gen.Next(11));
                if (w.Grid.Distance(from, to) < 2) continue;
                bool found = search.FindPath(from, to, cost, 0) == AStarState.Found;
                Assert.Equal(reference.Search(from, to, false), found);
                for (int y = 0; y < 11; y++)
                    for (int x = 0; x < 14; x++) Assert.Equal(reference.BestG(new GridCell(x, y)), search.BestG(new GridCell(x, y)));
            }
        }
    }

    sealed class Scaled(IAStarStepCost cost, int factor) : IAStarStepCost
    {
        public bool CanSearch(AStarQuery query, int arg) => cost.CanSearch(query, arg);
        public void PrepareSearch(AStarQuery query) => cost.PrepareSearch(query);
        public int GetStepCost(AStarQuery query, GridCell a, GridCell b, int arg) => cost.GetStepCost(query, a, b, arg) is >= 0 and var c ? c * factor : -1;
    }

    /// <summary>
    /// The original's search written out with its own data structures: the open and closed lists as linked lists of
    /// <c>{x, y, g, h, f}</c> nodes, sorted insertion before the first greater <c>f</c> (S 0067c560), <c>UpdateG</c> as
    /// remove and re-insert (S 0067c650), <c>PushOrImprove</c> S 0067bef0, <c>Step</c> S 00676700, <c>BuildPath</c>
    /// S 00676d10 and <c>GetDescentDirections</c> S 0067c0e0 as decompiled.
    /// </summary>
    sealed class ReferenceAStar(TestHexGrid grid, TestTerrain terrain, SimRandom random)
    {
        sealed record Node(int X, int Y, int G, int H)
        {
            public int F => G + H;
        }

        readonly LinkedList<Node> open = new();
        readonly LinkedList<Node> closed = new();
        int[] bestG = Array.Empty<int>();
        GridCell from, to;
        bool ignoreBlocking;
        public SimRandom Random { get; } = random;
        public int Factor { get; init; } = 1;
        public int BestG(GridCell c) => bestG[c.Y * grid.Width + c.X];

        int Cost(GridCell a, GridCell b)
        {
            if (!ignoreBlocking && !terrain.IsWalkable(b) && b != from) return -1;
            int d = terrain.VertexHeight(grid.CenterOf(b)) - terrain.VertexHeight(grid.CenterOf(a));
            int cls = SlopeRules.SlopeClass(d);
            int c = cls == -3 ? 7 : cls == -2 ? 5 : cls == -1 ? 4 : 3;
            return (terrain.HasDepositBit(b) ? c + 2 : c) * Factor;
        }

        void InsertSorted(LinkedList<Node> list, Node n)
        {
            for (var it = list.First; it is not null; it = it.Next)
                if (n.F < it.Value.F)
                {
                    list.AddBefore(it, n);
                    return;
                }
            list.AddLast(n);
        }

        static LinkedListNode<Node>? Find(LinkedList<Node> list, int x, int y)
        {
            for (var it = list.First; it is not null; it = it.Next)
                if (it.Value.X == x && it.Value.Y == y) return it;
            return null;
        }

        void PushOrImprove(Node n)
        {
            int i = n.Y * grid.Width + n.X;
            if (bestG[i] > -1)
            {
                if (bestG[i] <= n.G) return;
                var inOpen = Find(open, n.X, n.Y);
                if (inOpen is not null)
                {
                    int h = inOpen.Value.H;
                    open.Remove(inOpen);
                    InsertSorted(open, n with { H = h });
                    bestG[i] = n.G;
                    return;
                }
                var inClosed = Find(closed, n.X, n.Y);
                if (inClosed is not null) closed.Remove(inClosed);
            }
            InsertSorted(open, n);
            bestG[i] = n.G;
        }

        public List<GridCell>? FindPathReversed(GridCell f, GridCell t, bool mode)
        {
            // FreePath::FindPath: the building shortcut does not apply here (no objects)
            if (grid.Distance(t, f) == 1) return new List<GridCell> { t, f };
            return Search(f, t, mode) ? BuildPath() : null;
        }

        public bool Search(GridCell f, GridCell t, bool mode)
        {
            from = f;
            to = t;
            ignoreBlocking = mode;
            bestG = Enumerable.Repeat(-1, grid.Width * grid.Height).ToArray();
            open.Clear();
            closed.Clear();
            open.AddLast(new Node(to.X, to.Y, 0, grid.Distance(to, from)));
            bestG[to.Y * grid.Width + to.X] = 0;
            while (true)
            {
                if (open.Count == 0) return false;
                var cur = open.First!.Value;
                open.RemoveFirst();
                closed.AddLast(cur);
                bool found = false;
                for (int dir = 0; dir < 6 && !found; dir++)
                {
                    var n = grid.Step(new GridCell(cur.X, cur.Y), dir);
                    if (n.X < 0 || n.Y < 0 || n.X >= grid.Width || n.Y >= grid.Height) continue;
                    int c = Cost(new GridCell(cur.X, cur.Y), n);
                    if (c < 0) continue;
                    PushOrImprove(new Node(n.X, n.Y, cur.G + c, grid.Distance(n, from)));
                    if (n == from) found = true;
                }
                if (found) return true;
            }
        }

        List<GridCell> BuildPath()
        {
            var path = new List<GridCell> { from };
            uint dirNow = Random.Next() % 6;
            var p = from;
            do
            {
                int own = bestG[p.Y * grid.Width + p.X];
                int m = own - 1, count = 0, mask = 0;
                if (own > 0)
                {
                    for (int d = 0; d < 6; d++)
                    {
                        var n = grid.Step(p, d);
                        if (n.X < 0 || n.Y < 0 || n.X >= grid.Width || n.Y >= grid.Height) continue;
                        int g = bestG[n.Y * grid.Width + n.X];
                        if (g > -1 && g <= m) m = g;
                    }
                    for (int d = 0; d < 6; d++)
                    {
                        var n = grid.Step(p, d);
                        if (n.X < 0 || n.Y < 0 || n.X >= grid.Width || n.Y >= grid.Height) continue;
                        if (bestG[n.Y * grid.Width + n.X] == m)
                        {
                            mask |= 1 << d;
                            count++;
                        }
                    }
                }
                if ((mask & (1 << (int)dirNow)) == 0)
                {
                    int pick = (int)(Random.Next() % (uint)count) + 1;
                    for (int scan = 0; pick > 0 && scan < 6; scan++)
                        if ((mask & (1 << scan)) != 0)
                        {
                            pick--;
                            dirNow = (uint)scan;
                        }
                }
                p = grid.Step(p, (int)dirNow);
                path.Add(p);
            }
            while (p != to);
            path.Reverse();
            return path;
        }
    }
}
