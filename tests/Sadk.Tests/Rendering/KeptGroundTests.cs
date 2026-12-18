using System.Numerics;
using Core.Game;
using Core.Game.Rendering;
using Core.Game.Rendering.Terrain;
using Core.Game.Village;
using Sadk.Engine.Content;
using Sadk.Engine.Simulation;
using Sadk.Formats.Gltf;
using Sadk.Formats.Map;
using Cell = Sadk.Formats.Map.Cell;
using Sadk.Formats.Settings;
using Sadk.Tests.Simulation;
using Xunit.Abstractions;

namespace Sadk.Tests.Rendering;

/// <summary>
/// The ground the refined terrain keeps (<see cref="KeptGround"/>, <see cref="TerrainLodScales.Keep"/>; docs/remake/renderer.md
/// §10.3, §13): the blocks under a plot's box are never drawn coarser than the fine grid, whose vertices there do not blend, so
/// the levelled samples a house stands on stay where they are wherever the eye is; without claims the bands and blends are the
/// chain's; the faithful look keeps the original's levels.
/// </summary>
public class KeptGroundTests(ITestOutputHelper output)
{
    static readonly (float X, float H, float Z) Scaling = (1.5f, 0.001f, 1.2990375f);

    // 8 × 8 cells of rolling hills with a levelled plot dug into them (a building's ground)
    static S2mMap Hills()
    {
        const int w = 8, h = 8;
        var m = new S2mMap { Width = w, Height = h, VertexWidth = 4 * w + 1, VertexHeight = 4 * h + 1 };
        m.Heights = new int[m.VertexWidth * m.VertexHeight];
        for (int vy = 0; vy < m.VertexHeight; vy++)
            for (int vx = 0; vx < m.VertexWidth; vx++)
            {
                bool plot = vx is >= 13 and <= 19 && vy is >= 12 and <= 18;
                m.Heights[vy * m.VertexWidth + vx] = plot ? 500 : (int)(2000 * MathF.Sin(vx * 0.37f) * MathF.Cos(vy * 0.23f)) + 40 * vx;
            }
        m.Patterns = new int[w * h];
        Array.Fill(m.Patterns, 1);
        return m;
    }

    [Fact]
    public void ThePlaneNormalIsTheFirstTriangleOfTheTerrainsThatHoldsThePoint()
    {
        var g = new MapGeometry(Hills(), Scaling);
        var rng = new Random(7);
        var (x0, x1, z0, z1) = g.Extent;
        for (int k = 0; k < 500; k++)
        {
            float x = x0 + (float)rng.NextDouble() * (x1 - x0), z = z0 + (float)rng.NextDouble() * (z1 - z0);
            Godot.Vector3? expected = null;
            foreach (var (a, b, c) in g.TerrainTriangles(x, z, x, z))
            {
                // the same test the normal makes: inside, with an area
                var n = (b - a).Cross(c - a);
                float side(Godot.Vector3 p, Godot.Vector3 q) => (q.X - p.X) * (z - p.Z) - (q.Z - p.Z) * (x - p.X);
                float d1 = side(a, b), d2 = side(b, c), d3 = side(c, a);
                bool inside = !((d1 < 0 || d2 < 0 || d3 < 0) && (d1 > 0 || d2 > 0 || d3 > 0));
                if (!inside || n.Length() <= 0) continue;
                n /= n.Length();
                expected = n.Y < 0 ? -n : n;
                break;
            }
            Assert.Equal(expected, g.PlaneNormalAt(x, z));
        }
    }

    static (MapGeometry Geometry, TerrainMesher Mesher) Build(S2mMap map)
    {
        var g = new MapGeometry(map, Scaling);
        var grass = new TerrainPattern { Name = "grass", Rank = 0 };
        var mesher = new TerrainMesher(g.Map, Scaling, TerrainMesher.BuildRecords(new (int, string?)[] { (1, "grass") }, new[] { grass }), g.Surface);
        return (g, mesher);
    }

    static IEnumerable<(Vector3 Point, float[] Weights)> PointsIn(Vector3[] p, Random rng, int n)
    {
        for (int k = 0; k < n; k++)
        {
            float u = (float)rng.NextDouble(), v = (float)rng.NextDouble();
            if (u + v > 1) (u, v) = (1 - u, 1 - v);
            var w = new[] { 1 - u - v, u, v };
            yield return (w[0] * p[0] + w[1] * p[1] + w[2] * p[2], w);
        }
    }

    // a level's height at a point
    static float Level(TerrainSurface s, TerrainLodChain chain, int level, float x, float z)
    {
        Span<Vector2> corners = stackalloc Vector2[3];
        Span<float> weights = stackalloc float[3];
        return s.LevelHeight(s.ToGrid(x, z), chain.Resolutions[level], chain.Mode, corners, weights);
    }

    // the finest level's height at a point, where the plots are laid
    static float Finest(TerrainSurface s, TerrainLodChain chain, float x, float z) => Level(s, chain, 0, x, z);

    // the fine grid's level in a chain: the coarsest a kept block is drawn at
    static int FineLevel(TerrainLodChain chain) => chain.Resolutions.ToList().IndexOf(TerrainLayer.FineResolution);

    // the heights a kept block may draw at a point: the lowest and highest of the levels from the finest to the fine grid's
    static (float Low, float High) KeptBand(TerrainSurface s, TerrainLodChain chain, float x, float z)
    {
        float lo = float.MaxValue, hi = float.MinValue;
        for (int l = 0; l <= FineLevel(chain); l++)
        {
            float h = Level(s, chain, l, x, z);
            lo = MathF.Min(lo, h);
            hi = MathF.Max(hi, h);
        }
        return (lo, hi);
    }

    [Theory]
    [InlineData(TerrainDetail.Low)]
    [InlineData(TerrainDetail.Moderate)]
    [InlineData(TerrainDetail.High)]
    [InlineData(TerrainDetail.VeryHigh)]
    public void ALevelsSurfaceIsTheOneTheMesherBuildsForIt(TerrainDetail detail)
    {
        var (g, mesher) = Build(Hills());
        var chain = TerrainLodChain.For(detail, 50, Scaling.X, Scaling.Z);
        var rng = new Random(3);
        Span<Vector2> corners = stackalloc Vector2[3];
        Span<float> weights = stackalloc float[3];
        for (int level = 0; level < chain.Count; level++)
            foreach (int block in new[] { 0, 3 })
                foreach (var part in mesher.BuildBlock(block, chain, level).Parts.Where(p => !p.Blend))
                    for (int t = 0; t + 2 < part.Idx.Count; t += 3)
                        foreach (var (q, _) in PointsIn(new[] { part.Pos[part.Idx[t]], part.Pos[part.Idx[t + 1]], part.Pos[part.Idx[t + 2]] }, rng, 3))
                        {
                            float h = g.Surface.LevelHeight(g.Surface.ToGrid(q.X, q.Z), chain.Resolutions[level], chain.Mode, corners, weights);
                            Assert.InRange(MathF.Abs(q.Y - h), 0, 1e-4f);
                        }
    }

    [Theory]
    [InlineData(TerrainDetail.Low, false)]
    [InlineData(TerrainDetail.Moderate, false)]
    [InlineData(TerrainDetail.VeryHigh, false)]
    [InlineData(TerrainDetail.Low, true)]
    [InlineData(TerrainDetail.High, true)]
    public void KeptGroundIsNeverDrawnCoarserThanTheFineGrid(TerrainDetail detail, bool shape)
    {
        var (g, mesher) = Build(Hills());
        // a short chain: the coarse levels begin within the little map
        var chain = TerrainLodChain.For(detail, 5, Scaling.X, Scaling.Z, groundDetail: 0);
        var scales = new TerrainLodScales(mesher, chain, shape);
        mesher.Scales = scales;
        // the plot: the levelled vertices' box, shrunk by a vertex
        var s = g.Surface;
        var area = new KeptGround.Area(s.X(14), s.Z(17), s.X(18), s.Z(13));
        var kept = mesher.BlocksUnder(area).ToList();
        Assert.NotEmpty(kept);
        Assert.NotEmpty(scales.Keep(kept, true));
        var rng = new Random(5);
        var points = Enumerable.Range(0, 200).Select(_ => new Vector2(
            area.MinX + (float)rng.NextDouble() * (area.MaxX - area.MinX), area.MinZ + (float)rng.NextDouble() * (area.MaxZ - area.MinZ))).ToList();
        var drawn = new DrawnTerrain(mesher, chain);
        var centre = new Vector2((area.MinX + area.MaxX) / 2, (area.MinZ + area.MaxZ) / 2);
        foreach (float d in new[] { 0f, 5, 10, 20, 40, 80, 200, 1000, 5000 })
        {
            drawn.Look(centre + new Vector2(d, d / 3));
            foreach (int b in kept) Assert.InRange(drawn.Levels[b], 0, FineLevel(chain));
            foreach (var p in points)
            {
                float? y = drawn.HeightAt(p);
                Assert.NotNull(y);
                // the plot is flat: every level from the finest to the fine grid draws its height
                Assert.InRange(MathF.Abs(y!.Value - Finest(s, chain, p.X, p.Y)), 0, 1e-4f);
            }
        }
        // let go: the bands are the chain's again, far blocks coarse
        scales.Keep(kept, false);
        var free = new DrawnTerrain(mesher, chain);
        free.Look(centre + new Vector2(5000, 0));
        Assert.All(kept, b => Assert.Equal(chain.Count - 1, free.Levels[b]));
    }

    [Fact]
    public void WithoutClaimsTheBlocksBlendAsTheChainSays()
    {
        var (_, mesher) = Build(Hills());
        var chain = TerrainLodChain.For(TerrainDetail.Moderate, 50, Scaling.X, Scaling.Z);
        var plain = Enumerable.Range(0, mesher.Grid.Count).Select(b => mesher.BuildBlock(b, chain, 1)).ToList();
        mesher.Scales = new TerrainLodScales(mesher, chain, shape: false);
        for (int b = 0; b < mesher.Grid.Count; b++)
        {
            var with = mesher.BuildBlock(b, chain, 1);
            Assert.Equal(plain[b].Parts.SelectMany(p => p.Morph), with.Parts.SelectMany(p => p.Morph));
        }
    }

    [Fact]
    public void TheFaithfulLookKeepsTheOriginalsLevels()
    {
        var (g, mesher) = Build(Hills());
        var chain = TerrainLodChain.For(TerrainDetail.Faithful, 50, Scaling.X, Scaling.Z);
        var scales = new TerrainLodScales(mesher, chain, shape: true);
        Assert.Empty(scales.Keep(Enumerable.Range(0, mesher.Grid.Count), true));
        Assert.False(scales.Kept(0));
    }

    static float Height(DrawnTerrain drawn, Vector2 p) => drawn.HeightAt(p) ?? throw new InvalidOperationException($"no drawn triangle at {p}");

    /// <summary>
    /// A sawmill on <c>MP_2P_steinfjord</c> at (47, 58) after the simulation's levelling (<c>VillageSystem.PlaceBuilding</c>):
    /// how far the drawn terrain under its plot (the <c>GROUND</c> mesh of <c>PB_B_Sawmill01</c>) and its house's base (the
    /// <c>House</c> mesh's lowest vertices) leaves the heights the levels from the finest to the fine grid give there (the band a
    /// kept block draws in), with the selection point swept from the plot out to 600 units and back in four directions, for
    /// every heading of the house in 60° steps; without the claim (the terrain before) and with it. Prints the numbers, the
    /// extra triangles with the eye far away and the rebuild time of the kept blocks; checks that with the claim the ground
    /// stays in the band.
    /// </summary>
    [Heavy]
    [Theory]
    [InlineData(TerrainDetail.Low, 0.25f, false)]
    [InlineData(TerrainDetail.Low, 1f, false)]
    [InlineData(TerrainDetail.Moderate, 0.25f, false)]
    [InlineData(TerrainDetail.Moderate, 1f, false)]
    [InlineData(TerrainDetail.VeryHigh, 0.25f, false)]
    [InlineData(TerrainDetail.VeryHigh, 1f, false)]
    [InlineData(TerrainDetail.Low, 0.25f, true)]
    [InlineData(TerrainDetail.Low, 1f, true)]
    public void ASawmillsGroundStaysUnderItsPlotAndHouse(TerrainDetail detail, float groundDetail, bool shape)
    {
        if (!MatchKit.Available || MatchKit.Conversion is not { } conversion) return;
        var glb = Path.Combine(conversion, "data/game/buildings/PB_B_Sawmill01.glb");
        if (!File.Exists(glb)) return;
        var model = GlbReader.Read(File.ReadAllBytes(glb));
        var ground = model.FindMesh("GROUND")!;
        var house = model.FindMesh("House")!;

        var world = MatchKit.Build(MatchKit.Map("MP_2P_steinfjord"));
        world.TakeEvents();
        var cell = new MapPos(47, 58);
        var before = world.Map!.Heights.ToArray();
        world.MapBatch.Begin();
        world.System<VillageSystem>().PlaceBuilding(world.System<PlayerTable>()[0], world.Registry!.Get(BaseKinds.Building, "sawMill"), cell);
        world.MapBatch.End();
        var v = world.Map!;
        Assert.NotEqual(before, v.Heights.ToArray());
        var shown = new S2mMap
        {
            Width = v.Width, Height = v.Height, VertexWidth = v.VertexWidth, VertexHeight = v.VertexHeight,
            Heights = v.Heights.ToArray(), Patterns = Enumerable.Repeat(1, v.Width * v.Height).ToArray(),
        };
        var (g, mesher) = Build(shown);
        var s = g.Surface;
        var chain = TerrainLodChain.For(detail, 50, Scaling.X, Scaling.Z, groundDetail);
        var corner = TerrainMesher.Corner(new Cell(cell.X, cell.Y));
        var origin = new Vector3(s.X(corner.X), 0, s.Z(corner.Y));
        var at = new Vector2(origin.X, origin.Z);

        var rng = new Random(7);
        float minY = house.Positions.Min(p => p.Y);
        var groundTris = ground.Primitives.SelectMany(p => p.Indices).Select(i => ground.Positions[i]).ToArray();
        var baseRing = house.Positions.Where(p => p.Y <= minY + 0.3f).Distinct().ToArray();
        double worstBefore = 0, worstAfter = 0, houseBefore = 0, houseAfter = 0, cameraBefore = 0, cameraAfter = 0, nearBefore = 0;
        int extraTriangles = 0, keptBlocks = 0, rebuiltBlocks = 0;
        double buildMs = 0;
        long keptBytes = 0;
        bool outside = false;
        for (int heading = 0; heading < 360; heading += 60)
        {
            var turn = Quaternion.CreateFromAxisAngle(Vector3.UnitY, -heading * MathF.PI / 180);
            Vector2 Place(Vector3 p) { var w = Vector3.Transform(p, turn) + origin; return new Vector2(w.X, w.Z); }
            var plotPoints = new List<Vector2>();
            for (int t = 0; t + 2 < groundTris.Length; t += 3)
                foreach (var (q, _) in PointsIn(new[] { groundTris[t], groundTris[t + 1], groundTris[t + 2] }, rng, 4))
                    plotPoints.Add(Place(q));
            plotPoints.AddRange(groundTris.Select(Place));
            var housePoints = baseRing.Select(Place).ToList();
            // the claim: the decal's box (DecalMeshes.Claim)
            var placed = ground.Positions.Select(Place).ToList();
            var area = new KeptGround.Area(placed.Min(p => p.X), placed.Min(p => p.Y), placed.Max(p => p.X), placed.Max(p => p.Y));
            outside |= housePoints.Any(p => p.X < area.MinX || p.X > area.MaxX || p.Y < area.MinZ || p.Y > area.MaxZ);
            var all = plotPoints.Concat(housePoints).Distinct().ToList();
            var band = all.ToDictionary(p => p, p => KeptBand(s, chain, p.X, p.Y));
            // how far a drawn height lies outside the band at a point
            double Off(DrawnTerrain drawn, Vector2 p)
            {
                float y = Height(drawn, p);
                var (lo, hi) = band[p];
                return Math.Max(0, Math.Max(lo - y, y - hi));
            }

            (double Plot, double House, double Near, double Camera, int Far) Sweep()
            {
                var drawn = new DrawnTerrain(mesher, chain);
                double plot = 0, home = 0, near = 0, cam = 0;
                void Measure(Vector2 eye, float d)
                {
                    drawn.Look(eye);
                    double here = 0;
                    foreach (var p in plotPoints) here = Math.Max(here, Off(drawn, p));
                    plot = Math.Max(plot, here);
                    foreach (var p in housePoints)
                    {
                        double e = Off(drawn, p);
                        home = Math.Max(home, e);
                        here = Math.Max(here, e);
                    }
                    if (d <= 100) near = Math.Max(near, here);
                }
                foreach (var dir in new[] { Vector2.UnitX, -Vector2.UnitX, Vector2.UnitY, -Vector2.UnitY })
                {
                    for (float d = 0; d <= 600; d += 4) Measure(at + dir * d, d);
                    for (float d = 600; d >= 0; d -= 4) Measure(at + dir * d, d);
                }
                // the default camera looking at the sawmill: the selection point 12.6 units toward the camera (Godot's +z)
                var fresh = new DrawnTerrain(mesher, chain);
                fresh.Look(at + new Vector2(0, 12.6f));
                foreach (var p in all) cam = Math.Max(cam, Off(fresh, p));
                // the eye far away: every block at its coarsest but the kept ones
                var far = new DrawnTerrain(mesher, chain);
                far.Look(at + new Vector2(5000, 5000));
                int tris = 0;
                for (int b = 0; b < mesher.Grid.Count; b++)
                {
                    var (min, max) = mesher.Grid.Rects[b];
                    if (Vector2.Distance((min + max) / 2, at) < 150) tris += far.Triangles(b);
                }
                return (plot, home, near, cam, tris);
            }

            mesher.Scales = new TerrainLodScales(mesher, chain, shape);
            var off = Sweep();
            var blocks = mesher.BlocksUnder(area).ToList();
            var rebuilt = mesher.Scales!.Keep(blocks, true);
            var sw = System.Diagnostics.Stopwatch.StartNew();
            long bytes = 0;
            foreach (int b in blocks) bytes += mesher.BuildBlock(b, chain, 0).Bytes;
            buildMs = Math.Max(buildMs, sw.Elapsed.TotalMilliseconds / blocks.Count);
            keptBytes = Math.Max(keptBytes, bytes / blocks.Count);
            var on = Sweep();
            worstBefore = Math.Max(worstBefore, off.Plot);
            houseBefore = Math.Max(houseBefore, off.House);
            cameraBefore = Math.Max(cameraBefore, off.Camera);
            worstAfter = Math.Max(worstAfter, on.Plot);
            houseAfter = Math.Max(houseAfter, on.House);
            cameraAfter = Math.Max(cameraAfter, on.Camera);
            extraTriangles = Math.Max(extraTriangles, on.Far - off.Far);
            nearBefore = Math.Max(nearBefore, off.Near);
            keptBlocks = Math.Max(keptBlocks, blocks.Count);
            rebuiltBlocks = Math.Max(rebuiltBlocks, rebuilt.Count);
        }
        output.WriteLine(string.Create(System.Globalization.CultureInfo.InvariantCulture,
            $"{detail} ground {groundDetail} {(shape ? "Shape" : "Distance")}: ground leaves the kept band under the plot {worstBefore:0.000} before, {worstAfter:0.0000} after; " +
            $"under the house's base {houseBefore:0.000} before, {houseAfter:0.0000} after; either with the eye within 100: {nearBefore:0.000} before; " +
            $"at the default camera {cameraBefore:0.000} before, {cameraAfter:0.0000} after; house base outside the plot box: {outside}; " +
            $"{keptBlocks} blocks kept ({rebuiltBlocks} rebuilt), {extraTriangles} more triangles within 150 with the eye far away; " +
            $"{buildMs:0.00} ms to build a kept block at the finest level, {keptBytes / 1024} KB kept on the CPU per block"));
        Assert.False(outside);
        // the finer levels blend each vertex by its own distance from the eye, so a blended triangle leaves the band between the
        // two levels' surfaces by a second-order amount (about a millimetre on this hill)
        Assert.InRange(worstAfter, 0, 2e-3);
        Assert.InRange(houseAfter, 0, 2e-3);
    }
}
