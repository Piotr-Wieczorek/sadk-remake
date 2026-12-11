using Godot;
using Sadk.Engine;
using Sadk.Engine.Simulation;
using Sadk.Presentation.Rendering;

namespace Core.MapEditor;

/// <summary>
/// Marks drawn on the ground of the edited map (docs/remake/map-editor.md §4.1): the modes' cursors and the overlays' cells, as
/// meshes that follow the terrain (or the water surface where it is higher), partly transparent inside with an opaque border.
/// Never part of the map; they go under <see cref="EditorContext.Marks"/>.
/// </summary>
[ModApi(Since = "0.3")]
public static class GroundMarks
{
    /// <summary>
    /// How far above the ground the marks lie, in world units.
    /// </summary>
    public const float Lift = 0.12f;

    /// <summary>
    /// The alpha of a mark's inside (its border is opaque).
    /// </summary>
    public const float InsideAlpha = 0.28f;

    /// <summary>
    /// The disc of the detailed grid within <paramref name="radius"/> steps of a vertex (the hexagon the radius counts on,
    /// map-editor.md §4.1), its triangles filled and its edge drawn; radius 0 is a small hexagon around the vertex. On top: drawn
    /// through the hills that would hide it. With a reach (<see cref="EditorContext.Reach"/>), only the part of the disc the tools
    /// reach is drawn (map-editor.md §4.3, Cliff mode: cliffs split the cursors).
    /// </summary>
    public static MeshInstance3D VertexHexagon(EditorContext c, FinePos centre, int radius, Color colour, bool onTop = false,
        IEditorReach? reach = null)
    {
        var map = c.Map;
        bool small = radius == 0;
        int r = Math.Max(radius, 1);
        var centrePos = At(c, centre);
        Vector3 Pos(FinePos v) => small ? centrePos.Lerp(At(c, v), 0.5f) : At(c, v);
        var reached = reach is null || reach is WholeDisc || small ? null : reach.Vertices(centre, r).ToHashSet();
        bool In(FinePos v) => map.InVertexGrid(v) && HexGrid.Distance(v, centre) <= r && (reached is null || reached.Contains(v));
        var mesh = new ImmediateMesh();
        var inside = colour with { A = InsideAlpha };
        int added = 0;
        mesh.SurfaceBegin(Mesh.PrimitiveType.Triangles, Material(onTop));
        foreach (var v in HexGrid.Spiral(centre, r))
        {
            if (!In(v)) continue;
            // the two triangles of the lattice in the sectors between directions 0, 1 and 2: every triangle once
            for (int d = 0; d < 2; d++)
            {
                var a = HexGrid.Step(v, d);
                var b = HexGrid.Step(v, d + 1);
                if (!In(a) || !In(b)) continue;
                foreach (var p in new[] { v, a, b })
                {
                    mesh.SurfaceSetColor(inside);
                    mesh.SurfaceAddVertex(Pos(p));
                }
                added++;
            }
        }
        // an empty surface is not allowed: one degenerate triangle
        if (added == 0)
            for (int i = 0; i < 3; i++) mesh.SurfaceAddVertex(centrePos);
        mesh.SurfaceEnd();
        if (reached is null) AddOutline(mesh, HexGrid.Ring(centre, r).Where(map.InVertexGrid).Select(Pos).ToList(), colour, onTop);
        else AddOutlinePieces(mesh, HexGrid.Ring(centre, r).Select(v => In(v) ? Pos(v) : (Vector3?)null).ToList(), colour, onTop);
        return Instance(mesh);
    }

    // the ring's pieces between neighbouring drawn vertices (a ring the reach cut)
    static void AddOutlinePieces(ImmediateMesh mesh, List<Vector3?> ring, Color colour, bool onTop)
    {
        var pieces = new List<(Vector3, Vector3)>();
        for (int i = 0; i < ring.Count; i++)
            if (ring[i] is { } a && ring[(i + 1) % ring.Count] is { } b) pieces.Add((a, b));
        if (pieces.Count == 0) return;
        mesh.SurfaceBegin(Mesh.PrimitiveType.Lines, Material(onTop));
        foreach (var (a, b) in pieces)
        {
            mesh.SurfaceSetColor(colour with { A = 1 });
            mesh.SurfaceAddVertex(a);
            mesh.SurfaceSetColor(colour with { A = 1 });
            mesh.SurfaceAddVertex(b);
        }
        mesh.SurfaceEnd();
    }

    /// <summary>
    /// One hexagon per cell of the logical grid, each in its colour (inside alpha as given), following the ground: 19 points a
    /// cell, so it drapes over the cell's height steps.
    /// </summary>
    public static MeshInstance3D CellHexagons(EditorContext c, IEnumerable<(MapPos Cell, Color Colour)> cells, float scale = 0.93f,
        bool onTop = false)
    {
        var g = c.Geometry;
        float r = scale * 4 * g.StepX / MathF.Sqrt(3);
        var corners = Enumerable.Range(0, 6).Select(k =>
        {
            float a = Mathf.DegToRad(30 + 60 * k);
            return new Vector2(MathF.Cos(a), MathF.Sin(a)) * r;
        }).ToArray();
        var mesh = new ImmediateMesh();
        bool any = false;
        mesh.SurfaceBegin(Mesh.PrimitiveType.Triangles, Material(onTop));
        foreach (var (cell, colour) in cells)
        {
            any = true;
            var ctr = g.CellCenter(cell);
            Vector3 P(Vector2 o)
            {
                float x = ctr.X + o.X, z = ctr.Z + o.Y;
                return new Vector3(x, MathF.Max(g.HeightAt(x, z), g.WaterY) + Lift, z);
            }
            for (int k = 0; k < 6; k++)
            {
                var k0 = corners[k];
                var k1 = corners[(k + 1) % 6];
                var m0 = k0 * 0.5f;
                var m1 = k1 * 0.5f;
                var e = (k0 + k1) * 0.5f;
                foreach (var o in new[] { Vector2.Zero, m0, m1, m0, k0, e, m0, e, m1, m1, e, k1 })
                {
                    mesh.SurfaceSetColor(colour);
                    mesh.SurfaceAddVertex(P(o));
                }
            }
        }
        if (!any)
        {
            // an empty surface is not allowed: one degenerate triangle
            for (int i = 0; i < 3; i++) mesh.SurfaceAddVertex(Vector3.Zero);
        }
        mesh.SurfaceEnd();
        return Instance(mesh);
    }

    /// <summary>
    /// A vertex's Godot position on the ground or the water, lifted by <see cref="Lift"/>.
    /// </summary>
    public static Vector3 At(EditorContext c, FinePos v)
    {
        var g = c.Geometry;
        var p = g.Vertex(v.X, v.Y);
        return p with { Y = MathF.Max(p.Y, g.WaterY) + Lift };
    }

    static void AddOutline(ImmediateMesh mesh, List<Vector3> ring, Color colour, bool onTop)
    {
        if (ring.Count < 2) return;
        mesh.SurfaceBegin(Mesh.PrimitiveType.LineStrip, Material(onTop));
        foreach (var p in ring.Append(ring[0]))
        {
            mesh.SurfaceSetColor(colour with { A = 1 });
            mesh.SurfaceAddVertex(p);
        }
        mesh.SurfaceEnd();
    }

    static MeshInstance3D Instance(ImmediateMesh mesh) =>
        new() { Mesh = mesh, CastShadow = GeometryInstance3D.ShadowCastingSetting.Off };

    static Material? normal, through;

    /// <summary>
    /// The marks' shader (core.mapeditor's asset): the vertices' colours, unshaded, each vertex pulled towards the eye so the
    /// finer drawn terrain cuts no holes into a mark; <see cref="OnTopShaderPath"/> draws through the hills.
    /// </summary>
    public const string ShaderPath = "shaders/mapeditor/marks.gdshader";

    /// <summary>
    /// The marks' shader drawn through the hills.
    /// </summary>
    public const string OnTopShaderPath = "shaders/mapeditor/marks_ontop.gdshader";

    /// <summary>
    /// The marks' shaders, loaded once from the render context (<see cref="LoadShaders"/>); null until then or when they could
    /// not be loaded, and the marks drawn with a plain material instead.
    /// </summary>
    internal static (Shader Normal, Shader OnTop)? Shaders { get; private set; }

    /// <summary>
    /// Loads the marks' shaders (the editor, when it opens); a shader that cannot be loaded is reported and the marks keep a plain
    /// material, without the pull.
    /// </summary>
    public static void LoadShaders(RenderContext rc, Action<string> report)
    {
        if (Shaders is not null) return;
        try
        {
            Shaders = (rc.Assets.Load<Shader>(ShaderPath, Sadk.Engine.Assets.AssetKinds.Shader),
                rc.Assets.Load<Shader>(OnTopShaderPath, Sadk.Engine.Assets.AssetKinds.Shader));
            normal = through = null;
        }
        catch (Sadk.Engine.Assets.AssetLoadException e)
        {
            report($"{ShaderPath}: {e.Message}; the marks are drawn without their shader");
        }
    }

    /// <summary>
    /// The marks' material: unshaded, the vertices' colours, transparent, drawn after the map (and through it, on top).
    /// </summary>
    public static Material Material(bool onTop) => onTop
        ? through ??= Make(true)
        : normal ??= Make(false);

    /// <summary>
    /// A material of the marks: their shader's (<see cref="ShaderPath"/>, <see cref="OnTopShaderPath"/>) when it is loaded, else
    /// a plain one.
    /// </summary>
    internal static Material Make(bool onTop)
    {
        int priority = onTop ? 110 : 100;
        if (Shaders is { } s) return new ShaderMaterial { Shader = onTop ? s.OnTop : s.Normal, RenderPriority = priority };
        return new StandardMaterial3D
        {
            ShadingMode = BaseMaterial3D.ShadingModeEnum.Unshaded,
            VertexColorUseAsAlbedo = true,
            Transparency = BaseMaterial3D.TransparencyEnum.Alpha,
            CullMode = BaseMaterial3D.CullModeEnum.Disabled,
            NoDepthTest = onTop,
            RenderPriority = priority,
        };
    }
}
