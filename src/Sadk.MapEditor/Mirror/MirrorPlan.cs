using Sadk.Engine;
using Sadk.Engine.Simulation;

namespace Core.MapEditor.Mirror;

/// <summary>
/// "Make the map fair" (docs/remake/map-editor.md §3.4): a symmetry (<see cref="MirrorSymmetry"/>) laid on a map of a size, the
/// part that is the original, and the copies switched on; which part every vertex and cell lies in, and where each copy's places
/// come from. The remake's own tool: the original editor has no mirror (map-editor-devtools.md §2.3; its copy only flips, DnG's
/// editor has the mirroring this follows, §3.4). Godot-free.
/// <para>
/// <b>The five presets that fit between the cells</b> (<see cref="MirrorSymmetry.AboutACell"/> false: left and right, top and
/// bottom, the half turn cut upright or level, the quarters mirrored and turned) lie as one of <see cref="MirrorFits.Of(MirrorPreset, int, int)"/>, their
/// parts split by the fit's lines (half columns, <see cref="LatticeMap"/>): two halves (0 the one with the smaller X or Y, 1 the
/// other) or four quarters (<c>(X side) + 2·(Y side)</c>). A place on a line of a mirror is its own image and lies in no part (−1);
/// on the half turn's line it lies in the half its other coordinate points to, so the line is turned too; on a line between
/// quarters it lies on the original's side, so a copy across that line carries it.
/// </para>
/// <para>
/// <b>Four parts turned with tilted cuts</b> (30° or 60° from upright) are the wedges of the plane the quarter turn is made in
/// (below), numbered counter-clockwise from the first cut, so a turn lands a wedge on the next: on a map that is no square in the
/// plane the cuts lie a few degrees off their angle. A place on a cut lies in the part before it.
/// </para>
/// <para>
/// <b>Five parts turned</b> (by 72°: the grid has no such turn) are the wedges between the rays from the centre at the angle and
/// every 72° after it, in the plane itself (columns, rows times √3/2), numbered counter-clockwise from the first; a place on a ray
/// lies in the part before it, the centre in the original. A rectangle is no image of itself under the turn, so the cells of a
/// copy whose source falls outside the map (beyond the circle the map holds round the centre) stay as they are.
/// </para>
/// <para>
/// <b>Every other symmetry</b> lies about a cell, the fit's centre <c>(C/2, D/2)</c> (a cell's sample vertex), by the grid's own
/// moves: with <c>a</c>, <c>b</c> the half columns from the centre, the turn by 60° counter-clockwise is
/// <c>(a, b) → ((a − 3b) / 2, (a + b) / 2)</c> and the mirror across the upright line <c>(a, b) → (−a, b)</c>; the mirror across
/// the line <c>φ</c> from upright is the upright one followed by the turn by <c>2φ</c>. So the line 30° from upright (along
/// direction 1 ↔ 4) is <c>(a, b) → (−(a + 3b) / 2, (b − a) / 2)</c>, the line 60° from upright
/// <c>(a, b) → ((a − 3b) / 2, −(a + b) / 2)</c>. Each lands every vertex on a vertex and every cell on a cell [PROVEN by
/// <c>MirrorTests</c>]. The parts are the wedges between the rays from the centre at <c>angle + k · 360° / parts</c>, numbered
/// counter-clockwise from the first; part <c>k</c> is the original's wedge moved by the turn by <c>k · 360° / parts</c> (turned
/// copies, and the even parts of mirrored ones) or the mirror across the ray between it and the part before (the odd parts of
/// mirrored ones). A place on a ray lies in the part before it when the copies are turned (so the turn carries it); on a mirror's
/// ray it is its own image, in no part with two parts, else in the original when the ray bounds it, or in the part on the
/// original's side of the ray's line; the centre is in no part with two parts, else in the original.
/// </para>
/// <para>
/// <b>The copies</b> are pulled: each place of a copy's part takes the values of its source in the original part. Where the fit
/// is a map of the lattice (<see cref="ExactTo"/>, and the moves about a cell) the source is the inverse map's; the quarters
/// turned by 90° take the nearest vertex and cell to the place turned back about the centre, in the plane scaled so the map's half
/// extents are equal (a map whose cells span a square in the plane is turned exactly, any other stretched to fit its quarters);
/// five parts turned take the nearest vertex and cell to the place turned back in the plane itself, so a copy keeps the
/// original's shapes and distances.
/// </para>
/// </summary>
[ModApi(Since = "0.3")]
public sealed class MirrorPlan
{
    static readonly double RowStep = Math.Sqrt(3) / 2;

    /// <param name="width">the map's width in cells</param>
    /// <param name="height">the map's height in cells</param>
    /// <param name="preset">the preset (the half turn cut so it splits the map's longer side, <see cref="SplitsAcross"/>)</param>
    /// <param name="centre">the cell the lines go through (docs/remake/map-editor.md §3.4, "Centre"); null: the preset's ways
    /// about the map's middle (<see cref="MirrorFits.Of(MirrorPreset, int, int)"/>)</param>
    public MirrorPlan(int width, int height, MirrorPreset preset, MapPos? centre = null)
        : this(width, height, MirrorSymmetry.Of(preset, SplitsAcross(width, height)), centre)
    {
    }

    /// <param name="width">the map's width in cells</param>
    /// <param name="height">the map's height in cells</param>
    /// <param name="symmetry">the symmetry (one the tool offers, <see cref="MirrorSymmetry.IsValid"/>)</param>
    /// <param name="centre">the cell the lines go through; null: the cell nearest the map's middle, or the ways a preset that
    /// fits between the cells lies about the middle</param>
    public MirrorPlan(int width, int height, MirrorSymmetry symmetry, MapPos? centre = null)
    {
        if (!symmetry.IsValid) throw new ArgumentException($"no such symmetry: {symmetry}", nameof(symmetry));
        Width = width;
        Height = height;
        Symmetry = symmetry;
        Centre = centre;
        Fit = centre is { } c ? MirrorFits.At(symmetry, c) : MirrorFits.Of(symmetry, width, height)[0];
        planeRays = PlaneTurn ? Enumerable.Range(0, symmetry.Parts + 1).Select(PlaneRay).ToArray() : [];
    }

    /// <summary>
    /// Whether the half turn's line splits a map of the size between its low and its high rows: when the map is taller than wide
    /// in the plane, so its halves are the squarer ones.
    /// </summary>
    public static bool SplitsAcross(int width, int height) => height * 4 * RowStep > width * 4;

    /// <summary>The map's width in cells.</summary>
    public int Width { get; }

    /// <summary>The map's height in cells.</summary>
    public int Height { get; }

    /// <summary>The symmetry.</summary>
    public MirrorSymmetry Symmetry { get; }

    /// <summary>The preset the symmetry is, or null.</summary>
    public MirrorPreset? Preset => Symmetry.Preset;

    /// <summary>The cell the lines go through, or null for the ways about the map's middle.</summary>
    public MapPos? Centre { get; }

    /// <summary>The way the symmetry lies on the lattice (one of <see cref="MirrorFits.Of(MirrorSymmetry, int, int)"/>).</summary>
    public MirrorFit Fit { get; set; }

    /// <summary>
    /// The half turn's line runs across the map between its low and its high rows (its angle level) rather than between its left
    /// and its right half.
    /// </summary>
    public bool Across => Preset == MirrorPreset.HalfTurn && Symmetry.Angle == 90;

    /// <summary>The part that is the original (a click on it in the map view chooses it).</summary>
    public int Original { get; set; }

    /// <summary>Whether the copy into each part is made (the original's index unused); all on at first.</summary>
    public bool[] Targets { get; } = [true, true, true, true, true, true];

    /// <summary>The number of parts: 2, 3, 4, 5 or 6.</summary>
    public int Parts => Symmetry.Parts;

    /// <summary>The parts that get a copy: every part but the original that is switched on.</summary>
    public IEnumerable<int> Copies => Enumerable.Range(0, Parts).Where(k => k != Original && Targets[k]);

    // the moves about a cell (the class's list) rather than the fitted presets' maps
    bool AboutACell => Symmetry.AboutACell;

    // four parts turned whose cuts are tilted (the class's list)
    bool TiltedTurn => !Symmetry.Exact && Parts == 4 && Symmetry.Angle != 0;

    // five parts turned, in the plane itself (the class's list)
    bool PlaneTurn => !Symmetry.Exact && Parts != 4;

    // the rays that open the parts of a turn in the plane, and the first again after the last
    readonly (double A, double B)[] planeRays;

    // the ray that opens part k of a turn in the plane, as a way from the centre in half columns: the plane's direction
    // (−sin a, cos a) at the angle a from upright, counter-clockwise (columns × 2, rows ÷ √3/2)
    (double A, double B) PlaneRay(int k)
    {
        var (sin, cos) = Math.SinCos((Symmetry.Angle + k * 360.0 / Parts) * Math.PI / 180);
        return (-2 * sin, cos / RowStep);
    }

    // the part of a turn in the plane a place lies in; a and b its way from the centre in half columns
    int PlaneWedgeOf(double a, double b)
    {
        if (a == 0 && b == 0) return Original;
        for (int k = 0; k < Parts; k++)
            if (Cross(planeRays[k], a, b) > 0 && Cross(planeRays[k + 1], a, b) <= 0) return k;
        return Original;
    }

    // the turns of a turn in the plane from the original to part k
    int PlaneSteps(int k) => (k - Original + Parts) % Parts;

    // a point of the plane (columns, rows times √3/2) turned about the centre by steps of 360° / parts, counter-clockwise
    (double X, double Y) Spin(double px, double py, int steps)
    {
        double cx = Fit.C / 4.0, cy = Fit.D / 2.0 * RowStep, u = px - cx, v = py - cy;
        var (sin, cos) = Math.SinCos(steps * 2 * Math.PI / Parts);
        return (cx + u * cos - v * sin, cy + u * sin + v * cos);
    }

    // the half extents of the map in the plane the quarter turn is made in: columns, and rows times √3/2
    (double X, double Y) HalfExtents => (Math.Max(2 * Width - 1, 1), Math.Max((2 * Height - 2) * RowStep, 1));

    // the cut that opens part k of a tilted turn, from the centre in half columns
    (double A, double B) Cut(int k)
    {
        var (sin, cos) = Math.SinCos(Symmetry.Angle * Math.PI / 180);
        (double u, double v) = (-sin, cos);
        for (int i = k & 3; i > 0; i--) (u, v) = (-v, u);
        var (hx, hy) = HalfExtents;
        return (2 * hx * u, hy / RowStep * v);
    }

    static double Cross((double A, double B) ray, double a, double b) => ray.A * b - ray.B * a;

    // the part of a tilted turn a place lies in; a and b its way from the centre, in half columns doubled
    int TiltedPartOf(int a, int b)
    {
        int first = Math.Sign(Cross(Cut(0), a, b)), second = Math.Sign(Cross(Cut(1), a, b));
        return (first, second) switch
        {
            (0, 0) => Original,
            ( > 0, <= 0) => 0,
            ( >= 0, > 0) => 1,
            ( < 0, >= 0) => 2,
            _ => 3,
        };
    }

    /// <summary>The part a place in half columns lies in, or −1 for a place on a mirror's line.</summary>
    public int PartOf(int x, int y)
    {
        if (AboutACell) return WedgeOf(x - Fit.C / 2, y - Fit.D / 2);
        if (PlaneTurn) return PlaneWedgeOf(x - Fit.C / 2.0, y - Fit.D / 2.0);
        if (TiltedTurn) return TiltedPartOf(2 * x - Fit.C, 2 * y - Fit.D);
        int sx = Math.Sign(2 * x - Fit.C), sy = Math.Sign(2 * y - Fit.D);
        static int Side(int s) => s < 0 ? 0 : 1;
        switch (Preset)
        {
            case MirrorPreset.LeftRight:
                return sx == 0 ? -1 : Side(sx);
            case MirrorPreset.TopBottom:
                return sy == 0 ? -1 : Side(sy);
            case MirrorPreset.HalfTurn:
                var (first, second) = Across ? (sy, sx) : (sx, sy);
                if (first != 0) return Side(first);
                return second == 0 ? -1 : Side(second);
            default:
                int qx = sx == 0 ? Original & 1 : Side(sx), qy = sy == 0 ? Original >> 1 : Side(sy);
                return qx + 2 * qy;
        }
    }

    /// <summary>
    /// A part's box in half columns, between the fit's lines and the vertex grid's edges (of a part about a cell, its outline's
    /// box; so too of a tilted quarter turn's).
    /// </summary>
    public (double X0, double Y0, double X1, double Y1) Bounds(int part)
    {
        double w = 8.0 * Width, h = 4.0 * Height, cx = Fit.C / 2.0, cy = Fit.D / 2.0;
        if (AboutACell || TiltedTurn || PlaneTurn)
        {
            var points = Outline(part);
            if (points.Count == 0) return (cx, cy, cx, cy);
            return (points.Min(p => p.X), points.Min(p => p.Y), points.Max(p => p.X), points.Max(p => p.Y));
        }
        (double, double) Span(int side, double line, double end) => side == 0 ? (0, line) : (line, end);
        bool splitsX = Preset is MirrorPreset.LeftRight || Preset == MirrorPreset.HalfTurn && !Across;
        bool splitsY = Preset is MirrorPreset.TopBottom || Preset == MirrorPreset.HalfTurn && Across;
        if (Parts == 4) splitsX = splitsY = true;
        int sideX = Parts == 4 ? part & 1 : part, sideY = Parts == 4 ? part >> 1 : part;
        var (x0, x1) = splitsX ? Span(sideX, cx, w) : (0, w);
        var (y0, y1) = splitsY ? Span(sideY, cy, h) : (0, h);
        return (x0, y0, x1, y1);
    }

    /// <summary>
    /// A part's outline in half columns, a convex polygon (what the map view, the minimap and the pictures draw): its box
    /// (<see cref="Bounds"/>), or for a part about a cell the vertex grid's box cut by the rays that bound it.
    /// </summary>
    public IReadOnlyList<(double X, double Y)> Outline(int part)
    {
        if (!AboutACell && !TiltedTurn && !PlaneTurn)
        {
            var (x0, y0, x1, y1) = Bounds(part);
            return [(x0, y0), (x1, y0), (x1, y1), (x0, y1)];
        }
        double w = 8.0 * Width, h = 4.0 * Height, cx = Fit.C / 2.0, cy = Fit.D / 2.0;
        List<(double X, double Y)> points = [(0, 0), (w, 0), (w, h), (0, h)];
        if (TiltedTurn)
        {
            points = Clip(points, p => Cross(Cut(part), p.X - cx, p.Y - cy));
            return Clip(points, p => -Cross(Cut(part + 1), p.X - cx, p.Y - cy));
        }
        if (PlaneTurn)
        {
            points = Clip(points, p => Cross(planeRays[part], p.X - cx, p.Y - cy));
            return Clip(points, p => -Cross(planeRays[part + 1], p.X - cx, p.Y - cy));
        }
        int step = 12 / Parts, first = Symmetry.Angle / 30 + part * step;
        // counter-clockwise of the ray that opens the part, and (a wedge narrower than a half) clockwise of the one that closes it
        var opens = Rays[first % 12];
        points = Clip(points, p => Cross(opens, p.X - cx, p.Y - cy));
        if (Parts > 2)
        {
            var closes = Rays[(first + step) % 12];
            points = Clip(points, p => -Cross(closes, p.X - cx, p.Y - cy));
        }
        return points;
    }

    // a convex polygon cut by a half-plane, keeping where the function is not below 0: its corners there and the points where
    // its edges cross the line, in order (a corner on the line is kept once, never again as a crossing)
    static List<(double X, double Y)> Clip(List<(double X, double Y)> polygon, Func<(double X, double Y), double> keep)
    {
        var points = new List<(double X, double Y)>();
        for (int i = 0; i < polygon.Count; i++)
        {
            var a = polygon[i];
            var b = polygon[(i + 1) % polygon.Count];
            double da = keep(a), db = keep(b);
            if (da >= 0) points.Add(a);
            if (da * db < 0)
            {
                double t = da / (da - db);
                points.Add((a.X + (b.X - a.X) * t, a.Y + (b.Y - a.Y) * t));
            }
        }
        return points;
    }

    // ── The moves about a cell ──────────────────────────────────────────────────────────────────────────────────────

    // the rays from the centre every 30°, counter-clockwise from upright, in half columns (a lattice direction or the one between
    // two of them; the sign of a cross product in half columns is the plane's)
    static readonly (int A, int B)[] Rays =
        [(0, 1), (-1, 1), (-3, 1), (-1, 0), (-3, -1), (-1, -1), (0, -1), (1, -1), (3, -1), (1, 0), (3, 1), (1, 1)];

    // the cross product of a ray and a place: above 0 when the place lies counter-clockwise of it (by less than a half turn)
    static long Cross((int A, int B) ray, long a, long b) => ray.A * b - ray.B * a;

    static double Cross((int A, int B) ray, double a, double b) => ray.A * b - ray.B * a;

    // a place's direction from the centre in steps of 15° counter-clockwise from upright: 2m on ray m, 2m + 1 between rays m and
    // m + 1; −1 at the centre
    static int Direction(long a, long b)
    {
        if (a == 0 && b == 0) return -1;
        for (int m = 0; m < 12; m++)
        {
            var ray = Rays[m];
            long c = Cross(ray, a, b);
            if (c == 0 && Math.Sign(a) == Math.Sign(ray.A) && Math.Sign(b) == Math.Sign(ray.B)) return 2 * m;
            if (c > 0 && Cross(Rays[(m + 1) % 12], a, b) < 0) return 2 * m + 1;
        }
        throw new InvalidOperationException("a place between no two rays");
    }

    // the part of a place a, b half columns from the centre (the class's list)
    int WedgeOf(long a, long b)
    {
        int n = Parts;
        int direction = Direction(a, b);
        if (direction < 0) return n == 2 ? -1 : Original;
        int width = 24 / n, q = ((direction - Symmetry.Angle / 15) % 24 + 24) % 24, k = q / width;
        if (q % width != 0) return k;
        // on the ray that opens part k, after part k − 1
        int before = (k + n - 1) % n;
        if (Symmetry.Turned) return before;
        if (n == 2) return -1;
        if (k == Original || before == Original) return Original;
        // the ray's line has parts k .. k + n/2 − 1 on one side
        return (Original - k + n) % n < n / 2 ? k : before;
    }

    // a move of the grid about the centre: the mirror across the upright line when Flip, then the turn by Turns · 60°
    readonly record struct Move(int Turns, bool Flip)
    {
        // this move after the other
        public Move After(Move other) => new((((Turns + (Flip ? -other.Turns : other.Turns)) % 6) + 6) % 6, Flip ^ other.Flip);

        public Move Inverse => Flip ? this : new((6 - Turns) % 6, false);
    }

    // the turns by 0 .. 5 · 60° as matrices over 2 in half columns: a' = (m0·a + m1·b) / 2, b' = (m2·a + m3·b) / 2
    static readonly int[][] TurnMatrices = Powers();

    static int[][] Powers()
    {
        var m = new int[6][];
        m[0] = [2, 0, 0, 2];
        for (int j = 1; j < 6; j++)
        {
            var p = m[j - 1];
            m[j] = [(p[0] - 3 * p[2]) / 2, (p[1] - 3 * p[3]) / 2, (p[0] + p[2]) / 2, (p[1] + p[3]) / 2];
        }
        return m;
    }

    // the move that takes part 0 onto part k (the class's list)
    Move PartMove(int k)
    {
        int n = Parts;
        if (Symmetry.Turned || k % 2 == 0) return new(k * 6 / n % 6, false);
        return new((Symmetry.Angle / 30 + (k + 1) * 6 / n) % 6, true);
    }

    // the move from the original part onto part k
    Move ToPart(int k) => PartMove(k).After(PartMove(Original).Inverse);

    (long X, long Y) Apply(Move m, long x, long y)
    {
        long cx = Fit.C / 2, cy = Fit.D / 2, a = x - cx, b = y - cy;
        if (m.Flip) a = -a;
        var t = TurnMatrices[m.Turns];
        return (cx + (t[0] * a + t[1] * b) / 2, cy + (t[2] * a + t[3] * b) / 2);
    }

    (double X, double Y) Apply(Move m, double x, double y)
    {
        double cx = Fit.C / 2.0, cy = Fit.D / 2.0, a = x - cx, b = y - cy;
        if (m.Flip) a = -a;
        var t = TurnMatrices[m.Turns];
        return (cx + (t[0] * a + t[1] * b) / 2, cy + (t[2] * a + t[3] * b) / 2);
    }

    FinePos Moved(Move m, FinePos v)
    {
        var (x, y) = LatticeMap.Half(v);
        var (tx, ty) = Apply(m, x, y);
        return LatticeMap.Vertex((int)tx, (int)ty);
    }

    MapPos Moved(Move m, MapPos c)
    {
        var (x, y) = LatticeMap.Half(c);
        var (tx, ty) = Apply(m, x, y);
        return LatticeMap.Cell((int)tx, (int)ty);
    }

    /// <summary>The part a vertex lies in, or −1.</summary>
    public int PartOf(FinePos v)
    {
        var (x, y) = LatticeMap.Half(v);
        return PartOf(x, y);
    }

    /// <summary>The part a cell (its sample vertex) lies in, or −1.</summary>
    public int PartOf(MapPos c)
    {
        var (x, y) = LatticeMap.Half(c);
        return PartOf(x, y);
    }

    /// <summary>
    /// The map from the original part onto part <paramref name="k"/> when it is a map of <see cref="LatticeMap"/> (a preset that
    /// fits between the cells; null for the quarters turned by 90°, which are resampled, and for the moves about a cell).
    /// </summary>
    public LatticeMap? ExactTo(int k)
    {
        if (AboutACell || PlaneTurn) return null;
        var f = Fit;
        LatticeMap Mirror(bool flipX, bool flipY) =>
            new(flipX ? -1 : 1, (flipX ? f.C : 0) + (flipY ? f.T : 0), flipY ? -1 : 1, flipY ? f.D : 0);
        switch (Preset)
        {
            case MirrorPreset.LeftRight: return Mirror(true, false);
            case MirrorPreset.TopBottom: return Mirror(false, true);
            case MirrorPreset.HalfTurn: return new LatticeMap(-1, f.C, -1, f.D);
            case MirrorPreset.QuartersMirrored: return Mirror((k & 1) != (Original & 1), (k >> 1) != (Original >> 1));
            default: return Steps(k) == 2 ? new LatticeMap(-1, f.C, -1, f.D) : null;
        }
    }

    // quarter turns from the original to part k around the centre: the quarters in the order 0, 1, 3, 2 (low X and Y, high X, both
    // high, high Y), a tilted turn's parts in their own
    int Steps(int k)
    {
        if (TiltedTurn) return (k - Original + 4) % 4;
        static int Around(int q) => q switch { 0 => 0, 1 => 1, 3 => 2, _ => 3 };
        return (Around(k) - Around(Original) + 4) % 4;
    }

    /// <summary>
    /// Where a vertex of part <paramref name="k"/> takes its values from (it may lie outside the map).
    /// </summary>
    public FinePos SourceOf(int k, FinePos target)
    {
        if (AboutACell) return Moved(ToPart(k).Inverse, target);
        if (ExactTo(k) is { } m) return m.Invert(target);
        var (x, y) = LatticeMap.Half(target);
        var (px, py) = PlaneTurn ? Spin(x / 2.0, y * RowStep, -PlaneSteps(k)) : Turn(x / 2.0, y * RowStep, -Steps(k));
        return NearestVertex(px, py);
    }

    /// <summary>
    /// Where a cell of part <paramref name="k"/> takes its values from (it may lie outside the map).
    /// </summary>
    public MapPos SourceOf(int k, MapPos target)
    {
        if (AboutACell) return Moved(ToPart(k).Inverse, target);
        if (ExactTo(k) is { } m) return m.Invert(target);
        var (x, y) = LatticeMap.Half(target);
        var (px, py) = PlaneTurn ? Spin(x / 2.0, y * RowStep, -PlaneSteps(k)) : Turn(x / 2.0, y * RowStep, -Steps(k));
        return NearestCell(px, py);
    }

    /// <summary>
    /// Where a cell of the original part lands in part <paramref name="k"/> (it may lie outside the map): the objects' places.
    /// </summary>
    public MapPos TargetOf(int k, MapPos source)
    {
        if (AboutACell) return Moved(ToPart(k), source);
        if (ExactTo(k) is { } m) return m.Apply(source);
        var (x, y) = LatticeMap.Half(source);
        var (px, py) = PlaneTurn ? Spin(x / 2.0, y * RowStep, PlaneSteps(k)) : Turn(x / 2.0, y * RowStep, Steps(k));
        return NearestCell(px, py);
    }

    /// <summary>
    /// Where a point of the original part lands in part <paramref name="k"/> (an environment zone's centre, a picture's letter; it
    /// may lie outside the map): <paramref name="vx"/> in columns with the odd rows' half step, <paramref name="vy"/> in rows.
    /// </summary>
    public (double X, double Y) TargetOf(int k, double vx, double vy)
    {
        if (AboutACell)
        {
            var (x, y) = Apply(ToPart(k), 2 * vx, vy);
            return (x / 2, y);
        }
        if (ExactTo(k) is { } m) return m.ApplyPoint(vx, vy);
        var (px, py) = PlaneTurn ? Spin(vx, vy * RowStep, PlaneSteps(k)) : Turn(vx, vy * RowStep, Steps(k));
        return (px, py / RowStep);
    }

    // a point of the plane (columns of the detailed grid, rows times √3/2) turned by quarter turns about the centre, in the plane
    // scaled so the map's half extents are equal; a quarter turn takes (u, v) to (−v, u), which takes quarter 0 to quarter 1
    (double X, double Y) Turn(double px, double py, int quarters)
    {
        double cx = Fit.C / 4.0, cy = Fit.D / 2.0 * RowStep;
        var (hx, hy) = HalfExtents;
        double u = (px - cx) / hx, v = (py - cy) / hy;
        for (int i = ((quarters % 4) + 4) % 4; i > 0; i--) (u, v) = (-v, u);
        return (cx + u * hx, cy + v * hy);
    }

    // the vertex nearest to a point of the plane
    static FinePos NearestVertex(double px, double py)
    {
        double rows = py / RowStep;
        FinePos best = default;
        double bestD = double.MaxValue;
        foreach (int y in new[] { (int)Math.Floor(rows), (int)Math.Floor(rows) + 1 })
        {
            int x = (int)Math.Round(px - 0.5 * (y & 1), MidpointRounding.AwayFromZero);
            double dx = x + 0.5 * (y & 1) - px, dy = (y - rows) * RowStep, d = dx * dx + dy * dy;
            if (d < bestD)
            {
                bestD = d;
                best = new FinePos(x, y);
            }
        }
        return best;
    }

    // the cell nearest to a point of the plane (its sample vertex nearest)
    static MapPos NearestCell(double px, double py)
    {
        double rows = py / RowStep / 4;
        MapPos best = default;
        double bestD = double.MaxValue;
        foreach (int cy in new[] { (int)Math.Floor(rows), (int)Math.Floor(rows) + 1 })
        {
            int cx = (int)Math.Round((px - 2 * (cy & 1)) / 4, MidpointRounding.AwayFromZero);
            double dx = 4 * cx + 2 * (cy & 1) - px, dy = (4 * cy - 4 * rows) * RowStep, d = dx * dx + dy * dy;
            if (d < bestD)
            {
                bestD = d;
                best = new MapPos(cx, cy);
            }
        }
        return best;
    }

    /// <summary>
    /// The copies' places as pairs of target and source (<see cref="MirrorCopy"/>), one per copy switched on, for a map of the
    /// plan's size with a vertex grid of <paramref name="vertexWidth"/> × <paramref name="vertexHeight"/>; a source outside the
    /// map is left out, so its target keeps what it has.
    /// </summary>
    public List<MirrorCopy> Make(int vertexWidth, int vertexHeight)
    {
        var copies = Copies.ToDictionary(k => k, k => new MirrorCopy
        {
            Part = k,
            InSource = c => PartOf(c) == Original,
            InTarget = c => PartOf(c) == k,
            Forward = c => TargetOf(k, c),
        });
        for (int y = 0; y < vertexHeight; y++)
            for (int x = 0; x < vertexWidth; x++)
            {
                var v = new FinePos(x, y);
                if (!copies.TryGetValue(PartOf(v), out var copy)) continue;
                var s = SourceOf(copy.Part, v);
                if (s.X >= 0 && s.Y >= 0 && s.X < vertexWidth && s.Y < vertexHeight) copy.Vertices.Add((v, s));
            }
        for (int y = 0; y < Height; y++)
            for (int x = 0; x < Width; x++)
            {
                var c = new MapPos(x, y);
                if (!copies.TryGetValue(PartOf(c), out var copy)) continue;
                var s = SourceOf(copy.Part, c);
                if (s.X >= 0 && s.Y >= 0 && s.X < Width && s.Y < Height) copy.Cells.Add((c, s));
            }
        return copies.Values.ToList();
    }

    /// <summary>
    /// The cells without a partner on this fit, on either side: the copies' cells that get no source (<see cref="WithoutPartner"/>)
    /// and the original's cells whose image lies outside the map (the tool panel's line).
    /// </summary>
    public int Unpartnered()
    {
        int n = Enumerable.Range(0, Parts).Where(k => k != Original).Sum(WithoutPartner);
        for (int y = 0; y < Height; y++)
            for (int x = 0; x < Width; x++)
            {
                var c = new MapPos(x, y);
                if (PartOf(c) != Original) continue;
                foreach (int k in Enumerable.Range(0, Parts).Where(k => k != Original))
                {
                    var t = TargetOf(k, c);
                    if (t.X < 0 || t.Y < 0 || t.X >= Width || t.Y >= Height)
                    {
                        n++;
                        break;
                    }
                }
            }
        return n;
    }

    /// <summary>
    /// The cells of a part that get no source on this fit (their source lies outside the map or is not a cell): what the tool
    /// panel's line counts and the tests check.
    /// </summary>
    public int WithoutPartner(int k)
    {
        int n = 0;
        var m = ExactTo(k);
        for (int y = 0; y < Height; y++)
            for (int x = 0; x < Width; x++)
            {
                var c = new MapPos(x, y);
                if (PartOf(c) != k) continue;
                if (m is { } map)
                {
                    var (hx, hy) = LatticeMap.Half(c);
                    var (sx, sy) = map.Invert(hx, hy);
                    if (!LatticeMap.IsCell(sx, sy)) { n++; continue; }
                }
                var s = SourceOf(k, c);
                if (s.X < 0 || s.Y < 0 || s.X >= Width || s.Y >= Height) n++;
            }
        return n;
    }
}
