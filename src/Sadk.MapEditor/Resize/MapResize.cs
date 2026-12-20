using System.Text;
using System.Text.RegularExpressions;
using Core.Game.Editing;
using Core.Game.Entities;
using Core.Game.Map;
using Core.MapEditor.Objects;
using Core.MapEditor.Shaping;
using Sadk.Engine;
using Sadk.Engine.Content;
using Sadk.Engine.Registry;
using Sadk.Engine.Simulation;
using Sadk.Engine.Text;
using Sadk.Formats.Map;

namespace Core.MapEditor.Resize;

/// <summary>
/// What a resize could not carry over, or warns about (map-editor.md §3.5): what it is (<see cref="Kind"/>: <c>start</c>,
/// <c>building</c>, <c>ship</c>, <c>goodschest</c>, <c>harbour</c>, <c>route</c>, <c>point</c>, <c>chest</c>, <c>objects</c>, <c>resources</c>, <c>section</c>, <c>script</c>), the
/// text, and the cell on the old map it concerns, when there is one.
/// </summary>
[ModApi(Since = "0.3")]
public sealed record ResizeNote(string Kind, string Text, MapPos? Cell = null);

/// <summary>
/// A resize made: the session of the new world and what it could not carry over (start positions first).
/// </summary>
[ModApi(Since = "0.3")]
public sealed record ResizeOutcome(EditorSession Session, IReadOnlyList<ResizeNote> Notes);

/// <summary>
/// Resize map (docs/remake/map-editor.md §3.5), without the screen: the open map built again as a world of the new size, the old
/// map's content carried over. The original has no resize (DnG's editor has one, map-editor.md §3.5); this is the remake's own
/// tool, built on the original's placement rules that set-up mode ports.
/// <list type="number">
/// <item>The old world's map part (<see cref="EditorWorlds.ExportMap"/>) is the source.</item>
/// <item>The new map's grids: placed freely, every vertex and cell moved exactly (<see cref="ResizePlan.VertexOffset"/>), the added
/// land of the chosen pattern and height, its height blended from the old map's edge over <see cref="ResizePlan.Blend"/> cells by
/// a smoothstep; stretched, the heights sampled on the old vertex lattice by a cubic (Catmull–Rom) kernel clamped to the four
/// nearest heights (so no new peaks or pits), each cell the pattern of the old cell nearest to its scaled centre.</item>
/// <item>The world of the new size is built from it as every map is (<see cref="EditorSession.Open"/>), with the derived data
/// computed as for a new map (the pattern bits <c>MapModifier_RefreshPatternBitsAll</c> S 00673050, the water, shore and cliff
/// bits and the construction flags <c>RefreshWaterAndCliffsAll</c> S 00672f30, the continents).</item>
/// <item>Everything on the map is put down through set-up mode with the game's rules (<see cref="MapEditing"/>): ground
/// resources as they lay (stretched, where the cell is water or mining ground as the old one was; not the editor tool's
/// <c>CanHoldResourceAtCell</c> S 00674210, which refuses the fish the shipped maps keep away from the shore), harbours (<c>CanPlaceHarborAt</c>
/// S 0052eda0) and their routes, deposits (<c>CanPlaceDepositAt</c> S 0052eb10), caves (<c>Map_IsCellFreeForSpawn</c>
/// S 0052e4e0), animals (<c>Map_IsCellWalkable</c> S 0052df20), ambient sounds (<c>Ambients::FindAt</c> S 00536590), doodads
/// (the doodad tool's rule, S 00604dd0 mode 8), the start positions in their order, and the map info's chest positions; a
/// stretched object that cannot stand on its scaled place takes the nearest place where it can. Placed freely, an object goes
/// back where it lay without the editor tools' tests (only the harbours and routes keep theirs): the shipped maps keep deposits
/// on the shore and fish away from it, which the tools would refuse, and a resize does not take away what the map's author
/// put there.</item>
/// <item>The map's sections move with it, each by its owner (<see cref="World.MoveSections"/>: the named points, a mod's layer);
/// one whose mod is not loaded is kept as it is and noted. The buildings, ships and chests are placed again instead, by their
/// sections (<see cref="ObjectSection.Carry"/>), by their rules, for the numbers their players have on the new map; so is every
/// kind of the map's content (<see cref="MapContentKind.Carry"/>), and each part of the editor's file beside the map moves with it
/// (<see cref="SidecarPart.Move"/>: the drawn cliffs).</item>
/// </list>
/// What the map file keeps beside these (the map info, the slots, the starting goods and sacrifices, the id counter) is taken
/// over as it was. The environment goes along when the history moves to the new session, its zones moved and scaled with the map
/// (<see cref="ResizeStep.Commit"/>, <see cref="ResizeStep.ZoneMap"/>).
/// </summary>
[ModApi(Since = "0.3")]
public static partial class MapResize
{
    /// <summary>
    /// How far a stretched start position looks for a cell where it fits (cells).
    /// </summary>
    public static int StartSearch { get; set; } = 6;

    /// <summary>
    /// The cliffs drawn on the old map (<see cref="CliffMarks"/>, Cliff mode) moved onto the new one, with their switches: an edge
    /// of the new map is marked when the centres of its two cells, taken back onto the old map (<see cref="ResizePlan.ToOld"/>),
    /// lie in two old cells a marked edge parts (the walk from one to the other, a step at a time towards it, crosses one).
    /// Placed freely, that is the marks moved whole (the odd rows' half cell too); stretched, a drawn wall stays closed, as thick
    /// as one edge. A cell whose centre falls outside the old map (added land) parts nothing.
    /// </summary>
    public static void MoveCliffs(CliffMarks old, ResizePlan plan, CliffMarks into)
    {
        into.CliffsStop = old.CliffsStop;
        into.CoastIsCliff = old.CoastIsCliff;
        if (old.Count == 0) return;
        var back = new MapPos?[plan.Width * plan.Height];
        for (int y = 0; y < plan.Height; y++)
            for (int x = 0; x < plan.Width; x++)
                back[y * plan.Width + x] = OldCell(plan, new MapPos(x, y));
        for (int y = 0; y < plan.Height; y++)
            for (int x = 0; x < plan.Width; x++)
            {
                var c = new MapPos(x, y);
                if (back[y * plan.Width + x] is not { } a) continue;
                for (int dir = 0; dir < 3; dir++)
                {
                    var n = HexGrid.Step(c, dir);
                    if (plan.InNew(n) && back[n.Y * plan.Width + n.X] is { } b && a != b && Parted(old, a, b)) into.Set(c, dir, true);
                }
            }
    }

    // the old cell under a new cell's centre, or none when the centre lies outside the old map
    static MapPos? OldCell(ResizePlan plan, MapPos c)
    {
        var (gx, gy) = plan.ToOld(4 * c.X + 2 * (c.Y & 1), 4 * c.Y);
        var o = ResizePlan.NearestCell(gx, gy, plan.OldWidth, plan.OldHeight);
        double dx = gx - (4 * o.X + 2 * (o.Y & 1)), dy = (gy - 4 * o.Y) * ResizePlan.RowStep;
        // within the hexagon's corners (4 / √3 from its centre, in the lattice's x units)
        return dx * dx + dy * dy <= 16.0 / 3 + 1e-6 ? o : null;
    }

    // whether a marked edge lies on the way from one old cell to another, a step at a time towards it
    static bool Parted(CliffMarks old, MapPos a, MapPos b)
    {
        var at = a;
        while (at != b)
        {
            int best = 0, bestD = int.MaxValue;
            for (int dir = 0; dir < 6; dir++)
                if (HexGrid.Distance(HexGrid.Step(at, dir), b) is var d && d < bestD)
                {
                    bestD = d;
                    best = dir;
                }
            if (old.IsMarked(at, best)) return true;
            at = HexGrid.Step(at, best);
        }
        return false;
    }

    /// <summary>
    /// Resizes the open map: a new session of the new size with the old one's name, package and format (its history its own
    /// until <see cref="ResizeStep.Commit"/> hands it the old one's), and the notes of what was left out. The old session is not
    /// changed.
    /// </summary>
    public static ResizeOutcome Run(EditorSession from, ResizePlan plan, SimulationCatalog catalog, Registry registry)
    {
        if (plan.Width < 1 || plan.Height < 1) throw new ArgumentOutOfRangeException(nameof(plan), "a map needs at least one cell");
        if (from.Edit.Open is not null) throw new InvalidOperationException($"an edit is open ({from.Edit.Open.Name})");
        var old = EditorWorlds.ExportMap(from.World, from.Opened);
        if (old.Width != plan.OldWidth || old.Height != plan.OldHeight)
            throw new ArgumentException($"the plan is for a map of {plan.OldWidth} × {plan.OldHeight}, the map has {old.Width} × {old.Height}");
        var notes = new List<ResizeNote>();
        var map = Grids(old, plan, registry);
        map.Sections.PutAll(from.World.MoveSections(old.Sections, new PlanMove(plan)));
        KeepUnknownPlaced(map, registry);
        foreach (var s in from.World.KeptSections)
            notes.Add(new ResizeNote("section", F("!core.mapeditor.resize.note.section", s.Id, s.Owner.Length > 0 ? s.Owner : "?")));
        var session = EditorSession.Open(catalog, registry, from.Loaded with { Map = map });
        var edit = session.Edit;
        edit.Bits.RefreshPatternBitsAll();
        edit.Bits.RefreshWaterAndCliffsAll();
        edit.Map.RebuildContinents();
        var carry = new MapCarry(from, old, plan, edit, registry, notes);
        edit.Begin("!core.mapeditor.resize.title");
        try
        {
            carry.Objects();
            // placed freely the doodads go down in an edit of their own, after the deposits' bracket closed: its close takes off
            // the doodads a new deposit obstructs (DoodadSystem.RemoveObstructedAll, as the original's paste S 00602780), and
            // the map had them side by side; stretched they share the bracket, so a deposit's new place takes off what it covers
            if (!plan.Stretch)
            {
                edit.End();
                edit.Begin("!core.mapeditor.resize.title");
            }
            carry.Rest();
        }
        finally { edit.End(); }
        edit.Map.RebuildContinents();
        session.Follow(from);
        foreach (var part in MapEditorParts.Sidecar.All()) part.Move?.Invoke(from, plan, session);
        foreach (var p in from.Edit.Points.All)
            if (!plan.InNew(plan.CellToNew(p.Cell))) notes.Add(new ResizeNote("point", F("!core.mapeditor.resize.note.point", p.Name), p.Cell));
        notes.AddRange(ScriptNotes(from.Loaded, from.Scripts));
        return new ResizeOutcome(session, Order(notes));
    }

    // the plan as the sections' owners ask it (IMapSectionSource.MoveSection)
    sealed class PlanMove(ResizePlan plan) : IMapMove
    {
        public int Width => plan.Width;
        public int Height => plan.Height;
        public MapPos? Cell(MapPos cell) => plan.CellToNew(cell) is var c && plan.InNew(c) ? c : null;
        public FinePos? Vertex(FinePos vertex) =>
            plan.VertexToNew(vertex) is var v && v.X >= 0 && v.Y >= 0 && v.X < plan.VertexWidth && v.Y < plan.VertexHeight ? v : null;

        // a grid moved with the map (a declared grid layer) as the map's patterns and heights are: placed freely the cell or vertex
        // it came from, stretched the old one nearest to its scaled place
        public MapPos? SourceCell(MapPos cell) => plan.CellToOld(cell);

        public FinePos? SourceVertex(FinePos vertex)
        {
            int ow = 4 * plan.OldWidth + 1, oh = 4 * plan.OldHeight + 1;
            if (plan.Stretch)
            {
                var (gx, gy) = ResizePlan.Lattice(vertex);
                var (fx, fy) = plan.Factor;
                return ResizePlan.NearestVertex(gx * fx, gy * fy, ow, oh);
            }
            var v = plan.VertexToOld(vertex);
            return v.X >= 0 && v.Y >= 0 && v.X < ow && v.Y < oh ? v : null;
        }
    }

    static readonly string[] KindOrder = ["start", "building", "ship", "goodschest", "harbour", "route", "point", "chest", "objects", "resources", "section", "script"];

    static List<ResizeNote> Order(List<ResizeNote> notes) =>
        notes.Select((n, i) => (n, i)).OrderBy(x => Array.IndexOf(KindOrder, x.n.Kind) is var k and >= 0 ? k : KindOrder.Length)
            .ThenBy(x => x.i).Select(x => x.n).ToList();

    // ── What is cut, before Apply ────────────────────────────────────────────────────────────────────────────────────

    /// <summary>
    /// Placed freely: what the new edge cuts off (map-editor.md §3.5, listed before Apply, start positions first): the start
    /// positions, the sections' objects (<see cref="ObjectSection.Cut"/>: the buildings, ships and chests), harbours, routes, named
    /// points and chest positions outside the new map one by one, the other objects counted by kind (<see cref="MapContentKind"/>:
    /// core.mapeditor's five in one note, a mod's in one each). Nothing for a stretch, which cuts nothing.
    /// </summary>
    public static IReadOnlyList<ResizeNote> Cut(S2mMap old, IReadOnlyList<MapPoint> points, ResizePlan plan, Registry? registry = null)
    {
        var notes = new List<ResizeNote>();
        if (plan.Stretch) return notes;
        bool Out(Cell c) => !plan.InNew(plan.CellToNew(new MapPos(c.X, c.Y)));
        for (int i = 0; i < old.Info.StartPositions.Count; i++)
            if (Out(old.Info.StartPositions[i]))
                notes.Add(new ResizeNote("start", F("!core.mapeditor.resize.note.startcut", i + 1), Pos(old.Info.StartPositions[i])));
        foreach (var section in ObjectParts.Sections.All()) notes.AddRange(section.Cut(old, plan, registry));
        var cutHarbours = new HashSet<long>();
        foreach (var h in old.Harbors)
            if (Out(h.Cell))
            {
                if (h.Id is { } id) cutHarbours.Add(id);
                notes.Add(new ResizeNote("harbour", F("!core.mapeditor.resize.note.harbourcut", h.Cell.X, h.Cell.Y), Pos(h.Cell)));
            }
        foreach (var r in old.Routes)
            if (r.Path.Any(Out) || (r.HarborA is { } a && cutHarbours.Contains(a)) || (r.HarborB is { } b && cutHarbours.Contains(b)))
                notes.Add(new ResizeNote("route", F("!core.mapeditor.resize.note.routecut", r.Path.Count), r.Path.Count > 0 ? Pos(r.Path[0]) : null));
        foreach (var p in points)
            if (Out(new Cell(p.Cell.X, p.Cell.Y)))
                notes.Add(new ResizeNote("point", F("!core.mapeditor.resize.note.point", p.Name), p.Cell));
        foreach (var c in old.Info.ChestPositions)
            if (Out(c)) notes.Add(new ResizeNote("chest", F("!core.mapeditor.resize.note.chestcut", c.X, c.Y), Pos(c)));
        // core.mapeditor's five kinds in one note, each other kind with a count in a note of its own
        string[] five = [MapContentKinds.Deposits, MapContentKinds.Doodads, MapContentKinds.Animals, MapContentKinds.Spawns, MapContentKinds.Ambients];
        var counts = MapContentKinds.All().Select(k => (k.Id, k.Name, Count: CutOf(k, old, plan))).ToList();
        int[] core = five.Select(id => counts.FirstOrDefault(c => c.Id == id).Count).ToArray();
        if (core.Sum() > 0)
            notes.Add(new ResizeNote("objects", F("!core.mapeditor.resize.note.objectscut", core.Cast<object>().ToArray())));
        foreach (var (id, name, count) in counts)
            if (count > 0 && !five.Contains(id)) notes.Add(new ResizeNote("objects", F("!core.mapeditor.resize.note.kindcut", count, name)));
        return notes;
    }

    // how many objects of a kind the new edge cuts off; the cells' patterns and resources and the harbours (listed one by one) are
    // not counted
    static int CutOf(MapContentKind kind, S2mMap old, ResizePlan plan)
    {
        if (kind.Carries is false) return 0;
        int n = 0;
        foreach (var o in kind.Objects(old))
            if (kind.OnVertices ? !InVertices(plan, plan.VertexToNew(o.Vertex)) : !plan.InNew(plan.CellToNew(o.Cell))) n++;
        return n;
    }

    static bool InVertices(ResizePlan plan, FinePos v) => v.X >= 0 && v.Y >= 0 && v.X < plan.VertexWidth && v.Y < plan.VertexHeight;

    static MapPos Pos(Cell c) => new(c.X, c.Y);

    internal static string F(string key, params object[] args) => string.Format(Locale.Fetch(key), args);

    // ── Map scripts ──────────────────────────────────────────────────────────────────────────────────────────────────

    // two whole numbers side by side ({55, 17}, f(49, 18)) or a name ending in x or y given a number (PlayerPosX = 49, x = 84)
    static readonly Regex Coordinates = new(@"(?<![\w.])-?\d+\s*,\s*-?\d+(?![\w.])|\b\w*[xXyY]\s*=\s*-?\d+(?![\w.])", RegexOptions.CultureInvariant);

    // new MapPos(55, 17), MapPos at = new(55, 17)
    static readonly Regex Cells = new(@"\bMapPos\b.*\(\s*\d+\s*,\s*\d+\s*\)", RegexOptions.CultureInvariant);

    /// <summary>
    /// The warning about a map script that names cells by their coordinates (map-editor.md §3.5): the resize cannot rewrite them.
    /// A line counts when, outside a comment, it holds two whole numbers side by side or a name ending in x or y given a whole
    /// number [inferred: how the shipped scripts write places, e.g. <c>ShipDockPos = {{55,17}}</c>, <c>PlayerPosX = 49</c>,
    /// <c>cutscene.addPosition(…)</c>]; in a C# script (<paramref name="code"/>) one that makes a cell of two whole numbers; the note names how many lines and the first file and line. Named points move with the map.
    /// </summary>
    public static IEnumerable<ResizeNote> ScriptNotes(LoadedMap map, IReadOnlyList<MapScriptFile>? code = null)
    {
        var files = new List<MapScriptFile>();
        if (map.Script is { } s) files.Add(s);
        files.AddRange(map.ScriptFiles);
        files.AddRange(code ?? map.CodeFiles);
        int count = 0;
        string? first = null;
        foreach (var f in files)
        {
            bool csharp = f.Name.EndsWith(".cs", StringComparison.OrdinalIgnoreCase);
            var lines = Encoding.Latin1.GetString(f.Code).Split('\n');
            for (int i = 0; i < lines.Length; i++)
            {
                var line = lines[i];
                int comment = line.IndexOf(csharp ? "//" : "--", StringComparison.Ordinal);
                if (comment >= 0) line = line[..comment];
                if (!(csharp ? Cells : Coordinates).IsMatch(line)) continue;
                count++;
                first ??= $"{f.Name}:{i + 1}";
            }
        }
        if (count > 0) yield return new ResizeNote("script", F("!core.mapeditor.resize.note.script", count, first!));
    }

    // ── The grids ────────────────────────────────────────────────────────────────────────────────────────────────────

    // the new map: the old one's scalar fields and map info, the heights and patterns of the plan, no ground resources and no
    // objects yet (they are put down through set-up mode once the bits are derived), no bits
    static S2mMap Grids(S2mMap old, ResizePlan plan, Registry registry)
    {
        int w = plan.Width, h = plan.Height, cells = w * h, vw = plan.VertexWidth, vh = plan.VertexHeight;
        var m = new S2mMap
        {
            GameFileVersion = old.GameFileVersion,
            Info = old.Info,
            UidCounter = old.UidCounter,
            Running = old.Running,
            FrameDelta = old.FrameDelta,
            NextTickTime = old.NextTickTime,
            AccumulatedTime = old.AccumulatedTime,
            TickCounter = old.TickCounter,
            Width = w,
            Height = h,
            MinHeight = old.MinHeight,
            VertexWidth = vw,
            VertexHeight = vh,
            Heights = new int[vw * vh],
            Patterns = new int[cells],
            GridStates = new uint[cells],
            GroundResources = Enumerable.Repeat(new GroundResource(0, -1), cells).ToArray(),
            Territory = Enumerable.Repeat(-1, cells).ToArray(),
            Exploration = Enumerable.Range(0, 8).Select(_ => new byte[cells]).ToArray(),
            Continent = Enumerable.Repeat(-1, cells).ToArray(),
            ResourcesVersion = old.ResourcesVersion,
            MapTreeType = old.MapTreeType,
        };
        // the map info's places are the carry-over's: the start positions through set-up mode, the chests here
        var info = m.Info = CopyInfo(old.Info);
        info.Width = w;
        info.Height = h;
        info.StartPositions.Clear();
        info.ChestPositions.Clear();
        foreach (var c in old.Info.ChestPositions)
        {
            var at = plan.CellToNew(new MapPos(c.X, c.Y));
            if (plan.InNew(at) && !info.ChestPositions.Contains(new Cell(at.X, at.Y))) info.ChestPositions.Add(new Cell(at.X, at.Y));
        }
        if (plan.Stretch) StretchGrids(old, plan, m);
        else PlaceGrids(old, plan, m, registry);
        return m;
    }

    static MapInfo CopyInfo(MapInfo a)
    {
        var b = new MapInfo
        {
            Name = a.Name, Width = a.Width, Height = a.Height, PlayerController = (int[])a.PlayerController.Clone(),
            Players = ((int, int, int, int)[])a.Players.Clone(), WinCondition = a.WinCondition, WaterPreset = a.WaterPreset, MapType = a.MapType,
            GuidValid = a.GuidValid, Guid = (byte[])a.Guid.Clone(), NetworkGame = a.NetworkGame, PlayerNames = (string[])a.PlayerNames.Clone(),
            SaveGeneration = a.SaveGeneration,
        };
        b.StartPositions.AddRange(a.StartPositions);
        b.ChestPositions.AddRange(a.ChestPositions);
        foreach (var (k, v) in a.InitialGoods) b.InitialGoods[k] = v.ToList();
        foreach (var (k, v) in a.Sacrifices) b.Sacrifices[k] = v.ToList();
        return b;
    }

    static void PlaceGrids(S2mMap old, ResizePlan plan, S2mMap m, Registry registry)
    {
        int fill = plan.FillPattern >= 0 ? plan.FillPattern : NewMaps.Grounds(registry) is { Count: > 0 } g ? g[0].Id : 0;
        int ovw = old.VertexWidth, ovh = old.VertexHeight;
        double blend = Math.Max(0, plan.Blend) * 4.0;
        for (int vy = 0; vy < m.VertexHeight; vy++)
            for (int vx = 0; vx < m.VertexWidth; vx++)
            {
                var v = plan.VertexToOld(new FinePos(vx, vy));
                int height;
                if (v.X >= 0 && v.Y >= 0 && v.X < ovw && v.Y < ovh) height = old.Heights[v.Y * ovw + v.X];
                else
                {
                    // the added land: from the old map's nearest edge vertex to the fill height, a smoothstep over the blend
                    var e = new FinePos(Math.Clamp(v.X, 0, ovw - 1), Math.Clamp(v.Y, 0, ovh - 1));
                    var (ax, ay) = ResizePlan.Lattice(v);
                    var (bx, by) = ResizePlan.Lattice(e);
                    double d = Math.Sqrt((ax - bx) * (ax - bx) + (ay - by) * (ay - by) * ResizePlan.RowStep * ResizePlan.RowStep);
                    double t = blend <= 0 ? 1 : Math.Min(1, d / blend);
                    double s = t * t * (3 - 2 * t);
                    int edge = old.Heights[e.Y * ovw + e.X];
                    height = (int)Math.Round(edge + (plan.FillHeight - edge) * s, MidpointRounding.AwayFromZero);
                }
                m.Heights[vy * m.VertexWidth + vx] = height;
            }
        for (int y = 0; y < m.Height; y++)
            for (int x = 0; x < m.Width; x++)
                m.Patterns[y * m.Width + x] = plan.CellToOld(new MapPos(x, y)) is { } o ? old.Patterns[o.Y * old.Width + o.X] : fill;
    }

    static void StretchGrids(S2mMap old, ResizePlan plan, S2mMap m)
    {
        var (fx, fy) = plan.Factor;
        double scale = plan.ScaleHeights ? Math.Sqrt(1 / (fx * fy)) : 1;
        int level = old.MinHeight;
        for (int vy = 0; vy < m.VertexHeight; vy++)
            for (int vx = 0; vx < m.VertexWidth; vx++)
            {
                var (gx, gy) = ResizePlan.Lattice(new FinePos(vx, vy));
                double h = SampleHeight(old.Heights, old.VertexWidth, old.VertexHeight, gx * fx, gy * fy);
                if (plan.ScaleHeights) h = level + (h - level) * scale;
                m.Heights[vy * m.VertexWidth + vx] = (int)Math.Round(h, MidpointRounding.AwayFromZero);
            }
        for (int y = 0; y < m.Height; y++)
            for (int x = 0; x < m.Width; x++)
            {
                var o = plan.CellToOld(new MapPos(x, y))!.Value;
                m.Patterns[y * m.Width + x] = old.Patterns[o.Y * old.Width + o.X];
            }
    }

    /// <summary>
    /// The height at a lattice position of a vertex grid: a Catmull–Rom spline along the four nearest rows (each row's own
    /// half-step offset taken into account), then across them, clamped to the lowest and highest of the four nearest heights so
    /// a resample makes no peak or pit the map did not have. The grid's edge repeats outwards.
    /// </summary>
    public static double SampleHeight(int[] heights, int vw, int vh, double gx, double gy)
    {
        int r1 = (int)Math.Floor(gy);
        double t = gy - r1;
        Span<double> rows = stackalloc double[4];
        double lo = double.MaxValue, hi = double.MinValue;
        for (int k = 0; k < 4; k++)
        {
            int r = Math.Clamp(r1 - 1 + k, 0, vh - 1);
            double u = gx - 0.5 * (r & 1);
            int i1 = (int)Math.Floor(u);
            double s = u - i1;
            double At(int i) => heights[r * vw + Math.Clamp(i, 0, vw - 1)];
            double p1 = At(i1), p2 = At(i1 + 1);
            rows[k] = CatmullRom(At(i1 - 1), p1, p2, At(i1 + 2), s);
            if (k is 1 or 2)
            {
                lo = Math.Min(lo, Math.Min(p1, p2));
                hi = Math.Max(hi, Math.Max(p1, p2));
            }
        }
        return Math.Clamp(CatmullRom(rows[0], rows[1], rows[2], rows[3], t), lo, hi);
    }

    static double CatmullRom(double p0, double p1, double p2, double p3, double t) =>
        p1 + 0.5 * t * (p2 - p0 + t * (2 * p0 - 5 * p1 + 4 * p2 - p3 + t * (3 * (p1 - p2) + p3 - p0)));

}

/// <summary>
/// Resize's carry-over through set-up mode (<see cref="MapResize"/>, docs/remake/map-editor.md §3.5): the old map's content put
/// down on the new world, in this order: the ground resources, the harbours and their routes, what the object list's sections carry
/// (<see cref="ObjectSection.Carry"/>: the buildings, ships and chests), the kinds of the cells' objects
/// (<see cref="MapContentKind.Carry"/> by <see cref="MapContentKind.CarryOrder"/>: deposits, caves, animals, ambient sounds), then
/// in an edit of its own when placed freely the kinds of the vertices (the doodads) and the start positions. A stretch draws its
/// random numbers (<see cref="ResizePlan.Seed"/>) in this order, so the same plan gives the same map.
/// </summary>
[ModApi(Since = "0.4")]
public sealed class MapCarry
{
    readonly S2mMap old;
    readonly ResizePlan plan;
    readonly MapEditing edit;
    readonly Registry registry;
    readonly List<ResizeNote> notes;
    readonly MapSystem map;
    readonly Random random;
    readonly Dictionary<long, EntityId> harbours = new();
    readonly bool[] stays;
    int notPlaced, cut, thinned, added;

    internal MapCarry(EditorSession from, S2mMap old, ResizePlan plan, MapEditing edit, Registry registry, List<ResizeNote> notes)
    {
        (From, this.old, this.plan, this.edit, this.registry, this.notes) = (from, old, plan, edit, registry, notes);
        map = edit.Map;
        random = new Random(plan.Seed);
        Placer = new MapPlacer(edit, registry, plan.Stretch ? PlaceRule.Checked : PlaceRule.AsGiven, MapDirections.Of(old));
        stays = old.Info.StartPositions.Select(p => plan.InNew(plan.CellToNew(new MapPos(p.X, p.Y)))).ToArray();
    }

    /// <summary>The old session, unchanged: its world for what a section keeps outside the map file.</summary>
    public EditorSession From { get; }

    /// <summary>The old map's part, the source.</summary>
    public S2mMap Old => old;

    /// <summary>The resize.</summary>
    public ResizePlan Plan => plan;

    /// <summary>The new world in set-up mode, with an edit open.</summary>
    public MapEditing Edit => edit;

    /// <summary>The registry the types come from.</summary>
    public Registry Registry => registry;

    /// <summary>
    /// What puts an object down: placed freely where it lay, as the map's author put it (the shipped maps keep deposits on the shore
    /// and fish away from it, where the editor's own tools would refuse them); stretched where the tools' rules allow it
    /// (<see cref="PlaceRule"/>). An object keeps the direction the old map gives it (a stretch turns nothing).
    /// </summary>
    public MapPlacer Placer { get; }

    /// <summary>
    /// How far a stretched object looks for a place (cells): the gap between scaled places, and one more; none placed freely.
    /// </summary>
    public int Search => plan.Stretch ? (int)Math.Ceiling(Math.Max(1 / plan.Factor.X, 1 / plan.Factor.Y)) + 1 : 0;

    /// <summary>
    /// Adds a note of what was left out.
    /// </summary>
    public void Note(ResizeNote note) => notes.Add(note);

    /// <summary>
    /// A player's slot on the new map: those after a start position that is cut off move up a number, and the one cut off has no
    /// player any more (null); a slot without a start position keeps its own.
    /// </summary>
    public int? SlotOf(int slot) => slot >= stays.Length ? slot : stays[slot] ? stays.Take(slot).Count(s => s) : null;

    /// <summary>
    /// Closes the open edit and opens the next (one object's bracket never looks at what the next puts down).
    /// </summary>
    public void NextEdit()
    {
        edit.End();
        edit.Begin("!core.mapeditor.resize.title");
    }

    /// <summary>
    /// The first cell of the hex spiral of <paramref name="radius"/> around <paramref name="target"/>, in the map, where
    /// <paramref name="place"/> puts the object down; whether one did.
    /// </summary>
    public bool Spiral(MapPos target, int radius, Func<MapPos, bool> place)
    {
        foreach (var c in HexGrid.Spiral(target, radius))
            if (map.InMap(c) && place(c)) return true;
        return false;
    }

    internal void Objects()
    {
        Resources();
        Harbours();
        Routes();
        foreach (var section in ObjectParts.Sections.All()) section.Carry(this);
        foreach (var kind in MapContentKinds.All().Where(k => k.Carries && !k.OnVertices).OrderBy(k => k.CarryOrder)) kind.Carry(this);
    }

    internal void Rest()
    {
        foreach (var kind in MapContentKinds.All().Where(k => k.Carries && k.OnVertices).OrderBy(k => k.CarryOrder)) kind.Carry(this);
        Starts();
        if (notPlaced + cut + thinned + added > 0)
            notes.Add(new ResizeNote("objects", F("!core.mapeditor.resize.note.objects", cut, notPlaced, thinned, added)));
    }

    static MapPos Pos(Cell c) => new(c.X, c.Y);

    static string F(string key, params object[] args) => MapResize.F(key, args);

    // ── Ground resources ─────────────────────────────────────────────────────────────────────────────────────────

    void Resources()
    {
        Fields? fields = null;
        Dictionary<int, List<MapPos>>? byField = null;
        bool keepTotal = plan.Stretch && plan.Resources == ResourceRule.Total;
        if (keepTotal) fields = FindFields();
        int lost = 0;
        for (int y = 0; y < plan.Height; y++)
            for (int x = 0; x < plan.Width; x++)
            {
                var c = new MapPos(x, y);
                if (plan.CellToOld(c) is not { } o) continue;
                var r = old.GroundResources[o.Y * old.Width + o.X];
                if (r.Type == -1) continue;
                if (!Holds(c, o) && !map.CanHoldResourceAt(c, r.Type))
                {
                    lost++;
                    continue;
                }
                if (fields is not null && fields.Of[o.Y * old.Width + o.X] is var f and >= 0 && fields.Total[f] >= 0)
                {
                    byField ??= new();
                    if (!byField.TryGetValue(f, out var list)) byField[f] = list = new();
                    list.Add(c);
                    continue;
                }
                edit.SetResource(c, new CellResource(r.Amount, r.Type));
            }
        // each field's total spread evenly over the cells it covers now, at most what a cell holds
        int spilled = 0;
        if (byField is not null)
            foreach (var (f, list) in byField.OrderBy(kv => kv.Key))
            {
                long t = fields!.Total[f];
                int type = fields.Type[f];
                int cap = Math.Max(GroundResources.Cap, fields.Max[f]);
                long placed = 0;
                for (int i = 0; i < list.Count; i++)
                {
                    long a = (i + 1) * t / list.Count - i * t / list.Count;
                    int amount = (int)Math.Min(a, cap);
                    placed += amount;
                    if (amount > 0) edit.SetResource(list[i], new CellResource(amount, type));
                }
                spilled += (int)(t - placed);
            }
        if (lost > 0 || spilled > 0)
            notes.Add(new ResizeNote("resources", F("!core.mapeditor.resize.note.resources", lost, spilled)));
    }

    // whether a new cell may take the ground resource of the old cell it comes from: placed freely always (the cell is the
    // same; the shipped maps keep fish on water cells without a shore beside them, which the editor's own tool,
    // CanHoldResourceAtCell S 00674210, would refuse); stretched when it is water or land as the old cell was, and land
    // with the mining bit as it had; else where the editor's tool would put it (CanHoldResourceAtCell S 00674210)
    bool Holds(MapPos c, MapPos o)
    {
        if (!plan.Stretch) return true;
        uint was = old.GridStates[o.Y * old.Width + o.X] & (GridBits.Water | GridBits.Mining);
        return (map.GridStateAt(c) & (GridBits.Water | GridBits.Mining)) == was;
    }

    // the old map's resource fields (connected cells of one good): each cell's field, and per field its total (−1: a field
    // with an unlimited cell, which keeps its amounts per cell), its good and its largest amount
    sealed record Fields(int[] Of, long[] Total, int[] Type, int[] Max);

    Fields FindFields()
    {
        int n = old.Width * old.Height;
        var of = Enumerable.Repeat(-1, n).ToArray();
        var totals = new List<long>();
        var types = new List<int>();
        var maxima = new List<int>();
        var queue = new Queue<MapPos>();
        for (int i = 0; i < n; i++)
        {
            if (of[i] >= 0 || old.GroundResources[i].Type == -1) continue;
            int type = old.GroundResources[i].Type, id = totals.Count, max = 0;
            long sum = 0;
            of[i] = id;
            queue.Enqueue(new MapPos(i % old.Width, i / old.Width));
            while (queue.Count > 0)
            {
                var c = queue.Dequeue();
                var r = old.GroundResources[c.Y * old.Width + c.X];
                sum = sum < 0 || r.Amount >= GroundResources.Unlimited ? -1 : sum + r.Amount;
                max = Math.Max(max, r.Amount);
                foreach (var nb in HexGrid.Neighbours(c))
                {
                    if (!old.InMap(nb.X, nb.Y)) continue;
                    int k = nb.Y * old.Width + nb.X;
                    if (of[k] >= 0 || old.GroundResources[k].Type != type) continue;
                    of[k] = id;
                    queue.Enqueue(nb);
                }
            }
            totals.Add(sum);
            types.Add(type);
            maxima.Add(max);
        }
        return new Fields(of, totals.ToArray(), types.ToArray(), maxima.ToArray());
    }

    // ── Harbours and routes ──────────────────────────────────────────────────────────────────────────────────────

    void Harbours()
    {
        foreach (var h in old.Harbors)
        {
            var target = plan.CellToNew(Pos(h.Cell));
            if (!plan.InNew(target))
            {
                notes.Add(new ResizeNote("harbour", F("!core.mapeditor.resize.note.harbourcut", h.Cell.X, h.Cell.Y), Pos(h.Cell)));
                continue;
            }
            registry.TryGetById(BaseKinds.Harbour, unchecked((int)h.PropertyId), out var type);
            EntityId id = EntityId.None;
            foreach (var c in HexGrid.Spiral(target, plan.Stretch ? 4 : 0))
            {
                if (!map.InMap(c)) continue;
                // its own facing first, else the facing that fits the shore there (HarbourFacing): a harbour's exits and docks
                // lie at fixed cell offsets (Harbor::CreateExits S 005b5850 adds harbors.lua's offsets to the cell, whatever
                // the row), so after a move by an odd number of rows or a stretch they may point elsewhere
                if (type is not null && edit.CanPlaceHarbour(type, c)) id = edit.AddHarbour(type, c);
                else if (edit.HarbourFacing(c) is { } facing) id = edit.AddHarbour(facing, c);
                if (id.IsValid) break;
            }
            if (id.IsValid && h.Id is { } oldId) harbours[oldId] = id;
            else if (!id.IsValid)
                notes.Add(new ResizeNote("harbour", F("!core.mapeditor.resize.note.harbourmisfit", h.Cell.X, h.Cell.Y), Pos(h.Cell)));
        }
    }

    void Routes()
    {
        foreach (var r in old.Routes)
        {
            if (r.Path.Count < 2) continue;
            var at = Pos(r.Path[0]);
            if (r.HarborA is not { } a || r.HarborB is not { } b || !harbours.TryGetValue(a, out var ha) || !harbours.TryGetValue(b, out var hb))
            {
                notes.Add(new ResizeNote("route", F("!core.mapeditor.resize.note.routecut", r.Path.Count), at));
                continue;
            }
            // placed freely the path moves whole (by an odd number of rows the harbours' exits may lie elsewhere, see
            // Harbours); else, or when that fails, found anew through the moved or scaled waypoints
            if (!plan.Stretch)
            {
                var moved = r.Path.Select(c => plan.CellToNew(Pos(c))).ToList();
                if (moved.All(plan.InNew) && edit.PutRouteBack(moved).IsValid) continue;
                if (!moved.All(plan.InNew))
                {
                    notes.Add(new ResizeNote("route", F("!core.mapeditor.resize.note.routecut", r.Path.Count), at));
                    continue;
                }
            }
            if (!Refind(r, ha, hb)) notes.Add(new ResizeNote("route", F("!core.mapeditor.resize.note.routemisfit", r.Path.Count), at));
        }
    }

    // a route between the new harbours: from the free exit nearest each old end, through the old path's turns scaled
    bool Refind(Sadk.Formats.Map.ShipRoute r, EntityId a, EntityId b)
    {
        var hA = edit.Harbours.FirstOrDefault(h => h.Id == a);
        var hB = edit.Harbours.FirstOrDefault(h => h.Id == b);
        if (hA is null || hB is null) return false;
        var ends = (Start: plan.CellToNew(Pos(r.Path[0])), End: plan.CellToNew(Pos(r.Path[^1])));
        var ea = hA.Exits.Where(e => edit.IsFreeHarbourExit(e.Cell)).OrderBy(e => HexGrid.Distance(e.Cell, ends.Start)).Select(e => (MapPos?)e.Cell).FirstOrDefault();
        var eb = hB.Exits.Where(e => edit.IsFreeHarbourExit(e.Cell)).OrderBy(e => HexGrid.Distance(e.Cell, ends.End)).Select(e => (MapPos?)e.Cell).FirstOrDefault();
        if (ea is { } x && eb is { } y && edit.CheckHarbourExitPair(x, y))
        {
            var waypoints = Turns(r.Path).Select(c => plan.CellToNew(Pos(c)))
                .Where(c => map.InMap(c) && map.HasBits(c, GridBits.Water) && HexGrid.Distance(c, x) > 1 && HexGrid.Distance(c, y) > 1)
                .Distinct().ToList();
            var path = edit.FindRoute(x, y, waypoints) ?? edit.FindRoute(x, y, []);
            if (path is not null && edit.AddRoute(path).IsValid) return true;
        }
        return edit.FindRouteBetween(hA, hB) is { } between && edit.AddRoute(between).IsValid;
    }

    // the cells where the old path turns, at least four cells apart, without its ends
    static List<Cell> Turns(List<Cell> path)
    {
        var turns = new List<Cell>();
        var last = path[0];
        for (int i = 1; i < path.Count - 1; i++)
        {
            int before = HexGrid.DirectionTo(Pos(path[i - 1]), Pos(path[i])), after = HexGrid.DirectionTo(Pos(path[i]), Pos(path[i + 1]));
            if (before == after || HexGrid.Distance(Pos(last), Pos(path[i])) < 4 || HexGrid.Distance(Pos(path[i]), Pos(path[^1])) < 4) continue;
            turns.Add(path[i]);
            last = path[i];
        }
        return turns;
    }

    // ── Objects on cells and vertices ────────────────────────────────────────────────────────────────────────────

    // how many of an object the new map gets: one, or (keeping the density) the area ratio rounded at random
    int Copies()
    {
        if (!plan.Stretch || plan.Objects == ObjectRule.Number) return 1;
        double a = plan.AreaRatio;
        int k = (int)Math.Floor(a);
        if (random.NextDouble() < a - k) k++;
        if (k == 0) thinned++;
        else added += k - 1;
        return k;
    }

    // a random lattice position within the area an old cell covers on the new map, around its scaled centre
    (double X, double Y) Jitter(double gx, double gy)
    {
        var (fx, fy) = plan.Factor;
        return (gx + (random.NextDouble() - 0.5) * 4 / fx, gy + (random.NextDouble() - 0.5) * 4 / fy);
    }

    /// <summary>
    /// Each object of a kind in the old map file (<see cref="MapContentKind.Objects"/>) to its new place: placed freely the place it
    /// lay on, moved (one the new edge cuts off is counted); stretched the nearest place the rules allow around its scaled one, and as
    /// many copies as keep the density when the plan keeps it (<see cref="ObjectRule.Density"/>), each on a random place of the area
    /// its old place covers now (four tries). The kind puts each down (<see cref="MapContentKind.Put"/>); a type the registry lacks
    /// is skipped.
    /// </summary>
    public void Objects(MapContentKind kind)
    {
        foreach (var o in kind.Objects(old))
        {
            if (!registry.TryGetById(kind.RegistryKind, o.Type, out var type)) continue;
            if (kind.OnVertices) Vertex(kind, type, o);
            else Cell(kind, type, o);
        }
    }

    void Cell(MapContentKind kind, RegistryEntry type, MapFileObject o)
    {
        bool Put(MapPos c) => kind.Put(Placer, type, o, c, c.SampleVertex);
        var target = plan.CellToNew(o.Cell);
        if (!plan.InNew(target))
        {
            cut++;
            return;
        }
        int copies = Copies();
        if (copies == 0) return;
        if (!Spiral(target, Search, Put)) notPlaced++;
        var (gx, gy) = plan.ToNew(ResizePlan.Lattice(o.Cell.SampleVertex).X, ResizePlan.Lattice(o.Cell.SampleVertex).Y);
        for (int i = 1; i < copies; i++)
            for (int attempt = 0; attempt < 4; attempt++)
            {
                var (jx, jy) = Jitter(gx, gy);
                if (Put(ResizePlan.NearestCell(jx, jy, plan.Width, plan.Height))) break;
            }
    }

    void Vertex(MapContentKind kind, RegistryEntry type, MapFileObject o)
    {
        bool Put(FinePos v) => kind.Put(Placer, type, o, HexGrid.NearestCell(v, plan.Width, plan.Height), v);
        FinePos target;
        if (!plan.Stretch)
        {
            target = plan.VertexToNew(o.Vertex);
            if (target.X < 0 || target.Y < 0 || target.X >= plan.VertexWidth || target.Y >= plan.VertexHeight)
            {
                cut++;
                return;
            }
        }
        else
        {
            var (gx, gy) = plan.ToNew(ResizePlan.Lattice(o.Vertex).X, ResizePlan.Lattice(o.Vertex).Y);
            target = ResizePlan.NearestVertex(gx, gy, plan.VertexWidth, plan.VertexHeight);
        }
        int copies = Copies();
        if (copies == 0) return;
        bool done = false;
        foreach (var v in HexGrid.Spiral(target, plan.Stretch ? 2 * Search : 0))
            if (map.InVertexGrid(v) && Put(v))
            {
                done = true;
                break;
            }
        if (!done) notPlaced++;
        var (tx, ty) = ResizePlan.Lattice(target);
        for (int i = 1; i < copies; i++)
            for (int attempt = 0; attempt < 4; attempt++)
            {
                var (jx, jy) = Jitter(tx, ty);
                if (Put(ResizePlan.NearestVertex(jx, jy, plan.VertexWidth, plan.VertexHeight))) break;
            }
    }

    // ── Start positions ──────────────────────────────────────────────────────────────────────────────────────────

    // in their order, so every player keeps the number; stretched, on the nearest cell where a start fits (the checks of
    // Check map: land, not blocked, room for a building), else where it landed, listed
    void Starts()
    {
        var query = GameQuery.AllOwnedBy(map, EditorOverlays.AskedPlayer);
        bool Fits(MapPos c) => !map.HasBits(c, GridBits.Water | GridBits.Blocked) && (EditorOverlays.SpotFlags(query, c) & 0x1f) is not (0 or 0x10);
        for (int i = 0; i < old.Info.StartPositions.Count; i++)
        {
            var from = Pos(old.Info.StartPositions[i]);
            var target = plan.CellToNew(from);
            if (!plan.InNew(target))
            {
                notes.Add(new ResizeNote("start", F("!core.mapeditor.resize.note.startcut", i + 1), from));
                continue;
            }
            bool placed = false;
            if (plan.Stretch)
                foreach (var c in HexGrid.Spiral(target, MapResize.StartSearch))
                    if (map.InMap(c) && !edit.StartPositions.Contains(c) && Fits(c) && edit.AddStartPosition(c) >= 0)
                    {
                        placed = true;
                        break;
                    }
            if (placed) continue;
            if (edit.AddStartPosition(target) < 0) notes.Add(new ResizeNote("start", F("!core.mapeditor.resize.note.startcut", i + 1), from));
            else if (plan.Stretch) notes.Add(new ResizeNote("start", F("!core.mapeditor.resize.note.startmisfit", i + 1, target.X, target.Y), from));
        }
    }
}
