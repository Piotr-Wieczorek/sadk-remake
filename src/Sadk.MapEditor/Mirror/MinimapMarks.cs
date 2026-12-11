using Godot;
using Sadk.Engine;

namespace Core.MapEditor;

/// <summary>
/// Shapes a mode draws on the editor's minimap (docs/remake/map-editor.md §3.4: Mirror shows its parts on the minimap as on the
/// map), each a polygon in the map view's ground plane (Godot's x and z) with a fill colour; the minimap draws them over its picture
/// under the view's frame.
/// </summary>
[ModApi(Since = "0.3")]
public sealed class MinimapMarks
{
    readonly List<(Vector2[] Points, Color Colour)> shapes = new();

    /// <summary>The shapes drawn now.</summary>
    public IReadOnlyList<(Vector2[] Points, Color Colour)> Shapes => shapes;

    /// <summary>Counts the changes, so the minimap draws again after one.</summary>
    public int Version { get; private set; }

    /// <summary>The shapes replaced (none: the minimap shows none).</summary>
    public void Set(IEnumerable<(Vector2[] Points, Color Colour)> marks)
    {
        shapes.Clear();
        shapes.AddRange(marks);
        Version++;
    }
}

public sealed partial class EditorContext
{
    MinimapMarks? minimapMarks;

    /// <summary>
    /// The shapes the minimap draws for the current mode (<see cref="Core.MapEditor.MinimapMarks"/>); a mode that sets them clears
    /// them when it goes.
    /// </summary>
    public MinimapMarks MinimapMarks => minimapMarks ??= new MinimapMarks();
}

internal sealed partial class EditorMinimap
{
    int marksDrawn = -1;

    // the marks' polygons over the picture, a point of the ground plane placed as the view's frame places its corners
    void DrawMarks()
    {
        var marks = c.MinimapMarks;
        marksDrawn = marks.Version;
        if (marks.Shapes.Count == 0 || Size.X <= 0) return;
        var (a, b) = Box();
        float x0 = Math.Min(a.X, b.X), x1 = Math.Max(a.X, b.X), z0 = Math.Min(a.Z, b.Z), z1 = Math.Max(a.Z, b.Z);
        foreach (var (points, colour) in marks.Shapes)
        {
            var at = points.Select(p => new Vector2((p.X - x0) / Math.Max(x1 - x0, 0.001f) * Size.X,
                (p.Y - z0) / Math.Max(z1 - z0, 0.001f) * Size.Y)).ToArray();
            if (at.Length < 3) continue;
            frameLayer.DrawColoredPolygon(at, colour);
            frameLayer.DrawPolyline([.. at, at[0]], colour with { A = 1 }, 1);
        }
    }

    // the marks changed since they were drawn
    bool MarksChanged => marksDrawn != c.MinimapMarks.Version;
}
