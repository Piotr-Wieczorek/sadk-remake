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
/// notes and the cells Validate Map changed) while the window is open. A problem Check map can fix (<see cref="MapProblem.Fix"/>)
/// has a box to tick; Fix fixes the ticked ones in one undoable edit and checks the map again (the maintainer's tester, 2026-12-16:
/// first show the problems, then let the map maker choose what to fix; nothing is fixed on its own). Check again runs it anew.
/// </summary>
internal sealed partial class CheckWindow : Window
{
    readonly EditorView view = null!;
    readonly Tree list = null!;
    readonly Label summary = null!;
    readonly Button tickAll = null!, fix = null!;
    // the problem of each line
    readonly Dictionary<TreeItem, MapProblem> lines = new();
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
        // two columns: the box to tick (for a problem Fix can fix), the problem
        list = new Tree
        {
            Columns = 2, HideRoot = true, SizeFlagsVertical = Control.SizeFlags.ExpandFill, AutoTranslateMode = AutoTranslateModeEnum.Disabled,
            SelectMode = Tree.SelectModeEnum.Row,
        };
        list.SetColumnExpand(0, false);
        list.SetColumnCustomMinimumWidth(0, 28);
        list.ItemSelected += () =>
        {
            if (list.GetSelected() is { } item && lines.TryGetValue(item, out var p) && p.Cell is { } cell) view.Focus(cell);
        };
        list.ItemEdited += CountTicked;
        box.AddChild(list);
        var buttons = new HBoxContainer { Alignment = BoxContainer.AlignmentMode.End };
        tickAll = new Button
        {
            Text = Locale.Fetch("!core.mapeditor.check.tickall"), TooltipText = Locale.Fetch("!core.mapeditor.check.tickall.tip"),
            AutoTranslateMode = AutoTranslateModeEnum.Disabled,
        };
        tickAll.Pressed += () =>
        {
            bool on = Fixable().Any(i => !i.IsChecked(0));
            foreach (var item in Fixable()) item.SetChecked(0, on);
            CountTicked();
        };
        buttons.AddChild(tickAll);
        fix = new Button { TooltipText = Locale.Fetch("!core.mapeditor.check.fix.tip"), AutoTranslateMode = AutoTranslateModeEnum.Disabled };
        fix.Pressed += () =>
        {
            var ticked = Fixable().Where(i => i.IsChecked(0)).Select(i => lines[i]).ToList();
            if (ticked.Count > 0) view.FixProblems(ticked);
        };
        buttons.AddChild(fix);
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

    // the lines of problems Fix can fix
    IEnumerable<TreeItem> Fixable() => lines.Where(l => l.Value.Fix is not null).Select(l => l.Key);

    // Fix's button names how many are ticked
    void CountTicked()
    {
        int ticked = Fixable().Count(i => i.IsChecked(0)), fixable = Fixable().Count();
        fix.Text = string.Format(Locale.Fetch("!core.mapeditor.check.fix"), ticked);
        fix.Disabled = ticked == 0;
        tickAll.Disabled = fixable == 0;
    }

    /// <summary>
    /// Shows a check's result: the cells Validate Map changed and the problems, none ticked.
    /// </summary>
    public void Show(EditorContext c, IReadOnlyList<MapPos> refreshed, List<MapProblem> problems)
    {
        lines.Clear();
        list.Clear();
        var root = list.CreateItem();
        if (refreshed.Count > 0)
            problems.Insert(0, new MapProblem(ProblemLevel.Note, string.Format(Locale.Fetch("!core.mapeditor.check.refreshed"), refreshed.Count), refreshed[0]));
        foreach (var p in problems)
        {
            string at = p.Cell is { } cell ? $"  ({cell.X}, {cell.Y})" : "";
            string action = p.Fix is { } f ? $"  → {Locale.Fetch(f.Text)}" : "";
            var item = list.CreateItem(root);
            if (p.Fix is not null)
            {
                item.SetCellMode(0, TreeItem.TreeCellMode.Check);
                item.SetEditable(0, true);
                item.SetChecked(0, false);
            }
            item.SetText(1, $"{Locale.Fetch($"!core.mapeditor.check.level.{p.Level.ToString().ToLowerInvariant()}")}: {p.Text}{at}{action}");
            item.SetCustomColor(1, ColourOf(p.Level));
            item.SetTooltipText(1, p.Text + action);
            if (p.Fix is { } fixing) item.SetTooltipText(0, Locale.Fetch(fixing.Text));
            lines[item] = p;
        }
        int errors = problems.Count(p => p.Level == ProblemLevel.Error), warnings = problems.Count(p => p.Level == ProblemLevel.Warning);
        int fixable = problems.Count(p => p.Fix is not null);
        summary.Text = problems.Count == 0 ? Locale.Fetch("!core.mapeditor.check.none")
            : string.Format(Locale.Fetch("!core.mapeditor.check.summary"), errors, warnings, problems.Count - errors - warnings)
              + (fixable > 0 ? " " + string.Format(Locale.Fetch("!core.mapeditor.check.fixable"), fixable) : "");
        CountTicked();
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
/// Help (docs/remake/map-editor.md §3): the editor's keys and mouse buttons, made from what is bound (the camera's input actions,
/// the modes' keys, the menus' shortcuts), so the list stays true when a mod or the player changes them. Help, Keys and mouse
/// buttons; Help itself opens the handbook (<see cref="Handbook"/>).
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
        var modeKeys = MapEditorParts.Modes.All().Select(m => m.Key).Where(k => k != Key.None).ToHashSet();
        foreach (var (action, key) in camera)
            if (InputMap.HasAction(action))
            {
                var keys = InputMap.ActionGetEvents(action)
                    .Where(e => e is not InputEventKey k || !modeKeys.Contains(k.Keycode) && !modeKeys.Contains(k.PhysicalKeycode))
                    .Select(EventText).Where(t => t.Length > 0).ToList();
                if (keys.Count > 0) Row(string.Join(", ", keys), Locale.Fetch($"!core.mapeditor.help.{key}"));
            }

        Head("!core.mapeditor.help.mouse");
        foreach (var key in new[] { "left", "right", "middle", "shiftmiddle", "ctrlwheel", "shiftwheel", "rightbar" })
            Row(Locale.Fetch($"!core.mapeditor.help.mouse.{key}"), Locale.Fetch($"!core.mapeditor.help.mouse.{key}.what"));

        Head("!core.mapeditor.help.modes");
        foreach (var m in MapEditorParts.Modes.All().Where(m => m.Key != Key.None))
            Row(OS.GetKeycodeString(m.Key), Locale.Fetch(m.Text));

        Head("!core.mapeditor.help.menus");
        foreach (var menu in mod.Menus)
            foreach (var item in mod.ItemsOf(menu.Id).Where(i => i.Shortcut is { Length: > 0 }))
                Row(item.Shortcut!, $"{Locale.Fetch(menu.Text)} › {Locale.Fetch(item.Text)}");
        sb.Append("[/table]");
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
