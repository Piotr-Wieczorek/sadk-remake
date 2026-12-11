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
        pointsChanged = () => PutMoveToPoints(c);
        c.NamedPoints.Changed += pointsChanged;
        PutMoveToPoints(c);
    }

    // the named points are the session's and outlive the view: its subscription goes when the view closes
    Action? pointsChanged;

    // Move to's entries of the named points (map-editor.md §4.2), after the players' (the maintainer, 2026-12-10): one per
    // point by its name, in the points' order
    void PutMoveToPoints(EditorContext c) =>
        mod.ReplaceMenuItems(MoveToPointPrefix, c.NamedPoints.All.Select((p, i) => new MenuItem(MoveToPointPrefix + (i + 1), "moveto",
            p.Name, "core.mapeditor.moveto", $"point={i + 1}", 300 + i, Separator: i == 0)).ToList());

    // the view closes
    void ClosedTools(EditorContext c)
    {
        if (pointsChanged is not null) c.NamedPoints.Changed -= pointsChanged;
        pointsChanged = null;
    }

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
        if (point >= 1 && point <= c.NamedPoints.All.Count)
        {
            var named = c.NamedPoints.All[point - 1];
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
        var refreshed = ValidateMap(c);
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

    // Validate Map (tool 7): the pattern bits of the whole map refreshed in an undoable edit; the cells whose bits or resource
    // changed (a change of 0x200, 0x10 or 0x20000 empties the ground resource)
    static List<MapPos> ValidateMap(EditorContext c)
    {
        var map = c.Map;
        const uint bits = 0x200 | 0x10 | 0x1 | 0x20000;
        var before = new (uint Bits, CellResource Resource)[map.Width * map.Height];
        for (int y = 0; y < map.Height; y++)
            for (int x = 0; x < map.Width; x++)
                before[y * map.Width + x] = (map.GridStateAt(new MapPos(x, y)) & bits, map.ResourceAt(new MapPos(x, y)));
        c.BeginEdit("!core.mapeditor.check.validate");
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
        c.EndEdit();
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
    /// Help: the editor's keys and mouse buttons in a window (<see cref="HelpWindow"/>).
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
    /// Test play (map-editor.md §8): the map as it stands written as a package in memory (as Save writes it, without the preview)
    /// and started as a free game (<see cref="TestPlayMaps"/>), the session put aside with the mode, the overlays, the
    /// sidecar parts' state and the camera, and taken up again when the match is left (<c>core.mapeditor.resume</c>). Nothing is
    /// saved; the history stays whole.
    /// </summary>
    public void TestPlay()
    {
        if (Context is not { } c) return;
        var s = c.Session;
        if (s.Edit.Open is not null)
        {
            c.Say("!core.mapeditor.file.editopen");
            return;
        }
        var slots = TestPlayMaps.Slots(c.Map.Info.StartPositions.Count, c.Map.Info.Slots, c.Registry);
        if (slots.Length == 0)
        {
            c.Say("!core.mapeditor.testplay.nostarts");
            return;
        }
        c.BeginEdit("!core.mapeditor.file.refresh");
        s.Edit.RefreshForSave();
        c.EndEdit();
        var editor = MapPackages.EditorXml(c);
        byte[] bytes;
        try { bytes = PackageBytes(c, s.Name, null, editor); }
        catch (Exception e) when (e is IOException or InvalidDataException or ArgumentException)
        {
            c.Say(string.Format(Locale.Fetch("!core.mapeditor.file.savefailed"), s.Name, e.Message));
            return;
        }
        var path = TestPlayMaps.Mount(c.Render.Vfs, s.Name, bytes);
        mod.Stash(new EditorStash(s, c.ModeId, OverlaysShown.ToList(), editor, back, (camera.Focus, camera.Yaw, camera.Pitch, camera.Distance)));
        GD.Print($"core.mapeditor: test play of {s.Name} as {path}, slots {slots}");
        intents.Emit(Intent.Parse(TestPlayMaps.MatchIntent(path, slots)));
    }
}
