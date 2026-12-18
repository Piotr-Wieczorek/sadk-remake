using Godot;

namespace Core.Game.Rendering.Terrain;

/// <summary>
/// How a map-sized grid of texels lies in the layers of a texture array (docs/remake/renderer.md §10.6): tiles of
/// <see cref="TileWidth"/> × <see cref="TileHeight"/> texels in rows, tile (column, row) in layer <c>row · Columns + column</c>,
/// its texels at (<see cref="Border"/>, <see cref="Border"/>) of the layer. The border holds the neighbouring tiles' texels
/// (the grid's edge texels repeated past its sides), so a filtered read near a seam takes the same texels the whole grid
/// gives there: exactly up to the mipmap level whose texel spans the border. The shaders read it through
/// <c>shaders/tiles.gdshaderinc</c> with <see cref="Shape"/>. Works on any thread: the layers of a grid a worker writes are
/// made there (<see cref="Layer"/>).
/// </summary>
public readonly record struct TileLayout(int Width, int Height, Image.Format Format, int TexelBytes, int TileWidth, int TileHeight,
    int Border, bool Mipmaps)
{
    /// <summary>
    /// The tiles per row.
    /// </summary>
    public int Columns => (Width + TileWidth - 1) / TileWidth;

    /// <summary>
    /// The rows of tiles.
    /// </summary>
    public int Rows => (Height + TileHeight - 1) / TileHeight;

    /// <summary>
    /// The layers: one per tile.
    /// </summary>
    public int Count => Columns * Rows;

    /// <summary>
    /// A layer's size in texels, its border on both sides included.
    /// </summary>
    public int LayerWidth => TileWidth + 2 * Border;

    /// <summary>
    /// A layer's size in texels, its border on both sides included.
    /// </summary>
    public int LayerHeight => TileHeight + 2 * Border;

    /// <summary>
    /// A layer's bytes without its mipmaps.
    /// </summary>
    public int LayerBytes => LayerWidth * LayerHeight * TexelBytes;

    /// <summary>
    /// The texture's bytes on the graphics device, its mipmaps included (a third more).
    /// </summary>
    public long TextureBytes => (long)Count * LayerBytes * (Mipmaps ? 4 : 3) / 3;

    /// <summary>
    /// The shape the shaders read (<c>sadk_tile_texel</c>, <c>sadk_tile_uv</c>): the grid's width and height, a tile's width
    /// and height.
    /// </summary>
    public Vector4I Shape => new(Width, Height, TileWidth, TileHeight);

    /// <summary>
    /// The most layers a texture array may have here: the graphics device's limit; the compatibility renderer has no device
    /// to ask, and OpenGL ES 3.0's least (256) is taken there.
    /// </summary>
    public static int MostLayers()
    {
        long most = RenderingServer.GetRenderingDevice() is { } rd ? (long)rd.LimitGet(RenderingDevice.Limit.MaxTextureArrayLayers) : 256;
        return (int)Math.Clamp(most, 1, int.MaxValue);
    }

    /// <summary>
    /// A layout with tiles of the given size, or of twice, four times, ... that size where the grid would need more layers
    /// than <paramref name="mostLayers"/>: no grid is too large.
    /// </summary>
    public static TileLayout Fit(int width, int height, Image.Format format, int texelBytes, int tileWidth, int tileHeight, int border,
        bool mipmaps, int mostLayers)
    {
        var layout = new TileLayout(width, height, format, texelBytes, Math.Max(1, tileWidth), Math.Max(1, tileHeight), border, mipmaps);
        while ((long)layout.Columns * layout.Rows > mostLayers && (layout.TileWidth < width || layout.TileHeight < height))
            layout = layout with { TileWidth = layout.TileWidth * 2, TileHeight = layout.TileHeight * 2 };
        return layout;
    }

    /// <summary>
    /// The tiles whose layers hold texels of an inclusive rectangle, their borders included (clamped to the grid; empty
    /// when the rectangle misses it): columns <c>X0 .. X1</c>, rows <c>Y0 .. Y1</c>.
    /// </summary>
    public (int X0, int Y0, int X1, int Y1) TilesOf(int x0, int y0, int x1, int y1)
    {
        x0 = Math.Max(0, x0 - Border); y0 = Math.Max(0, y0 - Border);
        x1 = Math.Min(Width - 1, x1 + Border); y1 = Math.Min(Height - 1, y1 + Border);
        if (x0 > x1 || y0 > y1) return (0, 0, -1, -1);
        return (x0 / TileWidth, y0 / TileHeight, x1 / TileWidth, y1 / TileHeight);
    }

    /// <summary>
    /// Tile <paramref name="t"/>'s layer texels from the grid's <paramref name="data"/> into <paramref name="into"/>
    /// (<see cref="LayerBytes"/>): the grid's edge texels repeated where the layer reaches past the grid.
    /// </summary>
    public void Fill(ReadOnlySpan<byte> data, int t, Span<byte> into)
    {
        int gx0 = t % Columns * TileWidth - Border, gy0 = t / Columns * TileHeight - Border;
        int rowBytes = LayerWidth * TexelBytes;
        // the layer's columns on the grid: lx0 .. lx1 (exclusive) of the layer, from grid column gx0 + lx0
        int lx0 = Math.Clamp(-gx0, 0, LayerWidth), lx1 = Math.Clamp(Width - gx0, lx0, LayerWidth);
        for (int r = 0; r < LayerHeight; r++)
        {
            var row = into.Slice(r * rowBytes, rowBytes);
            var source = data.Slice(Math.Clamp(gy0 + r, 0, Height - 1) * Width * TexelBytes, Width * TexelBytes);
            if (lx1 > lx0) source.Slice((gx0 + lx0) * TexelBytes, (lx1 - lx0) * TexelBytes).CopyTo(row[(lx0 * TexelBytes)..]);
            var first = source[..TexelBytes];
            for (int x = 0; x < lx0; x++) first.CopyTo(row[(x * TexelBytes)..]);
            var last = source[((Width - 1) * TexelBytes)..];
            for (int x = lx1; x < LayerWidth; x++) last.CopyTo(row[(x * TexelBytes)..]);
        }
    }

    /// <summary>
    /// Tile <paramref name="t"/>'s layer as an image (with its mipmaps when the layout has them), filled through
    /// <paramref name="scratch"/> (at least <see cref="LayerBytes"/>; the image keeps its own copy).
    /// </summary>
    public Image Layer(ReadOnlySpan<byte> data, int t, byte[] scratch)
    {
        var bytes = scratch.AsSpan(0, LayerBytes);
        Fill(data, t, bytes);
        var image = Image.CreateFromData(LayerWidth, LayerHeight, false, Format, bytes);
        if (Mipmaps) image.GenerateMipmaps();
        return image;
    }

    /// <summary>
    /// Every tile's layer, in layer order.
    /// </summary>
    public Godot.Collections.Array<Image> Layers(ReadOnlySpan<byte> data)
    {
        var scratch = new byte[LayerBytes];
        var layers = new Godot.Collections.Array<Image>();
        for (int t = 0; t < Count; t++) layers.Add(Layer(data, t, scratch));
        return layers;
    }
}

/// <summary>
/// A map-sized grid of texels on the graphics device as a texture array of tiles (<see cref="TileLayout"/>, docs/remake/renderer.md
/// §10.6): the grid itself stays one row-major array its owner writes in place; a change marks the tiles its rectangle
/// touches (<see cref="Mark(int, int, int, int)"/>), and <see cref="Upload"/> sends only those layers, each once however many
/// changes of the frame touched it, so the bytes moved follow the changes' size and not the map's. A grid written on a worker
/// has its layers made there (<see cref="TileLayout.Layer"/>) and put here (<see cref="Put"/>).
/// </summary>
public sealed class TiledTexture : IDisposable
{
    readonly byte[] data;
    readonly byte[] scratch;
    readonly Image layerImage;
    readonly bool[] dirty;
    readonly List<int> marked = new();

    /// <summary>
    /// How the grid lies in the layers.
    /// </summary>
    public TileLayout Layout { get; }

    /// <summary>
    /// The texture the shaders read.
    /// </summary>
    public Texture2DArray Texture { get; }

    /// <summary>
    /// The grid's layers made from <paramref name="data"/> here.
    /// </summary>
    /// <param name="data">the grid's texels, row-major; kept, and read at every upload</param>
    /// <param name="layout">how the grid lies in the layers</param>
    public TiledTexture(byte[] data, TileLayout layout) : this(data, layout, layout.Layers(data)) { }

    /// <summary>
    /// The grid's layers made elsewhere (<see cref="TileLayout.Layers"/> on a worker); they are let go once the texture
    /// holds them.
    /// </summary>
    public TiledTexture(byte[] data, TileLayout layout, Godot.Collections.Array<Image> layers)
    {
        if (data.Length < (long)layout.Width * layout.Height * layout.TexelBytes) throw new ArgumentException("the texels do not fill the grid", nameof(data));
        this.data = data;
        Layout = layout;
        scratch = new byte[layout.LayerBytes];
        dirty = new bool[layout.Count];
        Texture = new Texture2DArray();
        var made = Texture.CreateFromImages(layers);
        foreach (var image in layers) image.Dispose();
        if (made != Error.Ok)
            throw new InvalidOperationException($"a texture array of {layout.Count} layers of {layout.LayerWidth} x {layout.LayerHeight} could not be made: {made}");
        layerImage = Image.CreateEmpty(layout.LayerWidth, layout.LayerHeight, false, layout.Format);
    }

    /// <summary>
    /// The tiles whose layers hold texels of an inclusive rectangle (clamped to the grid) are sent at the next
    /// <see cref="Upload"/>.
    /// </summary>
    public void Mark(int x0, int y0, int x1, int y1)
    {
        var (tx0, ty0, tx1, ty1) = Layout.TilesOf(x0, y0, x1, y1);
        for (int ty = ty0; ty <= ty1; ty++)
            for (int tx = tx0; tx <= tx1; tx++) Mark(ty * Layout.Columns + tx);
    }

    /// <summary>
    /// Tile <paramref name="t"/> is sent at the next <see cref="Upload"/>.
    /// </summary>
    public void Mark(int t)
    {
        if (dirty[t]) return;
        dirty[t] = true;
        marked.Add(t);
    }

    /// <summary>
    /// The marked tiles sent, each from the grid as it is now; returns how many.
    /// </summary>
    public int Upload()
    {
        int sent = marked.Count;
        foreach (int t in marked)
        {
            Layout.Fill(data, t, scratch);
            layerImage.SetData(Layout.LayerWidth, Layout.LayerHeight, false, Layout.Format, scratch);
            if (Layout.Mipmaps) layerImage.GenerateMipmaps();
            Texture.UpdateLayer(layerImage, t);
            dirty[t] = false;
        }
        marked.Clear();
        return sent;
    }

    /// <summary>
    /// Tile <paramref name="t"/>'s layer made elsewhere (<see cref="TileLayout.Layer"/>) sent, and the image let go.
    /// </summary>
    public void Put(int t, Image layer)
    {
        Texture.UpdateLayer(layer, t);
        layer.Dispose();
    }

    public void Dispose()
    {
        layerImage.Dispose();
        Texture.Dispose();
    }
}
