using System.Xml.Linq;
using Core.Game.Editing;
using Core.MapEditor.Dialogs;
using Godot;
using Sadk.Engine;
using Sadk.Engine.Text;

namespace Core.MapEditor.Logic;

/// <summary>
/// Edit, Logical editor (<c>core.mapeditor.logic</c>; docs/remake/map-editor.md §3.7): the grid, the seed, a list of rules in an
/// order the user sets (each with its name, colour, End processing, Flip conditions, conditions and operations), Collect per rule
/// in the rule's colour, Apply as one undo step, the rule lists as presets (kind <c>logic</c>). The rules run through
/// <see cref="LogicEngine"/>; Collect runs them on a copy of the world (<see cref="LogicEditor.OnCopy"/>), so it shows exactly what
/// Apply changes. A remake tool after DnG's editor; the original's editor has none.
/// </summary>
[ModApi(Since = "0.3")]
public sealed class LogicDialog : EditDialog
{
    /// <summary>
    /// The dialog's id (Edit, Logical editor; the icon bar's Logical editor).
    /// </summary>
    public const string DialogId = "core.mapeditor.logic";

    /// <summary>
    /// The presets' kind: rule lists.
    /// </summary>
    public const string Kind = "logic";

    static readonly string[] Palette = ["#ff8000", "#2080ff", "#30c040", "#e040e0", "#e0d020", "#20d0d0", "#ff4040", "#a060ff"];

    readonly LogicCatalog catalog;
    LogicRuleList list = new();
    int chosen = -1;
    List<int>? counts;
    ItemList? rules;
    VBoxContainer? editor;
    OptionButton? gridChoice;
    SpinBox? seedBox;
    // the copy Collect runs on, built after every edit while the dialog is open
    IDisposable? copy;

    public LogicDialog(EditorContext c) : base(c, "!core.mapeditor.logic.title")
    {
        catalog = LogicEditor.Catalog(c);
        list.Seed = c.ToolRandom.Next();
    }

    /// <summary>
    /// The rule list as it stands in the dialog.
    /// </summary>
    public LogicRuleList Rules => list;

    protected override string? PresetKind => Kind;
    protected override bool RemembersPreset => true;
    protected override Vector2I Size => new(640, 760);

    protected override Control BuildContent()
    {
        copy = LogicEditor.Follow(Context);
        var box = new VBoxContainer();
        gridChoice = DialogRows.Choice(["!core.mapeditor.logic.grid.cells", "!core.mapeditor.logic.grid.vertices"], (int)list.Grid, i =>
        {
            list.Grid = (LogicGrid)i;
            Changed();
            ShowRule();
        });
        var seed = DialogRows.Seed(Context.ToolRandom, () => list.Seed, s =>
        {
            list.Seed = s;
            Changed();
        });
        seedBox = seed.GetChild<SpinBox>(0);
        box.AddChild(DialogRows.Grid(("!core.mapeditor.logic.grid", gridChoice), ("!core.mapeditor.logic.seed", seed)));
        box.AddChild(new Label { Text = Locale.Fetch("!core.mapeditor.logic.rules"), AutoTranslateMode = Node.AutoTranslateModeEnum.Disabled });
        var listRow = new HBoxContainer();
        rules = new ItemList { CustomMinimumSize = new Vector2(0, 130), SizeFlagsHorizontal = Control.SizeFlags.ExpandFill, AutoTranslateMode = Node.AutoTranslateModeEnum.Disabled };
        rules.ItemSelected += i =>
        {
            chosen = (int)i;
            ShowRule();
        };
        listRow.AddChild(rules);
        var buttons = new VBoxContainer();
        Button("!core.mapeditor.logic.rule.add", buttons, () =>
        {
            var r = new LogicRule
            {
                Name = string.Format(Locale.Fetch("!core.mapeditor.logic.rule.name"), list.Rules.Count + 1),
                Colour = Palette[list.Rules.Count % Palette.Length],
            };
            r.Conditions.Add(new LogicStep(LogicBase.Prefix + "none"));
            list.Rules.Add(r);
            chosen = list.Rules.Count - 1;
            Changed();
            ShowRule();
        });
        Button("!core.mapeditor.logic.rule.copy", buttons, () =>
        {
            if (Chosen() is not { } r) return;
            var copy = r.Clone();
            copy.Colour = Palette[list.Rules.Count % Palette.Length];
            list.Rules.Insert(chosen + 1, copy);
            chosen++;
            Changed();
            ShowRule();
        });
        Button("!core.mapeditor.logic.rule.remove", buttons, () =>
        {
            if (Chosen() is null) return;
            list.Rules.RemoveAt(chosen);
            chosen = Math.Min(chosen, list.Rules.Count - 1);
            Changed();
            ShowRule();
        });
        Button("!core.mapeditor.logic.rule.up", buttons, () => Move(-1));
        Button("!core.mapeditor.logic.rule.down", buttons, () => Move(+1));
        listRow.AddChild(buttons);
        box.AddChild(listRow);
        box.AddChild(new HSeparator());
        editor = new VBoxContainer { SizeFlagsHorizontal = Control.SizeFlags.ExpandFill };
        box.AddChild(editor);
        ShowList();
        ShowRule();
        return box;
    }

    static void Button(string text, Container into, Action pressed)
    {
        var b = new Button { Text = Locale.Fetch(text), AutoTranslateMode = Node.AutoTranslateModeEnum.Disabled };
        b.Pressed += pressed;
        into.AddChild(b);
    }

    LogicRule? Chosen() => chosen >= 0 && chosen < list.Rules.Count ? list.Rules[chosen] : null;

    void Move(int by)
    {
        int to = chosen + by;
        if (Chosen() is not { } r || to < 0 || to >= list.Rules.Count) return;
        list.Rules.RemoveAt(chosen);
        list.Rules.Insert(to, r);
        chosen = to;
        Changed();
        ShowRule();
    }

    // the list changed: the counts of the last Collect are stale, the preview goes
    void Changed()
    {
        counts = null;
        ClearPreview();
        ShowList();
    }

    void ShowList()
    {
        if (rules is null) return;
        rules.Clear();
        for (int i = 0; i < list.Rules.Count; i++)
        {
            var r = list.Rules[i];
            var text = $"{i + 1}. {r.Name}" + (r.EndProcessing ? "  ■" : "");
            if (counts is not null && i < counts.Count) text += "  " + string.Format(Locale.Fetch("!core.mapeditor.logic.places"), counts[i]);
            rules.AddItem(text);
            rules.SetItemCustomFgColor(i, LogicEditor.ColourOf(r.Colour, 1));
        }
        if (chosen >= 0 && chosen < list.Rules.Count) rules.Select(chosen);
    }

    // the chosen rule's editor: name, colour, End processing, Flip conditions, its conditions and operations
    void ShowRule()
    {
        if (editor is null) return;
        foreach (var n in editor.GetChildren()) n.Free();
        if (Chosen() is not { } rule)
        {
            editor.AddChild(new Label { Text = Locale.Fetch("!core.mapeditor.logic.norule"), AutoTranslateMode = Node.AutoTranslateModeEnum.Disabled });
            return;
        }
        var name = new LineEdit { Text = rule.Name };
        name.TextChanged += t =>
        {
            rule.Name = t;
            ShowList();
        };
        var colour = new ColorPickerButton { Color = LogicEditor.ColourOf(rule.Colour, 1), EditAlpha = false, CustomMinimumSize = new Vector2(48, 0) };
        colour.ColorChanged += col =>
        {
            rule.Colour = "#" + col.ToHtml(false);
            Changed();
        };
        var end = new CheckBox { ButtonPressed = rule.EndProcessing };
        end.Toggled += on =>
        {
            rule.EndProcessing = on;
            Changed();
        };
        var flip = new CheckBox { ButtonPressed = rule.Flip };
        flip.Toggled += on =>
        {
            rule.Flip = on;
            Changed();
        };
        editor.AddChild(DialogRows.Grid(("!core.mapeditor.logic.rule.title", name), ("!core.mapeditor.logic.rule.colour", colour),
            ("!core.mapeditor.logic.rule.end", end), ("!core.mapeditor.logic.rule.flip", flip)));
        Steps(rule.Conditions, true, "!core.mapeditor.logic.conditions", "!core.mapeditor.logic.addcondition", LogicBase.Prefix + "none");
        Steps(rule.Operations, false, "!core.mapeditor.logic.operations", "!core.mapeditor.logic.addoperation", LogicBase.Prefix + "settexture");
    }

    void Steps(List<LogicStep> steps, bool conditions, string title, string add, string first)
    {
        editor!.AddChild(new Label { Text = Locale.Fetch(title), AutoTranslateMode = Node.AutoTranslateModeEnum.Disabled });
        foreach (var s in steps.ToList())
            editor.AddChild(new StepEditor(catalog, s, conditions, list.Grid, Changed, () =>
            {
                steps.Remove(s);
                Changed();
                ShowRule();
            }).Control);
        var b = new Button { Text = Locale.Fetch(add), AutoTranslateMode = Node.AutoTranslateModeEnum.Disabled, SizeFlagsHorizontal = Control.SizeFlags.ShrinkBegin };
        b.Pressed += () =>
        {
            steps.Add(new LogicStep(first));
            Changed();
            ShowRule();
        };
        editor.AddChild(b);
    }

    // ── Collect, Apply, presets ──────────────────────────────────────────────────────────────────────────────────────

    LogicRun RunOn(MapEditing edit, EditScope where, bool selects) =>
        new(edit, catalog, list.Grid, where, list.Seed) { Selection = Context.Session.Selection.IsEmpty ? null : Context.Session.Selection.Contains, Selects = selects };

    protected override EditPreview? Collect(EditScope where)
    {
        var result = LogicEditor.OnCopy(Context, edit => LogicEngine.Run(RunOn(edit, where, false), list));
        counts = result.Changed.Select(c => c.Count).ToList();
        ShowList();
        return Preview(list, result);
    }

    /// <summary>
    /// A run's places drawn in their rules' colours, and the line that counts them per rule ("rule 1: 1,204 places; rule 2: 310"),
    /// with the problems found.
    /// </summary>
    public static EditPreview Preview(LogicRuleList list, LogicResult result)
    {
        var p = new EditPreview();
        var parts = new List<string>();
        for (int i = 0; i < result.Changed.Count; i++)
        {
            var colour = LogicEditor.ColourOf(list.Rules[i].Colour);
            foreach (var place in result.Changed[i])
                if (place.Grid == LogicGrid.Cells) p.Add(place.Cell, colour);
                else p.Add(place.Vertex, colour);
            parts.Add(string.Format(Locale.Fetch("!core.mapeditor.logic.collected"), i + 1, list.Rules[i].Name, result.Changed[i].Count));
        }
        p.Text = string.Join("; ", parts) + (result.Problems.Count > 0 ? "  " + string.Join("; ", result.Problems.Distinct()) : "");
        if (parts.Count == 0) p.Text = Locale.Fetch("!core.mapeditor.logic.norules");
        return p;
    }

    protected override string? Apply(EditScope where)
    {
        var run = RunOn(Context.Edit, where, true);
        var result = LogicEngine.Run(run, list);
        if (run.Selected.Count > 0) Context.Session.Selection.Set(run.Selected, true);
        counts = result.Changed.Select(c => c.Count).ToList();
        ShowList();
        return result.Problems.Count > 0 ? string.Join("; ", result.Problems.Distinct()) : null;
    }

    protected override XElement? SavePreset() => new("Body", list.ToXml());

    protected override void OnClosing() => copy?.Dispose();

    protected override void LoadPreset(XElement body)
    {
        list = LogicRuleList.FromXml(body);
        chosen = list.Rules.Count > 0 ? 0 : -1;
        gridChoice?.Select((int)list.Grid);
        seedBox?.SetValueNoSignal(list.Seed);
        Changed();
        ShowRule();
    }
}
