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
/// Writes the texels of tile <c>tile</c>'s layer (<see cref="TileLayout.LayerBytes"/>, its border included) in the
/// inclusive rectangle <c>x0 .. x1</c>, <c>y0 .. y1</c> of the layer (the whole layer but where the texture keeps its
/// changed layers, <see cref="TiledTexture(TileLayout, TileFill, bool)"/>), from wherever its texels come from: a kept copy of
/// the grid (<see cref="TileLayout.Fill"/>) or the values the texels are made of. A layer texel past the grid's sides takes the
/// grid's edge texel there, as <see cref="TileLayout.Fill"/> repeats it.
/// </summary>
public delegate void TileFill(int tile, Span<byte> layer, int x0, int y0, int x1, int y1);

/// <summary>
/// A map-sized grid of texels on the graphics device as a texture array of tiles (<see cref="TileLayout"/>, docs/remake/renderer.md
/// §10.6): a change marks the tiles its rectangle touches (<see cref="Mark(int, int, int, int)"/>), and <see cref="Upload"/>
/// makes and sends only those layers, each once however many changes of the frame touched it, so the bytes moved follow the
/// changes' size and not the map's. A layer is made by the texture's <see cref="TileFill"/> from what the grid is made of, so
/// the grid needs no copy of its own on the CPU; where making a layer costs more than keeping it, the texture keeps the layers
/// of the tiles that changed once and makes only their changed texels again. A grid written on a worker has its layers made
/// there (<see cref="TileLayout.Layer"/>) and put here (<see cref="Put"/>).
/// </summary>
public sealed class TiledTexture : IDisposable
{
    readonly TileFill? fill;
    readonly byte[] scratch;
    readonly Image layerImage;
    readonly bool[] dirty;
    readonly List<int> marked = new();
    // the layers of the tiles that changed once (kept: the texture made with keepChanged), and per marked tile the layer
    // texels to make again
    readonly byte[]?[]? kept;
    readonly (int X0, int Y0, int X1, int Y1)[]? regions;

    /// <summary>
    /// How the grid lies in the layers.
    /// </summary>
    public TileLayout Layout { get; }

    /// <summary>
    /// The texture the shaders read.
    /// </summary>
    public Texture2DArray Texture { get; }

    /// <summary>
    /// The layers of a grid kept as <paramref name="data"/> (row-major; kept, and read at every upload).
    /// </summary>
    public TiledTexture(byte[] data, TileLayout layout) : this(layout, Checked(data, layout)) { }

    /// <summary>
    /// A grid whose layers start blank (every texel zero) and are made by the owner, a tile at a time (<see cref="Put"/>).
    /// </summary>
    public TiledTexture(TileLayout layout) : this(layout, Blank(layout)) { }

    /// <summary>
    /// The grid's layers made by <paramref name="fill"/> here, one at a time, so no copy of the whole grid is made on the way.
    /// With <paramref name="keepChanged"/> the layer of a tile that changes is kept from its first change on, and later
    /// changes make only their own texels of it again (for a fill that costs much per texel).
    /// </summary>
    public TiledTexture(TileLayout layout, TileFill fill, bool keepChanged = false) : this(layout, Blank(layout), fill)
    {
        for (int t = 0; t < layout.Count; t++) Mark(t);
        Upload();
        if (!keepChanged) return;
        kept = new byte[]?[layout.Count];
        regions = new (int, int, int, int)[layout.Count];
    }

    /// <summary>
    /// The grid's layers made elsewhere (<see cref="TileLayout.Layers"/> on a worker); they are let go once the texture
    /// holds them. Without <paramref name="fill"/> the owner makes every later layer itself (<see cref="Put"/>).
    /// </summary>
    public TiledTexture(TileLayout layout, Godot.Collections.Array<Image> layers, TileFill? fill = null)
    {
        this.fill = fill;
        Layout = layout;
        scratch = fill is null ? [] : new byte[layout.LayerBytes];
        dirty = new bool[layout.Count];
        Texture = new Texture2DArray();
        var made = Texture.CreateFromImages(layers);
        foreach (var image in layers) image.Dispose();
        if (made != Error.Ok)
            throw new InvalidOperationException($"a texture array of {layout.Count} layers of {layout.LayerWidth} x {layout.LayerHeight} could not be made: {made}");
        layerImage = Image.CreateEmpty(layout.LayerWidth, layout.LayerHeight, false, layout.Format);
    }

    static TileFill Checked(byte[] data, TileLayout layout)
    {
        if (data.Length < (long)layout.Width * layout.Height * layout.TexelBytes) throw new ArgumentException("the texels do not fill the grid", nameof(data));
        return (t, layer, _, _, _, _) => layout.Fill(data, t, layer);
    }

    // every layer one blank picture (one image, the same object in every slot of the array)
    static Godot.Collections.Array<Image> Blank(TileLayout layout)
    {
        var blank = Image.CreateEmpty(layout.LayerWidth, layout.LayerHeight, layout.Mipmaps, layout.Format);
        var layers = new Godot.Collections.Array<Image>();
        for (int t = 0; t < layout.Count; t++) layers.Add(blank);
        return layers;
    }

    /// <summary>
    /// The CPU bytes the texture keeps: the layers of the tiles that changed (<see cref="TiledTexture(TileLayout, TileFill, bool)"/>).
    /// </summary>
    public long KeptBytes
    {
        get
        {
            if (kept is null) return 0;
            long n = 0;
            foreach (var k in kept) n += k?.Length ?? 0;
            return n;
        }
    }

    /// <summary>
    /// The tiles whose layers hold texels of an inclusive rectangle (clamped to the grid) are sent at the next
    /// <see cref="Upload"/>.
    /// </summary>
    public void Mark(int x0, int y0, int x1, int y1)
    {
        var (tx0, ty0, tx1, ty1) = Layout.TilesOf(x0, y0, x1, y1);
        for (int ty = ty0; ty <= ty1; ty++)
            for (int tx = tx0; tx <= tx1; tx++)
            {
                int t = ty * Layout.Columns + tx;
                MarkTile(t, regions is null ? default : LayerRect(t, x0, y0, x1, y1));
            }
    }

    /// <summary>
    /// Tile <paramref name="t"/> is sent at the next <see cref="Upload"/>, its whole layer made again.
    /// </summary>
    public void Mark(int t) => MarkTile(t, (0, 0, Layout.LayerWidth - 1, Layout.LayerHeight - 1));

    void MarkTile(int t, (int X0, int Y0, int X1, int Y1) r)
    {
        if (regions is not null)
        {
            var o = regions[t];
            regions[t] = dirty[t] ? (Math.Min(o.X0, r.X0), Math.Min(o.Y0, r.Y0), Math.Max(o.X1, r.X1), Math.Max(o.Y1, r.Y1)) : r;
        }
        if (dirty[t]) return;
        dirty[t] = true;
        marked.Add(t);
    }

    // a grid rectangle in tile t's layer: its texels there, those past the grid's sides with the edge texels they repeat
    (int, int, int, int) LayerRect(int t, int x0, int y0, int x1, int y1)
    {
        var l = Layout;
        int gx0 = t % l.Columns * l.TileWidth - l.Border, gy0 = t / l.Columns * l.TileHeight - l.Border;
        int lx0 = x0 <= 0 ? 0 : x0 - gx0, ly0 = y0 <= 0 ? 0 : y0 - gy0;
        int lx1 = x1 >= l.Width - 1 ? l.LayerWidth - 1 : x1 - gx0, ly1 = y1 >= l.Height - 1 ? l.LayerHeight - 1 : y1 - gy0;
        return (Math.Max(0, lx0), Math.Max(0, ly0), Math.Min(l.LayerWidth - 1, lx1), Math.Min(l.LayerHeight - 1, ly1));
    }

    /// <summary>
    /// The marked tiles made and sent, each from what the grid is now; returns how many.
    /// </summary>
    public int Upload()
    {
        if (marked.Count == 0) return 0;
        if (fill is null) throw new InvalidOperationException("this texture's layers are made by its owner (Put)");
        int sent = marked.Count, lw = Layout.LayerWidth - 1, lh = Layout.LayerHeight - 1;
        foreach (int t in marked)
        {
            byte[] bytes = scratch;
            if (kept is null) fill(t, bytes, 0, 0, lw, lh);
            else if (kept[t] is { } layer)
            {
                // a tile that changed before: only the texels marked since
                var (x0, y0, x1, y1) = regions![t];
                if (x0 <= x1 && y0 <= y1) fill(t, bytes = layer, x0, y0, x1, y1);
                else bytes = layer;
            }
            else
            {
                // its first change: the whole layer, kept from now on
                fill(t, bytes = kept[t] = new byte[Layout.LayerBytes], 0, 0, lw, lh);
            }
            layerImage.SetData(Layout.LayerWidth, Layout.LayerHeight, false, Layout.Format, bytes);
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
