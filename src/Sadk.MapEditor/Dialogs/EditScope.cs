using Sadk.Engine;
using Sadk.Engine.Simulation;

namespace Core.MapEditor.Dialogs;

/// <summary>
/// Where an Edit dialog works (docs/remake/map-editor.md §3, Edit: "Where: the whole map or the selection"): the whole map, or the
/// cells selected when the scope was taken (a copy, so an operation that changes the selection while it runs, the logical editor's
/// Select, never changes the places it goes through). A vertex of the detailed grid belongs to the scope when its nearest cell does
/// (<see cref="HexGrid.NearestCell"/>, the cell the cursor's point names: map-editor.md §2, Coordinates).
/// </summary>
[ModApi(Since = "0.3")]
public sealed class EditScope
{
    readonly bool[]? cells;

    EditScope(int width, int height, bool[]? cells, int count, GridRect bounds)
    {
        Width = width;
        Height = height;
        this.cells = cells;
        CellCount = count;
        Bounds = bounds;
    }

    /// <summary>
    /// The whole map of <paramref name="width"/> × <paramref name="height"/> cells.
    /// </summary>
    public static EditScope WholeMap(int width, int height) =>
        new(width, height, null, width * height, GridRect.All(width, height));

    /// <summary>
    /// The cells of a selection as they are now; the whole map when it is empty.
    /// </summary>
    public static EditScope Of(CellSelection selection)
    {
        if (selection.IsEmpty) return WholeMap(selection.Width, selection.Height);
        var copy = new bool[selection.Width * selection.Height];
        foreach (var c in selection.Cells()) copy[c.Y * selection.Width + c.X] = true;
        return new EditScope(selection.Width, selection.Height, copy, selection.Count, selection.Bounds);
    }

    /// <summary>
    /// The map's width in cells.
    /// </summary>
    public int Width { get; }

    /// <summary>
    /// The map's height in cells.
    /// </summary>
    public int Height { get; }

    /// <summary>
    /// Whether the scope is a selection (false: the whole map).
    /// </summary>
    public bool IsSelection => cells is not null;

    /// <summary>
    /// How many cells the scope holds.
    /// </summary>
    public int CellCount { get; }

    /// <summary>
    /// The rectangle around the scope's cells.
    /// </summary>
    public GridRect Bounds { get; }

    /// <summary>
    /// The rectangle of the detailed grid around the vertices of the scope (clamped to the vertex grid, <c>4W + 1</c> ×
    /// <c>4H + 1</c>).
    /// </summary>
    public GridRect VertexBounds => cells is null
        ? new GridRect(0, 0, 4 * Width, 4 * Height)
        : new GridRect(4 * Bounds.X0 - 2, 4 * Bounds.Y0 - 2, 4 * Bounds.X1 + 4, 4 * Bounds.Y1 + 2).Clamp(4 * Width + 1, 4 * Height + 1);

    /// <summary>
    /// Whether a cell lies in the scope.
    /// </summary>
    public bool Contains(MapPos c) =>
        c.X >= 0 && c.Y >= 0 && c.X < Width && c.Y < Height && (cells is null || cells[c.Y * Width + c.X]);

    /// <summary>
    /// Whether a vertex lies in the scope: it is in the vertex grid and its nearest cell is in the scope.
    /// </summary>
    public bool Contains(FinePos v)
    {
        if (v.X < 0 || v.Y < 0 || v.X > 4 * Width || v.Y > 4 * Height) return false;
        return cells is null || Contains(HexGrid.NearestCell(v, Width, Height));
    }

    /// <summary>
    /// The scope's cells, row by row.
    /// </summary>
    public IEnumerable<MapPos> Cells()
    {
        var b = Bounds;
        if (b.IsEmpty) yield break;
        for (int y = b.Y0; y <= b.Y1; y++)
            for (int x = b.X0; x <= b.X1; x++)
                if (cells is null || cells[y * Width + x]) yield return new MapPos(x, y);
    }

    /// <summary>
    /// The scope's vertices of the detailed grid, row by row.
    /// </summary>
    public IEnumerable<FinePos> Vertices()
    {
        var b = VertexBounds;
        if (b.IsEmpty) yield break;
        for (int y = b.Y0; y <= b.Y1; y++)
            for (int x = b.X0; x <= b.X1; x++)
            {
                var v = new FinePos(x, y);
                if (Contains(v)) yield return v;
            }
    }
}
