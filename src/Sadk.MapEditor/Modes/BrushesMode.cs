using Core.MapEditor.Objects;
using Godot;
using Sadk.Engine.Simulation;
using Sadk.Engine.Text;

namespace Core.MapEditor.Modes;

/// <summary>
/// Brushes (B; docs/remake/map-editor.md §4.3): paints the brush chosen in the brush list (<see cref="EditorPick.Brush"/>).
/// Options: radius, probability, and the categories the brush paints (the object list's sections of its entries), each one
/// switchable for the strokes. Left click and drag paint; right click and drag remove, inside the circle, what the brush paints
/// (as Add's right click). A held button paints again whenever the cursor reaches another vertex.
/// <para>
/// The brush paints in its form (<see cref="Brush.Form"/>, an entry of <see cref="BrushForms.Registry"/>: core.mapeditor's
/// <see cref="SpreadForm"/>, the draft's brush over the tools' circle, and <see cref="ScatterForm"/>, the original's scatter
/// <c>ScatterAtCursor</c> S 00602f20; a mod's), which draws the cursor too (<see cref="BrushForm.Cursor"/>).
/// </para>
/// </summary>
public sealed class BrushesMode : EditorMode
{
    /// <summary>
    /// The mode's id.
    /// </summary>
    public const string Id = "core.mapeditor.brushes";

    static readonly Color Orange = new(1f, 0.6f, 0.15f);

    /// <summary>
    /// The categories (section ids) switched off for the strokes, kept while the editor runs.
    /// </summary>
    public static HashSet<string> SwitchedOff { get; } = new(StringComparer.Ordinal);

    /// <summary>
    /// The Brushes mode's choices kept between sessions and runs (<see cref="ToolMemory"/>): the brush chosen and the categories
    /// switched off. The radius, the probability and "allow replacements" are kept with the options the modes share
    /// (<see cref="EditorSettings.KeepTools"/>).
    /// </summary>
    internal static void Keep(EditorContext c)
    {
        c.Memory.Keep("brushes.chosen", () => c.Pick.Brush, v => c.Pick.Brush = v.Length > 0 ? c.Brushes.Follow(v) : null);
        c.Memory.Keep("brushes.off", () => string.Join("|", SwitchedOff.Order(StringComparer.Ordinal)), v =>
        {
            SwitchedOff.Clear();
            foreach (var id in v.Split('|', StringSplitOptions.RemoveEmptyEntries)) SwitchedOff.Add(id);
        });
    }

    int button;
    FinePos? last;
    VBoxContainer? categories;

    public BrushesMode(EditorContext context) : base(context)
    {
        context.Pick.Changed += BrushChanged;
        context.Brushes.Changed += BrushChanged;
    }

    Brush? Brush => Context.Brushes.Get(Context.Pick.Brush);

    public override bool HasRadius => BrushForms.Of(Brush?.Form).HasRadius;

    public override string Help => "!core.mapeditor.brushes.help";

    protected override Color CursorColour => Orange;

    void BrushChanged()
    {
        RedrawCursor();
        FillCategories();
    }

    public override Control? Options()
    {
        var box = new VBoxContainer();
        var name = new Label { AutowrapMode = TextServer.AutowrapMode.WordSmart, AutoTranslateMode = Node.AutoTranslateModeEnum.Disabled };
        box.AddChild(name);
        var editor = new Button { Text = "!core.mapeditor.brusheditor.open", TooltipText = "!core.mapeditor.brusheditor.open.tip" };
        editor.Pressed += () => Context.OpenDialog(Brushes.BrushEditor.DialogId);
        box.AddChild(editor);
        box.AddChild(OptionRows.Slider("!core.mapeditor.option.radius", 0, ToolOptions.MaxRadius,
            () => Context.Tools.Radius, v => Context.Tools.Radius = v, Context.Tools));
        box.AddChild(OptionRows.Slider("!core.mapeditor.option.probability", 1, 100,
            () => Context.Tools.Probability, v => Context.Tools.Probability = v, Context.Tools));
        box.AddChild(OptionRows.Check("!core.mapeditor.add.replace", Context.Objects.Replace, on => Context.Objects.Replace = on));
        categories = new VBoxContainer();
        box.AddChild(categories);
        void ShowName() => name.Text = Brush is { } b
            ? string.Format(Locale.Fetch("!core.mapeditor.brushes.chosen"), b.Name, Locale.Fetch(BrushForms.Of(b.Form).Text))
            : Locale.Fetch("!core.mapeditor.brushes.none");
        ShowName();
        Context.Pick.Changed += ShowName;
        Context.Brushes.Changed += ShowName;
        name.TreeExiting += () =>
        {
            Context.Pick.Changed -= ShowName;
            Context.Brushes.Changed -= ShowName;
        };
        FillCategories();
        return box;
    }

    // a check box per category the brush paints
    void FillCategories()
    {
        if (categories is null || !GodotObject.IsInstanceValid(categories)) return;
        foreach (var child in categories.GetChildren()) child.QueueFree();
        if (Brush is not { } b) return;
        foreach (var section in Groups(b, all: true).Select(g => g.Section).Distinct())
        {
            var id = section.Id;
            categories.AddChild(OptionRows.Check(section.Text, !SwitchedOff.Contains(id), on =>
            {
                if (on) SwitchedOff.Remove(id);
                else SwitchedOff.Add(id);
            }));
        }
    }

    protected override MeshInstance3D? MakeCursor(EditorPoint at) =>
        BrushForms.Of(Brush?.Form).Cursor(new BrushPaint(Context, Brush ?? NoBrush, at, []));

    // the cursor's brush while none is chosen: nothing to paint, the tools' circle drawn
    static readonly Brush NoBrush = new("", "", BrushSource.Mod);

    public override bool Input(InputEvent e, EditorPoint? at)
    {
        if (e is not InputEventMouseButton { ButtonIndex: MouseButton.Left or MouseButton.Right } b) return false;
        int which = b.ButtonIndex == MouseButton.Left ? 1 : -1;
        if (!b.Pressed)
        {
            if (which != button) return false;
            button = 0;
            EndStroke();
            return true;
        }
        if (at is not { } p) return false;
        if (Brush is null)
        {
            Context.Say("!core.mapeditor.brushes.choose");
            return true;
        }
        button = which;
        BeginStroke("!core.mapeditor.mode.brushes");
        Apply(p);
        return true;
    }

    public override void Process(double delta, EditorPoint? at)
    {
        base.Process(delta, at);
        if (button != 0 && at is { } p && p.Vertex != last) Apply(p);
    }

    // one application inside the held stroke: a failure takes the stroke back and lets go of the button
    void Apply(EditorPoint at)
    {
        if (!Guarded("!core.mapeditor.mode.brushes", () => ApplyAt(at))) button = 0;
    }

    void ApplyAt(EditorPoint at)
    {
        last = at.Vertex;
        if (Brush is not { } brush) return;
        var groups = Groups(brush, all: false);
        // nothing is painted that the map's format has no place for; it may still be taken away
        if (button > 0)
        {
            foreach (var (section, entries) in groups) entries.RemoveAll(x => ObjectTools.WhyNot(Context, section, x.Entry) is not null);
            groups.RemoveAll(g => g.Entries.Count == 0);
        }
        if (button < 0)
        {
            // on the detailed grid: a doodad goes when its vertex is in the circle, an object on cells when its cell is nearest
            var area = ObjectArea.OfVertices(new BrushPaint(Context, brush, at, groups).Vertices().Select(x => x.Vertex), Context.Map.Width, Context.Map.Height);
            foreach (var (section, entries) in groups)
            {
                var ids = entries.Select(x => x.Entry.Id).ToHashSet();
                section.Take(Context, area, ids.Contains);
            }
        }
        else BrushForms.Of(brush.Form).Paint(new BrushPaint(Context, brush, at, groups));
        Context.Edit.Show();
    }

    /// <summary>
    /// The brush's entries by category: each resolved to the object list's section that lists it (the first that does, in the
    /// list's order), the switched-off categories left out unless <paramref name="all"/>. An entry the registry or no section
    /// has is left out.
    /// </summary>
    List<(ObjectSection Section, List<(ObjectEntry Entry, float Weight)> Entries)> Groups(Brush brush, bool all) =>
        BrushGroups.Of(Context, brush).Where(g => all || !SwitchedOff.Contains(g.Section.Id)).ToList();

    public override void Dispose()
    {
        Context.Pick.Changed -= BrushChanged;
        Context.Brushes.Changed -= BrushChanged;
        base.Dispose();
    }
}
