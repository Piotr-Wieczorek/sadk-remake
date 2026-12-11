using Godot;
using Sadk.Engine;
using Sadk.Engine.Simulation;

namespace Core.MapEditor.Shaping;

/// <summary>
/// The cliffs drawn on the map (docs/remake/map-editor.md §4.3, Cliff mode: shown in red): every marked edge
/// (<see cref="CliffMarks"/>) a red band along the edge between its two cells, following the ground. Only what Cliff mode drew:
/// the game's own cliff cells are not drawn here (the status bar names a cell's flags). Shown in every mode, since the drawn
/// cliffs stop the tools; drawn again when the marks or the heights change.
/// </summary>
[ModApi(Since = "0.3")]
public sealed class CliffOverlay : IEditorOverlay
{
    /// <summary>
    /// The overlay's id (<see cref="MapEditorParts.Overlays"/>).
    /// </summary>
    public const string Id = "core.mapeditor.overlay.cliffs";

    /// <summary>
    /// The cliffs' colour.
    /// </summary>
    public static Color Colour => new(0.95f, 0.12f, 0.1f);

    readonly EditorContext context;
    MeshInstance3D? drawn;
    bool dirty = true;

    public CliffOverlay(EditorContext context)
    {
        this.context = context;
        Node = new Node3D { Name = "Cliffs" };
        Node.Ready += Redraw;
        context.Cliffs.Changed += Dirty;
    }

    public Node3D Node { get; }

    // drawn after the frame's changes, so a stroke of many changes draws once a frame
    void Dirty()
    {
        if (dirty) return;
        dirty = true;
        if (Node.IsInsideTree()) Callable.From(Redraw).CallDeferred();
    }

    public void MapChanged(GridRect cells) => Dirty();

    void Redraw()
    {
        if (!dirty || !GodotObject.IsInstanceValid(Node)) return;
        dirty = false;
        drawn?.QueueFree();
        drawn = Draw(context, context.Cliffs.Marked(), Colour);
        if (drawn is not null) Node.AddChild(drawn);
    }

    /// <summary>
    /// A band along each edge (its stored form, <see cref="CliffMarks.Edge"/>), in a colour; null for none.
    /// </summary>
    public static MeshInstance3D? Draw(EditorContext c, IEnumerable<(MapPos Cell, int Dir)> edges, Color colour)
    {
        var mesh = new ImmediateMesh();
        bool any = false;
        foreach (var (cell, dir) in edges)
        {
            if (!any) mesh.SurfaceBegin(Mesh.PrimitiveType.Triangles, GroundMarks.Material(false));
            any = true;
            Band(c, mesh, cell, HexGrid.Step(cell, dir), colour);
        }
        if (!any) return null;
        mesh.SurfaceEnd();
        return new MeshInstance3D { Mesh = mesh, CastShadow = GeometryInstance3D.ShadowCastingSetting.Off };
    }

    /// <summary>
    /// The two ends of the edge between two neighbouring cells, on the ground plane (Y 0): the hexagons' shared corners.
    /// </summary>
    public static (Vector3 A, Vector3 B) EdgeEnds(EditorContext c, MapPos a, MapPos b)
    {
        var pa = c.Geometry.CellCenter(a);
        var pb = c.Geometry.CellCenter(b);
        var mid = (pa + pb) / 2;
        var along = new Vector3(pb.X - pa.X, 0, pb.Z - pa.Z);
        float d = along.Length();
        var perp = new Vector3(-along.Z, 0, along.X) / d;
        float half = d / (2 * MathF.Sqrt(3));
        return (new Vector3(mid.X, 0, mid.Z) + perp * half, new Vector3(mid.X, 0, mid.Z) - perp * half);
    }

    // a band of four pieces along the edge, a fifth of a cell wide, on the ground or the water
    static void Band(EditorContext c, ImmediateMesh mesh, MapPos a, MapPos b, Color colour)
    {
        var (p0, p1) = EdgeEnds(c, a, b);
        var g = c.Geometry;
        var along = p1 - p0;
        var side = new Vector3(-along.Z, 0, along.X).Normalized() * (along.Length() * 0.12f);
        Vector3 At(Vector3 p) => p with { Y = MathF.Max(g.HeightAt(p.X, p.Z), g.WaterY) + GroundMarks.Lift * 2 };
        const int pieces = 4;
        for (int i = 0; i < pieces; i++)
        {
            var s0 = p0 + along * (i / (float)pieces);
            var s1 = p0 + along * ((i + 1) / (float)pieces);
            var q = new[] { At(s0 + side), At(s0 - side), At(s1 - side), At(s1 + side) };
            foreach (int k in new[] { 0, 1, 2, 0, 2, 3 })
            {
                mesh.SurfaceSetColor(colour with { A = 0.9f });
                mesh.SurfaceAddVertex(q[k]);
            }
        }
    }

    // the marks are the session's and outlive the view
    public void Dispose()
    {
        context.Cliffs.Changed -= Dirty;
        drawn = null;
    }
}
