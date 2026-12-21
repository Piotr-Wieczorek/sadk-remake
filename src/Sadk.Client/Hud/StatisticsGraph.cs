using Godot;
using Core.Game.Rendering.Panels;
using System.Runtime.InteropServices;

namespace Core.Game.Rendering.Hud;

/// <summary>
/// The attributes of a curve widget (<c>nUi::Graph</c>, 0x298 bytes; hud-panels.md §2.2) as <c>Graph::LoadFromXml</c> S 004c9940
/// reads them: the line texture, <c>lineThickness</c> (a half width in fractions of the screen), the four u and two v
/// coordinates of <c>mappingX</c> / <c>mappingY</c> (divided by the texture's created size at load), the colour, the smoothing,
/// the two animations <c>alphaani</c> and <c>lineani</c> ({rate, amplitude}) and <c>clipping</c>.
/// </summary>
public sealed record GraphStyle(string? Texture, float Thickness, float[] MappingX, float[] MappingY, Color Colour, float Strength,
    int Iterations, Vector2 AlphaAni, Vector2 LineAni, bool Clipping)
{
    /// <summary>
    /// The style of an element with its templates applied; what it leaves out is the constructor's (a white curve, no
    /// smoothing, no animation; the shipped template <c>graph</c> sets every attribute).
    /// </summary>
    public static GraphStyle Of(UiElement e)
    {
        var x = UiLayout.Numbers(e.Attr("mappingX"));
        var y = UiLayout.Numbers(e.Attr("mappingY"));
        return new GraphStyle(e.Attr("texture"), e.Float("lineThickness", 0f), x.Length == 4 ? x : new float[4], y.Length == 2 ? y : new float[2],
            UiLayout.Colour(e.Attr("color")) ?? Colors.White, e.Float("smoothingStrength", 0f), e.Int("smoothingIterations", 0),
            e.Pair("alphaani") ?? Vector2.Zero, e.Pair("lineani") ?? Vector2.Zero, e.Bool("clipping", false));
    }
}

/// <summary>
/// The line mesh of a curve (<c>Graph::BuildLineMesh</c> S 004c8fd0) extruded as <c>ui_graphshader.fx</c>'s vertex program does
/// it (hud-panels.md §2.2), on the CPU: the shader's work is per curve, not per frame, so it is baked when the points change.
/// </summary>
public static class GraphMesh
{
    /// <summary>
    /// The six indices of a segment (<c>{0, 1, 2, 2, 1, 3}</c>, table S 0087c2fc), plus twice the segment's index.
    /// </summary>
    static readonly int[] Quad = { 0, 1, 2, 2, 1, 3 };

    /// <summary>
    /// The triangles of a curve through <paramref name="points"/> (normalised, y up; at least two, else none), drawn in the
    /// rectangle <paramref name="rect"/> (pixels: the widget's place plus its <c>offset</c>, its size times its <c>scale</c>):
    /// <list type="bullet">
    /// <item><description>each point gives two vertices, side −1 then +1, at <c>(x, 1 − y)</c>, with the previous and the next
    /// point; the first point's previous and the last point's next are extrapolated (<c>2p − neighbour</c>); <c>u</c> is
    /// <c>mappingX[0]</c> at the first point, <c>mappingX[3]</c> at the last, else
    /// <c>mappingX[1] + (mappingX[2] − mappingX[1]) · (i − 1) / (n − 2)</c>; <c>v</c> is <c>mappingY[side]</c>;</description></item>
    /// <item><description>the vertex program: the three points scaled and moved into the screen (fractions; here
    /// <paramref name="screen"/> pixels), <c>normal(a, b) = normalize((b − a).y, −(b − a).x)</c> in those fractions, the vertex
    /// moved by <c>normalize(normal(prev, pos) + normal(pos, next)) · side · thickness</c>, so the half width
    /// <paramref name="thickness"/> is a fraction of each screen axis, not corrected for the aspect or a bend.</description></item>
    /// </list>
    /// Returns the vertex positions (pixels, in the rectangle's space), their texture coordinates (the mapping divided by
    /// <paramref name="textureSize"/>) and the indices.
    /// </summary>
    public static (Vector2[] Positions, Vector2[] Uvs, int[] Indices) Build(IReadOnlyList<Vector2> points, Rect2 rect, Vector2 screen,
        float thickness, float[] mappingX, float[] mappingY, Vector2 textureSize) =>
        Rebuild(points, rect, screen, thickness, mappingX, mappingY, textureSize, Array.Empty<Vector2>(), Array.Empty<Vector2>(), Array.Empty<int>());

    // A new range or line width changes positions while keeping the same number of vertices and triangles.
    internal static (Vector2[] Positions, Vector2[] Uvs, int[] Indices) Rebuild(IReadOnlyList<Vector2> points, Rect2 rect, Vector2 screen,
        float thickness, float[] mappingX, float[] mappingY, Vector2 textureSize, Vector2[] positions, Vector2[] uvs, int[] indices)
    {
        int n = points.Count;
        if (n < 2) return (Array.Empty<Vector2>(), Array.Empty<Vector2>(), Array.Empty<int>());
        if (positions.Length != n * 2)
        {
            positions = new Vector2[n * 2];
            uvs = new Vector2[n * 2];
            indices = new int[(n - 1) * 6];
            for (int s = 0; s < n - 1; s++)
                for (int k = 0; k < 6; k++) indices[s * 6 + k] = Quad[k] + s * 2;
        }
        // a point of the mesh in pixels: (x, 1 − y) scaled into the rectangle
        Vector2 Pixel(Vector2 p) => rect.Position + new Vector2(p.X * rect.Size.X, (1f - p.Y) * rect.Size.Y);
        for (int i = 0; i < n; i++)
        {
            var cur = points[i];
            var prev = i > 0 ? points[i - 1] : cur * 2f - points[1];
            var next = i < n - 1 ? points[i + 1] : cur * 2f - points[n - 2];
            var pos = Pixel(cur);
            // the normals in fractions of the screen, as the vertex program computes them
            var a = (pos - Pixel(prev)) / screen;
            var b = (Pixel(next) - pos) / screen;
            var tangent = (Normal(a) + Normal(b)).Normalized();
            float u = i == 0 ? mappingX[0] : i == n - 1 ? mappingX[3] : mappingX[1] + (mappingX[2] - mappingX[1]) * ((i - 1) / (float)(n - 2));
            for (int side = 0; side < 2; side++)
            {
                float dir = side == 0 ? -1f : 1f;
                positions[i * 2 + side] = pos + tangent * dir * thickness * screen;
                uvs[i * 2 + side] = new Vector2(u / textureSize.X, mappingY[side] / textureSize.Y);
            }
        }
        return (positions, uvs, indices);
    }

    // normalize(float2(d.y, -d.x)); a zero vector stays zero (the shader's normalize would give no number there)
    static Vector2 Normal(Vector2 d) => new Vector2(d.Y, -d.X).Normalized();

    /// <summary>
    /// The created size of a texture side (<c>D3DX_DEFAULT</c>: rounded up to a power of two), which the mapping is divided by.
    /// </summary>
    public static float CreatedSide(float side)
    {
        int s = Math.Max(1, (int)side), p = 1;
        while (p < s) p <<= 1;
        return p;
    }
}

/// <summary>
/// A curve (<c>nUi::Graph</c>; hud-panels.md §2.2, §3.1.3): its place and <see cref="GraphStyle"/> from the layout, its stored
/// points, and the mesh of their smoothed copy, drawn with the line texture in the curve's colour.
/// <para>
/// <c>SetPoints</c> S 006424e0 stores the points unchanged, smooths a copy (<see cref="StatisticsCurves.Smooth"/>) and builds
/// the mesh from the copy (<see cref="GraphMesh.Build"/>; fewer than two points keep the old mesh). <c>Graph::Draw</c> S 004c7f90
/// draws it in the rectangle moved by <see cref="GraphOffset"/> and sized by <see cref="GraphScale"/>, the colour's alpha times
/// the widget's opacity (Godot's modulate), times <c>1 − (sin(t · rate) · amp + amp)</c> while <c>alphaani</c>'s rate is not 0,
/// and the half width raised by <c>amp · thickness</c> in the frames where <c>rand() &amp; int(rate)</c> is 0 while
/// <c>lineani</c>'s rate is not 0 (both rates are 0 in the shipped template). The pixel is the texture × the colour,
/// alpha-blended. With <c>clipping</c> the curve is cut at the widget's rectangle.
/// </para>
/// <para>
/// [TODO] S 004c7f90: the original draws the mesh between <c>EnableStencilNoOverdraw(true)</c> and <c>(false)</c>, so where
/// two segments of one curve overlap (a sharp bend) a pixel is drawn once; Godot's canvas has no stencil, so such a pixel is
/// blended twice here.
/// </para>
/// </summary>
public sealed partial class UiGraph : Control
{
    readonly List<Vector2> points = new();
    Vector2[] positions = Array.Empty<Vector2>(), uvs = Array.Empty<Vector2>();
    int[] indices = Array.Empty<int>();
    Vector2[] smoothed = Array.Empty<Vector2>();
    Color[] colours = Array.Empty<Color>();
    Texture2D? texture;
    double seconds;
    bool lineWide;

    /// <summary>
    /// The style (the layout's attributes over the template's).
    /// </summary>
    public GraphStyle Style { get; private set; } = new(null, 0f, new float[4], new float[2], Colors.White, 0f, 0, Vector2.Zero, Vector2.Zero, false);

    /// <summary>
    /// The colour (<c>+0x20c</c>); a curve's owner replaces the layout's.
    /// </summary>
    public Color Colour
    {
        get => colour;
        set
        {
            if (colour == value) return;
            colour = value;
            QueueRedraw();
        }
    }

    Color colour = Colors.White;

    /// <summary>
    /// <c>+0x284</c>: pixels added to the widget's place when drawing.
    /// </summary>
    public Vector2 GraphOffset { get; private set; }

    /// <summary>
    /// <c>+0x28c</c>: multiplies the widget's size when drawing.
    /// </summary>
    public Vector2 GraphScale { get; private set; } = Vector2.One;

    /// <summary>
    /// The screen the thickness is a fraction of (the layouts' reference size, as the remake draws the interface at it).
    /// </summary>
    public Vector2 Screen { get; set; } = HudFrame.Reference;

    /// <summary>
    /// The stored points (<c>+0x1c4</c>), normalised, y up.
    /// </summary>
    public IReadOnlyList<Vector2> Points => points;

    /// <summary>
    /// The points of the mesh (the smoothed copy of the last <see cref="SetPoints(ReadOnlySpan{Vector2})"/> with two or more points).
    /// </summary>
    public IReadOnlyList<Vector2> MeshPoints => smoothed;

    /// <summary>
    /// Makes the curve from its element (template applied), under <paramref name="parent"/> of size <paramref name="parentSize"/>.
    /// </summary>
    public static UiGraph Make(UiBuilder ui, UiElement e, Control parent, Vector2 parentSize)
    {
        var g = new UiGraph { Name = e.Name, MouseFilter = MouseFilterEnum.Ignore };
        var r = e.Rect(parentSize, ui.Screen);
        g.Position = r.Position;
        g.Size = r.Size;
        g.Style = GraphStyle.Of(e);
        g.Colour = g.Style.Colour;
        g.ClipContents = g.Style.Clipping;
        g.texture = ui.Texture(g.Style.Texture);
        g.Screen = ui.Screen;
        parent.AddChild(g);
        return g;
    }

    /// <summary>
    /// The place the curve is drawn in: <c>scale.x = n / range</c> and <c>offset.x = W − W · scale.x</c> (the curve anchored at
    /// the right edge; <c>StatsGraphPlayers::RefreshGraphs</c> S 00642fe0, <c>StatsGraphInventory::RefreshGraphs</c> S 00642590).
    /// </summary>
    public void SetHorizontal(float scaleX, float offsetX)
    {
        if (GraphScale.X.Equals(scaleX) && GraphOffset.X.Equals(offsetX)) return;
        GraphScale = new Vector2(scaleX, GraphScale.Y);
        GraphOffset = new Vector2(offsetX, GraphOffset.Y);
        Rebuild();
    }

    /// <summary>
    /// <c>Graph::SetPoints</c> S 006424e0.
    /// </summary>
    public void SetPoints(IReadOnlyList<Vector2> list)
    {
        // the same points again give the same mesh (the original rebuilds it; the remake spares the work)
        if (list.Count == points.Count && list.SequenceEqual(points) && (list.Count < 2 || smoothed.Length > 0)) return;
        points.Clear();
        points.AddRange(list);
        SmoothAndRebuild();
    }

    /// <summary>Copies the active slice of a reusable point buffer when the curve changes.</summary>
    public void SetPoints(ReadOnlySpan<Vector2> span)
    {
        if (span.Length == points.Count && span.SequenceEqual(CollectionsMarshal.AsSpan(points)) && (span.Length < 2 || smoothed.Length > 0)) return;
        points.Clear();
        points.AddRange(span);
        SmoothAndRebuild();
    }

    void SmoothAndRebuild()
    {
        if (points.Count < 2) return;
        var copy = StatisticsCurves.Smooth(points, Style.Strength, Style.Iterations);
        smoothed = copy;
        Rebuild();
    }

    /// <summary>
    /// The stored points resized to <paramref name="n"/> (<c>std::list::resize</c>: new points at 0, 0; the rest kept).
    /// </summary>
    public void Resize(int n)
    {
        if (points.Count > n) points.RemoveRange(n, points.Count - n);
        while (points.Count < n) points.Add(Vector2.Zero);
    }

    /// <summary>
    /// <c>RefreshGraphs</c> step 2 of the player graph: an emptied point list (<c>SetStatisticCategory</c> S 00642d60); the mesh
    /// stays until the next points.
    /// </summary>
    public void ClearPoints() => points.Clear();

    void Rebuild()
    {
        var rect = new Rect2(GraphOffset, Size * GraphScale);
        float thickness = Style.Thickness * (lineWide ? 1f + Style.LineAni.Y : 1f);
        var size = texture is null ? Vector2.One : new Vector2(GraphMesh.CreatedSide(texture.GetWidth()), GraphMesh.CreatedSide(texture.GetHeight()));
        (positions, uvs, indices) = GraphMesh.Rebuild(smoothed, rect, Screen, thickness, Style.MappingX, Style.MappingY, size,
            positions, uvs, indices);
        QueueRedraw();
    }

    public override void _Process(double delta)
    {
        using var timedFrame = Sadk.Presentation.Simulation.FrameProfile.Time(this, "_Process");
        if (!IsVisibleInTree()) return;
        if (Style.AlphaAni.X != 0f)
        {
            seconds += delta;
            QueueRedraw();
        }
        if (Style.LineAni.X != 0f)
        {
            // Graph::Draw S 004c7f90 at 0x004c814e: rand() & int(rate) == 0 widens the line this frame
            bool wide = (GD.Randi() & 0x7fff & (uint)(int)Style.LineAni.X) == 0;
            if (wide != lineWide)
            {
                lineWide = wide;
                Rebuild();
            }
        }
    }

    public override void _Draw()
    {
        if (texture is null || indices.Length == 0) return;
        var c = Colour;
        if (Style.AlphaAni.X != 0f) c.A *= 1f - (MathF.Sin((float)seconds * Style.AlphaAni.X) * Style.AlphaAni.Y + Style.AlphaAni.Y);
        if (colours.Length != positions.Length) colours = new Color[positions.Length];
        Array.Fill(colours, c);
        RenderingServer.CanvasItemAddTriangleArray(GetCanvasItem(), indices, positions, colours, uvs, null, null, texture.GetRid());
    }
}
