using System.Numerics;
using Core.Game.Rendering.Terrain;
using Sadk.Formats.Map;
using Sadk.Formats.Settings;

namespace Sadk.Tests.Rendering;

/// <summary>
/// The terrain's rebuilds off the main thread (<see cref="TerrainRebuilds"/>; docs/remake/renderer.md §10.4, §10.5): a batch
/// built while the ground changed under it is never shown, the batches give the meshes a synchronous build gives, and the
/// setting <c>Terrain lod="Shape"</c> keeps tall, narrow formations at every distance (§10.3).
/// </summary>
public class TerrainRebuildTests
{
    static readonly (float X, float H, float Z) Scaling = (1.5f, 0.001f, 1.2990375f);

    static S2mMap Map(int w, int h, Func<int, int, int> height)
    {
        var m = new S2mMap { Width = w, Height = h, VertexWidth = 4 * w + 1, VertexHeight = 4 * h + 1 };
        m.Heights = new int[m.VertexWidth * m.VertexHeight];
        for (int vy = 0; vy < m.VertexHeight; vy++)
            for (int vx = 0; vx < m.VertexWidth; vx++) m.Heights[vy * m.VertexWidth + vx] = height(vx, vy);
        m.Patterns = new int[w * h];
        for (int y = 0; y < h; y++)
            for (int x = 0; x < w; x++) m.Patterns[y * w + x] = (x * 7 + y * 3) % 5 == 0 ? 2 : 1;
        return m;
    }

    static int Hills(int vx, int vy) => (int)(2000 * MathF.Sin(vx * 0.37f) * MathF.Cos(vy * 0.23f)) + (vx % 7 == 0 ? 1500 : 0);

    static TerrainMesher Mesher(S2mMap m)
    {
        var grass = new TerrainPattern { Name = "grass", Rank = 0 };
        var rock = new TerrainPattern { Name = "rock", Rank = 1 };
        return new TerrainMesher(m, Scaling, TerrainMesher.BuildRecords(new (int, string?)[] { (1, "grass"), (2, "rock") }, new[] { grass, rock }));
    }

    static TerrainLodChain Chain(TerrainDetail d) => TerrainLodChain.For(d, 50, Scaling.X, Scaling.Z);

    /// <summary>
    /// Work that runs only when the test says so: some items, then the ground changes, then the rest.
    /// </summary>
    sealed class ManualWorkers : ITerrainWorkers
    {
        public readonly List<ManualWork> Started = new();

        public ITerrainWork Start(string name, int count, Action<int> item, bool urgent)
        {
            var w = new ManualWork(name, count, item);
            Started.Add(w);
            return w;
        }

        public void RunAll() { foreach (var w in Started.ToList()) w.Run(int.MaxValue); }
    }

    sealed class ManualWork(string name, int count, Action<int> item) : ITerrainWork
    {
        int next;
        public string Name => name;
        public int Count => count;
        public bool IsCompleted => next >= count;
        public void Run(int n) { for (int k = 0; k < n && next < count; k++) item(next++); }
        public void Finish() => Run(int.MaxValue);
    }

    // what the layer draws: per region and part (region / near) the surfaces of the last applied job
    sealed class Drawn
    {
        public readonly Dictionary<(int Region, bool Near), IReadOnlyList<TerrainMeshSurface>> Parts = new();

        public void Take(IEnumerable<TerrainRebuilds.Batch> batches)
        {
            foreach (var b in batches)
                foreach (var j in b.Applied) Parts[(j.Region, j.Near)] = j.Surfaces;
        }
    }

    static string Digest(IReadOnlyList<TerrainMeshSurface> surfaces)
    {
        using var sha = System.Security.Cryptography.IncrementalHash.CreateHash(System.Security.Cryptography.HashAlgorithmName.SHA256);
        void F(float f) => sha.AppendData(BitConverter.GetBytes(f));
        foreach (var s in surfaces)
        {
            sha.AppendData(BitConverter.GetBytes(s.MapPatternId)); sha.AppendData(BitConverter.GetBytes(s.Blend));
            foreach (var v in s.Positions) { F(v.X); F(v.Y); F(v.Z); }
            foreach (var v in s.Normals) { F(v.X); F(v.Y); F(v.Z); }
            foreach (var v in s.Morph) { F(v.X); F(v.Y); F(v.Z); F(v.W); }
            foreach (var v in s.MorphNormal) { F(v.X); F(v.Y); F(v.Z); F(v.W); }
            foreach (var i in s.Indices) sha.AppendData(BitConverter.GetBytes(i));
        }
        return System.Convert.ToHexString(sha.GetHashAndReset());
    }

    // every region's surfaces built at once from the given levels, as the first picture builds them
    static Dictionary<(int Region, bool Near), string> Synchronous(TerrainMesher mesher, TerrainLodChain chain, IReadOnlyList<int> levels, int regionBlocks)
    {
        var grid = mesher.Grid;
        var masks = new int[grid.Count];
        TerrainLayer.StitchMasks(grid, chain, levels, masks);
        int rx = (grid.Columns + regionBlocks - 1) / regionBlocks, ry = (grid.Rows + regionBlocks - 1) / regionBlocks;
        var result = new Dictionary<(int, bool), string>();
        for (int r = 0; r < rx * ry; r++)
            foreach (bool near in new[] { false, true })
            {
                var members = new List<TerrainBlockMesh>();
                int cx = r % rx, cy = r / rx;
                for (int by = cy * regionBlocks; by < Math.Min(grid.Rows, (cy + 1) * regionBlocks); by++)
                    for (int bx = cx * regionBlocks; bx < Math.Min(grid.Columns, (cx + 1) * regionBlocks); bx++)
                    {
                        int b = by * grid.Columns + bx;
                        if ((chain.Resolutions[levels[b]] > 4) == near) members.Add(mesher.BuildBlock(b, chain, levels[b]));
                    }
                if (members.Count > 0) result[(r, near)] = Digest(mesher.Merge(r, members, x => masks[x], x => levels[x], chain));
            }
        return result;
    }

    static void AssertDrawnEqualsSynchronous(Drawn drawn, TerrainMesher mesher, TerrainLodChain chain, IReadOnlyList<int> shown, int regionBlocks)
    {
        var sync = Synchronous(mesher, chain, shown, regionBlocks);
        var differing = sync.Where(kv => !drawn.Parts.TryGetValue(kv.Key, out var s) || Digest(s) != kv.Value).Select(kv => kv.Key).ToList();
        Assert.True(differing.Count == 0, $"{differing.Count} of {sync.Count} region meshes differ from a synchronous build, e.g. {string.Join(", ", differing.Take(5))}");
    }

    // a crater: the rectangle of vertices lowered, the surface told, the blocks marked (with Terrain lod="Shape" also the
    // blocks whose bands changed, as TerrainLayer.MapChanged marks them)
    static void Dig(S2mMap map, TerrainMesher mesher, TerrainRebuilds rebuilds, int x0, int y0, int x1, int y1, int by)
    {
        for (int vy = y0; vy <= y1; vy++)
            for (int vx = x0; vx <= x1; vx++) map.Heights[vy * map.VertexWidth + vx] -= by;
        var r = mesher.Surface.UpdateHeights(map.Heights, x0, y0, x1, y1);
        var touched = mesher.BlocksTouching(r.X0, r.Y0, r.X1, r.Y1).ToList();
        if (mesher.Scales is { } scales) touched = touched.Union(scales.Update(touched)).ToList();
        rebuilds.Changed(touched);
    }

    [Theory]
    [InlineData(TerrainDetail.Faithful)]
    [InlineData(TerrainDetail.Low)]
    [InlineData(TerrainDetail.Moderate)]
    public void ABatchBuiltWhileTheGroundChangedIsNeverShown(TerrainDetail detail)
    {
        var map = Map(32, 32, Hills);
        var mesher = Mesher(map);
        var chain = Chain(detail);
        var workers = new ManualWorkers();
        var rebuilds = new TerrainRebuilds(mesher, chain, 4, workers);
        var drawn = new Drawn();
        var eye = mesher.Grid.Centres[mesher.Grid.Count / 2];
        drawn.Take(rebuilds.Step(eye, sync: true));
        // a first change: its batch is planned and started, half of its jobs run on the old ground
        Dig(map, mesher, rebuilds, 50, 50, 60, 58, 2500);
        drawn.Take(rebuilds.Step(eye, sync: false));
        var batch = workers.Started.OfType<ManualWork>().Last(w => w.Name == "terrain rebuild");
        Assert.False(batch.IsCompleted);
        batch.Run(Math.Max(1, batch.Count / 2));
        // the ground changes again under the running batch (the surface is updated on the main thread meanwhile)
        Dig(map, mesher, rebuilds, 52, 52, 58, 56, 1500);
        batch.Run(int.MaxValue);
        var before = drawn.Parts.ToDictionary(kv => kv.Key, kv => Digest(kv.Value));
        var applied = rebuilds.Step(eye, sync: false);
        // the regions holding the changed blocks were dropped: nothing of the stale batch reached them
        foreach (var b in applied)
            foreach (var j in b.Applied)
                Assert.DoesNotContain(j.Members, m => mesher.BlocksTouching(48, 48, 62, 60).Contains(m.Block));
        drawn.Take(applied);
        foreach (var key in before.Keys.Where(k => !applied.SelectMany(b => b.Applied).Any(j => (j.Region, j.Near) == k)))
            Assert.Equal(before[key], Digest(drawn.Parts[key]));
        // the next batches build them from the final ground: what is drawn equals a synchronous build of it
        for (int k = 0; k < 20 && (rebuilds.Pending || workers.Started.Any(w => !w.IsCompleted)); k++)
        {
            workers.RunAll();
            drawn.Take(rebuilds.Step(eye, sync: false));
        }
        workers.RunAll();
        drawn.Take(rebuilds.Step(eye, sync: false));
        Assert.False(rebuilds.Pending);
        var fresh = Mesher(map);
        AssertDrawnEqualsSynchronous(drawn, fresh, chain, rebuilds.Shown, 4);
        Assert.True(rebuilds.TakeCounters().Dropped > 0);
    }

    [Heavy]
    [Theory]
    [InlineData(TerrainDetail.Faithful, false, TerrainCacheStage.Off)]
    [InlineData(TerrainDetail.Low, false, TerrainCacheStage.Off)]
    [InlineData(TerrainDetail.VeryHigh, false, TerrainCacheStage.Off)]
    [InlineData(TerrainDetail.Faithful, true, TerrainCacheStage.Off)]
    [InlineData(TerrainDetail.Low, true, TerrainCacheStage.Off)]
    [InlineData(TerrainDetail.Faithful, false, TerrainCacheStage.High)]
    [InlineData(TerrainDetail.Low, false, TerrainCacheStage.Low)]
    [InlineData(TerrainDetail.Low, false, TerrainCacheStage.High)]
    [InlineData(TerrainDetail.VeryHigh, false, TerrainCacheStage.Medium)]
    [InlineData(TerrainDetail.Low, true, TerrainCacheStage.High)]
    [InlineData(TerrainDetail.High, false, TerrainCacheStage.High)]
    [InlineData(TerrainDetail.Moderate, false, TerrainCacheStage.High)]
    public void TheAsyncRebuildsGiveTheMeshesOfASynchronousBuild(TerrainDetail detail, bool shape, TerrainCacheStage cache)
    {
        var map = Map(40, 40, Hills);
        var mesher = Mesher(map);
        var chain = Chain(detail);
        // Terrain lod="Shape": the bands per block, measured again where the ground changes
        if (shape) mesher.Scales = new TerrainLodScales(mesher, chain);
        // Terrain cache: the original's levels kept within the stage's budget and taken by the batches
        var rebuilds = new TerrainRebuilds(mesher, chain, 4, new TaskTerrainWorkers()) { CacheBudget = TerrainRebuilds.BudgetOf(cache) };
        var drawn = new Drawn();
        var grid = mesher.Grid;
        drawn.Take(rebuilds.Step(grid.Centres[0], sync: true));
        // the camera travels across the map while the ground changes here and there; the work runs on .NET's pool
        var rng = new Random(7);
        for (int k = 0; k < 60; k++)
        {
            var eye = Vector2.Lerp(grid.Centres[0], grid.Centres[grid.Count - 1], k / 59f);
            if (k % 7 == 3)
            {
                int x = rng.Next(4, map.VertexWidth - 24), y = rng.Next(4, map.VertexHeight - 24);
                Dig(map, mesher, rebuilds, x, y, x + rng.Next(2, 16), y + rng.Next(2, 16), rng.Next(-3000, 3000));
            }
            drawn.Take(rebuilds.Step(eye, sync: false));
            Thread.Sleep(5);
        }
        // settled: every batch and every level built ahead is in (nothing under way and the last step put nothing in place)
        var last = grid.Centres[grid.Count - 1];
        for (int k = 0; k < 3000; k++)
        {
            var applied = rebuilds.Step(last, sync: false);
            drawn.Take(applied);
            if (rebuilds.Idle && applied.Count == 0) break;
            Thread.Sleep(10);
        }
        Assert.True(rebuilds.Idle);
        rebuilds.Close();
        var fresh = Mesher(map);
        if (shape) fresh.Scales = new TerrainLodScales(fresh, chain);
        AssertDrawnEqualsSynchronous(drawn, fresh, chain, rebuilds.Shown, 4);
    }

    static string Digest(TerrainBlockMesh b) =>
        Digest(new[] { new TerrainMeshSurface { Positions = b.Parts.SelectMany(p => p.Pos).ToArray(), Normals = b.Parts.SelectMany(p => p.Nrm).ToArray(),
            Morph = b.Parts.SelectMany(p => p.Morph).ToArray(), MorphNormal = b.Parts.SelectMany(p => p.MorphNormal).ToArray(),
            Indices = b.Parts.SelectMany(p => p.Idx).ToArray() } })
        + string.Join(",", b.Parts.Select(p => $"{p.Pattern}{p.Blend}{p.Col.Count}{p.Uv2.Count}"))
        + string.Join(",", b.Parts.SelectMany(p => p.Col).Select(c => c.GetHashCode()))
        + string.Join(",", b.Parts.SelectMany(p => p.Uv2).Select(c => c.GetHashCode()))
        + string.Join(",", b.Border.Select(v => v.GetHashCode()));

    // the camera travels across the map and back, settling at the end (the work runs on .NET's pool)
    static void Travel(TerrainRebuilds rebuilds, TerrainMesher mesher, Vector2 from, Vector2 to, int steps, Action<int>? each = null)
    {
        for (int k = 0; k < steps; k++)
        {
            each?.Invoke(k);
            rebuilds.Step(Vector2.Lerp(from, to, k / (float)(steps - 1)), sync: false);
            Thread.Sleep(3);
        }
        // wait for the background rebuilds to finish, however long a loaded machine takes: the pool's work is finite, so the
        // wait has no clock deadline; only batches that keep arriving (a rebuild that never settles) are bounded
        for (int applied = 0; ;)
        {
            if (rebuilds.Step(to, sync: false).Count > 0)
                Assert.True(++applied < 1000, "the rebuilds keep applying batches without settling");
            else if (rebuilds.Idle)
                break;
            else
                Thread.Sleep(5);
        }
    }

    [Heavy]
    [Theory]
    [InlineData(TerrainDetail.Faithful, false)]
    [InlineData(TerrainDetail.Low, false)]
    [InlineData(TerrainDetail.Low, true)]
    [InlineData(TerrainDetail.VeryHigh, false)]
    public void AKeptLevelEqualsAFreshBuildAndAChangeOfItsGroundDropsIt(TerrainDetail detail, bool shape)
    {
        var map = Map(40, 40, Hills);
        var mesher = Mesher(map);
        var chain = Chain(detail);
        if (shape) mesher.Scales = new TerrainLodScales(mesher, chain);
        var rebuilds = new TerrainRebuilds(mesher, chain, 4, new TaskTerrainWorkers()) { CacheBudget = TerrainRebuilds.BudgetOf(TerrainCacheStage.High) };
        var grid = mesher.Grid;
        rebuilds.Step(grid.Centres[0], sync: true);
        // the camera crosses the map while the ground changes; then it comes back over the same blocks
        var rng = new Random(11);
        Travel(rebuilds, mesher, grid.Centres[0], grid.Centres[grid.Count - 1], 40, k =>
        {
            if (k % 9 != 4) return;
            int x = rng.Next(4, map.VertexWidth - 24), y = rng.Next(4, map.VertexHeight - 24);
            Dig(map, mesher, rebuilds, x, y, x + rng.Next(2, 16), y + rng.Next(2, 16), rng.Next(-3000, 3000));
        });
        rebuilds.TakeCounters();
        Travel(rebuilds, mesher, grid.Centres[grid.Count - 1], grid.Centres[0], 40);
        var back = rebuilds.TakeCounters();
        // the way back takes most of its block levels from the cache
        Assert.True(back.Reused > back.Rebuilt, $"{back.Reused} reused, {back.Rebuilt} built");
        Assert.True(rebuilds.KeptLevels > 0);
        // every kept level equals a mesher's fresh build from the final ground
        var fresh = Mesher(map);
        if (shape) fresh.Scales = new TerrainLodScales(fresh, chain);
        foreach (var m in rebuilds.Cached)
            Assert.Equal(Digest(fresh.BuildBlock(m.Block, chain, m.Level)), Digest(m));
        // the ground under kept blocks changes: their levels are dropped at once and the next batches build them anew
        var keptBlock = rebuilds.Cached.First(m => chain.Resolutions[m.Level] <= TerrainLayer.FineResolution).Block;
        var (x0, y0, x1, y1) = mesher.CellRect(keptBlock);
        Dig(map, mesher, rebuilds, 4 * x0 + 1, 4 * y0 + 1, 4 * x0 + 3, 4 * y0 + 3, 2500);
        Assert.DoesNotContain(rebuilds.Cached, m => m.Block == keptBlock);
        long bytes = rebuilds.Cached.Where(m => chain.Resolutions[m.Level] <= TerrainLayer.FineResolution).Sum(m => m.Bytes);
        Assert.Equal(bytes, rebuilds.KeptBytes);
        Travel(rebuilds, mesher, grid.Centres[0], grid.Centres[0], 2);
        fresh = Mesher(map);
        if (shape) fresh.Scales = new TerrainLodScales(fresh, chain);
        foreach (var m in rebuilds.Cached)
            Assert.Equal(Digest(fresh.BuildBlock(m.Block, chain, m.Level)), Digest(m));
        Assert.Contains(rebuilds.Cached, m => m.Block == keptBlock);
    }

    [Fact]
    public void TheCacheKeepsItsBudgetDroppingTheLeastRecentlyUsedLevels()
    {
        var map = Map(40, 40, Hills);
        var mesher = Mesher(map);
        var chain = Chain(TerrainDetail.Low);
        var grid = mesher.Grid;
        // Off keeps none of the original's levels (the remake's former behaviour)
        var off = new TerrainRebuilds(mesher, chain, 4, new TaskTerrainWorkers());
        Assert.Equal(0, off.CacheBudget);
        off.Step(grid.Centres[0], sync: true);
        Travel(off, mesher, grid.Centres[0], grid.Centres[grid.Count - 1], 20);
        Assert.Equal(0, off.KeptLevels);
        Assert.Empty(off.Cached);
        // a budget of a quarter of what every level kept takes: it stays within it and keeps the levels used last
        var all = new TerrainRebuilds(mesher, chain, 4, new TaskTerrainWorkers()) { CacheBudget = long.MaxValue };
        all.Step(grid.Centres[0], sync: true);
        long full = all.KeptBytes;
        Assert.Equal(grid.Count, all.KeptLevels);
        var rebuilds = new TerrainRebuilds(mesher, chain, 4, new TaskTerrainWorkers()) { CacheBudget = full / 4 };
        rebuilds.Step(grid.Centres[0], sync: true);
        Assert.InRange(rebuilds.KeptBytes, 1, full / 4);
        Travel(rebuilds, mesher, grid.Centres[0], grid.Centres[grid.Count - 1], 30);
        Assert.InRange(rebuilds.KeptBytes, 1, full / 4);
        // the camera turns back a little: the last batch's block levels were used last, so they are all kept (they fit the
        // budget), and the levels the cache holds are the most recently used ones
        var eye = Vector2.Lerp(grid.Centres[grid.Count - 1], grid.Centres[0], 0.3f);
        TerrainRebuilds.Batch? last = null;
        for (int k = 0; k < 3000 && (last is null || !rebuilds.Idle); k++)
        {
            foreach (var b in rebuilds.Step(eye, sync: false)) if (b.Applied.Any()) last = b;
            Thread.Sleep(5);
        }
        Assert.NotNull(last);
        var used = last!.Applied.SelectMany(j => j.Members).Select(m => (m.Block, m.Level)).ToHashSet();
        var built = last.Built.ToDictionary(m => (m.Block, m.Level));
        long usedBytes = last.Applied.SelectMany(j => j.Members).Sum(m => (m.Mesh ?? built[(m.Block, m.Level)]).Bytes);
        if (usedBytes <= full / 4) Assert.All(used, u => Assert.Contains(rebuilds.Cached, m => (m.Block, m.Level) == u));
        else Assert.All(rebuilds.Cached, m => Assert.Contains((m.Block, m.Level), used));
        Assert.InRange(rebuilds.KeptBytes, 1, full / 4);
        // a smaller budget drops at once; none drops everything
        rebuilds.CacheBudget = full / 16;
        Assert.InRange(rebuilds.KeptBytes, 0, full / 16);
        rebuilds.CacheBudget = TerrainRebuilds.BudgetOf(TerrainCacheStage.Off);
        Assert.Equal(0, rebuilds.KeptBytes);
        Assert.Equal(0, rebuilds.KeptLevels);
    }

    // flat ground with one needle 8 units high on a fine vertex that the coarser levels skip
    static int Needle(int vx, int vy) => vx == 41 && vy == 43 ? 8000 : 0;

    [Fact]
    public void ShapeLevelsKeepATallNeedleWhereTheOriginalsLevelsDropIt()
    {
        var map = Map(24, 24, Needle);
        var mesher = Mesher(map);
        var chain = Chain(TerrainDetail.Faithful);
        int needleBlock = Enumerable.Range(0, mesher.Grid.Count)
            .Single(b => { var (x0, y0, x1, y1) = mesher.CellRect(b); return 41 / 4 >= x0 && 41 / 4 < x1 && 43 / 4 >= y0 && 43 / 4 < y1; });
        var scales = new TerrainLodScales(mesher, chain);
        // the needle is lost at the next level; a flat block loses nothing and keeps the original's bands
        Assert.Equal(8f, scales.Error(needleBlock, 0), 3);
        Assert.Equal(1f, scales.Scale(0, 0));
        Assert.True(scales.Scale(needleBlock, 0) > 5);
        // seen from 200 units: the original's level 1 (the needle gone), the shape-keeping level 0
        var c = mesher.Grid.Centres[needleBlock];
        var eye = c + new Vector2(200, 0);
        var original = new TerrainLodSelector(mesher.Grid, chain);
        original.Update(eye);
        var shape = new TerrainLodSelector(mesher.Grid, chain, scales);
        shape.Update(eye);
        Assert.Equal(1, original.Levels[needleBlock]);
        Assert.Equal(0, shape.Levels[needleBlock]);
        // flat blocks as far away keep the original's level
        int flat = Enumerable.Range(0, mesher.Grid.Count).First(b => Math.Abs(Vector2.Distance(mesher.Grid.Centres[b], eye) - 200) < 12 && scales.SelectionScale(b, 0) == 1);
        Assert.Equal(original.Levels[flat], shape.Levels[flat]);
    }

    [Fact]
    public void ShapeLevelsBlendSharedEdgesAlikeInBothBlocks()
    {
        var map = Map(24, 24, (vx, vy) => Needle(vx, vy) + Hills(vx, vy) / 4);
        var mesher = Mesher(map);
        var chain = Chain(TerrainDetail.Low);
        mesher.Scales = new TerrainLodScales(mesher, chain);
        // every vertex at a place gets the same blend distances, whichever block builds it: no crack opens while blending
        var at = new Dictionary<(float, float), (float, float)>();
        int compared = 0;
        for (int b = 0; b < mesher.Grid.Count; b++)
            foreach (var part in mesher.BuildBlock(b, chain, 0).Parts)
                for (int i = 0; i < part.Pos.Count; i++)
                {
                    var key = (MathF.Round(part.Pos[i].X, 3), MathF.Round(part.Pos[i].Z, 3));
                    var range = (part.Morph[i].W, part.MorphNormal[i].W);
                    if (at.TryGetValue(key, out var seen)) { Assert.Equal(seen, range); compared++; }
                    else at[key] = range;
                }
        Assert.True(compared > 1000);
        Assert.Contains(at.Values, r => r.Item2 > chain.BandEnds[0] * 2);
    }

    /// <summary>
    /// A jump of the view (a minimap click, a good button: the renderer's <c>ViewJumped</c>) is stepped with <c>sync</c>:
    /// the levels of the new place are all in place when the step returns, while the same move stepped asynchronously still
    /// shows the old place's levels (the meshes that swapped in and morphed after a jump).
    /// </summary>
    [Heavy]
    [Theory]
    [InlineData(TerrainDetail.Faithful)]
    [InlineData(TerrainDetail.Low)]
    [InlineData(TerrainDetail.VeryHigh)]
    public void AJumpStepsSynchronouslyAndShowsTheNewPlacesLevelsAtOnce(TerrainDetail detail)
    {
        var mesher = Mesher(Map(40, 40, Hills));
        var chain = Chain(detail);
        var grid = mesher.Grid;
        var from = grid.Centres[0];
        var to = grid.Centres[grid.Count - 1];
        var rebuilds = new TerrainRebuilds(mesher, chain, 4, new ManualWorkers());
        rebuilds.Step(from, sync: true);
        var old = rebuilds.Shown.ToArray();

        // asynchronously the old levels stay until the workers are done
        Assert.Empty(rebuilds.Step(to, sync: false));
        Assert.Equal(old, rebuilds.Shown);
        rebuilds.Close();

        // as a jump the new levels are in place in the same step, and nothing is left to plan
        rebuilds = new TerrainRebuilds(mesher, chain, 4, new ManualWorkers());
        rebuilds.Step(from, sync: true);
        var applied = rebuilds.Step(to, sync: true);
        Assert.NotEmpty(applied);
        var shown = rebuilds.Shown.ToArray();
        Assert.NotEqual(old, shown);
        Assert.Empty(rebuilds.Step(to, sync: false));
        Assert.Equal(shown, rebuilds.Shown);
        if (detail == TerrainDetail.Faithful)
            for (int b = 0; b < grid.Count; b++) Assert.Equal(chain.OriginalLevel(Vector2.Distance(grid.Centres[b], to)), shown[b]);
        rebuilds.Close();
    }
}
