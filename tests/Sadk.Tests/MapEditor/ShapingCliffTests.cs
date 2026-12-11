using Core.Game.Editing;
using Core.Game.Map;
using Core.MapEditor.Shaping;
using Sadk.Engine.Simulation;
using Sadk.Tests.Simulation;
using Xunit;

namespace Sadk.Tests.MapEditor;

/// <summary>
/// Cliff mode (docs/remake/map-editor.md §4.3): the ground shaped so the game's own cliff pass sees a cliff or no longer sees
/// one (<see cref="CliffShaper"/>), the game's cliffs as the editor names them (<see cref="CliffEdges"/>) and the tools' reach
/// at them (<see cref="CliffReach"/>).
/// </summary>
public sealed class ShapingCliffTests
{
    static World Open(string name) => EditorWorlds.Build(MatchKit.Catalog(), MatchKit.Registry, MatchKit.Map(name));

    // a line between two rows of cells, the row above the high side: six cells along, both edges each cell has upwards, in
    // the middle of a level plateau at 5000 made for it (its own edit, kept), so the test does not depend on the map's ground
    static (List<CliffEdge> Line, MapPos Start) LevelLine(MapEditing edit)
    {
        var map = edit.Map;
        var start = new MapPos(map.Width / 2 - 3, map.Height / 2);
        var plateau = HexGrid.Spiral(start, 7).Concat(HexGrid.Spiral(HexGrid.Step(start, 0, 5), 7)).ToHashSet();
        edit.Begin("level");
        for (int y = 0; y < map.VertexHeight; y++)
            for (int x = 0; x < map.VertexWidth; x++)
            {
                var v = new FinePos(x, y);
                if (plateau.Contains(HexGrid.NearestCell(v, map.Width, map.Height))) edit.SetHeight(v, 5000);
            }
        edit.End();
        var line = new List<CliffEdge>();
        for (int i = 0; i < 6; i++)
        {
            var low = HexGrid.Step(start, 0, i);
            line.Add(new CliffEdge(HexGrid.Step(low, 1), low));
            line.Add(new CliffEdge(HexGrid.Step(low, 2), low));
        }
        return (line, start);
    }

    /// <summary>
    /// An edge is one edge seen from either side: a cell's edge in a direction and its neighbour's in the opposite direction
    /// have the same name; an edge on the map's border has none.
    /// </summary>
    [Fact]
    public void AnEdgeIsTheSameFromBothSides()
    {
        if (!MatchKit.Available) return;
        var map = Open("MP_2P_steinfjord").System<MapSystem>();
        var cliffs = new CliffEdges(map);
        var c = new MapPos(5, 5);
        for (int dir = 0; dir < 6; dir++)
            Assert.Equal(cliffs.Edge(c, dir), cliffs.Edge(HexGrid.Step(c, dir), (dir + 3) % 6));
        Assert.Null(cliffs.Edge(new MapPos(0, 0), 3));
    }

    /// <summary>
    /// A line raised on level land is a cliff the game sees: every edge of it is a step of the asked height between two land
    /// cells, the cliff pass marks a cell of each, and the ground behind follows without a second cliff. Undone, the map part is
    /// as before to the byte.
    /// </summary>
    [Fact]
    public void ARaisedLineIsACliffTheGameSees()
    {
        if (!MatchKit.Available) return;
        var world = Open("MP_2P_steinfjord");
        var map = world.System<MapSystem>();
        var edit = new MapEditing(world);
        var (line, start) = LevelLine(edit);
        var heights = map.Heights.ToArray();
        var bits = map.GridStates.ToArray();

        edit.Begin("cliff");
        Assert.True(CliffShaper.Raise(edit, line, 3000, 2) > 0);
        var record = edit.End();
        foreach (var e in line)
        {
            Assert.True(map.SampleHeight(e.High) - map.SampleHeight(e.Low) >= 3000, $"{e.High} over {e.Low}");
            Assert.True(GridBitPasses.IsCliffEdge(map, e.High, e.Low));
            Assert.True(map.HasBits(e.High, GridBits.Cliff) || map.HasBits(e.Low, GridBits.Cliff), $"{e.High} / {e.Low} unmarked");
        }
        // behind the line on both sides, two and three rows away, no cliff
        for (int i = 0; i < 6; i++)
        {
            var low = HexGrid.Step(start, 0, i);
            foreach (var (a, b) in new[] { (HexGrid.Step(low, 4), HexGrid.Step(HexGrid.Step(low, 4), 4)),
                         (HexGrid.Step(HexGrid.Step(low, 1), 1), HexGrid.Step(HexGrid.Step(HexGrid.Step(low, 1), 1), 1)) })
                Assert.False(GridBitPasses.IsCliffEdge(map, a, b), $"a second cliff between {a} and {b}");
        }

        edit.Undo(record);
        Assert.Equal(heights, map.Heights.ToArray());
        Assert.Equal(bits, map.GridStates.ToArray());
    }

    /// <summary>
    /// Removing a cliff leaves a slope: the raised line flattened to 1200 is no cliff and no steeper than 1200 anywhere along
    /// it; a cliff of the shipped map flattened is no cliff either. Undone, the map part is as before.
    /// </summary>
    [Fact]
    public void ARemovedCliffIsASlope()
    {
        if (!MatchKit.Available) return;
        var world = Open("MP_2P_steinfjord");
        var map = world.System<MapSystem>();
        var edit = new MapEditing(world);
        var (line, start) = LevelLine(edit);
        var heights = map.Heights.ToArray();

        edit.Begin("cliff");
        CliffShaper.Raise(edit, line, 3000, 2);
        var raised = edit.End();
        edit.Begin("flatten");
        CliffShaper.Flatten(edit, line, 1200, 2);
        var flattened = edit.End();
        foreach (var e in line)
        {
            Assert.False(GridBitPasses.IsCliffEdge(map, e.High, e.Low));
            Assert.True(map.SampleHeight(e.High) - map.SampleHeight(e.Low) <= 1201, $"{e.High} over {e.Low}");
        }
        edit.Undo(flattened);
        edit.Undo(raised);
        Assert.Equal(heights, map.Heights.ToArray());

        var cliffs = new CliffEdges(map);
        var natural = cliffs.All().First(e => HexGrid.Distance(e.Cell, start) > 16);
        var edge = CliffShaper.ByHeight(map, natural.Cell, HexGrid.Step(natural.Cell, natural.Dir));
        edit.Begin("flatten a cliff of the map");
        Assert.True(CliffShaper.Flatten(edit, [edge], 1200, 2) > 0);
        var record = edit.End();
        Assert.False(cliffs.IsCliff(edge.High, edge.Low));
        edit.Undo(record);
        Assert.True(cliffs.IsCliff(edge.High, edge.Low));
        Assert.Equal(heights, map.Heights.ToArray());
    }

    /// <summary>
    /// A cliff stops the tools while cliffs stop them: a disc on the high side does not reach the low side's cells, and with the
    /// switch off it is the whole disc in the hex walk's order.
    /// </summary>
    [Fact]
    public void CliffsStopTheTools()
    {
        if (!MatchKit.Available) return;
        var world = Open("MP_2P_steinfjord");
        var map = world.System<MapSystem>();
        var edit = new MapEditing(world);
        var (line, start) = LevelLine(edit);
        edit.Begin("cliff");
        CliffShaper.Raise(edit, line, 3000, 2);
        edit.End();

        var cliffs = new CliffEdges(map) { CliffsStop = false };
        var reach = new CliffReach(cliffs, map);
        var centre = HexGrid.Step(HexGrid.Step(start, 0, 2), 1).SampleVertex;
        Assert.Equal(HexGrid.Spiral(centre, 10), reach.Vertices(centre, 10));
        cliffs.CliffsStop = true;
        var low = Enumerable.Range(0, 6).Select(i => HexGrid.Step(start, 0, i)).ToHashSet();
        var reached = reach.Vertices(centre, 10).ToList();
        Assert.NotEmpty(reached);
        Assert.DoesNotContain(reached, v => low.Contains(reach.CellOf(v)));
        Assert.Contains(HexGrid.Spiral(centre, 10), v => low.Contains(reach.CellOf(v)));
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
        var cliffs = new CliffEdges(map) { CliffsStop = false };
        var reach = new CliffReach(cliffs, map);
        Assert.Contains(reach.Cells(shore, 3), c => map.HasBits(c, GridBits.Water));
        cliffs.CoastIsCliff = true;
        Assert.DoesNotContain(reach.Cells(shore, 3), c => map.HasBits(c, GridBits.Water));
        Assert.DoesNotContain(reach.Vertices(shore.SampleVertex, 12), v => map.HasBits(reach.CellOf(v), GridBits.Water));
    }
}
