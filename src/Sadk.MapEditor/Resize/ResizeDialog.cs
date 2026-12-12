using System.Globalization;
using System.Xml.Linq;
using Core.Game.Editing;
using Core.MapEditor.Dialogs;
using Godot;
using Sadk.Engine.Content;
using Sadk.Engine.Registry;
using Sadk.Engine.Simulation;
using Sadk.Engine.Text;
using Sadk.Formats.Map;

namespace Core.MapEditor.Resize;

/// <summary>
/// Edit, Resize map (<c>core.mapeditor.resize</c>; docs/remake/map-editor.md §3.5): the new size typed or dragged on the canvas
/// (<see cref="ResizeCanvas"/>); Stretch to fit with its rules (the heights scaled too, the resources' amount per cell or each
/// field's total, the objects' number or density with a seed), or placed freely (the nine places, the centre point as a cell, odd
/// row moves, the added land's ground, height and blend); what the new edge cuts listed before Apply, start positions first, and the
/// warning of a map script that names places by coordinates. Apply builds the world of the new size (<see cref="MapResize"/>) as one
/// step of the history (<see cref="ResizeStep"/>) and opens the editor on it; the dialog opens again on the new map with what was
/// left out. Its presets (kind <c>resize</c>) keep the size, the place and the rules, so a resize is repeated exactly.
/// </summary>
public sealed class ResizeDialog(EditorContext context, Func<EditorView?> view) : EditDialog(context, "!core.mapeditor.resize.title")
{
    /// <summary>
    /// The dialog's id (<see cref="MapEditorParts.Dialogs"/>).
    /// </summary>
    public const string DialogId = "core.mapeditor.resize";

    ResizePlan plan = new(context.Map.Width, context.Map.Height, context.Map.Width, context.Map.Height)
    {
        FillPattern = NewMaps.Grounds(context.Registry) is { Count: > 0 } g ? g[0].Id : 0,
        Seed = context.ToolRandom.Next(),
    };

    bool oddRows;
    SpinBox? widthBox, heightBox, centreX, centreY, fillHeightBox, blendBox, seedBox;
    CheckBox? stretchBox, scaleBox, oddBox;
    OptionButton? resourcesChoice, objectsChoice, groundChoice;
    Control? stretchRows, placeRows;
    Label? summary, notesLabel;
    ResizeCanvas? canvas;
    IReadOnlyList<RegistryEntry> grounds = [];
    S2mMap? source;
    bool busy;

    /// <summary>
    /// What a resize left out, shown when the dialog opens again on the new map.
    /// </summary>
    internal IReadOnlyList<ResizeNote>? Done { get; set; }

    /// <summary>
    /// The resize as the dialog stands.
    /// </summary>
    public ResizePlan Plan
    {
        get => plan;
        set => Set(value with { OldWidth = Context.Map.Width, OldHeight = Context.Map.Height }, keepDone: true);
    }

    /// <summary>
    /// Whether the rows may move by an odd number (the old map then lies half a cell further to the right).
    /// </summary>
    public bool OddRows
    {
        get => oddRows;
        set
        {
            oddRows = value;
            if (!value && (plan.OffsetY & 1) != 0) plan = plan with { OffsetY = ResizePlan.EvenRows(plan.OffsetY) };
            Show();
        }
    }

    protected override bool HasWhere => false;
    protected override bool CanCollect => false;
    protected override bool AppliesAsEdit => false;
    protected override string ApplyText => "!core.mapeditor.resize.apply";
    protected override string? PresetKind => "resize";
    protected override Vector2I Size => new(700, 880);

    protected override Control BuildContent()
    {
        var box = new VBoxContainer();
        grounds = NewMaps.Grounds(Context.Registry);
        widthBox = Number(1, 1 << 20, plan.Width, v => Set(plan with { Width = (int)v }));
        heightBox = Number(1, 1 << 20, plan.Height, v => Set(plan with { Height = (int)v }));
        box.AddChild(DialogRows.Grid(("!core.mapeditor.resize.width", widthBox), ("!core.mapeditor.resize.height", heightBox)));
        stretchBox = Check("!core.mapeditor.resize.stretch", plan.Stretch, on => Set(plan with { Stretch = on }));
        box.AddChild(stretchBox);

        // Stretch to fit
        var stretch = new VBoxContainer();
        scaleBox = Check("!core.mapeditor.resize.scaleheights", plan.ScaleHeights, on => Set(plan with { ScaleHeights = on }));
        stretch.AddChild(scaleBox);
        resourcesChoice = DialogRows.Choice(["!core.mapeditor.resize.resources.percell", "!core.mapeditor.resize.resources.total"], (int)plan.Resources,
            i => Set(plan with { Resources = (ResourceRule)i }));
        objectsChoice = DialogRows.Choice(["!core.mapeditor.resize.objects.number", "!core.mapeditor.resize.objects.density"], (int)plan.Objects,
            i => Set(plan with { Objects = (ObjectRule)i }));
        var seed = DialogRows.Seed(Context.ToolRandom, () => plan.Seed, s => Set(plan with { Seed = s }));
        seedBox = seed.GetChild<SpinBox>(0);
        stretch.AddChild(DialogRows.Grid(("!core.mapeditor.resize.resources", resourcesChoice), ("!core.mapeditor.resize.objects", objectsChoice),
            ("!core.mapeditor.resize.seed", seed)));
        stretchRows = stretch;
        box.AddChild(stretch);

        // Placed freely
        var place = new VBoxContainer();
        var nine = new GridContainer { Columns = 3 };
        foreach (var at in new[] { ResizePlace.TopLeft, ResizePlace.Top, ResizePlace.TopRight, ResizePlace.Left, ResizePlace.Centre, ResizePlace.Right,
                     ResizePlace.BottomLeft, ResizePlace.Bottom, ResizePlace.BottomRight })
        {
            var b = new Button
            {
                Text = Locale.Fetch($"!core.mapeditor.resize.place.{at.ToString().ToLowerInvariant()}"), FocusMode = Control.FocusModeEnum.None,
                CustomMinimumSize = new Vector2(96, 0), AutoTranslateMode = Node.AutoTranslateModeEnum.Disabled,
            };
            b.Pressed += () => Set(plan.At(at, oddRows));
            nine.AddChild(b);
        }
        centreX = Number(-(1 << 20), 1 << 20, plan.Centre.X, v => Set(plan.WithCentre(new MapPos((int)v, plan.Centre.Y))));
        centreY = Number(-(1 << 20), 1 << 20, plan.Centre.Y, v => Set(plan.WithCentre(new MapPos(plan.Centre.X, Rows((int)v)))));
        var centre = new HBoxContainer();
        centreX.SizeFlagsHorizontal = centreY.SizeFlagsHorizontal = Control.SizeFlags.ExpandFill;
        centre.AddChild(centreX);
        centre.AddChild(centreY);
        oddBox = Check("!core.mapeditor.resize.oddrows", oddRows, on => OddRows = on);
        groundChoice = DialogRows.Choice(grounds.Select(e => e.Definition is PatternDef pd && pd.Name.Length > 0 ? $"{pd.Name} ({e.Key})" : e.Key),
            Math.Max(0, grounds.ToList().FindIndex(e => e.Id == plan.FillPattern)), i => Set(plan with { FillPattern = grounds[i].Id }));
        // the patterns' names are long: the choice takes the row's width, not its longest entry's
        groundChoice.FitToLongestItem = false;
        groundChoice.ClipText = true;
        fillHeightBox = Number(-30000, 30000, plan.FillHeight, v => Set(plan with { FillHeight = (int)v }));
        fillHeightBox.Step = 10;
        blendBox = Number(0, 256, plan.Blend, v => Set(plan with { Blend = (int)v }));
        var underWater = new Button { Text = Locale.Fetch("!core.mapeditor.resize.seaground"), FocusMode = Control.FocusModeEnum.None,
            AutoTranslateMode = Node.AutoTranslateModeEnum.Disabled };
        underWater.Pressed += SeaGround;
        place.AddChild(DialogRows.Grid(("!core.mapeditor.resize.place", nine), ("!core.mapeditor.resize.centre", centre), ("", oddBox),
            ("!core.mapeditor.resize.ground", groundChoice), ("!core.mapeditor.resize.elevation", fillHeightBox), ("", underWater),
            ("!core.mapeditor.resize.blend", blendBox)));
        placeRows = place;
        box.AddChild(place);

        canvas = new ResizeCanvas(() => plan, Set, () => oddRows, () => plan.FillHeight < Context.Map.WaterLevel, () => Context.Edit.StartPositions);
        box.AddChild(canvas);
        summary = new Label { AutowrapMode = TextServer.AutowrapMode.WordSmart, AutoTranslateMode = Node.AutoTranslateModeEnum.Disabled };
        box.AddChild(summary);
        notesLabel = new Label { AutowrapMode = TextServer.AutowrapMode.WordSmart, AutoTranslateMode = Node.AutoTranslateModeEnum.Disabled,
            Modulate = new Color(1f, 0.75f, 0.6f) };
        box.AddChild(notesLabel);
        Context.MapEdited += MapEdited;
        RenderPicture();
        Show();
        return box;
    }

    // a row typed for the centre: even rows only unless odd moves are allowed (the centre's row moves with the map's)
    int Rows(int y) => oddRows ? y : plan.OldCentre.Y + ResizePlan.EvenRows(y - plan.OldCentre.Y);

    static SpinBox Number(double min, double max, double value, Action<double> set)
    {
        var b = DialogRows.Number(min, max, 1, value, set);
        b.AllowGreater = b.AllowLesser = false;
        return b;
    }

    static CheckBox Check(string text, bool on, Action<bool> set)
    {
        var c = new CheckBox { Text = Locale.Fetch(text), ButtonPressed = on, FocusMode = Control.FocusModeEnum.None,
            AutoTranslateMode = Node.AutoTranslateModeEnum.Disabled };
        c.Toggled += v => set(v);
        return c;
    }

    // the plan as a row or the canvas set it; without odd row moves the rows move by an even number (rounded down)
    void Set(ResizePlan p) => Set(p, false);

    void Set(ResizePlan p, bool keepDone)
    {
        if (busy) return;
        if (!oddRows && !p.Stretch && (p.OffsetY & 1) != 0) p = p with { OffsetY = ResizePlan.EvenRows(p.OffsetY) };
        plan = p;
        if (!keepDone) Done = null;
        Show();
    }

    // the added land as the sea ground under water: the pattern the map has most on its water cells, a height below the water level
    void SeaGround()
    {
        var map = Context.Map;
        var counts = new Dictionary<int, int>();
        for (int y = 0; y < map.Height; y++)
            for (int x = 0; x < map.Width; x++)
                if (map.HasBits(new MapPos(x, y), GridBits.Water))
                    counts[map.PatternAt(new MapPos(x, y))] = counts.GetValueOrDefault(map.PatternAt(new MapPos(x, y))) + 1;
        var p = plan;
        if (counts.Count > 0) p = p with { FillPattern = counts.OrderByDescending(kv => kv.Value).ThenBy(kv => kv.Key).First().Key };
        // as deep as the map's water goes on average
        long sum = 0;
        int n = 0;
        for (int y = 0; y < map.Height; y++)
            for (int x = 0; x < map.Width; x++)
            {
                var c = new MapPos(x, y);
                if (!map.HasBits(c, GridBits.Water)) continue;
                sum += map.HeightAt(c.SampleVertex);
                n++;
            }
        Set(p with { FillHeight = n > 0 ? (int)(sum / n) : map.WaterLevel - 1000 });
    }

    // the controls, the canvas, the summary and the cut list as the plan stands
    void Show()
    {
        if (widthBox is null) return;
        busy = true;
        widthBox.SetValueNoSignal(plan.Width);
        heightBox!.SetValueNoSignal(plan.Height);
        stretchBox!.SetPressedNoSignal(plan.Stretch);
        scaleBox!.SetPressedNoSignal(plan.ScaleHeights);
        resourcesChoice!.Select((int)plan.Resources);
        objectsChoice!.Select((int)plan.Objects);
        seedBox!.SetValueNoSignal(plan.Seed);
        centreX!.SetValueNoSignal(plan.Centre.X);
        centreY!.SetValueNoSignal(plan.Centre.Y);
        oddBox!.SetPressedNoSignal(oddRows);
        int g = grounds.ToList().FindIndex(e => e.Id == plan.FillPattern);
        if (g >= 0) groundChoice!.Select(g);
        fillHeightBox!.SetValueNoSignal(plan.FillHeight);
        blendBox!.SetValueNoSignal(plan.Blend);
        stretchRows!.Visible = plan.Stretch;
        placeRows!.Visible = !plan.Stretch;
        busy = false;
        canvas?.QueueRedraw();
        summary!.Text = Summary();
        var notes = new List<string>();
        if (Done is { } done)
        {
            notes.Add(done.Count == 0 ? Locale.Fetch("!core.mapeditor.resize.alldone") : Locale.Fetch("!core.mapeditor.resize.leftout"));
            notes.AddRange(done.Select(n => "• " + n.Text));
        }
        else
        {
            var cut = MapResize.Cut(Source(), Context.Edit.Points.All, plan, Context.Registry);
            if (cut.Count > 0) notes.Add(Locale.Fetch("!core.mapeditor.resize.cut"));
            notes.AddRange(cut.Select(n => "• " + n.Text));
            notes.AddRange(MapResize.ScriptNotes(Context.Session.Loaded, Context.Session.Scripts).Select(n => "• " + n.Text));
        }
        notesLabel!.Text = string.Join("\n", notes);
    }

    string Summary()
    {
        var p = plan;
        var line = string.Format(Locale.Fetch("!core.mapeditor.resize.summary"), p.OldWidth, p.OldHeight, p.Width, p.Height);
        if (p.Stretch)
            return line + " " + string.Format(CultureInfo.CurrentCulture, Locale.Fetch("!core.mapeditor.resize.factor"), 1 / p.Factor.X, 1 / p.Factor.Y);
        line += " " + string.Format(Locale.Fetch("!core.mapeditor.resize.moved"), p.Centre.X - p.OldCentre.X, p.Centre.Y - p.OldCentre.Y);
        if ((p.OffsetY & 1) != 0) line += " " + Locale.Fetch("!core.mapeditor.resize.halfcell");
        return line;
    }

    // the old map's part as the cut list reads it, made again after an edit
    S2mMap Source() => source ??= EditorWorlds.ExportMap(Context.Session.World, Context.Session.Opened);

    void MapEdited(GridRect _)
    {
        source = null;
        Done = null;
        Show();
        RenderPicture();
    }

    void RenderPicture()
    {
        if (view() is not { } v || canvas is null) return;
        var c = canvas;
        MapPicture.Render(v, Context, 512, 512, false, image =>
        {
            if (image is null || !GodotObject.IsInstanceValid(c)) return;
            c.Picture = ImageTexture.CreateFromImage(image);
            c.QueueRedraw();
        });
    }

    protected override string? Apply(EditScope where)
    {
        if (plan.IsIdentity) return "!core.mapeditor.resize.same";
        if (Context.Edit.Open is not null) return "!core.mapeditor.file.editopen";
        if (Context.Mod.Simulation is not { } catalog || view() is not { } v) return null;
        var outcome = MapResize.Run(Context.Session, plan, catalog, Context.Registry);
        var (before, after) = v.ResizeSidecars(outcome.Session);
        foreach (var n in outcome.Notes) GD.Print($"core.mapeditor: resize: {n.Kind}: {n.Text}");
        ResizeDialogs.Pending = outcome.Notes;
        var (zoneCentre, zoneRadius) = ResizeStep.ZoneMap(Context.Geometry, outcome.Session.Opened, plan);
        ResizeStep.Commit(Context.Session, outcome, before, after, plan, (s, x, p, resized) => view()?.ShowResized(s, x, p, resized),
            zoneCentre, zoneRadius);
        GD.Print($"core.mapeditor: resized {plan.OldWidth} × {plan.OldHeight} to {plan.Width} × {plan.Height} ({(plan.Stretch ? "stretched" : $"placed at {plan.OffsetX}, {plan.OffsetY}")})");
        return string.Format(Locale.Fetch("!core.mapeditor.resize.done"), plan.Width, plan.Height, outcome.Notes.Count);
    }

    protected override XElement? SavePreset() => new("Resize",
        new XAttribute("width", plan.Width), new XAttribute("height", plan.Height), new XAttribute("stretch", plan.Stretch),
        new XAttribute("centreX", plan.Centre.X), new XAttribute("centreY", plan.Centre.Y), new XAttribute("oddRows", oddRows),
        new XAttribute("scaleHeights", plan.ScaleHeights), new XAttribute("resources", plan.Resources), new XAttribute("objects", plan.Objects),
        new XAttribute("seed", plan.Seed), new XAttribute("ground", grounds.FirstOrDefault(e => e.Id == plan.FillPattern)?.Key ?? ""),
        new XAttribute("elevation", plan.FillHeight), new XAttribute("blend", plan.Blend));

    protected override void LoadPreset(XElement body)
    {
        int I(string name, int fallback) => int.TryParse((string?)body.Attribute(name), NumberStyles.Integer, CultureInfo.InvariantCulture, out int v) ? v : fallback;
        bool B(string name) => (bool?)body.Attribute(name) ?? false;
        oddRows = B("oddRows");
        var p = plan with
        {
            Width = Math.Max(1, I("width", plan.Width)), Height = Math.Max(1, I("height", plan.Height)), ScaleHeights = B("scaleHeights"),
            Resources = Enum.TryParse<ResourceRule>((string?)body.Attribute("resources"), out var r) ? r : ResourceRule.PerCell,
            Objects = Enum.TryParse<ObjectRule>((string?)body.Attribute("objects"), out var o) ? o : ObjectRule.Number,
            Seed = I("seed", plan.Seed), FillHeight = I("elevation", plan.FillHeight), Blend = Math.Max(0, I("blend", plan.Blend)),
            FillPattern = Context.Registry.TryGet(BaseKinds.Pattern, (string?)body.Attribute("ground") ?? "", out var ground) ? ground.Id : plan.FillPattern,
        };
        p = p.WithCentre(new MapPos(I("centreX", p.Centre.X), I("centreY", p.Centre.Y))) with { Stretch = B("stretch") };
        Set(p);
    }

    protected override void OnClosing() => Context.MapEdited -= MapEdited;
}

/// <summary>
/// What the last Apply of Resize map left out, for the dialog that opens again on the new map.
/// </summary>
internal static class ResizeDialogs
{
    public static IReadOnlyList<ResizeNote>? Pending { get; set; }
}
