using Sadk.Engine;
using Sadk.Engine.Simulation;

namespace Core.MapEditor.Mirror;

/// <summary>
/// A mirror, a half turn or a shift of the map's lattice (docs/remake/map-editor.md §3.4, "The grid"), on the vertices' places in
/// <b>half columns</b>: a vertex <c>(x, y)</c> lies at <c>X = 2x + (y &amp; 1)</c>, <c>Y = y</c> (odd rows half a step to the
/// right, map-format.md §5.2), so the plane's places are whole numbers and every vertex has <c>X ≡ Y (mod 2)</c>. The map is
/// <c>(X, Y) → (Sx·X + Tx, Sy·Y + Ty)</c> with <c>Sx, Sy</c> ±1.
/// <para>
/// <b>When it is exact</b> [PROVEN by <c>MirrorTests</c> over every cell and vertex]: it lands every vertex on a vertex when
/// <c>Tx ≡ Ty (mod 2)</c> (<see cref="OnVertices"/>). A cell's sample vertex lies at <c>X = 8·cx + 4·(cy &amp; 1)</c>,
/// <c>Y = 4·cy</c>, so the cells' places are those with <c>Y ≡ 0 (mod 4)</c> and <c>X ≡ Y (mod 8)</c>; a sign change keeps
/// both (<c>−X ≡ X (mod 8)</c> when <c>X ≡ 0 (mod 4)</c>), so the map lands every cell on a cell when <c>Ty ≡ 0 (mod 4)</c>
/// and <c>Tx ≡ Ty (mod 8)</c> (<see cref="OnCells"/>).
/// </para>
/// </summary>
[ModApi(Since = "0.3")]
public readonly record struct LatticeMap(int Sx, int Tx, int Sy, int Ty)
{
    /// <summary>
    /// The map that moves nothing.
    /// </summary>
    public static LatticeMap Identity => new(1, 0, 1, 0);

    /// <summary>
    /// A vertex's place in half columns.
    /// </summary>
    public static (int X, int Y) Half(FinePos v) => (2 * v.X + (v.Y & 1), v.Y);

    /// <summary>
    /// The vertex at a place in half columns (the place must have <c>X ≡ Y (mod 2)</c>).
    /// </summary>
    public static FinePos Vertex(int x, int y) => new((x - (y & 1)) >> 1, y);

    /// <summary>
    /// A cell's sample vertex in half columns.
    /// </summary>
    public static (int X, int Y) Half(MapPos c) => (8 * c.X + 4 * (c.Y & 1), 4 * c.Y);

    /// <summary>
    /// Whether a place in half columns is a cell's sample vertex.
    /// </summary>
    public static bool IsCell(int x, int y) => (y & 3) == 0 && ((x - y) & 7) == 0;

    /// <summary>
    /// The cell whose sample vertex is at a place in half columns (<see cref="IsCell"/> must hold).
    /// </summary>
    public static MapPos Cell(int x, int y)
    {
        int cy = y >> 2;
        return new MapPos((x - 4 * (cy & 1)) >> 3, cy);
    }

    /// <summary>
    /// Whether every vertex lands on a vertex.
    /// </summary>
    public bool OnVertices => ((Tx - Ty) & 1) == 0;

    /// <summary>
    /// Whether every cell lands on a cell.
    /// </summary>
    public bool OnCells => (Ty & 3) == 0 && ((Tx - Ty) & 7) == 0;

    /// <summary>
    /// A place moved.
    /// </summary>
    public (int X, int Y) Apply(int x, int y) => (Sx * x + Tx, Sy * y + Ty);

    /// <summary>
    /// A point between the vertices moved (an environment zone's centre): <paramref name="vx"/> in columns with the odd rows' half
    /// step (half columns / 2), <paramref name="vy"/> in rows.
    /// </summary>
    public (double X, double Y) ApplyPoint(double vx, double vy) => ((Sx * 2 * vx + Tx) / 2, Sy * vy + Ty);

    /// <summary>
    /// A place moved back (the inverse map).
    /// </summary>
    public (int X, int Y) Invert(int x, int y) => (Sx * (x - Tx), Sy * (y - Ty));

    /// <summary>
    /// A vertex moved (<see cref="OnVertices"/> must hold).
    /// </summary>
    public FinePos Apply(FinePos v)
    {
        var (x, y) = Half(v);
        var (tx, ty) = Apply(x, y);
        return Vertex(tx, ty);
    }

    /// <summary>
    /// A vertex moved back.
    /// </summary>
    public FinePos Invert(FinePos v)
    {
        var (x, y) = Half(v);
        var (sx, sy) = Invert(x, y);
        return Vertex(sx, sy);
    }

    /// <summary>
    /// A cell moved (<see cref="OnCells"/> must hold).
    /// </summary>
    public MapPos Apply(MapPos c)
    {
        var (x, y) = Half(c);
        var (tx, ty) = Apply(x, y);
        return Cell(tx, ty);
    }

    /// <summary>
    /// A cell moved back.
    /// </summary>
    public MapPos Invert(MapPos c)
    {
        var (x, y) = Half(c);
        var (sx, sy) = Invert(x, y);
        return Cell(sx, sy);
    }

    /// <summary>
    /// This map followed by <paramref name="next"/>.
    /// </summary>
    public LatticeMap Then(LatticeMap next) => new(next.Sx * Sx, next.Sx * Tx + next.Tx, next.Sy * Sy, next.Sy * Ty + next.Ty);
}
