namespace Sadk.Engine.Simulation;

/// <summary>
/// A cell of the hex grid (the original's <c>MapPos</c>, map-resources.md §2.1): <c>0..W-1</c>, <c>0..H-1</c>, linear index
/// <c>y·W + x</c>, odd rows shifted half a cell to the right. <see cref="None"/> is the original's "no position" (−1, −1).
/// </summary>
[ModApi]
public readonly record struct MapPos(int X, int Y)
{
    /// <summary>
    /// No position: (−1, −1), the value the original stores for "none".
    /// </summary>
    public static MapPos None => new(-1, -1);

    public bool IsNone => X == -1 && Y == -1;

    /// <summary>
    /// The vertex the cell samples its height at (<see cref="HexGrid.SampleVertex"/>).
    /// </summary>
    public FinePos SampleVertex => HexGrid.SampleVertex(this);

    public override string ToString() => $"({X}, {Y})";
}

/// <summary>
/// A vertex of the height grid, the original's fine position (<c>ElevationCursor</c>, map-resources.md §2.1):
/// <c>0..4W</c>, <c>0..4H</c>, linear index <c>y·(4W+1) + x</c>; its rows are shifted like the cells'.
/// </summary>
[ModApi]
public readonly record struct FinePos(int X, int Y)
{
    public override string ToString() => $"({X}, {Y})";
}

/// <summary>
/// An inclusive rectangle of cells or vertices (the original's dirty rectangles, map-resources.md §2.4). The empty
/// rectangle has <c>X0 &gt; X1</c>; <see cref="Include(int, int)"/> and <see cref="Union"/> grow it.
/// </summary>
[ModApi]
public readonly record struct GridRect(int X0, int Y0, int X1, int Y1)
{
    /// <summary>
    /// The rectangle without a cell.
    /// </summary>
    public static GridRect Empty => new(int.MaxValue, int.MaxValue, int.MinValue, int.MinValue);

    /// <summary>
    /// Every cell of a <c>width × height</c> grid.
    /// </summary>
    public static GridRect All(int width, int height) => new(0, 0, width - 1, height - 1);

    /// <summary>
    /// The cells within <c>radius</c> of a cell, as the bounding square <c>center ± radius</c>.
    /// </summary>
    public static GridRect Around(MapPos center, int radius) => new(center.X - radius, center.Y - radius, center.X + radius, center.Y + radius);

    public bool IsEmpty => X0 > X1 || Y0 > Y1;
    public int Width => IsEmpty ? 0 : X1 - X0 + 1;
    public int Height => IsEmpty ? 0 : Y1 - Y0 + 1;

    public bool Contains(int x, int y) => x >= X0 && x <= X1 && y >= Y0 && y <= Y1;
    public bool Contains(MapPos p) => Contains(p.X, p.Y);

    /// <summary>
    /// The rectangle grown to hold (x, y) (<c>MapRect::ExpandToPoint</c>).
    /// </summary>
    public GridRect Include(int x, int y) =>
        IsEmpty ? new(x, y, x, y) : new(Math.Min(X0, x), Math.Min(Y0, y), Math.Max(X1, x), Math.Max(Y1, y));

    public GridRect Include(MapPos p) => Include(p.X, p.Y);

    public GridRect Union(GridRect other) =>
        other.IsEmpty ? this : IsEmpty ? other : new(Math.Min(X0, other.X0), Math.Min(Y0, other.Y0), Math.Max(X1, other.X1), Math.Max(Y1, other.Y1));

    /// <summary>
    /// Grown by <c>n</c> on every side; the empty rectangle stays empty.
    /// </summary>
    public GridRect Inflate(int n) => IsEmpty ? this : new(X0 - n, Y0 - n, X1 + n, Y1 + n);

    /// <summary>
    /// Cut to <c>0..width-1</c>, <c>0..height-1</c>.
    /// </summary>
    public GridRect Clamp(int width, int height)
    {
        if (IsEmpty) return this;
        var r = new GridRect(Math.Max(0, X0), Math.Max(0, Y0), Math.Min(width - 1, X1), Math.Min(height - 1, Y1));
        return r.IsEmpty ? Empty : r;
    }

    public override string ToString() => IsEmpty ? "(empty)" : $"({X0}, {Y0})..({X1}, {Y1})";
}

/// <summary>
/// The hexagon geometry of the original's map (map-resources.md §3.1, map-format.md §5.1), the same for cells and vertices:
/// odd rows are shifted half a step to the right, a cell samples its height at vertex <c>(4x + 2(y &amp; 1), 4y)</c>.
/// <para>
/// Directions are numbers, as the original's code uses them (<c>MapPos::StepDirection</c> S 00675000, tables S 00880f28 /
/// S 00880f68): 0 (+1, 0); 1 (0, −1) on even rows and (+1, −1) on odd ones; 2 (−1, −1) / (0, −1); 3 (−1, 0); 4 (−1, +1) /
/// (0, +1); 5 (0, +1) / (+1, +1); and two more no gameplay code uses, 6 (0, +2) and 7 (0, −2). The documents name them E, NE,
/// NW, W, SW, SE after the grid's axes; on the screen direction 1 points to the bottom left (village-buildings.md §3.2), so
/// code and documents use the numbers.
/// </para>
/// </summary>
[ModApi]
public static class HexGrid
{
    static readonly int[] EvenDx = { 1, 0, -1, -1, -1, 0, 0, 0 };
    static readonly int[] OddDx = { 1, 1, 0, -1, 0, 1, 0, 0 };
    static readonly int[] Dy = { 0, -1, -1, 0, 1, 1, 2, -2 };

    /// <summary>
    /// The six directions of a step to a neighbour: 0..5.
    /// </summary>
    public static int Directions => 6;

    /// <summary>
    /// The step of direction <c>dir</c> (0..7) from a row of the given parity.
    /// </summary>
    public static (int Dx, int Dy) Offset(int dir, bool oddRow)
    {
        if ((uint)dir > 7) throw NoDirection(dir);
        return ((oddRow ? OddDx : EvenDx)[dir], Dy[dir]);
    }

    static ArgumentOutOfRangeException NoDirection(int dir) => new(nameof(dir), dir, "a direction is 0..7");

    /// <summary>
    /// <c>MapPos::StepDirection(dir, steps)</c> S 00675000: <c>steps</c> single steps, each with the parity of the row it
    /// starts from.
    /// </summary>
    public static MapPos Step(MapPos p, int dir, int steps = 1)
    {
        if (steps == 1)
        {
            // the step nearly every caller takes, small enough for the JIT to inline it there
            if ((uint)dir > 7) throw NoDirection(dir);
            return new MapPos(p.X + ((p.Y & 1) != 0 ? OddDx : EvenDx)[dir], p.Y + Dy[dir]);
        }
        var (x, y) = Step(p.X, p.Y, dir, steps);
        return new MapPos(x, y);
    }

    /// <summary>
    /// The same step on the vertex grid (the smoothing code steps vertices with the cell step function, S 00673910).
    /// </summary>
    public static FinePos Step(FinePos v, int dir, int steps = 1)
    {
        var (x, y) = Step(v.X, v.Y, dir, steps);
        return new FinePos(x, y);
    }

    static (int X, int Y) Step(int x, int y, int dir, int steps)
    {
        if ((uint)dir > 7) throw NoDirection(dir);
        for (int i = 0; i < steps; i++)
        {
            x += ((y & 1) != 0 ? OddDx : EvenDx)[dir];
            y += Dy[dir];
        }
        return (x, y);
    }

    /// <summary>
    /// <c>MapPos::HexDistance</c> S 00675040: the number of steps between two cells (map-resources.md §3.1).
    /// </summary>
    public static int Distance(MapPos a, MapPos b) => Distance(a.X, a.Y, b.X, b.Y);

    /// <summary>
    /// The same on the vertex grid (the original passes vertices to the cell function in places, map-resources.md §3.2).
    /// </summary>
    public static int Distance(FinePos a, FinePos b) => Distance(a.X, a.Y, b.X, b.Y);

    static int Distance(int ax, int ay, int bx, int by)
    {
        int dx = bx - ax, dy = Math.Abs(by - ay), adx = Math.Abs(dx);
        if ((dy & 1) != 0 && (((by & 1) == 0 && dx > 0) || ((by & 1) != 0 && dx < 0))) adx--;
        return adx > dy / 2 ? dy - dy / 2 + adx : dy;
    }

    /// <summary>
    /// The cells of row <paramref name="y"/> at most <paramref name="radius"/> steps from <paramref name="center"/>: the
    /// columns X0..X1, empty (X0 &gt; X1) for a row further away. The rows <c>center.Y ± radius</c> together are the cells of the
    /// spiral (<see cref="SpiralWalk"/>) in another order, for questions whose answer does not depend on the order: a row lies
    /// side by side in the grids, so it is read many times faster than the spiral is walked.
    /// </summary>
    public static (int X0, int X1) RowWithin(MapPos center, int radius, int y)
    {
        int rows = Math.Abs(y - center.Y);
        if (rows > radius) return (0, -1);
        int reach = radius - rows + rows / 2;
        // Distance takes one step off towards the side an odd number of rows shifts to
        if ((rows & 1) == 0) return (center.X - reach, center.X + reach);
        return (y & 1) == 0 ? (center.X - reach, center.X + reach + 1) : (center.X - reach - 1, center.X + reach);
    }

    /// <summary>
    /// <c>MapPos::GetHexDirectionTo(from, to)</c> S 00675090 (map-resources.md §3.1) on cells: the direction 0..5 of the
    /// angle from one point to another, equal points 0.
    /// </summary>
    public static int DirectionTo(MapPos from, MapPos to) => DirectionTo(from.X, from.Y, to.X, to.Y);

    /// <summary>
    /// The same on vertices (the original passes either).
    /// </summary>
    public static int DirectionTo(FinePos from, FinePos to) => DirectionTo(from.X, from.Y, to.X, to.Y);

    // the boundary angles of GetHexDirectionTo as unit vectors: T degrees with the original's pi, T · 3.1415926535 / 180
    // (computed once to 50 digits; the original's angle comparisons need nothing finer)
    static readonly (double Cos, double Sin) A30 = (0.8660254037919214, 0.4999999999870395), A90 = (4.489661923132169e-11, 1.0),
        A150 = (-0.8660254037470247, 0.5000000000648027), A31 = (0.8571673007100771, 0.5150380748967986),
        A91 = (-0.017452406391894958, 0.9998476951571835), A151 = (-0.8746197071028767, 0.48480962031221914);

    /// <summary>
    /// The original computes, in doubles, <c>a = trunc(atan2(from.y − to.y, tx − fx) · 1000 / 3.1415926535 · 180 / −1000)</c>
    /// (with x + 0.5 on odd rows), <c>angle = (90 − a) mod 360</c> and <c>dir = {5, 0, 1, 2, 3, 4}[angle / 60]</c>; on one row it
    /// takes 90 or 270. Because <c>a</c> is truncated toward zero, the directions change where the scaled angle
    /// <c>t = −atan2 · 180 / 3.1415926535</c> crosses −150, −90, −30 (into the lower bin) and 31, 91, 151 (the next whole degree
    /// on the positive side). The remake decides the same bins without trigonometry (architecture §7): it compares the
    /// vector with the six boundary directions by cross products; with grid coordinates the nearest vector lies about
    /// 1e-7 rad from a boundary, the products err by less than 1e-12. A vertical step falls just past the 90° boundary,
    /// as in the original (its pi is short by 9e-11).
    /// </summary>
    static int DirectionTo(int fx2, int fy, int tx2, int ty)
    {
        double fx = fx2 + ((fy & 1) != 0 ? 0.5 : 0), tx = tx2 + ((ty & 1) != 0 ? 0.5 : 0);
        double x = tx - fx;
        if (fy == ty) return x >= 0 ? 0 : 3;
        double y = fy - ty;
        // the angle of (x, y) is at least the boundary angle (both in (0, pi))
        static bool AtLeast(double x, double y, (double Cos, double Sin) a) => a.Cos * y - a.Sin * x >= 0;
        if (y > 0) return !AtLeast(x, y, A30) ? 0 : !AtLeast(x, y, A90) ? 1 : !AtLeast(x, y, A150) ? 2 : 3;
        y = -y;
        return !AtLeast(x, y, A31) ? 0 : !AtLeast(x, y, A91) ? 5 : !AtLeast(x, y, A151) ? 4 : 3;
    }

    /// <summary>
    /// The vertex a cell samples its height at: <c>(4x + 2(y &amp; 1), 4y)</c> (S 00676200).
    /// </summary>
    public static FinePos SampleVertex(MapPos c) => new(4 * c.X + 2 * (c.Y & 1), 4 * c.Y);

    /// <summary>
    /// <c>MapPos::SetFromFinePos</c> S 00675160: <c>cy = vy / 4</c>, <c>cx = (vx − 2(cy &amp; 1)) / 4</c>, both divisions
    /// truncating toward zero.
    /// </summary>
    public static MapPos CellOfVertex(FinePos v)
    {
        int cy = v.Y / 4;
        return new MapPos((v.X - 2 * (cy & 1)) / 4, cy);
    }

    /// <summary>
    /// The cell nearest to a vertex, the original's doodad cell (<c>FinePos::ToNearestPatternCursor</c> S 00675500 with
    /// <c>CollectNearPatternCells</c> S 00675240, read 2026-10-16): from the cell of <see cref="CellOfVertex"/>, the 5 × 5
    /// cells <c>(cx0 + 2 − b % 5, cy0 + 2 − b / 5)</c> for <c>b</c> = 0..24 in that order; of those inside the map, the ones
    /// whose sample vertex lies at a fine distance below 5 are candidates, where the fine distance is the hex distance
    /// with the column difference shortened by one when the row difference is odd and the column difference positive.
    /// A candidate at distance 0 is the answer at once; else the first candidate at the smallest distance. With no
    /// candidate: <see cref="CellOfVertex"/> clamped to the map.
    /// </summary>
    public static MapPos NearestCell(FinePos v, int width, int height)
    {
        int cy0 = v.Y / 4;
        int cx0 = (v.X - 2 * (cy0 & 1)) / 4;
        int best = -1, bestX = 0, bestY = 0;
        for (int b = 0; b < 25; b++)
        {
            int cx = cx0 + 2 - b % 5, cy = cy0 + 2 - b / 5;
            if (cx < 0 || cy < 0 || cx >= width || cy >= height) continue;
            int fx = 4 * cx + 2 * (cy & 1), fy = 4 * cy;
            int dx = fx - v.X, ady = Math.Abs(fy - v.Y), adx = Math.Abs(dx);
            if ((ady & 1) != 0 && dx > 0) adx--;
            int d = adx > ady / 2 ? ady - ady / 2 + adx : ady;
            if (d >= 5) continue;
            if (d == 0) return new MapPos(cx, cy);
            if (best < 0 || d < best) { best = d; bestX = cx; bestY = cy; }
        }
        if (best >= 0) return new MapPos(bestX, bestY);
        var c = CellOfVertex(v);
        return new MapPos(Math.Clamp(c.X, 0, width - 1), Math.Clamp(c.Y, 0, height - 1));
    }

    /// <summary>
    /// The straight line of cells from <paramref name="a"/> to <paramref name="b"/> (the remake's own; the editor's routes):
    /// <see cref="Distance(MapPos, MapPos)"/> + 1 cells, each the next one's neighbour, the cells whose centres lie nearest to
    /// the points at equal steps along the line between the two centres. The grid's rows are offset by half a cell on odd rows
    /// (<see cref="Step(MapPos, int, int)"/>), so the line is taken in cube coordinates (<c>q = x − (y − (y &amp; 1)) / 2</c>,
    /// <c>r = y</c>), where a straight line on the map stays straight; a point exactly between two cells goes to the same side
    /// all along (a fixed nudge of the ends), so the line from b to a is the reverse of the one from a to b only where no point
    /// falls on such a tie.
    /// </summary>
    [ModApi(Since = "0.3")]
    public static List<MapPos> Line(MapPos a, MapPos b)
    {
        var cells = new List<MapPos>();
        Line(a, b, cells);
        return cells;
    }

    /// <summary>
    /// <see cref="Line(MapPos, MapPos)"/> into <paramref name="cells"/>, which it clears first (no allocation per line).
    /// </summary>
    [ModApi(Since = "0.3")]
    public static void Line(MapPos a, MapPos b, List<MapPos> cells)
    {
        cells.Clear();
        int n = Distance(a, b);
        // cube coordinates of both ends, nudged so that no point lies exactly on a boundary between cells
        double aq = a.X - (a.Y - (a.Y & 1)) / 2 + 1e-6, ar = a.Y + 2e-6;
        double bq = b.X - (b.Y - (b.Y & 1)) / 2 + 1e-6, br = b.Y + 2e-6;
        for (int i = 0; i <= n; i++)
        {
            double t = n == 0 ? 0 : (double)i / n;
            double q = aq + (bq - aq) * t, r = ar + (br - ar) * t, s = -q - r;
            double rq = Math.Round(q), rr = Math.Round(r), rs = Math.Round(s);
            double dq = Math.Abs(rq - q), dr = Math.Abs(rr - r), ds = Math.Abs(rs - s);
            if (dq > dr && dq > ds) rq = -rr - rs;
            else if (dr > ds) rr = -rq - rs;
            int y = (int)rr;
            cells.Add(new MapPos((int)rq + (y - (y & 1)) / 2, y));
        }
    }

    /// <summary>
    /// The neighbours in direction order 0..5, the order of the A* scan and of the shore and border tests
    /// (S 00676700, map-resources.md §3.1).
    /// </summary>
    public static IEnumerable<MapPos> Neighbours(MapPos c)
    {
        for (int dir = 0; dir < 6; dir++) yield return Step(c, dir);
    }

    /// <summary>
    /// Every cell within <c>radius</c> steps in the original's spiral order (S 00600e90 and its inlined copies,
    /// map-resources.md §3.1): the centre; then for each ring 1..radius one step in direction 4 from the last cell visited
    /// (without visiting it), then <c>ring</c> steps in each of the directions 0..5, visiting the cell after every step.
    /// A ring so starts east of its direction-4 corner and ends on it. Cells outside the map are included: callers skip
    /// them and go on, as the original's loops do.
    /// </summary>
    public static IEnumerable<MapPos> Spiral(MapPos center, int radius)
    {
        foreach (var c in SpiralWalk(center, radius)) yield return c;
    }

    /// <summary>
    /// The spiral of <see cref="Spiral(MapPos, int)"/> as a value that <c>foreach</c> walks without allocating (the
    /// simulation walks spirals in its searches every tick); <see cref="Spiral(MapPos, int)"/> for LINQ and stored sequences.
    /// </summary>
    /// <exception cref="ArgumentOutOfRangeException">A negative radius (the original's walk never ends).</exception>
    public static SpiralCells SpiralWalk(MapPos center, int radius)
    {
        if (radius < 0) throw new ArgumentOutOfRangeException(nameof(radius), radius, "a negative radius (the original's walk never ends)");
        return new SpiralCells(center, radius);
    }

    /// <summary>
    /// The spiral (<see cref="Spiral(MapPos, int)"/>) on the vertex grid (the levelling's vertex spiral, map-resources.md §3.4).
    /// </summary>
    public static IEnumerable<FinePos> Spiral(FinePos center, int radius)
    {
        foreach (var p in Spiral(new MapPos(center.X, center.Y), radius)) yield return new FinePos(p.X, p.Y);
    }

    /// <summary>
    /// The cells at exactly <c>radius</c> steps in the original's ring order (S 00674ad0): <c>radius</c> steps in direction
    /// 4, then <c>radius</c> steps in each of the directions 0..5, visiting after every step. Radius 1 is the flood fills'
    /// neighbour order (S 00541ec0). Radius 0 is the centre alone (the remake's choice: the original's walk visits nothing).
    /// </summary>
    public static IEnumerable<MapPos> Ring(MapPos center, int radius)
    {
        if (radius < 0) throw new ArgumentOutOfRangeException(nameof(radius), radius, "a negative radius");
        if (radius == 0)
        {
            yield return center;
            yield break;
        }
        var p = Step(center, 4, radius);
        for (int dir = 0; dir < 6; dir++)
            for (int s = 0; s < radius; s++)
            {
                p = Step(p, dir);
                yield return p;
            }
    }

    /// <summary>
    /// The ring (<see cref="Ring(MapPos, int)"/>) on the vertex grid (the levelling's vertex ring 3, map-resources.md §3.4).
    /// </summary>
    public static IEnumerable<FinePos> Ring(FinePos center, int radius)
    {
        foreach (var p in Ring(new MapPos(center.X, center.Y), radius)) yield return new FinePos(p.X, p.Y);
    }

    /// <summary>
    /// The number of cells of a spiral of <c>radius</c>: <c>3r(r + 1) + 1</c>.
    /// </summary>
    public static int SpiralCount(int radius) => 3 * radius * (radius + 1) + 1;

    /// <summary>
    /// A spiral walk of <see cref="SpiralWalk"/>: the centre, then for each ring 1..radius one step in direction 4 (not
    /// visited), then <c>ring</c> steps in each of the directions 0..5, visiting after every step.
    /// </summary>
    public readonly struct SpiralCells(MapPos center, int radius)
    {
        public Enumerator GetEnumerator() => new(center, radius);

        /// <summary>
        /// The walk's position: the ring, the direction of its side and the steps taken on that side.
        /// </summary>
        public struct Enumerator(MapPos center, int radius)
        {
            MapPos p = center;
            int ring = -1, dir, steps;

            public readonly MapPos Current => p;

            public bool MoveNext()
            {
                if (ring < 0)
                {
                    ring = 0;
                    return true;
                }
                if (ring == 0 || (dir == 5 && steps == ring))
                {
                    if (ring == radius) return false;
                    ring++;
                    p = Step(p, 4);
                    dir = 0;
                    steps = 0;
                }
                else if (steps == ring)
                {
                    dir++;
                    steps = 0;
                }
                p = Step(p, dir);
                steps++;
                return true;
            }
        }
    }
}
