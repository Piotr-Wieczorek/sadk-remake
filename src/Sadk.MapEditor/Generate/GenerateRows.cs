using System.Globalization;
using Core.MapEditor.Dialogs;
using Godot;
using Sadk.Engine;
using Sadk.Engine.Text;

namespace Core.MapEditor.Generate;

/// <summary>
/// The pictures the Generate menu reads (Apply heightmap, a generator's file parameters): a PNG by <see cref="PngDecoder"/> (its 16
/// bits kept), any other file Godot's <c>Image</c> reads (BMP, TGA, JPEG, WebP, DDS, …) decompressed and as 8-bit RGBA. Read once
/// per file and change time while the game runs.
/// </summary>
[ModApi(Since = "0.3")]
public static class GeneratorImages
{
    static readonly Dictionary<string, (DateTime Changed, RasterImage Image)> cache = new(StringComparer.Ordinal);

    /// <summary>
    /// The picture of a file; <see cref="IOException"/> or <see cref="InvalidDataException"/> when it cannot be read.
    /// </summary>
    public static RasterImage Load(string path)
    {
        var full = Path.GetFullPath(path);
        if (!File.Exists(full)) throw new FileNotFoundException(string.Format(Locale.Fetch("!core.mapeditor.generate.nofile"), path), full);
        var changed = File.GetLastWriteTimeUtc(full);
        lock (cache)
            if (cache.TryGetValue(full, out var kept) && kept.Changed == changed) return kept.Image;
        var bytes = File.ReadAllBytes(full);
        RasterImage image;
        if (PngDecoder.IsPng(bytes)) image = PngDecoder.Decode(bytes);
        else
        {
            var godot = Image.LoadFromFile(full);
            if (godot is null || godot.IsEmpty()) throw new InvalidDataException(string.Format(Locale.Fetch("!core.mapeditor.generate.badfile"), path));
            if (godot.IsCompressed()) godot.Decompress();
            godot.Convert(Image.Format.Rgba8);
            image = RasterImage.FromRgba8(godot.GetWidth(), godot.GetHeight(), godot.GetData());
        }
        lock (cache) cache[full] = (changed, image);
        return image;
    }

    /// <summary>
    /// A Godot texture of a picture's thumbnail (at most <paramref name="side"/> pixels a side).
    /// </summary>
    public static ImageTexture Texture(RasterImage image, int side)
    {
        var (w, h, rgba) = image.Thumbnail(side);
        return ImageTexture.CreateFromImage(Image.CreateFromData(w, h, false, Image.Format.Rgba8, rgba));
    }
}

/// <summary>
/// The generators' settings while the game runs (Generate, Settings): the generator chosen and each generator's values, as text
/// only (no type of a mod is kept, so a mod's generator unloads with its mod). The editor's next map, a generated one included,
/// takes them up again; presets keep them for good.
/// </summary>
public static class GeneratorMemory
{
    static readonly Dictionary<string, Dictionary<string, string>> values = new(StringComparer.Ordinal);

    /// <summary>
    /// The generator chosen in Settings (the first registered while none is).
    /// </summary>
    public static string? Chosen { get; set; }

    /// <summary>
    /// The chosen generator's registration, or the first one; null when none is registered.
    /// </summary>
    public static MapGeneratorType? ChosenType() =>
        (Chosen is { } id ? MapGenerators.Registry.Get(id) : null) ?? (MapGenerators.Registry.All() is { Count: > 0 } all ? all[0] : null);

    /// <summary>
    /// A generator's values as they were last set, kept up to date from now on.
    /// </summary>
    public static GeneratorValues ValuesOf(string generator, MapGenerator g)
    {
        var v = new GeneratorValues(g.Parameters);
        if (values.TryGetValue(generator, out var kept))
            foreach (var p in g.Parameters)
                if (kept.TryGetValue(p.Id, out var text)) v.Set(p.Id, text);
        v.Changed += () => values[generator] = g.Parameters.ToDictionary(p => p.Id, p => v.Text(p.Id), StringComparer.Ordinal);
        return v;
    }

    /// <summary>
    /// Sets one value of a generator (as its row does).
    /// </summary>
    public static void Set(string generator, string parameter, string value)
    {
        if (!values.TryGetValue(generator, out var kept)) values[generator] = kept = new(StringComparer.Ordinal);
        kept[parameter] = value;
    }
}

/// <summary>
/// The rows of a generator's parameters in a dialog (<see cref="GeneratorParameterKind"/>), each bound to its value.
/// </summary>
public static class GeneratorRows
{
    /// <summary>
    /// A grid of the parameters' rows; <paramref name="owner"/> is the window a file dialog opens over.
    /// </summary>
    public static GridContainer Build(EditorContext c, Func<Node?> owner, GeneratorValues values)
    {
        var grid = new GridContainer { Columns = 2 };
        foreach (var p in values.Parameters)
        {
            var control = Row(c, owner, values, p);
            if (p.Tooltip is { } tip) control.TooltipText = Fetch(tip);
            DialogRows.Row(grid, p.Text, control);
        }
        return grid;
    }

    static string Fetch(string text) => text.StartsWith('!') ? Locale.Fetch(text) : text;

    static Control Row(EditorContext c, Func<Node?> owner, GeneratorValues values, GeneratorParameter p) =>
        GeneratorParameterKinds.Of(p.Kind).Row(new GeneratorRow(c, owner, values, p));

    /// <summary>The row of a <see cref="GeneratorParameterKind.Number"/>: a spin box over the parameter's range.</summary>
    public static Control Number(GeneratorRow r) =>
        Spin(r.Parameter, r.Values.Number(r.Parameter.Id), r.Parameter.Step, false, v => r.Values.Set(r.Parameter.Id, v));

    /// <summary>The row of a <see cref="GeneratorParameterKind.Integer"/>: a spin box of whole numbers.</summary>
    public static Control Integer(GeneratorRow r) =>
        Spin(r.Parameter, r.Values.Integer(r.Parameter.Id), Math.Max(1, r.Parameter.Step), true, v => r.Values.Set(r.Parameter.Id, (long)v));

    /// <summary>The row of a <see cref="GeneratorParameterKind.Choice"/>: a list of the choices.</summary>
    public static Control Choice(GeneratorRow r) =>
        DialogRows.Choice(r.Parameter.Choices, r.Values.Integer(r.Parameter.Id), i => r.Values.Set(r.Parameter.Id, i));

    /// <summary>The row of a <see cref="GeneratorParameterKind.Seed"/>: the seed with a button that draws a new one.</summary>
    public static Control Seed(GeneratorRow r) =>
        DialogRows.Seed(r.Context.ToolRandom, () => unchecked((int)r.Values.Seed(r.Parameter.Id)), s => r.Values.Set(r.Parameter.Id, (long)(uint)s));

    /// <summary>The row of a <see cref="GeneratorParameterKind.Toggle"/>: a check box.</summary>
    public static Control Toggle(GeneratorRow r)
    {
        var box = new CheckBox { ButtonPressed = r.Values.Toggle(r.Parameter.Id) };
        box.Toggled += on => r.Values.Set(r.Parameter.Id, on ? "true" : "false");
        return box;
    }

    /// <summary>The row of a <see cref="GeneratorParameterKind.File"/>: the path with a browse button (<see cref="FileRow"/>).</summary>
    public static Control File(GeneratorRow r) =>
        FileRow(r.Owner, r.Values.Text(r.Parameter.Id), r.Parameter.Filters, path => r.Values.Set(r.Parameter.Id, path));

    static SpinBox Spin(GeneratorParameter p, double value, double step, bool rounded, Action<double> set)
    {
        // the dialog's bounds: the parameter's range, at most what a spin box keeps exactly
        double min = Math.Max(p.Min, -1e12), max = Math.Min(p.Max, 1e12);
        var box = DialogRows.Number(min, max, step, value, set);
        box.Rounded = rounded;
        return box;
    }

    /// <summary>
    /// A file's path with a button that picks it in Godot's file dialog (as Render map's browse button, map-editor.md §3.1).
    /// </summary>
    public static HBoxContainer FileRow(Func<Node?> owner, string path, IReadOnlyList<string> filters, Action<string> set)
    {
        var row = new HBoxContainer();
        var text = new LineEdit { Text = path, SizeFlagsHorizontal = Control.SizeFlags.ExpandFill, PlaceholderText = Locale.Fetch("!core.mapeditor.generate.nopicture") };
        text.TextSubmitted += t => set(t.Trim());
        text.FocusExited += () => set(text.Text.Trim());
        row.AddChild(text);
        var browse = new Button { Text = "…", AutoTranslateMode = Node.AutoTranslateModeEnum.Disabled };
        browse.Pressed += () =>
        {
            if (owner() is not { } parent) return;
            var fd = new FileDialog
            {
                Access = FileDialog.AccessEnum.Filesystem, FileMode = FileDialog.FileModeEnum.OpenFile, Filters = filters.ToArray(),
                UseNativeDialog = false,
            };
            if (text.Text.Trim() is { Length: > 0 } now) fd.CurrentPath = now;
            fd.FileSelected += f =>
            {
                text.Text = f;
                set(f);
            };
            EditorDialogs.Show(parent, fd, new Vector2I(720, 480));
        };
        row.AddChild(browse);
        var clear = new Button { Text = "×", AutoTranslateMode = Node.AutoTranslateModeEnum.Disabled, TooltipText = Locale.Fetch("!core.mapeditor.generate.clearpicture") };
        clear.Pressed += () =>
        {
            text.Text = "";
            set("");
        };
        row.AddChild(clear);
        return row;
    }

    /// <summary>
    /// A whole number shown in the player's culture.
    /// </summary>
    public static string Number(int n) => n.ToString("N0", CultureInfo.CurrentCulture);
}
