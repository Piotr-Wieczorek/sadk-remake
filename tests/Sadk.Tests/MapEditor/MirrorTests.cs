using Core.Game.Editing;
using Core.Game.Entities;
using Core.Game.Map;
using Core.Game.Navy;
using Core.MapEditor;
using Core.MapEditor.Mirror;
using Core.MapEditor.Shaping;
using Sadk.Engine.Content;
using Sadk.Engine.Registry;
using Sadk.Engine.Simulation;
using Sadk.Formats.Map;
using Sadk.Tests.Simulation;
using Xunit;
using Xunit.Abstractions;

namespace Sadk.Tests.MapEditor;

/// <summary>
/// Mirror (docs/remake/map-editor.md §3.4): the lattice maps and which preset is exact for which map size, proved over every cell
/// of the shipped maps' sizes; the Apply through the set-up mode with the heights, patterns, start positions and harbours of its
/// copies, undone to the byte; a part turned over.
/// </summary>
[Collection(EditKindsCollection.Name)]
public sealed class MirrorTests(ITestOutputHelper output)
{
    static World Open(string name) => EditorWorlds.Build(MatchKit.Catalog(), MatchKit.Registry, MatchKit.Map(name));

    static byte[] Export(World world)
    {
        var m = world.ExportMapPart(world.StartClock);
        m.UidCounter = 0;
        return S2mWriter.Write(m);
    }

    static readonly MirrorPreset[] Presets = Enum.GetValues<MirrorPreset>();

    /// <summary>
    /// A map of the lattice that the cell rule calls exact lands every cell's sample vertex on a cell's sample vertex, and every
    /// vertex on a vertex; inverting it gives the place back.
    /// </summary>
    [Fact]
    public void LatticeMapsAreExactWhereTheRuleSays()
    {
        foreach (int sx in new[] { -1, 1 })
            foreach (int sy in new[] { -1, 1 })
                for (int tx = -9; tx <= 9; tx++)
                    for (int ty = -9; ty <= 9; ty++)
                    {
                        var m = new LatticeMap(sx, tx, sy, ty);
                        bool cells = true;
                        for (int cy = 0; cy < 6; cy++)
                            for (int cx = 0; cx < 6; cx++)
                            {
                                var (x, y) = LatticeMap.Half(new MapPos(cx, cy));
                                var (ax, ay) = m.Apply(x, y);
                                cells &= LatticeMap.IsCell(ax, ay);
                                if (LatticeMap.IsCell(ax, ay)) Assert.Equal(new MapPos(cx, cy), m.Invert(m.Apply(new MapPos(cx, cy))));
                            }
                        Assert.Equal(m.OnCells, cells);
                        if (!m.OnVertices) continue;
                        for (int vy = 0; vy < 9; vy++)
                            for (int vx = 0; vx < 9; vx++)
                            {
                                var v = new FinePos(vx, vy);
                                var t = m.Apply(v);
                                Assert.Equal(LatticeMap.Half(t), m.Apply(LatticeMap.Half(v).X, LatticeMap.Half(v).Y));
                                Assert.Equal(v, m.Invert(t));
                            }
                    }
    }

    /// <summary>
    /// "The grid" (map-editor.md §3.4) over every shipped free-game map's size: every fit but the quarter turn's lands each cell of a
    /// copy on a cell; an exact fit leaves no cell without a partner; left and right is never exact; top and bottom is exact when
    /// the height is odd, the half turn when it is even; the recommended preset for two players is exact.
    /// </summary>
    [Fact]
    public void TheFitsOfTheShippedSizes()
    {
        if (!MatchKit.Available) return;
        var sizes = MatchKit.FreeGameMaps.Select(n => MatchKit.Map(n)).Select(m => (m.Map.Width, m.Map.Height)).Distinct().ToList();
        output.WriteLine("sizes: " + string.Join(", ", sizes.Select(s => $"{s.Width}×{s.Height}")));
        foreach (var (w, h) in sizes)
            foreach (var preset in Presets)
            {
                var fits = MirrorFits.Of(preset, w, h);
                Assert.NotEmpty(fits);
                Assert.Equal(preset == MirrorPreset.TopBottom && h % 2 == 1 || preset == MirrorPreset.HalfTurn && h % 2 == 0,
                    fits[0].Kind == FitKind.Exact);
                foreach (var fit in fits)
                {
                    int unpartnered = 0;
                    for (int original = 0; original < MirrorFits.Players(preset); original++)
                    {
                        var plan = new MirrorPlan(w, h, preset) { Fit = fit, Original = original };
                        if (fit.Kind == FitKind.BorderLeftOut) Assert.True(plan.Unpartnered() > 0, $"{preset} {fit} {original}");
                        if (fit.Kind == FitKind.Exact) Assert.Equal(0, plan.Unpartnered());
                        foreach (int k in plan.Copies)
                        {
                            var m = plan.ExactTo(k);
                            if (preset != MirrorPreset.QuartersTurned && !MirrorFits.IsTilted(preset) || m is not null)
                                Assert.True(m is { OnCells: true }, $"{preset} {fit} {k}");
                            int without = plan.WithoutPartner(k);
                            if (fit.Kind == FitKind.Exact) Assert.Equal(0, without);
                            if (preset is MirrorPreset.LeftRight or MirrorPreset.TopBottom) Assert.InRange(without, 0, Math.Max(w, h));
                            unpartnered += without;
                        }
                    }
                    // a border left out lies in one of the two halves: either original sees it
                    if (fit.Kind == FitKind.BorderLeftOut && preset is MirrorPreset.LeftRight or MirrorPreset.TopBottom)
                        Assert.True(unpartnered > 0, $"{preset} {fit}");
                }
                if (preset == MirrorPreset.LeftRight) Assert.All(fits, f => Assert.NotEqual(FitKind.Exact, f.Kind));
            }
        foreach (var (w, h) in sizes)
        {
            var recommended = MirrorFits.Recommended(2, h);
            Assert.Equal(FitKind.Exact, MirrorFits.Of(recommended, w, h)[0].Kind);
        }
    }

    /// <summary>
    /// The tilted mirrors are the lattice's own: every cell lands on a cell and every vertex on a vertex of the copy's part, the
    /// map back gives the place again, a place on a line of a two-part preset is its own image. The line 30° from upright keeps
    /// direction 1 (a building's way to its flag) and takes a large building's four cells onto the four cells of the same
    /// building at the image, so a building spot lands on a building spot of the same shape.
    /// </summary>
    [Theory]
    [InlineData(MirrorPreset.Tilted30, 40, 31)]
    [InlineData(MirrorPreset.Tilted30, 118, 118)]
    [InlineData(MirrorPreset.Tilted30, 131, 97)]
    [InlineData(MirrorPreset.Tilted60, 40, 31)]
    [InlineData(MirrorPreset.Tilted60, 118, 118)]
    [InlineData(MirrorPreset.TiltedQuarters, 40, 31)]
    [InlineData(MirrorPreset.TiltedQuarters, 118, 118)]
    public void TheTiltedMirrorsKeepTheLattice(MirrorPreset preset, int width, int height)
    {
        for (int original = 0; original < MirrorFits.Players(preset); original++)
        {
            var plan = new MirrorPlan(width, height, preset) { Original = original };
            Assert.Equal(MirrorFits.Middle(width, height), LatticeMap.Cell(plan.Fit.C / 2, plan.Fit.D / 2));
            int partnered = 0;
            for (int y = 0; y < height; y++)
                for (int x = 0; x < width; x++)
                {
                    var c = new MapPos(x, y);
                    int part = plan.PartOf(c);
                    // a copy's cell takes its values from a cell of the original part, and that cell lands on it
                    if (part >= 0 && part != plan.Original)
                    {
                        var s = plan.SourceOf(part, c);
                        Assert.Equal(c, plan.TargetOf(part, s));
                        if (s.X >= 0 && s.Y >= 0 && s.X < width && s.Y < height)
                        {
                            Assert.Equal(plan.Original, plan.PartOf(s));
                            partnered++;
                        }
                    }
                    if (part < 0) Assert.Equal(c, plan.TargetOf(1 - plan.Original, c));
                    if (preset == MirrorPreset.Tilted30)
                    {
                        var t = plan.TargetOf(1, c);
                        Assert.Equal(HexGrid.Step(t, 1), plan.TargetOf(1, HexGrid.Step(c, 1)));
                        Assert.Equal(PlacementClassSet.Base.Footprint(t, 4).ToHashSet(), PlacementClassSet.Base.Footprint(c, 4).Select(f => plan.TargetOf(1, f)).ToHashSet());
                    }
                }
            for (int y = 0; y < 4 * height + 1; y += 3)
                for (int x = 0; x < 4 * width + 1; x++)
                {
                    var v = new FinePos(x, y);
                    foreach (int k in plan.Copies)
                    {
                        var t = plan.SourceOf(k, v);
                        Assert.Equal(v, plan.SourceOf(k, t));
                    }
                }
            if (original == 0)
                output.WriteLine($"{preset} {width}×{height}: {partnered} cells of the copies have a source, {plan.Unpartnered()} without");
            Assert.True(partnered > width * height / (2 * MirrorFits.Players(preset)));
        }
    }

    /// <summary>
    /// About a chosen centre cell every preset but the quarter turns lands every cell on a cell, whatever the cell.
    /// </summary>
    [Fact]
    public void EveryCentreKeepsTheCells()
    {
        for (int cy = 3; cy < 9; cy++)
            for (int cx = 3; cx < 9; cx++)
                foreach (var preset in Presets.Where(p => p != MirrorPreset.QuartersTurned && !MirrorFits.IsTilted(p)))
                {
                    var plan = new MirrorPlan(24, 20, preset, new MapPos(cx, cy));
                    Assert.Equal(new MapPos(cx, cy), LatticeMap.Cell(plan.Fit.C / 2, plan.Fit.D / 2));
                    for (int k = 0; k < plan.Parts; k++)
                        if (k != plan.Original) Assert.True(plan.ExactTo(k) is { OnCells: true }, $"{preset} {cx},{cy} {k}");
                    // the centre lies on the lines; between quarters the lines go with the original's side
                    if (preset != MirrorPreset.QuartersMirrored) Assert.Equal(-1, plan.PartOf(new MapPos(cx, cy)));
                }
    }

    /// <summary>
    /// The tilted mirror applied to a shipped map: every copied height and pattern is the original's at the mirrored place, and
    /// the two sides offer the same building spots (the maintainer's tester: "both players or teams on such map will have
    /// completely identical sides"): every cell whose surroundings lie inside one side and inside the map has the spot of its
    /// image and the same cliff marks around it (the editor's rule, <see cref="CliffRule.Symmetric"/>, rebuilt over the map as
    /// the editor does when it opens one; a mark whose ground within three cells the map's edge cuts on one side aside), but where the original side has an object its placement rule refuses (a shipped
    /// map's deposit on a shore or mining cell, a logic object). One Undo gives the map back.
    /// </summary>
    [Theory]
    [InlineData(MirrorPreset.Tilted30, true)]
    [InlineData(MirrorPreset.Tilted60, false)]
    public void TheTiltedMirrorMakesTheSidesTheSame(MirrorPreset preset, bool sameSpots)
    {
        if (!MatchKit.Available) return;
        using var spawnKind = EditObjectKinds.Register(Sadk.Engine.Mods.RegistrySet.Current.For("test"), new SpawnPointEditKind());
        var world = Open("MP_2P_steinfjord");
        var map = world.System<MapSystem>();
        var edit = new MapEditing(world);
        edit.RebuildCliffs();
        var plan = new MirrorPlan(map.Width, map.Height, preset);
        var before = Export(world);
        var heights = map.Heights.ToArray();
        var copies = plan.Make(map.VertexWidth, map.VertexHeight);
        var patterns = copies[0].Cells.ToDictionary(p => p.Source, p => map.PatternAt(p.Source));
        edit.Begin("mirror");
        MirrorApply.Run(edit, copies, new PasteOptions(), new MirrorRows());
        var record = edit.End();
        foreach (var (t, s) in copies[0].Vertices) Assert.Equal(heights[s.Y * map.VertexWidth + s.X], map.HeightAt(t));
        foreach (var (t, s) in copies[0].Cells) Assert.Equal(patterns[s], map.PatternAt(t));

        var query = GameQuery.AllOwnedBy(map, EditorOverlays.AskedPlayer);
        bool Inside(MapPos c, int part) => HexGrid.Spiral(c, 4).All(n => map.InMap(n) && plan.PartOf(n) == part);
        bool Alike(MapPos c, uint bits) => HexGrid.Spiral(c, 4).All(n => map.HasBits(n, bits) == map.HasBits(plan.TargetOf(1, n), bits));
        int compared = 0, spots = 0, cliffs = 0, cliffsAtEdge = 0, refused = 0;
        var different = new List<string>();
        for (int y = 0; y < map.Height; y++)
            for (int x = 0; x < map.Width; x++)
            {
                var c = new MapPos(x, y);
                var t = plan.TargetOf(1, c);
                if (!Inside(c, plan.Original) || !map.InMap(t) || !Inside(t, 1 - plan.Original)) continue;
                uint a = EditorOverlays.SpotFlags(query, c), b = EditorOverlays.SpotFlags(query, t);
                compared++;
                if ((a & 0x1f) != 0) spots++;
                if (a == b) continue;
                if (!Alike(c, GridBits.Cliff))
                {
                    // a mark follows from the ground within three cells of it: where the map's edge cuts that ground on one side
                    // only, the sides may differ
                    bool Whole(MapPos n) => HexGrid.Spiral(n, 3).All(map.InMap) && HexGrid.Spiral(plan.TargetOf(1, n), 3).All(map.InMap);
                    if (HexGrid.Spiral(c, 4).Any(n => !Whole(n))) cliffsAtEdge++;
                    else cliffs++;
                }
                else if (!Alike(c, GridBits.Deposit | GridBits.LogicObject)) refused++;
                else different.Add($"{c}→{t}: {a:x}/{b:x}");
            }
        output.WriteLine($"{preset}: compared {compared} cells, {spots} building spots; different by the cliff markers {cliffs} (at the map's edge {cliffsAtEdge}), " +
            $"by refused objects {refused}, else {different.Count}: {string.Join(", ", different.Take(12))}");
        Assert.True(spots > 100);
        Assert.Equal(0, cliffs);
        // the line 60° from upright does not keep a building's way to its flag: its sides may differ where the ground is uneven
        if (sameSpots) Assert.Empty(different);

        edit.Undo(record);
        Assert.Equal(before, Export(world));
    }

    /// <summary>
    /// Every place of the map lies in one part or on a line, the copies switched on write their parts only, and the quarters cover
    /// the map whatever quarter is the original.
    /// </summary>
    [Fact]
    public void ThePartsSplitTheMap()
    {
        foreach (var preset in Presets)
            for (int original = 0; original < MirrorFits.Players(preset); original++)
            {
                var plan = new MirrorPlan(40, 31, preset) { Original = original };
                var copies = plan.Make(4 * 40 + 1, 4 * 31 + 1);
                Assert.Equal(MirrorFits.Players(preset) - 1, copies.Count);
                foreach (var c in copies)
                {
                    Assert.All(c.Cells, p => Assert.Equal(c.Part, plan.PartOf(p.Target)));
                    Assert.All(c.Vertices, p => Assert.Equal(c.Part, plan.PartOf(p.Target)));
                    // a tilted line leaves the corners beyond its reach without a partner
                    Assert.True(c.Cells.Count > (MirrorFits.IsTilted(preset) ? 120 : 250), $"{preset} {original} {c.Part}: {c.Cells.Count}");
                }
                int lines = 0;
                for (int y = 0; y < 31; y++)
                    for (int x = 0; x < 40; x++)
                        if (plan.PartOf(new MapPos(x, y)) < 0) lines++;
                if (MirrorFits.Players(preset) == 4) Assert.Equal(0, lines);
            }
    }

    /// <summary>
    /// The half turn on a map of even height: every height and pattern of the copy is the original's at the turned place, the start
    /// positions are one per half numbered after the original's, and the Apply is one edit that undoes and redoes to the byte.
    /// </summary>
    [Fact]
    public void AHalfTurnIsCopiedAndUndone()
    {
        if (!MatchKit.Available) return;
        using var spawnKind = EditObjectKinds.Register(Sadk.Engine.Mods.RegistrySet.Current.For("test"), new SpawnPointEditKind());
        var world = Open("MP_2P_steinfjord");
        var map = world.System<MapSystem>();
        var edit = new MapEditing(world);
        var plan = new MirrorPlan(map.Width, map.Height, map.Height % 2 == 0 ? MirrorPreset.HalfTurn : MirrorPreset.TopBottom);
        var starts = edit.StartPositions.ToList();
        plan.Original = plan.PartOf(starts[0]);
        var before = Export(world);
        var heights = map.Heights.ToArray();
        var patterns = new Dictionary<MapPos, int>();
        for (int y = 0; y < map.Height; y++)
            for (int x = 0; x < map.Width; x++)
                patterns[new MapPos(x, y)] = map.PatternAt(new MapPos(x, y));

        var copies = plan.Make(map.VertexWidth, map.VertexHeight);
        var originals = starts.Where(s => plan.PartOf(s) == plan.Original).ToList();
        copies[0].Numbers = Enumerable.Range(originals.Count + 1, originals.Count).ToList();
        var rows = new MirrorRows();
        for (int i = 0, n = 1; i < starts.Count; i++)
            if (plan.PartOf(starts[i]) == plan.Original) rows.Kept[i] = n++;
        edit.Begin("mirror");
        var report = MirrorApply.Run(edit, copies, new PasteOptions(), rows);
        var record = edit.End();
        Assert.True(report.Done > 0);
        output.WriteLine($"done {report.Done}, left out {report.LeftOut.Count}: {string.Join(", ", report.LeftOut)}");

        var m = plan.ExactTo(copies[0].Part)!.Value;
        int checkedVertices = 0;
        foreach (var (t, s) in copies[0].Vertices)
        {
            Assert.Equal(s, m.Invert(t));
            Assert.Equal(heights[s.Y * map.VertexWidth + s.X], map.HeightAt(t));
            checkedVertices++;
        }
        Assert.True(checkedVertices > map.VertexWidth * map.VertexHeight / 3);
        foreach (var (t, s) in copies[0].Cells) Assert.Equal(patterns[s], map.PatternAt(t));
        Assert.Equal(2 * originals.Count, edit.StartPositions.Count);
        for (int i = 0; i < originals.Count; i++)
        {
            Assert.Equal(originals[i], edit.StartPositions[i]);
            Assert.Equal(m.Apply(originals[i]), edit.StartPositions[originals.Count + i]);
        }

        var after = Export(world);
        var startsAfter = edit.StartPositions.ToList();
        edit.Undo(record);
        Assert.Equal(before, Export(world));
        Assert.Equal(starts, edit.StartPositions);
        edit.Redo(record);
        Assert.Equal(after, Export(world));
        Assert.Equal(startsAfter, edit.StartPositions);
        edit.Undo(record);
        Assert.Equal(before, Export(world));
    }

    /// <summary>
    /// The environment zones follow a half turn (<see cref="MirrorZones"/>): a zone in the original part stays and gets a copy at its
    /// turned place, a zone in the copy's part goes; made inside the mirror's edit, it is one step with it: one Undo gives the map
    /// and the environment back to the byte.
    /// </summary>
    [Fact]
    public void TheZonesFollowAHalfTurnInOneStep()
    {
        if (!MatchKit.Available) return;
        using var spawnKind = EditObjectKinds.Register(Sadk.Engine.Mods.RegistrySet.Current.For("test"), new SpawnPointEditKind());
        var s = EditorSession.Open(MatchKit.Catalog(), MatchKit.Registry, MatchKit.Map("MP_2P_steinfjord"));
        var map = s.World.System<MapSystem>();
        var g = new Core.Game.Rendering.MapGeometry(s.Opened, (1.2f, 0.01f, 1.04f));
        var plan = new MirrorPlan(map.Width, map.Height, map.Height % 2 == 0 ? MirrorPreset.HalfTurn : MirrorPreset.TopBottom);
        var start = s.Edit.StartPositions[0];
        plan.Original = plan.PartOf(start);
        var copies = plan.Make(map.VertexWidth, map.VertexHeight);
        var copy = copies[0];
        var inCopy = copy.Cells.First(c => plan.PartOf(c.Target) == copy.Part).Target;
        (float X, float Z) At(MapPos c) => ZoneSpace.FromVertex(g, c.SampleVertex.X + 0.5f * (c.SampleVertex.Y & 1), c.SampleVertex.Y);
        var env = new Sadk.Formats.Settings.EnvData();
        var (ox, oz) = At(start);
        var (cx, cz) = At(inCopy);
        env.Spheres.Add(new Sadk.Formats.Settings.EnvSphere(ox, oz, 10, 20, new Sadk.Formats.Settings.EnvData()));
        env.Spheres.Add(new Sadk.Formats.Settings.EnvSphere(cx, cz, 5, 9, new Sadk.Formats.Settings.EnvData()));
        var state = s.StartEnvironment(env, own: true);
        var zonesBefore = state.FileBytes();
        var worldBefore = Export(s.World);

        s.Edit.Begin("mirror");
        MirrorApply.Run(s.Edit, copies, new PasteOptions(), new MirrorRows());
        Assert.True(MirrorZones.Run(state, g, map.Width, map.Height, copies, (c, x, y) => plan.TargetOf(c.Part, x, y)));
        s.History.Add(s.Edit.End());

        var zones = state.Env.Spheres;
        Assert.Equal(2, zones.Count);
        Assert.Equal((ox, oz), (zones[0].CentreX, zones[0].CentreZ));
        var (vx, vy) = ZoneSpace.ToVertex(g, ox, oz);
        var (tx, ty) = plan.TargetOf(copy.Part, vx, vy);
        var (ex, ez) = ZoneSpace.FromVertex(g, (float)tx, (float)ty);
        Assert.Equal(ex, zones[1].CentreX, 3);
        Assert.Equal(ez, zones[1].CentreZ, 3);
        Assert.Equal((10f, 20f), (zones[1].Inner, zones[1].Outer));
        // the turned centre lies on the start position's copy
        Assert.Equal(plan.TargetOf(copy.Part, start), MirrorZones.CellAt(tx, ty, map.Width, map.Height));

        var undone = s.History.UndoEntry();
        Assert.NotNull(undone?.Record);
        Assert.NotNull(undone?.Step);
        Assert.Equal(zonesBefore, state.FileBytes());
        Assert.Equal(worldBefore, Export(s.World));
    }

    /// <summary>
    /// The quarters turned on a four-player map, cut upright or tilted: the opposite quarter is the exact half turn, the two beside it resampled; one start
    /// position per quarter; undone to the byte.
    /// </summary>
    [Theory]
    [InlineData(0)]
    [InlineData(30)]
    [InlineData(60)]
    public void QuartersTurnedAreCopiedAndUndone(int angle)
    {
        if (!MatchKit.Available) return;
        using var spawnKind = EditObjectKinds.Register(Sadk.Engine.Mods.RegistrySet.Current.For("test"), new SpawnPointEditKind());
        var world = Open("MP_4P_icicles");
        var map = world.System<MapSystem>();
        var edit = new MapEditing(world);
        var plan = new MirrorPlan(map.Width, map.Height, new MirrorSymmetry(4, true, angle));
        var starts = edit.StartPositions.ToList();
        plan.Original = plan.PartOf(starts[0]);
        var before = Export(world);
        var copies = plan.Make(map.VertexWidth, map.VertexHeight);
        var originals = starts.Where(s => plan.PartOf(s) == plan.Original).ToList();
        for (int j = 0; j < copies.Count; j++) copies[j].Numbers = Enumerable.Range(originals.Count * (j + 1) + 1, originals.Count).ToList();
        var rows = new MirrorRows();
        for (int i = 0, n = 1; i < starts.Count; i++)
            if (plan.PartOf(starts[i]) == plan.Original) rows.Kept[i] = n++;

        edit.Begin("mirror");
        MirrorApply.Run(edit, copies, new PasteOptions(), rows);
        var record = edit.End();
        Assert.Equal(4 * originals.Count, edit.StartPositions.Count);
        Assert.Equal(4, edit.StartPositions.Select(plan.PartOf).Distinct().Count());
        var opposite = copies.Single(c => plan.ExactTo(c.Part) is not null);
        foreach (var (t, s) in opposite.Vertices) Assert.Equal(map.HeightAt(t), map.HeightAt(s));

        edit.Undo(record);
        Assert.Equal(before, Export(world));
        Assert.Equal(starts, edit.StartPositions);
    }

    /// <summary>
    /// Left and right on a map with harbours and routes: the harbours of the original half stand at their mirrored places in the
    /// copy, turned to a facing whose exits land where the mirrored ones do, or are listed; the copied routes join copied harbours;
    /// undone to the byte.
    /// </summary>
    [Fact]
    public void HarboursAndRoutesAreMirrored()
    {
        if (!MatchKit.Available) return;
        using var spawnKind = EditObjectKinds.Register(Sadk.Engine.Mods.RegistrySet.Current.For("test"), new SpawnPointEditKind());
        var world = Open("MP_6P_ship_ahoi");
        var map = world.System<MapSystem>();
        var navy = world.System<NavySystem>();
        var edit = new MapEditing(world);
        var plan = new MirrorPlan(map.Width, map.Height, MirrorPreset.LeftRight);
        // the continents are derived and kept by no edit (ShapingState.EnsureContinents): computed before both exports
        map.RebuildContinents();
        var before = Export(world);
        int inSource = navy.Harbours.Count(h => plan.PartOf(h.Cell) == 0);
        int inOther = navy.Harbours.Count(h => plan.PartOf(h.Cell) < 0);
        Assert.True(inSource > 0);
        var copies = plan.Make(map.VertexWidth, map.VertexHeight);

        edit.Begin("mirror");
        var report = MirrorApply.Run(edit, copies, new PasteOptions(), new MirrorRows { Starts = false });
        var record = edit.End();
        int leftOut = report.LeftOut.Count(l => l.Text.EndsWith(".harbour"));
        output.WriteLine($"harbours in the source {inSource}, left out {leftOut}; routes {navy.Routes.Count}; notes: {string.Join(", ", report.LeftOut)}");
        Assert.Equal(inSource + inOther + inSource - leftOut, navy.Harbours.Count);
        Assert.True(leftOut < inSource, "most harbours fit their mirrored place");
        var m = plan.ExactTo(1)!.Value;
        foreach (var h in navy.Harbours.Where(h => plan.PartOf(h.Cell) == 1))
            Assert.Contains(navy.Harbours, o => plan.PartOf(o.Cell) == 0 && m.Apply(o.Cell) == h.Cell);
        foreach (var r in navy.Routes)
        {
            Assert.True(r.Linked);
            var a = navy.HarbourById(r.HarbourA)!;
            var b = navy.HarbourById(r.HarbourB)!;
            Assert.True(plan.PartOf(a.Cell) == plan.PartOf(b.Cell) || plan.PartOf(a.Cell) < 0 || plan.PartOf(b.Cell) < 0);
        }

        edit.Undo(record);
        map.RebuildContinents();
        Assert.Equal(before, Export(world));
    }

    /// <summary>
    /// A mirrored harbour faces the mirrored way (the maintainer's tester, 2026-12-12): across the upright line east and west change
    /// places, across the level one north and south, and a half turn does both.
    /// </summary>
    [Theory]
    [InlineData(MirrorPreset.LeftRight)]
    [InlineData(MirrorPreset.TopBottom)]
    [InlineData(MirrorPreset.HalfTurn)]
    public void AMirroredHarbourFacesTheMirroredWay(MirrorPreset preset)
    {
        if (!MatchKit.Available) return;
        using var spawnKind = EditObjectKinds.Register(Sadk.Engine.Mods.RegistrySet.Current.For("test"), new SpawnPointEditKind());
        var world = Open("MP_6P_ship_ahoi");
        var map = world.System<MapSystem>();
        var navy = world.System<NavySystem>();
        var edit = new MapEditing(world);
        var plan = new MirrorPlan(map.Width, map.Height, preset);
        map.RebuildContinents();
        var source = navy.Harbours.Where(h => plan.PartOf(h.Cell) == 0).Select(h => (h.Cell, Name: h.Type!.As<HarbourDef>().Name)).ToList();
        var copies = plan.Make(map.VertexWidth, map.VertexHeight);
        edit.Begin("mirror");
        MirrorApply.Run(edit, copies, new PasteOptions(), new MirrorRows { Starts = false });
        edit.End();
        string Turned(string name)
        {
            var words = name.Split(' ').Select(w => preset switch
            {
                MirrorPreset.LeftRight => w switch { "east" => "west", "west" => "east", _ => w },
                MirrorPreset.TopBottom => w switch { "north" => "south", "south" => "north", _ => w },
                _ => w switch { "east" => "west", "west" => "east", "north" => "south", "south" => "north", _ => w },
            });
            return string.Join(' ', words);
        }
        int made = 0;
        foreach (var (cell, name) in source)
        {
            var to = copies[0].Forward(cell);
            if (navy.Harbours.FirstOrDefault(h => h.Cell == to) is not { } copy) continue;
            made++;
            output.WriteLine($"{preset} {cell} {name} -> {to} {copy.Type!.As<HarbourDef>().Name}");
            Assert.Equal(Turned(name), copy.Type!.As<HarbourDef>().Name);
        }
        Assert.True(made > 0);
    }

    /// <summary>
    /// A part turned over from left to right and put back: the rows of the centre row's kind land on the rectangle, the others one
    /// cell aside, every height at its turned place; from top to bottom with an odd number of rows it lands on the rectangle; the
    /// turn undoes to the byte.
    /// </summary>
    [Fact]
    public void APartIsTurnedOver()
    {
        var turn = new PartTurn { From = new MapPos(10, 10), To = new MapPos(20, 18), FlipX = true };
        var centre = turn.Centre;
        foreach (var t in new[] { new MapPos(10, 12), new MapPos(20, 13), new MapPos(15, 11) })
        {
            var landed = turn.Map.Apply(t);
            Assert.Equal(t.Y, landed.Y);
            int aside = (t.Y & 1) == (centre.Y & 1) ? 0 : (centre.Y & 1) == 0 ? -1 : 1;
            Assert.Equal(2 * centre.X - t.X + aside, landed.X);
        }
        turn.FlipX = false;
        turn.FlipY = true;
        Assert.True(turn.Landing(100, 100).ToHashSet().SetEquals(
            Enumerable.Range(10, 11).SelectMany(x => Enumerable.Range(10, 9).Select(y => new MapPos(x, y)))));

        if (!MatchKit.Available) return;
        using var spawnKind = EditObjectKinds.Register(Sadk.Engine.Mods.RegistrySet.Current.For("test"), new SpawnPointEditKind());
        var world = Open("MP_2P_steinfjord");
        var map = world.System<MapSystem>();
        var edit = new MapEditing(world);
        var before = Export(world);
        turn = new PartTurn { From = new MapPos(20, 20), To = new MapPos(40, 36), FlipX = true, FlipY = true };
        var heights = map.Heights.ToArray();
        var copy = turn.Make(map.Width, map.Height, map.VertexWidth, map.VertexHeight, edit.StartPositions);
        var rows = new MirrorRows();
        PartTurn.KeepOrder(rows, edit.StartPositions.Count);
        edit.Begin("turn");
        MirrorApply.Run(edit, [copy], new PasteOptions(), rows);
        var record = edit.End();
        foreach (var (t, s) in copy.Vertices) Assert.Equal(heights[s.Y * map.VertexWidth + s.X], map.HeightAt(t));
        edit.Undo(record);
        Assert.Equal(before, Export(world));
    }

    // every symmetry the tool offers
    static IEnumerable<MirrorSymmetry> Symmetries() =>
        MirrorSymmetry.PartCounts.SelectMany(n => new[] { false, true }.SelectMany(turned =>
            MirrorSymmetry.Angles(n, turned).Select(angle => new MirrorSymmetry(n, turned, angle))));

    /// <summary>
    /// With Replace what is there on (Copy's switch, which Mirror shares the options of), every symmetry's copies replace what
    /// their parts hold and nothing else (the maintainer's tester, 2026-12-11: "removes everything, always on the axis"): the
    /// original and the cells in no part keep their deposits, resources and doodads, a copy's part keeps nothing its source
    /// lacks, whatever the sign of a type's id. Undone to the byte.
    /// </summary>
    [Fact]
    public void TheCopiesReplaceTheirPartsAlone()
    {
        if (!MatchKit.Available) return;
        using var spawnKind = EditObjectKinds.Register(Sadk.Engine.Mods.RegistrySet.Current.For("test"), new SpawnPointEditKind());
        var world = Open("MP_4P_icicles");
        var map = world.System<MapSystem>();
        var resources = world.System<ResourceSystem>();
        var doodads = world.System<DoodadSystem>();
        var edit = new MapEditing(world);
        var before = Export(world);
        Dictionary<MapPos, (string? Deposit, CellResource Resource)> Cells() =>
            Enumerable.Range(0, map.Width * map.Height).Select(i => new MapPos(i % map.Width, i / map.Width)).ToDictionary(c => c, c => (resources.DepositAt(c)?.Type?.Key, map.ResourceAt(c)));
        Dictionary<FinePos, string> Doodads() =>
            Enum.GetValues<DoodadClass>().SelectMany(doodads.Of).DistinctBy(d => d.FinePos).ToDictionary(d => d.FinePos, d => doodads.FindAt(d.FinePos)!.Type!.Key);
        var cellsBefore = Cells();
        // a cell that turns to water or shore, or back, is emptied (MapModifier's passes S 0067b390, S 0067b820), beside a copy too
        uint Wet(MapPos c) => map.GridStateAt(c) & (GridBits.Water | GridBits.Shore);
        var wetBefore = cellsBefore.Keys.ToDictionary(c => c, Wet);
        var doodadsBefore = Doodads();
        Assert.Contains(cellsBefore.Values, c => c.Resource.Type < -1);
        foreach (var symmetry in Symmetries())
        {
            var plan = new MirrorPlan(map.Width, map.Height, symmetry);
            var copies = plan.Make(map.VertexWidth, map.VertexHeight);
            var cellSource = copies.SelectMany(c => c.Cells).ToDictionary(p => p.Target, p => p.Source);
            var vertexSource = copies.SelectMany(c => c.Vertices).ToDictionary(p => p.Target, p => p.Source);
            edit.Begin("mirror");
            MirrorApply.Run(edit, copies, new PasteOptions { Replace = true }, new MirrorRows { Starts = false, Harbours = false });
            var record = edit.End();
            foreach (var (c, now) in Cells())
            {
                if (!cellSource.TryGetValue(c, out var s))
                {
                    Assert.True(now == cellsBefore[c] || Wet(c) != wetBefore[c], $"{symmetry}: {c} is no copy's and changed from {cellsBefore[c]} to {now}");
                    continue;
                }
                var from = cellsBefore[s];
                Assert.True(now.Deposit is null || now.Deposit == from.Deposit, $"{symmetry}: {c} holds {now.Deposit}, its source {s} {from.Deposit}");
                Assert.True(now.Resource.Type == -1 || now.Resource == from.Resource, $"{symmetry}: {c} holds {now.Resource}, its source {s} {from.Resource}");
            }
            var left = Doodads();
            // what the copies bring: each source doodad at its place, a blocking one on its cell's sample vertex (DoodadSystem.Add)
            var brought = vertexSource.Where(p => doodadsBefore.ContainsKey(p.Value)).Select(p => (p.Key, Type: doodadsBefore[p.Value]))
                .Select(p => (MatchKit.Registry.Get(BaseKinds.Doodad, p.Type).As<DoodadDef>().Blocking
                    ? HexGrid.NearestCell(p.Key, map.Width, map.Height).SampleVertex : p.Key, p.Type)).ToHashSet();
            foreach (var (v, key) in left)
                Assert.True(brought.Contains((v, key)) || !vertexSource.ContainsKey(v) && doodadsBefore.GetValueOrDefault(v) == key,
                    $"{symmetry}: the doodad {key} at {v} is neither its source's nor was there");
            // only the rule of a deposit drawn on a doodad's vertex takes one off outside the copies (DoodadSystem.ShouldBeRemoved)
            Assert.True(doodadsBefore.Keys.Count(v => !vertexSource.ContainsKey(v) && !left.ContainsKey(v)) <= 3, $"{symmetry}: the original lost doodads");
            edit.Undo(record);
            Assert.Equal(before, Export(world));
        }
    }

    /// <summary>
    /// The symmetries offered: two parts mirrored or turned at six angles, three turned at four, four at three either way, five
    /// turned at four (four and five turned the only ones not exact), six at two either way; the presets are among them, each
    /// found again from its symmetry; the nearest symmetry turns three or five parts mirrored into turned, an angle not offered
    /// into the first and a number of parts not offered into two.
    /// </summary>
    [Fact]
    public void TheSymmetriesOffered()
    {
        var all = Symmetries().ToList();
        Assert.Equal(6 + 6 + 4 + 3 + 3 + 4 + 2 + 2, all.Count);
        Assert.All(all, s => Assert.True(s.IsValid));
        Assert.Equal([new(4, true, 0), new(4, true, 30), new(4, true, 60), new(5, true, 0), new(5, true, 30), new(5, true, 60),
            new MirrorSymmetry(5, true, 90)], all.Where(s => !s.Exact));
        Assert.Equal([new MirrorSymmetry(2, false, 30)], all.Where(s => s.KeepsSpots));
        foreach (var preset in Presets)
        {
            Assert.Equal(preset, MirrorSymmetry.Of(preset).Preset);
            Assert.Equal(preset, MirrorSymmetry.Of(preset, across: true).Preset);
            Assert.Equal(MirrorFits.IsTilted(preset), MirrorSymmetry.Of(preset).AboutACell);
        }
        Assert.Equal(new MirrorSymmetry(2, true, 90), MirrorSymmetry.Of(MirrorPreset.HalfTurn, across: true));
        Assert.Equal(new MirrorSymmetry(3, true, 30), MirrorSymmetry.Nearest(3, false, 30));
        Assert.Equal(new MirrorSymmetry(4, true, 60), MirrorSymmetry.Nearest(4, true, 60));
        Assert.Equal(new MirrorSymmetry(4, true, 0), MirrorSymmetry.Nearest(4, true, 90));
        Assert.Equal(new MirrorSymmetry(5, true, 30), MirrorSymmetry.Nearest(5, false, 30));
        Assert.Equal(new MirrorSymmetry(2, false, 0), MirrorSymmetry.Nearest(7, false, 0));
        Assert.False(new MirrorSymmetry(3, false, 0).IsValid);
        Assert.Throws<ArgumentException>(() => new MirrorPlan(40, 31, new MirrorSymmetry(6, false, 60)));
    }

    /// <summary>
    /// Every symmetry about a cell is the grid's own move, on every original part: a copy's cell takes its values from a cell of the
    /// original part that lands on it again; neighbours land on neighbours, a step in one direction on a step in one direction,
    /// turned by the same amount for every direction when the copies are turned, and taken the other way round when the part's
    /// copy is a mirror image (the odd parts of a mirrored symmetry); a vertex's source lies in the original part. The half
    /// turn cut along the line 60° from upright (the four-player map "Vier feine Feen" the maintainer's tester sent, 2026-12-11)
    /// turns every step by three directions.
    /// </summary>
    [Theory]
    [InlineData(40, 31)]
    [InlineData(118, 118)]
    public void EverySymmetryAboutACellKeepsTheLattice(int width, int height)
    {
        foreach (var symmetry in Symmetries().Where(s => s.AboutACell))
            for (int original = 0; original < symmetry.Parts; original++)
            {
                var plan = new MirrorPlan(width, height, symmetry) { Original = original };
                Assert.Equal(MirrorFits.Middle(width, height), LatticeMap.Cell(plan.Fit.C / 2, plan.Fit.D / 2));
                int partnered = 0;
                for (int y = 0; y < height; y++)
                    for (int x = 0; x < width; x++)
                    {
                        var c = new MapPos(x, y);
                        int part = plan.PartOf(c);
                        if (part < 0 || part == plan.Original) continue;
                        var s = plan.SourceOf(part, c);
                        Assert.Equal(c, plan.TargetOf(part, s));
                        if (s.X >= 0 && s.Y >= 0 && s.X < width && s.Y < height)
                        {
                            Assert.Equal(plan.Original, plan.PartOf(s));
                            partnered++;
                        }
                        if ((x + 3 * y) % 7 != 0) continue;
                        // the steps from the source land on the steps from the cell, the directions turned or taken the other way
                        int? turn = null, mirror = null;
                        for (int d = 0; d < 6; d++)
                        {
                            var landed = plan.TargetOf(part, HexGrid.Step(s, d));
                            Assert.Equal(1, HexGrid.Distance(c, landed));
                            int to = HexGrid.DirectionTo(c, landed);
                            turn ??= (to - d + 6) % 6;
                            mirror ??= (to + d) % 6;
                            bool flipped = !symmetry.Turned && (part - plan.Original) % 2 != 0;
                            if (flipped) Assert.Equal(mirror, (to + d) % 6);
                            else Assert.Equal(turn, (to - d + 6) % 6);
                        }
                        if (symmetry == new MirrorSymmetry(2, true, 60)) Assert.Equal(3, turn);
                    }
                for (int y = 0; y < 4 * height + 1; y += 5)
                    for (int x = 0; x < 4 * width + 1; x += 3)
                    {
                        var v = new FinePos(x, y);
                        int part = plan.PartOf(v);
                        if (part < 0 || part == plan.Original) continue;
                        var source = plan.SourceOf(part, v);
                        Assert.Equal(1, HexGrid.Distance(plan.SourceOf(part, HexGrid.Step(v, 0)), source));
                        if (source.X >= 0 && source.Y >= 0 && source.X <= 4 * width && source.Y <= 4 * height)
                            Assert.Equal(plan.Original, plan.PartOf(source));
                    }
                // a part's share of the map: the corners a turn by 120° or 60° does not reach have no partner
                Assert.True(partnered > width * height / (symmetry.Parts == 2 ? 4 : 10), $"{symmetry} {original}: {partnered}");
            }
    }

    /// <summary>
    /// Four parts turned with tilted cuts (the maintainer's tester, 2026-12-11) on square and oblong maps: every cell has a
    /// partner up to the map's rim, whose place is the cell again within the resampling, in the original but for the cells along
    /// the cuts; the opposite part is the exact half turn; the parts are of one size.
    /// </summary>
    [Theory]
    [InlineData(30, 110, 110)]
    [InlineData(60, 110, 110)]
    [InlineData(30, 96, 64)]
    [InlineData(60, 115, 115)]
    public void ATiltedQuarterTurnLandsPartOnPart(int angle, int width, int height)
    {
        for (int original = 0; original < 4; original++)
        {
            var plan = new MirrorPlan(width, height, new MirrorSymmetry(4, true, angle)) { Original = original };
            var copies = plan.Make(4 * width + 1, 4 * height + 1);
            int quarter = width * height / 4;
            foreach (var c in copies)
            {
                Assert.InRange(c.Cells.Count, quarter - width - height, quarter + width + height);
                int outside = c.Cells.Count(p => plan.PartOf(p.Source) != original);
                Assert.True(outside <= width + height, $"{original} {c.Part}: {outside} sources beside the original");
                foreach (var (t, s) in c.Cells)
                {
                    int off = HexGrid.Distance(plan.TargetOf(c.Part, s), t);
                    Assert.True(off <= (plan.ExactTo(c.Part) is null ? 2 : 0), $"{original} {c.Part}: {t} takes from {s}, which lands {off} away");
                }
            }
            Assert.Single(copies, c => plan.ExactTo(c.Part) is not null && c.Part == (original + 2) % 4);
        }
    }

    /// <summary>
    /// Five parts turned by 72° (the maintainer's tester, 2026-12-15): the turn the grid has not, in the plane itself. From every
    /// original part, each copy's cell takes a source in the original but for the cells along the cuts, whose place turned is the
    /// cell again within the resampling, at the same distance from the centre (no stretching); every cell of a copy within the
    /// circle the map holds round the centre gets a source; the five parts are of about one size there.
    /// </summary>
    [Theory]
    [InlineData(0, 110, 110)]
    [InlineData(30, 110, 110)]
    [InlineData(90, 115, 115)]
    [InlineData(60, 96, 64)]
    public void AFiveFoldTurnLandsPartOnPart(int angle, int width, int height)
    {
        double rowStep = Math.Sqrt(3) / 2;
        for (int original = 0; original < 5; original++)
        {
            var plan = new MirrorPlan(width, height, new MirrorSymmetry(5, true, angle)) { Original = original };
            Assert.False(plan.Symmetry.Exact);
            // a cell's distance from the centre in the plane (columns, rows times √3/2)
            double cx = plan.Fit.C / 4.0, cy = plan.Fit.D / 2.0 * rowStep;
            double Radius(MapPos c)
            {
                var (x, y) = LatticeMap.Half(c);
                return Math.Sqrt(Math.Pow(x / 2.0 - cx, 2) + Math.Pow(y * rowStep - cy, 2));
            }
            double inner = Math.Min(Math.Min(cx, 4.0 * (width - 1) - cx), Math.Min(cy, 4.0 * (height - 1) * rowStep - cy)) - 4;
            var copies = plan.Make(4 * width + 1, 4 * height + 1);
            Assert.Equal(4, copies.Count);
            var inside = new int[5];
            for (int y = 0; y < height; y++)
                for (int x = 0; x < width; x++)
                    if (Radius(new MapPos(x, y)) < inner) inside[plan.PartOf(new MapPos(x, y))]++;
            Assert.True(inside.Max() - inside.Min() <= inside.Max() / 10 + 4, $"{original}: {string.Join(",", inside)}");
            foreach (var c in copies)
            {
                Assert.Null(plan.ExactTo(c.Part));
                int outside = c.Cells.Count(p => plan.PartOf(p.Source) != original);
                Assert.True(outside <= width + height, $"{original} {c.Part}: {outside} sources beside the original");
                foreach (var (t, s) in c.Cells)
                {
                    int off = HexGrid.Distance(plan.TargetOf(c.Part, s), t);
                    Assert.True(off <= 1, $"{original} {c.Part}: {t} takes from {s}, which lands {off} away");
                    Assert.True(Math.Abs(Radius(t) - Radius(s)) <= 4.5, $"{original} {c.Part}: {t} and {s} lie at other distances");
                }
                var sourced = c.Cells.Select(p => p.Target).ToHashSet();
                for (int y = 0; y < height; y++)
                    for (int x = 0; x < width; x++)
                    {
                        var cell = new MapPos(x, y);
                        if (plan.PartOf(cell) == c.Part && Radius(cell) < inner) Assert.Contains(cell, sourced);
                    }
            }
        }
    }

    /// <summary>
    /// Five parts turned on a real map: one start position per part, as many as the original part holds times five; undone to the
    /// byte.
    /// </summary>
    [Theory]
    [InlineData(0)]
    [InlineData(90)]
    public void FivePartsTurnedAreCopiedAndUndone(int angle)
    {
        if (!MatchKit.Available) return;
        using var spawnKind = EditObjectKinds.Register(Sadk.Engine.Mods.RegistrySet.Current.For("test"), new SpawnPointEditKind());
        var world = Open("MP_4P_icicles");
        var map = world.System<MapSystem>();
        var edit = new MapEditing(world);
        var plan = new MirrorPlan(map.Width, map.Height, new MirrorSymmetry(5, true, angle));
        var starts = edit.StartPositions.ToList();
        plan.Original = plan.PartOf(starts[0]);
        var before = Export(world);
        var copies = plan.Make(map.VertexWidth, map.VertexHeight);
        var originals = starts.Where(s => plan.PartOf(s) == plan.Original).ToList();
        for (int j = 0; j < copies.Count; j++) copies[j].Numbers = Enumerable.Range(originals.Count * (j + 1) + 1, originals.Count).ToList();
        var rows = new MirrorRows();
        for (int i = 0, n = 1; i < starts.Count; i++)
            if (plan.PartOf(starts[i]) == plan.Original) rows.Kept[i] = n++;

        edit.Begin("mirror");
        MirrorApply.Run(edit, copies, new PasteOptions(), rows);
        var record = edit.End();
        Assert.Equal(5 * originals.Count, edit.StartPositions.Count);
        Assert.Equal(5, edit.StartPositions.Select(plan.PartOf).Distinct().Count());

        edit.Undo(record);
        Assert.Equal(before, Export(world));
        Assert.Equal(starts, edit.StartPositions);
    }

    /// <summary>
    /// The parts of every symmetry split the map: every place lies in one part or, with two parts mirrored, on the line (with two
    /// parts turned, at the centre); with more than two parts in a part; the copies switched on write their parts only.
    /// </summary>
    [Fact]
    public void ThePartsOfEverySymmetrySplitTheMap()
    {
        foreach (var symmetry in Symmetries())
            for (int original = 0; original < symmetry.Parts; original += symmetry.Parts - 1)
            {
                var plan = new MirrorPlan(40, 31, symmetry) { Original = original };
                var copies = plan.Make(4 * 40 + 1, 4 * 31 + 1);
                Assert.Equal(symmetry.Parts - 1, copies.Count);
                foreach (var c in copies)
                {
                    Assert.All(c.Cells, p => Assert.Equal(c.Part, plan.PartOf(p.Target)));
                    Assert.All(c.Vertices, p => Assert.Equal(c.Part, plan.PartOf(p.Target)));
                    Assert.True(c.Cells.Count > 40, $"{symmetry} {original} {c.Part}: {c.Cells.Count}");
                }
                int lines = 0;
                var counts = new int[symmetry.Parts];
                for (int y = 0; y < 31; y++)
                    for (int x = 0; x < 40; x++)
                        if (plan.PartOf(new MapPos(x, y)) is var k and >= 0) counts[k]++;
                        else lines++;
                if (symmetry.Parts > 2) Assert.Equal(0, lines);
                else if (symmetry.Turned) Assert.InRange(lines, 0, 1);
                Assert.All(counts, n => Assert.True(n > 0, $"{symmetry}: {string.Join(",", counts)}"));
            }
    }
}
