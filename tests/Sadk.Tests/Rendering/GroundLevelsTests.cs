using System.Numerics;
using Core.Game.Rendering;
using Core.Game.Rendering.Terrain;
using Sadk.Formats.Map;
using Sadk.Formats.Settings;
using Xunit.Abstractions;

namespace Sadk.Tests.Rendering;

/// <summary>
/// The layers laid on the ground follow the terrain's levels of detail (<see cref="GroundLevels"/>; docs/remake/renderer.md
/// §10.3, §15.1): a street vertex laid on the drawn surface, moved by its offset at the level its block is drawn at and
/// blended as the terrain's vertices blend (shaders/terrain/lod.gdshaderinc), lies on the terrain as drawn
/// (<see cref="DrawnTerrain"/>), where laid on the finest surface alone it sank under the coarser levels away from the eye.
/// </summary>
public class GroundLevelsTests(ITestOutputHelper output)
{
    static readonly (float X, float H, float Z) Scaling = (1.5f, 0.001f, 1.2990375f);

    // 16 × 16 cells of hills and valleys: concave and convex ground, where the coarser levels lie above and below the finest
    static S2mMap Valleys()
    {
        const int w = 16, h = 16;
        var m = new S2mMap { Width = w, Height = h, VertexWidth = 4 * w + 1, VertexHeight = 4 * h + 1 };
        m.Heights = new int[m.VertexWidth * m.VertexHeight];
        for (int vy = 0; vy < m.VertexHeight; vy++)
            for (int vx = 0; vx < m.VertexWidth; vx++)
                m.Heights[vy * m.VertexWidth + vx] = (int)(2500 * MathF.Sin(vx * 0.41f) * MathF.Cos(vy * 0.29f) + 900 * MathF.Cos(vx * 1.3f + vy * 0.7f)) + 30 * vx;
        m.Patterns = new int[w * h];
        Array.Fill(m.Patterns, 1);
        return m;
    }

    static (MapGeometry Geometry, TerrainMesher Mesher) Build(S2mMap map)
    {
        var g = new MapGeometry(map, Scaling);
        var grass = new TerrainPattern { Name = "grass", Rank = 0 };
        var mesher = new TerrainMesher(g.Map, Scaling, TerrainMesher.BuildRecords(new (int, string?)[] { (1, "grass") }, new[] { grass }), g.Surface);
        return (g, mesher);
    }

    [Theory]
    [InlineData(TerrainDetail.Faithful, false)]
    [InlineData(TerrainDetail.Low, false)]
    [InlineData(TerrainDetail.Moderate, false)]
    [InlineData(TerrainDetail.High, true)]
    [InlineData(TerrainDetail.VeryHigh, false)]
    public void AStreetVertexLiesOnTheLevelTheTerrainDrawsUnderIt(TerrainDetail detail, bool shape)
    {
        var (g, mesher) = Build(Valleys());
        var chain = TerrainLodChain.For(detail, 50, Scaling.X, Scaling.Z);
        g.HeightMode = chain.Mode;
        var scales = chain.Faithful && !shape ? null : new TerrainLodScales(mesher, chain, shape);
        mesher.Scales = scales;
        var s = g.Surface;
        // inside the cell quads the blocks draw (grid space: the cells' sample vertices are 4 steps apart, the last cell's at 60)
        var rng = new Random(7);
        float last = 4 * (g.Map.Width - 1) - 2;
        var points = Enumerable.Range(0, 400).Select(_ =>
        {
            float gx = 2 + (float)rng.NextDouble() * (last - 2), gy = 2 + (float)rng.NextDouble() * (last - 2);
            return new Vector2(s.X(gx), s.Z(gy));
        }).ToList();
        var centre = new Vector2(s.X(last / 2), s.Z(last / 2));
        var drawn = new DrawnTerrain(mesher, chain);
        float laidWorst = 0, finestWorst = 0, edgeWorst = 0;
        var levelsSeen = new HashSet<int>();
        // the eye swept from the map's middle out past every band, so each block is drawn at each level and blends between them
        for (float d = 0; d <= 1.2f * chain.BandEnds[^2] + 60; d += chain.LodDistance / 8)
        {
            var eye = centre + new Vector2(d, d / 4);
            drawn.Look(eye);
            foreach (var p in points)
            {
                float y = drawn.HeightAt(p) ?? throw new InvalidOperationException($"no drawn triangle at {p}");
                var v = GroundLevels.At(s, chain, g.Map.Width, g.Map.Height, p.X, p.Y);
                int block = (int)v.Extra.Z * mesher.Grid.Columns + (int)v.Extra.Y;
                levelsSeen.Add(drawn.Levels[block]);
                var texel = GroundLevels.Texel(chain, scales, block, drawn.Levels[block], drawn.Stitch[block]);
                float surface = g.HeightAt(p.X, p.Y);
                float laid = surface + GroundLevels.Offset(v, texel, eye, p, morph: !chain.Faithful);
                // within a fine step of a block edge the stitch may take the neighbour's edge (GroundLevels' [inferred])
                bool nearEdge = NearBlockEdge(s, p);
                if (nearEdge) edgeWorst = MathF.Max(edgeWorst, MathF.Abs(laid - y));
                else laidWorst = MathF.Max(laidWorst, MathF.Abs(laid - y));
                finestWorst = MathF.Max(finestWorst, MathF.Abs(surface - y));
            }
        }
        output.WriteLine($"{detail} shape={shape}: levels seen {string.Join(",", levelsSeen.Order())}; worst off the drawn terrain: " +
                         $"laid on the levels {laidWorst:0.0000} (by block edges {edgeWorst:0.000}), on the finest surface {finestWorst:0.000}");
        Assert.Equal(chain.Count, levelsSeen.Count);
        // the finest surface alone lies a visible way off the coarser levels; on the levels the street follows them
        Assert.True(finestWorst > 0.5f, $"the map should make the levels differ: {finestWorst}");
        Assert.InRange(laidWorst, 0, 0.05f);
        // by the edges the refined stitch and the shared edge vertices' blend differ a little from the block's level; the
        // faithful stitch is carried exactly
        Assert.InRange(edgeWorst, 0, chain.Faithful ? 1e-3f : 0.1f);
    }

    // within one fine step of a block's edge (blocks are 16 fine steps square; odd rows are shifted half a step)
    static bool NearBlockEdge(TerrainSurface s, Vector2 xz)
    {
        var p = s.ToGrid(xz.X, xz.Y);
        float row = p.Y, column = p.X - 0.5f * ((int)MathF.Floor(p.Y) & 1);
        float Off(float v) { float r = v % MapGeometry.BlockVertexSteps; return MathF.Min(r, MapGeometry.BlockVertexSteps - r); }
        return Off(row) < 1.5f || Off(column) < 2f;
    }

    [Fact]
    public void AVertexKnowsItsBlockAndAMeshWithoutLevelsStays()
    {
        var (g, mesher) = Build(Valleys());
        var chain = TerrainLodChain.For(TerrainDetail.VeryHigh, 50, Scaling.X, Scaling.Z);
        var s = g.Surface;
        // a point inside each block's middle quad gets that block
        for (int b = 0; b < mesher.Grid.Count; b++)
        {
            var (x0, y0, _, _) = mesher.CellRect(b);
            var a = TerrainMesher.Corner(new Cell(x0 + 1, y0 + 1));
            var c = TerrainMesher.Corner(new Cell(x0 + 2, y0 + 2));
            var mid = (a + c) / 2;
            var extra = GroundLevels.At(s, chain, g.Map.Width, g.Map.Height, s.X(mid.X), s.Z(mid.Y)).Extra;
            Assert.Equal(b, (int)extra.Z * mesher.Grid.Columns + (int)extra.Y);
            Assert.Equal(GroundLevels.Carries, extra.W);
        }
        // the finest refined level is the surface itself at its own vertices, and a vertex carrying no levels does not move
        var v = TerrainMesher.Corner(new Cell(5, 6));
        var at = GroundLevels.At(s, chain, g.Map.Width, g.Map.Height, s.X(v.X), s.Z(v.Y));
        Assert.InRange(MathF.Abs(at.Offsets.X), 0, 1e-4f);
        Assert.Equal(0, GroundLevels.Offset(at with { Extra = at.Extra with { W = 1 } }, new Vector4(2, 0, 0, 0), Vector2.Zero, Vector2.Zero, true));
        Assert.Equal(0, GroundLevels.Offset(at with { Extra = at.Extra with { W = 0 } }, new Vector4(2, 0, 0, 0), Vector2.Zero, Vector2.Zero, true));
    }
}
