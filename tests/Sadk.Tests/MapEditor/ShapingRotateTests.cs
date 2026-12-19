using Core.Game.Editing;
using Core.Game.Map;
using Core.MapEditor.Shaping;
using Sadk.Engine.Simulation;
using Sadk.Formats.Map;
using Sadk.Tests.Simulation;
using Xunit;

namespace Sadk.Tests.MapEditor;

/// <summary>
/// Rotate's turn (<see cref="MapTurn"/>; docs/remake/map-editor.md §4.3, Rotate): exact on the lattice, its triangles tiling the
/// hexagon around the centre, and the copies put down through the set-up mode with their undo.
/// </summary>
[Collection(EditKindsCollection.Name)]
public sealed class ShapingRotateTests : IDisposable
{
    // caves are copied, added and removed here: their undo needs the spawn points' kind, which the editor registers when it loads
    readonly IDisposable spawnKind = EditObjectKinds.Register(Sadk.Engine.Mods.RegistrySet.Current.For("test"), new SpawnPointEditKind());

    public void Dispose() => spawnKind.Dispose();
    /// <summary>
    /// A sixth of a turn moves a vertex's place in the plane by 60° (towards the rows) and lands on a vertex; six of them bring it
    /// back; a cell's centre turned about a cell's centre is a cell's centre, from either kind of row.
    /// </summary>
    [Fact]
    public void ATurnIsExactOnTheLattice()
    {
        double cos = Math.Cos(Math.PI / 3), sin = Math.Sin(Math.PI / 3);
        for (int y = -12; y <= 12; y++)
            for (int x = -12; x <= 12; x++)
            {
                var (px, py) = MapTurn.Plane(x, y);
                var (tx, ty) = MapTurn.Rotated(x, y, 1);
                var (qx, qy) = MapTurn.Plane(tx, ty);
                Assert.Equal(px * cos - py * sin, qx, 9);
                Assert.Equal(px * sin + py * cos, qy, 9);
                Assert.Equal((x, y), MapTurn.Rotated(x, y, 6));
                Assert.Equal((x, y), MapTurn.Rotated(tx, ty, -1));
            }
        foreach (var centreCell in new[] { new MapPos(20, 20), new MapPos(20, 21) })
        {
            var centre = centreCell.SampleVertex;
            for (int cy = 14; cy <= 27; cy++)
                for (int cx = 14; cx <= 27; cx++)
                {
                    var s = new MapPos(cx, cy).SampleVertex;
                    for (int k = 1; k < 6; k++)
                    {
                        var (tx, ty) = MapTurn.Rotated(s.X - centre.X, s.Y - centre.Y, k);
                        var t = new FinePos(centre.X + tx, centre.Y + ty);
                        Assert.Equal(t, HexGrid.CellOfVertex(t).SampleVertex);
                    }
                }
        }
    }

    /// <summary>
    /// The source and its turns cover every vertex around the centre within the triangles' height exactly once, whatever way the
    /// triangle points, for six sectors and for three; the centre lies in none.
    /// </summary>
    [Theory]
    [InlineData(6, 0.0)]
    [InlineData(6, 30.0)]
    [InlineData(6, 17.3)]
    [InlineData(3, 0.0)]
    [InlineData(3, 90.0)]
    [InlineData(3, 41.0)]
    public void TheTrianglesTileTheHexagon(int sectors, double degrees)
    {
        var turn = new MapTurn { Sectors = sectors, Angle = degrees * Math.PI / 180, Size = 20 };
        for (int y = -24; y <= 24; y++)
            for (int x = -24; x <= 24; x++)
            {
                var (px, py) = MapTurn.Plane(x, y);
                double r = Math.Sqrt(px * px + py * py);
                int hits = Enumerable.Range(0, sectors).Count(k =>
                {
                    var (bx, by) = MapTurn.Rotated(x, y, -k * turn.Step);
                    return turn.InSource(bx, by);
                });
                if (x == 0 && y == 0) Assert.Equal(0, hits);
                else if (r <= turn.Size - 0.01) Assert.Equal(1, hits);
                else Assert.True(hits <= 1);
            }
    }

    /// <summary>
    /// The turn copies the source's heights and patterns onto the targets switched on and leaves the others; it is one edit, and
    /// undone it gives the map part back byte for byte.
    /// </summary>
    [Fact]
    public void ATurnIsCopiedAndUndone()
    {
        if (!MatchKit.Available) return;
        var world = EditorWorlds.Build(MatchKit.Catalog(), MatchKit.Registry, MatchKit.Map("MP_2P_steinfjord"));
        var map = world.System<MapSystem>();
        var edit = new MapEditing(world);
        var before = Export(world);
        var centre = new MapPos(map.Width / 2, map.Height / 2).SampleVertex;
        var turn = new MapTurn { Centre = centre, Angle = 0.4, Size = 60 };
        turn.Targets[3] = false;
        var source = turn.SourceVertices(map);
        var heights = source.ToDictionary(v => v, map.HeightAt);
        var patterns = source.Select(HexGrid.CellOfVertex).Where(c => source.Contains(c.SampleVertex)).Distinct()
            .ToDictionary(c => c, map.PatternAt);
        var off = source.Select(v =>
        {
            var (tx, ty) = MapTurn.Rotated(v.X - centre.X, v.Y - centre.Y, 3);
            return new FinePos(centre.X + tx, centre.Y + ty);
        }).Where(map.InVertexGrid).ToDictionary(v => v, map.HeightAt);

        edit.Begin("rotate");
        int done = turn.Apply(edit, new PasteOptions { Deposits = false, Animals = false, Doodads = false, BlockingDoodads = false });
        var record = edit.End();
        Assert.True(done > 0);
        foreach (int k in new[] { 1, 2, 4, 5 })
        {
            foreach (var (v, h) in heights)
            {
                var (tx, ty) = MapTurn.Rotated(v.X - centre.X, v.Y - centre.Y, k);
                var t = new FinePos(centre.X + tx, centre.Y + ty);
                if (map.InVertexGrid(t)) Assert.Equal(h, map.HeightAt(t));
            }
            foreach (var (c, p) in patterns)
            {
                var s = c.SampleVertex;
                var (tx, ty) = MapTurn.Rotated(s.X - centre.X, s.Y - centre.Y, k);
                var t = HexGrid.CellOfVertex(new FinePos(centre.X + tx, centre.Y + ty));
                if (map.InMap(t)) Assert.Equal(p, map.PatternAt(t));
            }
        }
        foreach (var (v, h) in off) Assert.Equal(h, map.HeightAt(v));
        foreach (var (v, h) in heights) Assert.Equal(h, map.HeightAt(v));

        var after = Export(world);
        edit.Undo(record);
        Assert.Equal(before, Export(world));
        edit.Redo(record);
        Assert.Equal(after, Export(world));
        edit.Undo(record);
        Assert.Equal(before, Export(world));
    }

    /// <summary>
    /// Replace what is there with Rotate: a target loses only what lies in its own triangle, never the rim of the source, of the
    /// copy put down before it or of the ground outside the hexagon (the cells whose sample vertex lies in no target keep their
    /// resource, the ones in a target hold the source's or none).
    /// </summary>
    [Fact]
    public void ReplacingKeepsTheRimOfTheTriangles()
    {
        if (!MatchKit.Available) return;
        var world = EditorWorlds.Build(MatchKit.Catalog(), MatchKit.Registry, MatchKit.Map("MP_2P_steinfjord"));
        var map = world.System<MapSystem>();
        var edit = new MapEditing(world);
        var centre = new MapPos(map.Width / 2, map.Height / 2).SampleVertex;
        var turn = new MapTurn { Centre = centre, Angle = 0.4, Size = 60 };
        var cells = Enumerable.Range(0, map.Width * map.Height).Select(i => new MapPos(i % map.Width, i / map.Width)).ToList();
        var before = cells.ToDictionary(c => c, map.ResourceAt);
        edit.Begin("rotate");
        turn.Apply(edit, new PasteOptions { Replace = true });
        edit.End();
        int copied = 0;
        foreach (var c in cells)
        {
            int x = c.SampleVertex.X - centre.X, y = c.SampleVertex.Y - centre.Y, k = turn.SectorOf(x, y);
            if (k <= 0)
            {
                Assert.Equal(before[c], map.ResourceAt(c));
                continue;
            }
            var (sx, sy) = MapTurn.Rotated(x, y, -k);
            var s = HexGrid.CellOfVertex(new FinePos(centre.X + sx, centre.Y + sy));
            if (!map.InMap(s) || map.ResourceAt(c).Type == -1) continue;
            Assert.Equal(before[s], map.ResourceAt(c));
            copied++;
        }
        Assert.True(copied > 0);
    }

    /// <summary>
    /// A centre near the map's left edge with the source pointing into the map: the copies that reach over the edge are cut there
    /// (what lands inside is the source's, nothing outside is touched), and the turn undoes byte for byte.
    /// </summary>
    [Fact]
    public void ACopyOverTheEdgeIsCut()
    {
        if (!MatchKit.Available) return;
        var world = EditorWorlds.Build(MatchKit.Catalog(), MatchKit.Registry, MatchKit.Map("MP_2P_steinfjord"));
        var map = world.System<MapSystem>();
        var edit = new MapEditing(world);
        var before = Export(world);
        var centre = new MapPos(6, map.Height / 2).SampleVertex;
        var turn = new MapTurn { Centre = centre, Angle = 0, Size = 80 };
        var source = turn.SourceVertices(map);
        var heights = source.ToDictionary(v => v, map.HeightAt);
        int outside = 0;

        edit.Begin("rotate");
        turn.Apply(edit, new PasteOptions { Deposits = false, Animals = false, Doodads = false, BlockingDoodads = false });
        var record = edit.End();
        for (int k = 1; k < 6; k++)
            foreach (var (v, h) in heights)
            {
                var (tx, ty) = MapTurn.Rotated(v.X - centre.X, v.Y - centre.Y, k);
                var t = new FinePos(centre.X + tx, centre.Y + ty);
                if (map.InVertexGrid(t)) Assert.Equal(h, map.HeightAt(t));
                else outside++;
            }
        Assert.True(outside > 0, "the copies reach over the edge");

        edit.Undo(record);
        Assert.Equal(before, Export(world));
    }

    static byte[] Export(World world)
    {
        var m = world.ExportMapPart(world.StartClock);
        m.UidCounter = 0;
        return S2mWriter.Write(m);
    }
}
