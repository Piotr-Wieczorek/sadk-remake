using Godot;
using Sadk.Engine;
using Sadk.Engine.Registry;
using Sadk.Engine.Text;

namespace Core.MapEditor.Objects;

/// <summary>
/// A brush's entries by the object list's sections they belong to (the categories it paints, map-editor.md §4.2).
/// </summary>
[ModApi(Since = "0.3")]
public static class BrushGroups
{
    /// <summary>
    /// The brush's entries grouped by section, the sections in the order the brush first names them, the entries in its order;
    /// an entry the registry or no section has is left out.
    /// </summary>
    public static List<(ObjectSection Section, List<(ObjectEntry Entry, float Weight)> Entries)> Of(EditorContext c, Brush brush)
    {
        var groups = new List<(ObjectSection Section, List<(ObjectEntry Entry, float Weight)> Entries)>();
        foreach (var be in brush.Entries)
        {
            if (Brush.Resolve(c.Registry, be) is not { } re || SectionOf(c, re) is not { } hit) continue;
            int at = groups.FindIndex(g => g.Section == hit.Section);
            if (at < 0)
            {
                groups.Add((hit.Section, new()));
                at = groups.Count - 1;
            }
            groups[at].Entries.Add((hit.Entry, be.Weight));
        }
        return groups;
    }

    /// <summary>
    /// The first section of the object list that lists a registry entry, with its entry there; null when none does.
    /// </summary>
    public static (ObjectSection Section, ObjectEntry Entry)? SectionOf(EditorContext c, RegistryEntry e)
    {
        foreach (var s in ObjectParts.Sections.All)
            if (s.Find(c, e.Key) is { } oe && oe.Entry == e) return (s, oe);
        return null;
    }
}

/// <summary>
/// The left panel's Brushes tab (docs/remake/map-editor.md §4.2): the brush list (the original's scatter presets, the mods' and the
/// user's brushes), New, Duplicate and Delete, and the chosen brush's settings: its name, its form (Spread or the original's
/// Scatter), the scatter distance, and per category its entries with their weights; "Add the chosen entry" adds the entry chosen
/// in the object list. Every change is kept in the user folder at once (<see cref="BrushStore.Save"/>). Choosing a brush sets
/// <see cref="EditorPick.Brush"/> and switches to the Brushes mode.
/// </summary>
[ModApi(Since = "0.3")]
public sealed partial class BrushesTab : VBoxContainer
{
    /// <summary>
    /// The tab's id in <see cref="MapEditorParts.Tabs"/>.
    /// </summary>
    public const string TabId = "core.mapeditor.brushes";

    readonly EditorContext c = null!;
    readonly ItemList list = null!;
    readonly VBoxContainer settings = null!;
    bool dirty, filling;

    /// <summary>
    /// For Godot, which makes a node type's objects itself in some cases.
    /// </summary>
    public BrushesTab() { }

    public BrushesTab(EditorContext c)
    {
        this.c = c;
        Name = "Brushes";
        SizeFlagsVertical = SizeFlags.ExpandFill;
        list = new ItemList { SizeFlagsVertical = SizeFlags.ExpandFill, AutoTranslateMode = AutoTranslateModeEnum.Disabled, CustomMinimumSize = new Vector2(0, 140) };
        list.ItemSelected += i =>
        {
            if (filling) return;
            c.Pick.Brush = c.Brushes.All[(int)i].Id;
            if (c.ModeId != Modes.BrushesMode.Id) c.SetMode(Modes.BrushesMode.Id);
        };
        AddChild(list);
        var buttons = new HBoxContainer();
        AddButton(buttons, "!core.mapeditor.brushes.new", () => Choose(c.Brushes.Create(Locale.Fetch("!core.mapeditor.brushes.newname"))));
        AddButton(buttons, "!core.mapeditor.brushes.duplicate", () =>
        {
            if (Chosen is { } b) Choose(c.Brushes.Duplicate(b, string.Format(Locale.Fetch("!core.mapeditor.brushes.copyof"), b.Name)));
        });
        AddButton(buttons, "!core.mapeditor.brushes.delete", () =>
        {
            if (Chosen is not { } b) return;
            if (!c.Brushes.Delete(b)) c.Say("!core.mapeditor.brushes.cannotdelete");
            else if (c.Brushes.Get(b.Id) is null) c.Pick.Brush = null;
        });
        AddChild(buttons);
        var scroll = new ScrollContainer { SizeFlagsVertical = SizeFlags.ExpandFill, HorizontalScrollMode = ScrollContainer.ScrollMode.Disabled };
        settings = new VBoxContainer { SizeFlagsHorizontal = SizeFlags.ExpandFill };
        scroll.AddChild(settings);
        AddChild(scroll);
        c.Brushes.Changed += Refill;
        c.Pick.Changed += Refill;
        TreeExiting += () =>
        {
            c.Brushes.Changed -= Refill;
            c.Pick.Changed -= Refill;
        };
        Fill();
    }

    Brush? Chosen => c.Brushes.Get(c.Pick.Brush);

    static void AddButton(HBoxContainer row, string text, Action pressed)
    {
        var b = new Button { Text = text, SizeFlagsHorizontal = SizeFlags.ExpandFill };
        b.Pressed += pressed;
        row.AddChild(b);
    }

    void Choose(Brush b)
    {
        c.Pick.Brush = b.Id;
        dirty = true;
    }

    void Refill() => dirty = true;

    public override void _Process(double delta)
    {
        if (!dirty || c is null) return;
        dirty = false;
        Fill();
    }

    void Fill()
    {
        filling = true;
        try
        {
            list.Clear();
            foreach (var b in c.Brushes.All)
            {
                int i = list.AddItem($"{b.Name}  ({Locale.Fetch($"!core.mapeditor.brushes.source.{b.Source.ToString().ToLowerInvariant()}")})");
                list.SetItemTooltip(i, b.Id);
                if (b.Id == c.Pick.Brush) list.Select(i);
            }
            foreach (var child in settings.GetChildren()) child.QueueFree();
            if (Chosen is { } brush) Settings(brush);
        }
        finally { filling = false; }
    }

    // the chosen brush's settings
    void Settings(Brush b)
    {
        var name = new LineEdit { Text = b.Name };
        name.TextSubmitted += t => Change(b, () => b.Name = t.Trim().Length > 0 ? t.Trim() : b.Name);
        name.FocusExited += () => { if (name.Text.Trim() != b.Name && name.Text.Trim().Length > 0) Change(b, () => b.Name = name.Text.Trim()); };
        settings.AddChild(Row("!core.mapeditor.brushes.name", name));
        var form = new OptionButton();
        foreach (var f in Enum.GetValues<BrushForm>()) form.AddItem(Locale.Fetch($"!core.mapeditor.brushes.form.{f.ToString().ToLowerInvariant()}"), (int)f);
        form.Select((int)b.Form);
        form.ItemSelected += i => Change(b, () => b.Form = (BrushForm)(int)i);
        settings.AddChild(Row("!core.mapeditor.brushes.form", form));
        if (b.Form == BrushForm.Scatter)
        {
            var size = new SpinBox { MinValue = 0, MaxValue = 64, Step = 1, Value = b.Size };
            size.ValueChanged += v => Change(b, () => b.Size = (int)v);
            settings.AddChild(Row("!core.mapeditor.brushes.size", size));
        }
        foreach (var (section, entries) in BrushGroups.Of(c, b))
        {
            settings.AddChild(new Label { Text = section.Text, Modulate = new Color(1, 0.85f, 0.5f) });
            foreach (var (entry, weight) in entries)
            {
                var row = new HBoxContainer();
                row.AddChild(new Label
                {
                    Text = entry.Name, SizeFlagsHorizontal = SizeFlags.ExpandFill, ClipText = true, TooltipText = entry.Id,
                    AutoTranslateMode = AutoTranslateModeEnum.Disabled,
                });
                var spin = new SpinBox { MinValue = 0, MaxValue = 100, Step = 0.05, Value = weight, CustomMinimumSize = new Vector2(80, 0) };
                var e = entry;
                spin.ValueChanged += v => Change(b, () =>
                {
                    int at = b.Entries.FindIndex(x => x.Key == e.Id && x.Kind == e.Entry?.Kind.Name);
                    if (at >= 0) b.Entries[at] = b.Entries[at] with { Weight = (float)v };
                }, refill: false);
                row.AddChild(spin);
                var remove = new Button { Text = "×", TooltipText = "!core.mapeditor.brushes.removeentry" };
                remove.Pressed += () => Change(b, () => b.Entries.RemoveAll(x => x.Key == e.Id && x.Kind == e.Entry?.Kind.Name));
                row.AddChild(remove);
                settings.AddChild(row);
            }
        }
        var add = new Button { Text = "!core.mapeditor.brushes.addentry" };
        add.Pressed += () =>
        {
            if (c.Objects.Entry?.Entry is not { } re)
            {
                c.Say("!core.mapeditor.objects.choose");
                return;
            }
            if (b.Entries.Exists(x => x.Key == re.Key && x.Kind == re.Kind.Name)) return;
            // a new entry's weight: one share (Spread), the original presets' 0.2 (Scatter: the chance it is left out)
            Change(b, () => b.Entries.Add(new BrushEntry(re.Kind.Name, re.Key, b.Form == BrushForm.Scatter ? 0.2f : 1f)));
        };
        settings.AddChild(add);
    }

    static HBoxContainer Row(string text, Control control)
    {
        var row = new HBoxContainer();
        row.AddChild(new Label { Text = text, CustomMinimumSize = new Vector2(80, 0) });
        control.SizeFlagsHorizontal = SizeFlags.ExpandFill;
        row.AddChild(control);
        return row;
    }

    void Change(Brush b, Action change, bool refill = true)
    {
        change();
        c.Brushes.Save(b);
        if (!refill) dirty = false;
    }
}
