using Sadk.Engine;
using Sadk.Engine.Simulation;

namespace Core.MapEditor.Resize;

/// <summary>
/// What Resize map keeps of the old map's ground resources when it stretches the map (docs/remake/map-editor.md §3.5).
/// </summary>
[ModApi(Since = "0.3")]
public enum ResourceRule
{
    /// <summary>
    /// Every new cell takes the amount of the old cell under it: a field grows or shrinks with the map, and so does its total.
    /// </summary>
    PerCell,

    /// <summary>
    /// Each field (the connected cells of one good) keeps its total, spread over the cells it covers now.
    /// </summary>
    Total,
}

/// <summary>
/// What Resize map keeps of the deposits, doodads, animals and caves when it stretches the map (map-editor.md §3.5).
/// </summary>
[ModApi(Since = "0.3")]
public enum ObjectRule
{
    /// <summary>
    /// Every object at its scaled place: their number stays, they stand farther apart or closer together.
    /// </summary>
    Number,

    /// <summary>
    /// Their density stays: scattered anew around their scaled places to fill a bigger map, thinned for a smaller one.
    /// </summary>
    Density,
}

/// <summary>
/// One of the nine places of the old map on the new one (DnG's buttons, map-editor.md §3.5), named as the dialog's canvas and the
/// minimap show the map: the top is the map's far side (the largest row).
/// </summary>
[ModApi(Since = "0.3")]
public enum ResizePlace
{
    BottomLeft, Bottom, BottomRight, Left, Centre, Right, TopLeft, Top, TopRight,
}

/// <summary>
/// A resize of the map (docs/remake/map-editor.md §3.5): the old map's size, the new size and how the old map lies on the new one,
/// and the lattice arithmetic between the two. Godot-free.
/// <para>
/// <b>The lattice.</b> A cell's sample vertex is <c>(4x + 2(y &amp; 1), 4y)</c> and every odd row of vertices lies half a step to
/// the right (map-format.md §5.2): the vertices form a triangular lattice. Positions in between are written in lattice units,
/// <c>(gx, gy) = (vx + ½(vy &amp; 1), vy)</c>, where a row lies √3/2 of a column step from the next.
/// </para>
/// <para>
/// <b>Placed freely</b> (<see cref="Stretch"/> off): the old map's cell (0, 0) lands on the new map's cell
/// (<see cref="OffsetX"/>, <see cref="OffsetY"/>). Every vertex moves by <see cref="VertexOffset"/>
/// <c>(4·dx + 2·(dy &amp; 1), 4·dy)</c>: a whole lattice translation, so every height and every cell is carried exactly, also by
/// an odd number of rows. An odd move flips the rows' offset, so the map moves half a cell further to the right than
/// <c>dx</c> says: an old cell (x, y) lands on (x + dx, y + dy) when y is even and on (x + dx + 1, y + dy) when y is odd
/// [known: the lattice arithmetic, <c>ResizeTests</c>]. map-editor.md §3.5 had it that an odd move needs the cells resampled;
/// it needs none, only the half-cell shift, which the dialog shows and offers as an option.
/// </para>
/// <para>
/// <b>Stretch to fit</b>: the new map's lattice position <c>(gx, gy)</c> samples the old map at
/// <c>(gx · W₀ / W, gy · H₀ / H)</c>, each axis with its own factor.
/// </para>
/// </summary>
[ModApi(Since = "0.3")]
public sealed record ResizePlan(int OldWidth, int OldHeight, int Width, int Height)
{
    /// <summary>
    /// A row of the lattice lies √3/2 of a column step from the next (the cells are an equilateral triangular lattice, HexGrid).
    /// </summary>
    public static readonly double RowStep = Math.Sqrt(3) / 2;

    /// <summary>
    /// The whole map scaled to the new size (else placed freely).
    /// </summary>
    public bool Stretch { get; init; }

    /// <summary>
    /// Placed freely: the new map's cell the old map's cell (0, 0) lands on (may be negative or beyond the new map).
    /// </summary>
    public int OffsetX { get; init; }

    /// <inheritdoc cref="OffsetX"/>
    public int OffsetY { get; init; }

    /// <summary>
    /// Stretch: the heights scaled about the water level by the geometric mean of the two factors, so slopes keep their steepness.
    /// </summary>
    public bool ScaleHeights { get; init; }

    /// <summary>
    /// Stretch: what the ground resources keep.
    /// </summary>
    public ResourceRule Resources { get; init; } = ResourceRule.PerCell;

    /// <summary>
    /// Stretch: what the deposits, doodads, animals and caves keep.
    /// </summary>
    public ObjectRule Objects { get; init; } = ObjectRule.Number;

    /// <summary>
    /// The seed of the editor's random numbers for <see cref="ObjectRule.Density"/> (the same seed gives the same map).
    /// </summary>
    public int Seed { get; init; }

    /// <summary>
    /// Placed freely: the pattern (its id) of the added land; −1 the first of <see cref="NewMaps.Grounds"/>.
    /// </summary>
    public int FillPattern { get; init; } = -1;

    /// <summary>
    /// Placed freely: the height of the added land.
    /// </summary>
    public int FillHeight { get; init; }

    /// <summary>
    /// Placed freely: over how many cells the added land's height blends from the old map's edge to <see cref="FillHeight"/>
    /// (0: a step at the edge).
    /// </summary>
    public int Blend { get; init; } = 4;

    /// <summary>
    /// The new vertex grid's size.
    /// </summary>
    public int VertexWidth => 4 * Width + 1;

    /// <inheritdoc cref="VertexWidth"/>
    public int VertexHeight => 4 * Height + 1;

    /// <summary>
    /// Stretch: the old map's columns per new column and rows per new row.
    /// </summary>
    public (double X, double Y) Factor => ((double)OldWidth / Width, (double)OldHeight / Height);

    /// <summary>
    /// The new map's area over the old one's: how many new cells an old one becomes.
    /// </summary>
    public double AreaRatio => (double)Width * Height / ((double)OldWidth * OldHeight);

    /// <summary>
    /// Placed freely: the move of every vertex, <c>(4·dx + 2·(dy &amp; 1), 4·dy)</c>.
    /// </summary>
    public FinePos VertexOffset => new(4 * OffsetX + 2 * (OffsetY & 1), 4 * OffsetY);

    /// <summary>
    /// Whether the plan changes nothing (the same size, placed at (0, 0)).
    /// </summary>
    public bool IsIdentity => Width == OldWidth && Height == OldHeight && (Stretch || (OffsetX == 0 && OffsetY == 0));

    // ── Lattice positions ────────────────────────────────────────────────────────────────────────────────────────────

    /// <summary>
    /// A vertex's lattice position <c>(vx + ½(vy &amp; 1), vy)</c>.
    /// </summary>
    public static (double X, double Y) Lattice(FinePos v) => (v.X + 0.5 * (v.Y & 1), v.Y);

    /// <summary>
    /// The vertex nearest to a lattice position, clamped to a vertex grid of <paramref name="vw"/> × <paramref name="vh"/>.
    /// </summary>
    public static FinePos NearestVertex(double gx, double gy, int vw, int vh)
    {
        int vy = Math.Clamp((int)Math.Round(gy, MidpointRounding.AwayFromZero), 0, vh - 1);
        int vx = Math.Clamp((int)Math.Round(gx - 0.5 * (vy & 1), MidpointRounding.AwayFromZero), 0, vw - 1);
        return new FinePos(vx, vy);
    }

    /// <summary>
    /// The cell whose centre (sample vertex) lies nearest to a lattice position, in a map of <paramref name="w"/> ×
    /// <paramref name="h"/> cells (the cell rows √3/2 · 4 apart); the first of the nearest in row and column order on a tie.
    /// </summary>
    public static MapPos NearestCell(double gx, double gy, int w, int h)
    {
        int cy0 = (int)Math.Round(gy / 4, MidpointRounding.AwayFromZero);
        MapPos best = new(Math.Clamp((int)Math.Round(gx / 4), 0, w - 1), Math.Clamp(cy0, 0, h - 1));
        double bestD = double.MaxValue;
        for (int cy = cy0 - 1; cy <= cy0 + 1; cy++)
        {
            if (cy < 0 || cy >= h) continue;
            int cx0 = (int)Math.Floor((gx - 2 * (cy & 1)) / 4);
            for (int cx = cx0; cx <= cx0 + 1; cx++)
            {
                int x = Math.Clamp(cx, 0, w - 1);
                double dx = gx - (4 * x + 2 * (cy & 1)), dy = (gy - 4 * cy) * RowStep;
                double d = dx * dx + dy * dy;
                if (d < bestD - 1e-9)
                {
                    bestD = d;
                    best = new MapPos(x, cy);
                }
            }
        }
        return best;
    }

    // ── Placed freely ────────────────────────────────────────────────────────────────────────────────────────────────

    /// <summary>
    /// Placed freely: where an old vertex lands (it may lie outside the new grid).
    /// </summary>
    public FinePos VertexToNew(FinePos v)
    {
        var o = VertexOffset;
        return new FinePos(v.X + o.X, v.Y + o.Y);
    }

    /// <summary>
    /// Placed freely: the old vertex a new vertex comes from (it may lie outside the old grid).
    /// </summary>
    public FinePos VertexToOld(FinePos v)
    {
        var o = VertexOffset;
        return new FinePos(v.X - o.X, v.Y - o.Y);
    }

    /// <summary>
    /// Where an old cell lands on the new map: placed freely exactly (outside the new map when it is cut), stretched the new cell
    /// nearest to its scaled centre.
    /// </summary>
    public MapPos CellToNew(MapPos c)
    {
        if (Stretch)
        {
            var (gx, gy) = Lattice(c.SampleVertex);
            var (fx, fy) = Factor;
            return NearestCell(gx / fx, gy / fy, Width, Height);
        }
        int y = c.Y + OffsetY;
        return new MapPos(c.X + OffsetX + ((c.Y & 1) & (OffsetY & 1)), y);
    }

    /// <summary>
    /// The old cell a new cell comes from: placed freely exactly (null for a cell of the added land), stretched the old cell
    /// nearest to its scaled centre.
    /// </summary>
    public MapPos? CellToOld(MapPos c)
    {
        if (Stretch)
        {
            var (gx, gy) = Lattice(c.SampleVertex);
            var (fx, fy) = Factor;
            return NearestCell(gx * fx, gy * fy, OldWidth, OldHeight);
        }
        var v = VertexToOld(c.SampleVertex);
        if (v.X < 0 || v.Y < 0) return null;
        var old = HexGrid.CellOfVertex(v);
        return old.X >= 0 && old.Y >= 0 && old.X < OldWidth && old.Y < OldHeight && old.SampleVertex == v ? old : null;
    }

    /// <summary>
    /// An old lattice position on the new map (the camera follows the map with it).
    /// </summary>
    public (double X, double Y) ToNew(double gx, double gy)
    {
        if (!Stretch) return (gx + VertexOffset.X, gy + VertexOffset.Y);
        var (fx, fy) = Factor;
        return (gx / fx, gy / fy);
    }

    /// <summary>
    /// A new lattice position on the old map (the inverse of <see cref="ToNew"/>).
    /// </summary>
    public (double X, double Y) ToOld(double gx, double gy)
    {
        if (!Stretch) return (gx - VertexOffset.X, gy - VertexOffset.Y);
        var (fx, fy) = Factor;
        return (gx * fx, gy * fy);
    }

    /// <summary>
    /// Whether a new cell lies in the new map.
    /// </summary>
    public bool InNew(MapPos c) => c.X >= 0 && c.Y >= 0 && c.X < Width && c.Y < Height;

    // ── The centre point and the nine places ─────────────────────────────────────────────────────────────────────────

    /// <summary>
    /// The old map's centre cell <c>(W₀ / 2, H₀ / 2)</c>.
    /// </summary>
    public MapPos OldCentre => new(OldWidth / 2, OldHeight / 2);

    /// <summary>
    /// The centre point (map-editor.md §3.5): the cell of the new map the old map's centre lands on.
    /// </summary>
    public MapPos Centre => CellToNew(OldCentre);

    /// <summary>
    /// Placed freely with the old map's centre on <paramref name="cell"/> (the inverse of <see cref="Centre"/>): an odd row move
    /// carries the half-cell shift (<see cref="VertexOffset"/>).
    /// </summary>
    public ResizePlan WithCentre(MapPos cell)
    {
        var c = OldCentre;
        int dy = cell.Y - c.Y;
        int dx = cell.X - c.X - ((c.Y & 1) & (dy & 1));
        return this with { Stretch = false, OffsetX = dx, OffsetY = dy };
    }

    /// <summary>
    /// Placed freely at one of the nine places: flush with an edge, or centred (the centred move rounded down); with
    /// <paramref name="oddRows"/> false the row move is rounded down to an even number.
    /// </summary>
    public ResizePlan At(ResizePlace place, bool oddRows)
    {
        int col = (int)place % 3, row = (int)place / 3;
        int dx = col switch { 0 => 0, 1 => FloorHalf(Width - OldWidth), _ => Width - OldWidth };
        int dy = row switch { 0 => 0, 1 => FloorHalf(Height - OldHeight), _ => Height - OldHeight };
        if (!oddRows) dy = EvenRows(dy);
        return this with { Stretch = false, OffsetX = dx, OffsetY = dy };
    }

    /// <summary>
    /// A row move rounded down to an even number (a move by an odd number shifts the map by half a cell).
    /// </summary>
    public static int EvenRows(int dy) => dy - (dy & 1);

    static int FloorHalf(int n) => (int)Math.Floor(n / 2.0);
}
