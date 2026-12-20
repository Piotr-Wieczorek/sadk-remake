using Core.Game.Map;
using Sadk.Engine;
using Sadk.Engine.Content;
using Sadk.Engine.Registry;
using Sadk.Engine.Simulation;

namespace Core.MapEditor.Logic;

/// <summary>
/// A grid flag the Grid state condition names (map-editor.md §3.7: "water, shore, blocked, building spot, mining ground, ship
/// ground, …"): its name in a rule, its text (a text key) and its bit (<see cref="GridBits"/>). A mod adds to
/// <see cref="LogicBase.GridFlagEntries"/>.
/// </summary>
[ModApi(Since = "0.3")]
public sealed record GridFlag(string Name, string Text, uint Bit);

/// <summary>
/// The base game's conditions, operations and object kinds of the logical editor (docs/remake/map-editor.md §3.7, the tables
/// Conditions and Operations) and of Swap objects (§3.6). core.mapeditor registers them in <see cref="LogicParts"/> when it loads.
/// The logical editor is a remake tool after DnG's editor; where a part ports the original's code, its doc names the address.
/// </summary>
[ModApi(Since = "0.3")]
public static partial class LogicBase
{
    /// <summary>
    /// The id prefix of the base game's parts.
    /// </summary>
    public const string Prefix = "core.mapeditor.logic.";

    /// <summary>
    /// The flags a mod adds to the Grid state condition (docs/remake/mods.md §14.5), by their name, listed after
    /// core.mapeditor's own in the order registered; one under a name of core.mapeditor's own takes its place.
    /// <code><![CDATA[
    /// ctx.Register(LogicBase.GridFlagEntries, "mymod.lava", new GridFlag("mymod.lava", "!mymod.flag.lava", MyBits.Lava));
    /// ]]></code>
    /// </summary>
    [ModApi(Since = "0.4")]
    public static readonly Sadk.Engine.Mods.RegistryKey<GridFlag> GridFlagEntries = new("core.mapeditor.logicGridFlags", Sadk.Engine.Mods.RegistryTie.Registration);

    /// <summary>
    /// The flags of the Grid state condition, in the dialog's order: core.mapeditor's own, then the registered ones
    /// (<see cref="GridFlagEntries"/>).
    /// </summary>
    public static IReadOnlyList<GridFlag> GridFlags
    {
        get
        {
            var registered = GridFlagEntries.Current.Entries;
            if (registered.Count == 0) return ownGridFlags;
            var all = ownGridFlags.ToList();
            foreach (var e in registered)
            {
                int at = all.FindIndex(f => f.Name == e.Value.Name);
                if (at >= 0) all[at] = e.Value;
                else all.Add(e.Value);
            }
            return all;
        }
    }

    static readonly GridFlag[] ownGridFlags =
    [
        new("water", "!core.mapeditor.logic.flag.water", GridBits.Water),
        new("shore", "!core.mapeditor.logic.flag.shore", GridBits.Shore),
        new("blocked", "!core.mapeditor.logic.flag.blocked", GridBits.Blocked),
        new("buildable", "!core.mapeditor.logic.flag.buildable", GridBits.Buildable),
        new("mining", "!core.mapeditor.logic.flag.mining", GridBits.Mining),
        new("shipground", "!core.mapeditor.logic.flag.shipground", GridBits.ShipGround),
        new("cliff", "!core.mapeditor.logic.flag.cliff", GridBits.Cliff),
        new("deposit", "!core.mapeditor.logic.flag.deposit", GridBits.Deposit),
        new("logicobject", "!core.mapeditor.logic.flag.logicobject", GridBits.LogicObject),
        new("street", "!core.mapeditor.logic.flag.street", GridBits.Street),
        new("harbour", "!core.mapeditor.logic.flag.harbour", GridBits.Harbour),
        new("harbourexit", "!core.mapeditor.logic.flag.harbourexit", GridBits.HarbourExit),
        new("dock", "!core.mapeditor.logic.flag.dock", GridBits.Dock),
        new("shiproute", "!core.mapeditor.logic.flag.shiproute", GridBits.ShipRoute),
    ];

    static string T(string key) => "!core.mapeditor.logic." + key;

    static readonly (string, string)[] Axes = [("x", T("axis.x")), ("y", T("axis.y")), ("height", T("axis.height"))];

    /// <summary>
    /// The patterns as values of a list (ground textures).
    /// </summary>
    public static IEnumerable<LogicOption> Textures(LogicCatalog c) =>
        c.Registry.Entries(BaseKinds.Pattern).Select(e => new LogicOption(e.Key, (e.Definition as PatternDef)?.Name is { Length: > 0 } n ? n : e.Key))
            .OrderBy(o => o.Text, StringComparer.OrdinalIgnoreCase);

    /// <summary>
    /// The goods the editor offers as ground resources (<c>mapeditor/objects.xml</c>).
    /// </summary>
    public static IEnumerable<LogicOption> Resources(LogicCatalog c) =>
        c.Resources.Where(k => c.Registry.TryGet(BaseKinds.Good, k, out _))
            .Select(k => new LogicOption(k, c.Registry.TryGet(BaseKinds.Good, k, out var e) && (e.Definition as GoodDef)?.Name is { Length: > 0 } n ? n : k));

    /// <summary>
    /// The ground resources as values of an object list (Contains object; the maintainer's tester, 2026-12-13, as DnG-AdK-Mapedit's
    /// presets name them): every resource (<see cref="Swaps.Resources"/>) and each good (<c>…resources:gold</c>), grouped as
    /// Resources after the object kinds.
    /// </summary>
    public static IEnumerable<LogicOption> ResourceOptions(LogicCatalog c)
    {
        string group = "!core.mapeditor.swap.kind.resources";
        yield return new LogicOption(Swaps.Resources, group, group);
        foreach (var o in Resources(c)) yield return new LogicOption(Swaps.Resources + ":" + o.Value, o.Text, group);
    }

    /// <summary>
    /// The ground resources an object list names (<see cref="ResourceOptions"/>): null when it names none, an empty set for every
    /// resource, else the goods' ids.
    /// </summary>
    internal static HashSet<int>? ResourcesNamed(LogicCatalog c, IEnumerable<string> values)
    {
        HashSet<int>? goods = null;
        bool any = false;
        foreach (var v in values)
        {
            if (v == Swaps.Resources) any = true;
            else if (v.StartsWith(Swaps.Resources + ":", StringComparison.Ordinal) && GoodId(c.Registry, v[(Swaps.Resources.Length + 1)..]) is { } g)
                (goods ??= new HashSet<int>()).Add(g);
            else continue;
            goods ??= new HashSet<int>();
        }
        if (any) goods!.Clear();
        return goods;
    }

    /// <summary>
    /// The base game's conditions (map-editor.md §3.7, Conditions).
    /// </summary>
    public static IEnumerable<LogicConditionType> Conditions() =>
    [
        new(Prefix + "none", T("if.none"), 100, [], (_, _) => new Always()),
        new(Prefix + "object", T("if.object"), 200,
            [LogicParam.Entries("objects", T("param.objects"), c => c.ObjectOptions().Concat(ResourceOptions(c)))],
            (s, c) => new HasObject(c.Catalog.Objects(s.List("objects")), ResourcesNamed(c.Catalog, s.List("objects")))),
        new(Prefix + "gridstate", T("if.gridstate"), 300,
            [LogicParam.Choice("flag", T("param.flag"), _ => GridFlags.Select(f => new LogicOption(f.Name, f.Text)), "water")],
            (s, _) => new HasFlag(GridFlags.FirstOrDefault(f => f.Name == s.Get("flag"))?.Bit ?? 0)),
        new(Prefix + "parity", T("if.parity"), 400,
            [LogicParam.Choice("axis", T("param.axis"), "x", Axes), LogicParam.Choice("parity", T("param.parity"), "even", ("even", T("even")), ("odd", T("odd")))],
            (s, _) => new Parity(s.Get("axis", "x"), s.Get("parity") == "odd")),
        new(Prefix + "range", T("if.range"), 500,
            [LogicParam.Choice("axis", T("param.axis"), "x", Axes), LogicParam.Number("min", T("param.min"), -100000, 100000, 0),
             LogicParam.Number("max", T("param.max"), -100000, 100000, 100)],
            (s, _) => new InRange(s.Get("axis", "x"), s.Int("min"), s.Int("max"))),
        new(Prefix + "probability", T("if.probability"), 600,
            [LogicParam.Number("percent", T("param.percent"), 0, 100, 50, 0.1)],
            (s, c) => new Probability(s.Float("percent", 50), c.Salt)),
        new(Prefix + "texture", T("if.texture"), 700,
            [LogicParam.Entries("textures", T("param.textures"), Textures)],
            (s, c) => new HasTexture(Ids(c.Catalog.Registry, BaseKinds.Pattern, s.List("textures")))),
        new(Prefix + "resource", T("if.resource"), 800,
            [LogicParam.Choice("good", T("param.good"), c => new[] { new LogicOption("", T("any")) }.Concat(Resources(c)), ""),
             LogicParam.Number("min", T("param.min"), 0, 1000, 1), LogicParam.Number("max", T("param.max"), 0, 1000, 1000)],
            (s, c) => new HasResource(GoodId(c.Catalog.Registry, s.Get("good")), s.Int("min", 1), s.Int("max", 1000))),
        new(Prefix + "slope", T("if.slope"), 900,
            [LogicParam.Number("min", T("param.min"), 0, 100000, 1000, 10), LogicParam.Number("max", T("param.max"), 0, 100000, 100000, 10)],
            (s, _) => new Slope(s.Int("min"), s.Int("max", 100000))),
        new(Prefix + "abovewater", T("if.abovewater"), 1000,
            [LogicParam.Number("min", T("param.min"), -100000, 100000, 0, 10), LogicParam.Number("max", T("param.max"), -100000, 100000, 100000, 10)],
            (s, _) => new AboveWater(s.Int("min"), s.Int("max", 100000))),
        new(Prefix + "distance", T("if.distance"), 1100,
            [LogicParam.Choice("to", T("param.to"), "water", ("water", T("to.water")), ("shore", T("to.shore")), ("edge", T("to.edge")),
                 ("start", T("to.start")), ("object", T("to.object")), ("texture", T("to.texture"))),
             LogicParam.Entries("objects", T("param.objects"), c => c.ObjectOptions()),
             LogicParam.Entries("textures", T("param.textures"), Textures),
             LogicParam.Number("min", T("param.min"), 0, 10000, 0), LogicParam.Number("max", T("param.max"), 0, 10000, 3)],
            (s, c) => new Distance(s, c)),
        new(Prefix + "neighbours", T("if.neighbours"), 1200,
            [LogicParam.Choice("shape", T("param.shape"), "disc", ("disc", T("shape.disc")), ("steps8", T("shape.steps8"))),
             LogicParam.Number("radius", T("param.radius"), 1, 64, 1),
             LogicParam.Choice("mode", T("param.mode"), "atleast", ("atleast", T("mode.atleast")), ("atmost", T("mode.atmost"))),
             LogicParam.Number("count", T("param.count"), 0, 10000, 1)],
            (s, c) => new Neighbours(s, c)) { HasChild = true },
        new(Prefix + "noise", T("if.noise"), 1300,
            [LogicParam.Number("scale", T("param.scale"), 1, 1000, 16), LogicParam.Number("min", T("param.min"), 0, 100, 50),
             LogicParam.Number("max", T("param.max"), 0, 100, 100)],
            (s, c) => new NoiseBand(s.Float("scale", 16), s.Float("min", 50), s.Float("max", 100), c.Salt)),
        new(Prefix + "area", T("if.area"), 1400,
            [LogicParam.Choice("area", T("param.area"), "selection", ("selection", T("area.selection")), ("start", T("area.start"))),
             LogicParam.Number("player", T("param.player"), 1, 16, 1), LogicParam.Number("radius", T("param.radius"), 0, 1000, 20)],
            (s, _) => new Area(s.Get("area", "selection"), s.Int("player", 1) - 1, s.Int("radius", 20))),
        new(Prefix + "room", T("if.room"), 1500,
            [LogicParam.Entries("objects", T("param.objects"), c => c.ObjectOptions(kinds: false))],
            (s, c) => new Room(c.Catalog.Objects(s.List("objects")).Placeable(c.Catalog.Registry))),
    ];

    internal static HashSet<int> Ids(Registry r, string kind, IEnumerable<string> keys) =>
        keys.Select(k => r.TryGet(kind, k, out var e) ? e.Id : int.MinValue).Where(i => i != int.MinValue).ToHashSet();

    internal static int? GoodId(Registry r, string key) => key.Length > 0 && r.TryGet(BaseKinds.Good, key, out var e) ? e.Id : null;

    static int Coordinate(LogicRun run, ILogicMap map, LogicPlace p, string axis) => axis switch
    {
        // the remake's own three axes; a mod adds another as a condition of its own
        "y" => p.Grid == LogicGrid.Cells ? p.Cell.Y : p.Vertex.Y,
        "height" => run.HeightOf(map, p),
        _ => p.Grid == LogicGrid.Cells ? p.Cell.X : p.Vertex.X,
    };

    sealed class Always : ILogicCondition
    {

        public bool ReadsOnlyThroughRunMaps => true;
        public bool Holds(LogicRun run, LogicPlace place, ILogicMap map) => true;
    }

    /// <summary>
    /// Contains object: the place holds an object the filter names (any object when it names none).
    /// </summary>
    // Contains object: an object the filter names (any object when the list names none), or a ground resource the list names
    // (resources: null none, empty every one, else the goods' ids); a list of resources alone names no object
    sealed class HasObject(ObjectFilter filter, HashSet<int>? resources = null) : ILogicCondition
    {
        public bool ReadsOnlyThroughRunMaps => true;
        readonly List<LogicObject> found = new();

        public bool Holds(LogicRun run, LogicPlace place, ILogicMap map)
        {
            if (resources is not null && map.ResourceAt(place.Cell) is { Type: not -1, Amount: > 0 } r
                && (resources.Count == 0 || resources.Contains(r.Type)))
                return true;
            if (filter.IsEmpty && resources is not null) return false;
            found.Clear();
            map.ObjectsAt(place, found);
            foreach (var o in found)
                if (filter.IsEmpty || filter.Matches(o)) return true;
            return false;
        }
    }

    sealed class HasFlag(uint bit) : ILogicCondition
    {

        public bool ReadsOnlyThroughRunMaps => true;
        public bool Holds(LogicRun run, LogicPlace place, ILogicMap map) => bit != 0 && (map.GridStateAt(place.Cell) & bit) == bit;
    }

    sealed class Parity(string axis, bool odd) : ILogicCondition
    {

        public bool ReadsOnlyThroughRunMaps => true;
        public bool Holds(LogicRun run, LogicPlace place, ILogicMap map) => ((Coordinate(run, map, place, axis) & 1) != 0) == odd;
    }

    sealed class InRange(string axis, int min, int max) : ILogicCondition
    {

        public bool ReadsOnlyThroughRunMaps => true;
        public bool Holds(LogicRun run, LogicPlace place, ILogicMap map) => Coordinate(run, map, place, axis) is var v && v >= min && v <= max;
    }

    /// <summary>
    /// Probability: a share of the places, drawn for each place from the seed (<see cref="LogicRun.Draw01"/>).
    /// </summary>
    sealed class Probability(float percent, int salt) : ILogicCondition
    {
        public bool ReadsOnlyThroughRunMaps => true;
        public bool Holds(LogicRun run, LogicPlace place, ILogicMap map) => run.Draw01(salt, place) * 100 < percent;
    }

    sealed class HasTexture(HashSet<int> patterns) : ILogicCondition
    {

        public bool ReadsOnlyThroughRunMaps => true;
        public bool Holds(LogicRun run, LogicPlace place, ILogicMap map) => patterns.Contains(map.PatternAt(place.Cell));
    }

    /// <summary>
    /// Resource: the cell holds the good (any good when none is named), its amount between the two values (1000 and more is the
    /// original's unlimited amount).
    /// </summary>
    sealed class HasResource(int? good, int min, int max) : ILogicCondition
    {
        public bool ReadsOnlyThroughRunMaps => true;
        public bool Holds(LogicRun run, LogicPlace place, ILogicMap map)
        {
            var r = map.ResourceAt(place.Cell);
            if (r.Type == -1 || good is { } g && r.Type != g) return false;
            return r.Amount >= min && r.Amount <= max;
        }
    }

    /// <summary>
    /// Slope: the steepest height difference between the place and its neighbours on the grid (the place's height as the rules
    /// before left it, the neighbours' as the map was) lies between the two values.
    /// </summary>
    sealed class Slope(int min, int max) : ILogicCondition
    {
        public bool ReadsOnlyThroughRunMaps => true;
        public bool Holds(LogicRun run, LogicPlace place, ILogicMap map)
        {
            int h = run.HeightOf(map, place), steepest = 0;
            foreach (var n in run.Neighbours(place)) steepest = Math.Max(steepest, Math.Abs(run.HeightOf(run.Before, n) - h));
            return steepest >= min && steepest <= max;
        }
    }

    sealed class AboveWater(int min, int max) : ILogicCondition
    {

        public bool ReadsOnlyThroughRunMaps => true;
        public bool Holds(LogicRun run, LogicPlace place, ILogicMap map) =>
            run.HeightOf(map, place) - run.Map.WaterLevel is var d && d >= min && d <= max;
    }

    /// <summary>
    /// Distance: the steps on the grid to the nearest place, as the map was, that is water, shore, the map's edge, a start position,
    /// an object the list names, or a texture it names.
    /// </summary>
    sealed class Distance : ILogicCondition
    {
        public bool ReadsOnlyThroughRunMaps => true;
        readonly string key;
        readonly Func<LogicRun, LogicPlace, bool> target;
        readonly int min, max;

        public Distance(LogicStep s, LogicCompile c)
        {
            min = s.Int("min");
            max = s.Int("max", 3);
            var to = s.Get("to", "water");
            key = $"{to}|{s.Get("objects")}|{s.Get("textures")}";
            switch (to)
            {
                // the remake's own targets; a mod adds another as a condition of its own
                case "shore":
                    target = (r, p) => (r.Before.GridStateAt(p.Cell) & GridBits.Shore) != 0;
                    break;
                case "edge":
                    target = (r, p) => p.Grid == LogicGrid.Cells
                        ? p.Cell.X == 0 || p.Cell.Y == 0 || p.Cell.X == r.Map.Width - 1 || p.Cell.Y == r.Map.Height - 1
                        : p.Vertex.X == 0 || p.Vertex.Y == 0 || p.Vertex.X == r.Map.VertexWidth - 1 || p.Vertex.Y == r.Map.VertexHeight - 1;
                    break;
                case "start":
                    target = (r, p) => p.Grid == LogicGrid.Cells ? r.Map.Info.StartPositions.Contains(p.Cell)
                        : r.Map.Info.StartPositions.Any(sp => sp.SampleVertex == p.Vertex);
                    break;
                case "object":
                {
                    var filter = c.Catalog.Objects(s.List("objects"));
                    var found = new List<LogicObject>();
                    target = (r, p) =>
                    {
                        found.Clear();
                        r.Before.ObjectsAt(p, found);
                        return found.Exists(o => filter.IsEmpty || filter.Matches(o));
                    };
                    break;
                }
                case "texture":
                {
                    var ids = Ids(c.Catalog.Registry, BaseKinds.Pattern, s.List("textures"));
                    target = (r, p) => ids.Contains(r.Before.PatternAt(p.Cell));
                    break;
                }
                default:
                    target = (r, p) => (r.Before.GridStateAt(p.Cell) & GridBits.Water) != 0;
                    break;
            }
        }

        public bool Holds(LogicRun run, LogicPlace place, ILogicMap map)
        {
            var field = run.DistanceField(key, p => target(run, p));
            int d = field[run.FieldIndex(place)];
            return d >= min && d <= max;
        }
    }

    /// <summary>
    /// Neighbours: at least (or at most) n places around meet a condition of their own, read on the map as it was. Around is the
    /// disc of a radius on the grid, or the eight steps the original's Create Seaground paints around a water cell (directions
    /// 0..7: the six neighbours and the cells two rows above and below, <c>MapEditor_Tool_PaintPatternAroundFlaggedCells</c>
    /// S 006021d0).
    /// </summary>
    sealed class Neighbours : ILogicCondition
    {
        readonly bool steps8, atMost;
        readonly int radius, count;
        readonly bool negate;
        readonly LogicStep? child;
        readonly int salt;
        readonly ILogicCondition? made;

        public bool ReadsOnlyThroughRunMaps => true;

        public IReadOnlyList<ILogicCondition> Children => made is null ? [] : [made];

        public Neighbours(LogicStep s, LogicCompile c)
        {
            steps8 = s.Get("shape") == "steps8";
            radius = Math.Max(1, s.Int("radius", 1));
            atMost = s.Get("mode") == "atmost";
            count = s.Int("count", 1);
            child = s.Child;
            negate = s.Child?.Negate ?? false;
            salt = c.Salt * 31 + 7;
            if (child is not null) made = LogicEngine.Condition(c.Catalog, c.Grid, child, salt, new List<string>()) ?? new Never();
        }

        public bool Holds(LogicRun run, LogicPlace place, ILogicMap map)
        {
            if (child is null || made is null) return false;
            int n = 0;
            foreach (var p in Around(run, place))
                if (made.Holds(run, p, run.Before) != negate)
                {
                    n++;
                    if (!atMost && n >= count) return true;
                    if (atMost && n > count) return false;
                }
            return atMost ? n <= count : n >= count;
        }

        IEnumerable<LogicPlace> Around(LogicRun run, LogicPlace place)
        {
            if (!steps8)
            {
                foreach (var p in run.Disc(place, radius)) yield return p;
                yield break;
            }
            for (int dir = 0; dir < 8; dir++)
                if (run.Step(place, dir, 1) is { } p) yield return p;
        }

        sealed class Never : ILogicCondition
        {

            public bool ReadsOnlyThroughRunMaps => true;
            public bool Holds(LogicRun run, LogicPlace place, ILogicMap map) => false;
        }
    }

    /// <summary>
    /// Noise: a smooth noise over the map (<see cref="LogicNoise"/>: its scale in cells, drawn from the seed), in % between the two
    /// values: patches that look grown, where Probability scatters evenly.
    /// </summary>
    sealed class NoiseBand(float scale, float min, float max, int salt) : ILogicCondition
    {
        public bool ReadsOnlyThroughRunMaps => true;
        public bool Holds(LogicRun run, LogicPlace place, ILogicMap map) =>
            LogicNoise.At(run.Seed ^ salt, place, scale) * 100 is var v && v >= min && v <= max;
    }

    /// <summary>
    /// Area: the editor's selection as it was when the run began, or a player's start area (the disc of a radius, in cells, around
    /// the player's start position). [TODO] an environment zone (map-editor.md §3.3: the zones are the Environment dialog's, a
    /// later round).
    /// </summary>
    sealed class Area(string area, int player, int radius) : ILogicCondition
    {
        public bool ReadsOnlyThroughRunMaps => true;
        public bool Holds(LogicRun run, LogicPlace place, ILogicMap map)
        {
            if (area == "start")
            {
                var starts = run.Map.Info.StartPositions;
                return player >= 0 && player < starts.Count && HexGrid.Distance(place.Cell, starts[player]) <= radius;
            }
            return run.Selection?.Invoke(place.Cell) ?? false;
        }
    }

    /// <summary>
    /// Room for an object (a remake condition): one of the named types could stand on the place by the game's rule
    /// (<see cref="LogicObjectKind.CanPlace"/>), as the original's Forest and Stones tools ask
    /// <c>GameQuery::CanPlaceDepositAt</c> for <c>tree_02</c> or <c>stone_01</c> before they place
    /// (<c>MapEditor_PlaceRandomDepositSetA</c> S 00601750, <c>SetB</c> S 006025d0).
    /// </summary>
    sealed class Room(List<(LogicObjectKind Kind, RegistryEntry Type)> types) : ILogicCondition
    {
        public bool ReadsOnlyThroughRunMaps => true;
        public bool Holds(LogicRun run, LogicPlace place, ILogicMap map)
        {
            foreach (var (k, t) in types)
                if (Target(run, place, k) is { } at && k.CanPlace(run.Edit, t, at.Cell, at.Vertex)) return true;
            return false;
        }
    }

    /// <summary>
    /// Where an object of a kind goes at a place: a cell kind on the cell (on the detailed grid only at a cell's sample vertex), a
    /// vertex kind on the vertex (on the logical grid at the cell's sample vertex).
    /// </summary>
    internal static (MapPos Cell, FinePos Vertex)? Target(LogicRun run, LogicPlace place, LogicObjectKind kind)
    {
        if (kind.Grid == LogicGrid.Cells && place.Grid == LogicGrid.Vertices && place.Vertex != place.Cell.SampleVertex) return null;
        return (place.Cell, place.Vertex);
    }
}

/// <summary>
/// The logical editor's smooth noise (map-editor.md §3.7, Noise and Add noise to height): value noise on a lattice of
/// <c>scale</c> cells, each lattice point's value drawn from the seed, blended with a smooth step; in [0, 1). The same seed gives
/// the same noise on both grids (a vertex counts a quarter cell). A remake design, editor-only (no simulation reads it).
/// </summary>
[ModApi(Since = "0.3")]
public static class LogicNoise
{
    public static double At(int seed, LogicPlace place, float scale)
    {
        double x = place.Vertex.X / 4.0, y = place.Vertex.Y / 4.0;
        double s = Math.Max(scale, 0.01);
        x /= s;
        y /= s;
        int x0 = (int)Math.Floor(x), y0 = (int)Math.Floor(y);
        double fx = Smooth(x - x0), fy = Smooth(y - y0);
        double a = Lattice(seed, x0, y0), b = Lattice(seed, x0 + 1, y0), c = Lattice(seed, x0, y0 + 1), d = Lattice(seed, x0 + 1, y0 + 1);
        return Math.Clamp((a + (b - a) * fx) * (1 - fy) + (c + (d - c) * fx) * fy, 0, 0.999999);
    }

    static double Smooth(double t) => t * t * (3 - 2 * t);

    static double Lattice(int seed, int x, int y)
    {
        uint h = (uint)seed * 0x9E3779B1u ^ (uint)x * 0x85EBCA77u ^ (uint)y * 0xC2B2AE3Du;
        h ^= h >> 15;
        h *= 0x2C1B3C6Du;
        h ^= h >> 12;
        h *= 0x297A2D39u;
        h ^= h >> 15;
        return h / 4294967296.0;
    }
}
