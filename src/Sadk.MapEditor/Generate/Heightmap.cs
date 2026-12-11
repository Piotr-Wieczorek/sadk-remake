using Core.Game.Editing;
using Core.Game.Map;
using Core.MapEditor.Dialogs;
using Sadk.Engine;
using Sadk.Engine.Simulation;

namespace Core.MapEditor.Generate;

/// <summary>
/// Generate, Apply heightmap (docs/remake/map-editor.md §3.2), Godot-free: a gray picture laid over the detailed grid sets its
/// heights. The remake's own tool (the original's nearest is the Infomap generator, <see cref="InfomapGenerator"/>, with a fixed
/// scale); its rules are the draft's:
/// <list type="bullet">
/// <item>a pixel per vertex when the picture is the vertex grid's size, <c>(4·width + 1) × (4·height + 1)</c>
/// (map-editor-devtools.md §3.11: the pixel (x, y) is the vertex (x, y)); otherwise resampled bilinearly with the picture's corner
/// pixels on the map's corner vertices;</item>
/// <item>a pixel's gray value <c>g</c> (0 … 1; a colour pixel by its luminance, <see cref="RasterImage.Gray"/>; 16-bit pictures
/// keep their 16 bits) gives <c>black + g · (white − black)</c>, rounded to the nearest whole height (halves away from zero);</item>
/// <item>only the vertices of the dialog's Where (<see cref="EditScope.Vertices"/>) change, all in one edit (one undo step), each
/// through <see cref="MapEditing.SetHeight"/>, so the water and shore bits, the cliffs and the construction flags follow as for
/// every height change (map-editor-devtools.md §3.3).</item>
/// </list>
/// </summary>
[ModApi(Since = "0.3")]
public static class Heightmap
{
    /// <summary>
    /// The gray value the picture gives vertex (<paramref name="vx"/>, <paramref name="vy"/>) of a vertex grid of
    /// <paramref name="vertexWidth"/> × <paramref name="vertexHeight"/>.
    /// </summary>
    public static double GrayAt(RasterImage image, int vx, int vy, int vertexWidth, int vertexHeight)
    {
        if (image.Width == vertexWidth && image.Height == vertexHeight) return image.Gray(vx, vy);
        double x = vertexWidth > 1 ? vx * (image.Width - 1.0) / (vertexWidth - 1) : 0;
        double y = vertexHeight > 1 ? vy * (image.Height - 1.0) / (vertexHeight - 1) : 0;
        return image.GrayAt(x, y);
    }

    /// <summary>
    /// The height a gray value gives between the heights of black and white.
    /// </summary>
    public static int HeightOf(double gray, int black, int white) =>
        (int)Math.Round(black + gray * ((double)white - black), MidpointRounding.AwayFromZero);

    /// <summary>
    /// The height the picture gives vertex (<paramref name="vx"/>, <paramref name="vy"/>).
    /// </summary>
    public static int HeightAt(RasterImage image, int vx, int vy, int vertexWidth, int vertexHeight, int black, int white) =>
        HeightOf(GrayAt(image, vx, vy, vertexWidth, vertexHeight), black, white);

    /// <summary>
    /// Sets the heights of the vertices of <paramref name="where"/> from the picture, inside the open edit; returns how many
    /// vertices got another height.
    /// </summary>
    public static int Apply(MapEditing edit, EditScope where, RasterImage image, int black, int white)
    {
        int vw = edit.Map.VertexWidth, vh = edit.Map.VertexHeight, changed = 0;
        // heights only: their water and shore bits once at the end (MapEditing.DeferWater)
        using var water = edit.DeferWater();
        foreach (var v in where.Vertices())
        {
            int h = HeightAt(image, v.X, v.Y, vw, vh, black, white);
            if (edit.Map.HeightAt(v) == h) continue;
            edit.SetHeight(v, h);
            changed++;
        }
        return changed;
    }

    /// <summary>
    /// The vertices Apply would change and whether each goes up (true) or down, without changing anything (Collect).
    /// </summary>
    public static List<(FinePos Vertex, bool Up)> Changes(MapSystem map, EditScope where, RasterImage image, int black, int white)
    {
        var found = new List<(FinePos, bool)>();
        int vw = map.VertexWidth, vh = map.VertexHeight;
        foreach (var v in where.Vertices())
        {
            int h = HeightAt(image, v.X, v.Y, vw, vh, black, white), now = map.HeightAt(v);
            if (h != now) found.Add((v, h > now));
        }
        return found;
    }
}
