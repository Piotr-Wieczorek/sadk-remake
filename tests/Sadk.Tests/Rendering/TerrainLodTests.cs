using System.Numerics;
using Core.Game.Rendering.Terrain;
using Sadk.Formats.Map;
using Sadk.Formats.Settings;

namespace Sadk.Tests.Rendering;

/// <summary>
/// core.game's terrain surface and levels of detail (docs/remake/renderer.md §10.2, §10.3; the original's levels:
/// sadk-resurrected docs/sim/rendering.md §3.3) on small made-up maps.
/// </summary>
public class TerrainLodTests
{
    static readonly (float X, float H, float Z) Scaling = (1.5f, 0.001f, 1.2990375f);

    static S2mMap Map(int w, int h, Func<int, int, int> height, Func<int, int, int>? pattern = null)
    {
        var m = new S2mMap { Width = w, Height = h, VertexWidth = 4 * w + 1, VertexHeight = 4 * h + 1 };
        m.Heights = new int[m.VertexWidth * m.VertexHeight];
        for (int vy = 0; vy < m.VertexHeight; vy++)
            for (int vx = 0; vx < m.VertexWidth; vx++) m.Heights[vy * m.VertexWidth + vx] = height(vx, vy);
        m.Patterns = new int[w * h];
        for (int y = 0; y < h; y++)
            for (int x = 0; x < w; x++) m.Patterns[y * w + x] = pattern?.Invoke(x, y) ?? 1;
        return m;
    }

    // rolling hills with a few steep steps
    static int Hills(int vx, int vy) => (int)(2000 * MathF.Sin(vx * 0.37f) * MathF.Cos(vy * 0.23f)) + (vx % 7 == 0 ? 1500 : 0);

    static TerrainMesher Mesher(S2mMap m)
    {
        var grass = new TerrainPattern { Name = "grass", Rank = 0 };
        var rock = new TerrainPattern { Name = "rock", Rank = 1 };
        return new TerrainMesher(m, Scaling, TerrainMesher.BuildRecords(new (int, string?)[] { (1, "grass"), (2, "rock") }, new[] { grass, rock }));
    }

    static TerrainLodChain Chain(TerrainDetail d) => TerrainLodChain.For(d, 50, Scaling.X, Scaling.Z);

    [Fact]
    public void BothSurfacesPassThroughEverySample()
    {
        var s = new TerrainSurface(Map(6, 6, Hills), Scaling);
        for (int vy = 0; vy < s.VertexHeight; vy++)
            for (int vx = 0; vx < s.VertexWidth; vx++)
                foreach (var mode in new[] { SurfaceMode.Flat, SurfaceMode.Smooth })
                    Assert.Equal(s.Sample(vx, vy), s.At(TerrainSurface.GridPoint(vx, vy), mode).Height, 4);
    }

    [Fact]
    public void TheSmoothSurfaceNeverLeavesItsTrianglesRangeAndIsCrackFree()
    {
        var s = new TerrainSurface(Map(6, 6, Hills), Scaling);
        var rng = new Random(5);
        for (int k = 0; k < 4000; k++)
        {
            var p = new Vector2((float)rng.NextDouble() * (s.VertexWidth - 1), (float)rng.NextDouble() * (s.VertexHeight - 1));
            s.Locate(p, out var a, out var b, out var c, out _, out _, out _);
            float lo = MathF.Min(s.Sample(a.X, a.Y), MathF.Min(s.Sample(b.X, b.Y), s.Sample(c.X, c.Y)));
            float hi = MathF.Max(s.Sample(a.X, a.Y), MathF.Max(s.Sample(b.X, b.Y), s.Sample(c.X, c.Y)));
            float h = s.At(p, SurfaceMode.Smooth).Height;
            Assert.InRange(h, lo - 1e-4f, hi + 1e-4f);
        }
        // across a shared edge the two patches give the same height: approach an edge point from both sides
        for (int vy = 1; vy < s.VertexHeight - 2; vy += 3)
            for (int vx = 1; vx < s.VertexWidth - 2; vx += 3)
            {
                var p0 = TerrainSurface.GridPoint(vx, vy);
                var p1 = TerrainSurface.GridPoint(vx + 1, vy);         // a row edge, shared by the triangles above and below
                var mid = Vector2.Lerp(p0, p1, 0.37f);
                float above = s.At(mid + new Vector2(0, 1e-3f), SurfaceMode.Smooth).Height;
                float below = s.At(mid - new Vector2(0, 1e-3f), SurfaceMode.Smooth).Height;
                // 1.3 mm apart across the edge: equal but for the slope over that distance
                Assert.InRange(MathF.Abs(above - below), 0, 0.005f);
            }
    }

    [Fact]
    public void ALevelPlotStaysLevel()
    {
        // a flat square of 20 x 20 vertices in hilly ground: inside it the smooth surface is the plateau
        var s = new TerrainSurface(Map(10, 10, (vx, vy) => vx is >= 10 and < 30 && vy is >= 10 and < 30 ? 500 : Hills(vx, vy)), Scaling);
        var rng = new Random(3);
        for (int k = 0; k < 500; k++)
        {
            var p = new Vector2(13 + (float)rng.NextDouble() * 13, 13 + (float)rng.NextDouble() * 13);
            var (h, n) = s.At(p, SurfaceMode.Smooth);
            Assert.Equal(0.5f, h, 4);
            Assert.True(n.Y > 0.9999f);
        }
    }

    [Fact]
    public void TheSmoothLightIsContinuousAcrossEdges()
    {
        var s = new TerrainSurface(Map(6, 6, Hills), Scaling);
        for (int vy = 1; vy < s.VertexHeight - 2; vy += 2)
            for (int vx = 1; vx < s.VertexWidth - 2; vx += 2)
            {
                var mid = Vector2.Lerp(TerrainSurface.GridPoint(vx, vy), TerrainSurface.GridPoint(vx + 1, vy), 0.41f);
                var above = s.At(mid + new Vector2(0, 1e-4f), SurfaceMode.Smooth).Normal;
                var below = s.At(mid - new Vector2(0, 1e-4f), SurfaceMode.Smooth).Normal;
                Assert.True(Vector3.Dot(above, below) > 0.9999f, $"{above} vs {below}");
            }
        // at a sample vertex the normal is the vertex's smooth normal, whichever triangle it is reached from
        var v = TerrainSurface.GridPoint(9, 9);
        foreach (var d in new[] { new Vector2(1e-4f, 0), new Vector2(-1e-4f, 0), new Vector2(0, 1e-4f), new Vector2(0, -1e-4f) })
            Assert.True(Vector3.Dot(s.At(v + d, SurfaceMode.Smooth).Normal, s.SmoothNormal(9, 9)) > 0.9999f);
    }

    [Fact]
    public void AStraightRampStaysStraight()
    {
        // heights linear in grid space (odd rows' half step included): every edge's samples in line are collinear
        var s = new TerrainSurface(Map(6, 6, (vx, vy) => 300 * vx + 150 * (vy & 1) + 100 * vy), Scaling);
        var rng = new Random(11);
        for (int k = 0; k < 2000; k++)
        {
            var p = new Vector2((float)rng.NextDouble() * (s.VertexWidth - 1), (float)rng.NextDouble() * (s.VertexHeight - 1));
            Assert.InRange(MathF.Abs(s.At(p, SurfaceMode.Flat).Height - s.At(p, SurfaceMode.Smooth).Height), 0, 1e-4f);
        }
    }

    [Fact]
    public void AStepStaysMonotone()
    {
        // a cliff across the rows: along every row the smooth height never turns back
        var s = new TerrainSurface(Map(6, 6, (vx, vy) => vx < 10 ? 0 : vx < 12 ? 1500 : 3000), Scaling);
        for (int vy = 0; vy < s.VertexHeight; vy++)
        {
            float last = float.MinValue;
            for (float u = 0.5f; u < s.VertexWidth - 2; u += 0.05f)
            {
                float h = s.At(new Vector2(u, vy), SurfaceMode.Smooth).Height;
                Assert.InRange(h, -1e-4f, 3.0001f);
                Assert.True(h >= last - 1e-4f, $"row {vy} at {u}: {h} after {last}");
                last = h;
            }
        }
    }

    [Fact]
    public void TheFaithfulChainIsTheOriginals()
    {
        var c = Chain(TerrainDetail.Faithful);
        // lodDistance = 50 * 5.25 + 1.15 * sqrt(6² + 5.196²) = 262.5 + 9.128
        Assert.Equal(271.628f, c.LodDistance, 2);
        Assert.Equal(new[] { 4, 2, 1 }, c.Resolutions);
        Assert.Equal(0, c.OriginalLevel(135.7f));
        Assert.Equal(1, c.OriginalLevel(135.9f));
        Assert.Equal(1, c.OriginalLevel(407.3f));
        Assert.Equal(2, c.OriginalLevel(407.5f));
        Assert.Equal(2, c.OriginalLevel(5000));
        Assert.All(c.Morph, m => Assert.Equal(TerrainLodChain.Never, m.Start));
        Assert.Equal(SurfaceMode.Flat, c.Mode);
    }

    [Theory]
    [InlineData(TerrainDetail.Low, new[] { 4, 2, 1 })]
    [InlineData(TerrainDetail.Moderate, new[] { 8, 4, 2, 1 })]
    [InlineData(TerrainDetail.High, new[] { 12, 4, 2, 1 })]
    [InlineData(TerrainDetail.VeryHigh, new[] { 16, 8, 4, 2, 1 })]
    public void TheRefinedChainsStepDownToTheOriginalsLevels(TerrainDetail d, int[] resolutions)
    {
        var c = Chain(d);
        Assert.Equal(resolutions, c.Resolutions);
        Assert.Equal(SurfaceMode.Smooth, c.Mode);
        // the original's coarser levels keep their ends; every level but the last blends into the next before its end
        Assert.Equal(0.5f * c.LodDistance, c.BandEnds[Array.IndexOf(resolutions, 4)], 3);
        Assert.Equal(1.5f * c.LodDistance, c.BandEnds[Array.IndexOf(resolutions, 2)], 3);
        for (int i = 0; i < c.Count - 1; i++)
        {
            Assert.True(c.Morph[i].Start < c.Morph[i].End);
            Assert.Equal(c.BandEnds[i], c.Morph[i].End);
            if (i > 0) Assert.True(c.Morph[i].Start > c.BandEnds[i - 1]);
        }
    }

    [Fact]
    public void FaithfulSelectionAndStitchingFollowTheOriginal()
    {
        var mesher = Mesher(Map(40, 8, Hills));
        var chain = Chain(TerrainDetail.Faithful);
        var sel = new TerrainLodSelector(mesher.Grid, chain);
        var eye = mesher.Grid.Centres[0];
        sel.Update(eye);
        for (int b = 0; b < mesher.Grid.Count; b++)
            Assert.Equal(chain.OriginalLevel(Vector2.Distance(mesher.Grid.Centres[b], eye)), sel.Levels[b]);
        // of two neighbours with different levels the finer stitches toward the coarser; level 2 never stitches
        for (int b = 0; b < mesher.Grid.Count; b++)
            for (int side = 0; side < 4; side++)
            {
                int n = mesher.Grid.Neighbour(b, side);
                bool expected = n >= 0 && sel.Levels[b] < sel.Levels[n] && sel.Levels[b] <= 1;
                Assert.Equal(expected, (sel.Stitch[b] & (1 << side)) != 0);
            }
        Assert.Contains(sel.Levels, l => l == 1);
    }

    [Fact]
    public void TheRefinedSelectionKeepsNeighboursWithinOneLevel()
    {
        var mesher = Mesher(Map(60, 60, Hills));
        var sel = new TerrainLodSelector(mesher.Grid, Chain(TerrainDetail.VeryHigh));
        sel.Update(mesher.Grid.Centres[0]);
        for (int b = 0; b < mesher.Grid.Count; b++)
            for (int side = 0; side < 4; side++)
            {
                int n = mesher.Grid.Neighbour(b, side);
                if (n >= 0) Assert.True(Math.Abs(sel.Levels[b] - sel.Levels[n]) <= 1);
            }
        Assert.Equal(0, sel.Levels[0]);
    }

    [Theory]
    [InlineData(TerrainDetail.Faithful, 0)]
    [InlineData(TerrainDetail.Low, 0)]
    [InlineData(TerrainDetail.Moderate, 1)]
    [InlineData(TerrainDetail.High, 1)]
    [InlineData(TerrainDetail.VeryHigh, 2)]
    public void TheMirrorDrawsNothingFinerThanTheFineGridAndNoCracks(TerrainDetail detail, int mirrorLevel)
    {
        // renderer.md §8.3: the mirror draws the blocks the main view draws finer than the fine grid at the fine grid's level
        // (the original's finest), every other block as the main view; wherever the eye is, two neighbours in the mirror are
        // within one level, and exactly the finer of two different ones stitches toward the other (the main view's rule)
        var mesher = Mesher(Map(60, 60, Hills));
        var chain = Chain(detail);
        Assert.Equal(mirrorLevel, chain.MirrorLevel);
        Assert.Equal(TerrainLayer.FineResolution, chain.Resolutions[chain.MirrorLevel]);
        var sel = new TerrainLodSelector(mesher.Grid, chain);
        int clamped = 0;
        foreach (int at in new[] { 0, mesher.Grid.Count / 2 + mesher.Grid.Columns / 3, mesher.Grid.Count - 1 })
        {
            sel.Update(mesher.Grid.Centres[at]);
            var mirror = Enumerable.Range(0, mesher.Grid.Count).Select(b => chain.InMirror(sel.Levels[b], sel.Stitch[b])).ToArray();
            for (int b = 0; b < mesher.Grid.Count; b++)
            {
                Assert.True(mirror[b].Level >= chain.MirrorLevel);
                if (sel.Levels[b] >= chain.MirrorLevel) Assert.Equal((sel.Levels[b], sel.Stitch[b]), mirror[b]);
                else clamped++;
                for (int side = 0; side < 4; side++)
                {
                    int n = mesher.Grid.Neighbour(b, side);
                    if (n < 0) continue;
                    Assert.True(Math.Abs(mirror[b].Level - mirror[n].Level) <= 1);
                    Assert.Equal(mirror[b].Level < mirror[n].Level, (mirror[b].Stitch & (1 << side)) != 0);
                }
            }
        }
        Assert.Equal(mirrorLevel > 0, clamped > 0);
    }

    [Fact]
    public void AFaithfulStitchAveragesTheOddEdgeVertices()
    {
        var mesher = Mesher(Map(12, 8, Hills));
        var chain = Chain(TerrainDetail.Faithful);
        var fine = mesher.BuildBlock(0, chain, 0);
        // block 0's x + 1 side (1) stitched: its odd edge vertices take their two edge neighbours' average height
        var merged = mesher.Merge(0, new[] { fine }, _ => 1 << 1, b => b == 0 ? 0 : 1, chain);
        var plain = mesher.Merge(0, new[] { fine }, _ => 0, _ => 0, chain);
        int moved = 0;
        foreach (var v in fine.Border.Where(v => v.Side == 1))
        {
            var q = Vector2.Lerp(v.P0, v.P1, v.T);
            float x = mesher.Surface.X(q.X), z = mesher.Surface.Z(q.Y);
            int k = (int)MathF.Round(v.T * 4);
            float own = mesher.Surface.HeightAt(x, z, SurfaceMode.Flat);
            var stitched = merged.SelectMany(s => s.Positions).First(p => MathF.Abs(p.X - x) < 1e-3f && MathF.Abs(p.Z - z) < 1e-3f);
            if (k % 2 == 1)
            {
                float h0 = mesher.Surface.At(Vector2.Lerp(v.P0, v.P1, (k - 1) / 4f), SurfaceMode.Flat).Height;
                float h1 = mesher.Surface.At(Vector2.Lerp(v.P0, v.P1, (k + 1) / 4f), SurfaceMode.Flat).Height;
                Assert.Equal((h0 + h1) / 2, stitched.Y, 4);
                moved++;
            }
            else Assert.Equal(own, stitched.Y, 4);
        }
        Assert.True(moved > 0);
        Assert.Equal(plain.Sum(s => s.Positions.Length), merged.Sum(s => s.Positions.Length));
    }

    [Theory]
    [InlineData(TerrainDetail.Moderate)]
    [InlineData(TerrainDetail.High)]
    [InlineData(TerrainDetail.VeryHigh)]
    public void ARefinedStitchPutsTheEdgeOnTheCoarserNeighboursEdge(TerrainDetail d)
    {
        var mesher = Mesher(Map(12, 8, Hills));
        var chain = Chain(d);
        // block 0 one level finer than block 1 (its x + 1 neighbour); block 0's edge must lie on block 1's
        var fine = mesher.BuildBlock(0, chain, 0);
        var coarse = mesher.BuildBlock(1, chain, 1);
        var a = mesher.Merge(0, new[] { fine }, b => b == 0 ? 1 << 1 : 0, b => b == 0 ? 0 : 1, chain);
        var b1 = mesher.Merge(0, new[] { coarse }, _ => 0, b => b == 0 ? 0 : 1, chain);
        var coarseEdge = coarse.Border.Where(v => v.Side == 0).ToList();
        Assert.NotEmpty(coarseEdge);
        foreach (var v in fine.Border.Where(v => v.Side == 1))
        {
            var q = Vector2.Lerp(v.P0, v.P1, v.T);
            float x = mesher.Surface.X(q.X), z = mesher.Surface.Z(q.Y);
            int i = Array.FindIndex(a.SelectMany(s => s.Positions).ToArray(), p => MathF.Abs(p.X - x) < 1e-3f && MathF.Abs(p.Z - z) < 1e-3f);
            var pos = a.SelectMany(s => s.Positions).ElementAt(i);
            var morph = a.SelectMany(s => s.Morph).ElementAt(i);
            // the coarse block's edge at the same x, z: its vertices along the edge, linear between them
            int nn = chain.Resolutions[1];
            float sPos = v.T * nn;
            int s0 = (int)MathF.Floor(sPos + 1e-4f);
            float f = sPos - s0;
            Vector3 CoarseAt(float t)
            {
                var qq = Vector2.Lerp(v.P0, v.P1, t);
                float xx = mesher.Surface.X(qq.X), zz = mesher.Surface.Z(qq.Y);
                return b1.SelectMany(s => s.Positions).First(p => MathF.Abs(p.X - xx) < 1e-3f && MathF.Abs(p.Z - zz) < 1e-3f);
            }
            var expected = f < 1e-4f ? CoarseAt(s0 / (float)nn) : Vector3.Lerp(CoarseAt(s0 / (float)nn), CoarseAt((s0 + 1) / (float)nn), f);
            Assert.Equal(expected.Y, pos.Y, 3);
            // and it blends as the coarser level does: from that level's start distance
            Assert.Equal(chain.Morph[1].Start, morph.W, 2);
        }
    }

    [Fact]
    public void TheRefinedLevelsCarryTheirCoarserPositions()
    {
        var mesher = Mesher(Map(8, 8, Hills));
        var chain = Chain(TerrainDetail.Moderate);
        var block = mesher.BuildBlock(0, chain, 0);
        var part = block.Parts[0];
        Assert.Equal(part.Pos.Count, part.Morph.Count);
        // a vertex that the coarser level has too blends toward itself
        var coarse = mesher.BuildBlock(0, chain, 1);
        var coarseSet = coarse.Parts[0].Pos.Select(p => (MathF.Round(p.X, 3), MathF.Round(p.Z, 3))).ToHashSet();
        int shared = 0;
        for (int i = 0; i < part.Pos.Count; i++)
        {
            var p = part.Pos[i];
            if (!coarseSet.Contains((MathF.Round(p.X, 3), MathF.Round(p.Z, 3)))) continue;
            shared++;
            var m = part.Morph[i];
            Assert.Equal(p.Y, m.Y, 4);
        }
        Assert.Equal(coarse.Parts[0].Pos.Count, shared);
        // and the last level does not blend
        var last = mesher.BuildBlock(0, chain, chain.Count - 1);
        Assert.All(last.Parts[0].Morph, m => Assert.Equal(TerrainLodChain.Never, m.W));
    }
}
