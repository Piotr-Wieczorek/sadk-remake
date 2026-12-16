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
/// user's brushes) in groups, each group's brushes by name, narrowed by the object list's biome (the drop-down at the top, shared
/// with the Objects tab) and a search (<see cref="BrushListing"/>); New, Duplicate and Delete (Reset for the user's changed copy of
/// the game's or a mod's brush), and what the chosen brush paints, per category its strength and entries. A brush is changed in the
/// brush editor (Edit, Brush editor, Ctrl + B; a double click on a brush; <see cref="Brushes.BrushEditor"/>), beside the object
/// list. Choosing a brush sets <see cref="EditorPick.Brush"/> and switches to the Brushes mode.
/// </summary>
[ModApi(Since = "0.3")]
public sealed partial class BrushesTab : VBoxContainer
{
    /// <summary>
    /// The tab's id in <see cref="MapEditorParts.Tabs"/>.
    /// </summary>
    public const string TabId = "core.mapeditor.brushes";

    readonly EditorContext c = null!;
    readonly OptionButton biomes = null!;
    readonly LineEdit search = null!;
    readonly Tree list = null!;
    readonly Label summary = null!;
    // the groups opened by hand while the editor runs (the chosen brush's group is open too, every group while searching)
    readonly HashSet<string> open = new(StringComparer.Ordinal);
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

        var biomeRow = new HBoxContainer();
        biomeRow.AddChild(new Label { Text = "!core.mapeditor.objects.biome", CustomMinimumSize = new Vector2(70, 0) });
        biomes = new OptionButton { SizeFlagsHorizontal = SizeFlags.ExpandFill, FitToLongestItem = false, ClipText = true };
        biomes.AddItem(Locale.Fetch("!core.mapeditor.biome.all"));
        foreach (var b in c.ObjectData.Biomes) biomes.AddItem(Locale.Fetch(b.Text));
        biomes.ItemSelected += i => c.Objects.Biome = i <= 0 ? null : c.ObjectData.Biomes[(int)i - 1].Id;
        biomeRow.AddChild(biomes);
        AddChild(biomeRow);

        search = new LineEdit { PlaceholderText = "!core.mapeditor.brushes.search", ClearButtonEnabled = true };
        search.TextChanged += _ => Refill();
        AddChild(search);

        list = new Tree
        {
            HideRoot = true, SizeFlagsVertical = SizeFlags.ExpandFill, AutoTranslateMode = AutoTranslateModeEnum.Disabled,
            SelectMode = Tree.SelectModeEnum.Single, CustomMinimumSize = new Vector2(0, 140),
        };
        list.ItemSelected += () =>
        {
            if (filling || list.GetSelected() is not { } item || IdOf(item) is not { } id) return;
            c.Pick.Brush = id;
            if (c.ModeId != Modes.BrushesMode.Id) c.SetMode(Modes.BrushesMode.Id);
        };
        list.ItemActivated += () =>
        {
            if (list.GetSelected() is { } item && IdOf(item) is not null) Edit();
        };
        list.ItemCollapsed += item =>
        {
            if (filling || GroupMeta(item) is not { } group || search.Text.Trim().Length > 0) return;
            if (item.Collapsed) open.Remove(group);
            else open.Add(group);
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
        c.Objects.BiomeChanged += BiomeChanged;
        TreeExiting += () =>
        {
            c.Brushes.Changed -= Refill;
            c.Pick.Changed -= Refill;
            c.Objects.BiomeChanged -= BiomeChanged;
        };
        BiomeChanged();
        Fill();
    }

    Brush? Chosen => c.Brushes.Get(c.Pick.Brush);

    // a brush's row holds its id, a group's row the group behind a line break (ids have none)
    static string? IdOf(TreeItem item) => item.GetMetadata(0).AsString() is { Length: > 0 } s && !s.StartsWith('\n') ? s : null;

    static string? GroupMeta(TreeItem item) => item.GetMetadata(0).AsString() is { Length: > 1 } s && s.StartsWith('\n') ? s[1..] : null;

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

    // the biome chosen here or in the Objects tab: the drop-down shows it, the list follows it
    void BiomeChanged()
    {
        int at = c.Objects.Biome is { } id ? c.ObjectData.Biomes.ToList().FindIndex(b => b.Id == id) + 1 : 0;
        if (biomes.Selected != at) biomes.Select(at);
        Refill();
    }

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
            var root = list.CreateItem();
            bool searching = search.Text.Trim().Length > 0;
            var chosen = Chosen;
            TreeItem? selected = null;
            foreach (var (group, text, brushes) in BrushListing.Groups(c, c.Objects.Biome, search.Text))
            {
                var branch = list.CreateItem(root);
                branch.SetText(0, $"{text} ({brushes.Count})");
                branch.SetSelectable(0, false);
                branch.SetMetadata(0, "\n" + group);
                bool hasChosen = chosen is not null && brushes.Contains(chosen);
                branch.Collapsed = !searching && !open.Contains(group) && !hasChosen;
                foreach (var b in brushes)
                {
                    string source = c.Brushes.IsChangedCopy(b) ? "changed" : b.Source.ToString().ToLowerInvariant();
                    var item = list.CreateItem(branch);
                    item.SetText(0, $"{b.Name}  ({Locale.Fetch($"!core.mapeditor.brushes.source.{source}")})");
                    item.SetTooltipText(0, b.Id);
                    item.SetMetadata(0, b.Id);
                    if (b == chosen) selected = item;
                }
            }
            if (selected is not null)
            {
                selected.Select(0);
                list.ScrollToItem(selected);
            }
            summary.Text = chosen is { } brush ? Summary(c, brush) : Locale.Fetch("!core.mapeditor.brushes.none");
        }
        finally { filling = false; }
    }

    /// <summary>
    /// What a brush paints, in a few lines: its group, how it paints, then per category its strength (Spread) and its entries.
    /// </summary>
    public static string Summary(EditorContext c, Brush b)
    {
        var lines = new List<string>
        {
            Locale.Localize(BrushListing.GroupOf(c.Brushes, b)),
            Locale.Fetch($"!core.mapeditor.brushes.form.{b.Form.ToString().ToLowerInvariant()}"),
        };
        foreach (var (section, entries) in BrushGroups.Of(c, b))
        {
            string strength = b.Form == BrushForm.Spread
                ? string.Format(System.Globalization.CultureInfo.InvariantCulture, " {0:0} %", b.StrengthOf(section.Id)) : "";
            lines.Add($"{Locale.Fetch(section.Text)}{strength}: {string.Join(", ", entries.Select(e => e.Entry.Name))}");
        }
        return string.Join("\n", lines);
    }
}
