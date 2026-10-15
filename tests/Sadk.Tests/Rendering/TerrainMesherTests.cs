using System.Numerics;
using System.Xml.Linq;
using Core.Game.Rendering.Terrain;
using Sadk.Formats.Map;
using Sadk.Formats.Settings;

namespace Sadk.Tests.Rendering;

/// <summary>
/// core.game's terrain mesher (docs/remake/renderer.md §10.1) on small made-up maps.
/// </summary>
public class TerrainMesherTests
{
    static readonly (float, float, float) Scaling = (1.5f, 0.001f, 1.2990375f);

    static S2mMap Map(int w, int h, Func<int, int, int> pattern, Func<int, int, int>? height = null)
    {
        var m = new S2mMap { Width = w, Height = h, VertexWidth = 4 * w, VertexHeight = 4 * h };
        m.Heights = new int[m.VertexWidth * m.VertexHeight];
        for (int vy = 0; vy < m.VertexHeight; vy++)
            for (int vx = 0; vx < m.VertexWidth; vx++) m.Heights[vy * m.VertexWidth + vx] = height?.Invoke(vx, vy) ?? 0;
        m.Patterns = new int[w * h];
        for (int y = 0; y < h; y++)
            for (int x = 0; x < w; x++) m.Patterns[y * w + x] = pattern(x, y);
        return m;
    }

    static TerrainPattern Pattern(string name, int rank, string? alias = null) => new() { Name = name, Rank = rank, Alias = alias };

    static TerrainMesher Mesher(S2mMap m, params (int Id, TerrainPattern? P)[] patterns)
    {
        var byId = patterns.ToDictionary(p => p.Id, p => p.P);
        return new TerrainMesher(m, Scaling, id => byId.GetValueOrDefault(id), p => p);
    }

    static WaterPreset Water() => new()
    {
        Name = "test", ShallowColor = new[] { 0f, 0.8f, 0.5f }, DeepColor = new[] { 0f, 0f, 0.1f },
        WaterColor = new[] { 0.3f, 0.5f, 0.7f }, WaveColor = new[] { 1f, 1f, 1f }, Opacity = new[] { 0.6f, 1f },
        ReflectionNoise = new[] { 1f, 1f }, ReflectionFactor = 0.8f,
    };

    static TerrainLodChain Faithful => TerrainLodChain.For(TerrainDetail.Faithful, 50, Scaling.Item1, Scaling.Item3);

    static TerrainMeshData Build(TerrainMesher m, WaterPreset? water, int regionBlocks)
    {
        m.SetWater(water);
        return m.BuildAll(Faithful, 0, regionBlocks);
    }

    [Theory]
    [InlineData(0, 15, 16)]     // level 0: the cell triangle split four times (the original's 15 vertices, 16 triangles)
    [InlineData(1, 6, 4)]       // level 1: twice
    [InlineData(2, 3, 1)]       // level 2: the corners
    public void TheOriginalsLevelsSplitACellTriangleFourTwoAndOneTimes(int level, int vertices, int triangles)
    {
        // one blend patch (its vertices are not shared): pattern 2 at one corner of the map's first triangles
        var m = Map(8, 8, (x, y) => x == 0 && y == 0 ? 2 : 1);
        var mesher = Mesher(m, (1, Pattern("low", 0)), (2, Pattern("high", 1)));
        var block = mesher.BuildBlock(0, Faithful, level);
        var high = block.Parts.Single(p => p.Pattern == 2 && p.Blend);
        int patches = high.Idx.Count / 3 / triangles;
        Assert.Equal(patches * triangles * 3, high.Idx.Count);
        Assert.Equal(patches * vertices, high.Pos.Count);
        // every vertex of a faithful level is a sample vertex of the fine grid, at its sample's height
        foreach (var v in high.Pos)
        {
            var g = mesher.Surface.ToGrid(v.X, v.Z);
            int vy = (int)MathF.Round(g.Y), vx = (int)MathF.Round(g.X - 0.5f * (vy & 1));
            Assert.Equal(mesher.Surface.Sample(vx, vy), v.Y, 4);
        }
    }

    [Fact]
    public void OnePatternIsDrawnSolidEverywhere()
    {
        var m = Map(8, 8, (_, _) => 7);
        var data = Build(Mesher(m, (7, Pattern("grass", 0))), Water(), 4);
        Assert.All(data.Surfaces, s => Assert.False(s.Blend));
        // every cell quad between the outermost samples: (w - 1) x (h - 1) quads, 2 triangles, 16 small ones each
        Assert.Equal(7 * 7 * 2 * 16, data.TriangleCount);
        // solid patches share their vertices
        Assert.True(data.VertexCount < data.TriangleCount * 3 / 4);
    }

    [Fact]
    public void AHigherPatternInOneCellIsBlendedOverTheSixTrianglesAroundIt()
    {
        // pattern 2 (rank 1) in cell (3, 3) of pattern 1 (rank 0): it holds one corner of the six triangles around the cell
        var m = Map(8, 8, (x, y) => x == 3 && y == 3 ? 2 : 1);
        var data = Build(Mesher(m, (1, Pattern("low", 0)), (2, Pattern("high", 1))), Water(), 4);
        var high = data.Surfaces.Where(s => s.MapPatternId == 2).ToList();
        Assert.All(high, s => Assert.True(s.Blend));
        Assert.Equal(6 * 16, high.Sum(s => s.Indices.Length / 3));
        // the low pattern stays solid under it: every triangle of the map
        Assert.Equal(7 * 7 * 2 * 16, data.Surfaces.Where(s => s.MapPatternId == 1 && !s.Blend).Sum(s => s.Indices.Length / 3));
        // the mask coordinates of a one-corner patch lie in the right half (u 0.5 .. 1)
        Assert.All(high.SelectMany(s => s.Uv2), uv => Assert.InRange(uv.X, 0.5f - 1e-4f, 1f + 1e-4f));
    }

    [Fact]
    public void ALowerPatternInOneCellIsDrawnSolidAndNotBlended()
    {
        // the cell's pattern ranks below its neighbours: its triangles are solid for it, the neighbour blends over it
        var m = Map(8, 8, (x, y) => x == 3 && y == 3 ? 1 : 2);
        var data = Build(Mesher(m, (1, Pattern("low", 0)), (2, Pattern("high", 1))), Water(), 4);
        Assert.DoesNotContain(data.Surfaces, s => s.MapPatternId == 1 && s.Blend);
        Assert.Equal(6 * 16, data.Surfaces.Where(s => s.MapPatternId == 1).Sum(s => s.Indices.Length / 3));
        Assert.Equal(6 * 16, data.Surfaces.Where(s => s.MapPatternId == 2 && s.Blend).Sum(s => s.Indices.Length / 3));
    }

    [Fact]
    public void APatternWithoutDefinitionIsNotDrawn()
    {
        var m = Map(8, 8, (x, _) => x < 4 ? 1 : 9);
        var data = Build(Mesher(m, (1, Pattern("grass", 0)), (9, null)), Water(), 4);
        Assert.DoesNotContain(data.Surfaces, s => s.MapPatternId == 9);
        Assert.Equal(-1, data.Records[9].Rank);
    }

    [Fact]
    public void FrontFacesAreClockwiseSeenFromAbove()
    {
        var m = Map(8, 8, (x, y) => (x + y) % 3 + 1, (vx, vy) => (vx * 37 + vy * 11) % 500);
        var data = Build(Mesher(m, (1, Pattern("a", 0)), (2, Pattern("b", 1)), (3, Pattern("c", 2))), Water(), 4);
        foreach (var s in data.Surfaces)
            for (int i = 0; i < s.Indices.Length; i += 3)
            {
                Vector3 a = s.Positions[s.Indices[i]], b = s.Positions[s.Indices[i + 1]], c = s.Positions[s.Indices[i + 2]];
                Assert.True(Vector3.Cross(b - a, c - a).Y <= 0);
            }
    }

    [Fact]
    public void SurfacesAreGroupedByRegion()
    {
        var m = Map(34, 20, (_, _) => 1);
        var data = Build(Mesher(m, (1, Pattern("grass", 0))), Water(), 4);
        // regions of 4 x 4 blocks of 4 x 4 cells: 34 cells → 3 columns, 20 cells → 2 rows (the last column's quads
        // reach cell 33; with 33 cells the last block would hold only the outermost sample points)
        Assert.Equal(3, data.RegionsX);
        Assert.Equal(2, data.RegionsY);
        Assert.Equal(6, data.Surfaces.Select(s => s.Region).Distinct().Count());
    }

    [Fact]
    public void AliasesComeAfterThePatternsByRank()
    {
        // first use: 3 (alias), 1 (rank 5), 2 (rank 2)
        var m = Map(8, 8, (x, _) => x < 2 ? 3 : x < 5 ? 1 : 2);
        var mesher = Mesher(m, (1, Pattern("p5", 5)), (2, Pattern("p2", 2)), (3, Pattern("alias", 0, alias: "p2")));
        Assert.Equal(0, mesher.Records[2].Order);
        Assert.Equal(1, mesher.Records[1].Order);
        Assert.Equal(2, mesher.Records[3].Order);
    }

    [Fact]
    public void TheTintIsWhiteAboveTheWaterAndWithoutAPreset()
    {
        // heights in map units; -3000 x 0.001 = -3 world units under water
        var m = Map(8, 8, (_, _) => 1, (vx, _) => vx < 16 ? -3000 : 0);
        var mesher = Mesher(m, (1, Pattern("ground", 0)));
        var tinted = Build(mesher, Water(), 4).Surfaces.SelectMany(s => s.Positions.Zip(s.Colors)).ToList();
        Assert.Contains(tinted, pc => pc.First.Y < -1 && pc.Second.W < 1);
        Assert.All(tinted.Where(pc => pc.First.Y >= 0), pc => Assert.Equal(Vector4.One, pc.Second));
        var plain = Build(Mesher(m, (1, Pattern("ground", 0))), null, 4);
        Assert.All(plain.Surfaces.SelectMany(s => s.Colors), c => Assert.Equal(Vector4.One, c));
    }

    [Fact]
    public void TheTypeTableReadsItsEntriesAndNamesWhatItCannotRead()
    {
        var doc = XDocument.Parse("""
            <TerrainTypes>
              <Type id="0" name="plain" solid="a.gdshader" blend="a_blend.gdshader"/>
              <Type id="6" name="ice" solid="i.gdshader" blend="i_blend.gdshader" mirror="true"/>
              <Type id="2" name="swamp" solid="s.gdshader" blend="s_blend.gdshader" environmentCube="true"/>
              <Type id="x" solid="b.gdshader" blend="b.gdshader"/>
              <Type id="7" solid="c.gdshader"/>
            </TerrainTypes>
            """);
        var t = TerrainTypes.Read(doc);
        Assert.Equal(new[] { 0, 2, 6 }, t.ById.Keys.Order());
        Assert.True(t.Get(6)!.Mirror);
        Assert.True(t.Get(2)!.EnvironmentCube);
        Assert.False(t.Get(0)!.Mirror || t.Get(0)!.EnvironmentCube);
        Assert.Null(t.Get(7));
        Assert.Equal(2, t.Problems.Count);
        Assert.Single(TerrainTypes.Read(null).Problems);
    }
}
