using Core.Game.Map;
using Godot;
using Sadk.Engine.Intents;
using Sadk.Engine.Simulation;
using Sadk.Engine.Text;
using Sadk.Presentation.Settings;

namespace Core.MapEditor;

/// <summary>
/// The Tools, Move to and Help menus of the open editor and its test play (docs/remake/map-editor.md §3, §8).
/// </summary>
public sealed partial class EditorView
{
    const string MoveToPrefix = "core.mapeditor.moveto.player.";
    const string MoveToPointPrefix = "core.mapeditor.moveto.point.";
    int moveToCount = -1;
    float speed = 1;

    // after the view entered the tree
    void ReadyTools(EditorContext c)
    {
        c.MapEdited += _ => PutMoveTo(c.Map.Info.StartPositions.Count);
        c.Announced += events =>
        {
            if (events.Any(e => e is MapPointsChanged)) PutMoveToPoints(c);
        };
        PutMoveToPoints(c);
    }

    // Move to's entries of the named points (map-editor.md §4.2), after the players' (the maintainer, 2026-12-10): one per
    // point by its name, in the points' order
    void PutMoveToPoints(EditorContext c) =>
        mod.ReplaceMenuItems(MoveToPointPrefix, c.Edit.Points.All.Select((p, i) => new MenuItem(MoveToPointPrefix + (i + 1), "moveto",
            p.Name, "core.mapeditor.moveto", $"point={i + 1}", 300 + i, Separator: i == 0)).ToList());

    // ── Move to (§3) ─────────────────────────────────────────────────────────────────────────────────────────────────

    // Move to's entries: one per start position of the map (Player 1, Player 2, …), after Centre of map
    void PutMoveTo(int players)
    {
        if (players == moveToCount) return;
        moveToCount = players;
        mod.ReplaceMenuItems(MoveToPrefix, Enumerable.Range(0, players).Select(i => new MenuItem(MoveToPrefix + (i + 1), "moveto",
            string.Format(Locale.Fetch("!core.mapeditor.moveto.player"), i + 1), "core.mapeditor.moveto", $"player={i + 1}", 200 + i,
            Separator: i == 0)).ToList());
    }

    /// <summary>
    /// Move to: the view to a named point (<paramref name="point"/>: 1, 2, … in the points' order), else to that player's
    /// start position (1, 2, …), or to the map's centre (0 or a player the map has no start position for).
    /// </summary>
    public void MoveTo(int player, int point = 0)
    {
        if (Context is not { } c) return;
        if (point >= 1 && point <= c.Edit.Points.All.Count)
        {
            var named = c.Edit.Points.All[point - 1];
            var to = c.Geometry.CellCenter(named.Cell);
            camera.Focus = new Vector3(to.X, 0, to.Z);
            camera.Apply();
            c.Say(string.Format(Locale.Fetch("!core.mapeditor.moveto.atpoint"), named.Name, named.Cell.X, named.Cell.Y));
            return;
        }
        var starts = c.Map.Info.StartPositions;
        var cell = player >= 1 && player <= starts.Count ? starts[player - 1] : new MapPos(c.Map.Width / 2, c.Map.Height / 2);
        var at = c.Geometry.CellCenter(cell);
        camera.Focus = new Vector3(at.X, 0, at.Z);
        camera.Apply();
        c.Say(player >= 1 && player <= starts.Count
            ? string.Format(Locale.Fetch("!core.mapeditor.moveto.atplayer"), player, cell.X, cell.Y)
            : string.Format(Locale.Fetch("!core.mapeditor.moveto.atcentre"), cell.X, cell.Y));
    }

    // ── Tools (§3) ───────────────────────────────────────────────────────────────────────────────────────────────────

    /// <summary>
    /// The speeds Game speed offers (map-editor.md §3, Tools): 1 is the standard.
    /// </summary>
    public static IReadOnlyList<float> Speeds { get; } = [0.1f, 0.25f, 0.5f, 1, 2, 5, 10];

    /// <summary>
    /// The presentation's speed (Tools, Game speed): how fast the clock runs that the feeds read for the water, the idle
    /// animations and the ambient sounds. The world itself stands still at every speed (map-editor.md §1).
    /// </summary>
    public float Speed => speed;

    /// <summary>
    /// Tools, Game speed: sets the presentation's speed (one of <see cref="Speeds"/>, the nearest one taken), or with 0 lists
    /// the speeds to choose from.
    /// </summary>
    public void GameSpeed(float value)
    {
        if (Context is not { } c || Ui is null) return;
        if (value <= 0)
        {
            var d = new ConfirmationDialog { Title = Locale.Fetch("!core.mapeditor.tools.speedtitle"), AutoTranslateMode = AutoTranslateModeEnum.Disabled };
            var box = new VBoxContainer();
            var group = new ButtonGroup();
            float chosen = speed;
            foreach (var s in Speeds)
            {
                var b = new CheckBox { Text = SpeedText(s), ButtonGroup = group, ButtonPressed = Math.Abs(s - speed) < 0.001f, AutoTranslateMode = AutoTranslateModeEnum.Disabled };
                var v = s;
                b.Toggled += on => { if (on) chosen = v; };
                box.AddChild(b);
            }
            d.AddChild(box);
            d.Confirmed += () => GameSpeed(chosen);
            EditorDialogs.Show(Ui, d, new Vector2I(280, 0));
            return;
        }
        speed = Speeds.OrderBy(s => Math.Abs(s - value)).First();
        c.Say(string.Format(Locale.Fetch("!core.mapeditor.tools.speedis"), SpeedText(speed)));
    }

    static string SpeedText(float s) => s == 1
        ? string.Format(Locale.Fetch("!core.mapeditor.tools.speedstandard"), s)
        : string.Format(Locale.Fetch("!core.mapeditor.tools.speed"), s);

    /// <summary>
    /// Tools, Hardware cursor: the system's mouse pointer instead of the game's cursor pictures (the interface setting
    /// <see cref="InterfaceSettings.OriginalCursor"/>), and back.
    /// </summary>
    public static void ToggleHardwareCursor()
    {
        var s = InterfaceSettings.Current;
        s.OriginalCursor = !s.OriginalCursor;
        s.NotifyChanged();
    }

    /// <summary>
    /// The view to a cell (Check map's problems, the minimap's clicks use the same focus).
    /// </summary>
    public void Focus(MapPos cell)
    {
        if (Context is not { } c) return;
        var at = c.Geometry.CellCenter(cell);
        camera.Focus = new Vector3(at.X, 0, at.Z);
        camera.Apply();
    }

    CheckWindow? checkWindow;

    /// <summary>
    /// Tools, Check map (<see cref="MapChecks"/>): first the original's Validate Map, every cell's pattern bits refreshed
    /// (<c>MapModifier_RefreshPatternBitsAll</c> S 00673050, via <c>GameSystem_CallSub673050</c> S 006010d0) as an undoable edit
    /// with the construction flags recomputed where they changed, then the registered checks over the map as Save would write
    /// it; the result in a window, the problems marked on the map.
    /// </summary>
    public void CheckMap()
    {
        if (Context is not { } c || Ui is null) return;
        if (c.Session.Edit.Open is not null)
        {
            c.Say("!core.mapeditor.file.editopen");
            return;
        }
        ShowChecks(c, ValidateMap(c));
    }

    // the registered checks over the map, shown in the window with the cells Validate Map refreshed
    void ShowChecks(EditorContext c, List<MapPos> refreshed)
    {
        if (Ui is null) return;
        var problems = MapChecks.Run(CheckInput(c));
        if (checkWindow is null || !IsInstanceValid(checkWindow))
        {
            checkWindow = new CheckWindow(this);
            Ui.AddChild(checkWindow);
            checkWindow.Popup(new Rect2I(new Vector2I(340, 120), new Vector2I(640, 420)));
        }
        checkWindow.Show(c, refreshed, problems);
        c.Say(string.Format(Locale.Fetch("!core.mapeditor.check.said"), problems.Count));
    }

    /// <summary>
    /// Check map's Fix (<see cref="MapProblem.Fix"/>): the ticked problems fixed in one undoable edit, in their order (a problem gone
    /// since the check, such as an object removed by hand, is skipped), with Validate Map's refresh of the pattern bits in the same
    /// edit (a blocking stone taken off a blocking texture clears the cell's bit 0x1, which the texture sets again), so one Undo takes
    /// the whole fix back; then the map checked again.
    /// </summary>
    public void FixProblems(IReadOnlyList<MapProblem> problems)
    {
        if (Context is not { } c) return;
        if (c.Session.Edit.Open is not null)
        {
            c.Say("!core.mapeditor.file.editopen");
            return;
        }
        List<MapPos> refreshed = [];
        int fixedCount = MapChecks.Fix(c.Edit, problems, () => c.BeginEdit("!core.mapeditor.check.fix.edit"), () =>
        {
            refreshed = RefreshPatternBits(c);
            c.EndEdit();
        });
        ShowChecks(c, refreshed);
        c.Say(string.Format(Locale.Fetch("!core.mapeditor.check.fixed"), fixedCount));
    }

    // Validate Map (tool 7): the pattern bits of the whole map refreshed in an undoable edit; the cells whose bits or resource
    // changed (a change of 0x200, 0x10 or 0x20000 empties the ground resource)
    static List<MapPos> ValidateMap(EditorContext c)
    {
        c.BeginEdit("!core.mapeditor.check.validate");
        var changed = RefreshPatternBits(c);
        c.EndEdit();
        return changed;
    }

    // Validate Map's refresh in the open edit: the cells whose bits or resource changed
    static List<MapPos> RefreshPatternBits(EditorContext c)
    {
        var map = c.Map;
        const uint bits = 0x200 | 0x10 | 0x1 | 0x20000;
        var before = new (uint Bits, CellResource Resource)[map.Width * map.Height];
        for (int y = 0; y < map.Height; y++)
            for (int x = 0; x < map.Width; x++)
                before[y * map.Width + x] = (map.GridStateAt(new MapPos(x, y)) & bits, map.ResourceAt(new MapPos(x, y)));
        var changed = new List<MapPos>();
        c.Edit.Track(map.All, () =>
        {
            c.Edit.Bits.RefreshPatternBitsAll();
            for (int y = 0; y < map.Height; y++)
                for (int x = 0; x < map.Width; x++)
                {
                    var cell = new MapPos(x, y);
                    if (before[y * map.Width + x] != (map.GridStateAt(cell) & bits, map.ResourceAt(cell))) changed.Add(cell);
                }
            var rect = GridRect.Empty;
            foreach (var cell in changed) rect = rect.Union(new GridRect(cell.X, cell.Y, cell.X, cell.Y));
            if (!rect.IsEmpty) map.RecomputeConstruction(rect.Inflate(4).Clamp(map.Width, map.Height));
            return changed.Count;
        });
        return changed;
    }

    /// <summary>
    /// Tools, Statistics: the map's figures in a window (<see cref="MapStatistics"/>).
    /// </summary>
    public void ShowStatistics()
    {
        if (Context is not { } c || Ui is null) return;
        var w = new StatisticsWindow(c);
        Ui.AddChild(w);
        // as large as the screen allows, up to three cards side by side
        var room = Ui.GetViewportRect().Size;
        w.PopupCentered(new Vector2I((int)Math.Min(1060, room.X - 40), (int)Math.Min(820, room.Y - 40)));
    }

    MapDataWindow? mapData;

    /// <summary>
    /// View, Map data: the window of the map's data layers with their legend and the cell under the cursor
    /// (<see cref="MapDataWindow"/>); a second call brings it to the front.
    /// </summary>
    public void ShowMapData()
    {
        if (Context is not { } c || Ui is null) return;
        if (mapData is not null && IsInstanceValid(mapData))
        {
            mapData.GrabFocus();
            return;
        }
        mapData = new MapDataWindow(this, c);
        Ui.AddChild(mapData);
        mapData.Popup(new Rect2I(new Vector2I(340, 120), new Vector2I(720, 560)));
    }

    // the overlays core.mapeditor.open's overlay parameter names: ids, or ids without the editor's prefix; data.all every layer of
    // the map's data
    static IEnumerable<string> AskedOverlays(string? list)
    {
        const string prefix = "core.mapeditor.overlay.";
        foreach (var token in (list ?? "").Split(',', StringSplitOptions.RemoveEmptyEntries | StringSplitOptions.TrimEntries))
        {
            if (token == "data.all")
            {
                foreach (var (key, _, _) in MapDataLayers.All) yield return MapDataLayers.Prefix + key;
                continue;
            }
            var id = MapEditorParts.Overlays.Get(token) is not null ? token : prefix + token;
            if (MapEditorParts.Overlays.Get(id) is null) GD.PushWarning($"core.mapeditor: no overlay '{token}'");
            else yield return id;
        }
    }

    /// <summary>
    /// The overlay of an id while it is switched on, or null.
    /// </summary>
    internal IEditorOverlay? OverlayOf(string id) => overlays.GetValueOrDefault(id);

    /// <summary>
    /// Help (F1): the editor's handbook (<see cref="Handbook"/>), written as one HTML file into the user's cache folder and opened
    /// with the system's default program.
    /// </summary>
    public void ShowHandbook()
    {
        if (Context is not { } c) return;
        var path = Handbook.Open(c.Render.Vfs);
        if (path is null) c.Say(string.Format(Locale.Fetch("!core.mapeditor.help.nohandbook"), Handbook.Folder));
    }

    /// <summary>
    /// Help, Keys and mouse buttons: the editor's keys and mouse buttons in a window (<see cref="HelpWindow"/>).
    /// </summary>
    public void ShowHelp()
    {
        if (Ui is null) return;
        var w = new HelpWindow(mod);
        Ui.AddChild(w);
        w.Popup(new Rect2I(new Vector2I(360, 100), new Vector2I(560, 620)));
    }

    // ── Test play (§8) ───────────────────────────────────────────────────────────────────────────────────────────────

    /// <summary>
    /// Test play (F5; map-editor.md §8): the map as it stands written as a package in memory (as Save writes it, without the preview)
    /// and started as a free game at once (<see cref="TestPlayMaps"/>), the session put aside with the mode, the overlays, the
    /// sidecar parts' state and the camera, and taken up again when the match is left (<c>core.mapeditor.resume</c>). Nothing is
    /// saved; the history stays whole.
    /// </summary>
    public void TestPlay()
    {
        if (Context is not { } c || PrepareTestPlay(c) is not { } prepared) return;
        var slots = TestPlayMaps.Slots(c.Map.Info.StartPositions.Count, c.Map.Info.Slots, c.Registry);
        StashForTestPlay(c, prepared.Editor);
        GD.Print($"core.mapeditor: test play of {c.Session.Name} as {prepared.Path}, slots {slots}");
        intents.Emit(Intent.Parse(TestPlayMaps.MatchIntent(prepared.Path, slots)));
    }

    /// <summary>
    /// Test play with setup (Shift + F5; map-editor.md §8): the map written as for <see cref="TestPlay"/>, then the free game's own
    /// setup over the editor (<c>core.game.freegame</c> on that map: the players, their tribes, teams, colours and start positions, the
    /// start resources, the win condition, the fog), whose Start puts the session aside and starts the match
    /// (<c>core.mapeditor.testplay.start</c>), and whose Leave goes back into the editor as it was.
    /// </summary>
    public void TestPlayWithSetup()
    {
        if (Context is not { } c || PrepareTestPlay(c) is not { } prepared) return;
        setupEditor = prepared.Editor;
        GD.Print($"core.mapeditor: test play of {c.Session.Name} as {prepared.Path}, with the free game's setup");
        intents.Emit(Intent.Of("core.game.freegame", ("map", prepared.Path), ("back", TestPlayMaps.Back), ("start", TestPlayMaps.StartIntent)));
    }

    // the editor's file of the map the setup was opened on, put aside with the session when the setup starts the match
    System.Xml.Linq.XElement? setupEditor;

    /// <summary>
    /// The setup's Start (<c>core.mapeditor.testplay.start</c>, with <c>core.game.match</c>'s parameters): the session put aside as
    /// <see cref="TestPlay"/> puts it, then the match started with those parameters and the way back into the editor.
    /// </summary>
    public void StartSetupPlay(Intent match)
    {
        if (Context is not { } c) return;
        StashForTestPlay(c, setupEditor ?? MapPackages.EditorXml(c));
        var p = new Dictionary<string, object>(match.Params) { ["back"] = TestPlayMaps.Back };
        var intent = new Intent("core.game.match", p);
        GD.Print($"core.mapeditor: test play started from the setup: {intent}");
        intents.Emit(intent);
    }

    // the test play's map written and served (TestPlayMaps.Mount); null when it cannot start (the status bar says why)
    (string Path, System.Xml.Linq.XElement? Editor)? PrepareTestPlay(EditorContext c)
    {
        var s = c.Session;
        if (s.Edit.Open is not null)
        {
            c.Say("!core.mapeditor.file.editopen");
            return null;
        }
        if (c.Map.Info.StartPositions.Count == 0 || TestPlayMaps.Slots(c.Map.Info.StartPositions.Count, c.Map.Info.Slots, c.Registry).Length == 0)
        {
            c.Say("!core.mapeditor.testplay.nostarts");
            return null;
        }
        c.BeginEdit("!core.mapeditor.file.refresh");
        s.Edit.RefreshForSave();
        c.EndEdit();
        if (!ScriptsCompile(c)) return null;
        var editor = MapPackages.EditorXml(c);
        byte[] bytes;
        try { bytes = PackageBytes(c, s.Name, null, editor); }
        catch (Exception e) when (e is IOException or InvalidDataException or ArgumentException)
        {
            c.Say(string.Format(Locale.Fetch("!core.mapeditor.file.savefailed"), s.Name, e.Message));
            return null;
        }
        var path = TestPlayMaps.Mount(c.Render.Vfs, s.Name, bytes);
        AllowOwnCode(s, path, bytes);
        return (path, editor);
    }

    void StashForTestPlay(EditorContext c, System.Xml.Linq.XElement? editor) =>
        mod.Stash(new EditorStash(c.Session, c.ModeId, OverlaysShown.ToList(), editor, back, (camera.Focus, camera.Yaw, camera.Pitch, camera.Distance)));
}
