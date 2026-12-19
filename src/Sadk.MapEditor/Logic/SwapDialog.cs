using System.Xml.Linq;
using Core.MapEditor.Dialogs;
using Core.MapEditor.Objects;
using Godot;
using Sadk.Engine;
using Sadk.Engine.Content;
using Sadk.Engine.Registry;
using Sadk.Engine.Text;

namespace Core.MapEditor.Logic;

/// <summary>
/// Edit, Swap objects (<c>core.mapeditor.swap</c>; docs/remake/map-editor.md §3.6): an entry picked from a list by kind (ground
/// textures, resources, trees, stones, deposits, blocking and non-blocking doodads, animals, caves, spawn points: each entry with how
/// often Where has it, and its picture where the object list has one) and its replacement from a second list (of the same kind,
/// of another kind of object on the cells, or "take away"), collected into a list of swaps run from top to bottom
/// (<see cref="Swaps"/>); Collect counts per line and draws each line's places in its colour; Apply is one undo step; the lists are
/// presets (kind <c>swap</c>). A texture swap says how many cells lost their ground resource.
/// </summary>
[ModApi(Since = "0.3")]
public sealed class SwapDialog : EditDialog
{
    /// <summary>
    /// The dialog's id (Edit, Swap objects).
    /// </summary>
    public const string DialogId = "core.mapeditor.swap";

    /// <summary>
    /// The presets' kind: swap lists.
    /// </summary>
    public const string Kind = "swap";

    static readonly string[] Palette = ["#ff8000", "#2080ff", "#30c040", "#e040e0", "#e0d020", "#20d0d0", "#ff4040", "#a060ff"];

    readonly LogicCatalog catalog;
    readonly List<SwapLine> lines = new();
    readonly List<(string Id, string Text)> kinds = new();
    Dictionary<(string Kind, string Key), int> counts = new();
    List<(int Changed, int Lost)>? collected;
    OptionButton? fromKind, toKind;
    ItemList? fromList, toList, lineList;
    List<(string Kind, string Key)> fromEntries = new(), toEntries = new();
    List<string> toKinds = new();
    // the copy Collect runs on, built after every edit while the dialog is open
    IDisposable? copy;

    public SwapDialog(EditorContext c) : base(c, "!core.mapeditor.swap.title")
    {
        catalog = LogicEditor.Catalog(c);
        kinds.Add((Swaps.Textures, "!core.mapeditor.swap.kind.textures"));
        kinds.Add((Swaps.Resources, "!core.mapeditor.swap.kind.resources"));
        kinds.AddRange(catalog.Kinds.Select(k => (k.Id, k.Text)));
    }

    /// <summary>
    /// The swap list as it stands in the dialog.
    /// </summary>
    public IReadOnlyList<SwapLine> Lines => lines;

    protected override string? PresetKind => Kind;
    protected override Vector2I Size => new(720, 720);

    protected override Control BuildContent()
    {
        copy = LogicEditor.Follow(Context);
        var box = new VBoxContainer();
        var pick = new HBoxContainer { SizeFlagsVertical = Control.SizeFlags.ExpandFill };
        var from = new VBoxContainer { SizeFlagsHorizontal = Control.SizeFlags.ExpandFill };
        var to = new VBoxContainer { SizeFlagsHorizontal = Control.SizeFlags.ExpandFill };
        pick.AddChild(from);
        pick.AddChild(to);
        box.AddChild(pick);
        from.AddChild(new Label { Text = Locale.Fetch("!core.mapeditor.swap.from"), AutoTranslateMode = Node.AutoTranslateModeEnum.Disabled });
        fromKind = DialogRows.Choice(kinds.Select(k => k.Text), 0, _ => FillFrom());
        from.AddChild(fromKind);
        fromList = List();
        fromList.ItemSelected += _ => FillToKinds();
        from.AddChild(fromList);
        to.AddChild(new Label { Text = Locale.Fetch("!core.mapeditor.swap.to"), AutoTranslateMode = Node.AutoTranslateModeEnum.Disabled });
        toKind = new OptionButton { AutoTranslateMode = Node.AutoTranslateModeEnum.Disabled };
        toKind.ItemSelected += _ => FillTo();
        to.AddChild(toKind);
        toList = List();
        to.AddChild(toList);
        var add = new Button { Text = Locale.Fetch("!core.mapeditor.swap.add"), AutoTranslateMode = Node.AutoTranslateModeEnum.Disabled };
        add.Pressed += AddLine;
        box.AddChild(add);
        box.AddChild(new Label { Text = Locale.Fetch("!core.mapeditor.swap.lines"), AutoTranslateMode = Node.AutoTranslateModeEnum.Disabled });
        var row = new HBoxContainer();
        lineList = new ItemList { CustomMinimumSize = new Vector2(0, 140), SizeFlagsHorizontal = Control.SizeFlags.ExpandFill, AutoTranslateMode = Node.AutoTranslateModeEnum.Disabled };
        row.AddChild(lineList);
        var buttons = new VBoxContainer();
        Button("!core.mapeditor.logic.rule.up", buttons, () => Move(-1));
        Button("!core.mapeditor.logic.rule.down", buttons, () => Move(+1));
        Button("!core.mapeditor.logic.rule.remove", buttons, () =>
        {
            if (Selected() is not { } i) return;
            lines.RemoveAt(i);
            Changed();
        });
        row.AddChild(buttons);
        box.AddChild(row);
        Context.MapEdited += Recount;
        Recount(default);
        return box;
    }

    static ItemList List() => new()
    {
        CustomMinimumSize = new Vector2(0, 220), SizeFlagsVertical = Control.SizeFlags.ExpandFill, FixedIconSize = new Vector2I(20, 20),
        AutoTranslateMode = Node.AutoTranslateModeEnum.Disabled,
    };

    static void Button(string text, Container into, Action pressed)
    {
        var b = new Button { Text = Locale.Fetch(text), AutoTranslateMode = Node.AutoTranslateModeEnum.Disabled };
        b.Pressed += pressed;
        into.AddChild(b);
    }

    protected override void OnClosing()
    {
        Context.MapEdited -= Recount;
        copy?.Dispose();
    }

    // the counts follow the map and Where (map-editor.md §3.6: "how often the map has it")
    void Recount(Sadk.Engine.Simulation.GridRect _)
    {
        counts = Swaps.Counts(Context.Edit, catalog, Where);
        FillFrom();
    }

    static string KindOf(OptionButton? b, List<string> ids) => b is { Selected: >= 0 } && b.Selected < ids.Count ? ids[b.Selected] : ids[0];

    // the entries of a kind, by name, with their counts (the ones Where has first) and their pictures
    List<(string Kind, string Key)> Fill(ItemList list, string kind, bool withRemove)
    {
        list.Clear();
        var entries = new List<(string, string)>();
        if (withRemove)
        {
            list.AddItem(Locale.Fetch("!core.mapeditor.swap.remove"));
            entries.Add((kind, ""));
        }
        foreach (var (key, name, entry) in EntriesOf(kind)
                     .OrderByDescending(e => counts.GetValueOrDefault((kind, e.Key)) > 0)
                     .ThenBy(e => e.Name, StringComparer.OrdinalIgnoreCase))
        {
            int n = counts.GetValueOrDefault((kind, key));
            int i = list.AddItem($"{name}  ({n})", PictureOf(kind, entry));
            if (n == 0) list.SetItemCustomFgColor(i, Colors.Gray);
            entries.Add((kind, key));
        }
        return entries;
    }

    IEnumerable<(string Key, string Name, RegistryEntry Entry)> EntriesOf(string kind)
    {
        if (kind == Swaps.Textures)
            return Context.Registry.Entries(BaseKinds.Pattern).Select(e => (e.Key, (e.Definition as PatternDef)?.Name is { Length: > 0 } n ? n : e.Key, e));
        if (kind == Swaps.Resources)
            return Context.ObjectData.Resources.Where(k => Context.Registry.TryGet(BaseKinds.Good, k, out _))
                .Select(k => Context.Registry.TryGet(BaseKinds.Good, k, out var e) ? (k, (e.Definition as GoodDef)?.Name is { Length: > 0 } n ? n : k, e) : default);
        return catalog.Kind(kind) is { } k ? k.Entries(Context.Registry).Select(e => (e.Key, k.NameOf(e), e)) : [];
    }

    Texture2D? PictureOf(string kind, RegistryEntry entry)
    {
        var section = kind == Swaps.Textures ? TextureSection.SectionId
            : kind == Swaps.Resources ? ResourceSection.SectionId
            : catalog.Kind(kind)?.Section;
        if (section is null || ObjectParts.Sections.Get(section) is not { } s || s.Find(Context, entry.Key) is not { } e) return null;
        return s.Picture(Context, e);
    }

    void FillFrom()
    {
        if (fromList is null) return;
        fromEntries = Fill(fromList, KindOf(fromKind, kinds.Select(k => k.Id).ToList()), false);
        FillToKinds();
    }

    // what may replace an entry of a kind (§3.6): the same kind; an object on the cells also by another object on the cells
    void FillToKinds()
    {
        if (toKind is null) return;
        var from = KindOf(fromKind, kinds.Select(k => k.Id).ToList());
        var fromObject = catalog.Kind(from);
        toKinds = kinds.Select(k => k.Id).Where(id => id == from
            || fromObject is { Grid: LogicGrid.Cells } && catalog.Kind(id) is { Grid: LogicGrid.Cells }).ToList();
        var keep = toKind.Selected >= 0 && toKind.Selected < toKinds.Count ? toKinds[toKind.Selected] : from;
        toKind.Clear();
        foreach (var id in toKinds) toKind.AddItem(LogicEditor.Text(kinds.First(k => k.Id == id).Text));
        toKind.Select(Math.Max(0, toKinds.IndexOf(keep)));
        FillTo();
    }

    void FillTo()
    {
        if (toList is null || toKinds.Count == 0) return;
        // a texture is only replaced, never taken away (map-editor.md §4.2: Textures)
        toEntries = Fill(toList, KindOf(toKind, toKinds), KindOf(fromKind, kinds.Select(k => k.Id).ToList()) != Swaps.Textures);
    }

    void AddLine()
    {
        if (fromList?.GetSelectedItems() is not [var f] || toList?.GetSelectedItems() is not [var t]) return;
        var (fk, from) = fromEntries[f];
        var (tk, to) = toEntries[t];
        if (from == to && fk == tk) return;
        lines.Add(new SwapLine(fk, from, tk, to));
        Changed();
    }

    int? Selected() => lineList?.GetSelectedItems() is [var i] ? i : null;

    void Move(int by)
    {
        if (Selected() is not { } i || i + by < 0 || i + by >= lines.Count) return;
        (lines[i], lines[i + by]) = (lines[i + by], lines[i]);
        Changed();
        lineList!.Select(i + by);
    }

    void Changed()
    {
        collected = null;
        ClearPreview();
        ShowLines();
    }

    string NameOf(string kind, string key)
    {
        if (key.Length == 0) return Locale.Fetch("!core.mapeditor.swap.remove");
        return EntriesOf(kind).FirstOrDefault(e => e.Key == key).Name ?? key;
    }

    void ShowLines()
    {
        if (lineList is null) return;
        lineList.Clear();
        for (int i = 0; i < lines.Count; i++)
        {
            var l = lines[i];
            var text = $"{i + 1}. {NameOf(l.FromKind, l.From)} → {NameOf(l.ToKind, l.To)}";
            if (collected is not null && i < collected.Count)
            {
                text += "  " + string.Format(Locale.Fetch("!core.mapeditor.logic.places"), collected[i].Changed);
                if (collected[i].Lost > 0) text += "  " + string.Format(Locale.Fetch("!core.mapeditor.swap.lost"), collected[i].Lost);
            }
            lineList.AddItem(text);
            lineList.SetItemCustomFgColor(i, LogicEditor.ColourOf(Palette[i % Palette.Length], 1));
        }
    }

    // ── Collect, Apply, presets ──────────────────────────────────────────────────────────────────────────────────────

    protected override EditPreview? Collect(EditScope where)
    {
        var result = LogicEditor.OnCopy(Context, edit => Swaps.Run(edit, catalog, lines, where));
        collected = result.Changed.Select((c, i) => (c.Count, result.ResourcesLost[i])).ToList();
        ShowLines();
        var p = new EditPreview();
        var parts = new List<string>();
        for (int i = 0; i < result.Changed.Count; i++)
        {
            var colour = LogicEditor.ColourOf(Palette[i % Palette.Length]);
            foreach (var place in result.Changed[i])
                if (place.Grid == LogicGrid.Cells) p.Add(place.Cell, colour);
                else p.Add(place.Vertex, colour);
            parts.Add(string.Format(Locale.Fetch("!core.mapeditor.swap.collected"), i + 1, result.Changed[i].Count)
                      + (result.ResourcesLost[i] > 0 ? " (" + string.Format(Locale.Fetch("!core.mapeditor.swap.lost"), result.ResourcesLost[i]) + ")" : ""));
        }
        p.Text = parts.Count == 0 ? Locale.Fetch("!core.mapeditor.swap.nolines")
            : string.Join("; ", parts) + (result.Problems.Count > 0 ? "  " + string.Join("; ", result.Problems.Distinct()) : "");
        return p;
    }

    protected override string? Apply(EditScope where)
    {
        var result = Swaps.Run(Context.Edit, catalog, lines, where);
        collected = result.Changed.Select((c, i) => (c.Count, result.ResourcesLost[i])).ToList();
        ShowLines();
        int lost = result.ResourcesLost.Sum();
        if (result.Problems.Count > 0) return string.Join("; ", result.Problems.Distinct());
        return lost > 0 ? string.Format(Locale.Fetch("!core.mapeditor.swap.applied"), result.Changed.Sum(c => c.Count), lost) : null;
    }

    protected override XElement? SavePreset() => new("Body", lines.Select(l => l.ToXml()));

    protected override void LoadPreset(XElement body)
    {
        lines.Clear();
        lines.AddRange(Swaps.FromXml(body));
        Changed();
    }

    /// <summary>
    /// Adds a line (as the Add button does with the lists' choice).
    /// </summary>
    public void Add(SwapLine line)
    {
        lines.Add(line);
        Changed();
    }
}
