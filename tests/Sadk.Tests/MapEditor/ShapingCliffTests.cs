using System.Xml.Linq;
using Core.Game.Editing;
using Core.Game.Map;
using Core.MapEditor;
using Core.MapEditor.Resize;
using Core.MapEditor.Shaping;
using Sadk.Engine.Simulation;
using Sadk.Tests.Simulation;
using Xunit;

namespace Sadk.Tests.MapEditor;

/// <summary>
/// Cliff mode's drawn cliffs and the tools' reach (<see cref="CliffMarks"/>, <see cref="CliffReach"/>; docs/remake/map-editor.md
/// §4.3): lines on the edges between cells that change nothing in the world and that the tools do not reach across; kept in the
/// editor's file and moved with the map by Resize map (§3.5).
/// </summary>
public sealed class ShapingCliffTests
{
    static World Open(string name) => EditorWorlds.Build(MatchKit.Catalog(), MatchKit.Registry, MatchKit.Map(name));

    /// <summary>
    /// An edge is one edge seen from either side: marking a cell's west edge marks its western neighbour's east edge.
    /// </summary>
    [Fact]
    public void AnEdgeIsTheSameFromBothSides()
    {
        var marks = new CliffMarks(20, 20);
        var c = new MapPos(5, 5);
        for (int dir = 0; dir < 6; dir++)
        {
            Assert.True(marks.Set(c, dir, true));
            Assert.True(marks.IsMarked(HexGrid.Step(c, dir), (dir + 3) % 6), $"direction {dir}");
            Assert.True(marks.IsMarked(HexGrid.Step(c, dir), c));
            Assert.True(marks.Set(HexGrid.Step(c, dir), (dir + 3) % 6, false));
            Assert.Equal(0, marks.Count);
        }
        Assert.False(marks.Set(new MapPos(0, 0), 3, true));   // the map's border
    }

    /// <summary>
    /// A ring of marks around a cell stops the tools: a disc centred inside reaches only the cell's vertices, one centred
    /// outside never reaches them; without marks, or with Cliffs stop the tools off, the reach is the whole disc in the hex
    /// walk's order. Drawing the ring changes nothing in the world. Undone, the marks are gone.
    /// </summary>
    [Fact]
    public void MarksAroundACellStopTheTools()
    {
        if (!MatchKit.Available) return;
        var world = Open("MP_2P_steinfjord");
        var map = world.System<MapSystem>();
        var before = LogicTests.Export(world);
        var marks = new CliffMarks(map.Width, map.Height);
        var reach = new CliffReach(marks, map);
        var cell = new MapPos(map.Width / 2, map.Height / 2);
        var centre = cell.SampleVertex;
        Assert.Equal(HexGrid.Spiral(centre, 8), reach.Vertices(centre, 8));

        var change = new CliffChange(marks);
        for (int dir = 0; dir < 6; dir++) marks.Set(cell, dir, true, change);
        Assert.Equal(before, LogicTests.Export(world));
        var inside = reach.Vertices(centre, 8).ToList();
        Assert.NotEmpty(inside);
        Assert.All(inside, v => Assert.Equal(cell, reach.CellOf(v)));
        Assert.Equal(inside, HexGrid.Spiral(centre, 8).Where(inside.Contains));
        var outside = reach.Vertices(HexGrid.Step(cell, 0, 2).SampleVertex, 8).ToList();
        Assert.DoesNotContain(outside, v => reach.CellOf(v) == cell);
        Assert.Equal(new[] { cell }, reach.Cells(cell, 3));

        marks.CliffsStop = false;
        Assert.Equal(HexGrid.Spiral(centre, 8), reach.Vertices(centre, 8));
        marks.CliffsStop = true;

        change.Undo(world);
        Assert.Equal(0, marks.Count);
        Assert.Equal(HexGrid.Spiral(centre, 8), reach.Vertices(centre, 8));
        change.Redo(world);
        Assert.Equal(6, marks.Count);
    }

    /// <summary>
    /// A brush that reads its neighbours joins only the ones on its side of a drawn cliff (smoothing beside a cliff keeps its step;
    /// the maintainer's tester, 2026-12-13): every neighbouring pair of vertices across the ring around a cell is not joined, every
    /// pair inside it is, and the whole disc joins everything.
    /// </summary>
    [Fact]
    public void NeighboursAcrossACliffAreNotJoined()
    {
        if (!MatchKit.Available) return;
        var world = Open("MP_2P_steinfjord");
        var map = world.System<MapSystem>();
        var marks = new CliffMarks(map.Width, map.Height);
        var reach = new CliffReach(marks, map);
        var cell = new MapPos(map.Width / 2, map.Height / 2);
        for (int dir = 0; dir < 6; dir++) marks.Set(cell, dir, true);
        int across = 0, inside = 0;
        foreach (var v in HexGrid.Spiral(cell.SampleVertex, 8))
            for (int dir = 0; dir < 6; dir++)
            {
                var w = HexGrid.Step(v, dir);
                if (!map.InVertexGrid(v) || !map.InVertexGrid(w)) continue;
                bool vIn = reach.CellOf(v) == cell, wIn = reach.CellOf(w) == cell;
                if (vIn != wIn)
                {
                    Assert.False(reach.Joins(v, w));
                    across++;
                }
                else if (vIn)
                {
                    Assert.True(reach.Joins(v, w));
                    inside++;
                }
                Assert.True(((IEditorReach)WholeDisc.Instance).Joins(v, w));
            }
        Assert.True(across > 0 && inside > 0);
        marks.CliffsStop = false;
        Assert.True(reach.Joins(cell.SampleVertex, HexGrid.Step(cell.SampleVertex, 0, 8)));
    }

    /// <summary>
    /// With the coast as a cliff, a disc on land does not reach the water.
    /// </summary>
    [Fact]
    public void TheCoastStopsTheToolsWhenItCountsAsACliff()
    {
        if (!MatchKit.Available) return;
        var world = Open("MP_2P_steinfjord");
        var map = world.System<MapSystem>();
        var shore = Enumerable.Range(0, map.Width * map.Height).Select(i => new MapPos(i % map.Width, i / map.Width))
            .First(c => map.HasBits(c, GridBits.Shore) && c.X > 10 && c.Y > 10 && c.X < map.Width - 10 && c.Y < map.Height - 10);
        var marks = new CliffMarks(map.Width, map.Height);
        var reach = new CliffReach(marks, map);
        Assert.Contains(reach.Cells(shore, 3), c => map.HasBits(c, GridBits.Water));
        marks.CoastIsCliff = true;
        Assert.DoesNotContain(reach.Cells(shore, 3), c => map.HasBits(c, GridBits.Water));
        Assert.DoesNotContain(reach.Vertices(shore.SampleVertex, 12), v => map.HasBits(reach.CellOf(v), GridBits.Water));
    }

    /// <summary>
    /// The marks go into the editor's file beside the map and come back the same.
    /// </summary>
    [Fact]
    public void TheMarksGoIntoTheSidecarAndBack()
    {
        var marks = new CliffMarks(30, 30) { CoastIsCliff = true };
        marks.Set(new MapPos(3, 4), 0, true);
        marks.Set(new MapPos(3, 4), 4, true);
        marks.Set(new MapPos(10, 11), 2, true);
        var xml = XElement.Parse(marks.ToXml()!.ToString());
        var back = new CliffMarks(30, 30);
        back.FromXml(xml);
        Assert.True(back.CoastIsCliff);
        Assert.Equal(marks.Marked(), back.Marked());
        Assert.Null(new CliffMarks(5, 5).ToXml());
    }

    /// <summary>
    /// Placed freely, by an even and by an odd number of rows, every drawn edge moves whole with its cells (the same direction
    /// on the moved cell) and none is added; the edges that fall off the map go.
    /// </summary>
    [Theory]
    [InlineData(4, 4)]
    [InlineData(3, 5)]
    [InlineData(-2, -3)]
    public void PlacedFreelyTheCliffsMoveWhole(int dx, int dy)
    {
        var old = new CliffMarks(40, 30);
        foreach (var (c, d) in new[] { (new MapPos(10, 10), 0), (new MapPos(10, 10), 1), (new MapPos(11, 13), 2), (new MapPos(1, 1), 4), (new MapPos(20, 21), 5) })
            old.Set(c, d, true);
        var plan = new ResizePlan(40, 30, 44, 38) { OffsetX = dx, OffsetY = dy };
        var moved = new CliffMarks(plan.Width, plan.Height);
        MapResize.MoveCliffs(old, plan, moved);
        int kept = 0;
        foreach (var (c, d) in old.Marked())
        {
            var a = plan.CellToNew(c);
            var b = plan.CellToNew(HexGrid.Step(c, d));
            if (!plan.InNew(a) || !plan.InNew(b)) continue;
            kept++;
            Assert.True(moved.IsMarked(a, b), $"{c} dir {d} at {a}");
        }
        Assert.Equal(kept, moved.Count);
    }

    /// <summary>
    /// Stretched to twice the size, a ring drawn around a patch of cells stays closed: a walk from the patch's middle that
    /// does not cross a drawn edge stays inside, and the ring is about twice as long.
    /// </summary>
    [Fact]
    public void StretchedARingStaysClosed()
    {
        var old = new CliffMarks(30, 30);
        var middle = new MapPos(15, 15);
        var patch = Enumerable.Range(0, 900).Select(i => new MapPos(i % 30, i / 30)).Where(c => HexGrid.Distance(c, middle) <= 2).ToHashSet();
        foreach (var c in patch)
            for (int d = 0; d < 6; d++)
                if (!patch.Contains(HexGrid.Step(c, d))) old.Set(c, d, true);
        var plan = new ResizePlan(30, 30, 60, 60) { Stretch = true };
        var moved = new CliffMarks(plan.Width, plan.Height);
        MapResize.MoveCliffs(old, plan, moved);
        Assert.InRange(moved.Count, old.Count * 3 / 2, old.Count * 3);

        var start = plan.CellToNew(middle);
        var reached = new HashSet<MapPos> { start };
        var queue = new Queue<MapPos>([start]);
        while (queue.Count > 0)
        {
            var c = queue.Dequeue();
            for (int d = 0; d < 6; d++)
            {
                var n = HexGrid.Step(c, d);
                if (!plan.InNew(n) || reached.Contains(n) || moved.Stops(c, n, _ => false)) continue;
                reached.Add(n);
                queue.Enqueue(n);
            }
        }
        Assert.All(reached, c => Assert.True(HexGrid.Distance(c, start) <= 7, $"{c} lies outside the ring"));
        Assert.True(reached.Count > patch.Count);
    }

    /// <summary>
    /// A resize carries the session's drawn cliffs onto the new session.
    /// </summary>
    [Fact]
    public void AResizeCarriesTheCliffs()
    {
        if (!MatchKit.Available) return;
        var s = EditorSession.Open(MatchKit.Catalog(), MatchKit.Registry, MatchKit.Map("MP_2P_steinfjord"));
        var cell = new MapPos(40, 40);
        for (int d = 0; d < 6; d++) s.Cliffs.Set(cell, d, true);
        s.Cliffs.CoastIsCliff = true;
        var plan = new ResizePlan(s.Edit.Map.Width, s.Edit.Map.Height, s.Edit.Map.Width + 6, s.Edit.Map.Height + 6) { OffsetX = 3, OffsetY = 3 };
        var r = MapResize.Run(s, plan, MatchKit.Catalog(), MatchKit.Registry).Session;
        Assert.Equal(6, r.Cliffs.Count);
        Assert.True(r.Cliffs.CoastIsCliff);
        var moved = plan.CellToNew(cell);
        for (int d = 0; d < 6; d++) Assert.True(r.Cliffs.IsMarked(moved, d));
        Assert.Equal(6, s.Cliffs.Count);
    }
}
