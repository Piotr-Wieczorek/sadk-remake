using Core.Game.Rendering.Terrain;
using Godot;

namespace Sadk.Tests.Rendering;

/// <summary>
/// The tiles a map-sized texture is kept in (<see cref="TileLayout"/>, docs/remake/renderer.md §10.6 "Tiles"): a texel found the
/// way the shaders find it (<c>shaders/tiles.gdshaderinc</c>, written out here) is the grid's texel, its border included, so a
/// read at a seam takes what the whole grid holds there; the tiles a change marks hold every texel it wrote; and a map with
/// more chunks than the device takes layers gets larger tiles.
/// </summary>
public class TileLayoutTests
{
    // a grid whose every texel (two bytes) names its column and row
    static byte[] Grid(int width, int height)
    {
        var data = new byte[width * height * 2];
        for (int y = 0; y < height; y++)
            for (int x = 0; x < width; x++) { data[(y * width + x) * 2] = (byte)x; data[(y * width + x) * 2 + 1] = (byte)y; }
        return data;
    }

    static byte[][] LayersOf(TileLayout layout, byte[] data)
    {
        var layers = new byte[layout.Count][];
        for (int t = 0; t < layout.Count; t++)
        {
            layers[t] = new byte[layout.LayerBytes];
            layout.Fill(data, t, layers[t]);
        }
        return layers;
    }

    // sadk_tile_texel: the layer and the place in it of the grid's texel v
    static (int X, int Y, int Layer) TileTexel(TileLayout l, int x, int y)
    {
        int tx = x / l.TileWidth, ty = y / l.TileHeight, columns = (l.Width + l.TileWidth - 1) / l.TileWidth;
        return (x - tx * l.TileWidth + l.Border, y - ty * l.TileHeight + l.Border, ty * columns + tx);
    }

    // sadk_tile_uv for a point in texels, as the layer's texel the filter would read at an offset (dx, dy) from the texel
    // under the point (the layer's edge clamped, as the sampler does)
    static (int X, int Y, int Layer) FilteredTexel(TileLayout l, float px, float py, int dx, int dy)
    {
        int cx = (l.Width + l.TileWidth - 1) / l.TileWidth, cy = (l.Height + l.TileHeight - 1) / l.TileHeight;
        int tx = Math.Clamp((int)MathF.Floor(px / l.TileWidth), 0, cx - 1), ty = Math.Clamp((int)MathF.Floor(py / l.TileHeight), 0, cy - 1);
        float u = px - tx * l.TileWidth + l.Border, v = py - ty * l.TileHeight + l.Border;
        int ix = Math.Clamp((int)MathF.Floor(u) + dx, 0, l.LayerWidth - 1), iy = Math.Clamp((int)MathF.Floor(v) + dy, 0, l.LayerHeight - 1);
        return (ix, iy, ty * cx + tx);
    }

    static (byte X, byte Y) At(TileLayout l, byte[][] layers, (int X, int Y, int Layer) p)
        => (layers[p.Layer][(p.Y * l.LayerWidth + p.X) * 2], layers[p.Layer][(p.Y * l.LayerWidth + p.X) * 2 + 1]);

    [Fact]
    public void EveryTexelReadTexelByTexelIsTheGridsOwn()
    {
        // tiles that do not divide the grid: the last column and row of tiles reach past it
        var layout = new TileLayout(37, 29, Image.Format.Rg8, 2, 8, 6, 0, false);
        var layers = LayersOf(layout, Grid(37, 29));
        for (int y = 0; y < 29; y++)
            for (int x = 0; x < 37; x++)
                Assert.Equal(((byte)x, (byte)y), At(layout, layers, TileTexel(layout, x, y)));
    }

    [Fact]
    public void AFilteredReadNearASeamTakesTheTexelsTheWholeGridHasThere()
    {
        const int border = 2;
        var layout = new TileLayout(37, 29, Image.Format.Rg8, 2, 8, 8, border, false);
        var layers = LayersOf(layout, Grid(37, 29));
        // every point in steps of a quarter texel, off the grid's sides too; the filter's reach at the finest level is the texel
        // under the point and the next one (a point at texel i + f reads i - 1 + ... i + 1 as the half texel falls)
        for (float py = -1.5f; py < 30.5f; py += 0.25f)
            for (float px = -1.5f; px < 38.5f; px += 0.25f)
                for (int dy = -1; dy <= 1; dy++)
                    for (int dx = -1; dx <= 1; dx++)
                    {
                        int gx = Math.Clamp((int)MathF.Floor(px) + dx, 0, 36), gy = Math.Clamp((int)MathF.Floor(py) + dy, 0, 28);
                        Assert.Equal(((byte)gx, (byte)gy), At(layout, layers, FilteredTexel(layout, px, py, dx, dy)));
                    }
    }

    [Fact]
    public void TheTilesOfARectangleHoldEveryTexelOfIt()
    {
        var layout = new TileLayout(100, 60, Image.Format.Rg8, 2, 16, 16, 3, false);
        var (tx0, ty0, tx1, ty1) = layout.TilesOf(30, 14, 33, 16);
        // texels 27 .. 36 and 11 .. 19 with the border: columns 1 and 2, rows 0 and 1
        Assert.Equal((1, 0, 2, 1), (tx0, ty0, tx1, ty1));
        Assert.Equal((0, 0, -1, -1), layout.TilesOf(200, 0, 210, 5));
        // a texel on a seam reaches the neighbour's border: its layer is marked too
        Assert.Equal((0, 0, 1, 0), layout.TilesOf(15, 5, 15, 5));
    }

    [Fact]
    public void AMapWithMoreChunksThanTheDeviceTakesGetsLargerTiles()
    {
        // 4097 x 4097 fine vertices (a 1024 x 1024 map) in tiles of a chunk, 128 x 128: 33 x 33 layers
        var chunk = TileLayout.Fit(4097, 4097, Image.Format.Rgbaf, 16, 128, 128, 0, false, 2048);
        Assert.Equal((128, 1089), (chunk.TileWidth, chunk.Count));
        // 256 layers at most (the compatibility renderer): 4 x 4 chunks a tile, 9 x 9 layers
        var compatibility = TileLayout.Fit(4097, 4097, Image.Format.Rgbaf, 16, 128, 128, 0, false, 256);
        Assert.Equal((512, 81), (compatibility.TileWidth, compatibility.Count));
        // no limit stops a grid: one tile at worst
        Assert.Equal(1, TileLayout.Fit(5000, 3000, Image.Format.R8, 1, 64, 64, 0, false, 1).Count);
    }
}
