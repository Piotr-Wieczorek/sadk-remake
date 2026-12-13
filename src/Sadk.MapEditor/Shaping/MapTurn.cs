using Core.Game.Editing;
using Core.Game.Map;
using Sadk.Engine;
using Sadk.Engine.Simulation;

namespace Core.MapEditor.Shaping;

/// <summary>
/// Rotate's turn (docs/remake/map-editor.md §4.3, Rotate): a triangle of the map with its tip on a cell's centre, copied, turned,
/// onto the triangles around that centre, for maps of six or three players. The remake's own tool: the original editor has no
/// turn (map-editor-devtools.md §2.3 lists its tool modes; its copy only flips).
/// <para>
/// <b>Exact on the lattice.</b> The vertices form an equilateral triangular lattice (a row's step is the columns' times √3/2, odd
/// rows half a step to the right), and so do the cells' centres; a turn by a multiple of 60° about a cell's centre lands every
/// vertex on a vertex and every cell's centre on a cell's centre (<see cref="Rotated"/>, in whole numbers). The triangles are
/// half open (one side in, the other out, the tip in none), so the six turns of the source cover every vertex around the
/// centre exactly once.
/// </para>
/// <para>
/// <b>Six or three.</b> With six sectors the source is one triangle (60°) and its copies lie at 60°, 120°, 180°, 240° and 300°;
/// with three it is two triangles (a third of the hexagon) and its copies lie at 120° and 240°. Each copy is switched on or off
/// (<see cref="Targets"/>).
/// </para>
/// </summary>
[ModApi(Since = "0.3")]
public sealed class MapTurn
{
    // the triangles' sides moved off the lattice's directions by a hair, so no vertex lies exactly on one (a vertex lies at most
    // a few hundred steps from the centre: the hair moves a side by far more than a double's error and by far less than a step)
    const double Hair = 1e-6;
    static readonly double Tan30 = Math.Tan(Math.PI / 6);

    /// <summary>
    /// The plane's rows: a row's height in column steps (√3/2).
    /// </summary>
    public static readonly double RowStep = Math.Sqrt(3) / 2;

    /// <summary>
    /// The centre: a cell's sample vertex.
    /// </summary>
    public FinePos Centre { get; set; }

    /// <summary>
    /// The direction from the centre through the middle of the source (radians in the plane: x along the columns, y along the
    /// rows, counted towards the rows).
    /// </summary>
    public double Angle { get; set; }

    /// <summary>
    /// The triangles' height (from the tip to the far side), in column steps of the detailed grid.
    /// </summary>
    public double Size { get; set; }

    /// <summary>
    /// 6 (a map of six players: the source one triangle) or 3 (three players: the source two triangles).
    /// </summary>
    public int Sectors
    {
        get => sectors;
        set
        {
            if (value != 6 && value != 3) throw new ArgumentOutOfRangeException(nameof(value), "6 or 3");
            sectors = value;
        }
    }
    int sectors = 6;

    /// <summary>
    /// Whether the copy turned by k sectors (index k, 1 .. <see cref="Sectors"/> − 1) is made; index 0 (the source) unused. All on
    /// at first.
    /// </summary>
    public bool[] Targets { get; } = [true, true, true, true, true, true];

    /// <summary>
    /// Sixths of a turn per sector: 1 with six sectors, 2 with three.
    /// </summary>
    public int Step => 6 / Sectors;

    /// <summary>
    /// An offset (a vertex's from a cell's sample vertex, so on an even row) turned by <paramref name="sixths"/> times 60° on the
    /// lattice, towards the rows: through axial coordinates, where a sixth of a turn is <c>(x, y, z) → (−z, −x, −y)</c>. Exact.
    /// </summary>
    public static (int X, int Y) Rotated(int x, int y, int sixths)
    {
        int q = x - (y - (y & 1)) / 2, r = y;
        int cx = q, cz = r, cy = -q - r;
        for (int i = ((sixths % 6) + 6) % 6; i > 0; i--) (cx, cy, cz) = (-cz, -cx, -cy);
        return (cx + (cz - (cz & 1)) / 2, cz);
    }

    /// <summary>
    /// An offset's place in the plane, in column steps (odd rows half a step to the right).
    /// </summary>
    public static (double X, double Y) Plane(int x, int y) => (x + 0.5 * (y & 1), y * RowStep);

    /// <summary>
    /// Whether an offset from the centre lies in the source: one triangle (six sectors) or two (three), each with its tip on the
    /// centre, half open.
    /// </summary>
    public bool InSource(int x, int y)
    {
        var (px, py) = Plane(x, y);
        int m = Step;
        for (int j = 0; j < m; j++)
            if (InTriangle(px, py, Angle + (j - (m - 1) / 2.0) * Math.PI / 3)) return true;
        return false;
    }

    bool InTriangle(double px, double py, double bisector)
    {
        double a = bisector + Hair;
        double ux = Math.Cos(a), uy = Math.Sin(a);
        double along = px * ux + py * uy, across = -px * uy + py * ux;
        return along > 0 && along <= Size && -along * Tan30 <= across && across < along * Tan30;
    }

    /// <summary>
    /// Which sector an offset from the centre lies in: 0 the source, k the copy turned by k sectors, −1 none (the centre, or
    /// beyond the triangles' far sides).
    /// </summary>
    public int SectorOf(int x, int y)
    {
        for (int k = 0; k < Sectors; k++)
        {
            var (bx, by) = Rotated(x, y, -k * Step);
            if (InSource(bx, by)) return k;
        }
        return -1;
    }

    /// <summary>
    /// The source's vertices in the vertex grid.
    /// </summary>
    public List<FinePos> SourceVertices(MapSystem map)
    {
        var found = new List<FinePos>();
        int reach = (int)Math.Ceiling(Size / Math.Cos(Math.PI / 6)) + 2;
        int rows = (int)Math.Ceiling(reach / RowStep) + 1;
        for (int dy = -rows; dy <= rows; dy++)
            for (int dx = -reach - 1; dx <= reach + 1; dx++)
            {
                var v = new FinePos(Centre.X + dx, Centre.Y + dy);
                if (map.InVertexGrid(v) && InSource(dx, dy)) found.Add(v);
            }
        return found;
    }

    /// <summary>
    /// The source copied (<see cref="MapCopy.Capture(World, FinePos, IEnumerable{FinePos}, int, bool, CliffMarks)"/>, each cell by its centre):
    /// what the turn puts down, and what the tool panel lists while the triangle is held; with <paramref name="cliffs"/> the drawn
    /// cliffs between its cells.
    /// </summary>
    public MapCopy Capture(World world, CliffMarks? cliffs = null) =>
        MapCopy.Capture(world, Centre, SourceVertices(world.System<MapSystem>()), (int)Math.Ceiling(Size), cellsBySample: true, cliffs);

    /// <summary>
    /// The turn made in the open edit: the source copied (<see cref="Capture"/>) and put down turned at every target switched on (<see cref="MapCopy.PasteTurned"/>);
    /// what would land outside the map is cut off; with <paramref name="cliffs"/> the source's drawn cliffs go along
    /// (<see cref="PasteOptions.Cliffs"/>). Returns how many things were put down.
    /// </summary>
    public int Apply(MapEditing edit, PasteOptions o, PlacedPaste? placed = null, CliffMarks? cliffs = null)
    {
        var copy = Capture(edit.World, cliffs);
        int done = 0;
        for (int k = 1; k < Sectors; k++)
            if (Targets[k]) done += copy.PasteTurned(edit, Centre, o, k * Step, placed, cliffs);
        return done;
    }
}
