using Core.Game.Rendering;
using Godot;
using Sadk.Engine;
using Sadk.Engine.Simulation;
using Sadk.Presentation.Rendering;

namespace Core.MapEditor;

/// <summary>
/// The overlays' drawing (docs/remake/map-editor.md §3, View):
/// hexagons that drape over a cell's ground or the water above it, dashes, rings and ribbons laid on the ground, and grid lines,
/// collected into one mesh in the overlays' render layer (<see cref="RenderLayers.Overlays"/>, which Render map draws when asked)
/// with the vertices' colours. Built once per change, never per frame.
/// </summary>
[ModApi(Since = "0.3")]
public sealed class OverlayMesh(MapGeometry g)
{
    readonly List<Vector3> pos = new(), linePos = new();
    readonly List<Color> col = new(), lineCol = new();
    readonly List<int> idx = new();

    /// <summary>
    /// How far above the ground the marks lie.
    /// </summary>
    public const float Lift = GroundMarks.Lift;

    /// <summary>
    /// Nothing was drawn.
    /// </summary>
    public bool IsEmpty => pos.Count == 0 && linePos.Count == 0;

    /// <summary>
    /// The ground or the water surface at a Godot point, whichever is higher, lifted by <paramref name="lift"/>.
    /// </summary>
    public float Ground(float x, float z, float lift = Lift) => MathF.Max(g.HeightAt(x, z), g.WaterY) + lift;

    /// <summary>
    /// A point on the ground (or the water) at a Godot position.
    /// </summary>
    public Vector3 OnGround(Vector3 p, float lift = Lift) => new(p.X, Ground(p.X, p.Z, lift), p.Z);

    /// <summary>
    /// One flat hexagon over a cell, following the terrain: 19 points (the centre, the corners, the half-way points and the edges'
    /// middles), so it drapes over the cell's four height steps. <paramref name="scale"/> 1 is a cell wide.
    /// </summary>
    public void Hex(MapPos cell, Color c, float scale = 0.93f)
    {
        float r = scale * 4 * g.StepX / MathF.Sqrt(3);
        var ctr = g.CellCenter(cell);
        int b = pos.Count;
        Vector3 At(float ox, float oz) => new(ctr.X + ox, Ground(ctr.X + ox, ctr.Z + oz), ctr.Z + oz);
        pos.Add(At(0, 0));
        Span<Vector2> corners = stackalloc Vector2[6];
        for (int k = 0; k < 6; k++)
        {
            float a = Mathf.DegToRad(30 + 60 * k);
            corners[k] = new Vector2(MathF.Cos(a), MathF.Sin(a)) * r;
        }
        for (int k = 0; k < 6; k++) pos.Add(At(corners[k].X, corners[k].Y));
        for (int k = 0; k < 6; k++) pos.Add(At(corners[k].X * 0.5f, corners[k].Y * 0.5f));
        for (int k = 0; k < 6; k++)
        {
            var e = (corners[k] + corners[(k + 1) % 6]) * 0.5f;
            pos.Add(At(e.X, e.Y));
        }
        for (int k = 0; k < 19; k++) col.Add(c);
        for (int k = 0; k < 6; k++)
        {
            int k1 = (k + 1) % 6, K = b + 1 + k, K1 = b + 1 + k1, M = b + 7 + k, M1 = b + 7 + k1, E = b + 13 + k;
            idx.AddRange([b, M, M1, M, K, E, M, E, M1, M1, E, K1]);
        }
    }

    /// <summary>
    /// A small flat hexagon around a vertex of the detailed grid, following the terrain: the vertex's share of the lattice (a cell's
    /// hexagon a quarter as wide), 7 points. <paramref name="scale"/> 1 touches the neighbours' hexagons.
    /// </summary>
    public void VertexHex(FinePos v, Color c, float scale = 0.85f)
    {
        float r = scale * g.StepX / MathF.Sqrt(3);
        var ctr = g.Vertex(v.X, v.Y);
        int b = pos.Count;
        pos.Add(new Vector3(ctr.X, Ground(ctr.X, ctr.Z), ctr.Z));
        for (int k = 0; k < 6; k++)
        {
            float a = Mathf.DegToRad(30 + 60 * k);
            float x = ctr.X + MathF.Cos(a) * r, z = ctr.Z + MathF.Sin(a) * r;
            pos.Add(new Vector3(x, Ground(x, z), z));
        }
        for (int k = 0; k < 7; k++) col.Add(c);
        for (int k = 0; k < 6; k++) idx.AddRange([b, b + 1 + k, b + 1 + (k + 1) % 6]);
    }

    /// <summary>
    /// A flat band from <paramref name="a"/> to <paramref name="b"/> on the ground, <paramref name="width"/> wide.
    /// </summary>
    public void Dash(Vector3 a, Vector3 b, float width, Color c, float lift = Lift)
    {
        var d = b - a;
        d.Y = 0;
        if (d.LengthSquared() < 1e-6f) return;
        var side = new Vector3(-d.Z, 0, d.X).Normalized() * (width / 2);
        int i = pos.Count;
        pos.Add(OnGround(a - side, lift));
        pos.Add(OnGround(a + side, lift));
        pos.Add(OnGround(b - side, lift));
        pos.Add(OnGround(b + side, lift));
        for (int k = 0; k < 4; k++) col.Add(c);
        idx.AddRange([i, i + 1, i + 2, i + 2, i + 1, i + 3]);
    }

    /// <summary>
    /// A band along points on the ground, <paramref name="width"/> wide.
    /// </summary>
    public void Ribbon(IReadOnlyList<Vector3> points, float width, Color c, float lift = Lift)
    {
        for (int i = 0; i + 1 < points.Count; i++) Dash(points[i], points[i + 1], width, c, lift);
    }

    /// <summary>
    /// A ring of <paramref name="radius"/> around a point, laid on the ground.
    /// </summary>
    public void Ring(Vector3 centre, float radius, Color c, float width = 0.5f, int segments = 48)
    {
        for (int k = 0; k < segments; k++)
        {
            float a0 = Mathf.Tau * k / segments, a1 = Mathf.Tau * (k + 1) / segments;
            Dash(centre + new Vector3(MathF.Cos(a0), 0, MathF.Sin(a0)) * radius, centre + new Vector3(MathF.Cos(a1), 0, MathF.Sin(a1)) * radius,
                width, c, Lift * 2);
        }
    }

    /// <summary>
    /// A thin line between two points (the grids).
    /// </summary>
    public void Line(Vector3 a, Vector3 b, Color c)
    {
        linePos.Add(a);
        linePos.Add(b);
        lineCol.Add(c);
        lineCol.Add(c);
    }

    /// <summary>
    /// The mesh of what was drawn, in the overlays' render layer; null when nothing was.
    /// </summary>
    public MeshInstance3D? Build()
    {
        if (IsEmpty) return null;
        var mesh = new ArrayMesh();
        var material = OverlayLook.Material;
        if (pos.Count > 0)
        {
            var arrays = new Godot.Collections.Array();
            arrays.Resize((int)Mesh.ArrayType.Max);
            arrays[(int)Mesh.ArrayType.Vertex] = pos.ToArray();
            arrays[(int)Mesh.ArrayType.Color] = col.ToArray();
            arrays[(int)Mesh.ArrayType.Index] = idx.ToArray();
            MeshSurfaces.Add(mesh, Mesh.PrimitiveType.Triangles, arrays);
            mesh.SurfaceSetMaterial(mesh.GetSurfaceCount() - 1, material);
        }
        if (linePos.Count > 0)
        {
            var arrays = new Godot.Collections.Array();
            arrays.Resize((int)Mesh.ArrayType.Max);
            arrays[(int)Mesh.ArrayType.Vertex] = linePos.ToArray();
            arrays[(int)Mesh.ArrayType.Color] = lineCol.ToArray();
            MeshSurfaces.Add(mesh, Mesh.PrimitiveType.Lines, arrays);
            mesh.SurfaceSetMaterial(mesh.GetSurfaceCount() - 1, material);
        }
        return new MeshInstance3D { Mesh = mesh, CastShadow = GeometryInstance3D.ShadowCastingSetting.Off, Layers = RenderLayers.Overlays };
    }

    /// <summary>
    /// The font size of a label (<see cref="Label"/>).
    /// </summary>
    public const int LabelSize = 24;

    /// <summary>
    /// The font size of a start position's label, larger than the others and laid out first (<see cref="OverlayLabels"/>).
    /// </summary>
    public const int StartLabelSize = 34;

    /// <summary>
    /// A label of constant screen size above a point, drawn through the terrain, in the overlays' render layer; one that would
    /// overlap another on the screen is hidden (<see cref="OverlayLabels"/>).
    /// </summary>
    public static Label3D Label(Vector3 at, string text, Color colour, int size = LabelSize)
    {
        var label = new Label3D
        {
            Text = text, Position = at + new Vector3(0, 1.5f, 0), Billboard = BaseMaterial3D.BillboardModeEnum.Enabled, NoDepthTest = true,
            FixedSize = true, FontSize = size, PixelSize = 0.00035f, Modulate = new Color(colour.Lightened(0.4f), 1),
            OutlineSize = 8, OutlineModulate = new Color(0, 0, 0), RenderPriority = 120, Layers = RenderLayers.Overlays,
            AutoTranslateMode = Node.AutoTranslateModeEnum.Disabled,
        };
        label.AddToGroup(OverlayLabels.Group);
        return label;
    }

    /// <summary>
    /// A colour from a name, the same in every run.
    /// </summary>
    public static Color Hashed(string key, float alpha = 0.6f)
    {
        uint h = Sadk.Formats.Container.Crc32.Compute(System.Text.Encoding.UTF8.GetBytes(key));
        return Color.FromHsv((h % 360) / 360f, 0.55f + (h >> 9) % 40 / 100f, 0.85f + (h >> 17) % 15 / 100f, alpha);
    }
}

/// <summary>
/// How the overlays are drawn (docs/remake/map-editor.md §3, View): hidden by the hills in front of them, or through them (the
/// View menu's "Overlays through the hills"). One material for every overlay, so the switch reaches
/// all of them at once.
/// </summary>
[ModApi(Since = "0.3")]
public static class OverlayLook
{
    static Material? material;
    static bool onTop;

    /// <summary>
    /// The overlays' material: the marks' (<see cref="GroundMarks.Make"/>: unshaded, the vertices' colours, transparent, drawn
    /// after the map, pulled towards the eye so the terrain cuts no holes into them).
    /// </summary>
    public static Material Material
    {
        get
        {
            // made again once the marks' shaders are loaded
            if (material is null || material is StandardMaterial3D && GroundMarks.Shaders is not null) material = Make(onTop);
            return material;
        }
    }

    static Material Make(bool through)
    {
        var made = GroundMarks.Make(false);
        Apply(made, through);
        return made;
    }

    // through the hills or not: the shader's variant, or the plain material's depth test
    static void Apply(Material m, bool through)
    {
        if (m is ShaderMaterial s && GroundMarks.Shaders is { } shaders) s.Shader = through ? shaders.OnTop : shaders.Normal;
        else if (m is StandardMaterial3D plain) plain.NoDepthTest = through;
        m.RenderPriority = through ? 110 : 100;
    }

    /// <summary>
    /// The overlays are drawn through the hills.
    /// </summary>
    public static bool OnTop
    {
        get => onTop;
        set
        {
            onTop = value;
            Apply(Material, value);
        }
    }
}

/// <summary>
/// The node of an overlay: it calls back every frame (an overlay that draws what changed a little at a time).
/// </summary>
public sealed partial class OverlayNode : Node3D
{
    /// <summary>
    /// Called every frame with the frame's seconds.
    /// </summary>
    public Action<double>? Frame { get; set; }

    public override void _Process(double delta) => Frame?.Invoke(delta);
}
