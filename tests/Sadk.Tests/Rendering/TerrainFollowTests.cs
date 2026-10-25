using System.Numerics;
using Core.Game.Rendering;
using Core.Game.Rendering.Terrain;
using Sadk.Formats.Map;
using Sadk.Formats.Settings;
using Xunit.Abstractions;

namespace Sadk.Tests.Rendering;

/// <summary>
/// Meshes laid on the terrain's finest level follow the surface the refined terrain draws (<see cref="TerrainFollow"/>,
/// <c>shaders/terrain/follow.gdshaderinc</c>; docs/remake/renderer.md §10.3, §13): a level's surface as the mesher builds it
/// (<see cref="TerrainSurface.LevelHeight"/>), and a point's follow data against the blended vertices of the level its
/// block is drawn at, as the terrain's vertex shader blends them.
/// </summary>
public class TerrainFollowTests(ITestOutputHelper output)
{
    static readonly (float X, float H, float Z) Scaling = (1.5f, 0.001f, 1.2990375f);

    // 8 × 8 cells of rolling hills with a levelled plot dug into them (a building's ground)
    static S2mMap Map()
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

    static (MapGeometry Geometry, TerrainMesher Mesher) World()
    {
        var g = new MapGeometry(Map(), Scaling);
        var grass = new TerrainPattern { Name = "grass", Rank = 0 };
        var mesher = new TerrainMesher(g.Map, Scaling, TerrainMesher.BuildRecords(new (int, string?)[] { (1, "grass") }, new[] { grass }), g.Surface);
        return (g, mesher);
    }

    // every triangle of a block at a level: its corners, their blend targets and blend distances
    static IEnumerable<(Vector3[] P, Vector4[] Morph, Vector4[] MorphNormal)> Triangles(TerrainMesher mesher, TerrainLodChain chain, int block, int level)
    {
        foreach (var part in mesher.BuildBlock(block, chain, level).Parts)
        {
            if (part.Blend) continue;
            for (int t = 0; t + 2 < part.Idx.Count; t += 3)
            {
                int a = part.Idx[t], b = part.Idx[t + 1], c = part.Idx[t + 2];
                yield return (new[] { part.Pos[a], part.Pos[b], part.Pos[c] },
                    part.Morph.Count > 0 ? new[] { part.Morph[a], part.Morph[b], part.Morph[c] } : Array.Empty<Vector4>(),
                    part.MorphNormal.Count > 0 ? new[] { part.MorphNormal[a], part.MorphNormal[b], part.MorphNormal[c] } : Array.Empty<Vector4>());
            }
        }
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

    [Theory]
    [InlineData(TerrainDetail.Low)]
    [InlineData(TerrainDetail.Moderate)]
    [InlineData(TerrainDetail.High)]
    [InlineData(TerrainDetail.VeryHigh)]
    public void ALevelsSurfaceIsTheOneTheMesherBuildsForIt(TerrainDetail detail)
    {
        var (g, mesher) = World();
        var chain = TerrainLodChain.For(detail, 50, Scaling.X, Scaling.Z);
        var rng = new Random(3);
        Span<Vector2> corners = stackalloc Vector2[3];
        Span<float> weights = stackalloc float[3];
        for (int level = 0; level < chain.Count; level++)
            foreach (int block in new[] { 0, 3 })
                foreach (var (p, _, _) in Triangles(mesher, chain, block, level))
                    foreach (var (q, _) in PointsIn(p, rng, 3))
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
    public void AFollowingPointLiesOnTheBlendedLevelItsBlockIsDrawnAt(TerrainDetail detail, bool shape)
    {
        var (g, mesher) = World();
        // the low preset's ground detail (the narrowest blends the remake's presets draw above the lowest)
        var chain = TerrainLodChain.For(detail, 50, Scaling.X, Scaling.Z, 0.25f);
        if (shape) mesher.Scales = new TerrainLodScales(mesher, chain);
        float Scale(int block, int level) => mesher.Scales?.Scale(block, level) ?? 1;
        var follow = TerrainFollow.For(g, chain)!;
        var rng = new Random(7);
        float sunk = 0, worstAway = 0, floated = 0;
        int tested = 0;
        Span<Vector2> corners = stackalloc Vector2[3];
        Span<float> weights = stackalloc float[3];
        for (int level = 0; level < chain.Count; level++)
        {
            // the eye far to the west, so that the map spans the level's band (its finer levels fully blended)
            float lower = level == 0 ? 0 : chain.BandEnds[level - 1], upper = Math.Min(chain.BandEnds[level], lower + 200);
            for (float d = lower; d <= upper; d += (upper - lower) / 8)
            {
                var eye = new Vector2(-d, 0);
                for (int block = 0; block < mesher.Grid.Count; block++)
                    foreach (var (p, morph, morphNormal) in Triangles(mesher, chain, block, level))
                    {
                        // the terrain's vertex shader: each corner blended by its own distance
                        var drawn = new Vector3[3];
                        var blend = new float[3];
                        bool finer = true, own = true;
                        for (int k = 0; k < 3; k++)
                        {
                            float dist = Vector2.Distance(new Vector2(p[k].X, p[k].Z), eye);
                            // a block is drawn at this level only where its finer levels are fully blended
                            if (level > 0 && dist < chain.Morph[level - 1].End * Scale(block, level - 1)) finer = false;
                            // with Terrain lod="Shape" a vertex on the block's edge blends by the larger scale of the blocks there
                            if (level + 1 < chain.Count && MathF.Abs(morph[k].W - chain.Morph[level].Start * Scale(block, level)) > 1e-2f) own = false;
                            blend[k] = Math.Clamp((dist - morph[k].W) / MathF.Max(morphNormal[k].W - morph[k].W, 1e-3f), 0, 1);
                            drawn[k] = Vector3.Lerp(p[k], new Vector3(morph[k].X, morph[k].Y, morph[k].Z), blend[k]);
                        }
                        if (!finer || !own) continue;
                        foreach (var (q, w) in PointsIn(p, rng, 2))
                        {
                            float terrain = w[0] * drawn[0].Y + w[1] * drawn[1].Y + w[2] * drawn[2].Y;
                            float laid = g.Surface.LevelHeight(g.Surface.ToGrid(q.X, q.Z), chain.Resolutions[0], chain.Mode, corners, weights);
                            float error = laid + Follow(follow, chain, q, eye, level, l => Scale(block, l)) - terrain;
                            sunk = MathF.Max(sunk, -error);
                            floated = MathF.Max(floated, error);
                            // away from the blend's start and end by more than the corners' spread, the first order is exact
                            if (level + 1 < chain.Count)
                            {
                                float inverse = 1 / Scale(block, level), s = chain.Morph[level].Start, width = chain.Morph[level].End - s;
                                float a = (Vector2.Distance(new Vector2(q.X, q.Z), eye) * inverse - s) / width;
                                float spread = TerrainFollow.Reach(chain, Scaling.X, level) * inverse / width;
                                if (MathF.Abs(a) < spread || MathF.Abs(a - 1) < spread) continue;
                            }
                            worstAway = MathF.Max(worstAway, MathF.Abs(error));
                            tested++;
                        }
                    }
            }
        }
        output.WriteLine($"{detail}{(shape ? " Shape" : "")}: {tested} points, sunk at most {sunk:0.00000}, floated at most {floated:0.00000}, "
                         + $"away from the blends' ends {worstAway:0.00000}");
        Assert.True(tested > 1000);
        // a decal lies 0.01 above: it never sinks under the drawn terrain, is exact away from where a blend starts or ends,
        // and floats a little there (on these steep hills more than on the shipped maps' building ground)
        Assert.InRange(sunk, 0, 1e-3f);
        Assert.InRange(worstAway, 0, 1e-3f);
        Assert.InRange(floated, 0, 0.15f);
    }

    // the shader's formula (follow.gdshaderinc) for a block drawn at a level, with the block's blend scales
    static float Follow(TerrainFollow follow, TerrainLodChain chain, Vector3 q, Vector2 eye, int drawn, Func<int, float> scale)
    {
        var (levels, _) = follow.At(q.X, q.Z);
        var to = new Vector2(q.X, q.Z) - eye;
        float dist = to.Length();
        var dir = to / MathF.Max(dist, 1e-4f);
        float y = 0;
        for (int l = 0; l < levels.Length; l++)
        {
            var d = levels[l];
            if (l < drawn) { y += d.X; continue; }
            float inverse = 1 / scale(l), s = chain.Morph[l].Start, w = MathF.Max(chain.Morph[l].End - s, 1e-3f);
            float a = (dist * inverse - s) / w;
            float slope = a > 0 && a < 1 ? inverse / w : 0;
            y += Math.Clamp(a, 0, 1) * d.X + slope * (dir.X * d.Y + dir.Y * d.Z);
            float spread = TerrainFollow.Reach(chain, Scaling.X, l) * inverse / w;
            y += MathF.Max(0, spread - MathF.Abs(a)) * d.W + MathF.Max(0, spread - MathF.Abs(a - 1)) * (d.W - d.X);
            break;
        }
        return y;
    }

    [Fact]
    public void TheFaithfulLookFollowsNothing()
    {
        var (g, _) = World();
        Assert.Null(TerrainFollow.For(g, TerrainLodChain.For(TerrainDetail.Faithful, 50, Scaling.X, Scaling.Z)));
    }
}
