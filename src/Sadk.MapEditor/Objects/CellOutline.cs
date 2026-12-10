using Godot;
using Sadk.Engine;
using Sadk.Engine.Simulation;

namespace Core.MapEditor.Objects;

/// <summary>
/// The outline of a set of cells on the ground (docs/remake/map-editor.md §4.3, Select: "the selection is drawn as an outline on
/// the ground"): the edges between a cell of the set and a neighbour outside it, following the ground and the water.
/// </summary>
[ModApi(Since = "0.3")]
public static class CellOutline
{
    /// <summary>
    /// The outline of the cells in <paramref name="bounds"/> that <paramref name="inside"/> accepts, as lines in a colour; null
    /// when there are none.
    /// </summary>
    public static MeshInstance3D? Make(EditorContext c, GridRect bounds, Func<MapPos, bool> inside, Color colour)
    {
        if (bounds.IsEmpty) return null;
        var g = c.Geometry;
        var map = c.Map;
        // the side of a cell's hexagon: its circumradius (the centres of neighbours lie 4 steps apart)
        float side = 4 * g.StepX / MathF.Sqrt(3);
        Vector3 P(float x, float z) => new(x, MathF.Max(g.HeightAt(x, z), g.WaterY) + GroundMarks.Lift, z);
        var mesh = new ImmediateMesh();
        bool any = false;
        for (int y = bounds.Y0; y <= bounds.Y1; y++)
            for (int x = bounds.X0; x <= bounds.X1; x++)
            {
                var cell = new MapPos(x, y);
                if (!map.InMap(cell) || !inside(cell)) continue;
                var a = g.CellCenter(cell);
                foreach (var n in HexGrid.Neighbours(cell))
                {
                    if (map.InMap(n) && inside(n)) continue;
                    var b = g.CellCenter(n);
                    var mid = (a + b) * 0.5f;
                    var d = new Vector2(b.X - a.X, b.Z - a.Z).Normalized();
                    var across = new Vector2(-d.Y, d.X) * (side * 0.5f);
                    if (!any)
                    {
                        mesh.SurfaceBegin(Mesh.PrimitiveType.Lines, GroundMarks.Material(false));
                        any = true;
                    }
                    var p0 = P(mid.X - across.X, mid.Z - across.Y);
                    var pm = P(mid.X, mid.Z);
                    var p1 = P(mid.X + across.X, mid.Z + across.Y);
                    foreach (var p in new[] { p0, pm, pm, p1 })
                    {
                        mesh.SurfaceSetColor(colour);
                        mesh.SurfaceAddVertex(p);
                    }
                }
            }
        if (!any) return null;
        mesh.SurfaceEnd();
        return new MeshInstance3D { Mesh = mesh, CastShadow = GeometryInstance3D.ShadowCastingSetting.Off };
    }
}

/// <summary>
/// The selection's outline (map-editor.md §4.3, Select), drawn in every mode while the selection is not empty; rebuilt when the
/// selection or the ground changes. Set up for every open editor.
/// </summary>
internal sealed class SelectionOutline : IDisposable
{
    static readonly Color Colour = new(1f, 1f, 1f, 0.95f);
    readonly EditorContext c;
    readonly Node3D node = new() { Name = "Selection" };

    public SelectionOutline(EditorContext c)
    {
        this.c = c;
        c.Marks.AddChild(node);
        c.Session.Selection.Changed += Build;
        c.MapEdited += Rebuild;
        Build();
    }

    void Rebuild(GridRect cells)
    {
        var b = c.Session.Selection.Bounds.Inflate(1);
        if (!c.Session.Selection.IsEmpty && cells.X0 <= b.X1 && b.X0 <= cells.X1 && cells.Y0 <= b.Y1 && b.Y0 <= cells.Y1) Build();
    }

    void Build()
    {
        foreach (var child in node.GetChildren()) child.QueueFree();
        var s = c.Session.Selection;
        if (s.IsEmpty) return;
        if (CellOutline.Make(c, s.Bounds, s.Contains, Colour) is { } outline) node.AddChild(outline);
    }

    public void Dispose()
    {
        c.Session.Selection.Changed -= Build;
        c.MapEdited -= Rebuild;
        node.QueueFree();
    }
}
