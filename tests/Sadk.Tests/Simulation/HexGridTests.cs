using Sadk.Engine.Simulation;

namespace Sadk.Tests.Simulation;

/// <summary>
/// The hex geometry of the engine (map-resources.md §3.1, map-format.md §5.1, §5.2): the direction table, the step with the
/// parity of each row, the distance, the spiral and ring walks, the cell-vertex relation and the doodad cell rule; and the
/// same against the original's data where the maps carry evidence.
/// </summary>
public sealed class HexGridTests
{
    [Fact]
    public void TheDirectionTableIsTheOriginals()
    {
        // map-format.md §5.1: (dx, dy) on even and odd rows
        var even = new[] { (1, 0), (0, -1), (-1, -1), (-1, 0), (-1, 1), (0, 1), (0, 2), (0, -2) };
        var odd = new[] { (1, 0), (1, -1), (0, -1), (-1, 0), (0, 1), (1, 1), (0, 2), (0, -2) };
        for (int dir = 0; dir < 8; dir++)
        {
            Assert.Equal(even[dir], HexGrid.Offset(dir, false));
            Assert.Equal(odd[dir], HexGrid.Offset(dir, true));
            Assert.Equal(new MapPos(10 + even[dir].Item1, 10 + even[dir].Item2), HexGrid.Step(new MapPos(10, 10), dir));
            Assert.Equal(new MapPos(10 + odd[dir].Item1, 11 + odd[dir].Item2), HexGrid.Step(new MapPos(10, 11), dir));
        }
        Assert.Throws<ArgumentOutOfRangeException>(() => HexGrid.Step(new MapPos(0, 0), 8));
        Assert.Equal(6, HexGrid.Directions);
    }

    [Fact]
    public void AStepOfSeveralTakesEachRowsParity()
    {
        // two steps in direction 4 from an even row: (-1, +1) then, from the odd row, (0, +1)
        Assert.Equal(new MapPos(9, 12), HexGrid.Step(new MapPos(10, 10), 4, 2));
        // and from an odd row: (0, +1) then (-1, +1)
        Assert.Equal(new MapPos(9, 13), HexGrid.Step(new MapPos(10, 11), 4, 2));
        // three steps in direction 1 and back in direction 4 return home on either parity
        foreach (var p in new[] { new MapPos(7, 4), new MapPos(7, 5) })
            Assert.Equal(p, HexGrid.Step(HexGrid.Step(p, 1, 3), 4, 3));
    }

    [Fact]
    public void OppositeDirectionsUndoEachOther()
    {
        foreach (var p in new[] { new MapPos(5, 6), new MapPos(5, 7) })
            for (int dir = 0; dir < 6; dir++)
                Assert.Equal(p, HexGrid.Step(HexGrid.Step(p, dir), (dir + 3) % 6));
    }

    [Fact]
    public void TheDistanceOfANeighbourIsOneAndOfEveryRingCellItsRing()
    {
        foreach (var c in new[] { new MapPos(20, 20), new MapPos(20, 21), new MapPos(3, 2) })
        {
            Assert.Equal(0, HexGrid.Distance(c, c));
            foreach (var n in HexGrid.Neighbours(c)) Assert.Equal(1, HexGrid.Distance(c, n));
            for (int r = 1; r <= 7; r++)
                foreach (var cell in HexGrid.Ring(c, r))
                {
                    Assert.Equal(r, HexGrid.Distance(c, cell));
                    Assert.Equal(r, HexGrid.Distance(cell, c));
                }
        }
    }

    [Fact]
    public void TheDistanceFollowsTheFormula()
    {
        // map-resources.md §3.1 by hand: dy odd shortens the column difference toward the shifted side
        Assert.Equal(3, HexGrid.Distance(new MapPos(0, 0), new MapPos(3, 0)));
        Assert.Equal(4, HexGrid.Distance(new MapPos(0, 0), new MapPos(0, 4)));       // straight down zig-zags: dy
        Assert.Equal(1, HexGrid.Distance(new MapPos(4, 4), new MapPos(4, 5)));       // b.y odd, dx 0
        Assert.Equal(1, HexGrid.Distance(new MapPos(4, 5), new MapPos(5, 6)));       // dir 5 from an odd row
        Assert.Equal(2, HexGrid.Distance(new MapPos(4, 4), new MapPos(5, 5)));       // b.y odd, dx > 0: not shortened
        Assert.Equal(2, HexGrid.Distance(new MapPos(5, 5), new MapPos(4, 4)));       // b.y even, dx < 0: not shortened; symmetric
        Assert.Equal(5, HexGrid.Distance(new MapPos(0, 0), new MapPos(4, 2)));
    }

    [Fact]
    public void TheSpiralVisitsTheCentreThenEachRingFromEastOfItsCornerToTheCorner()
    {
        var c = new MapPos(10, 10);
        var spiral = HexGrid.Spiral(c, 3).ToList();
        Assert.Equal(HexGrid.SpiralCount(3), spiral.Count);
        Assert.Equal(37, spiral.Count);
        Assert.Equal(c, spiral[0]);
        Assert.Equal(spiral.Count, spiral.Distinct().Count());
        for (int r = 1; r <= 3; r++)
        {
            var ring = spiral.Skip(HexGrid.SpiralCount(r - 1)).Take(6 * r).ToList();
            Assert.Equal(HexGrid.Ring(c, r), ring);
            var corner = HexGrid.Step(c, 4, r);
            Assert.Equal(HexGrid.Step(corner, 0), ring[0]);     // east of the direction-4 corner
            Assert.Equal(corner, ring[^1]);                     // ends on it
        }
        // ring 1 is the flood fills' neighbour order: the directions 5, 0, 1, 2, 3, 4 from the centre
        Assert.Equal(new[] { 5, 0, 1, 2, 3, 4 }.Select(d => HexGrid.Step(c, d)), HexGrid.Ring(c, 1));
        // the A* order: 0..5
        Assert.Equal(Enumerable.Range(0, 6).Select(d => HexGrid.Step(c, d)), HexGrid.Neighbours(c));
        Assert.Equal(new[] { c }, HexGrid.Spiral(c, 0));
        Assert.Equal(new[] { c }, HexGrid.Ring(c, 0));
        Assert.Throws<ArgumentOutOfRangeException>(() => HexGrid.Spiral(c, -1).ToList());
    }

    /// <summary>
    /// The walk without allocation (<see cref="HexGrid.SpiralWalk"/>) visits what the original's loops visit (S 00600e90): the
    /// centre, then per ring one step in direction 4 and <c>ring</c> steps in each direction 0..5.
    /// </summary>
    [Fact]
    public void TheSpiralWalkVisitsTheOriginalsLoops()
    {
        foreach (var c in new[] { new MapPos(30, 30), new MapPos(30, 31) })
            for (int radius = 0; radius <= 6; radius++)
            {
                var loops = new List<MapPos> { c };
                var p = c;
                for (int ring = 1; ring <= radius; ring++)
                {
                    p = HexGrid.Step(p, 4);
                    for (int dir = 0; dir < 6; dir++)
                        for (int s = 0; s < ring; s++)
                        {
                            p = HexGrid.Step(p, dir);
                            loops.Add(p);
                        }
                }
                var walked = new List<MapPos>();
                foreach (var cell in HexGrid.SpiralWalk(c, radius)) walked.Add(cell);
                Assert.Equal(loops, walked);
                Assert.Equal(loops, HexGrid.Spiral(c, radius));
            }
        Assert.Throws<ArgumentOutOfRangeException>(() => HexGrid.SpiralWalk(new MapPos(1, 1), -1));
    }

    [Fact]
    public void TheSpiralIsTheSetWithinTheRadius()
    {
        foreach (var c in new[] { new MapPos(30, 30), new MapPos(30, 31) })
        {
            var within = new HashSet<MapPos>();
            for (int y = 20; y <= 40; y++)
                for (int x = 20; x <= 40; x++)
                    if (HexGrid.Distance(c, new MapPos(x, y)) <= 4) within.Add(new MapPos(x, y));
            Assert.True(within.SetEquals(HexGrid.Spiral(c, 4)));
        }
    }

    [Fact]
    public void ACellSamplesItsVertexAndAVertexBelongsToItsCell()
    {
        Assert.Equal(new FinePos(12, 16), HexGrid.SampleVertex(new MapPos(3, 4)));
        Assert.Equal(new FinePos(14, 20), HexGrid.SampleVertex(new MapPos(3, 5)));     // odd row: +2
        for (int y = 0; y < 6; y++)
            for (int x = 0; x < 6; x++)
                Assert.Equal(new MapPos(x, y), HexGrid.CellOfVertex(HexGrid.SampleVertex(new MapPos(x, y))));
        // the truncating formula of SetFromFinePos S 00675160: (13, 20) → cy 5, cx (13 - 2) / 4 = 2
        Assert.Equal(new MapPos(2, 5), HexGrid.CellOfVertex(new FinePos(13, 20)));
    }

    [Fact]
    public void TheDoodadCellIsTheNearestSampleVertexNotTheTruncatingFormula()
    {
        // a vertex one step west of cell (5, 4)'s sample vertex (20, 16): the formula gives cell 4, the nearest is 5
        var v = new FinePos(19, 16);
        Assert.Equal(new MapPos(4, 4), HexGrid.CellOfVertex(v));
        Assert.Equal(new MapPos(5, 4), HexGrid.NearestCell(v, 32, 32));
        // on a sample vertex: that cell
        Assert.Equal(new MapPos(7, 9), HexGrid.NearestCell(HexGrid.SampleVertex(new MapPos(7, 9)), 32, 32));
        // every vertex next to a sample vertex belongs to that cell
        foreach (var c in new[] { new MapPos(6, 6), new MapPos(6, 7) })
            for (int dir = 0; dir < 6; dir++)
                Assert.Equal(c, HexGrid.NearestCell(HexGrid.Step(c.SampleVertex, dir), 32, 32));
        // a tie (two sample vertices at fine distance 2): the first candidate of the 5 × 5 scan, which runs from
        // (cx0 + 2, cy0 + 2) down to (cx0 - 2, cy0 - 2): the larger coordinates win
        var tie = new FinePos(22, 16);   // between (5, 4) at (20, 16) and (6, 4) at (24, 16)
        Assert.Equal(new MapPos(6, 4), HexGrid.NearestCell(tie, 32, 32));
        // outside the map's cells: no candidate, the formula clamped
        Assert.Equal(new MapPos(3, 3), HexGrid.NearestCell(new FinePos(400, 400), 4, 4));
    }

    /// <summary>
    /// <c>GetHexDirectionTo</c> without trigonometry against the original's formula (<c>atan2</c> in doubles, truncated,
    /// binned; the kernels' test grid computes it literally) for every pair of points in a window, on both row parities.
    /// </summary>
    [Fact]
    public void TheDirectionToAPointIsTheOriginalsFormula()
    {
        var reference = new Kernels.TestHexGrid(64, 64);
        int checkedPairs = 0;
        foreach (var from in new[] { new FinePos(40, 40), new FinePos(41, 41), new FinePos(40, 41), new FinePos(7, 2) })
            for (int y = from.Y - 25; y <= from.Y + 25; y++)
                for (int x = from.X - 25; x <= from.X + 25; x++)
                {
                    var to = new FinePos(x, y);
                    Assert.Equal(reference.DirectionTo(new(from.X, from.Y), new(to.X, to.Y)), HexGrid.DirectionTo(from, to));
                    checkedPairs++;
                }
        Assert.Equal(4 * 51 * 51, checkedPairs);
        // equal points: 0; one row: 0 to the right, 3 to the left; straight up and down a column zig-zag
        Assert.Equal(0, HexGrid.DirectionTo(new FinePos(5, 5), new FinePos(5, 5)));
        Assert.Equal(3, HexGrid.DirectionTo(new FinePos(5, 5), new FinePos(1, 5)));
        // each neighbour lies in its own direction
        foreach (var c in new[] { new MapPos(10, 10), new MapPos(10, 11) })
            for (int dir = 0; dir < 6; dir++)
                Assert.Equal(dir, HexGrid.DirectionTo(c, HexGrid.Step(c, dir)));
    }

    [Fact]
    public void TheRowsWithinARadiusAreTheSpiralsCells()
    {
        foreach (var c in new[] { new MapPos(20, 20), new MapPos(20, 21), new MapPos(0, 0), new MapPos(-3, 1) })
            for (int radius = 0; radius <= 7; radius++)
            {
                var rows = new List<MapPos>();
                for (int y = c.Y - radius - 2; y <= c.Y + radius + 2; y++)
                {
                    var (x0, x1) = HexGrid.RowWithin(c, radius, y);
                    for (int x = x0; x <= x1; x++) rows.Add(new MapPos(x, y));
                }
                Assert.Equal(HexGrid.Spiral(c, radius).OrderBy(p => p.Y).ThenBy(p => p.X), rows);
            }
    }

    [Fact]
    public void RectanglesGrowAndClamp()
    {
        var r = GridRect.Empty;
        Assert.True(r.IsEmpty);
        r = r.Include(3, 4).Include(new MapPos(1, 7));
        Assert.Equal(new GridRect(1, 4, 3, 7), r);
        Assert.Equal(new GridRect(0, 2, 5, 9), r.Inflate(2).Clamp(6, 10));
        Assert.True(new GridRect(8, 8, 9, 9).Clamp(4, 4).IsEmpty);
        Assert.True(GridRect.Empty.Inflate(3).IsEmpty);
        Assert.Equal(r, r.Union(GridRect.Empty));
    }

    /// <summary>
    /// A building's footprint (<c>FootprintIter::Next</c> S 0055ac80) is the anchor, and for a size without the bits 0x1b three
    /// more cells, each one step from the cell before in the directions 3, 5 and 0: the struct walk the placement code uses
    /// behind <see cref="Core.Game.Map.Footprint.Cells"/> keeps that order.
    /// </summary>
    [Theory]
    [InlineData(10, 10)]
    [InlineData(11, 10)]
    [InlineData(10, 11)]
    public void TheFootprintIsTheAnchorAndThreeStepsForLargeSites(int x, int y)
    {
        var anchor = new MapPos(x, y);
        var a = HexGrid.Step(anchor, 3);
        var b = HexGrid.Step(a, 5);
        var c = HexGrid.Step(b, 0);
        Assert.Equal(new[] { anchor, a, b, c }, Core.Game.Map.PlacementClassSet.Base.Footprint(anchor, 4));
        Assert.Equal(new[] { anchor, a, b, c }, Core.Game.Map.PlacementClassSet.Base.Footprint(anchor, 0x44));
        foreach (int small in new[] { 1, 2, 8, 0x10 })
            Assert.Equal(new[] { anchor }, Core.Game.Map.PlacementClassSet.Base.Footprint(anchor, small));
    }

    /// <summary>
    /// The line of cells (<see cref="HexGrid.Line(MapPos, MapPos)"/>): from end to end, as many cells as the distance plus one,
    /// each the next one's neighbour, every cell of it in the order of its distance from the start; along one of the six
    /// directions it is the steps in that direction, and between two directions it uses those two alone, as evenly as the grid allows.
    /// </summary>
    [Fact]
    public void ALineOfCellsRunsStepByStepAndStaysStraight()
    {
        var rng = new Random(7);
        for (int n = 0; n < 2000; n++)
        {
            var a = new MapPos(rng.Next(0, 60), rng.Next(0, 60));
            var b = new MapPos(rng.Next(0, 60), rng.Next(0, 60));
            var line = HexGrid.Line(a, b);
            Assert.Equal(HexGrid.Distance(a, b) + 1, line.Count);
            Assert.Equal(a, line[0]);
            Assert.Equal(b, line[^1]);
            for (int i = 1; i < line.Count; i++)
            {
                Assert.Equal(1, HexGrid.Distance(line[i - 1], line[i]));
                Assert.Equal(i, HexGrid.Distance(a, line[i]));
            }
            // at most two directions, and they are neighbours of each other
            var dirs = Enumerable.Range(1, line.Count - 1)
                .Select(i => Enumerable.Range(0, 6).First(d => HexGrid.Step(line[i - 1], d) == line[i])).Distinct().ToList();
            Assert.True(dirs.Count <= 2, $"{a} → {b}: directions {string.Join(",", dirs)}");
            if (dirs.Count == 2) Assert.True((dirs[0] - dirs[1] + 6) % 6 is 1 or 5, $"{a} → {b}: directions {dirs[0]}, {dirs[1]}");
        }
        foreach (int dir in Enumerable.Range(0, 6))
        {
            var from = new MapPos(20, 21);
            Assert.Equal(Enumerable.Range(0, 9).Select(k => HexGrid.Step(from, dir, k)), HexGrid.Line(from, HexGrid.Step(from, dir, 8)));
        }
        // between two directions the steps alternate as evenly as they can: 2 of one per 1 of the other here, never 3 in a row
        var zig = HexGrid.Line(new MapPos(10, 10), HexGrid.Step(HexGrid.Step(new MapPos(10, 10), 0, 8), 1, 4));
        var steps = string.Concat(Enumerable.Range(1, zig.Count - 1).Select(i => Enumerable.Range(0, 6).First(d => HexGrid.Step(zig[i - 1], d) == zig[i])));
        Assert.Equal(8, steps.Count(c => c == '0'));
        Assert.Equal(4, steps.Count(c => c == '1'));
        Assert.DoesNotContain("000", steps);
        Assert.DoesNotContain("11", steps);
    }
}
