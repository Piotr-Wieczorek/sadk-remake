using Core.MapEditor.Objects;
using Godot;
using Sadk.Engine;
using Sadk.Engine.Registry;
using Sadk.Engine.Text;

namespace Core.MapEditor.Shaping;

/// <summary>
/// The tool panel's rows for what a copy puts down (<see cref="PasteOptions"/>; Copy and Rotate, docs/remake/map-editor.md
/// §4.3): "What is copied", a tree with a check box per layer and, under each layer, one per type the copy in hand holds
/// (<see cref="Show"/>, <see cref="MapCopy.Contents"/>) with how often it is there; flip x and y where the mode turns copies over;
/// and the height.
/// <para>
/// A layer's box is on when it takes every type listed under it, off when it takes none, and half on between. Switching a layer
/// on takes all its listed types, off leaves the layer out. Switching a type on in a layer that is off takes that type alone;
/// switching off the layer's last type switches the layer off. A type switched off stays off for the next copy
/// (<see cref="PasteOptions.Skipped"/>). The types are named as the object list names them (<see cref="ObjectSection.Find"/>).
/// </para>
/// </summary>
[ModApi(Since = "0.3")]
public sealed partial class PasteOptionsPanel
{
    static readonly (PasteLayer Layer, string Text, string Section)[] Layers =
    [
        (PasteLayer.Patterns, "!core.mapeditor.copy.patterns", TextureSection.SectionId),
        (PasteLayer.Deposits, "!core.mapeditor.copy.deposits", DepositSection.SectionId),
        (PasteLayer.Animals, "!core.mapeditor.copy.animals", AnimalSection.SectionId),
        (PasteLayer.Doodads, "!core.mapeditor.copy.doodads", DoodadSection.SectionId),
        (PasteLayer.BlockingDoodads, "!core.mapeditor.copy.blocking", DoodadSection.BlockingId),
        (PasteLayer.Resources, "!core.mapeditor.copy.resources", ResourceSection.SectionId),
        (PasteLayer.Ambients, "!core.mapeditor.copy.ambients", AmbientSection.SectionId),
        (PasteLayer.Caves, "!core.mapeditor.copy.caves", SpawnSection.CavesId),
        (PasteLayer.Buildings, "!core.mapeditor.objects.buildings", BuildingSection.SectionId),
        (PasteLayer.Ships, "!core.mapeditor.objects.ships", ShipSection.SectionId),
        (PasteLayer.Chests, "!core.mapeditor.objects.chests", ChestSection.SectionId),
    ];

    readonly Func<PasteOptions> options;
    readonly Action changed;
    readonly List<(CheckBox Box, Func<PasteOptions, bool> Get)> checks = new();
    readonly Dictionary<TreeItem, (PasteLayer Layer, RegistryEntry? Type)> rows = new();
    readonly HashSet<PasteLayer> open = new();
    List<CopyContent> contents = new();
    MapCopy? shown;
    bool listed;
    Tree? tree;
    OptionButton? height;
    bool filling;

    /// <param name="options">the options the rows show and change</param>
    /// <param name="changed">called after a row changed them</param>
    public PasteOptionsPanel(Func<PasteOptions> options, Action changed)
    {
        this.options = options;
        this.changed = changed;
    }

    /// <summary>
    /// The editor the types are named in (the object list's names); without one a type shows its key.
    /// </summary>
    public EditorContext? Context { get; init; }

    /// <summary>
    /// The rows, in one column (the tool panel is narrow); with <paramref name="flips"/> the check boxes flip x and flip y, with
    /// <paramref name="replace"/> Replace what is there (not for Mirror, whose copies always replace).
    /// </summary>
    public Control Build(bool flips, bool replace = true)
    {
        var box = new VBoxContainer();
        checks.Clear();
        box.AddChild(new Label { Text = "!core.mapeditor.copy.what", TooltipText = "!core.mapeditor.copy.what.tip", MouseFilter = Control.MouseFilterEnum.Pass });
        tree = new Tree
        {
            HideRoot = true, CustomMinimumSize = new Vector2(0, 8 * RowHeight), AutoTranslateMode = Node.AutoTranslateModeEnum.Disabled,
            SelectMode = Tree.SelectModeEnum.Single, SizeFlagsHorizontal = Control.SizeFlags.ExpandFill,
        };
        tree.ItemEdited += Edited;
        tree.ItemCollapsed += item =>
        {
            if (filling || !rows.TryGetValue(item, out var row) || row.Type is not null) return;
            if (item.Collapsed) open.Remove(row.Layer);
            else open.Add(row.Layer);
            Callable.From(FitTree).CallDeferred();
        };
        box.AddChild(tree);

        void Check(string text, Func<PasteOptions, bool> get, Action<PasteOptions, bool> set)
        {
            var c = OptionRows.Check(text, get(options()), on =>
            {
                if (filling) return;
                set(options(), on);
                changed();
            });
            checks.Add((c, get));
            box.AddChild(c);
        }
        Check("!core.mapeditor.copy.cliffs", o => o.Cliffs, (o, v) => o.Cliffs = v);
        if (replace) Check("!core.mapeditor.copy.replace", o => o.Replace, (o, v) => o.Replace = v);
        if (flips)
        {
            Check("!core.mapeditor.copy.flipx", o => o.FlipX, (o, v) => o.FlipX = v);
            Check("!core.mapeditor.copy.flipy", o => o.FlipY, (o, v) => o.FlipY = v);
        }

        // Mirror's copies go to the players its own table names
        if (replace) box.AddChild(BuildOwner());

        var heightRow = new HBoxContainer();
        heightRow.AddChild(new Label { Text = "!core.mapeditor.copy.height", SizeFlagsHorizontal = Control.SizeFlags.ExpandFill });
        height = new OptionButton();
        foreach (var h in Enum.GetValues<HeightPaste>())
            height.AddItem(Locale.Fetch($"!core.mapeditor.copy.height.{h.ToString().ToLowerInvariant()}"), (int)h);
        height.ItemSelected += i =>
        {
            if (filling) return;
            options().Height = (HeightPaste)(int)i;
            changed();
        };
        heightRow.AddChild(height);
        box.AddChild(heightRow);
        Rebuild();
        Fill();
        return box;
    }

    /// <summary>
    /// Lists the types of a copy under their layers (the copy in hand, Rotate's held triangle); null lists the layers alone.
    /// </summary>
    public void Show(MapCopy? copy)
    {
        if (listed && ReferenceEquals(copy, shown))
        {
            Fill();
            return;
        }
        listed = true;
        shown = copy;
        contents = copy?.Contents(Context?.Registry) ?? new List<CopyContent>();
        Rebuild();
        Fill();
    }

    /// <summary>
    /// The rows show the options again (a preset was taken over).
    /// </summary>
    public void Fill()
    {
        filling = true;
        var o = options();
        foreach (var (box, get) in checks) box.SetPressedNoSignal(get(o));
        height?.Select((int)o.Height);
        FillOwner(o);
        foreach (var (item, row) in rows)
        {
            if (row.Type is { } type) item.SetChecked(0, o.Puts(row.Layer, type));
            else SetLayer(item, row.Layer, o);
        }
        filling = false;
    }

    // a layer's box: on when it takes every listed type, off when none, half on between; a layer with no types listed shows its switch
    void SetLayer(TreeItem item, PasteLayer layer, PasteOptions o)
    {
        var listed = contents.Where(c => c.Layer == layer).ToList();
        int taken = listed.Count(c => o.Puts(layer, c.Entry));
        bool on = listed.Count == 0 ? o.Uses(layer) : taken == listed.Count;
        item.SetChecked(0, on);
        if (listed.Count > 0 && taken > 0 && taken < listed.Count) item.SetIndeterminate(0, true);
    }

    // the tree's rows: a layer each, the copy's types under it
    void Rebuild()
    {
        if (tree is null) return;
        filling = true;
        tree.Clear();
        rows.Clear();
        var root = tree.CreateItem();
        foreach (var (layer, text, section) in Layers)
        {
            var listed = contents.Where(c => c.Layer == layer).ToList();
            var item = tree.CreateItem(root);
            item.SetCellMode(0, TreeItem.TreeCellMode.Check);
            item.SetEditable(0, true);
            item.SetText(0, listed.Count == 0 ? Locale.Fetch(text) : $"{Locale.Fetch(text)} ({listed.Sum(c => c.Count)})");
            rows[item] = (layer, null);
            foreach (var c in listed)
            {
                var child = tree.CreateItem(item);
                child.SetCellMode(0, TreeItem.TreeCellMode.Check);
                child.SetEditable(0, true);
                child.SetText(0, $"{NameOf(section, c.Entry)} ({c.Count})");
                child.SetTooltipText(0, c.Entry.Key);
                rows[child] = (layer, c.Entry);
            }
            item.Collapsed = !open.Contains(layer);
        }
        filling = false;
        Callable.From(FitTree).CallDeferred();
    }

    const int RowHeight = 28, MostRows = 16;

    // the tree as high as its open rows, up to MostRows; past that it scrolls
    void FitTree()
    {
        if (tree is null || !GodotObject.IsInstanceValid(tree) || tree.GetRoot() is not { } root) return;
        int rows = 0;
        foreach (var layer in root.GetChildren())
        {
            rows++;
            if (!layer.Collapsed) rows += layer.GetChildCount();
        }
        float row = root.GetFirstChild() is { } first && tree.GetItemAreaRect(first).Size.Y is var y and > 0
            ? y + tree.GetThemeConstant("v_separation") : RowHeight;
        tree.CustomMinimumSize = new Vector2(0, Math.Min(rows, MostRows) * row + 8);
    }

    string NameOf(string section, RegistryEntry type) =>
        Context is { } c && ObjectParts.Sections.Get(section)?.Find(c, type.Key) is { } entry ? entry.Name : type.Key;

    void Edited()
    {
        if (filling || tree?.GetEdited() is not { } item || !rows.TryGetValue(item, out var row)) return;
        bool on = item.IsChecked(0);
        var o = options();
        var listed = contents.Where(c => c.Layer == row.Layer).Select(c => c.Entry).ToList();
        if (row.Type is not { } type)
        {
            o.Use(row.Layer, on);
            if (on)
                foreach (var e in listed) o.Take(e, true);
        }
        else if (on)
        {
            if (!o.Uses(row.Layer))
            {
                o.Use(row.Layer, true);
                foreach (var e in listed) o.Take(e, false);
            }
            o.Take(type, true);
        }
        else
        {
            o.Take(type, false);
            if (!listed.Any(o.Takes))
            {
                o.Use(row.Layer, false);
                foreach (var e in listed) o.Take(e, true);
            }
        }
        changed();
        // the other rows follow after the tree's own signal
        Callable.From(Fill).CallDeferred();
    }
}
