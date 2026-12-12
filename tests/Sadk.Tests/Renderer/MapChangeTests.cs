using System.Numerics;
using Core.Game.Entities;
using Core.Game.Map;
using Core.Game.Rendering.Borders;
using Core.Game.Rendering.Terrain;
using Core.Game.Village;
using Sadk.Engine.Content;
using Sadk.Engine.Simulation;
using Sadk.Formats.Map;
using Sadk.Formats.Settings;
using Sadk.Session;
using Sadk.Tests.Base;
using Sadk.Tests.Simulation;
using static Sadk.Tests.Base.PropertiesHarness;
using Cell = Sadk.Formats.Map.Cell;

namespace Sadk.Tests.Renderer;

/// <summary>
/// The renderer following the world's map changes (docs/remake/renderer.md §10.1, §10.2, §15.2): a height change patched into
/// the surface and the baked normals equals a surface and a bake made from the new heights; a placement's levelling
/// rebuilds exactly the terrain blocks whose geometry changed; the territory border posts follow the original's rule.
/// </summary>
public class MapChangeTests
{
    readonly Xunit.Abstractions.ITestOutputHelper output;
    public MapChangeTests(Xunit.Abstractions.ITestOutputHelper output) => this.output = output;

    static readonly (float X, float H, float Z) Scaling = (1.5f, 0.001f, 1.2990375f);

    static S2mMap Map(int w, int h, Func<int, int, int> height)
    {
        var m = new S2mMap { Width = w, Height = h, VertexWidth = 4 * w + 1, VertexHeight = 4 * h + 1 };
        m.Heights = new int[m.VertexWidth * m.VertexHeight];
        for (int vy = 0; vy < m.VertexHeight; vy++)
            for (int vx = 0; vx < m.VertexWidth; vx++) m.Heights[vy * m.VertexWidth + vx] = height(vx, vy);
        m.Patterns = Enumerable.Repeat(1, w * h).ToArray();
        return m;
    }

    static int Hills(int vx, int vy) => (int)(2000 * MathF.Sin(vx * 0.37f) * MathF.Cos(vy * 0.23f)) + (vx % 7 == 0 ? 1500 : 0);

    /// <summary>
    /// The baked normal texture stays within <see cref="TerrainLayer.MaxNormalTextureSize"/> on every map size (the maintainer,
    /// 2026-12-12: maximum-size maps): the shipped sizes keep 4 texels per step, 512 × 512 has 3, 768 × 768 2 and
    /// 1024 × 1024 1, its texture well within Godot's image limit.
    /// </summary>
    [Fact]
    public void TheNormalTextureFitsEveryMapSize()
    {
        foreach (var (cells, perStep) in new[] { (64, 4), (130, 4), (511, 4), (512, 3), (768, 2), (1024, 1) })
        {
            var surface = new TerrainSurface(Map(cells, cells, (_, _) => 0), Scaling);
            Assert.Equal(perStep, TerrainLayer.NormalTexelsFor(surface));
            var (w, h) = surface.NormalTextureSize(perStep);
            Assert.InRange(Math.Max(w, h), 1, TerrainLayer.MaxNormalTextureSize);
            output.WriteLine($"{cells} × {cells}: {perStep} texels per step, {w} × {h}, {(long)w * h * 2 * 4 / 3 / (1 << 20)} MB with mipmaps");
        }
    }

    [Fact]
    public void ANormalPatchEqualsABakeOfTheNewHeights()
    {
        var before = Map(10, 10, Hills);
        var surface = new TerrainSurface(before, Scaling);
        var (w, h, texels) = surface.BakeNormals(TerrainLayer.NormalTexelsPerStep);
        // a building plot levelled to one height, as the placement does, and a raised corner elsewhere
        var after = Map(10, 10, Hills);
        (int x0, int y0, int x1, int y1) plot = (12, 14, 21, 22);
        for (int vy = plot.y0; vy <= plot.y1; vy++)
            for (int vx = plot.x0; vx <= plot.x1; vx++) after.Heights[vy * after.VertexWidth + vx] = 700;
        Array.Copy(after.Heights, before.Heights, after.Heights.Length);
        var changed = surface.UpdateHeights(before.Heights, plot.x0, plot.y0, plot.x1, plot.y1);
        var t = surface.NormalTexels(TerrainLayer.NormalTexelsPerStep, changed.X0, changed.Y0, changed.X1, changed.Y1);
        surface.BakeNormals(TerrainLayer.NormalTexelsPerStep, texels, t.I0, t.J0, t.I1, t.J1);

        var fresh = new TerrainSurface(after, Scaling);
        var (fw, fh, expected) = fresh.BakeNormals(TerrainLayer.NormalTexelsPerStep);
        Assert.Equal((fw, fh), (w, h));
        Assert.Equal(expected, texels);
        // the patch covered only part of the texture
        Assert.True((t.I1 - t.I0 + 1) * (t.J1 - t.J0 + 1) < w * h / 2);
        // the surface itself: heights and normals of both looks everywhere
        var rng = new Random(3);
        for (int k = 0; k < 3000; k++)
        {
            var p = new Vector2((float)rng.NextDouble() * (surface.VertexWidth - 1), (float)rng.NextDouble() * (surface.VertexHeight - 1));
            foreach (var mode in new[] { SurfaceMode.Flat, SurfaceMode.Smooth })
            {
                var a = surface.At(p, mode);
                var b = fresh.At(p, mode);
                Assert.Equal(b.Height, a.Height);
                Assert.Equal(b.Normal, a.Normal);
            }
        }
    }

    [Fact]
    public void TheBorderPostsAreTheOwnedCellsWithTheBorderBitInLandAndWaterLists()
    {
        var m = new S2mMap { Width = 4, Height = 3, VertexWidth = 17, VertexHeight = 13 };
        m.Territory = new[] { -1, 0, 0, 1, 0, 0, 0, 1, -1, 2, 1, 1 };
        m.GridStates = new uint[12];
        m.GridStates[1] = GridBits.Border;                         // owner 0, land
        m.GridStates[2] = GridBits.Border | GridBits.Water;        // owner 0, water
        m.GridStates[0] = GridBits.Border;                         // no owner: no post
        m.GridStates[5] = GridBits.Water;                          // owned, not a border cell: no post
        m.GridStates[9] = GridBits.Border | GridBits.Blocked;      // owner 2, land
        m.GridStates[11] = GridBits.Border | GridBits.Water;       // owner 1, water
        var all = TerritoryBorders.Points(m, GridRect.All(4, 3)).ToList();
        Assert.Equal(new[]
        {
            new BorderPoint(1, 0, 0, false), new BorderPoint(2, 0, 0, true), new BorderPoint(1, 2, 2, false), new BorderPoint(3, 2, 1, true),
        }, all);
        // a rectangle reaches only its cells, clamped to the map
        Assert.Equal(new[] { new BorderPoint(2, 0, 0, true) }, TerritoryBorders.Points(m, new GridRect(2, -3, 2, 1)).ToList());
    }

    // ── A world ─────────────────────────────────────────────────────────────────────────────────────────────────

    const int W = 24, H = 24;
    static readonly MapPos Start = new(8, 10);

    static PropertiesHarness Types()
    {
        var h = new PropertiesHarness();
        h.Create("plank", "gp_create", "00000301");
        h.Create("stone", "gp_create", "00000302");
        h.Create("bavarians", "tp_create", "00000101");
        h.Call("tp_setName", G("bavarians"), "Bavarian");
        h.Call("tp_addBonusResources", G("bavarians"), G("plank"), 2);
        h.Create("castle", "bp_create", "00000201");
        h.Call("bp_setSize", G("castle"), 4);
        h.Call("bp_setDepot", G("castle"), 1);
        h.Call("bp_setCasern", G("castle"), true);
        h.Call("bp_setTerritoryBuilding", G("castle"), true);
        h.Call("bp_setTerritoryRange", G("castle"), 9);
        h.Call("bp_setExploreRadius", G("castle"), 12);
        h.Call("bp_setWorkerLimit", G("castle"), 0);
        h.Call("bp_setConstructionTime", G("castle"), -1);
        h.Create("hall", "bp_create", "00000204");
        h.Call("bp_setSize", G("hall"), 4);
        foreach (var b in new[] { "castle", "hall" }) h.Call("tp_addBuilding", G("bavarians"), G(b));
        h.Registry.Freeze();
        return h;
    }

    static S2mMap Fixture(Func<int, int, int> height)
    {
        var m = new S2mMap { Width = W, Height = H, VertexWidth = 4 * W + 1, VertexHeight = 4 * H + 1, UidCounter = 1000, MinHeight = -100 };
        m.Heights = new int[m.VertexWidth * m.VertexHeight];
        for (int vy = 0; vy < m.VertexHeight; vy++)
            for (int vx = 0; vx < m.VertexWidth; vx++) m.Heights[vy * m.VertexWidth + vx] = height(vx, vy);
        m.Patterns = new int[W * H];
        m.GridStates = Enumerable.Repeat(GridBits.Buildable, W * H).ToArray();
        m.GroundResources = Enumerable.Repeat(new GroundResource(0, -1), W * H).ToArray();
        m.Territory = Enumerable.Repeat(-1, W * H).ToArray();
        m.Exploration = Enumerable.Range(0, 8).Select(_ => new byte[W * H]).ToArray();
        m.Continent = Enumerable.Repeat(-1, W * H).ToArray();
        m.Info.Name = "fixture";
        m.Info.Width = W;
        m.Info.Height = H;
        m.Info.StartPositions.Add(new Cell(Start.X, Start.Y));
        for (int i = 0; i < 8; i++) { m.Info.Players[i] = (-1, i, -1, 0); m.Info.PlayerNames[i] = "COMPUTER"; }
        m.Info.InitialGoods[0x101] = new List<(int, int)> { (0x301, 5), (0x302, 4) };
        return m;
    }

    static World Build(S2mMap map) =>
        new(MatchKit.Catalog(), new MatchSetup
        {
            Map = new MapRef("maps/fixture.sadkmap", ""), StartResources = 2,
            Slots = Enumerable.Range(0, 8).Select(i => i == 0 ? new MatchSlot(SlotKind.LocalHuman, 0x101, Name: "p0") : new MatchSlot(Colour: i)).ToArray(),
        }, new WorldInputs(Types().Registry, map));

    // gentle bumps: the placement levels them
    static int Bumps(int vx, int vy) => (int)(40 * MathF.Sin(vx * 0.5f) * MathF.Cos(vy * 0.4f));

    static S2mMap Copy(IMapView v) => new()
    {
        Width = v.Width, Height = v.Height, VertexWidth = v.VertexWidth, VertexHeight = v.VertexHeight,
        Heights = v.Heights.ToArray(), Patterns = Enumerable.Repeat(1, v.Width * v.Height).ToArray(),
        GridStates = v.GridStates.ToArray(), Territory = v.Territory.ToArray(),
    };

    static TerrainMesher Mesher(S2mMap m, TerrainSurface? surface = null) =>
        new(m, Scaling, TerrainMesher.BuildRecords(new (int, string?)[] { (1, "grass") }, new[] { new TerrainPattern { Name = "grass", Rank = 0 } }), surface);

    [Fact]
    public void APlacementRebuildsTheBlocksWhoseGeometryChangedAndNoOthers()
    {
        var world = Build(Fixture(Bumps));
        world.TakeEvents();
        var map = world.System<MapSystem>();
        var hall = (BuildingDef)world.Registry!.Get(BaseKinds.Building, "hall").Definition;
        var cell = HexGrid.Spiral(new MapPos(13, 13), 6).First(c => map.InMap(c) && map.Query.CanPlaceBuildingTypeAt(hall, c, 0));
        var shown = Copy(world.Map!);
        var chain = TerrainLodChain.For(TerrainDetail.Low, 50, Scaling.X, Scaling.Z);
        var surface = new TerrainSurface(shown, Scaling);
        var mesher = Mesher(shown, surface);
        var before = Enumerable.Range(0, mesher.Grid.Count).Select(b => mesher.BuildBlock(b, chain, 0)).ToList();

        Assert.True(world.Execute(new PlaceBuilding(0x204, cell.X, cell.Y), 0).Accepted);
        var changes = world.TakeEvents().OfType<MapChanged>().Where(e => e.Layer == MapLayer.Heights).ToList();
        Assert.NotEmpty(changes);
        // the relay: the world's heights over each rectangle into the shown map, the surface updated, the blocks it touches
        var dirty = new SortedSet<int>();
        foreach (var c in changes)
        {
            for (int vy = c.Rect.Y0; vy <= c.Rect.Y1; vy++)
                for (int vx = c.Rect.X0; vx <= c.Rect.X1; vx++)
                    shown.Heights[vy * shown.VertexWidth + vx] = world.Map!.Heights[vy * shown.VertexWidth + vx];
            var s = surface.UpdateHeights(shown.Heights, c.Rect.X0, c.Rect.Y0, c.Rect.X1, c.Rect.Y1);
            dirty.UnionWith(mesher.BlocksTouching(s.X0, s.Y0, s.X1, s.Y1));
        }
        Assert.Equal(world.Map!.Heights.ToArray(), shown.Heights);

        // the blocks as a mesher of the new heights builds them: those that differ are all rebuilt, the rebuilt ones match
        var fresh = Mesher(Copy(world.Map!));
        var changedBlocks = new SortedSet<int>();
        for (int b = 0; b < mesher.Grid.Count; b++)
        {
            var now = fresh.BuildBlock(b, chain, 0);
            if (!Same(before[b], now)) changedBlocks.Add(b);
            if (dirty.Contains(b)) Assert.True(Same(mesher.BuildBlock(b, chain, 0), now), $"block {b} rebuilt from the patched surface");
        }
        Assert.NotEmpty(changedBlocks);
        Assert.Subset(dirty, changedBlocks);
        // and no farther: the original's 16-vertex margin (one block) and the surface's reach (4 vertices) beyond the changed ones
        int cols = mesher.Grid.Columns;
        Assert.All(dirty, b => Assert.Contains(changedBlocks, c => Math.Abs(c % cols - b % cols) <= 2 && Math.Abs(c / cols - b / cols) <= 2));
    }

    static bool Same(TerrainBlockMesh a, TerrainBlockMesh b) =>
        a.Parts.Count == b.Parts.Count
        && a.Parts.Zip(b.Parts).All(p => p.First.Pos.SequenceEqual(p.Second.Pos) && p.First.Nrm.SequenceEqual(p.Second.Nrm));

    [Fact]
    public void TheStartCastlesBorderPostsAreItsTerritorysBorderCells()
    {
        var world = Build(Fixture((_, _) => 0));
        var map = world.System<MapSystem>();
        var posts = TerritoryBorders.Points(Copy(world.Map!), GridRect.All(W, H)).ToList();
        Assert.NotEmpty(posts);
        var expected = new List<BorderPoint>();
        for (int y = 0; y < H; y++)
            for (int x = 0; x < W; x++)
            {
                var c = new MapPos(x, y);
                if (map.IsTerritoryBorderCell(c)) expected.Add(new BorderPoint(x, y, world.Map!.Territory[y * W + x], false));
            }
        Assert.Equal(expected, posts);
        Assert.All(posts, p => Assert.Equal(0, p.Owner));
    }

    /// <summary>
    /// The start castle's levelling on MP_2P_steinfjord (the world's build) taken as a change of the shown map: the blocks it
    /// touches and what rebuilding them costs on the CPU at Low and at Very High (every touched block at the finest level, the
    /// worst case), with their regions merged, and the normal patch. Prints the numbers; checks the patch.
    /// </summary>
    /// <summary>
    /// Sowing on MP_2P_steinfjord (<c>Working::Update</c> S 0077ebf0 → <c>MapModifier::SetCellPattern</c> S 00674360, not
    /// deferred): the field's cell takes one of the type's underground patterns and the change is announced at once
    /// (<c>MapChanged(Patterns)</c> over that cell); the terrain gives the blocks holding the cell new pattern patches, a pattern
    /// new to the map its record, and those blocks then build as a mesher of the new patterns builds them, all others as before.
    /// </summary>
    [Heavy]
    [Fact]
    public void ASownFieldChangesItsCellsPatternAndTheTerrainRebuildsTheirBlocks()
    {
        if (!MatchKit.Available) return;
        var world = MatchKit.Build(MatchKit.Map("MP_2P_steinfjord"));
        world.TakeEvents();
        var resources = world.System<ResourceSystem>();
        var map = world.System<MapSystem>();
        var fieldType = world.Registry!.EntriesById(BaseKinds.Deposit)
            .First(e => e.Definition is DepositDef { UndergroundPatterns.Count: > 0 });
        var shown = CopyWithPatterns(world.Map!);
        // a pattern per pattern property, named after its id (the records of CTerrainPatternManager::Init S 006bb3a0)
        var ids = world.Registry.EntriesById(BaseKinds.Pattern).Where(e => e.OriginalId is not null).Select(e => e.OriginalId!.Value).ToList();
        var defs = ids.Select(id => new TerrainPattern { Name = $"p{id:x}", Rank = id & 0xff }).ToList();
        var records = TerrainMesher.BuildRecords(ids.Select(id => (id, (string?)$"p{id:x}")), defs);
        var mesher = new TerrainMesher(shown, Scaling, records);
        var chain = TerrainLodChain.For(TerrainDetail.Low, 50, Scaling.X, Scaling.Z);
        var before = Enumerable.Range(0, mesher.Grid.Count).Select(b => mesher.BuildBlock(b, chain, 0)).ToList();
        int recordsBefore = mesher.Records.Count;

        // sow fields next to the start castle until one changes its cell's pattern (the pick is a random draw)
        MapChanged? change = null;
        foreach (var cell in HexGrid.Spiral(new MapPos(46, 60), 6))
        {
            if (!map.InMap(cell) || map.ObjectAt(cell, CellLayer.Deposit).IsValid) continue;
            var field = resources.CreateDeposit(fieldType, cell, full: false);
            int old = map.PatternAt(cell);
            world.TakeEvents();
            resources.Sow(field);
            var events = world.TakeEvents();
            var patterns = events.OfType<MapChanged>().Where(e => e.Layer == MapLayer.Patterns).ToList();
            if (map.PatternAt(cell) == old)
            {
                Assert.Empty(patterns);
                continue;
            }
            change = Assert.Single(patterns);
            Assert.Equal(new GridRect(cell.X, cell.Y, cell.X, cell.Y), change.Rect);
            Assert.Contains(((DepositDef)fieldType.Definition!).UndergroundPatterns, r => r.Entry?.OriginalId == map.PatternAt(cell));
            output.WriteLine($"sown at {cell}: pattern {old:x} → {map.PatternAt(cell):x}");
            break;
        }
        Assert.NotNull(change);

        // the relay copies the patterns over the rectangle, the terrain rebuilds the blocks it names
        var r0 = change!.Rect;
        for (int y = r0.Y0; y <= r0.Y1; y++)
            for (int x = r0.X0; x <= r0.X1; x++) shown.Patterns[y * shown.Width + x] = world.Map!.Patterns[y * shown.Width + x];
        var dirty = mesher.PatternsChanged(r0.X0, r0.Y0, r0.X1, r0.Y1);
        Assert.InRange(dirty.Count, 1, 4);
        var fresh = new TerrainMesher(CopyWithPatterns(world.Map!), Scaling, records);
        var changedBlocks = new SortedSet<int>();
        for (int b = 0; b < mesher.Grid.Count; b++)
        {
            var now = fresh.BuildBlock(b, chain, 0);
            if (!SameParts(before[b], now)) changedBlocks.Add(b);
            Assert.True(SameParts(mesher.BuildBlock(b, chain, 0), now), $"block {b} as a mesher of the new patterns builds it");
        }
        Assert.NotEmpty(changedBlocks);
        Assert.Subset(new SortedSet<int>(dirty), changedBlocks);
        Assert.True(mesher.Records.Count >= recordsBefore);
        // the sown pattern draws in the place its record has had from the start (S 006bb3a0), as a mesher made with it does
        int sown = map.PatternAt(new MapPos(r0.X0, r0.Y0));
        Assert.Contains(sown, mesher.UsedPatterns);
        Assert.Equal(fresh.Records[sown].Order, mesher.Records[sown].Order);
        Assert.Equal(records.Single(r => r.MapPatternId == sown).Order, mesher.Records[sown].Order);
    }

    static S2mMap CopyWithPatterns(IMapView v)
    {
        var m = Copy(v);
        m.Patterns = v.Patterns.ToArray();
        return m;
    }

    static bool SameParts(TerrainBlockMesh a, TerrainBlockMesh b) =>
        a.Parts.Count == b.Parts.Count
        && a.Parts.Zip(b.Parts).All(p => p.First.Pattern == p.Second.Pattern && p.First.Blend == p.Second.Blend
                                         && p.First.Pos.SequenceEqual(p.Second.Pos) && p.First.Idx.SequenceEqual(p.Second.Idx));

    [Heavy]
    [Fact]
    public void TheStartCastlesLevellingOnSteinfjordRebuildsItsBlocks()
    {
        if (!MatchKit.Available) return;
        var loaded = MatchKit.Map("MP_2P_steinfjord");
        var before = loaded.Map.Heights.ToArray();
        var world = MatchKit.Build(loaded);
        var rect = world.TakeEvents().OfType<MapChanged>().First(e => e.Layer == MapLayer.Heights).Rect;
        var after = Copy(world.Map!);
        var shown = Copy(world.Map!);
        Array.Copy(before, shown.Heights, before.Length);
        var surface = new TerrainSurface(shown, Scaling);
        var (_, _, texels) = surface.BakeNormals(TerrainLayer.NormalTexelsPerStep);
        var mesher = Mesher(shown, surface);
        var sw = System.Diagnostics.Stopwatch.StartNew();
        for (int vy = rect.Y0; vy <= rect.Y1; vy++)
            Array.Copy(after.Heights, vy * shown.VertexWidth + rect.X0, shown.Heights, vy * shown.VertexWidth + rect.X0, rect.Width);
        var s = surface.UpdateHeights(shown.Heights, rect.X0, rect.Y0, rect.X1, rect.Y1);
        var dirty = mesher.BlocksTouching(s.X0, s.Y0, s.X1, s.Y1).ToList();
        double take = sw.Elapsed.TotalMilliseconds;
        // once more, warm (the first call includes compiling the code)
        sw.Restart();
        surface.UpdateHeights(shown.Heights, rect.X0, rect.Y0, rect.X1, rect.Y1);
        double warm = sw.Elapsed.TotalMilliseconds;
        const int regionBlocks = 4;
        var regions = dirty.Select(b => (b % mesher.Grid.Columns / regionBlocks, b / mesher.Grid.Columns / regionBlocks)).Distinct().ToList();
        foreach (var detail in new[] { TerrainDetail.Faithful, TerrainDetail.Low, TerrainDetail.VeryHigh })
        {
            var chain = TerrainLodChain.For(detail, 50, Scaling.X, Scaling.Z);
            sw.Restart();
            // the regions' meshes: every member block built again (the original's levels are not kept), merged
            int blocks = 0;
            Parallel.ForEach(regions, r =>
            {
                var members = new List<TerrainBlockMesh>();
                for (int by = r.Item2 * regionBlocks; by < Math.Min(mesher.Grid.Rows, (r.Item2 + 1) * regionBlocks); by++)
                    for (int bx = r.Item1 * regionBlocks; bx < Math.Min(mesher.Grid.Columns, (r.Item1 + 1) * regionBlocks); bx++)
                    {
                        members.Add(mesher.BuildBlock(by * mesher.Grid.Columns + bx, chain, 0));
                        Interlocked.Increment(ref blocks);
                    }
                mesher.Merge(0, members, _ => 0, _ => 0, chain);
            });
            output.WriteLine(string.Create(System.Globalization.CultureInfo.InvariantCulture,
                $"{detail}: {dirty.Count} blocks touched in {regions.Count} regions; {blocks} blocks built and merged at level 0 in {sw.Elapsed.TotalMilliseconds:0.0} ms"));
        }
        sw.Restart();
        var t = surface.NormalTexels(TerrainLayer.NormalTexelsPerStep, s.X0, s.Y0, s.X1, s.Y1);
        surface.BakeNormals(TerrainLayer.NormalTexelsPerStep, texels, t.I0, t.J0, t.I1, t.J1);
        double patch = sw.Elapsed.TotalMilliseconds;
        output.WriteLine(string.Create(System.Globalization.CultureInfo.InvariantCulture,
            $"castle rect {rect} (vertices), surface rect {s}; taken in {take:0.00} ms (warm {warm:0.00} ms); normal patch {(t.I1 - t.I0 + 1)}x{(t.J1 - t.J0 + 1)} texels in {patch:0.0} ms"));
        var (_, _, expected) = new TerrainSurface(after, Scaling).BakeNormals(TerrainLayer.NormalTexelsPerStep);
        Assert.Equal(expected, texels);
        // both start castles' levelling in one rectangle (the build's batch): 40 blocks
        Assert.InRange(dirty.Count, 1, 64);
    }
}
