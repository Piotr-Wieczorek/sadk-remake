using Core.Game.Editing;
using Core.Game.Map;
using Core.MapEditor.Dialogs;
using Sadk.Engine;
using Sadk.Engine.Simulation;

namespace Core.MapEditor.Logic;

/// <summary>
/// One run of a rule list over Where (docs/remake/map-editor.md §3.7): the world in set-up mode it changes (inside the open edit),
/// the grid, the places, the seed, and the two ways the map is read: <see cref="Live"/>, the map as the run left it so far (a rule
/// sees its place as the rules before it left it), and <see cref="Before"/>, the map as it was when the run began (the other
/// places a condition looks at: Neighbours, Distance, Slope; and what Smooth averages), "so a change at one place never decides
/// another". Godot-free: the logical editor's Collect runs it on a copy of the world, Apply on the edited one, a test on a world
/// of its own.
/// </summary>
[ModApi(Since = "0.3")]
public sealed class LogicRun
{
    readonly int[] heights;
    readonly int[] patterns;
    readonly uint[] states;
    readonly CellResource[] resources;
    Dictionary<int, List<LogicObject>>? byCell, byVertex;
    readonly HashSet<int> touchedCells = new(), touchedVertices = new();
    readonly Dictionary<string, int[]> fields = new(StringComparer.Ordinal);
    readonly List<LogicObject> scratch = new();

    /// <param name="edit">the world in set-up mode, with an edit open while operations run</param>
    /// <param name="catalog">the conditions, operations and object kinds</param>
    /// <param name="grid">the grid the rules run on</param>
    /// <param name="where">the places: the whole map or a selection</param>
    /// <param name="seed">the seed Probability, Noise and the drawn operations draw from</param>
    public LogicRun(MapEditing edit, LogicCatalog catalog, LogicGrid grid, EditScope where, int seed)
    {
        Edit = edit;
        Map = edit.Map;
        Catalog = catalog;
        Grid = grid;
        Where = where;
        Seed = seed;
        heights = Map.Heights.ToArray();
        states = Map.GridStates.ToArray();
        patterns = new int[Map.Width * Map.Height];
        resources = new CellResource[Map.Width * Map.Height];
        for (int y = 0; y < Map.Height; y++)
            for (int x = 0; x < Map.Width; x++)
            {
                var c = new MapPos(x, y);
                patterns[y * Map.Width + x] = Map.PatternAt(c);
                resources[y * Map.Width + x] = Map.ResourceAt(c);
            }
        Live = new LiveMap(this);
        Before = new BeforeMap(this);
    }

    public MapEditing Edit { get; }
    public MapSystem Map { get; }
    public LogicCatalog Catalog { get; }
    public LogicGrid Grid { get; }
    public EditScope Where { get; }
    public int Seed { get; }

    /// <summary>
    /// The map as the run left it so far.
    /// </summary>
    public ILogicMap Live { get; }

    /// <summary>
    /// The map as it was when the run began.
    /// </summary>
    public ILogicMap Before { get; }

    /// <summary>
    /// The editor's selection as it was when the run began (the Area condition), or null without one.
    /// </summary>
    public Func<MapPos, bool>? Selection { get; init; }

    /// <summary>
    /// Whether the Select operation adds to the selection (Apply); in Collect it only counts.
    /// </summary>
    public bool Selects { get; init; }

    /// <summary>
    /// The cells the Select operation chose, for the editor to add to its selection after the run.
    /// </summary>
    public List<MapPos> Selected { get; } = new();

    /// <summary>
    /// The places of the run: Where's cells, or its vertices.
    /// </summary>
    public IEnumerable<LogicPlace> Places()
    {
        if (Grid == LogicGrid.Cells)
            foreach (var c in Where.Cells()) yield return LogicPlace.OfCell(c);
        else
            foreach (var v in Where.Vertices()) yield return LogicPlace.OfVertex(v, Map.Width, Map.Height);
    }

    /// <summary>
    /// A place's height: its vertex's (a cell's is its sample vertex's, map-editor.md §3.7).
    /// </summary>
    public int HeightOf(ILogicMap map, LogicPlace p) => map.HeightAt(p.Vertex);

    /// <summary>
    /// The vertices a height operation changes at a place: the vertex, or on the logical grid every vertex whose nearest cell is the
    /// cell (the vertices <see cref="EditScope"/> counts to it).
    /// </summary>
    public IEnumerable<FinePos> HeightVertices(LogicPlace p)
    {
        if (p.Grid == LogicGrid.Vertices)
        {
            yield return p.Vertex;
            yield break;
        }
        foreach (var v in HexGrid.Spiral(p.Cell.SampleVertex, 3))
            if (Map.InVertexGrid(v) && HexGrid.NearestCell(v, Map.Width, Map.Height) == p.Cell) yield return v;
    }

    /// <summary>
    /// The places next to a place on the run's grid (directions 0..5), inside the map.
    /// </summary>
    public IEnumerable<LogicPlace> Neighbours(LogicPlace p)
    {
        for (int dir = 0; dir < 6; dir++)
            if (Step(p, dir, 1) is { } n) yield return n;
    }

    /// <summary>
    /// The place <paramref name="steps"/> steps in direction <paramref name="dir"/> (0..7, <see cref="HexGrid.Step(MapPos, int, int)"/>)
    /// on the place's grid, or null outside the map.
    /// </summary>
    public LogicPlace? Step(LogicPlace p, int dir, int steps)
    {
        if (p.Grid == LogicGrid.Cells)
        {
            var c = HexGrid.Step(p.Cell, dir, steps);
            return Map.InMap(c) ? LogicPlace.OfCell(c) : null;
        }
        var v = HexGrid.Step(p.Vertex, dir, steps);
        return Map.InVertexGrid(v) ? LogicPlace.OfVertex(v, Map.Width, Map.Height) : null;
    }

    /// <summary>
    /// The places of the disc of <paramref name="radius"/> around a place on its grid, without the place, inside the map.
    /// </summary>
    public IEnumerable<LogicPlace> Disc(LogicPlace p, int radius)
    {
        if (p.Grid == LogicGrid.Cells)
        {
            foreach (var c in HexGrid.Spiral(p.Cell, radius))
                if (c != p.Cell && Map.InMap(c)) yield return LogicPlace.OfCell(c);
        }
        else
            foreach (var v in HexGrid.Spiral(p.Vertex, radius))
                if (v != p.Vertex && Map.InVertexGrid(v)) yield return LogicPlace.OfVertex(v, Map.Width, Map.Height);
    }

    // ── The seed ─────────────────────────────────────────────────────────────────────────────────────────────────────

    /// <summary>
    /// A number drawn for a place from the seed and a salt (the step's own): the same seed, salt and place give the same number,
    /// whatever the order the places are gone through (a remake design: Collect and Apply collect the same places).
    /// </summary>
    public uint Draw(int salt, LogicPlace p)
    {
        ulong z = (uint)Seed;
        z = Mix(z ^ ((ulong)(uint)salt << 32));
        z = Mix(z ^ (uint)p.Vertex.X ^ ((ulong)(uint)p.Vertex.Y << 32));
        return (uint)(Mix(z + (ulong)p.Grid) >> 32);
    }

    /// <summary>
    /// A number in [0, 1) drawn for a place (<see cref="Draw(int, LogicPlace)"/>).
    /// </summary>
    public double Draw01(int salt, LogicPlace p) => Draw(salt, p) / 4294967296.0;

    /// <summary>
    /// A whole number in [0, n) drawn for a place (<see cref="Draw(int, LogicPlace)"/>).
    /// </summary>
    public int Draw(int salt, LogicPlace p, int n) => n <= 1 ? 0 : (int)(Draw(salt, p) % (uint)n);

    // SplitMix64's finaliser
    static ulong Mix(ulong z)
    {
        z += 0x9E3779B97F4A7C15UL;
        z = (z ^ (z >> 30)) * 0xBF58476D1CE4E5B9UL;
        z = (z ^ (z >> 27)) * 0x94D049BB133111EBUL;
        return z ^ (z >> 31);
    }

    // ── Distances ────────────────────────────────────────────────────────────────────────────────────────────────────

    /// <summary>
    /// The distance of every place of the run's grid to the nearest place where <paramref name="isTarget"/> holds on the map as
    /// it was (in steps of the grid; <see cref="int.MaxValue"/> where none is reachable), computed once per run and
    /// <paramref name="key"/>. Index: <c>y · width + x</c> of the grid.
    /// </summary>
    public int[] DistanceField(string key, Func<LogicPlace, bool> isTarget)
    {
        if (fields.TryGetValue(key, out var done)) return done;
        bool cells = Grid == LogicGrid.Cells;
        int w = cells ? Map.Width : Map.VertexWidth, h = cells ? Map.Height : Map.VertexHeight;
        var d = new int[w * h];
        Array.Fill(d, int.MaxValue);
        var queue = new Queue<int>();
        for (int y = 0; y < h; y++)
            for (int x = 0; x < w; x++)
                if (isTarget(PlaceAt(x, y)))
                {
                    d[y * w + x] = 0;
                    queue.Enqueue(y * w + x);
                }
        while (queue.Count > 0)
        {
            int i = queue.Dequeue();
            var p = PlaceAt(i % w, i / w);
            foreach (var n in Neighbours(p))
            {
                int j = cells ? n.Cell.Y * w + n.Cell.X : n.Vertex.Y * w + n.Vertex.X;
                if (d[j] != int.MaxValue) continue;
                d[j] = d[i] + 1;
                queue.Enqueue(j);
            }
        }
        fields[key] = d;
        return d;
    }

    /// <summary>
    /// A place's index in a <see cref="DistanceField"/>.
    /// </summary>
    public int FieldIndex(LogicPlace p) => Grid == LogicGrid.Cells ? p.Cell.Y * Map.Width + p.Cell.X : p.Vertex.Y * Map.VertexWidth + p.Vertex.X;

    LogicPlace PlaceAt(int x, int y) =>
        Grid == LogicGrid.Cells ? LogicPlace.OfCell(new MapPos(x, y)) : LogicPlace.OfVertex(new FinePos(x, y), Map.Width, Map.Height);

    // ── Objects ──────────────────────────────────────────────────────────────────────────────────────────────────────

    /// <summary>
    /// An operation changed the objects at a cell or a vertex: their places read the live map from now on.
    /// </summary>
    public void Touched(MapPos cell, FinePos vertex)
    {
        touchedCells.Add(cell.Y * Map.Width + cell.X);
        touchedVertices.Add(vertex.Y * Map.VertexWidth + vertex.X);
        touchedVertices.Add(cell.SampleVertex.Y * Map.VertexWidth + cell.SampleVertex.X);
    }

    // every object as it was, by cell and by vertex (built when first asked for)
    void Index()
    {
        if (byCell is not null) return;
        byCell = new();
        byVertex = new();
        scratch.Clear();
        foreach (var k in Catalog.Kinds) k.Collect(Edit, Map.All, scratch);
        foreach (var o in scratch)
        {
            Add(byCell, o.Cell.Y * Map.Width + o.Cell.X, o);
            var v = o.Kind.Grid == LogicGrid.Vertices ? o.Vertex : o.Cell.SampleVertex;
            Add(byVertex!, v.Y * Map.VertexWidth + v.X, o);
        }
        scratch.Clear();
    }

    static void Add(Dictionary<int, List<LogicObject>> d, int key, LogicObject o)
    {
        if (!d.TryGetValue(key, out var list)) d[key] = list = new List<LogicObject>(1);
        list.Add(o);
    }

    void BeforeObjects(LogicPlace p, List<LogicObject> into)
    {
        Index();
        var list = p.Grid == LogicGrid.Cells
            ? byCell!.GetValueOrDefault(p.Cell.Y * Map.Width + p.Cell.X)
            : byVertex!.GetValueOrDefault(p.Vertex.Y * Map.VertexWidth + p.Vertex.X);
        if (list is not null) into.AddRange(list);
    }

    void LiveObjects(LogicPlace p, List<LogicObject> into)
    {
        bool touched = p.Grid == LogicGrid.Cells
            ? touchedCells.Contains(p.Cell.Y * Map.Width + p.Cell.X)
            : touchedVertices.Contains(p.Vertex.Y * Map.VertexWidth + p.Vertex.X);
        if (!touched)
        {
            BeforeObjects(p, into);
            return;
        }
        scratch.Clear();
        foreach (var k in Catalog.Kinds) k.Collect(Edit, GridRect.Around(p.Cell, 1), scratch);
        foreach (var o in scratch)
        {
            bool here = p.Grid == LogicGrid.Cells
                ? o.Cell == p.Cell
                : (o.Kind.Grid == LogicGrid.Vertices ? o.Vertex : o.Cell.SampleVertex) == p.Vertex;
            if (here) into.Add(o);
        }
        scratch.Clear();
    }

    sealed class LiveMap(LogicRun run) : ILogicMap
    {
        public int HeightAt(FinePos v) => run.Map.HeightAt(v);
        public int PatternAt(MapPos c) => run.Map.PatternAt(c);
        // the water and shore bits of the heights written so far first (MapEditing.DeferWater: a water bit that changes empties
        // the ground resource)
        public uint GridStateAt(MapPos c)
        {
            run.Edit.FlushWater();
            return run.Map.GridStateAt(c);
        }

        public CellResource ResourceAt(MapPos c)
        {
            run.Edit.FlushWater();
            return run.Map.ResourceAt(c);
        }

        public void ObjectsAt(LogicPlace place, List<LogicObject> into) => run.LiveObjects(place, into);
    }

    sealed class BeforeMap(LogicRun run) : ILogicMap
    {
        public int HeightAt(FinePos v) => run.heights[v.Y * run.Map.VertexWidth + v.X];
        public int PatternAt(MapPos c) => run.patterns[c.Y * run.Map.Width + c.X];
        public uint GridStateAt(MapPos c) => run.states[c.Y * run.Map.Width + c.X];
        public CellResource ResourceAt(MapPos c) => run.resources[c.Y * run.Map.Width + c.X];
        public void ObjectsAt(LogicPlace place, List<LogicObject> into) => run.BeforeObjects(place, into);
    }
}

/// <summary>
/// What a run of a rule list did: per rule the places where it changed something (Collect shows them in the rule's colour and
/// counts them), and the problems found (a step whose type no part registers, a mod's that is not loaded).
/// </summary>
[ModApi(Since = "0.3")]
public sealed class LogicResult
{
    /// <summary>
    /// Per rule, in the list's order: the places it changed.
    /// </summary>
    public List<List<LogicPlace>> Changed { get; } = new();

    public List<string> Problems { get; } = new();

    /// <summary>
    /// How many places all rules changed together (a place two rules changed counts twice).
    /// </summary>
    public int Count => Changed.Sum(c => c.Count);
}

/// <summary>
/// Runs a rule list (docs/remake/map-editor.md §3.7): at every place of the run, in the order of Where, the rules in their order;
/// each whose conditions hold (all of them, each negated where it says so; "Flip conditions" negates them together) runs its
/// operations in their order, and the next rule is tried, until a rule with End processing has run. A remake tool: the original's
/// editor has no logical editor; DnG's editor (The Settlers II: 10th Anniversary) is the model.
/// </summary>
[ModApi(Since = "0.3")]
public static class LogicEngine
{
    /// <summary>
    /// Runs the list inside the open edit of <see cref="LogicRun.Edit"/>. When every condition of the list (and of their children) says
    /// <see cref="ILogicCondition.ReadsOnlyThroughRunMaps"/>, as the base game's do, reading the grid bits and ground resources only through the run's maps (<see cref="LogicRun.Live"/> brings
    /// them up to date), the heights' water and shore bits are deferred over the whole run (<see cref="MapEditing.DeferWater"/>),
    /// and brought up to date before every operation that is not <see cref="ILogicOperation.WritesHeightsOnly"/>: the result is the
    /// vertex-by-vertex one, many times faster over a large Where. A list with a condition that does not say so (a mod's, by default, or a child of Neighbours that does not) runs without deferring.
    /// </summary>
    public static LogicResult Run(LogicRun run, LogicRuleList list)
    {
        var result = new LogicResult();
        var rules = new List<(ILogicCondition[] If, bool[] Not, ILogicOperation[] Do, bool Flip, bool End)?>();
        for (int r = 0; r < list.Rules.Count; r++)
        {
            result.Changed.Add(new List<LogicPlace>());
            rules.Add(Compile(run, list.Rules[r], r, result.Problems));
        }
        bool defer = rules.All(r => r is not { } rule || rule.If.All(ReadsOnlyThroughRunMaps));
        using var water = defer ? run.Edit.DeferWater() : null;
        foreach (var place in run.Places())
            for (int r = 0; r < rules.Count; r++)
            {
                if (rules[r] is not { } rule) continue;
                bool all = true;
                for (int i = 0; i < rule.If.Length && all; i++)
                    all = rule.If[i].Holds(run, place, run.Live) != rule.Not[i];
                if (all == rule.Flip) continue;
                bool changed = false;
                foreach (var op in rule.Do)
                {
                    if (!op.WritesHeightsOnly) run.Edit.FlushWater();
                    changed |= op.Run(run, place);
                }
                if (changed) result.Changed[r].Add(place);
                if (rule.End) break;
            }
        return result;
    }

    static bool ReadsOnlyThroughRunMaps(ILogicCondition c) => c.ReadsOnlyThroughRunMaps && c.Children.All(ReadsOnlyThroughRunMaps);

    /// <summary>
    /// A condition step made for a run; null with a problem when its type is unknown or not of the grid.
    /// </summary>
    public static ILogicCondition? Condition(LogicRun run, LogicStep step, int salt, List<string> problems) =>
        Condition(run.Catalog, run.Grid, step, salt, problems);

    /// <summary>
    /// A condition step made for a catalog and grid, before any run exists (a condition that holds a child compiles it so the run
    /// can ask the child's <see cref="ILogicCondition.ReadsOnlyThroughRunMaps"/>).
    /// </summary>
    public static ILogicCondition? Condition(LogicCatalog catalog, LogicGrid grid, LogicStep step, int salt, List<string> problems)
    {
        var type = catalog.Condition(step.Type);
        if (type is null || type.Grid is { } g && g != grid)
        {
            problems.Add(type is null ? $"unknown condition '{step.Type}'" : $"the condition '{step.Type}' does not work on this grid");
            return null;
        }
        return type.Compile(step, new LogicCompile(catalog, grid, salt));
    }

    static (ILogicCondition[], bool[], ILogicOperation[], bool, bool)? Compile(LogicRun run, LogicRule rule, int index, List<string> problems)
    {
        var conditions = new List<ILogicCondition>();
        var not = new List<bool>();
        for (int i = 0; i < rule.Conditions.Count; i++)
        {
            if (Condition(run, rule.Conditions[i], Salt(index, i), problems) is not { } c) return null;
            conditions.Add(c);
            not.Add(rule.Conditions[i].Negate);
        }
        var operations = new List<ILogicOperation>();
        for (int i = 0; i < rule.Operations.Count; i++)
        {
            var step = rule.Operations[i];
            var type = run.Catalog.Operation(step.Type);
            if (type is null || type.Grid is { } g && g != run.Grid)
            {
                problems.Add(type is null ? $"unknown operation '{step.Type}'" : $"the operation '{step.Type}' does not work on this grid");
                return null;
            }
            operations.Add(type.Compile(step, new LogicCompile(run.Catalog, run.Grid, Salt(index, 1000 + i))));
        }
        return (conditions.ToArray(), not.ToArray(), operations.ToArray(), rule.Flip, rule.EndProcessing);
    }

    static int Salt(int rule, int step) => rule * 7919 + step * 104729 + 1;
}
