using Core.Game.Rendering;
using Core.Game.Rendering.Buildings;
using Core.Game.Rendering.Terrain;
using Godot;
using Sadk.Formats.Map;
using Sadk.Presentation.Rendering;
using Xunit;
using Xunit.Abstractions;

namespace Sadk.Tests.Renderer;

/// <summary>
/// A ground decal's mesh as it is drawn (<see cref="DecalMeshes.Subdivide"/>, renderer.md §13.1 "Ground decal"): split into
/// triangles small enough that, with every vertex on the terrain level drawn under it (<c>shaders/terrain/drawn.gdshaderinc</c>,
/// <see cref="TerrainSurface.LevelHeight"/> on the CPU), the mesh stays within its pull toward the eye of the terrain's
/// triangles between its vertices.
/// </summary>
public sealed class DecalMeshTests(ITestOutputHelper output)
{
    static readonly (float X, float H, float Z) Scaling = (1.5f, 0.001f, 1.2990375f);

    // a square of side s at the model's origin as two triangles, its texture coordinates 0..1 with u along +x, v along +z
    static (Vector3[] P, Vector2[] Uv, Vector3[] N) Square(float s) => (
        new[] { new Vector3(0, 0, 0), new Vector3(s, 0, 0), new Vector3(0, 0, s), new Vector3(s, 0, 0), new Vector3(s, 0, s), new Vector3(0, 0, s) },
        new[] { new Vector2(0, 0), new Vector2(1, 0), new Vector2(0, 1), new Vector2(1, 0), new Vector2(1, 1), new Vector2(0, 1) },
        Enumerable.Repeat(Vector3.Up, 6).ToArray());

    static float Area(IReadOnlyList<Vector3> p)
    {
        float a = 0;
        for (int i = 0; i < p.Count; i += 3)
            a += MathF.Abs((p[i + 1].X - p[i].X) * (p[i + 2].Z - p[i].Z) - (p[i + 2].X - p[i].X) * (p[i + 1].Z - p[i].Z)) / 2;
        return a;
    }

    [Theory]
    [InlineData(9f, 0.75f)]
    [InlineData(9f, 2f)]
    [InlineData(1f, 0.3f)]
    [InlineData(0.5f, 0.75f)]
    public void NoEdgeIsLongerAndTheMeshCoversTheSameGround(float side, float maxEdge)
    {
        var (p, uv, n) = Square(side);
        var (sp, suv, sn) = DecalMeshes.Subdivide(p, uv, n, maxEdge);
        Assert.Equal(0, sp.Length % 3);
        Assert.Equal(sp.Length, suv.Length);
        Assert.Equal(sp.Length, sn.Length);
        for (int i = 0; i < sp.Length; i += 3)
            for (int e = 0; e < 3; e++)
            {
                var d = sp[i + (e + 1) % 3] - sp[i + e];
                Assert.True(MathF.Sqrt(d.X * d.X + d.Z * d.Z) <= maxEdge + 1e-4f, $"an edge of {d.Length()} over {maxEdge}");
            }
        Assert.Equal(side * side, Area(sp), 3);
        // the square maps u along x and v along z: every vertex keeps that
        for (int i = 0; i < sp.Length; i++)
        {
            Assert.Equal(sp[i].X / side, suv[i].X, 4);
            Assert.Equal(sp[i].Z / side, suv[i].Y, 4);
            Assert.Equal(Vector3.Up, sn[i]);
        }
        // a mesh already fine enough comes back as it is
        if (maxEdge >= side * 1.5f) Assert.Equal(p, sp);
    }

    [Fact]
    public void TwoTrianglesSplitTheirSharedEdgeAlike()
    {
        // a long thin triangle beside a small one: only the long one's own edges need many cuts
        var p = new[]
        {
            new Vector3(0, 0, 0), new Vector3(8, 0, 0), new Vector3(0, 0, 1),
            new Vector3(8, 0, 0), new Vector3(8.5f, 0, 1), new Vector3(0, 0, 1),
        };
        var uv = p.Select(v => new Vector2(v.X, v.Z)).ToArray();
        var (sp, _, _) = DecalMeshes.Subdivide(p, uv, Enumerable.Repeat(Vector3.Up, 6).ToArray(), 0.75f);
        // no vertex of the result lies inside an edge of another triangle: the mesh is closed
        var vertices = sp.Distinct().ToArray();
        for (int i = 0; i < sp.Length; i += 3)
            for (int e = 0; e < 3; e++)
            {
                Vector3 a = sp[i + e], b = sp[i + (e + 1) % 3];
                foreach (var v in vertices)
                {
                    if (v == a || v == b) continue;
                    float t = (v - a).Dot(b - a) / (b - a).LengthSquared();
                    if (t <= 1e-4f || t >= 1 - 1e-4f) continue;
                    Assert.True((a + (b - a) * t - v).Length() > 1e-4f, $"vertex {v} lies inside the edge {a} .. {b}");
                }
            }
        Assert.Equal(Area(p), Area(sp), 3);
    }

    [Fact]
    public void ALongestEdgeMustBePositive() =>
        Assert.Throws<ArgumentOutOfRangeException>(() => { var (p, uv, n) = Square(1); DecalMeshes.Subdivide(p, uv, n, 0); });

    // 8 × 8 cells of rolling hills (KeptGroundTests' ground without its levelled plot)
    static S2mMap Hills()
    {
        const int w = 8, h = 8;
        var m = new S2mMap { Width = w, Height = h, VertexWidth = 4 * w + 1, VertexHeight = 4 * h + 1 };
        m.Heights = new int[m.VertexWidth * m.VertexHeight];
        for (int vy = 0; vy < m.VertexHeight; vy++)
            for (int vx = 0; vx < m.VertexWidth; vx++)
                m.Heights[vy * m.VertexWidth + vx] = (int)(2000 * MathF.Sin(vx * 0.37f) * MathF.Cos(vy * 0.23f)) + 40 * vx;
        m.Patterns = new int[w * h];
        Array.Fill(m.Patterns, 1);
        return m;
    }

    /// <summary>
    /// A plot of 9 by 9 units split as it is drawn, every vertex on a terrain level: between its vertices (the triangles'
    /// centres and edge middles) it leaves that level's surface by less than the decal shader's pull toward the eye
    /// (<c>depth_bias</c> 0.1), on hills steeper than a plot's rim meets, at every level of every terrain detail.
    /// </summary>
    [Theory]
    [InlineData(TerrainDetail.Faithful)]
    [InlineData(TerrainDetail.Low)]
    [InlineData(TerrainDetail.Moderate)]
    [InlineData(TerrainDetail.High)]
    [InlineData(TerrainDetail.VeryHigh)]
    public void BetweenItsVerticesTheMeshStaysWithinItsPull(TerrainDetail detail)
    {
        var g = new MapGeometry(Hills(), Scaling);
        var s = g.Surface;
        var chain = TerrainLodChain.For(detail, 50, Scaling.X, Scaling.Z);
        var (p, uv, n) = Square(9);
        var (sp, _, _) = DecalMeshes.Subdivide(p, uv, n, DecalMeshes.EdgeSteps * g.StepX);
        var (x0, x1, z0, z1) = g.Extent;
        Span<System.Numerics.Vector2> corners = stackalloc System.Numerics.Vector2[3];
        Span<float> weights = stackalloc float[3];
        float worst = 0;
        foreach (int resolution in chain.Resolutions)
        {
            var mode = resolution <= TerrainLayer.FineResolution ? SurfaceMode.Flat : chain.Mode;
            float Height(Vector3 at, Span<System.Numerics.Vector2> c, Span<float> w) => s.LevelHeight(s.ToGrid(at.X, at.Z), resolution, mode, c, w);
            // the plot at three places of the hills
            foreach (var origin in new[] { new Vector3(x0 + 6, 0, z0 + 6), new Vector3((x0 + x1) / 2 - 4.5f, 0, (z0 + z1) / 2 - 4.5f), new Vector3(x1 - 16, 0, z1 - 17) })
                for (int i = 0; i < sp.Length; i += 3)
                {
                    Vector3 a = sp[i] + origin, b = sp[i + 1] + origin, c = sp[i + 2] + origin;
                    float ha = Height(a, corners, weights), hb = Height(b, corners, weights), hc = Height(c, corners, weights);
                    void At(float wa, float wb, float wc, Span<System.Numerics.Vector2> cs, Span<float> ws)
                    {
                        var q = a * wa + b * wb + c * wc;
                        worst = MathF.Max(worst, MathF.Abs(wa * ha + wb * hb + wc * hc - Height(q, cs, ws)));
                    }
                    At(1 / 3f, 1 / 3f, 1 / 3f, corners, weights);
                    At(0.5f, 0.5f, 0, corners, weights);
                    At(0, 0.5f, 0.5f, corners, weights);
                    At(0.5f, 0, 0.5f, corners, weights);
                }
        }
        output.WriteLine($"{detail}: {sp.Length / 3} triangles a plot of 9 x 9, at most {worst:0.0000} from the level's surface between vertices");
        Assert.True(worst < 0.1f, $"{detail}: {worst} from the drawn level between the mesh's vertices");
    }

    [Theory]
    [InlineData(TerrainDetail.Faithful)]
    [InlineData(TerrainDetail.Low)]
    [InlineData(TerrainDetail.Moderate)]
    [InlineData(TerrainDetail.High)]
    [InlineData(TerrainDetail.VeryHigh)]
    public void TheChainsGlobalCarriesItsLevels(TerrainDetail detail)
    {
        var chain = TerrainLodChain.For(detail, 50, Scaling.X, Scaling.Z);
        var v = chain.GlobalValue();
        Assert.Equal(chain.Count, v.Y);
        Assert.Equal(chain.MirrorLevel, v.Z);
        // as shaders/terrain/drawn.gdshaderinc reads it (tg_chain_resolution)
        for (int l = 0; l < chain.Count; l++) Assert.Equal(chain.Resolutions[l], (v.X >> (5 * l)) & 31);
    }
}
