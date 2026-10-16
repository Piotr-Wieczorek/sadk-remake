using Core.Game.Rendering.FogOfWar;
using Sadk.Engine.Simulation;
using Xunit;

namespace Sadk.Tests.Renderer;

/// <summary>
/// The fog of war's overlay and block flags (<see cref="FogOfWarGrid"/>; sadk-resurrected docs/sim/rendering.md §3.7): the
/// original's texel layout (<c>TerrainMesh::ApplyVisibilityMask</c> S 006bef70), its block reveal rule
/// (<c>TerrainCell::RevealFromExploreMap</c> S 006b5f80) and <c>CalcFOW</c>'s darkness; an update over a rectangle equals a
/// full rebuild.
/// </summary>
public class FogOfWarTests
{
    // the exploration as MapSystem.RevealHexArea keeps it: a spiral, never the edge column 0, the last two columns, row 0 and
    // the last two rows (S 00677570)
    static void Reveal(bool[,] explored, MapPos center, int radius)
    {
        int w = explored.GetLength(0), h = explored.GetLength(1);
        foreach (var c in HexGrid.Spiral(center, radius))
            if (c.X > 0 && c.X < w - 2 && c.Y > 0 && c.Y < h - 2) explored[c.X, c.Y] = true;
    }

    [Fact]
    public void UpdatesOverRectanglesEqualAFullRebuild()
    {
        const int w = 37, h = 29;
        var explored = new bool[w, h];
        var grid = new FogOfWarGrid(w, h);
        grid.Rebuild((x, y) => explored[x, y]);
        var random = new Random(7);
        for (int step = 0; step < 60; step++)
        {
            var center = new MapPos(random.Next(-3, w + 3), random.Next(-3, h + 3));
            int radius = random.Next(0, 9);
            Reveal(explored, center, radius);
            // the rectangle ExploreArea announces: center ± (radius + 1), clamped (MapModifier::ExploreArea S 00674800)
            grid.Update((x, y) => explored[x, y], GridRect.Around(center, radius + 1));
            var rebuilt = new FogOfWarGrid(w, h);
            rebuilt.Rebuild((x, y) => explored[x, y]);
            Assert.Equal(rebuilt.Overlay, grid.Overlay);
            Assert.Equal(rebuilt.Blocks, grid.Blocks);
            Assert.Equal(rebuilt.RevealedBlocks, grid.RevealedBlocks);
        }
        Assert.Contains(grid.Overlay, b => b == FogOfWarGrid.Explored);
    }

    [Fact]
    public void CellsOwnTwoTexelsShiftedOnOddRows()
    {
        const int w = 6, h = 4;
        var grid = new FogOfWarGrid(w, h);
        Assert.Equal(2 * w + 1, grid.TexelWidth);
        // row 0 (even): cell 5, the last, owns texels 10 and 11 and lends its value to the left-over texel 12
        grid.Update((x, y) => x == 5 && y == 0, GridRect.All(w, h));
        Assert.Equal(new byte[] { 0, 0, 0, 0, 0, 0, 0, 0, 0, 0, 255, 255, 255 }, grid.Overlay[..13]);
        // row 1 (odd): cell 0 owns texels 1 and 2 and lends its value to the left-over texel 0; cell 2 owns 5 and 6
        grid.Update((x, y) => (x == 5 && y == 0) || (y == 1 && (x == 0 || x == 2)), GridRect.All(w, h));
        Assert.Equal(new byte[] { 255, 255, 255, 0, 0, 255, 255, 0, 0, 0, 0, 0, 0 }, grid.Overlay[13..26]);
        Assert.True(grid.IsExplored(2, 1));
        Assert.False(grid.IsExplored(3, 1));
    }

    [Fact]
    public void ABlockIsRevealedByAnyCellOfItsRectangleWithTheSharedEdges()
    {
        const int w = 12, h = 12;
        var grid = new FogOfWarGrid(w, h);
        Assert.Equal((3, 3), (grid.BlocksX, grid.BlocksY));
        // cell (4, 2) lies on the edge column block 0 shares with block 1: both are revealed
        grid.Rebuild((x, y) => x == 4 && y == 2);
        Assert.True(grid.IsBlockRevealed(0, 0));
        Assert.True(grid.IsBlockRevealed(4, 0));
        Assert.False(grid.IsBlockRevealed(8, 0));
        Assert.False(grid.IsBlockRevealed(0, 4));
        Assert.Equal(2, grid.RevealedBlocks);
        // cell (3, 3) is inside block 0 only
        grid.Rebuild((x, y) => x == 3 && y == 3);
        Assert.Equal(1, grid.RevealedBlocks);
        Assert.True(grid.IsBlockRevealed(1, 1));
        Assert.False(grid.IsBlockRevealed(5, 1));
        // the last block of a map whose width is not a multiple of 4 stops at the map's edge
        var odd = new FogOfWarGrid(10, 5);
        Assert.Equal((3, 2), (odd.BlocksX, odd.BlocksY));
        odd.Rebuild((x, y) => x == 9 && y == 4);
        Assert.True(odd.IsBlockRevealed(9, 4));
        Assert.False(odd.IsBlockRevealed(0, 0));
    }

    [Fact]
    public void BlocksAreNeverHiddenAgain()
    {
        var grid = new FogOfWarGrid(8, 8);
        grid.Update((x, y) => x == 1 && y == 1, GridRect.All(8, 8));
        Assert.True(grid.IsBlockRevealed(1, 1));
        // the cell reads unexplored again (not a case the simulation makes): the texels follow, the block stays revealed
        grid.Update((_, _) => false, GridRect.All(8, 8));
        Assert.False(grid.IsExplored(1, 1));
        Assert.True(grid.IsBlockRevealed(1, 1));
    }

    [Theory]
    // explored: the colour unchanged, whatever the noise
    [InlineData(1.0f, 0.0f, 1.0f)]
    [InlineData(1.0f, 252f / 255f, 1.0f)]
    // unexplored: black
    [InlineData(0.0f, 0.5f, 0.0f)]
    [InlineData(0.0f, 1.0f, 0.0f)]
    // the bilinear edge: c *= a, then lerp(noise * c, c, a)
    [InlineData(0.5f, 0.5f, 0.375f)]
    [InlineData(0.5f, 0.0f, 0.25f)]
    [InlineData(0.25f, 1.0f, 0.25f)]
    public void CalcFowDarkensByTheExploredAlphaAndTheNoise(float alpha, float noise, float factor)
    {
        Assert.Equal(factor, FogOfWarGrid.Factor(alpha, noise), 5);
    }

    [Fact]
    public void TheOverlayHoldsTheOriginalsAlphaPerExploredState()
    {
        var grid = new FogOfWarGrid(4, 4);
        grid.Rebuild((x, y) => x == 1 && y == 2);
        // even row 2: cell 1 owns texels 2 and 3
        int row = 2 * grid.TexelWidth;
        Assert.Equal(FogOfWarGrid.Explored, grid.Overlay[row + 2]);
        Assert.Equal(FogOfWarGrid.Explored, grid.Overlay[row + 3]);
        Assert.Equal(0, grid.Overlay[row + 1]);
        Assert.Equal(0, grid.Overlay[row + 4]);
        Assert.Equal(2, grid.Overlay.Count(b => b == FogOfWarGrid.Explored));
    }
}
