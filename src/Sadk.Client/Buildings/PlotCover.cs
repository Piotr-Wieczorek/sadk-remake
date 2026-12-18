using Godot;
using Core.Game.Rendering.Terrain;

namespace Core.Game.Rendering.Buildings;

/// <summary>
/// The ground the house decals cover (docs/remake/renderer.md §8.2; the remake's own): the plots of the building sites and
/// the harbour places as their decals' triangles in Godot's x, z, their texture coordinates and the decal texture's alpha.
/// The original draws the streets before the house decals (<c>CMapRenderer::Render</c> S 006898f0: the streets are layer 2,
/// the buildings with their decals layer 4) and blends the decal over them (<c>house_decal.fx</c>), so a street that runs
/// under a plot's soft rim (its alpha rises from 0 to about 0.8) shows through it. The remake cuts the streets off under
/// these plots instead (<see cref="PlotCoverLayer"/>, <c>shaders/buildings/plot_cover.gdshaderinc</c>), a fix of the look
/// outside the simulation; a finished building's plot lets them show through as the original's (the maintainer's choice,
/// 2026-10-26). The layers that lay a decal claim its shape here (<see cref="DecalMeshes.CoverStreets"/>) for as long as
/// it covers; an open registry: any owner may claim, by its own key. Main thread only.
/// </summary>
public sealed class PlotCover
{
    /// <summary>
    /// A plot: its triangles, three corners each in Godot's x, z, the texture coordinate of every corner, and the alpha of
    /// the decal's texture.
    /// </summary>
    public sealed record Shape(Vector2[] Corners, Vector2[] Uvs, DecalAlpha Alpha)
    {
        /// <summary>
        /// The x, z box of the corners (x, y of the rectangle being Godot's x, z).
        /// </summary>
        public Rect2 Box { get; } = BoxOf(Corners);

        static Rect2 BoxOf(Vector2[] corners)
        {
            if (corners.Length == 0) return new Rect2();
            var min = corners[0];
            var max = corners[0];
            foreach (var c in corners) { min = min.Min(c); max = max.Max(c); }
            return new Rect2(min, max - min);
        }
    }

    readonly Dictionary<object, Shape> shapes = new();
    readonly Dictionary<Texture2D, DecalAlpha?> alphas = new();

    /// <summary>
    /// The cover changed within an x, z box (a plot came, went or moved).
    /// </summary>
    public event Action<Rect2>? Changed;

    /// <summary>
    /// Every claimed plot.
    /// </summary>
    public IEnumerable<Shape> Shapes => shapes.Values;

    public int Count => shapes.Count;

    /// <summary>
    /// An owner claims a plot (replacing its earlier one).
    /// </summary>
    public void Claim(object owner, Shape shape)
    {
        var box = shapes.TryGetValue(owner, out var old) ? old.Box.Merge(shape.Box) : shape.Box;
        shapes[owner] = shape;
        Changed?.Invoke(box);
    }

    /// <summary>
    /// An owner lets its plot go.
    /// </summary>
    public void Release(object owner)
    {
        if (shapes.Remove(owner, out var old)) Changed?.Invoke(old.Box);
    }

    /// <summary>
    /// The alpha of a decal texture, read once per texture (null when it gives no picture).
    /// </summary>
    public DecalAlpha? AlphaOf(Texture2D texture)
    {
        if (alphas.TryGetValue(texture, out var a)) return a;
        a = texture.GetImage() is { } image ? DecalAlpha.From(image) : null;
        alphas[texture] = a;
        return a;
    }
}

/// <summary>
/// A decal texture's alpha on the CPU, sampled at the nearest texel with the texture coordinates wrapped, as the decal's
/// picture is made from it (<see cref="DecalPicture"/>).
/// </summary>
public sealed class DecalAlpha
{
    readonly byte[] alpha;

    public int Width { get; }
    public int Height { get; }

    public DecalAlpha(int width, int height, byte[] alpha)
    {
        if (alpha.Length != width * height) throw new ArgumentException("one alpha byte per texel", nameof(alpha));
        Width = width;
        Height = height;
        this.alpha = alpha;
    }

    /// <summary>
    /// The alpha of a picture (decompressed when it is compressed).
    /// </summary>
    public static DecalAlpha From(Image image)
    {
        if (image.IsCompressed()) image.Decompress();
        if (image.GetFormat() != Image.Format.Rgba8) image.Convert(Image.Format.Rgba8);
        var rgba = image.GetData();
        var a = new byte[image.GetWidth() * image.GetHeight()];
        for (int i = 0; i < a.Length; i++) a[i] = rgba[4 * i + 3];
        return new DecalAlpha(image.GetWidth(), image.GetHeight(), a);
    }

    /// <summary>
    /// The alpha (0 .. 1) at a texture coordinate.
    /// </summary>
    public float At(Vector2 uv)
    {
        int x = (int)MathF.Floor((uv.X - MathF.Floor(uv.X)) * Width) % Width;
        int y = (int)MathF.Floor((uv.Y - MathF.Floor(uv.Y)) * Height) % Height;
        return alpha[y * Width + x] / 255f;
    }
}

/// <summary>
/// The plots' cover as texels over the map's x, z (one byte per texel, 255 fully covered): each texel the most a plot covers
/// of it, the mean over 4 × 4 points of that plot's decal alpha there. Its readers cut a ground layer off where it is covered
/// (<c>shaders/buildings/plot_cover.gdshaderinc</c>). The texels are not kept: a rectangle of them is rastered from the plots
/// that reach it when it is wanted (<see cref="Raster"/>), the texture's tiles one at a time (<see cref="Layer"/>).
/// </summary>
public sealed class PlotCoverTexels
{
    /// <summary>
    /// The points per texel side the cover is the mean of.
    /// </summary>
    public const int Samples = 4;

    readonly float x0, z0;
    // a plot's sample points while it is rastered, and a tile's texels (Layer), kept for the next: one raster runs at a time
    float[] best = [];
    byte[] area = [];

    /// <summary>
    /// A texel's side in world units.
    /// </summary>
    public float Texel { get; }
    public int Width { get; }
    public int Height { get; }

    public PlotCoverTexels(float x0, float z0, float x1, float z1, float texel)
    {
        this.x0 = x0;
        this.z0 = z0;
        Texel = texel;
        Width = Math.Max(1, (int)MathF.Ceiling((x1 - x0) / texel));
        Height = Math.Max(1, (int)MathF.Ceiling((z1 - z0) / texel));
    }

    /// <summary>
    /// The texels over a map's extent: a third of the grid step (half a unit on the shipped maps) [the remake's own: the
    /// plot's rim, about two units wide, spans four texels].
    /// </summary>
    public static PlotCoverTexels For(MapGeometry g)
    {
        var (ex0, ex1, ez0, ez1) = g.Extent;
        return new PlotCoverTexels(ex0, ez0, ex1, ez1, g.StepX / 3);
    }

    /// <summary>
    /// The texture coordinates of a world x, z: u = x · a + b, v = z · c + d.
    /// </summary>
    public Vector4 Mapping => new(1f / (Width * Texel), -x0 / (Width * Texel), 1f / (Height * Texel), -z0 / (Height * Texel));

    /// <summary>
    /// The texels an x, z box touches, grown by one for the filter.
    /// </summary>
    public TexelRect TexelsOf(Rect2 box) =>
        new TexelRect((int)MathF.Floor((box.Position.X - x0) / Texel), (int)MathF.Floor((box.Position.Y - z0) / Texel),
            (int)MathF.Floor((box.End.X - x0) / Texel), (int)MathF.Floor((box.End.Y - z0) / Texel)).Grow(1).Clamp(Width, Height);

    /// <summary>
    /// The texels of a rectangle (clamped to the map) rastered from the plots into <paramref name="into"/>, row by row from
    /// the smallest z, the rectangle's width a row: each plot that reaches it over its own texels there, a texel taking the
    /// most a plot covers of it, 0 where none does. A texel's value does not depend on the rectangle it is rastered in. One
    /// raster at a time: the plots' sample points are kept between calls.
    /// </summary>
    public void Raster(IEnumerable<PlotCover.Shape> shapes, TexelRect rect, Span<byte> into)
    {
        rect = rect.Clamp(Width, Height);
        if (rect.IsEmpty) return;
        into[..rect.Count].Clear();
        foreach (var s in shapes)
        {
            var own = TexelsOf(s.Box);
            var r = new TexelRect(Math.Max(rect.I0, own.I0), Math.Max(rect.J0, own.J0), Math.Min(rect.I1, own.I1), Math.Min(rect.J1, own.J1));
            if (!r.IsEmpty) RasterPlot(s, r, into, rect);
        }
    }

    /// <summary>
    /// Tile <paramref name="tile"/>'s layer of a texture of the cover (<paramref name="layout"/>: R8 over <see cref="Width"/> ×
    /// <see cref="Height"/>) rastered from the plots that reach it into <paramref name="layer"/> (<see cref="TileLayout.LayerBytes"/>),
    /// its border included, the map's edge texels repeated past its sides as <see cref="TileLayout.Fill"/> does.
    /// </summary>
    public void Layer(IEnumerable<PlotCover.Shape> shapes, TileLayout layout, int tile, Span<byte> layer)
    {
        int gx0 = tile % layout.Columns * layout.TileWidth - layout.Border, gy0 = tile / layout.Columns * layout.TileHeight - layout.Border;
        int lw = layout.LayerWidth, lh = layout.LayerHeight;
        var rect = new TexelRect(gx0, gy0, gx0 + lw - 1, gy0 + lh - 1).Clamp(Width, Height);
        if (rect.IsEmpty) { layer[..(lw * lh)].Clear(); return; }
        if (area.Length < rect.Count) area = new byte[Math.Max(rect.Count, lw * lh)];
        Raster(shapes, rect, area);
        int rw = rect.I1 - rect.I0 + 1;
        for (int y = 0; y < lh; y++)
        {
            int sy = Math.Clamp(gy0 + y, rect.J0, rect.J1) - rect.J0;
            for (int x = 0; x < lw; x++) layer[y * lw + x] = area[sy * rw + Math.Clamp(gx0 + x, rect.I0, rect.I1) - rect.I0];
        }
    }

    // one plot over a rectangle of texels: the largest alpha of its triangles at every sample point, a texel the mean of its
    // points, kept where it covers more than what the texel holds (into: the texels of the raster's rectangle whole)
    void RasterPlot(PlotCover.Shape s, TexelRect rect, Span<byte> into, TexelRect whole)
    {
        int w = rect.I1 - rect.I0 + 1, h = rect.J1 - rect.J0 + 1, stride = whole.I1 - whole.I0 + 1;
        int points = w * Samples * h * Samples;
        if (best.Length < points) best = new float[Math.Max(points, 2 * best.Length)];
        else Array.Clear(best, 0, points);
        float sx0 = x0 + rect.I0 * Texel, sz0 = z0 + rect.J0 * Texel, step = Texel / Samples;
        for (int t = 0; t + 2 < s.Corners.Length; t += 3)
        {
            Vector2 a = s.Corners[t], b = s.Corners[t + 1], c = s.Corners[t + 2];
            float den = (b.Y - c.Y) * (a.X - c.X) + (c.X - b.X) * (a.Y - c.Y);
            if (MathF.Abs(den) < 1e-9f) continue;
            var min = a.Min(b).Min(c);
            var max = a.Max(b).Max(c);
            int p0 = Math.Max(0, (int)MathF.Floor((min.X - sx0) / step - 0.5f));
            int p1 = Math.Min(w * Samples - 1, (int)MathF.Ceiling((max.X - sx0) / step - 0.5f));
            int q0 = Math.Max(0, (int)MathF.Floor((min.Y - sz0) / step - 0.5f));
            int q1 = Math.Min(h * Samples - 1, (int)MathF.Ceiling((max.Y - sz0) / step - 0.5f));
            for (int q = q0; q <= q1; q++)
                for (int p = p0; p <= p1; p++)
                {
                    float px = sx0 + (p + 0.5f) * step, pz = sz0 + (q + 0.5f) * step;
                    float l0 = ((b.Y - c.Y) * (px - c.X) + (c.X - b.X) * (pz - c.Y)) / den;
                    float l1 = ((c.Y - a.Y) * (px - c.X) + (a.X - c.X) * (pz - c.Y)) / den;
                    float l2 = 1 - l0 - l1;
                    if (l0 < -1e-5f || l1 < -1e-5f || l2 < -1e-5f) continue;
                    float alpha = s.Alpha.At(s.Uvs[t] * l0 + s.Uvs[t + 1] * l1 + s.Uvs[t + 2] * l2);
                    int k = q * w * Samples + p;
                    if (alpha > best[k]) best[k] = alpha;
                }
        }
        for (int j = 0; j < h; j++)
            for (int i = 0; i < w; i++)
            {
                float sum = 0;
                for (int q = 0; q < Samples; q++)
                    for (int p = 0; p < Samples; p++) sum += best[(j * Samples + q) * w * Samples + i * Samples + p];
                int o = (rect.J0 + j - whole.J0) * stride + rect.I0 + i - whole.I0;
                into[o] = Math.Max(into[o], (byte)MathF.Round(255 * sum / (Samples * Samples)));
            }
    }
}
