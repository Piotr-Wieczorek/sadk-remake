using System.Xml.Linq;
using Core.Game.Editing;
using Core.Game.Map;
using Core.MapEditor.Shaping;
using Sadk.Engine.Simulation;
using Sadk.Tests.Simulation;
using Xunit;

namespace Sadk.Tests.MapEditor;

/// <summary>
/// Cliff mode's marks and the tools' reach (<see cref="CliffMarks"/>, <see cref="CliffReach"/>; docs/remake/map-editor.md §4.3).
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
            Assert.True(marks.Set(HexGrid.Step(c, dir), (dir + 3) % 6, false));
            Assert.Equal(0, marks.Count);
        }
        Assert.False(marks.Set(new MapPos(0, 0), 3, true));   // the map's border
    }

    /// <summary>
    /// A ring of marks around a cell stops the tools: a disc centred inside reaches only the cell's vertices, one centred
    /// outside never reaches them; without marks the reach is the whole disc in the hex walk's order. Undone, the marks are gone.
    /// </summary>
    [Fact]
    public void MarksAroundACellStopTheTools()
    {
        if (!MatchKit.Available) return;
        var world = Open("MP_2P_steinfjord");
        var map = world.System<MapSystem>();
        var marks = new CliffMarks(map.Width, map.Height);
        var reach = new CliffReach(marks, map);
        var cell = new MapPos(map.Width / 2, map.Height / 2);
        var centre = cell.SampleVertex;
        Assert.Equal(HexGrid.Spiral(centre, 8), reach.Vertices(centre, 8));

        var change = new CliffChange(marks);
        for (int dir = 0; dir < 6; dir++) marks.Set(cell, dir, true, change);
        var inside = reach.Vertices(centre, 8).ToList();
        Assert.NotEmpty(inside);
        Assert.All(inside, v => Assert.Equal(cell, reach.CellOf(v)));
        Assert.Equal(inside, HexGrid.Spiral(centre, 8).Where(inside.Contains));
        var outside = reach.Vertices(HexGrid.Step(cell, 0, 2).SampleVertex, 8).ToList();
        Assert.DoesNotContain(outside, v => reach.CellOf(v) == cell);
        Assert.Equal(new[] { cell }, reach.Cells(cell, 3));

        change.Undo(world);
        Assert.Equal(0, marks.Count);
        Assert.Equal(HexGrid.Spiral(centre, 8), reach.Vertices(centre, 8));
        change.Redo(world);
        Assert.Equal(6, marks.Count);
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
        Assert.Equal(CliffMarks.SidecarId, (string?)xml.Attribute("id"));
        var back = new CliffMarks(30, 30);
        back.FromXml(xml);
        Assert.True(back.CoastIsCliff);
        Assert.Equal(marks.Marked(), back.Marked());
        Assert.Null(new CliffMarks(5, 5).ToXml());
    }
}
