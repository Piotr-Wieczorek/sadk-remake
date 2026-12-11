using Sadk.Engine;
using Sadk.Engine.Simulation;

namespace Core.MapEditor.Mirror;

/// <summary>
/// "Make the map fair" (docs/remake/map-editor.md §3.4): a preset laid on a map of a size (<see cref="MirrorFits"/>), the part
/// that is the original, and the copies switched on; which part every vertex and cell lies in, and where each copy's places come
/// from. The remake's own tool: the original editor has no mirror (map-editor-devtools.md §2.3; its copy only flips, DnG's editor
/// has the mirroring this follows, §3.4). Godot-free.
/// <para>
/// <b>The parts</b> are split by the fit's lines (half columns, <see cref="LatticeMap"/>): two halves (0 the one with the smaller
/// X or Y, 1 the other) or four quarters (<c>(X side) + 2·(Y side)</c>). A place on a line of a mirror is its own image and lies
/// in no part (−1); on the half turn's line it lies in the half its other coordinate points to, so the line is turned too; on a
/// line between quarters it lies on the original's side, so a copy across that line carries it.
/// </para>
/// <para>
/// <b>The tilted mirrors</b> (<see cref="MirrorFits.IsTilted"/>) are the lattice's own mirrors across lines through the fit's
/// centre <c>(C/2, D/2)</c>, a cell's sample vertex. About it (<c>a = X − C/2</c>, <c>b = Y − D/2</c>, half columns):
/// <list type="bullet">
/// <item>30° from upright (<see cref="MirrorPreset.Tilted30"/>, along direction 1 ↔ 4): <c>(a, b) → (−(a + 3b) / 2, (b − a) / 2)</c>,
/// the side <c>a + b</c> (part 0 left, part 1 right); it keeps direction 1 = <c>(4, −4)</c> and takes the west step
/// <c>(−8, 0)</c> to the south-east one <c>(4, 4)</c>, so a large building's four cells land on themselves.</item>
/// <item>60° from upright (<see cref="MirrorPreset.Tilted60"/>): <c>(a, b) → ((a − 3b) / 2, −(a + b) / 2)</c>, the side
/// <c>a + 3b</c> (part 0 bottom, part 1 top).</item>
/// <item>The line across it, 30° from upright leaning right: <c>(a, b) → ((3b − a) / 2, (a + b) / 2)</c>, the side
/// <c>b − a</c>; with the 60° line it makes <see cref="MirrorPreset.TiltedQuarters"/>' four parts, <c>(side across) + 2 · (side
/// of the 60° line)</c>: 0 bottom, 1 left, 2 right, 3 top.</item>
/// </list>
/// Each lands every vertex on a vertex and every cell on a cell [PROVEN by <c>MirrorTests</c>].
/// </para>
/// <para>
/// <b>The copies</b> are pulled: each place of a copy's part takes the values of its source in the original part. Where the fit
/// is a map of the lattice (<see cref="ExactTo"/>, and the tilted mirror's own) the source is the inverse map's; the quarters turned by 90° take the nearest vertex and cell to
/// the place turned back about the centre, in the plane scaled so the map's half extents are equal (a map whose cells span a
/// square in the plane is turned exactly, any other stretched to fit its quarters).
/// </para>
/// </summary>
[ModApi(Since = "0.3")]
public sealed class MirrorPlan
{
    static readonly double RowStep = Math.Sqrt(3) / 2;

    /// <param name="width">the map's width in cells</param>
    /// <param name="height">the map's height in cells</param>
    /// <param name="preset">the preset</param>
    /// <param name="centre">the cell the lines go through (docs/remake/map-editor.md §3.4, "Centre"); null: the preset's ways
    /// about the map's middle (<see cref="MirrorFits.Of"/>)</param>
    public MirrorPlan(int width, int height, MirrorPreset preset, MapPos? centre = null)
    {
        Width = width;
        Height = height;
        Preset = preset;
        Centre = centre;
        Fit = centre is { } c ? MirrorFits.At(preset, c) : MirrorFits.Of(preset, width, height)[0];
        // the half turn's line splits the longer side of the map in the plane, so its halves are the squarer ones
        Across = height * 4 * RowStep > width * 4;
    }

    /// <summary>The map's width in cells.</summary>
    public int Width { get; }

    /// <summary>The map's height in cells.</summary>
    public int Height { get; }

    /// <summary>The preset.</summary>
    public MirrorPreset Preset { get; }

    /// <summary>The cell the lines go through, or null for the preset's ways about the map's middle.</summary>
    public MapPos? Centre { get; }

    /// <summary>The way the preset lies on the lattice (one of <see cref="MirrorFits.Of"/>).</summary>
    public MirrorFit Fit { get; set; }

    /// <summary>
    /// The half turn's line runs across the map between its low and its high rows (true) or between its left and its right half
    /// (false). At first the line that splits the map's longer side.
    /// </summary>
    public bool Across { get; set; }

    /// <summary>The part that is the original (a click on it in the map view chooses it).</summary>
    public int Original { get; set; }

    /// <summary>Whether the copy into each part is made (the original's index unused); all on at first.</summary>
    public bool[] Targets { get; } = [true, true, true, true];

    /// <summary>The number of parts: 2 or 4.</summary>
    public int Parts => MirrorFits.Players(Preset);

    /// <summary>The parts that get a copy: every part but the original that is switched on.</summary>
    public IEnumerable<int> Copies => Enumerable.Range(0, Parts).Where(k => k != Original && Targets[k]);

    /// <summary>The part a place in half columns lies in, or −1 for a place on a mirror's line.</summary>
    public int PartOf(int x, int y)
    {
        int sx = Math.Sign(2 * x - Fit.C), sy = Math.Sign(2 * y - Fit.D);
        static int Side(int s) => s < 0 ? 0 : 1;
        switch (Preset)
        {
            case MirrorPreset.Tilted30 or MirrorPreset.Tilted60:
                int st = Math.Sign(SideOf(Preset == MirrorPreset.Tilted30 ? Tilt.Steep : Tilt.Flat, x, y));
                return st == 0 ? -1 : Side(st);
            case MirrorPreset.TiltedQuarters:
                int sf = Math.Sign(SideOf(Tilt.Flat, x, y)), sc = Math.Sign(SideOf(Tilt.Across, x, y));
                return (sc == 0 ? Original & 1 : Side(sc)) + 2 * (sf == 0 ? Original >> 1 : Side(sf));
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
    /// A part's box in half columns, between the fit's lines and the vertex grid's edges (what the map view and the minimap draw).
    /// </summary>
    public (double X0, double Y0, double X1, double Y1) Bounds(int part)
    {
        double w = 8.0 * Width, h = 4.0 * Height, cx = Fit.C / 2.0, cy = Fit.D / 2.0;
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
    /// A part's outline in half columns, a convex polygon (what the map view and the minimap draw): its box
    /// (<see cref="Bounds"/>), or for the tilted mirror the vertex grid's box cut by the line.
    /// </summary>
    public IReadOnlyList<(double X, double Y)> Outline(int part)
    {
        if (!MirrorFits.IsTilted(Preset))
        {
            var (x0, y0, x1, y1) = Bounds(part);
            return [(x0, y0), (x1, y0), (x1, y1), (x0, y1)];
        }
        double w = 8.0 * Width, h = 4.0 * Height;
        List<(double X, double Y)> points = [(0, 0), (w, 0), (w, h), (0, h)];
        // the box cut by each line, keeping the part's side
        double Keep(Tilt line, bool high, (double X, double Y) p) => SideOf(line, p.X, p.Y) * (high ? 1 : -1);
        switch (Preset)
        {
            case MirrorPreset.Tilted30: return Clip(points, p => Keep(Tilt.Steep, part == 1, p));
            case MirrorPreset.Tilted60: return Clip(points, p => Keep(Tilt.Flat, part == 1, p));
            default:
                points = Clip(points, p => Keep(Tilt.Flat, (part >> 1) == 1, p));
                return Clip(points, p => Keep(Tilt.Across, (part & 1) == 1, p));
        }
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
    /// The map from the original part onto part <paramref name="k"/> when it is a map of the lattice (null for the quarters turned
    /// by 90°, which are resampled).
    /// </summary>
    public LatticeMap? ExactTo(int k)
    {
        var f = Fit;
        LatticeMap Mirror(bool flipX, bool flipY) =>
            new(flipX ? -1 : 1, (flipX ? f.C : 0) + (flipY ? f.T : 0), flipY ? -1 : 1, flipY ? f.D : 0);
        switch (Preset)
        {
            case MirrorPreset.LeftRight: return Mirror(true, false);
            case MirrorPreset.TopBottom: return Mirror(false, true);
            case MirrorPreset.HalfTurn: return new LatticeMap(-1, f.C, -1, f.D);
            case MirrorPreset.Tilted30 or MirrorPreset.Tilted60 or MirrorPreset.TiltedQuarters: return null;
            case MirrorPreset.QuartersMirrored: return Mirror((k & 1) != (Original & 1), (k >> 1) != (Original >> 1));
            default: return Steps(k) == 2 ? new LatticeMap(-1, f.C, -1, f.D) : null;
        }
    }

    // the tilted lines (the class's list): 30° from upright along direction 1 ↔ 4, 60° from upright, and the line across that
    enum Tilt { Steep, Flat, Across }

    // a place's side of a tilted line through the fit's centre, in half columns: below 0 the low part, above it the high one
    double SideOf(Tilt line, double x, double y)
    {
        double a = x - Fit.C / 2.0, b = y - Fit.D / 2.0;
        return line switch { Tilt.Steep => a + b, Tilt.Flat => a + 3 * b, _ => b - a };
    }

    // a place mirrored across a tilted line through the fit's centre, in half columns
    (double X, double Y) Mirror(Tilt line, double x, double y)
    {
        double cx = Fit.C / 2.0, cy = Fit.D / 2.0, a = x - cx, b = y - cy;
        var (ma, mb) = line switch
        {
            Tilt.Steep => (-(a + 3 * b) / 2, (b - a) / 2),
            Tilt.Flat => ((a - 3 * b) / 2, -(a + b) / 2),
            _ => ((3 * b - a) / 2, (a + b) / 2),
        };
        return (cx + ma, cy + mb);
    }

    // the map between the original part and part k of a tilted preset (its own inverse): the mirror across each line the two
    // parts lie on different sides of
    (double X, double Y) TiltedPoint(int k, double x, double y)
    {
        switch (Preset)
        {
            case MirrorPreset.Tilted30: return Mirror(Tilt.Steep, x, y);
            case MirrorPreset.Tilted60: return Mirror(Tilt.Flat, x, y);
            default:
                if ((k >> 1) != (Original >> 1)) (x, y) = Mirror(Tilt.Flat, x, y);
                if ((k & 1) != (Original & 1)) (x, y) = Mirror(Tilt.Across, x, y);
                return (x, y);
        }
    }

    // TiltedPoint on a place of the lattice: every vertex lands on a vertex, so the result is whole
    (int X, int Y) Tilted(int k, (int X, int Y) p)
    {
        var (x, y) = TiltedPoint(k, p.X, p.Y);
        return ((int)Math.Round(x), (int)Math.Round(y));
    }

    MapPos TiltedCell(int k, MapPos c)
    {
        var (x, y) = Tilted(k, LatticeMap.Half(c));
        return LatticeMap.Cell(x, y);
    }

    // quarter turns from the original to part k around the centre: the quarters in the order 0, 1, 3, 2 (low X and Y, high X, both
    // high, high Y)
    int Steps(int k)
    {
        static int Around(int q) => q switch { 0 => 0, 1 => 1, 3 => 2, _ => 3 };
        return (Around(k) - Around(Original) + 4) % 4;
    }

    /// <summary>
    /// Where a vertex of part <paramref name="k"/> takes its values from (it may lie outside the map).
    /// </summary>
    public FinePos SourceOf(int k, FinePos target)
    {
        if (MirrorFits.IsTilted(Preset))
        {
            var (tx, ty) = Tilted(k, LatticeMap.Half(target));
            return LatticeMap.Vertex(tx, ty);
        }
        if (ExactTo(k) is { } m) return m.Invert(target);
        var (x, y) = LatticeMap.Half(target);
        var (px, py) = Turn(x / 2.0, y * RowStep, -Steps(k));
        return NearestVertex(px, py);
    }

    /// <summary>
    /// Where a cell of part <paramref name="k"/> takes its values from (it may lie outside the map).
    /// </summary>
    public MapPos SourceOf(int k, MapPos target)
    {
        if (MirrorFits.IsTilted(Preset)) return TiltedCell(k, target);
        if (ExactTo(k) is { } m) return m.Invert(target);
        var (x, y) = LatticeMap.Half(target);
        var (px, py) = Turn(x / 2.0, y * RowStep, -Steps(k));
        return NearestCell(px, py);
    }

    /// <summary>
    /// Where a cell of the original part lands in part <paramref name="k"/> (it may lie outside the map): the objects' places.
    /// </summary>
    public MapPos TargetOf(int k, MapPos source)
    {
        if (MirrorFits.IsTilted(Preset)) return TiltedCell(k, source);
        if (ExactTo(k) is { } m) return m.Apply(source);
        var (x, y) = LatticeMap.Half(source);
        var (px, py) = Turn(x / 2.0, y * RowStep, Steps(k));
        return NearestCell(px, py);
    }

    /// <summary>
    /// Where a point of the original part lands in part <paramref name="k"/> (an environment zone's centre; it may lie outside
    /// the map): <paramref name="vx"/> in columns with the odd rows' half step, <paramref name="vy"/> in rows.
    /// </summary>
    public (double X, double Y) TargetOf(int k, double vx, double vy)
    {
        if (MirrorFits.IsTilted(Preset))
        {
            var (x, y) = TiltedPoint(k, 2 * vx, vy);
            return (x / 2, y);
        }
        if (ExactTo(k) is { } m) return m.ApplyPoint(vx, vy);
        var (px, py) = Turn(vx, vy * RowStep, Steps(k));
        return (px, py / RowStep);
    }

    // a point of the plane (columns of the detailed grid, rows times √3/2) turned by quarter turns about the centre, in the plane
    // scaled so the map's half extents are equal; a quarter turn takes (u, v) to (−v, u), which takes quarter 0 to quarter 1
    (double X, double Y) Turn(double px, double py, int quarters)
    {
        double cx = Fit.C / 4.0, cy = Fit.D / 2.0 * RowStep;
        double hx = Math.Max(2 * Width - 1, 1), hy = Math.Max((2 * Height - 2) * RowStep, 1);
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
