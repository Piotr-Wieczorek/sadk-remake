using System.Globalization;
using System.Text;
using Godot;
using Sadk.Engine.Simulation;
using Sadk.Engine.Text;
using Sadk.Presentation.Rendering;

namespace Core.MapEditor;

/// <summary>
/// Tools, Check map (docs/remake/map-editor.md §3): the problems the checks found (<see cref="MapChecks"/>), each one a line;
/// a click on one moves the view to it, and every problem with a cell is marked on the map (red errors, yellow warnings, blue
/// notes and the cells Validate Map changed) while the window is open. Check again runs it anew.
/// </summary>
internal sealed partial class CheckWindow : Window
{
    readonly EditorView view = null!;
    readonly ItemList list = null!;
    readonly Label summary = null!;
    readonly List<MapProblem> shown = new();
    OverlayNode? marks;

    public CheckWindow() { }

    public CheckWindow(EditorView view)
    {
        this.view = view;
        Title = Locale.Fetch("!core.mapeditor.check.title");
        AutoTranslateMode = AutoTranslateModeEnum.Disabled;
        Transient = true;
        Exclusive = false;
        Unresizable = false;
        CloseRequested += Close;
        var panel = new PanelContainer();
        panel.SetAnchorsPreset(Control.LayoutPreset.FullRect);
        AddChild(panel);
        var box = new VBoxContainer();
        panel.AddChild(box);
        summary = new Label { AutowrapMode = TextServer.AutowrapMode.WordSmart, AutoTranslateMode = AutoTranslateModeEnum.Disabled };
        box.AddChild(summary);
        list = new ItemList { SizeFlagsVertical = Control.SizeFlags.ExpandFill, AutoTranslateMode = AutoTranslateModeEnum.Disabled };
        list.ItemSelected += i => { if (shown[(int)i].Cell is { } cell) view.Focus(cell); };
        box.AddChild(list);
        var buttons = new HBoxContainer { Alignment = BoxContainer.AlignmentMode.End };
        var again = new Button { Text = Locale.Fetch("!core.mapeditor.check.again"), AutoTranslateMode = AutoTranslateModeEnum.Disabled };
        again.Pressed += () => view.CheckMap();
        buttons.AddChild(again);
        var close = new Button { Text = Locale.Fetch("!core.mapeditor.check.close"), AutoTranslateMode = AutoTranslateModeEnum.Disabled };
        close.Pressed += Close;
        buttons.AddChild(close);
        box.AddChild(buttons);
    }

    static Color ColourOf(ProblemLevel level) => level switch
    {
        ProblemLevel.Error => new Color(1, 0.3f, 0.25f),
        ProblemLevel.Warning => new Color(1, 0.85f, 0.2f),
        _ => new Color(0.45f, 0.7f, 1),
    };

    /// <summary>
    /// Shows a check's result: the cells Validate Map changed and the problems.
    /// </summary>
    public void Show(EditorContext c, IReadOnlyList<MapPos> refreshed, List<MapProblem> problems)
    {
        shown.Clear();
        list.Clear();
        if (refreshed.Count > 0)
            problems.Insert(0, new MapProblem(ProblemLevel.Note, string.Format(Locale.Fetch("!core.mapeditor.check.refreshed"), refreshed.Count), refreshed[0]));
        foreach (var p in problems)
        {
            string at = p.Cell is { } cell ? $"  ({cell.X}, {cell.Y})" : "";
            int i = list.AddItem($"{Locale.Fetch($"!core.mapeditor.check.level.{p.Level.ToString().ToLowerInvariant()}")}: {p.Text}{at}");
            list.SetItemCustomFgColor(i, ColourOf(p.Level));
            list.SetItemTooltip(i, p.Text);
            shown.Add(p);
        }
        int errors = problems.Count(p => p.Level == ProblemLevel.Error), warnings = problems.Count(p => p.Level == ProblemLevel.Warning);
        summary.Text = problems.Count == 0 ? Locale.Fetch("!core.mapeditor.check.none")
            : string.Format(Locale.Fetch("!core.mapeditor.check.summary"), errors, warnings, problems.Count - errors - warnings);
        Mark(c, refreshed, problems);
    }

    // the problems' cells on the map, drawn over the hills
    void Mark(EditorContext c, IReadOnlyList<MapPos> refreshed, List<MapProblem> problems)
    {
        marks?.QueueFree();
        marks = new OverlayNode { Name = "CheckMarks" };
        var mesh = new OverlayMesh(c.Geometry);
        foreach (var cell in refreshed) mesh.Hex(cell, ColourOf(ProblemLevel.Note) with { A = 0.5f });
        foreach (var p in problems)
            if (p.Cell is { } cell && c.Map.InMap(cell))
            {
                var at = mesh.OnGround(c.Geometry.CellCenter(cell));
                mesh.Hex(cell, ColourOf(p.Level) with { A = 0.7f });
                mesh.Ring(at, 6, ColourOf(p.Level), 0.8f);
            }
        if (mesh.Build() is { } built)
        {
            built.SortingOffset = 1;
            marks.AddChild(built);
        }
        view.AddChild(marks);
    }

    void Close()
    {
        marks?.QueueFree();
        marks = null;
        QueueFree();
    }
}

/// <summary>
/// Tools, Statistics (docs/remake/map-editor.md §3): the map's figures (<see cref="MapStatistics"/>) as a table, a column for the
/// whole map and one per player's start area.
/// </summary>
internal sealed partial class StatisticsWindow : Window
{
    public StatisticsWindow() { }

    public StatisticsWindow(EditorContext c)
    {
        Title = Locale.Fetch("!core.mapeditor.stats.title");
        AutoTranslateMode = AutoTranslateModeEnum.Disabled;
        Transient = true;
        Exclusive = false;
        Unresizable = false;
        CloseRequested += QueueFree;
        var panel = new PanelContainer();
        panel.SetAnchorsPreset(Control.LayoutPreset.FullRect);
        AddChild(panel);
        // with a selection, a last column counts what lies in it
        var selection = c.Session.Selection;
        var rows = MapStatistics.Compute(c.Snapshot, c.Map, c.Registry, selection.IsEmpty ? null : selection.Contains);
        int starts = c.Snapshot.Info.StartPositions.Count;
        int columns = starts + 2 + (selection.IsEmpty ? 0 : 1);
        var tree = new Tree { Columns = columns, HideRoot = true, ColumnTitlesVisible = true, AutoTranslateMode = AutoTranslateModeEnum.Disabled };
        tree.SetColumnTitle(0, "");
        tree.SetColumnTitle(1, Locale.Fetch("!core.mapeditor.stats.map"));
        for (int i = 0; i < starts; i++) tree.SetColumnTitle(i + 2, string.Format(Locale.Fetch("!core.mapeditor.view.start"), i + 1));
        if (!selection.IsEmpty) tree.SetColumnTitle(columns - 1, Locale.Fetch("!core.mapeditor.stats.selection"));
        tree.SetColumnExpand(0, true);
        for (int i = 1; i < columns; i++)
        {
            tree.SetColumnExpand(i, false);
            tree.SetColumnCustomMinimumWidth(i, 72);
        }
        var root = tree.CreateItem();
        TreeItem? group = null;
        string? groupKey = null;
        foreach (var r in rows)
        {
            if (r.Group != groupKey)
            {
                groupKey = r.Group;
                group = tree.CreateItem(root);
                group.SetText(0, Locale.Fetch($"!core.mapeditor.stats.group.{r.Group}"));
                group.SetCustomColor(0, new Color(1, 0.85f, 0.5f));
            }
            var item = tree.CreateItem(group);
            item.SetText(0, NameOf(r));
            for (int i = 0; i < r.Counts.Length; i++)
            {
                item.SetText(i + 1, r.Counts[i].ToString("N0", CultureInfo.CurrentCulture));
                item.SetTextAlignment(i + 1, HorizontalAlignment.Right);
            }
        }
        panel.AddChild(tree);
    }

    // the cells' and the objects' rows are named by the texts, the others by the data's names
    static string NameOf(StatisticsRow r) => r.Group switch
    {
        "cells" => Locale.Fetch($"!core.mapeditor.stats.{r.Name}"),
        "objects" when r.Name.StartsWith("spawn.", StringComparison.Ordinal) =>
            string.Format(Locale.Fetch("!core.mapeditor.stats.spawn"), r.Name["spawn.".Length..]),
        "objects" => Locale.Fetch($"!core.mapeditor.stats.{r.Name}"),
        _ => r.Name,
    };
}

/// <summary>
/// Help (docs/remake/map-editor.md §3): the editor's keys and mouse buttons, made from what is bound (the camera's input actions,
/// the modes' keys, the menus' shortcuts), so the list stays true when a mod or the player changes them. [TODO] the handbook
/// (§3, Help: a Markdown file turned into one HTML file at export, opened with <c>OS.ShellOpen</c>).
/// </summary>
internal sealed partial class HelpWindow : Window
{
    public HelpWindow() { }

    public HelpWindow(MapEditorMod mod)
    {
        Title = Locale.Fetch("!core.mapeditor.help.title");
        AutoTranslateMode = AutoTranslateModeEnum.Disabled;
        Transient = true;
        Exclusive = false;
        Unresizable = false;
        CloseRequested += QueueFree;
        var panel = new PanelContainer();
        panel.SetAnchorsPreset(Control.LayoutPreset.FullRect);
        AddChild(panel);
        var text = new RichTextLabel { BbcodeEnabled = true, AutoTranslateMode = AutoTranslateModeEnum.Disabled, SelectionEnabled = true };
        text.Text = Keys(mod);
        panel.AddChild(text);
    }

    /// <summary>
    /// The key list as BBCode: the camera, the mouse in the editor, the modes and the menus.
    /// </summary>
    internal static string Keys(MapEditorMod mod)
    {
        var sb = new StringBuilder();
        // each section a table of two columns: the keys, what they do
        bool open = false;
        void Head(string key)
        {
            if (open) sb.Append("[/table]\n\n");
            sb.Append($"[b][color=#ffd980]{Locale.Fetch(key)}[/color][/b]\n[table=2]");
            open = true;
        }
        void Row(string keys, string what) => sb.Append($"[cell][color=#c8d8ff]{keys}[/color]   [/cell][cell]{what}[/cell]");

        Head("!core.mapeditor.help.camera");
        (string Action, string Key)[] camera =
        [
            (CameraActions.Forward, "forward"), (CameraActions.Back, "back"), (CameraActions.Left, "left"), (CameraActions.Right, "right"),
            (CameraActions.TurnLeft, "turnleft"), (CameraActions.TurnRight, "turnright"), (CameraActions.ZoomIn, "zoomin"),
            (CameraActions.ZoomOut, "zoomout"), (CameraActions.ResetOrientation, "reset"),
        ];
        // a key that is a mode's key is the mode's in the editor, not the camera's
        var modeKeys = MapEditorParts.Modes.All.Select(m => m.Key).Where(k => k != Key.None).ToHashSet();
        foreach (var (action, key) in camera)
            if (InputMap.HasAction(action))
            {
                var keys = InputMap.ActionGetEvents(action)
                    .Where(e => e is not InputEventKey k || !modeKeys.Contains(k.Keycode) && !modeKeys.Contains(k.PhysicalKeycode))
                    .Select(EventText).Where(t => t.Length > 0).ToList();
                if (keys.Count > 0) Row(string.Join(", ", keys), Locale.Fetch($"!core.mapeditor.help.{key}"));
            }

        Head("!core.mapeditor.help.mouse");
        foreach (var key in new[] { "left", "right", "middle", "shiftmiddle", "ctrlwheel", "rightbar" })
            Row(Locale.Fetch($"!core.mapeditor.help.mouse.{key}"), Locale.Fetch($"!core.mapeditor.help.mouse.{key}.what"));

        Head("!core.mapeditor.help.modes");
        foreach (var m in MapEditorParts.Modes.All.Where(m => m.Key != Key.None))
            Row(OS.GetKeycodeString(m.Key), Locale.Fetch(m.Text));

        Head("!core.mapeditor.help.menus");
        foreach (var menu in mod.Menus)
            foreach (var item in mod.ItemsOf(menu.Id).Where(i => i.Shortcut is { Length: > 0 }))
                Row(item.Shortcut!, $"{Locale.Fetch(menu.Text)} › {Locale.Fetch(item.Text)}");
        sb.Append("[/table]\n\n");
        sb.Append(Locale.Fetch("!core.mapeditor.help.handbook"));
        return sb.ToString();
    }

    static string EventText(InputEvent e) => e switch
    {
        InputEventKey k => OS.GetKeycodeString(k.PhysicalKeycode != Key.None ? k.PhysicalKeycode : k.Keycode),
        InputEventMouseButton b => b.ButtonIndex switch
        {
            MouseButton.WheelUp => Locale.Fetch("!core.mapeditor.help.wheelup"),
            MouseButton.WheelDown => Locale.Fetch("!core.mapeditor.help.wheeldown"),
            _ => "",
        },
        _ => "",
    };
}
