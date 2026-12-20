using Sadk.Engine;
using Sadk.Engine.Registry;
using Sadk.Engine.Simulation;

namespace Core.MapEditor.Logic;

/// <summary>
/// A kind of a parameter of a condition or an operation (<see cref="LogicParam"/>): what the dialog shows for it, an entry of
/// <see cref="LogicParamKinds.Registry"/> whose row is built by the entry registered under its id (a mod that registers one of
/// core.mapeditor's ids builds that kind's rows its own way). core.mapeditor's kinds are the static members; a mod's is registered
/// and named by its parameters the same way:
/// <code><![CDATA[
/// public static readonly LogicParamKind Range = new("mymod.range", 900, r => MyRows.Range(r));
/// // in OnLoad: ctx.Register(LogicParamKinds.Registry, Range);
/// new LogicParam("span", "!mymod.span", Range) { Default = "0 10" }
/// ]]></code>
/// </summary>
[ModApi(Since = "0.4")]
public sealed record LogicParamKind(string Id, int Order, Func<LogicRow, Godot.Control> Row) : IEditorEntry
{
    /// <summary>
    /// A number between <see cref="LogicParam.Min"/> and <see cref="LogicParam.Max"/>.
    /// </summary>
    public static LogicParamKind Number { get; } = new("number", 100, LogicRows.Number);

    /// <summary>
    /// One of <see cref="LogicParam.Options"/>.
    /// </summary>
    public static LogicParamKind Choice { get; } = new("choice", 200, LogicRows.Choice);

    /// <summary>
    /// Any number of <see cref="LogicParam.Options"/> (a list of values separated by spaces).
    /// </summary>
    public static LogicParamKind Entries { get; } = new("entries", 300, LogicRows.Entries);

    /// <summary>
    /// On or off.
    /// </summary>
    public static LogicParamKind Flag { get; } = new("flag", 400, LogicRows.Flag);

    public override string ToString() => Id;
}

/// <summary>
/// The kinds of the logic's parameters by id (<see cref="LogicParamKind"/>).
/// </summary>
[ModApi(Since = "0.4")]
public static class LogicParamKinds
{
    /// <summary>
    /// The kinds by id, in their order.
    /// </summary>
    public static readonly Sadk.Engine.Mods.RegistryKey<LogicParamKind> Registry = EditorEntries.Key<LogicParamKind>("core.mapeditor.logicParamKinds");

    /// <summary>
    /// core.mapeditor's kinds: a number, a choice, a list of entries, on or off.
    /// </summary>
    public static IReadOnlyList<LogicParamKind> Own { get; } = [LogicParamKind.Number, LogicParamKind.Choice, LogicParamKind.Entries, LogicParamKind.Flag];

    /// <summary>
    /// The kind whose row a parameter of <paramref name="kind"/> gets: the entry registered under its id, else the kind itself.
    /// </summary>
    public static LogicParamKind Of(LogicParamKind kind) => Registry.Get(kind.Id) ?? kind;
}

/// <summary>
/// What a parameter's row is built from: the parameter, the step it belongs to (its arguments read and set by the parameter's
/// name), the logic's catalogue for the open map (a choice's options), and what to call after a change.
/// </summary>
[ModApi(Since = "0.4")]
public sealed record LogicRow(LogicParam Param, LogicStep Step, LogicCatalog Catalog, Action Changed);

/// <summary>
/// A value a parameter may take: the value as written, its text (a text key or plain text) and its group in the list (an object
/// kind's name, or empty).
/// </summary>
[ModApi(Since = "0.3")]
public sealed record LogicOption(string Value, string Text, string Group = "");

/// <summary>
/// A parameter of a condition or an operation (map-editor.md §3.7: "each with its own parameters"): its name (the XML attribute),
/// its label (a text key), its kind, its range and its default; for a choice or a list, its values, made for the open map's
/// registry (<see cref="LogicCatalog"/>). The dialog builds the row from it, so a mod's condition needs no dialog code of its own.
/// </summary>
[ModApi(Since = "0.3")]
public sealed record LogicParam(string Name, string Text, LogicParamKind Kind)
{
    public double Min { get; init; }
    public double Max { get; init; } = 100;
    public double Step { get; init; } = 1;

    /// <summary>
    /// The value a new step starts with (as text).
    /// </summary>
    public string Default { get; init; } = "";

    /// <summary>
    /// The values of a choice or a list.
    /// </summary>
    public Func<LogicCatalog, IEnumerable<LogicOption>>? Options { get; init; }

    public static LogicParam Number(string name, string text, double min, double max, double value, double step = 1) =>
        new(name, text, LogicParamKind.Number) { Min = min, Max = max, Step = step, Default = Fmt(value) };

    public static LogicParam Choice(string name, string text, string value, params (string Value, string Text)[] options) =>
        new(name, text, LogicParamKind.Choice) { Default = value, Options = _ => options.Select(o => new LogicOption(o.Value, o.Text)) };

    public static LogicParam Choice(string name, string text, Func<LogicCatalog, IEnumerable<LogicOption>> options, string value = "") =>
        new(name, text, LogicParamKind.Choice) { Default = value, Options = options };

    public static LogicParam Entries(string name, string text, Func<LogicCatalog, IEnumerable<LogicOption>> options) =>
        new(name, text, LogicParamKind.Entries) { Options = options };

    public static LogicParam Flag(string name, string text, bool value = false) =>
        new(name, text, LogicParamKind.Flag) { Default = value ? "true" : "false" };

    static string Fmt(double v) => v.ToString(System.Globalization.CultureInfo.InvariantCulture);
}

/// <summary>
/// A condition of the logical editor, made for one run from its step (<see cref="LogicConditionType.Compile"/>).
/// </summary>
[ModApi(Since = "0.3")]
public interface ILogicCondition
{
    /// <summary>
    /// Whether the condition holds at a place, read through <paramref name="map"/>: the run's <see cref="LogicRun.Live"/> for the
    /// place itself (as the rules before left it), <see cref="LogicRun.Before"/> for the other places (map-editor.md §3.7: "What a
    /// rule sees"). Negation is the rule's.
    /// </summary>
    bool Holds(LogicRun run, LogicPlace place, ILogicMap map);

    /// <summary>
    /// Whether the condition reads the grid bits and ground resources only through the maps it is given
    /// (<see cref="LogicRun.Live"/>, <see cref="LogicRun.Before"/>), never through <see cref="LogicRun.Map"/> or
    /// <see cref="LogicRun.Edit"/> directly. A run whose conditions all say so defers the heights' water and shore bits over the
    /// whole run; one condition that does not (the default, the safe answer) makes it update them at every step.
    /// </summary>
    bool ReadsOnlyThroughRunMaps => false;

    /// <summary>
    /// The conditions this one runs itself (the child of Neighbours): the run's fast path needs every one of them to say
    /// <see cref="ReadsOnlyThroughRunMaps"/> too.
    /// </summary>
    IReadOnlyList<ILogicCondition> Children => [];
}

/// <summary>
/// An operation of the logical editor, made for one run from its step (<see cref="LogicOperationType.Compile"/>).
/// </summary>
[ModApi(Since = "0.3")]
public interface ILogicOperation
{
    /// <summary>
    /// Changes the place through <see cref="LogicRun.Edit"/> (inside the open edit); returns whether something changed.
    /// </summary>
    bool Run(LogicRun run, LogicPlace place);

    /// <summary>
    /// Whether the operation writes heights only (<c>MapEditing.SetHeight</c>) and reads only heights: inside a run whose
    /// water and shore bits are deferred, none are brought up to date before it. The default, false, brings them up to date.
    /// </summary>
    bool WritesHeightsOnly => false;
}

/// <summary>
/// What a step is made into for a run: the step itself, the run's catalog, the grid, and a salt that is the step's own (so two
/// Probability conditions of a list draw differently from the same seed).
/// </summary>
[ModApi(Since = "0.3")]
public sealed record LogicCompile(LogicCatalog Catalog, LogicGrid Grid, int Salt);

/// <summary>
/// A type of condition (map-editor.md §3.7, Conditions): its id (what a step's <c>type</c> names), its name (a text key), its order
/// in the dialog's list, its parameters, the grids it works on (null: both) and what makes it for a run. Registered in
/// <see cref="LogicParts.Conditions"/>; a mod adds its own:
/// <code><![CDATA[
/// ctx.Own(to.Register(LogicParts.Conditions, new LogicConditionType("mymod.odd", "!mymod.odd", 900,
///     [LogicParam.Number("min", "!mymod.min", 0, 10, 1)],
///     (step, compile) => new MyCondition(step.Int("min")))));
/// ]]></code>
/// </summary>
[ModApi(Since = "0.3")]
public sealed record LogicConditionType(string Id, string Text, int Order, IReadOnlyList<LogicParam> Params,
    Func<LogicStep, LogicCompile, ILogicCondition> Compile) : IEditorEntry
{
    /// <summary>
    /// The grid the condition works on, or null for both.
    /// </summary>
    public LogicGrid? Grid { get; init; }

    /// <summary>
    /// Whether the condition asks a condition of its own of other places (<see cref="LogicStep.Child"/>: Neighbours).
    /// </summary>
    public bool HasChild { get; init; }
}

/// <summary>
/// A type of operation (map-editor.md §3.7, Operations), registered in <see cref="LogicParts.Operations"/> as conditions are.
/// </summary>
[ModApi(Since = "0.3")]
public sealed record LogicOperationType(string Id, string Text, int Order, IReadOnlyList<LogicParam> Params,
    Func<LogicStep, LogicCompile, ILogicOperation> Compile) : IEditorEntry
{
    /// <summary>
    /// The grid the operation works on, or null for both.
    /// </summary>
    public LogicGrid? Grid { get; init; }
}

/// <summary>
/// The logical editor's and Swap objects' open registries (map-editor.md §3.6, §3.7): the conditions, the operations and the kinds
/// of objects they name. core.mapeditor registers the base game's (<see cref="LogicBase"/>) when it loads; a mod adds its own and
/// hands the registration to <c>ctx.Own</c>.
/// </summary>
[ModApi(Since = "0.3")]
public static class LogicParts
{
    public static readonly Sadk.Engine.Mods.RegistryKey<LogicConditionType> Conditions = EditorEntries.Key<LogicConditionType>("core.mapeditor.logicConditions");
    public static readonly Sadk.Engine.Mods.RegistryKey<LogicOperationType> Operations = EditorEntries.Key<LogicOperationType>("core.mapeditor.logicOperations");
    public static readonly Sadk.Engine.Mods.RegistryKey<LogicObjectKind> ObjectKinds = EditorEntries.Key<LogicObjectKind>("core.mapeditor.logicObjectKinds");
}

/// <summary>
/// What a run looks its types up in: the conditions, operations and object kinds (the registries' entries, or a fixed set in a test),
/// the registry of the open map's mod set, and the goods the editor offers as ground resources (<c>mapeditor/objects.xml</c>).
/// </summary>
[ModApi(Since = "0.3")]
public sealed class LogicCatalog
{
    public LogicCatalog(IEnumerable<LogicConditionType> conditions, IEnumerable<LogicOperationType> operations,
        IEnumerable<LogicObjectKind> kinds, Registry registry, IReadOnlyList<string> resources)
    {
        Conditions = conditions.ToList();
        Operations = operations.ToList();
        Kinds = kinds.ToList();
        Registry = registry;
        Resources = resources;
    }

    /// <summary>
    /// The registered parts (<see cref="LogicParts"/>).
    /// </summary>
    public static LogicCatalog Registered(Registry registry, IReadOnlyList<string> resources) =>
        new(LogicParts.Conditions.All(), LogicParts.Operations.All(), LogicParts.ObjectKinds.All(), registry, resources);

    /// <summary>
    /// The base game's parts alone (<see cref="LogicBase"/>), without a registration (for tests and tools).
    /// </summary>
    public static LogicCatalog Base(Registry registry, IReadOnlyList<string> resources) =>
        new(LogicBase.Conditions(), LogicBase.Operations(), LogicBase.Kinds(), registry, resources);

    public IReadOnlyList<LogicConditionType> Conditions { get; }
    public IReadOnlyList<LogicOperationType> Operations { get; }
    public IReadOnlyList<LogicObjectKind> Kinds { get; }
    public Registry Registry { get; }
    public IReadOnlyList<string> Resources { get; }

    public LogicConditionType? Condition(string id) => Conditions.FirstOrDefault(c => c.Id == id);
    public LogicOperationType? Operation(string id) => Operations.FirstOrDefault(o => o.Id == id);
    public LogicObjectKind? Kind(string id) => Kinds.FirstOrDefault(k => k.Id == id);

    /// <summary>
    /// The objects a list names: each value a kind's id (every type of the kind), <c>kind:key</c> (one type), or a type's key alone
    /// (the type in whichever kind lists it).
    /// </summary>
    public ObjectFilter Objects(IEnumerable<string> values)
    {
        var f = new ObjectFilter();
        foreach (var v in values)
        {
            int at = v.IndexOf(':');
            var kind = Kind(at < 0 ? v : v[..at]);
            if (kind is null && at < 0)
            {
                foreach (var k in Kinds)
                    if (Registry.TryGet(k.RegistryKind, v, out var e) && k.Lists(e)) f.Types.Add((k, e));
                continue;
            }
            if (kind is null) continue;
            if (at < 0) f.Kinds.Add(kind);
            else if (Registry.TryGet(kind.RegistryKind, v[(at + 1)..], out var e) && kind.Lists(e)) f.Types.Add((kind, e));
        }
        return f;
    }

    /// <summary>
    /// Every kind and its types as values of a list (<c>kind</c>, <c>kind:key</c>), grouped by kind.
    /// </summary>
    public IEnumerable<LogicOption> ObjectOptions(bool types = true, bool kinds = true)
    {
        foreach (var k in Kinds)
        {
            if (kinds) yield return new LogicOption(k.Id, k.Text, k.Text);
            if (types)
                foreach (var e in k.Entries(Registry)) yield return new LogicOption(k.Id + ":" + e.Key, k.NameOf(e), k.Text);
        }
    }
}

/// <summary>
/// The objects a condition or an operation names: whole kinds and single types.
/// </summary>
[ModApi(Since = "0.3")]
public sealed class ObjectFilter
{
    public List<LogicObjectKind> Kinds { get; } = new();
    public List<(LogicObjectKind Kind, RegistryEntry Type)> Types { get; } = new();

    public bool IsEmpty => Kinds.Count == 0 && Types.Count == 0;

    public bool Matches(in LogicObject o)
    {
        foreach (var k in Kinds)
            if (k == o.Kind) return true;
        foreach (var (k, t) in Types)
            if (k == o.Kind && t == o.Type) return true;
        return false;
    }

    /// <summary>
    /// The types to draw from for a placement: the single types, and every type of the whole kinds.
    /// </summary>
    public List<(LogicObjectKind Kind, RegistryEntry Type)> Placeable(Registry registry)
    {
        var all = new List<(LogicObjectKind, RegistryEntry)>(Types);
        foreach (var k in Kinds) all.AddRange(k.Entries(registry).Select(e => (k, e)));
        return all;
    }
}

/// <summary>
/// The map as a condition reads it (map-editor.md §3.7, "What a rule sees"): <see cref="LogicRun.Live"/> is the map as the edit
/// left it so far, <see cref="LogicRun.Before"/> the map as it was when the run began.
/// </summary>
[ModApi(Since = "0.3")]
public interface ILogicMap
{
    int HeightAt(FinePos v);
    int PatternAt(MapPos c);
    uint GridStateAt(MapPos c);
    CellResource ResourceAt(MapPos c);

    /// <summary>
    /// The objects on a place (<see cref="LogicObjectKind"/>: on the logical grid the objects of the cell, a vertex object by its
    /// nearest cell; on the detailed grid the objects of the vertex, a cell object by its cell's sample vertex), appended.
    /// </summary>
    void ObjectsAt(LogicPlace place, List<LogicObject> into);
}

/// <summary>
/// A place a rule runs at: a cell of the logical grid (its vertex the cell's sample vertex) or a vertex of the detailed grid (its
/// cell the nearest), with the grid it belongs to.
/// </summary>
[ModApi(Since = "0.3")]
public readonly record struct LogicPlace(MapPos Cell, FinePos Vertex, LogicGrid Grid)
{
    public static LogicPlace OfCell(MapPos c) => new(c, c.SampleVertex, LogicGrid.Cells);
    public static LogicPlace OfVertex(FinePos v, int width, int height) => new(HexGrid.NearestCell(v, width, height), v, LogicGrid.Vertices);
}
