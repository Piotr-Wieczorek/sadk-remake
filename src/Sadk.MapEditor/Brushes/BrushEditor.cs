using System.Globalization;
using Core.MapEditor.Dialogs;
using Core.MapEditor.Objects;
using Godot;
using Sadk.Engine;
using Sadk.Engine.Registry;
using Sadk.Engine.Text;

namespace Core.MapEditor.Brushes;

/// <summary>
/// Edit, Brush editor (Ctrl + B; docs/remake/map-editor.md §4.2, Brushes; the maintainer's tester, 2026-12-13: "DnG brush editor
/// is much quicker"): one window, laid out after DnG-AdK-Mapedit's brush editor, in which a brush is made and changed without
/// leaving it.
/// <list type="bullet">
/// <item><b>Left</b>, the brush list (<see cref="BrushStore"/>) in groups, each group's brushes by name, narrowed by the object
/// list's biome (the drop-down above it, shared with the Objects and Brushes tabs) and a search (<see cref="BrushListing"/>): New,
/// Duplicate, Delete (Reset for the user's changed copy of the game's or a mod's brush, which brings theirs back).</item>
/// <item><b>Middle</b>, the chosen brush: its name (a brush of the user's own takes the id and file of its name,
/// <see cref="BrushStore.Save"/>), its group (a known group from the menu beside it, or a new one typed in; empty: its source's), how it paints (spread over the circle or the original's scatter, with its
/// distance), and per category it paints (the object list's sections: textures, deposits, doodads, blocking doodads, animals,
/// caves, ambient sounds, …) the category's <b>strength</b> (Spread: the share of the places that get one of its entries, DnG's
/// strength of its elements and of its patterns) and its entries, each with its <b>weight</b> (slider and number) and its share of
/// the category, and a button that takes it out.</item>
/// <item><b>Right</b>, the object list as a tree of its sections (the object list's biome, or every biome while searching): an
/// entry is added by dragging it into the middle, by a double click, or with the button below; "Add the object list's chosen
/// entry" adds the left panel's choice.</item>
/// </list>
/// Every change holds for the next stroke at once (the Brushes mode paints the brush as it stands) and is written to the user
/// folder a moment after the last change and when the window closes. Changing the game's or a mod's brush keeps the user's copy of
/// it under its id (<see cref="BrushStore.Save"/>).
/// </summary>
[ModApi(Since = "0.3")]
public sealed class BrushEditor(EditorContext context) : EditDialog(context, "!core.mapeditor.brusheditor")
{
    /// <summary>
    /// The dialog's id (<see cref="MapEditorParts.Dialogs"/>; <c>core.mapeditor.dialog?id=core.mapeditor.brusheditor</c>).
    /// </summary>
    public const string DialogId = "core.mapeditor.brusheditor";

    /// <summary>
    /// How long after the last change a brush is written, in seconds.
    /// </summary>
    public static double SaveDelay { get; set; } = 0.6;

    /// <summary>
    /// The highest weight the sliders offer (the number beside each takes more).
    /// </summary>
    public static double MaxSliderWeight { get; set; } = 10;

    static readonly Color HeadingColour = new(1, 0.85f, 0.5f);

    ItemList? list;
    // the brush of each row of the list, null for a group's heading
    readonly List<Brush?> rows = new();
    OptionButton? biomes;
    LineEdit? listSearch;
    VBoxContainer? categories;
    LineEdit? name;
    LineEdit? group;
    MenuButton? groupMenu;
    OptionButton? form;
    SpinBox? size;
    Label? sizeLabel;
    Label? origin;
    Button? deleteButton;
    LineEdit? search;
    Tree? tree;
    Godot.Timer? saveTimer;
    Brush? pending;
    bool filling, saving;
    readonly Dictionary<TreeItem, (ObjectSection Section, ObjectEntry Entry)> treeEntries = new();
    readonly HashSet<string> openSections = new(StringComparer.Ordinal);
    // each category's share labels, refreshed when a weight changes
    readonly List<(string Section, List<(BrushEntry Entry, Label Share)> Rows)> shares = new();

    protected override bool HasWhere => false;
    protected override bool HasApply => false;
    protected override bool CanCollect => false;
    protected override bool AppliesAsEdit => false;
    protected override Vector2I Size => new(1120, 720);

    protected override string? Apply(EditScope where) => null;

    Brush? Chosen => Context.Brushes.Get(Context.Pick.Brush);

    protected override Control BuildContent()
    {
        var root = new HBoxContainer { SizeFlagsVertical = Control.SizeFlags.ExpandFill, CustomMinimumSize = new Vector2(0, 560) };
        root.AddThemeConstantOverride("separation", 10);
        root.AddChild(BuildList());
        root.AddChild(new VSeparator());
        root.AddChild(BuildBrush());
        root.AddChild(new VSeparator());
        root.AddChild(BuildTree());
        saveTimer = new Godot.Timer { OneShot = true, WaitTime = SaveDelay };
        saveTimer.Timeout += SaveNow;
        root.AddChild(saveTimer);
        Context.Brushes.Changed += StoreChanged;
        Context.Pick.Changed += PickChanged;
        Context.Objects.BiomeChanged += BiomeChanged;
        FillList();
        ShowBrush();
        FillTree();
        return root;
    }

    protected override void OnClosing()
    {
        SaveNow();
        Context.Brushes.Changed -= StoreChanged;
        Context.Pick.Changed -= PickChanged;
        Context.Objects.BiomeChanged -= BiomeChanged;
    }

    // the biome chosen here or in a tab: the drop-down shows it, the brush list and the object tree follow it
    void BiomeChanged()
    {
        if (biomes is not null)
        {
            int at = Context.Objects.Biome is { } id ? Context.ObjectData.Biomes.ToList().FindIndex(b => b.Id == id) + 1 : 0;
            if (biomes.Selected != at) biomes.Select(at);
        }
        FillList();
        FillTree();
    }

    // ── The brush list ───────────────────────────────────────────────────────────────────────────────────────────────

    VBoxContainer BuildList()
    {
        var box = new VBoxContainer { CustomMinimumSize = new Vector2(270, 0) };
        box.AddChild(Heading("!core.mapeditor.brusheditor.brushes"));
        biomes = new OptionButton { SizeFlagsHorizontal = Control.SizeFlags.ExpandFill, FitToLongestItem = false, ClipText = true,
            TooltipText = Locale.Fetch("!core.mapeditor.objects.biome") };
        biomes.AddItem(Locale.Fetch("!core.mapeditor.biome.all"));
        foreach (var b in Context.ObjectData.Biomes) biomes.AddItem(Locale.Fetch(b.Text));
        int biomeAt = Context.Objects.Biome is { } chosenBiome ? Context.ObjectData.Biomes.ToList().FindIndex(b => b.Id == chosenBiome) + 1 : 0;
        biomes.Select(biomeAt);
        biomes.ItemSelected += i => Context.Objects.Biome = i <= 0 ? null : Context.ObjectData.Biomes[(int)i - 1].Id;
        box.AddChild(biomes);
        listSearch = new LineEdit { PlaceholderText = Locale.Fetch("!core.mapeditor.brushes.search"), ClearButtonEnabled = true };
        listSearch.TextChanged += _ => FillList();
        box.AddChild(listSearch);
        list = new ItemList { SizeFlagsVertical = Control.SizeFlags.ExpandFill, AutoTranslateMode = Node.AutoTranslateModeEnum.Disabled };
        list.ItemSelected += i =>
        {
            if (filling || (int)i >= rows.Count || rows[(int)i] is not { } chosen) return;
            SaveNow();
            Context.Pick.Brush = chosen.Id;
        };
        box.AddChild(list);
        var buttons = new HBoxContainer();
        Add(buttons, "!core.mapeditor.brushes.new", () => Choose(Context.Brushes.Create(Locale.Fetch("!core.mapeditor.brushes.newname"))));
        Add(buttons, "!core.mapeditor.brushes.duplicate", () =>
        {
            if (Chosen is not { } b) return;
            SaveNow();
            Choose(Context.Brushes.Duplicate(b, string.Format(Locale.Fetch("!core.mapeditor.brushes.copyof"), b.Name)));
        });
        deleteButton = Add(buttons, "!core.mapeditor.brushes.delete", Delete);
        box.AddChild(buttons);
        return box;
    }

    static Button Add(HBoxContainer row, string text, Action pressed)
    {
        var b = new Button { Text = Locale.Fetch(text), SizeFlagsHorizontal = Control.SizeFlags.ExpandFill };
        b.Pressed += pressed;
        row.AddChild(b);
        return b;
    }

    static Label Heading(string text) => new() { Text = Locale.Fetch(text), Modulate = HeadingColour, ClipText = true };

    void Choose(Brush b)
    {
        Context.Pick.Brush = b.Id;
        FillList();
        ShowBrush();
    }

    void Delete()
    {
        if (Chosen is not { } b) return;
        pending = null;
        saveTimer?.Stop();
        bool reset = Context.Brushes.IsChangedCopy(b);
        if (!Context.Brushes.Delete(b))
        {
            Say("!core.mapeditor.brushes.cannotdelete");
            return;
        }
        Say(reset ? "!core.mapeditor.brusheditor.reset.done" : "!core.mapeditor.brusheditor.deleted");
        if (Context.Brushes.Get(b.Id) is null) Context.Pick.Brush = null;
        FillList();
        ShowBrush();
    }

    void FillList()
    {
        if (list is null) return;
        filling = true;
        try
        {
            list.Clear();
            rows.Clear();
            foreach (var (_, text, brushes) in BrushListing.Groups(Context, Context.Objects.Biome, listSearch?.Text ?? ""))
            {
                int heading = list.AddItem($"{text} ({brushes.Count})", selectable: false);
                list.SetItemCustomFgColor(heading, HeadingColour);
                rows.Add(null);
                foreach (var b in brushes)
                {
                    string source = Context.Brushes.IsChangedCopy(b) ? "changed" : b.Source.ToString().ToLowerInvariant();
                    int i = list.AddItem($"    {b.Name}  ({Locale.Fetch($"!core.mapeditor.brushes.source.{source}")})");
                    list.SetItemTooltip(i, b.Id);
                    rows.Add(b);
                    if (b.Id == Context.Pick.Brush)
                    {
                        list.Select(i);
                        list.EnsureCurrentIsVisible();
                    }
                }
            }
        }
        finally { filling = false; }
    }

    void StoreChanged()
    {
        if (saving) return;
        FillList();
        ShowBrush();
    }

    // the chosen brush changed elsewhere (the brush list, the intent)
    Brush? shown;

    void PickChanged()
    {
        if (Chosen == shown) return;
        FillList();
        ShowBrush();
    }

    // ── The chosen brush ─────────────────────────────────────────────────────────────────────────────────────────────

    VBoxContainer BuildBrush()
    {
        var box = new VBoxContainer { SizeFlagsHorizontal = Control.SizeFlags.ExpandFill, SizeFlagsStretchRatio = 2.2f };
        var grid = new GridContainer { Columns = 2 };
        name = new LineEdit { SizeFlagsHorizontal = Control.SizeFlags.ExpandFill };
        name.TextSubmitted += Rename;
        name.FocusExited += () => Rename(name.Text);
        DialogRows.Row(grid, "!core.mapeditor.brushes.name", name);
        var groupRow = new HBoxContainer { SizeFlagsHorizontal = Control.SizeFlags.ExpandFill };
        group = new LineEdit
        {
            SizeFlagsHorizontal = Control.SizeFlags.ExpandFill, PlaceholderText = Locale.Fetch("!core.mapeditor.brusheditor.group.none"),
            TooltipText = Locale.Fetch("!core.mapeditor.brusheditor.group.tip"),
        };
        group.TextSubmitted += SetGroup;
        group.FocusExited += () => SetGroup(group.Text);
        groupRow.AddChild(group);
        groupMenu = new MenuButton { Text = "▾", Flat = false, TooltipText = Locale.Fetch("!core.mapeditor.brusheditor.group.pick") };
        groupMenu.AboutToPopup += FillGroupMenu;
        groupMenu.GetPopup().IdPressed += id =>
        {
            var known = BrushListing.KnownGroups(Context.Brushes);
            if (id >= 0 && id < known.Count) SetGroup(Locale.Localize(known[(int)id]));
        };
        groupRow.AddChild(groupMenu);
        DialogRows.Row(grid, "!core.mapeditor.brusheditor.group", groupRow);
        form = new OptionButton { SizeFlagsHorizontal = Control.SizeFlags.ExpandFill };
        foreach (var f in Enum.GetValues<BrushForm>()) form.AddItem(Locale.Fetch($"!core.mapeditor.brushes.form.{f.ToString().ToLowerInvariant()}"), (int)f);
        form.ItemSelected += i =>
        {
            if (Chosen is { } b && !filling) Change(b, () => b.Form = (BrushForm)form.GetItemId((int)i), rebuild: true);
        };
        DialogRows.Row(grid, "!core.mapeditor.brushes.form", form);
        size = new SpinBox { MinValue = 0, MaxValue = 64, Step = 1, SizeFlagsHorizontal = Control.SizeFlags.ExpandFill, TooltipText = Locale.Fetch("!core.mapeditor.brusheditor.size.tip") };
        size.ValueChanged += v =>
        {
            if (Chosen is { } b && !filling) Change(b, () => b.Size = (int)v);
        };
        sizeLabel = new Label { Text = Locale.Fetch("!core.mapeditor.brushes.size") };
        grid.AddChild(sizeLabel);
        grid.AddChild(size);
        box.AddChild(grid);
        origin = new Label { AutowrapMode = TextServer.AutowrapMode.WordSmart, AutoTranslateMode = Node.AutoTranslateModeEnum.Disabled, Modulate = new Color(0.8f, 0.85f, 1f) };
        box.AddChild(origin);
        var scroll = new ScrollContainer
        {
            SizeFlagsVertical = Control.SizeFlags.ExpandFill, HorizontalScrollMode = ScrollContainer.ScrollMode.Disabled,
            MouseFilter = Control.MouseFilterEnum.Pass,
        };
        categories = new VBoxContainer { SizeFlagsHorizontal = Control.SizeFlags.ExpandFill, SizeFlagsVertical = Control.SizeFlags.ExpandFill, MouseFilter = Control.MouseFilterEnum.Pass };
        categories.AddThemeConstantOverride("separation", 6);
        scroll.AddChild(categories);
        AcceptDrops(scroll);
        AcceptDrops(categories);
        box.AddChild(scroll);
        return box;
    }

    // the groups the brushes name, offered in the menu beside the group's field
    void FillGroupMenu()
    {
        if (groupMenu is null) return;
        var popup = groupMenu.GetPopup();
        popup.Clear();
        var known = BrushListing.KnownGroups(Context.Brushes);
        for (int i = 0; i < known.Count; i++) popup.AddItem(Locale.Localize(known[i]), i);
    }

    // the group as typed: the shown name of a known group is that group (a text key keeps its translations), other text a group of
    // its own, nothing the brush's source's group
    void SetGroup(string text)
    {
        if (Chosen is not { } b || group is null) return;
        string t = text.Trim();
        string? value = t.Length == 0 ? null
            : BrushListing.KnownGroups(Context.Brushes).FirstOrDefault(g => string.Equals(Locale.Localize(g), t, StringComparison.OrdinalIgnoreCase)) ?? t;
        // the source's group is no group of the brush's own
        if (value == BrushListing.SourceGroupOf(Context.Brushes, b)) value = null;
        group.Text = value is null ? "" : Locale.Localize(value);
        if (value == b.Group) return;
        Change(b, () => b.Group = value);
        FillList();
    }

    void Rename(string text)
    {
        if (Chosen is not { } b || text.Trim() is not { Length: > 0 } t || t == b.Name) return;
        Change(b, () => b.Name = t);
        FillList();
    }

    // the chosen brush's settings and categories, built anew (a brush chosen, an entry added or taken out, the form changed)
    void ShowBrush()
    {
        if (categories is null || name is null || form is null || size is null || origin is null) return;
        foreach (var child in categories.GetChildren()) child.QueueFree();
        shares.Clear();
        var b = shown = Chosen;
        filling = true;
        try
        {
            name.Editable = b is not null;
            if (group is not null) group.Editable = b is not null;
            if (groupMenu is not null) groupMenu.Disabled = b is null;
            form.Disabled = b is null;
            size.Editable = b is not null;
            if (group is not null) group.Text = b?.Group is { Length: > 0 } g ? Locale.Localize(g) : "";
            if (b is null)
            {
                name.Text = "";
                origin.Text = Locale.Fetch("!core.mapeditor.brusheditor.nobrush");
                if (deleteButton is not null) deleteButton.Disabled = true;
                return;
            }
            name.Text = b.Name;
            form.Select(form.GetItemIndex((int)b.Form));
            size.Value = b.Size;
            size.Visible = b.Form == BrushForm.Scatter;
            if (sizeLabel is not null) sizeLabel.Visible = size.Visible;
            bool changedCopy = Context.Brushes.IsChangedCopy(b);
            if (deleteButton is not null)
            {
                deleteButton.Text = Locale.Fetch(changedCopy ? "!core.mapeditor.brusheditor.reset" : "!core.mapeditor.brushes.delete");
                deleteButton.Disabled = b.Source != BrushSource.User;
            }
            origin.Text = Locale.Fetch(changedCopy ? "!core.mapeditor.brusheditor.origin.changed"
                : b.Source == BrushSource.User ? "!core.mapeditor.brusheditor.origin.user" : "!core.mapeditor.brusheditor.origin.base")
                + (b.Form == BrushForm.Scatter ? "\n" + Locale.Fetch("!core.mapeditor.brusheditor.scatter.note") : "");
            foreach (var (section, entries) in BrushGroups.Of(Context, b)) categories.AddChild(CategoryBox(b, section, entries));
            int missing = b.Entries.Count(e => Brush.Resolve(Context.Registry, e) is not { } re || BrushGroups.SectionOf(Context, re) is null);
            if (missing > 0)
                categories.AddChild(new Label
                {
                    Text = string.Format(Locale.Fetch("!core.mapeditor.brusheditor.missing"), missing), AutoTranslateMode = Node.AutoTranslateModeEnum.Disabled,
                    AutowrapMode = TextServer.AutowrapMode.WordSmart, Modulate = new Color(1, 0.6f, 0.5f),
                });
            var drop = new Label
            {
                Text = Locale.Fetch("!core.mapeditor.brusheditor.drop"), AutowrapMode = TextServer.AutowrapMode.WordSmart, HorizontalAlignment = HorizontalAlignment.Center,
                Modulate = new Color(1, 1, 1, 0.55f), CustomMinimumSize = new Vector2(0, 48), MouseFilter = Control.MouseFilterEnum.Pass,
            };
            AcceptDrops(drop);
            categories.AddChild(drop);
        }
        finally { filling = false; }
    }

    // a category: its heading with the strength and the button that takes it out, then a row per entry
    VBoxContainer CategoryBox(Brush b, ObjectSection section, List<(ObjectEntry Entry, float Weight)> entries)
    {
        var box = new VBoxContainer { MouseFilter = Control.MouseFilterEnum.Pass };
        AcceptDrops(box);
        var head = new HBoxContainer { MouseFilter = Control.MouseFilterEnum.Pass };
        head.AddChild(new Label { Text = Locale.Fetch(section.Text), Modulate = HeadingColour, SizeFlagsHorizontal = Control.SizeFlags.ExpandFill, ClipText = true });
        bool scatter = b.Form == BrushForm.Scatter;
        if (!scatter)
        {
            head.AddChild(new Label { Text = Locale.Fetch("!core.mapeditor.brusheditor.strength"), TooltipText = Locale.Fetch("!core.mapeditor.brusheditor.strength.tip"), MouseFilter = Control.MouseFilterEnum.Stop });
            var value = new Label { CustomMinimumSize = new Vector2(48, 0), AutoTranslateMode = Node.AutoTranslateModeEnum.Disabled, HorizontalAlignment = HorizontalAlignment.Right };
            var slider = new HSlider
            {
                MinValue = 0, MaxValue = Brush.FullStrength, Step = 1, Value = b.StrengthOf(section.Id), CustomMinimumSize = new Vector2(150, 0),
                SizeFlagsVertical = Control.SizeFlags.ShrinkCenter, TooltipText = Locale.Fetch("!core.mapeditor.brusheditor.strength.tip"),
            };
            value.Text = Percent(b.StrengthOf(section.Id));
            var id = section.Id;
            slider.ValueChanged += v =>
            {
                value.Text = Percent((float)v);
                Change(b, () => SetStrength(b, id, (float)v));
            };
            head.AddChild(slider);
            head.AddChild(value);
        }
        var all = new Button { Text = "×", TooltipText = Locale.Fetch("!core.mapeditor.brusheditor.removecategory"), Flat = true };
        var ids = entries.Select(e => e.Entry.Entry).OfType<RegistryEntry>().ToList();
        all.Pressed += () => Change(b, () =>
        {
            b.Entries.RemoveAll(x => ids.Exists(r => r.Key == x.Key && r.Kind.Name == x.Kind));
            b.Strengths.Remove(section.Id);
        }, rebuild: true);
        head.AddChild(all);
        box.AddChild(head);
        var rows = new List<(BrushEntry Entry, Label Share)>();
        foreach (var (entry, weight) in entries)
        {
            if (entry.Entry is not { } re) continue;
            var key = new BrushEntry(re.Kind.Name, re.Key, weight);
            var share = new Label { CustomMinimumSize = new Vector2(52, 0), AutoTranslateMode = Node.AutoTranslateModeEnum.Disabled, HorizontalAlignment = HorizontalAlignment.Right };
            box.AddChild(EntryRow(b, section, entry, re, weight, share, leftOut: scatter && section.IsObject));
            rows.Add((key, share));
        }
        shares.Add((section.Id, rows));
        ShowShares(b, section.Id);
        return box;
    }

    static string Percent(float v) => string.Format(CultureInfo.InvariantCulture, "{0:0} %", v);

    static void SetStrength(Brush b, string section, float v)
    {
        if (v >= Brush.FullStrength) b.Strengths.Remove(section);
        else b.Strengths[section] = v;
    }

    // an entry: its picture, its name, its weight as a slider and a number, its share of the category, the button that takes it out;
    // in the original's scatter an object's weight is the chance it is left out (S 00602f20)
    HBoxContainer EntryRow(Brush b, ObjectSection section, ObjectEntry entry, RegistryEntry re, float weight, Label share, bool leftOut)
    {
        var row = new HBoxContainer { MouseFilter = Control.MouseFilterEnum.Pass };
        AcceptDrops(row);
        if (section.Picture(Context, entry) is { } picture)
            row.AddChild(new TextureRect
            {
                Texture = picture, ExpandMode = TextureRect.ExpandModeEnum.IgnoreSize, StretchMode = TextureRect.StretchModeEnum.KeepAspectCentered,
                CustomMinimumSize = new Vector2(20, 20), MouseFilter = Control.MouseFilterEnum.Pass,
            });
        var label = new Label
        {
            Text = entry.Name, SizeFlagsHorizontal = Control.SizeFlags.ExpandFill, ClipText = true, TooltipText = entry.Id,
            AutoTranslateMode = Node.AutoTranslateModeEnum.Disabled, MouseFilter = Control.MouseFilterEnum.Pass, CustomMinimumSize = new Vector2(80, 0),
        };
        AcceptDrops(label);
        row.AddChild(label);
        var slider = new HSlider
        {
            MinValue = 0, MaxValue = leftOut ? 1 : MaxSliderWeight, Step = leftOut ? 0.01 : 0.05, Value = weight,
            CustomMinimumSize = new Vector2(140, 0), SizeFlagsVertical = Control.SizeFlags.ShrinkCenter,
            TooltipText = Locale.Fetch(leftOut ? "!core.mapeditor.brusheditor.leftout.tip" : "!core.mapeditor.brusheditor.weight.tip"),
        };
        var number = new SpinBox
        {
            MinValue = 0, MaxValue = leftOut ? 1 : 1000, Step = leftOut ? 0.01 : 0.05, Value = weight, AllowGreater = !leftOut,
            CustomMinimumSize = new Vector2(78, 0), TooltipText = slider.TooltipText,
        };
        void Set(double v)
        {
            Change(b, () =>
            {
                int at = b.Entries.FindIndex(x => x.Key == re.Key && x.Kind == re.Kind.Name);
                if (at >= 0) b.Entries[at] = b.Entries[at] with { Weight = (float)v };
            });
            ShowShares(b, section.Id);
        }
        slider.ValueChanged += v =>
        {
            number.SetValueNoSignal(v);
            Set(v);
        };
        number.ValueChanged += v =>
        {
            slider.SetValueNoSignal(Math.Min(v, slider.MaxValue));
            Set(v);
        };
        row.AddChild(slider);
        row.AddChild(number);
        row.AddChild(share);
        var remove = new Button { Text = "×", TooltipText = Locale.Fetch("!core.mapeditor.brushes.removeentry"), Flat = true };
        remove.Pressed += () => Change(b, () => b.Entries.RemoveAll(x => x.Key == re.Key && x.Kind == re.Kind.Name), rebuild: true);
        row.AddChild(remove);
        return row;
    }

    // each entry's share of its category: its weight over the category's (Spread, and the ground of the original's scatter); the
    // chance an object of the original's scatter is placed (1 − its weight)
    void ShowShares(Brush b, string section)
    {
        if (shares.Find(s => s.Section == section) is not { Rows: { } rows }) return;
        bool leftOut = b.Form == BrushForm.Scatter && ObjectParts.Sections.Get(section)?.IsObject == true;
        float WeightOf(BrushEntry e) => Math.Max(0, b.Entries.Find(x => x.Key == e.Key && x.Kind == e.Kind)?.Weight ?? 0);
        float total = rows.Sum(r => WeightOf(r.Entry));
        foreach (var (e, label) in rows)
        {
            float w = WeightOf(e);
            label.Text = leftOut ? Percent(100 * (1 - Math.Clamp(w, 0, 1))) : total > 0 ? Percent(100 * w / total) : "–";
            label.TooltipText = Locale.Fetch(leftOut ? "!core.mapeditor.brusheditor.placed.tip" : "!core.mapeditor.brusheditor.share.tip");
        }
    }

    // a change of the brush: made at once (the next stroke paints it), written a moment after the last one; the first change of the
    // game's or a mod's brush makes it the user's copy
    void Change(Brush b, Action change, bool rebuild = false)
    {
        if (filling) return;
        change();
        bool first = b.Source != BrushSource.User;
        b.Source = BrushSource.User;
        pending = b;
        saveTimer?.Start(SaveDelay);
        if (first) FillList();
        if (rebuild || first) Callable.From(ShowBrush).CallDeferred();
    }

    void SaveNow()
    {
        saveTimer?.Stop();
        if (pending is not { } b) return;
        pending = null;
        saving = true;
        string id = b.Id;
        try { Context.Brushes.Save(b); }
        catch (Exception e) when (e is IOException or UnauthorizedAccessException)
        {
            Say(string.Format(Locale.Fetch("!core.mapeditor.brusheditor.savefailed"), e.Message));
        }
        finally { saving = false; }
        // a brush of the user's own that was renamed now has the id and file of its new name
        if (b.Id != id) FillList();
    }

    // ── Adding entries ───────────────────────────────────────────────────────────────────────────────────────────────

    /// <summary>
    /// Adds a registry entry to the chosen brush (a new brush when none is chosen), in the category of the object list's section that
    /// lists it; its weight one share, or for an object of the original's scatter the presets' 0.2 (the chance it is left out).
    /// False when the brush holds it already or no section lists it.
    /// </summary>
    public bool AddEntry(RegistryEntry re)
    {
        if (BrushGroups.SectionOf(Context, re) is not { } hit)
        {
            Say("!core.mapeditor.brusheditor.notpaintable");
            return false;
        }
        var b = Chosen;
        if (b is null)
        {
            b = Context.Brushes.Create(Locale.Fetch("!core.mapeditor.brushes.newname"));
            Context.Pick.Brush = b.Id;
        }
        if (b.Entries.Exists(x => x.Key == re.Key && x.Kind == re.Kind.Name))
        {
            Say(string.Format(Locale.Fetch("!core.mapeditor.brusheditor.already"), hit.Entry.Name));
            return false;
        }
        float weight = b.Form == BrushForm.Scatter && hit.Section.IsObject ? 0.2f : 1f;
        Change(b, () => b.Entries.Add(new BrushEntry(re.Kind.Name, re.Key, weight)), rebuild: true);
        Say(string.Format(Locale.Fetch("!core.mapeditor.brusheditor.added"), hit.Entry.Name, b.Name));
        return true;
    }

    // the drop of a tree entry ("kind\nkey") anywhere on the brush's side
    void AcceptDrops(Control c) => c.SetDragForwarding(
        Callable.From((Vector2 _) => default(Variant)),
        Callable.From((Vector2 _, Variant data) => KeyOf(data) is not null),
        Callable.From((Vector2 _, Variant data) =>
        {
            if (KeyOf(data) is { } k && Context.Registry.TryGet(k.Kind, k.Key, out var re)) AddEntry(re);
        }));

    static (string Kind, string Key)? KeyOf(Variant data)
    {
        if (data.VariantType != Variant.Type.String) return null;
        var s = data.AsString();
        int nl = s.IndexOf('\n');
        return nl > 0 && s.StartsWith(DragPrefix, StringComparison.Ordinal) ? (s[DragPrefix.Length..nl], s[(nl + 1)..]) : null;
    }

    const string DragPrefix = "core.mapeditor.brushentry:";

    // ── The object tree ──────────────────────────────────────────────────────────────────────────────────────────────

    VBoxContainer BuildTree()
    {
        var box = new VBoxContainer { CustomMinimumSize = new Vector2(250, 0), SizeFlagsHorizontal = Control.SizeFlags.ExpandFill };
        box.AddChild(Heading("!core.mapeditor.brusheditor.objects"));
        search = new LineEdit { PlaceholderText = Locale.Fetch("!core.mapeditor.brusheditor.search"), ClearButtonEnabled = true };
        search.TextChanged += _ => FillTree();
        box.AddChild(search);
        tree = new Tree
        {
            HideRoot = true, SizeFlagsVertical = Control.SizeFlags.ExpandFill, AutoTranslateMode = Node.AutoTranslateModeEnum.Disabled,
            SelectMode = Tree.SelectModeEnum.Single, TooltipText = Locale.Fetch("!core.mapeditor.brusheditor.tree.tip"),
        };
        tree.ItemActivated += AddSelected;
        tree.ItemCollapsed += item =>
        {
            if (filling || item.GetMetadata(0).VariantType != Variant.Type.String || item.GetMetadata(0).AsString() is not { Length: > 0 } section) return;
            if (item.Collapsed) openSections.Remove(section);
            else
            {
                openSections.Add(section);
                Pictures(item);
            }
        };
        tree.SetDragForwarding(Callable.From((Vector2 at) => DragFromTree(at)), Callable.From((Vector2 _, Variant _) => false),
            Callable.From((Vector2 _, Variant _) => { }));
        box.AddChild(tree);
        var add = new Button { Text = Locale.Fetch("!core.mapeditor.brusheditor.add"), AutowrapMode = TextServer.AutowrapMode.WordSmart };
        add.Pressed += AddSelected;
        box.AddChild(add);
        var chosen = new Button { Text = Locale.Fetch("!core.mapeditor.brushes.addentry"), AutowrapMode = TextServer.AutowrapMode.WordSmart };
        chosen.Pressed += () =>
        {
            if (Context.Pick.Entry is { } re) AddEntry(re);
            else Say("!core.mapeditor.objects.choose");
        };
        box.AddChild(chosen);
        return box;
    }

    // the sections an entry of a brush can come from: those of registry entries, not one per click (named points)
    static bool Paints(ObjectSection s) => !s.OnePerClick;

    void FillTree()
    {
        if (tree is null) return;
        filling = true;
        try
        {
            tree.Clear();
            treeEntries.Clear();
            var root = tree.CreateItem();
            string q = search?.Text.Trim() ?? "";
            string? biome = Context.Objects.Biome;
            foreach (var section in ObjectParts.Sections.All().Where(Paints))
            {
                var entries = section.Entries(Context).Where(e => e.Entry is not null)
                    .Where(e => q.Length > 0
                        ? e.Name.Contains(q, StringComparison.OrdinalIgnoreCase) || e.Id.Contains(q, StringComparison.OrdinalIgnoreCase)
                        : !section.HasBiomes || biome is null || e.Biomes.Count == 0 || e.Biomes.Contains(biome))
                    .ToList();
                if (entries.Count == 0) continue;
                var branch = tree.CreateItem(root);
                branch.SetText(0, $"{Locale.Fetch(section.Text)} ({entries.Count})");
                branch.SetSelectable(0, false);
                branch.SetMetadata(0, section.Id);
                branch.Collapsed = q.Length == 0 && !openSections.Contains(section.Id);
                foreach (var e in entries)
                {
                    var item = tree.CreateItem(branch);
                    item.SetText(0, e.Name);
                    item.SetTooltipText(0, e.Id);
                    item.SetMetadata(0, "");
                    treeEntries[item] = (section, e);
                }
                if (!branch.Collapsed) Pictures(branch);
            }
        }
        finally { filling = false; }
    }

    // the entries' pictures when their section is first opened (the object list's, ObjectSection.Picture)
    void Pictures(TreeItem branch)
    {
        foreach (var item in branch.GetChildren())
        {
            if (item.GetIcon(0) is not null || !treeEntries.TryGetValue(item, out var e)) continue;
            if (e.Section.Picture(Context, e.Entry) is not { } picture) continue;
            item.SetIcon(0, picture);
            item.SetIconMaxWidth(0, 20);
        }
    }

    void AddSelected()
    {
        if (tree?.GetSelected() is { } item && treeEntries.TryGetValue(item, out var e) && e.Entry.Entry is { } re) AddEntry(re);
    }

    Variant DragFromTree(Vector2 at)
    {
        if (tree?.GetItemAtPosition(at) is not { } item || !treeEntries.TryGetValue(item, out var e) || e.Entry.Entry is not { } re)
            return default;
        tree.SetDragPreview(new Label { Text = e.Entry.Name, AutoTranslateMode = Node.AutoTranslateModeEnum.Disabled });
        return $"{DragPrefix}{re.Kind.Name}\n{re.Key}";
    }
}
