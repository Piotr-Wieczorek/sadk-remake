using System.Numerics;
using Core.Game.Rendering.Terrain;
using Sadk.Formats.Map;
using Sadk.Formats.Settings;

namespace Sadk.Tests.Rendering;

/// <summary>
/// The terrain mesher gives the same block meshes however its work is ordered: one block after the other, or many at
/// once on workers (the batch and the dense levels are built in parallel, renderer.md §10.2).
/// </summary>
public class TerrainDeterminismTests
{
    static readonly (float X, float H, float Z) Scaling = (1.5f, 0.001f, 1.2990375f);

    static S2mMap Map(int w, int h)
    {
        var m = new S2mMap { Width = w, Height = h, VertexWidth = 4 * w + 1, VertexHeight = 4 * h + 1 };
        m.Heights = new int[m.VertexWidth * m.VertexHeight];
        for (int vy = 0; vy < m.VertexHeight; vy++)
            for (int vx = 0; vx < m.VertexWidth; vx++)
                m.Heights[vy * m.VertexWidth + vx] = (int)(2000 * MathF.Sin(vx * 0.37f) * MathF.Cos(vy * 0.23f)) + (vx % 7 == 0 ? 1500 : 0);
        m.Patterns = new int[w * h];
        for (int y = 0; y < h; y++)
            for (int x = 0; x < w; x++) m.Patterns[y * w + x] = (x * 7 + y * 3) % 5 == 0 ? 2 : 1;
        return m;
    }

    static TerrainMesher Mesher(S2mMap m)
    {
        var grass = new TerrainPattern { Name = "grass", Rank = 0 };
        var rock = new TerrainPattern { Name = "rock", Rank = 1 };
        return new TerrainMesher(m, Scaling, TerrainMesher.BuildRecords(new (int, string?)[] { (1, "grass"), (2, "rock") }, new[] { grass, rock }));
    }

    static string Digest(TerrainBlockMesh b)
    {
        using var sha = System.Security.Cryptography.IncrementalHash.CreateHash(System.Security.Cryptography.HashAlgorithmName.SHA256);
        void F(float f) => sha.AppendData(BitConverter.GetBytes(f));
        foreach (var p in b.Parts)
        {
            sha.AppendData(BitConverter.GetBytes(p.Pattern)); sha.AppendData(BitConverter.GetBytes(p.Blend));
            foreach (var v in p.Pos) { F(v.X); F(v.Y); F(v.Z); }
            foreach (var v in p.Nrm) { F(v.X); F(v.Y); F(v.Z); }
            foreach (var v in p.Col) { F(v.X); F(v.Y); F(v.Z); F(v.W); }
            foreach (var v in p.Morph) { F(v.X); F(v.Y); F(v.Z); F(v.W); }
            foreach (var v in p.MorphNormal) { F(v.X); F(v.Y); F(v.Z); F(v.W); }
            foreach (var v in p.Uv2) { F(v.X); F(v.Y); }
            foreach (var i in p.Idx) sha.AppendData(BitConverter.GetBytes(i));
        }
        return System.Convert.ToHexString(sha.GetHashAndReset());
    }

    [Heavy]
    [Theory]
    [InlineData(TerrainDetail.Faithful)]
    [InlineData(TerrainDetail.Moderate)]
    [InlineData(TerrainDetail.VeryHigh)]
    public void BlocksAreTheSameInSequenceAndInParallel(TerrainDetail detail)
    {
        var map = Map(48, 48);
        var chain = TerrainLodChain.For(detail, 50, Scaling.X, Scaling.Z);
        var a = Mesher(map);
        var jobs = Enumerable.Range(0, a.Grid.Count).SelectMany(b => Enumerable.Range(0, chain.Count).Select(l => (b, l))).ToArray();
        var seq = jobs.ToDictionary(j => j, j => Digest(a.BuildBlock(j.b, chain, j.l)));
        for (int run = 0; run < 3; run++)
        {
            var m = Mesher(map);
            var par = new System.Collections.Concurrent.ConcurrentDictionary<(int, int), string>();
            Parallel.ForEach(jobs.Reverse(), j => par[j] = Digest(m.BuildBlock(j.b, chain, j.l)));
            var differing = jobs.Where(j => par[j] != seq[j]).ToArray();
            Assert.True(differing.Length == 0, $"run {run}: {differing.Length} of {jobs.Length} blocks differ, e.g. {string.Join(", ", differing.Take(5))}");
        }
    }

    [Heavy]
    [Theory]
    [InlineData(TerrainDetail.Faithful)]
    [InlineData(TerrainDetail.VeryHigh)]
    public void AnUpdatedSurfaceGivesTheBlocksOfAFreshOne(TerrainDetail detail)
    {
        var map = Map(48, 48);
        var chain = TerrainLodChain.For(detail, 50, Scaling.X, Scaling.Z);
        var a = Mesher(map);
        var jobs = Enumerable.Range(0, a.Grid.Count).SelectMany(b => Enumerable.Range(0, chain.Count).Select(l => (b, l))).ToArray();
        foreach (var j in jobs) a.BuildBlock(j.b, chain, j.l);      // the lazy smooth normals made before the change
        // a crater: the heights of a rectangle lowered
        var heights = (int[])map.Heights.Clone();
        int x0 = 60, y0 = 70, x1 = 75, y1 = 84;
        for (int vy = y0; vy <= y1; vy++)
            for (int vx = x0; vx <= x1; vx++) heights[vy * map.VertexWidth + vx] -= 3000;
        a.Surface.UpdateHeights(heights, x0, y0, x1, y1);
        var fresh = Map(48, 48);
        fresh.Heights = heights;
        var b2 = Mesher(fresh);
        var differing = jobs.Where(j => Digest(a.BuildBlock(j.b, chain, j.l)) != Digest(b2.BuildBlock(j.b, chain, j.l))).ToArray();
        Assert.True(differing.Length == 0, $"{differing.Length} of {jobs.Length} blocks differ from a fresh build, e.g. {string.Join(", ", differing.Take(8))}");
    }
}
