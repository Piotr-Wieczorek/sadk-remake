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

    [Theory]
    [InlineData(TerrainDetail.Faithful, false)]
    [InlineData(TerrainDetail.Low, false)]
    [InlineData(TerrainDetail.VeryHigh, false)]
    [InlineData(TerrainDetail.Faithful, true)]
    [InlineData(TerrainDetail.Low, true)]
    public void TheAsyncRebuildsGiveTheMeshesOfASynchronousBuild(TerrainDetail detail, bool shape)
    {
        var map = Map(40, 40, Hills);
        var mesher = Mesher(map);
        var chain = Chain(detail);
        // Terrain lod="Shape": the bands per block, measured again where the ground changes
        if (shape) mesher.Scales = new TerrainLodScales(mesher, chain);
        var rebuilds = new TerrainRebuilds(mesher, chain, 4, new TaskTerrainWorkers());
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
}
