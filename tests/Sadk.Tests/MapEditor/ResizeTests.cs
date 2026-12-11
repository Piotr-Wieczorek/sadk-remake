using System.Text;
using Core.Game.Editing;
using Core.Game.Map;
using Core.MapEditor;
using Core.MapEditor.Objects;
using Core.MapEditor.Resize;
using Sadk.Engine.Simulation;
using Sadk.Formats.Map;
using Sadk.Tests.Simulation;
using Xunit;
using Xunit.Abstractions;

namespace Sadk.Tests.MapEditor;

/// <summary>
/// Resize map (docs/remake/map-editor.md §3.5): the lattice arithmetic of a placement and a stretch, the world of the new size with
/// the old map's content carried over through set-up mode, and the resize as one step of the history across the two worlds (§5).
/// </summary>
public sealed class ResizeTests(ITestOutputHelper output)
{
    static EditorSession Open(string name) => EditorSession.Open(MatchKit.Catalog(), MatchKit.Registry, MatchKit.Map(name));

    static byte[] Export(EditorSession s) => LogicTests.Export(s.World);

    static ResizeOutcome Run(EditorSession s, ResizePlan plan) => MapResize.Run(s, plan, MatchKit.Catalog(), MatchKit.Registry);

    /// <summary>
    /// Placed freely, a move by any number of rows is a whole lattice translation: every cell's neighbours stay its neighbours in
    /// the same directions, and the way back finds the cell again; an odd move shifts the odd rows by one cell more.
    /// </summary>
    [Theory]
    [InlineData(5, 4)]
    [InlineData(-3, 7)]
    [InlineData(0, -5)]
    public void PlacingKeepsTheLattice(int dx, int dy)
    {
        var plan = new ResizePlan(40, 30, 60, 50) { OffsetX = dx, OffsetY = dy };
        for (int y = 1; y < 29; y++)
            for (int x = 1; x < 39; x++)
            {
                var c = new MapPos(x, y);
                var to = plan.CellToNew(c);
                Assert.Equal(to.SampleVertex, plan.VertexToNew(c.SampleVertex));
                if (plan.InNew(to)) Assert.Equal(c, plan.CellToOld(to));
                for (int dir = 0; dir < 6; dir++)
                    Assert.Equal(HexGrid.Step(to, dir), plan.CellToNew(HexGrid.Step(c, dir)));
            }
        // the centre point typed and read back
        foreach (var centre in new[] { new MapPos(30, 25), new MapPos(31, 26), new MapPos(10, 3) })
            Assert.Equal(centre, plan.WithCentre(centre).Centre);
    }

    /// <summary>
    /// The nine places: flush with the edges or centred, the row move even unless odd moves are allowed.
    /// </summary>
    [Fact]
    public void TheNinePlaces()
    {
        var plan = new ResizePlan(40, 30, 61, 51);
        Assert.Equal((0, 0), Off(plan.At(ResizePlace.BottomLeft, false)));
        Assert.Equal((21, 20), Off(plan.At(ResizePlace.TopRight, false)));
        Assert.Equal((10, 10), Off(plan.At(ResizePlace.Centre, false)));
        Assert.Equal((21, 0), Off(plan.At(ResizePlace.BottomRight, true)));
        var odd = new ResizePlan(40, 30, 40, 33);
        Assert.Equal((0, 2), Off(odd.At(ResizePlace.Top, false)));
        Assert.Equal((0, 3), Off(odd.At(ResizePlace.Top, true)));
        static (int, int) Off(ResizePlan p) => (p.OffsetX, p.OffsetY);
    }

    /// <summary>
    /// A map placed freely on a larger one, by an even and by an odd number of rows: every old height and cell lies on the new
    /// map moved exactly, the added land is the fill pattern, and the objects, start positions, harbours and routes are all there
    /// (the map was not cut), each where it was moved.
    /// </summary>
    [Theory]
    [InlineData("MP_2P_steinfjord", 8, 8)]
    [InlineData("MP_2P_steinfjord", 7, 5)]
    [InlineData("MP_6P_ship_ahoi", 4, 3)]
    [InlineData("MP_6P_ship_ahoi", 4, 4)]
    public void PlacedFreelyEverythingMovesExactly(string name, int dx, int dy)
    {
        if (!MatchKit.Available) return;
        var s = Open(name);
        var old = EditorWorlds.ExportMap(s.World, s.Opened);
        int fill = NewMaps.Grounds(MatchKit.Registry)[0].Id;
        var plan = new ResizePlan(old.Width, old.Height, old.Width + 16, old.Height + 12)
            { OffsetX = dx, OffsetY = dy, FillPattern = fill, FillHeight = 300, Blend = 3 };
        var outcome = Run(s, plan);
        foreach (var n in outcome.Notes) output.WriteLine($"{n.Kind}: {n.Text}");
        var m = EditorWorlds.ExportMap(outcome.Session.World, outcome.Session.Opened);
        Assert.Equal((plan.Width, plan.Height), (m.Width, m.Height));

        for (int vy = 0; vy < old.VertexHeight; vy++)
            for (int vx = 0; vx < old.VertexWidth; vx++)
            {
                var to = plan.VertexToNew(new FinePos(vx, vy));
                Assert.Equal(old.HeightAt(vx, vy), m.HeightAt(to.X, to.Y));
            }
        int added = 0;
        for (int y = 0; y < m.Height; y++)
            for (int x = 0; x < m.Width; x++)
            {
                var c = new MapPos(x, y);
                if (plan.CellToOld(c) is { } o)
                {
                    Assert.Equal(old.Patterns[o.Y * old.Width + o.X], m.Patterns[y * m.Width + x]);
                    Assert.Equal(old.GroundResources[o.Y * old.Width + o.X], m.GroundResources[y * m.Width + x]);
                }
                else
                {
                    Assert.Equal(fill, m.Patterns[y * m.Width + x]);
                    added++;
                }
            }
        Assert.Equal(plan.Width * plan.Height - old.Width * old.Height, added);
        Assert.Equal(old.Info.StartPositions.Select(c => plan.CellToNew(new MapPos(c.X, c.Y))),
            m.Info.StartPositions.Select(c => new MapPos(c.X, c.Y)));
        Assert.Equal(old.Deposits.Count, m.Deposits.Count);
        Assert.Equal(old.Deposits.Select(d => (d.PropertyId, plan.CellToNew(new MapPos(d.Cell.X, d.Cell.Y)))).Select(Key).Order(),
            m.Deposits.Select(d => (d.PropertyId, new MapPos(d.Cell.X, d.Cell.Y))).Select(Key).Order());
        Assert.Equal(old.Doodads.Sum(l => l.Count), m.Doodads.Sum(l => l.Count));
        Assert.Equal(old.Animals.Count, m.Animals.Count);
        Assert.Equal(old.Spawns.Count, m.Spawns.Count);
        Assert.Equal(old.Ambients.Select(a => (a.Type, plan.CellToNew(new MapPos(a.Cell.X, a.Cell.Y)))),
            m.Ambients.Select(a => (a.Type, new MapPos(a.Cell.X, a.Cell.Y))));
        Assert.Equal(old.Harbors.Select(h => plan.CellToNew(new MapPos(h.Cell.X, h.Cell.Y))), m.Harbors.Select(h => new MapPos(h.Cell.X, h.Cell.Y)));
        Assert.Equal(old.Routes.Count, m.Routes.Count);
        // a harbour's exits lie at fixed cell offsets (Harbor::CreateExits S 005b5850), whatever the row: by an odd number of rows
        // they may point elsewhere and the routes are found anew; by an even number everything lies as it lay
        if ((dy & 1) == 0) Assert.Equal(old.Harbors.Select(h => h.PropertyId), m.Harbors.Select(h => h.PropertyId));
        if ((dy & 1) == 0) Assert.Equal(old.Routes.SelectMany(r => r.Path.Select(c => plan.CellToNew(new MapPos(c.X, c.Y)))).Select(c => (c.Y, c.X)).Order(),
            m.Routes.SelectMany(r => r.Path.Select(c => (c.Y, c.X))).Order());
        Assert.DoesNotContain(outcome.Notes, n => n.Kind is "start" or "harbour" or "route" or "objects");
        // the derived bits are those the passes give the moved map: the water bits of the old cells come back
        for (int i = 0; i < old.Width * old.Height; i += 7)
        {
            var c = new MapPos(i % old.Width, i / old.Width);
            if (c.X < 3 || c.Y < 3 || c.X >= old.Width - 3 || c.Y >= old.Height - 3) continue;
            var to = plan.CellToNew(c);
            Assert.Equal(old.GridStates[i] & GridBits.Water, m.GridStates[to.Y * m.Width + to.X] & GridBits.Water);
        }
    }

    static (int, int, int) Key((int Type, MapPos Cell) o) => (o.Type, o.Cell.Y, o.Cell.X);

    /// <summary>
    /// A smaller map placed freely: what the new edge cuts is listed before Apply (start positions first), and the resize leaves it
    /// out with the same notes.
    /// </summary>
    [Fact]
    public void CutObjectsAreListedStartPositionsFirst()
    {
        if (!MatchKit.Available) return;
        var s = Open("MP_2P_steinfjord");
        var old = EditorWorlds.ExportMap(s.World, s.Opened);
        var plan = new ResizePlan(old.Width, old.Height, old.Width / 2, old.Height);
        var cut = MapResize.Cut(old, [], plan);
        int startsCut = old.Info.StartPositions.Count(c => c.X >= old.Width / 2);
        Assert.True(startsCut > 0);
        Assert.Equal(startsCut, cut.TakeWhile(n => n.Kind == "start").Count());
        Assert.Contains(cut, n => n.Kind == "objects");
        var outcome = Run(s, plan);
        Assert.Equal(startsCut, outcome.Notes.TakeWhile(n => n.Kind == "start").Count());
        Assert.Equal(old.Info.StartPositions.Count - startsCut, outcome.Session.Edit.StartPositions.Count);
    }

    /// <summary>
    /// A stretch to twice the size: every height lies between the old map's lowest and highest (the kernel makes no new peak), the
    /// heights scaled about the water level when asked, the start positions all there and on land, and keeping each field's total
    /// keeps the resources' totals (a stretch keeping the amount per cell multiplies them).
    /// </summary>
    [Fact]
    public void StretchKeepsTheMapsShape()
    {
        if (!MatchKit.Available) return;
        var s = Open("MP_2P_steinfjord");
        var old = EditorWorlds.ExportMap(s.World, s.Opened);
        var plan = new ResizePlan(old.Width, old.Height, old.Width * 2, old.Height * 2) { Stretch = true, Resources = ResourceRule.Total };
        var outcome = Run(s, plan);
        foreach (var n in outcome.Notes) output.WriteLine($"{n.Kind}: {n.Text}");
        var m = EditorWorlds.ExportMap(outcome.Session.World, outcome.Session.Opened);
        Assert.InRange(m.Heights.Min(), old.Heights.Min(), old.Heights.Max());
        Assert.InRange(m.Heights.Max(), old.Heights.Min(), old.Heights.Max());
        Assert.Equal(old.Info.StartPositions.Count, m.Info.StartPositions.Count);
        foreach (var c in m.Info.StartPositions) Assert.False((m.GridStates[c.Y * m.Width + c.X] & GridBits.Water) != 0, $"start {c} in the water");
        long Total(S2mMap map) => map.GroundResources.Where(r => r.Type != -1 && r.Amount < 1000).Sum(r => (long)r.Amount);
        output.WriteLine($"resources: {Total(old)} before, {Total(m)} after");
        Assert.InRange(Total(m), Total(old) * 9 / 10, Total(old) * 5 / 4);   // a field with an unlimited cell keeps its amounts per cell
        Assert.InRange(m.Deposits.Count, old.Deposits.Count * 9 / 10, old.Deposits.Count);

        var scaled = Run(Open("MP_2P_steinfjord"), plan with { ScaleHeights = true, Resources = ResourceRule.PerCell });
        var sm = EditorWorlds.ExportMap(scaled.Session.World, scaled.Session.Opened);
        Assert.True(sm.Heights.Max() > m.Heights.Max(), "the scaled heights are higher");
        Assert.True(Total(sm) > Total(old) * 3, "per cell, a field four times as large holds about four times as much");
    }

    /// <summary>
    /// Keeping the density on a map twice as large scatters about four times the objects; on a map half as large thins them to
    /// about a quarter; the same seed gives the same map.
    /// </summary>
    [Fact]
    public void DensityScattersAndThins()
    {
        if (!MatchKit.Available) return;
        var s = Open("MP_2P_steinfjord");
        var old = EditorWorlds.ExportMap(s.World, s.Opened);
        var up = new ResizePlan(old.Width, old.Height, old.Width * 2, old.Height * 2) { Stretch = true, Objects = ObjectRule.Density, Seed = 7 };
        var a = Run(s, up);
        var ma = EditorWorlds.ExportMap(a.Session.World, a.Session.Opened);
        output.WriteLine($"deposits {old.Deposits.Count} → {ma.Deposits.Count}, doodads {old.Doodads.Sum(l => l.Count)} → {ma.Doodads.Sum(l => l.Count)}");
        Assert.InRange(ma.Deposits.Count, old.Deposits.Count * 3, old.Deposits.Count * 4);
        Assert.Equal(Export(a.Session), Export(Run(Open("MP_2P_steinfjord"), up).Session));

        var down = up with { Width = old.Width / 2, Height = old.Height / 2 };
        var rb = Run(Open("MP_2P_steinfjord"), down).Session;
        var b = EditorWorlds.ExportMap(rb.World, rb.Opened);
        output.WriteLine($"deposits {old.Deposits.Count} → {b.Deposits.Count} on a quarter of the area");
        Assert.InRange(b.Deposits.Count, old.Deposits.Count / 8, old.Deposits.Count * 3 / 8);
    }

    /// <summary>
    /// The resize is one step of the history across two worlds (map-editor.md §5): an edit before it, the resize, an edit after it;
    /// undone in turn, the edit after it goes, the old world comes back and its edit undoes on it to the byte of the opened map;
    /// redone, the resized map comes back to the byte, and the edit after it again. The named points move with the map and come
    /// back with it.
    /// </summary>
    [Fact]
    public void TheEnvironmentGoesAlongWithItsZonesMoved()
    {
        if (!MatchKit.Available) return;
        var s = Open("MP_2P_steinfjord");
        var g = new Core.Game.Rendering.MapGeometry(s.Opened, (1.2f, 0.01f, 1.04f));
        var cell = s.Edit.StartPositions[0];
        var sv = cell.SampleVertex;
        var (x, z) = ZoneSpace.FromVertex(g, sv.X + 0.5f * (sv.Y & 1), sv.Y);
        var env = new Sadk.Formats.Settings.EnvData();
        env.Spheres.Add(new Sadk.Formats.Settings.EnvSphere(x, z, 10, 20, new Sadk.Formats.Settings.EnvData()));
        var state = s.StartEnvironment(env, own: true);
        state.Change("fog", e => e.Fog = [30, 60]);
        var before = state.FileBytes();

        foreach (var plan in new[]
        {
            new ResizePlan(s.Edit.Map.Width, s.Edit.Map.Height, s.Edit.Map.Width + 8, s.Edit.Map.Height + 8) { OffsetX = 4, OffsetY = 3 },
            new ResizePlan(s.Edit.Map.Width, s.Edit.Map.Height, 2 * s.Edit.Map.Width, 2 * s.Edit.Map.Height) { Stretch = true },
        })
        {
            var outcome = Run(s, plan);
            var (centre, radius) = ResizeStep.ZoneMap(g, outcome.Session.Opened, plan);
            var step = ResizeStep.Commit(s, outcome, null, null, plan, null, centre, radius);
            var r = step.After;
            var moved = Assert.IsType<EnvironmentState>(r.Environment);
            Assert.Equal([30f, 60f], moved.Env.Fog);
            var zone = Assert.Single(moved.Env.Spheres);
            var gr = new Core.Game.Rendering.MapGeometry(r.Opened, (1.2f, 0.01f, 1.04f));
            var (vx, vy) = ZoneSpace.ToVertex(gr, zone.CentreX, zone.CentreZ);
            var landed = Core.MapEditor.Mirror.MirrorZones.CellAt(vx, vy, r.Edit.Map.Width, r.Edit.Map.Height);
            output.WriteLine($"{(plan.Stretch ? "stretched" : "placed")}: start {cell} -> {plan.CellToNew(cell)}, zone at {landed}, radii {zone.Inner}..{zone.Outer}");
            Assert.True(HexGrid.Distance(landed, plan.CellToNew(cell)) <= (plan.Stretch ? 1 : 0));
            Assert.Equal(plan.Stretch ? 20f : 10f, zone.Inner, 3);
            Assert.Equal(moved.FileBytes(), r.ReplacedFiles[EnvironmentState.FilePath]);
            // undone, the old map's environment as it was; the new one's next change is a step of the one history
            Assert.Same(step, s.History.UndoEntry()?.Step);
            Assert.Equal(before, state.FileBytes());
            s.History.RedoEntry();
            Assert.True(moved.Change("fog after", e => e.Fog = [40, 80]));
            Assert.Equal("fog after", s.History.UndoName);
            s.History.UndoEntry();
            s.History.UndoEntry();
            Assert.Same(s, step.Current);
        }
    }

    [Fact]
    public void UndoAcrossTheResize()
    {
        if (!MatchKit.Available) return;
        var s = Open("MP_2P_steinfjord");
        var opened = Export(s);
        var v = new FinePos(60, 60);
        int height = s.Edit.Map.HeightAt(v);
        s.Edit.Begin("raise");
        s.Edit.SetHeight(v, height + 700);
        s.NamedPoints.Add(s.Edit, new NamedPoint("well", new MapPos(20, 20)));
        s.History.Add(s.Edit.End());
        var beforeResize = Export(s);

        var plan = new ResizePlan(s.Edit.Map.Width, s.Edit.Map.Height, s.Edit.Map.Width + 8, s.Edit.Map.Height + 8) { OffsetX = 4, OffsetY = 3 };
        var shown = new List<(EditorSession Session, bool Resized)>();
        var step = ResizeStep.Commit(s, Run(s, plan), null, null, plan, (session, _, _, resized) => shown.Add((session, resized)));
        var r = step.After;
        Assert.Same(s.History, r.History);
        Assert.Same(r.Edit, r.History.Editing);
        Assert.Equal(plan.CellToNew(new MapPos(20, 20)), r.NamedPoints.All.Single().Cell);
        Assert.Equal(height + 700, r.Edit.Map.HeightAt(plan.VertexToNew(v)));
        var afterResize = Export(r);

        var w = new FinePos(10, 10);
        r.Edit.Begin("lower");
        r.Edit.SetHeight(w, -2000);
        r.History.Add(r.Edit.End());
        var afterEdit = Export(r);

        Assert.NotNull(r.History.UndoEntry()?.Record);
        Assert.Equal(afterResize, Export(r));
        Assert.Same(step, r.History.UndoEntry()?.Step);
        Assert.Same(s, step.Current);
        Assert.Same(s.Edit, s.History.Editing);
        Assert.Equal((s, false), shown[^1]);
        Assert.Equal(beforeResize, Export(s));
        Assert.Equal(new MapPos(20, 20), s.NamedPoints.All.Single().Cell);
        Assert.NotNull(s.History.UndoEntry()?.Record);
        Assert.Equal(opened, Export(s));
        Assert.Empty(s.NamedPoints.All);

        s.History.RedoEntry();
        Assert.Equal(beforeResize, Export(s));
        Assert.Same(step, s.History.RedoEntry()?.Step);
        Assert.Same(r, step.Current);
        Assert.Equal((r, true), shown[^1]);
        Assert.Equal(afterResize, Export(r));
        s.History.RedoEntry();
        Assert.Equal(afterEdit, Export(r));
    }

    /// <summary>
    /// A map script that names places by numbers gets the warning; the shipped campaign map C04 does (<c>PlayerPosX = 49</c>,
    /// <c>ShipDockPos = {{55,17},…}</c>).
    /// </summary>
    [Fact]
    public void ScriptsWithCoordinatesAreWarnedOf()
    {
        var script = "-- a comment 1, 2\nPlayerPosX = 49\nlocal t = { x = 84, y = 89 }\nlogic.say(\"hello\")\n";
        var map = new LoadedMap(new MapRef("maps/x.sadkmap", ""), new S2mMap(), true)
            { Script = new MapScriptFile("x", Encoding.Latin1.GetBytes(script)) };
        var note = Assert.Single(MapResize.ScriptNotes(map));
        Assert.Equal("script", note.Kind);
        Assert.Empty(MapResize.ScriptNotes(map with { Script = new MapScriptFile("x", Encoding.Latin1.GetBytes("logic.say(\"no places\")\n")) }));
        if (!MatchKit.Available) return;
        Assert.NotEmpty(MapResize.ScriptNotes(MatchKit.Map("C04")));
    }
}
