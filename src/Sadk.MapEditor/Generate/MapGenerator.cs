using System.Globalization;
using System.Xml.Linq;
using Core.Game.Editing;
using Core.MapEditor.Dialogs;
using Sadk.Engine;
using Sadk.Engine.Registry;
using Sadk.Engine.Simulation;

namespace Core.MapEditor.Generate;

/// <summary>
/// A kind of a generator's parameters with its row in Generate, Settings (<see cref="GeneratorParameter"/>): an entry of
/// <see cref="GeneratorParameterKinds.Registry"/>, its row built by the entry registered under its id (a mod that registers one of
/// core.mapeditor's ids builds that kind's rows its own way). core.mapeditor's kinds are the static members; a mod's kind is
/// registered and named by its parameters the same way:
/// <code><![CDATA[
/// public static readonly GeneratorParameterKind Colour = new("mymod.colour", 900, r => MyRows.Colour(r));
/// // in OnLoad: ctx.Register(GeneratorParameterKinds.Registry, Colour);
/// [new("tint", "!mymod.tint", Colour, "#ffffff")]
/// ]]></code>
/// </summary>
[ModApi(Since = "0.4")]
public sealed record GeneratorParameterKind(string Id, int Order, Func<GeneratorRow, Godot.Control> Row) : IEditorEntry
{
    /// <summary>A number with a fraction (a float), between <see cref="GeneratorParameter.Min"/> and <see cref="GeneratorParameter.Max"/>.</summary>
    public static GeneratorParameterKind Number { get; } = new("number", 100, GeneratorRows.Number);

    /// <summary>A whole number.</summary>
    public static GeneratorParameterKind Integer { get; } = new("integer", 200, GeneratorRows.Integer);

    /// <summary>One of <see cref="GeneratorParameter.Choices"/>; the value is its index.</summary>
    public static GeneratorParameterKind Choice { get; } = new("choice", 300, GeneratorRows.Choice);

    /// <summary>A picture file (its path), picked with a file dialog (<see cref="GeneratorParameter.Filters"/>).</summary>
    public static GeneratorParameterKind File { get; } = new("file", 400, GeneratorRows.File);

    /// <summary>A seed of random numbers (an unsigned 32-bit number), with a button that draws a new one.</summary>
    public static GeneratorParameterKind Seed { get; } = new("seed", 500, GeneratorRows.Seed);

    /// <summary>On or off.</summary>
    public static GeneratorParameterKind Toggle { get; } = new("toggle", 600, GeneratorRows.Toggle);

    public override string ToString() => Id;
}

/// <summary>
/// The kinds of the generators' parameters by id (<see cref="GeneratorParameterKind"/>).
/// </summary>
[ModApi(Since = "0.4")]
public static class GeneratorParameterKinds
{
    /// <summary>
    /// The kinds by id, in their order.
    /// </summary>
    public static readonly Sadk.Engine.Mods.RegistryKey<GeneratorParameterKind> Registry =
        EditorEntries.Key<GeneratorParameterKind>("core.mapeditor.generatorParameterKinds");

    /// <summary>
    /// core.mapeditor's kinds: a number, a whole number, a choice, a picture file, a seed, on or off.
    /// </summary>
    public static IReadOnlyList<GeneratorParameterKind> Own { get; } =
    [
        GeneratorParameterKind.Number, GeneratorParameterKind.Integer, GeneratorParameterKind.Choice, GeneratorParameterKind.File,
        GeneratorParameterKind.Seed, GeneratorParameterKind.Toggle,
    ];

    /// <summary>
    /// The kind whose row a parameter of <paramref name="kind"/> gets: the entry registered under its id, else the kind itself.
    /// </summary>
    public static GeneratorParameterKind Of(GeneratorParameterKind kind) => Registry.Get(kind.Id) ?? kind;
}

/// <summary>
/// What a parameter's row is built from: the open editor, the window a file dialog opens over, the generator's values (read and set
/// by the parameter's id) and the parameter.
/// </summary>
[ModApi(Since = "0.4")]
public sealed record GeneratorRow(EditorContext Context, Func<Godot.Node?> Owner, GeneratorValues Values, GeneratorParameter Parameter);

/// <summary>
/// A parameter of a generator (docs/remake/map-editor.md §3, Generate: "Settings: the generator's parameters"): its id (the key of
/// its value in <see cref="GeneratorValues"/> and in a preset), its name (a text key or plain text), its kind and what the kind needs,
/// its default as text (invariant culture), and a tooltip.
/// </summary>
[ModApi(Since = "0.3")]
public sealed record GeneratorParameter(string Id, string Text, GeneratorParameterKind Kind, string Default)
{
    public double Min { get; init; } = double.MinValue;
    public double Max { get; init; } = double.MaxValue;
    public double Step { get; init; } = 1;

    /// <summary>
    /// The choices of a <see cref="GeneratorParameterKind.Choice"/> (text keys or plain text).
    /// </summary>
    public IReadOnlyList<string> Choices { get; init; } = [];

    /// <summary>
    /// The file dialog's filters of a <see cref="GeneratorParameterKind.File"/> (<c>"*.png, *.bmp ; Pictures"</c>, Godot's form).
    /// </summary>
    public IReadOnlyList<string> Filters { get; init; } = [];

    /// <summary>
    /// The row's tooltip (a text key or plain text), or null.
    /// </summary>
    public string? Tooltip { get; init; }
}

/// <summary>
/// A generator's settings: a value per parameter, as text in the invariant culture, the parameter's default where none is set. A
/// preset of the kind <c>generator.&lt;id&gt;</c> holds them as <c>&lt;Value id=… value=…/&gt;</c> (<see cref="Save"/>,
/// <see cref="Load"/>).
/// </summary>
[ModApi(Since = "0.3")]
public sealed class GeneratorValues
{
    readonly Dictionary<string, string> values = new(StringComparer.Ordinal);

    public GeneratorValues(IReadOnlyList<GeneratorParameter> parameters) => Parameters = parameters;

    /// <summary>
    /// The parameters, in their order.
    /// </summary>
    public IReadOnlyList<GeneratorParameter> Parameters { get; }

    /// <summary>
    /// Any value changed.
    /// </summary>
    public event Action? Changed;

    GeneratorParameter Parameter(string id) =>
        Parameters.FirstOrDefault(p => p.Id == id) ?? throw new ArgumentException($"no generator parameter {id}");

    /// <summary>
    /// A value as text (the default when unset).
    /// </summary>
    public string Text(string id) => values.TryGetValue(id, out var v) ? v : Parameter(id).Default;

    /// <summary>
    /// Sets a value (text in the invariant culture).
    /// </summary>
    public void Set(string id, string value)
    {
        Parameter(id);
        if (values.TryGetValue(id, out var old) && old == value) return;
        values[id] = value;
        Changed?.Invoke();
    }

    public void Set(string id, double value) => Set(id, value.ToString("R", CultureInfo.InvariantCulture));

    public void Set(string id, long value) => Set(id, value.ToString(CultureInfo.InvariantCulture));

    /// <summary>
    /// A number (a <see cref="GeneratorParameterKind.Number"/>), clamped to the parameter's range.
    /// </summary>
    public float Number(string id)
    {
        var p = Parameter(id);
        double v = double.TryParse(Text(id), NumberStyles.Float, CultureInfo.InvariantCulture, out var d) ? d
            : double.Parse(p.Default, CultureInfo.InvariantCulture);
        return (float)Math.Clamp(v, p.Min, p.Max);
    }

    /// <summary>
    /// A whole number (<see cref="GeneratorParameterKind.Integer"/>, <see cref="GeneratorParameterKind.Choice"/>), clamped to the
    /// parameter's range.
    /// </summary>
    public int Integer(string id)
    {
        var p = Parameter(id);
        double v = double.TryParse(Text(id), NumberStyles.Float, CultureInfo.InvariantCulture, out var d) ? d
            : double.Parse(p.Default, CultureInfo.InvariantCulture);
        if (p.Kind == GeneratorParameterKind.Choice) return (int)Math.Clamp(v, 0, Math.Max(0, p.Choices.Count - 1));
        return (int)Math.Clamp(Math.Truncate(v), Math.Max(p.Min, int.MinValue), Math.Min(p.Max, int.MaxValue));
    }

    /// <summary>
    /// A seed (<see cref="GeneratorParameterKind.Seed"/>): an unsigned 32-bit number.
    /// </summary>
    public uint Seed(string id) =>
        uint.TryParse(Text(id), NumberStyles.Integer, CultureInfo.InvariantCulture, out var v) ? v
            : long.TryParse(Text(id), NumberStyles.Integer, CultureInfo.InvariantCulture, out var l) ? unchecked((uint)l) : 0;

    /// <summary>
    /// A toggle.
    /// </summary>
    public bool Toggle(string id) => Text(id) is "true" or "1";

    /// <summary>
    /// The values as a preset's content: <c>&lt;Generator generator=…&gt;&lt;Value id=… value=…/&gt;…&lt;/Generator&gt;</c>, every
    /// parameter in its order.
    /// </summary>
    public XElement Save(string generator) =>
        new("Generator", new XAttribute("generator", generator), Parameters.Select(p => new XElement("Value", new XAttribute("id", p.Id), new XAttribute("value", Text(p.Id)))));

    /// <summary>
    /// Takes over a preset's values (<c>&lt;Value&gt;</c> elements anywhere under <paramref name="body"/>); a parameter the
    /// preset does not name goes back to its default, an unknown id is left out.
    /// </summary>
    public void Load(XElement body)
    {
        values.Clear();
        foreach (var v in body.Descendants("Value"))
            if ((string?)v.Attribute("id") is { } id && (string?)v.Attribute("value") is { } value && Parameters.Any(p => p.Id == id))
                values[id] = value;
        Changed?.Invoke();
    }

    /// <summary>
    /// Every parameter back to its default.
    /// </summary>
    public void Reset()
    {
        values.Clear();
        Changed?.Invoke();
    }
}

/// <summary>
/// What a generator works on (<see cref="MapGenerator.Generate"/>): the world in set-up mode with its edit open (one undo step on the
/// open map; a new map's first state), where it may change it, its settings, the registry, the terrain grid's frame, and the
/// pictures its file parameters name.
/// </summary>
[ModApi(Since = "0.3")]
public sealed class GeneratorRun
{
    readonly Func<string, RasterImage> images;
    bool[]? inScope;

    public GeneratorRun(MapEditing edit, EditScope where, GeneratorValues values, Registry registry, VertexFrame frame,
        Func<string, RasterImage> images)
    {
        Edit = edit;
        Where = where;
        Values = values;
        Registry = registry;
        Frame = frame;
        this.images = images;
    }

    public MapEditing Edit { get; }
    public EditScope Where { get; }
    public GeneratorValues Values { get; }
    public Registry Registry { get; }

    /// <summary>
    /// Where the terrain grid puts the vertices (the noise generator's fault lines).
    /// </summary>
    public VertexFrame Frame { get; }

    /// <summary>
    /// What the run has to say afterwards (texts, already fetched), in order.
    /// </summary>
    public List<string> Notes { get; } = new();

    /// <summary>
    /// The picture a file parameter names; null when the parameter is empty. A file that cannot be read throws
    /// (<see cref="IOException"/>, <see cref="InvalidDataException"/>), which takes the run back.
    /// </summary>
    public RasterImage? Image(string parameter) => Values.Text(parameter) is { Length: > 0 } path ? images(path) : null;

    /// <summary>
    /// Whether a vertex lies in <see cref="Where"/> (a mask made once).
    /// </summary>
    public bool InScope(FinePos v)
    {
        if (!Where.IsSelection) return Where.Contains(v);
        int vw = 4 * Where.Width + 1, vh = 4 * Where.Height + 1;
        if (v.X < 0 || v.Y < 0 || v.X >= vw || v.Y >= vh) return false;
        if (inScope is null)
        {
            inScope = new bool[vw * vh];
            foreach (var u in Where.Vertices()) inScope[u.Y * vw + u.X] = true;
        }
        return inScope[v.Y * vw + v.X];
    }

    /// <summary>
    /// Whether a cell lies in <see cref="Where"/>.
    /// </summary>
    public bool InScope(MapPos c) => Where.Contains(c);

    /// <summary>
    /// The detailed grid's heights as a height field: read as they stand, written through <see cref="MapEditing.SetHeight"/> only
    /// inside <see cref="Where"/>.
    /// </summary>
    public IHeightField Heights => new EditHeights(this);

    sealed class EditHeights(GeneratorRun run) : IHeightField
    {
        public int Width => run.Edit.Map.VertexWidth;
        public int Height => run.Edit.Map.VertexHeight;
        public int Get(int x, int y) => run.Edit.Map.HeightAt(new FinePos(x, y));

        public void Set(int x, int y, int height)
        {
            var v = new FinePos(x, y);
            if (run.InScope(v)) run.Edit.SetHeight(v, height);
        }
    }
}

/// <summary>
/// A generator of the Generate menu (docs/remake/map-editor.md §3, Generate: "the remake ports both and lets mods add generators"):
/// its parameters, what it does to a map, and optionally a small picture of what it makes. core.mapeditor registers the original's
/// two, the Infomap (<see cref="InfomapGenerator"/>) and the noise terrain generator (<see cref="NoiseGenerator"/>); a mod registers
/// its own in <see cref="MapGenerators.Registry"/>.
/// <code><![CDATA[
/// sealed class FlatGenerator : MapGenerator
/// {
///     public override IReadOnlyList<GeneratorParameter> Parameters { get; } =
///         [new("height", "!mymod.flat.height", GeneratorParameterKind.Integer, "0") { Min = -20000, Max = 20000, Step = 10 }];
///     public override string? Generate(GeneratorRun run)
///     {
///         int h = run.Values.Integer("height");
///         var field = run.Heights;
///         for (int y = 0; y < field.Height; y++)
///             for (int x = 0; x < field.Width; x++) field.Set(x, y, h);
///         return null;
///     }
/// }
/// ctx.Own(to.Register(MapGenerators.Registry, new MapGeneratorType("mymod.flat", "!mymod.flat", 900, () => new FlatGenerator())));
/// ]]></code>
/// </summary>
[ModApi(Since = "0.3")]
public abstract class MapGenerator
{
    /// <summary>
    /// The parameters, in the order Settings shows them.
    /// </summary>
    public abstract IReadOnlyList<GeneratorParameter> Parameters { get; }

    /// <summary>
    /// Makes the map: every change through <see cref="GeneratorRun.Edit"/>, only inside <see cref="GeneratorRun.Where"/>. Returns
    /// what to say afterwards (a text key or plain text; null: how many places changed). An exception takes back what it changed.
    /// </summary>
    public abstract string? Generate(GeneratorRun run);

    /// <summary>
    /// A small picture of what the settings make, at most <paramref name="side"/> pixels a side, or null (Settings shows none).
    /// </summary>
    public virtual RasterImage? Preview(GeneratorValues values, int side, Func<string, RasterImage> images) => null;
}

/// <summary>
/// A generator of the Generate menu (<see cref="MapGenerators.Registry"/>): its id (a mod's own prefixed with its id; its presets
/// are of the kind <c>generator.&lt;id&gt;</c>), its name (a text key), its order, what makes it, and a line that says what it
/// makes (a text key).
/// </summary>
[ModApi(Since = "0.3")]
public sealed record MapGeneratorType(string Id, string Text, int Order, Func<MapGenerator> Create) : IEditorEntry
{
    public string Description { get; init; } = "";

    /// <summary>
    /// The kind of the generator's presets (<see cref="EditorPresets"/>): <c>generator.&lt;id&gt;</c>.
    /// </summary>
    public string PresetKind => MapGenerators.PresetKind(Id);
}

/// <summary>
/// The generators of the Generate menu (docs/remake/map-editor.md §3, Generate), an open registry.
/// </summary>
[ModApi(Since = "0.3")]
public static class MapGenerators
{
    /// <summary>
    /// The generators; Settings lists them by their order.
    /// </summary>
    public static readonly Sadk.Engine.Mods.RegistryKey<MapGeneratorType> Registry = EditorEntries.Key<MapGeneratorType>("core.mapeditor.generators");

    /// <summary>
    /// The preset kind of a generator's settings.
    /// </summary>
    public static string PresetKind(string generator) => "generator." + generator;
}
