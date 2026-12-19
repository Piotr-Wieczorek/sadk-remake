using System.Xml.Linq;
using Core.Game.Editing;
using Core.Game.Map;
using Core.Game.Navy;
using Core.MapEditor;
using Core.MapEditor.Mirror;
using Core.MapEditor.Shaping;
using Sadk.Engine.Simulation;
using Sadk.Formats.Map;
using Sadk.Tests.Simulation;
using Xunit;

namespace Sadk.Tests.MapEditor;

/// <summary>
/// What the shaping tools carry besides the ground (docs/remake/map-editor.md §4.3, §3.4): Copy, Rotate and Mirror take the drawn
/// cliffs along (Cliff mode), Mirror smooths its seam over a number of cells, and Routes connects all harbours in one step.
/// </summary>
[Collection(EditKindsCollection.Name)]
public sealed class CarriedCliffsTests
{
    static World Open(string name) => EditorWorlds.Build(MatchKit.Catalog(), MatchKit.Registry, MatchKit.Map(name));

    static byte[] Export(World world)
    {
        var m = world.ExportMapPart(world.StartClock);
        m.UidCounter = 0;
        return S2mWriter.Write(m);
    }

    /// <summary>
    /// A copy takes the cliffs drawn between its cells and puts them down between the cells their places land on, turned over with
    /// them; the copy's file keeps them; without "Drawn cliffs" none go; undone, the target's marks are as before.
    /// </summary>
    [Fact]
    public void ACopyCarriesTheDrawnCliffs()
    {
        if (!MatchKit.Available) return;
        var world = Open("MP_2P_steinfjord");
        var map = world.System<MapSystem>();
        var edit = new MapEditing(world);
        var marks = new CliffMarks(map.Width, map.Height);
        var from = new MapPos(map.Width / 3, map.Height / 2);
        var neighbour = HexGrid.Step(from, 0);
        marks.Set(from, 0, true);
        Assert.Equal(1, marks.Count);
        var copy = MapCopy.Capture(world, WholeDisc.Instance, from.SampleVertex, 8, marks);
        Assert.Single(copy.Edges);
        Assert.Single(MapCopy.FromXml(XElement.Parse(copy.ToXml().ToString())).Edges);

        var to = new MapPos(from.X + 20, from.Y);
        foreach (var o in new[] { new PasteOptions(), new PasteOptions { FlipX = true }, new PasteOptions { FlipY = true } })
        {
            edit.Begin("paste");
            copy.Paste(edit, WholeDisc.Instance, to, o, cliffs: marks);
            var record = edit.End();
            FinePos Lands(MapPos cell)
            {
                var (x, y) = MapCopy.Turned(cell.SampleVertex.X - from.SampleVertex.X, cell.SampleVertex.Y - from.SampleVertex.Y, o);
                return new FinePos(to.SampleVertex.X + x, to.SampleVertex.Y + y);
            }
            var (a, b) = (HexGrid.CellOfVertex(Lands(from)), HexGrid.CellOfVertex(Lands(neighbour)));
            Assert.True(marks.IsMarked(a, b), $"flip x {o.FlipX}, flip y {o.FlipY}");
            Assert.Equal(2, marks.Count);
            edit.Undo(record);
            Assert.Equal(1, marks.Count);
        }

        edit.Begin("paste");
        copy.Paste(edit, WholeDisc.Instance, to, new PasteOptions { Cliffs = false }, cliffs: marks);
        edit.End();
        Assert.Equal(1, marks.Count);
    }

    /// <summary>
    /// With Replace a copy's cells hold its cliffs alone: a cliff drawn among the target's cells goes, the copy's comes.
    /// </summary>
    [Fact]
    public void ReplaceTakesTheTargetsCliffsAway()
    {
        if (!MatchKit.Available) return;
        var world = Open("MP_2P_steinfjord");
        var map = world.System<MapSystem>();
        var edit = new MapEditing(world);
        var marks = new CliffMarks(map.Width, map.Height);
        var from = new MapPos(map.Width / 3, map.Height / 2);
        var to = new MapPos(from.X + 20, from.Y);
        marks.Set(from, 0, true);
        marks.Set(to, 1, true);
        var copy = MapCopy.Capture(world, WholeDisc.Instance, from.SampleVertex, 6, marks);
        edit.Begin("paste");
        copy.Paste(edit, WholeDisc.Instance, to, new PasteOptions { Replace = true }, cliffs: marks);
        var record = edit.End();
        Assert.False(marks.IsMarked(to, 1));
        Assert.True(marks.IsMarked(to, 0));
        Assert.True(marks.IsMarked(from, 0));
        edit.Undo(record);
        Assert.True(marks.IsMarked(to, 1));
        Assert.False(marks.IsMarked(to, 0));
    }

    /// <summary>
    /// Rotate takes a cliff drawn in its triangle into every sixth it puts down, turned with the ground.
    /// </summary>
    [Fact]
    public void RotateCarriesTheDrawnCliffs()
    {
        if (!MatchKit.Available) return;
        var world = Open("MP_2P_steinfjord");
        var map = world.System<MapSystem>();
        var edit = new MapEditing(world);
        var marks = new CliffMarks(map.Width, map.Height);
        var centre = new MapPos(map.Width / 2, map.Height / 2).SampleVertex;
        var turn = new MapTurn { Centre = centre, Angle = 0, Size = 40 };
        var source = turn.SourceVertices(map);
        // two neighbouring cells in the source triangle, away from its edges
        var cells = source.Select(HexGrid.CellOfVertex).Where(c => source.Contains(c.SampleVertex)).Distinct().ToHashSet();
        var (a, dir) = cells.SelectMany(c => Enumerable.Range(0, 3).Select(d => (c, d)))
            .First(p => cells.Contains(HexGrid.Step(p.c, p.d)) && HexGrid.Distance(p.c, HexGrid.CellOfVertex(centre)) > 3);
        marks.Set(a, dir, true);
        edit.Begin("rotate");
        turn.Apply(edit, new PasteOptions(), cliffs: marks);
        var record = edit.End();
        Assert.True(marks.Count > 1, $"marks {marks.Count}");
        var b = HexGrid.Step(a, dir);
        for (int k = 1; k < 6; k++)
        {
            FinePos Turned(MapPos c)
            {
                var (x, y) = MapTurn.Rotated(c.SampleVertex.X - centre.X, c.SampleVertex.Y - centre.Y, k);
                return new FinePos(centre.X + x, centre.Y + y);
            }
            var (ta, tb) = (Turned(a), Turned(b));
            if (!map.InVertexGrid(ta) || !map.InVertexGrid(tb)) continue;
            Assert.True(marks.IsMarked(HexGrid.CellOfVertex(ta), HexGrid.CellOfVertex(tb)), $"sixth {k}");
        }
        edit.Undo(record);
        Assert.Equal(1, marks.Count);
    }

    /// <summary>
    /// Mirror's copies take the original part's cliffs (each copy's part first loses its own), and the seam is smoothed over the
    /// cells asked: the steps along the border between a half turn's parts become smaller, the ground far from it stays; undone, the
    /// map is as before to the byte.
    /// </summary>
    [Fact]
    public void MirrorCarriesCliffsAndSmoothsItsSeam()
    {
        if (!MatchKit.Available) return;
        using var spawnKind = EditObjectKinds.Register(Sadk.Engine.Mods.RegistrySet.Current.For("test"), new SpawnPointEditKind());
        var world = Open("MP_2P_steinfjord");
        var map = world.System<MapSystem>();
        var edit = new MapEditing(world);
        var plan = new MirrorPlan(map.Width, map.Height, map.Height % 2 == 0 ? MirrorPreset.HalfTurn : MirrorPreset.TopBottom);
        var marks = new CliffMarks(map.Width, map.Height);
        var inOriginal = Enumerable.Range(0, map.Height).SelectMany(y => Enumerable.Range(0, map.Width).Select(x => new MapPos(x, y)))
            .First(c => plan.PartOf(c) == plan.Original && plan.PartOf(HexGrid.Step(c, 0)) == plan.Original
                && c.X > 10 && c.Y > 10 && c.X < map.Width - 10 && c.Y < map.Height - 10);
        var copies = plan.Make(map.VertexWidth, map.VertexHeight);
        var targets = copies[0].Cells.Select(p => p.Target).ToHashSet();
        var inCopy = targets.OrderBy(c => c.Y).ThenBy(c => c.X).First(c => targets.Contains(HexGrid.Step(c, 0)) && c.X > 10 && c.Y > 10);
        marks.Set(inOriginal, 0, true);
        marks.Set(inCopy, 0, true);
        var before = Export(world);

        edit.Begin("mirror");
        MirrorApply.Run(edit, copies, new PasteOptions(), new MirrorRows { Starts = false, Harbours = false, Zones = false }, marks);
        var plain = edit.End();
        Assert.False(marks.IsMarked(inCopy, 0));
        Assert.True(marks.IsMarked(inOriginal, 0));
        var m = plan.ExactTo(copies[0].Part)!.Value;
        Assert.True(marks.IsMarked(m.Apply(inOriginal), m.Apply(HexGrid.Step(inOriginal, 0))));
        Assert.Equal(2, marks.Count);
        var heights = map.Heights.ToArray();
        edit.Undo(plain);
        Assert.Equal(before, Export(world));
        Assert.True(marks.IsMarked(inCopy, 0));

        edit.Begin("mirror");
        MirrorApply.Run(edit, copies, new PasteOptions(), new MirrorRows { Starts = false, Harbours = false, Zones = false, Seam = 2 }, marks);
        var smoothed = edit.End();
        var after = map.Heights.ToArray();
        int w = map.VertexWidth;
        int changed = 0;
        long stepsBefore = 0, stepsAfter = 0;
        var part = new int[heights.Length];
        Array.Fill(part, -1);
        foreach (var (t, _) in copies[0].Vertices) part[t.Y * w + t.X] = 0;
        for (int i = 0; i < heights.Length; i++)
        {
            if (heights[i] != after[i]) changed++;
            var v = new FinePos(i % w, i / w);
            foreach (int dir in new[] { 0, 1, 2 })
            {
                var n = HexGrid.Step(v, dir);
                if (!map.InVertexGrid(n) || part[n.Y * w + n.X] == part[i]) continue;
                stepsBefore += Math.Abs(heights[i] - heights[n.Y * w + n.X]);
                stepsAfter += Math.Abs(after[i] - after[n.Y * w + n.X]);
            }
        }
        Assert.True(changed > 0);
        Assert.True(stepsAfter <= stepsBefore, $"steps {stepsBefore} -> {stepsAfter}");
        // far from the seam the ground is the plain mirror's
        int reach = 2 * MirrorSeam.StepsPerCell;
        var far = Enumerable.Range(0, heights.Length).Where(i =>
        {
            var v = new FinePos(i % w, i / w);
            return HexGrid.Spiral(v, reach + 1).All(n => !map.InVertexGrid(n) || part[n.Y * w + n.X] == part[i]);
        }).Take(2000).ToList();
        Assert.NotEmpty(far);
        Assert.All(far, i => Assert.Equal(heights[i], after[i]));
        edit.Undo(smoothed);
        Assert.Equal(before, Export(world));
        Assert.Equal(0, MirrorSeam.Smooth(edit, copies, 0));
    }

    /// <summary>
    /// Connect all harbours: on a map with its routes taken away, routes come between harbours on the same water, nearest first, as
    /// one undo step; run again it makes none (every pair joined or without a free buoy spot).
    /// </summary>
    [Fact]
    public void AllHarboursAreConnected()
    {
        if (!MatchKit.Available) return;
        var world = Open("MP_6P_ship_ahoi");
        var navy = world.System<NavySystem>();
        var edit = new MapEditing(world);
        edit.Begin("clear");
        foreach (var r in navy.Routes.ToList()) edit.RemoveRoute(r.Id);
        edit.End();
        Assert.Empty(navy.Routes);
        var before = Export(world);

        edit.Begin("connect");
        var report = HarbourRoutes.ConnectAll(edit);
        var record = edit.End();
        Assert.True(report.Made > 0, $"made {report.Made}, no spot {report.NoSpot}, no way {report.NoWay}");
        Assert.Equal(report.Made, navy.Routes.Count);
        Assert.All(navy.Routes, r => Assert.True(r.Linked));
        var pairs = navy.Routes.Select(r => (Math.Min(r.HarbourA.Value, r.HarbourB.Value), Math.Max(r.HarbourA.Value, r.HarbourB.Value))).ToList();
        Assert.Equal(pairs.Count, pairs.Distinct().Count());

        edit.Begin("again");
        var again = HarbourRoutes.ConnectAll(edit);
        edit.End();
        Assert.Equal(0, again.Made);

        edit.Undo(record);
        Assert.Equal(before, Export(world));
    }
}
