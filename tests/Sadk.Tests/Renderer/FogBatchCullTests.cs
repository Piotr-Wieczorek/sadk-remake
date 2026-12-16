using Core.Game.Rendering;
using Core.Game.Rendering.FogOfWar;
using Xunit;

namespace Sadk.Tests.Renderer;

/// <summary>
/// The fog of war's hiding of whole batches (docs/remake/renderer.md §4.5): a batch of map objects, goods or figures is not
/// submitted for drawing while none of the terrain blocks its members stand on is revealed (<see cref="FogBlockSpan"/>), the
/// original's block rule (<c>TerrainCell::SetVisible</c> S 006b4f80 for the objects of <c>CTerrainCellMgr::AddObject</c>
/// S 006b7070). The shaders still hide each member by its own block, so a hidden batch must never hold a member the shaders
/// would draw: the span holds the block of the cell the shaders' <c>fow_cell</c> finds, under either rounding of a tie.
/// </summary>
public sealed class FogBatchCullTests
{
    // the cells' grid as sadk_fow_grid holds it (origin x, origin z, step x, step z): the original's 1.5 × 1.2990375 steps
    static readonly (float, float, float, float) Grid = (-60f, -39f, 1.5f, 1.2990375f);
    const int W = 40, H = 30;

    // the shaders' fow_cell (shaders/fow/fow.gdshaderinc), with GLSL's round taken either way at a tie
    static (int X, int Y) ShaderCell(float x, float z, MidpointRounding rounding)
    {
        var (ox, oz, sx, sz) = Grid;
        int cy = Math.Clamp((int)MathF.Round((z - oz) / (4f * sz), rounding), 0, H - 1);
        float shift = (cy & 1) * 2f * sx;
        int cx = Math.Clamp((int)MathF.Round((x - ox - shift) / (4f * sx), rounding), 0, W - 1);
        return (cx, cy);
    }

    static (int X, int Y) ShaderBlock(float x, float z, MidpointRounding rounding)
    {
        var (cx, cy) = ShaderCell(x, z, rounding);
        return (cx / MapGeometry.BlockCells, cy / MapGeometry.BlockCells);
    }

    static bool Contains(FogBlockSpan s, (int X, int Y) b) => b.X >= s.X0 && b.X <= s.X1 && b.Y >= s.Y0 && b.Y <= s.Y1;

    // the fog of war over a grid of explored cells, drawn
    sealed class GridFog(FogOfWarGrid grid, bool active = true) : IFogOfWar
    {
        public bool HasViewer => true;
        public bool Active => active;
        public bool IsExplored(int x, int y) => grid.IsExplored(x, y);
        public bool ShowsCell(int x, int y) => !active || grid.IsExplored(x, y);
        public bool ShowsBlockOf(int x, int y) => !active || grid.IsBlockRevealed(x, y);
    }

    static (float X, float Z) RandomPoint(Random rng)
    {
        var (ox, oz, sx, sz) = Grid;
        // a little beyond the map on every side, where the shaders clamp
        return (ox + (float)(rng.NextDouble() * 1.1 - 0.05) * 4 * W * sx, oz + (float)(rng.NextDouble() * 1.1 - 0.05) * 4 * H * sz);
    }

    [Fact]
    public void TheSpanHoldsTheBlockOfTheCellTheShadersTestUnderEitherRounding()
    {
        var rng = new Random(7);
        var (ox, oz, sx, sz) = Grid;
        var points = new List<(float, float)>();
        for (int i = 0; i < 20000; i++) points.Add(RandomPoint(rng));
        // the ties: halfway between two rows, and halfway between two columns of an even and an odd row
        for (int cy = 0; cy < H; cy++)
            for (int cx = 0; cx < W; cx++)
            {
                points.Add((ox + (4 * cx + 2) * sx, oz + (4 * cy + 2) * sz));
                points.Add((ox + (4 * cx + 2 + 2 * (cy & 1)) * sx, oz + 4 * cy * sz));
            }
        int single = 0;
        foreach (var (x, z) in points)
        {
            var span = FogBlockSpan.At(x, z, Grid, W, H);
            Assert.False(span.IsEmpty);
            Assert.True(Contains(span, ShaderBlock(x, z, MidpointRounding.AwayFromZero)), $"({x}, {z})");
            Assert.True(Contains(span, ShaderBlock(x, z, MidpointRounding.ToEven)), $"({x}, {z})");
            Assert.InRange(span.X1 - span.X0, 0, 1);
            Assert.InRange(span.Y1 - span.Y0, 0, 1);
            if (span.X0 == span.X1 && span.Y0 == span.Y1) single++;
        }
        // away from the block edges a place has one block
        Assert.True(single > points.Count * 9 / 10, $"{single} of {points.Count}");
    }

    [Fact]
    public void ABatchIsHiddenOnlyWhenTheShadersWouldDrawNoneOfItsMembers()
    {
        var rng = new Random(11);
        var grid = new FogOfWarGrid(W, H);
        // two explored patches, the rest under the fog
        grid.Rebuild((x, y) => (x - 8) * (x - 8) + (y - 7) * (y - 7) < 20 || (x >= 25 && x < 31 && y >= 18 && y < 22));
        IFogOfWar fog = new GridFog(grid);
        var (ox, oz, sx, sz) = Grid;
        // batches by region (two blocks a side), as the layers make them (MapGeometry.RegionOf: the block by the floor of the
        // vertex steps)
        var batches = new Dictionary<(int, int), (FogBlockSpan Span, List<(float X, float Z)> Members)>();
        for (int i = 0; i < 6000; i++)
        {
            var (x, z) = RandomPoint(rng);
            var key = ((int)MathF.Floor(Math.Max(0, x - ox) / (16 * sx)) / 2, (int)MathF.Floor(Math.Max(0, z - oz) / (16 * sz)) / 2);
            if (!batches.TryGetValue(key, out var b)) b = (default, new List<(float, float)>());
            b.Span.Add(FogBlockSpan.At(x, z, Grid, W, H));
            b.Members.Add((x, z));
            batches[key] = b;
        }
        int hidden = 0;
        foreach (var (span, members) in batches.Values)
        {
            bool drawn = span.AnyShown(fog);
            bool anyMemberDrawn = members.Any(m =>
                grid.IsRevealed(ShaderBlock(m.X, m.Z, MidpointRounding.AwayFromZero).X, ShaderBlock(m.X, m.Z, MidpointRounding.AwayFromZero).Y)
                || grid.IsRevealed(ShaderBlock(m.X, m.Z, MidpointRounding.ToEven).X, ShaderBlock(m.X, m.Z, MidpointRounding.ToEven).Y));
            if (anyMemberDrawn) Assert.True(drawn);
            if (!drawn) hidden++;
        }
        // most of the map is under the fog: most batches go whole
        Assert.True(hidden > batches.Count / 2, $"{hidden} of {batches.Count} hidden");
        // the fog of war not drawn (the setting off, a cinematic, the map editor): no batch is hidden
        var off = new GridFog(grid, active: false);
        Assert.All(batches.Values, b => Assert.True(b.Span.AnyShown(off)));
    }

    [Fact]
    public void ABlockOnceRevealedShowsItsBatchAndAnEmptySpanShowsNothing()
    {
        var grid = new FogOfWarGrid(W, H);
        grid.Rebuild((_, _) => false);
        IFogOfWar fog = new GridFog(grid);
        var span = FogBlockSpan.At(Grid.Item1 + 4 * 21 * Grid.Item3, Grid.Item2 + 4 * 12 * Grid.Item4, Grid, W, H);
        Assert.Equal((5, 3, 5, 3), (span.X0, span.Y0, span.X1, span.Y1));
        Assert.False(span.AnyShown(fog));
        // one explored cell of the block (its shared edge with the next block counts for both, S 006b5f80)
        grid.Update((x, y) => x == 24 && y == 12, new Sadk.Engine.Simulation.GridRect(24, 12, 24, 12));
        Assert.True(span.AnyShown(fog));
        Assert.True(fog.ShowsBlock(5, 3));
        Assert.True(fog.ShowsBlock(6, 3));
        Assert.False(fog.ShowsBlock(4, 3));
        Assert.False(default(FogBlockSpan).AnyShown(fog));
        // a span grows and never shrinks
        var grown = default(FogBlockSpan);
        Assert.True(grown.Add(2, 3));
        Assert.False(grown.Add(2, 3));
        Assert.True(grown.Add(span));
        Assert.Equal((2, 3, 5, 3), (grown.X0, grown.Y0, grown.X1, grown.Y1));
        Assert.False(grown.Add(span));
    }
}
