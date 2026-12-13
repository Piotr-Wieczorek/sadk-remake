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
/// user's brushes), New, Duplicate and Delete (Reset for the user's changed copy of the game's or a mod's brush), and what the chosen
/// brush paints, per category its strength and entries. A brush is changed in the brush editor (Edit, Brush editor, Ctrl + B; a
/// double click on a brush; <see cref="Brushes.BrushEditor"/>), beside the object list. Choosing a brush sets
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
    readonly Label summary = null!;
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
        list.ItemActivated += _ => Edit();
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
        var edit = new Button { Text = "!core.mapeditor.brusheditor.open", TooltipText = "!core.mapeditor.brusheditor.open.tip" };
        edit.Pressed += Edit;
        AddChild(edit);
        summary = new Label
        {
            AutowrapMode = TextServer.AutowrapMode.WordSmart, AutoTranslateMode = AutoTranslateModeEnum.Disabled, SizeFlagsVertical = SizeFlags.ExpandFill,
            VerticalAlignment = VerticalAlignment.Top,
        };
        AddChild(summary);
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

    // the brush editor, on the chosen brush
    void Edit() => c.OpenDialog(Brushes.BrushEditor.DialogId);

    static void AddButton(HBoxContainer row, string text, Action pressed)
    {
        var b = new Button { Text = text, SizeFlagsHorizontal = SizeFlags.ExpandFill, ClipText = true };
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
                string source = c.Brushes.IsChangedCopy(b) ? "changed" : b.Source.ToString().ToLowerInvariant();
                int i = list.AddItem($"{b.Name}  ({Locale.Fetch($"!core.mapeditor.brushes.source.{source}")})");
                list.SetItemTooltip(i, b.Id);
                if (b.Id == c.Pick.Brush) list.Select(i);
            }
            summary.Text = Chosen is { } brush ? Summary(c, brush) : Locale.Fetch("!core.mapeditor.brushes.none");
        }
        finally { filling = false; }
    }

    /// <summary>
    /// What a brush paints, in a few lines: how it paints, then per category its strength (Spread) and its entries.
    /// </summary>
    public static string Summary(EditorContext c, Brush b)
    {
        var lines = new List<string> { Locale.Fetch($"!core.mapeditor.brushes.form.{b.Form.ToString().ToLowerInvariant()}") };
        foreach (var (section, entries) in BrushGroups.Of(c, b))
        {
            string strength = b.Form == BrushForm.Spread
                ? string.Format(System.Globalization.CultureInfo.InvariantCulture, " {0:0} %", b.StrengthOf(section.Id)) : "";
            lines.Add($"{Locale.Fetch(section.Text)}{strength}: {string.Join(", ", entries.Select(e => e.Entry.Name))}");
        }
        return string.Join("\n", lines);
    }
}
