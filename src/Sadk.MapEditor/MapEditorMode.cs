using Core.Game.Entities;
using Core.Game.Rendering;
using Godot;
using Sadk.Engine.Intents;
using Sadk.Engine.Mods;
using Sadk.Engine.Simulation;
using Sadk.Engine.Text;
using Sadk.Presentation.Rendering;
using Sadk.Presentation.Ui;
using Sadk.Session;

namespace Core.MapEditor;

/// <summary>
/// <c>core.mapeditor.open {map?, mode?, back?, overlay?, x?, z?, yaw?, pitch?, distance?, resume?}</c>: the map editor (docs/remake/map-editor.md)
/// on a map package (its logical path or name; when absent the map opened last that is still there, File's first recent entry, and
/// without one the first map package of the installation, which then is not remembered as opened): its world built for
/// editing (no new game, no script, no tick), shown by core.game's renderer with the world's feeds, under the editor's screen.
/// <c>mode</c> is the editing mode to start in (Heights when absent); <c>back</c> the intent that Exit editor emits (the main menu
/// when absent); <c>overlay</c> names overlays shown at the start besides those on at first, comma-separated, each an overlay's id
/// or its id without <c>core.mapeditor.overlay.</c> (<c>buildingspots,data.routes,ontop</c>; <c>data.all</c> every layer of the map's
/// data); the camera parameters are <c>core.game.mapview</c>'s. <c>resume</c> takes up the session the editor put aside
/// (File, New's empty map; the map left for a test play, map-editor.md §8) with its history, its camera, its mode and its overlays
/// instead of reading a map. For an unattended picture:
/// <code><![CDATA[
/// --emit=core.mapeditor.open?map=MP_2P_steinfjord&distance=150 --shot-after=10 --shot=out.png
/// --emit=core.mapeditor.open?map=MP_6P_ship_ahoi&overlay=data.routes,data.harbors,ontop&distance=250 --shot-after=15 --shot=out.png
/// ]]></code>
/// </summary>
[Mode("core.mapeditor.open")]
public sealed class MapEditorMode : Mode<MapEditorParams>, IMapMode
{
    readonly MapEditorMod mod;
    readonly ModContext ctx;
    EditorView? view;

    public MapEditorMode(MapEditorMod mod, ModContext ctx)
    {
        this.mod = mod;
        this.ctx = ctx;
    }

    /// <summary>
    /// The map to open, or the one of the session to take up again; the editor does not run a map's script.
    /// </summary>
    public MapUse? MapOf(Intent args)
    {
        var p = IntentParams.Create<MapEditorParams>(args);
        var map = p.Resume ? mod.StashedMap : p.Map ?? ctx.Vfs.Enumerate(Sadk.Engine.Assets.AssetKinds.Map).FirstOrDefault()?.Path;
        return map is null ? null : new MapUse(map, RunsScript: false);
    }

    protected override object? Enter(MapEditorParams p)
    {
        view = new EditorView(mod, ctx, new RenderContext(ctx), Intents, p);
        mod.View = view;
        return view;
    }

    public override void Exit()
    {
        if (mod.View == view) mod.View = null;
        view?.Close();
        view = null;
    }
}

/// <summary>
/// The parameters of <c>core.mapeditor.open</c> (see <see cref="MapEditorMode"/>).
/// </summary>
public sealed record MapEditorParams(string? Map = null, string? Mode = null, string? Back = null, float? X = null, float? Z = null,
    float? Yaw = null, float? Pitch = null, float? Distance = null, bool Resume = false, string? Overlay = null);

/// <summary>
/// The open editor's node: core.game's map renderer showing the edited world (its feeds: map objects, animals, the map's changes),
/// the orbit camera driven by the editor's own keys and buttons, the node of the marks (cursors, overlays), the active mode, and
/// the screen (<see cref="EditorScreen"/>). Input over the map goes to the editor's keys first (the modes' keys, Undo, Redo, Ctrl +
/// scroll), then to the active mode, then to the camera.
/// </summary>
public sealed partial class EditorView : Node3D
{
    readonly MapEditorMod mod = null!;
    readonly ModContext? modContext;
    readonly IntentEmitter intents = null!;
    readonly MapEditorParams p = null!;
    readonly MapRenderer renderer = null!;
    readonly OrbitCamera camera = null!;
    readonly Node3D marks = new() { Name = "Marks" };
    readonly Dictionary<string, IEditorOverlay> overlays = new(StringComparer.Ordinal);
    WorldFeeds? feeds;
    MapData? shown;
    Vector2 dragFrom;
    bool panning, turning;
    double clockNow;
    IReadOnlyList<string>? restoreOverlays;
    string? back;

    /// <summary>
    /// For Godot, which makes a node type's objects itself in some cases.
    /// </summary>
    public EditorView() { }

    public EditorView(MapEditorMod mod, ModContext ctx, RenderContext rc, IntentEmitter intents, MapEditorParams p)
    {
        Name = "MapEditor";
        this.mod = mod;
        modContext = ctx;
        this.intents = intents;
        this.p = p;
        renderer = new MapRenderer(rc, rc.Settings);
        AddChild(renderer);
        // the view flattens near the ground as a match's does with its zoom (the maintainer's tester, 2026-12-11: zoomed in, the
        // camera ran into the ground instead of turning away from it)
        camera = new OrbitCamera(renderer) { Takes = CameraTakes, PitchLimit = d => Core.Game.Rendering.Camera.CameraRules.PitchAt(d) };
        AddChild(camera);
        AddChild(marks);
        AddChild(new OverlayLabelLayout(() => renderer.Camera));
        GroundMarks.LoadShaders(rc, m => GD.PushWarning($"core.mapeditor: {m}"));
        var hud = new CanvasLayer { Name = "Hud", ProcessMode = ProcessModeEnum.Always };
        AddChild(hud);
        var ui = UiTheme.Root("Ui");
        hud.AddChild(ui);
        uiRoot = ui;

        // the session: one put aside (resume), or the map read from its package
        var stash = p.Resume ? mod.TakeStash() : null;
        if (!p.Resume) mod.DropStash(rc.Vfs);
        // without a map asked for: the map opened last that is still there (File's first entry), else the first map package, which
        // is not remembered as opened (it would stand first in File's list after every start)
        var path = stash?.Session.PackagePath ?? p.Map ?? EditorSettings.RecentMaps(ctx.Settings).FirstOrDefault(m => rc.Vfs.Find(m) is not null);
        bool remember = path is not null;
        path ??= rc.Vfs.Enumerate(Sadk.Engine.Assets.AssetKinds.Map).FirstOrDefault()?.Path;
        EditorSession session;
        try
        {
            if (stash is not null) session = stash.Session;
            else
            {
                if (path is null) throw new FileNotFoundException("no map package in the installation");
                if (ctx.Simulation is not { } catalog) throw new InvalidOperationException("the mod set has no simulation");
                session = OpenPackage(catalog, rc, path);
            }
        }
        catch (Exception e) when (e is IOException or InvalidDataException or KeyNotFoundException or InvalidOperationException
                                      or FormatException or ArgumentException)
        {
            ui.AddChild(new Label { Text = $"{path}: {e.Message}", AutoTranslateMode = AutoTranslateModeEnum.Disabled });
            GD.PrintErr($"core.mapeditor: {path}: {e.Message}");
            return;
        }
        Ui = ui;
        // the session's line of worlds is kept while this view shows it (EditorWorldDrops)
        mod.Worlds.Hold(session);

        // the world's feeds, as a match's (WorldFeeds): the shown map takes the world's grids after the build, its objects come
        // from the build's events and every edit's after it; a session taken up again hands the new feeds what its world
        // announced before (Replay)
        var world = session.World;
        var palette = PlayerPalette.Of(rc);
        feeds = new WorldFeeds(palette.Of);
        var colours = new PlayerColours(palette);
        feeds.Objects.Colours = colours;
        TakeGrids(session.Opened, world.Map!);
        shown = MapData.Load(rc, session.Loaded.Ref.Path, session.Opened, feeds.Objects, colours);
        renderer.Show(shown);
        float tickSeconds = 0.1f;
        // the editor's world stands still: what a running world's drawing follows from tick to tick is left out
        feeds.Install(new FeedTarget(rc, renderer, shown, () => world.Map, Clock, tickSeconds) { Standing = true });
        session.Journal.AddRange(world.TakeEvents());
        var announced = session.Replay();
        if (announced.Length > 0) feeds.Apply(new TickRecord(-1, true, announced, null, 0));

        if (stash is null && remember && session.PackagePath is { } opened) EditorSettings.Remember(ctx.Settings, opened);
        PutMenus(session);
        // the editor's scope of registries: what is registered for this editor goes with it (mods.md §14.5)
        scope = Sadk.Presentation.PresentationCatalog.OpenScope(Sadk.Presentation.PresentationCatalog.Editor);
        Context = new EditorContext(ctx, rc, intents, session, renderer, shown, camera, marks, SetMode) { Registries = scope.Registries };
        Context.MapEdited += _ => Context.Edited();
        Context.OverlayQuery = overlays.ContainsKey;
        Context.DialogOpener = OpenDialog;
        Context.ModsApplier = ApplyMods;
        Context.ContentApplier = ApplyContent;
        Screen = new EditorScreen(mod, Context, ui);
        if (stash?.Pose(camera) != true) PoseCamera();
        var mode = stash?.Mode ?? p.Mode ?? Modes.HeightsMode.Id;
        if (!SetMode(mode)) SetMode(Modes.HeightsMode.Id);
        Context.Say(string.Format(Locale.Fetch("!core.mapeditor.message.opened"), session.Name, shown.Map.Width, shown.Map.Height));
        GD.Print($"core.mapeditor: {session.PackagePath ?? session.Name} open, {shown.Map.Width} × {shown.Map.Height} cells");
        MapEditorParts.RaiseOpened(Context);
        MapPackages.LoadEditorXml(Context, stash is not null ? stash.Sidecar : session.SidecarRead);
        restoreOverlays = stash?.Overlays;
        back = stash?.Back ?? p.Back;
    }

    /// <summary>
    /// The open editor's context; null when the map did not open.
    /// </summary>
    public EditorContext? Context { get; }

    /// <summary>
    /// The screen; null when the map did not open.
    /// </summary>
    public EditorScreen? Screen { get; }

    /// <summary>
    /// The overlays switched on (the View menu's check boxes).
    /// </summary>
    public IReadOnlyCollection<string> OverlaysShown => overlays.Keys;

    // the clock the characters and doors run on: the world stands still, the presentation's time runs (map-editor.md, Tools,
    // Game speed: the speed of the drawn world only)
    SimClock Clock() => new(0, 0.1, clockNow, clockNow, 0, 0, 1, 1, false, default);

    static void TakeGrids(Sadk.Formats.Map.S2mMap shown, IMapView world)
    {
        shown.Heights = world.Heights.ToArray();
        shown.Patterns = world.Patterns.ToArray();
        shown.GridStates = world.GridStates.ToArray();
        shown.Territory = world.Territory.ToArray();
    }

    void PoseCamera()
    {
        if (p.X is not null || p.Z is not null) camera.Focus = new Vector3(p.X ?? 0, 0, p.Z ?? 0);
        if (p.Yaw is { } yaw) camera.Yaw = Mathf.DegToRad(yaw);
        if (p.Pitch is { } pitch) camera.Pitch = Mathf.DegToRad(pitch);
        if (p.Distance is { } d) camera.Distance = d;
        camera.Apply();
    }

    // ── Modes ────────────────────────────────────────────────────────────────────────────────────────────────────────

    bool SetMode(string id)
    {
        if (Context is not { } c || MapEditorParts.Modes.Get(id) is not { } type) return false;
        if (type.RemakeOnly && !c.Session.Format.Full) return false;
        if (c.ModeId == id) return true;
        c.Mode?.Dispose();
        c.Mode = type.Create(c);
        c.ModeId = id;
        c.RaiseModeChanged();
        return true;
    }

    // ── Overlays ─────────────────────────────────────────────────────────────────────────────────────────────────────

    /// <summary>
    /// Switches the overlay of the id on or off (the View menu's check box).
    /// </summary>
    public void ToggleOverlay(string id) => ShowOverlay(id, !overlays.ContainsKey(id));

    /// <summary>
    /// Shows or hides the overlay of the id (<see cref="MapEditorParts.Overlays"/>).
    /// </summary>
    public void ShowOverlay(string id, bool on)
    {
        if (Context is not { } c) return;
        if (!on)
        {
            if (overlays.Remove(id, out var o))
            {
                o.Node.QueueFree();
                o.Dispose();
            }
        }
        else if (!overlays.ContainsKey(id) && MapEditorParts.Overlays.Get(id) is { } type)
        {
            var o = type.Create(c);
            marks.AddChild(o.Node);
            overlays[id] = o;
        }
        Screen?.Refresh();
    }

    /// <summary>
    /// The editor's sound is a match's (<see cref="Sadk.Presentation.Audio.MatchAudio"/> over the standing world, with the
    /// editor's clock) without music (the maintainer, 2026-12-11: the editor plays no music; the main menu's theme stops,
    /// <see cref="Sadk.Presentation.Audio.MatchAudio.StopMusic"/>, and plays again when the main menu is back): the listener
    /// follows the camera, and the map's ambient sounds play where they lie, held silent while the object list plays one alone
    /// (<see cref="Objects.SoundPreview"/>). The editor's world sets no player up (no slot is active, no tribe chosen), so no
    /// tribe's tracks join the playlist and the battle loop never comes. An ambient sound placed, removed, undone or
    /// redone is heard at once (<see cref="Publish"/>), as the original's editor hands its list's changes to the sound
    /// (<c>Sound_AddEmitterAtCell</c> S 0078c320, <c>Sound_RemoveEmitterAtCell</c> S 0078c370).
    /// </summary>
    void StartAudio(EditorContext c)
    {
        var world = c.Session.World;
        var geometry = c.Geometry;
        audio = new Sadk.Presentation.Audio.MatchAudio(Sadk.Presentation.Audio.AudioService.Current, world, Clock, renderer.Camera,
            (x, z) => geometry.HeightAt(x, z), -1);
        AddChild(audio);
        audio.StopMusic();
        // the world's list, not the file's: after a test play the editor comes back with its unsaved changes
        foreach (var a in c.Edit.Ambients) audio.AddEmitter(a.Sound, AmbientPlace(a.Cell));
    }

    Vector3 AmbientPlace(MapPos cell) => Core.Game.Rendering.Audio.MapAmbients.EmitterAt(Context!.Geometry.CellCenter(cell));

    // the ambient list's changes to the sound (the observer's slots 0 and 1 in the original)
    void HearAmbients(Sadk.Engine.Simulation.SimEvent[] events)
    {
        if (audio is null) return;
        foreach (var e in events)
            if (e is AmbientAdded added) audio.AddEmitter(added.Sound, AmbientPlace(added.Cell));
            else if (e is AmbientRemoved removed) audio.RemoveEmitter(removed.Sound, AmbientPlace(removed.Cell));
    }

    // ── Frames and input ─────────────────────────────────────────────────────────────────────────────────────────────

    // the screen's controls never keep the keyboard (EditorKeyboard)
    Control? uiRoot;
    EditorKeyboard? keyboard;

    // the world's ambient sounds, without music
    Sadk.Presentation.Audio.MatchAudio? audio;

    public override void _Ready()
    {
        if (uiRoot is not null) keyboard = new EditorKeyboard(uiRoot);
        if (Context is not { } c) return;
        StartAudio(c);
        c.MapEdited += cells =>
        {
            foreach (var o in overlays.Values) o.MapChanged(cells);
        };
        KeepView(c);
        foreach (var id in AskedOverlays(p.Overlay)) ShowOverlay(id, true);
        ViewReady();
    }

    /// <summary>
    /// The View menu's choices, kept between sessions and runs (map-editor.md §2, "The user's choices"; <see cref="ToolMemory"/>):
    /// each overlay a View menu entry checks (<c>overlay:&lt;id&gt;</c>) on or off as it was left (one never switched shows as its
    /// <see cref="EditorOverlay.OnAtFirst"/> says), and each region a View entry checks (<c>region:&lt;id&gt;</c>) shown or hidden; an
    /// overlay no menu entry switches (the Map data window's layers) starts as it says. A session taken up again (test play) shows
    /// the overlays it had instead.
    /// </summary>
    void KeepView(EditorContext c)
    {
        bool resumed = restoreOverlays is not null;
        var checks = mod.ItemsOf("view").Select(i => i.Check).OfType<string>().ToHashSet(StringComparer.Ordinal);
        foreach (var o in MapEditorParts.Overlays.All())
        {
            var id = o.Id;
            var key = "view.overlay." + id;
            bool kept = checks.Contains("overlay:" + id);
            if (!resumed && (!kept || c.Memory[key] is null) && o.OnAtFirst) ShowOverlay(id, true);
            if (!kept) continue;
            c.Memory.Keep(key, () => overlays.ContainsKey(id), on =>
            {
                if (!resumed) ShowOverlay(id, on);
            });
        }
        if (restoreOverlays is { } shownBefore)
            foreach (var id in shownBefore) ShowOverlay(id, true);
        if (Screen is not { } screen) return;
        foreach (var r in MapEditorParts.Regions.All())
        {
            var id = r.Id;
            if (!checks.Contains("region:" + id)) continue;
            c.Memory.Keep("view.region." + id, () => screen.Region(id)?.Visible ?? true, on =>
            {
                if (screen.Region(id) is { } region && region.Visible != on) screen.ToggleRegion(id);
            });
        }
    }

    // how long until the kept choices are written again (ToolMemory.Flush), in seconds
    double flushIn = ChoicesEvery;

    /// <summary>
    /// How often the editor writes the kept choices while it is open, in seconds (only when one changed; also when it closes).
    /// </summary>
    public static double ChoicesEvery { get; set; } = 2;

    public override void _Process(double delta)
    {
        if (Context is not { } c || feeds is null) return;
        clockNow += delta * speed;
        if ((flushIn -= delta) <= 0)
        {
            flushIn = ChoicesEvery;
            c.Memory.Flush();
        }
        Publish();
        var vp = GetViewport();
        var mouse = vp.GetMousePosition();
        var hover = vp.GuiGetHoveredControl() is null && renderer.Pick(mouse) is { } at ? c.PointAt(at) : null;
        if (hover != c.Hover) c.Hover = hover;
        c.Mode?.Process(delta, hover);
        Publish();
        feeds.Frame();
        Screen?.Frame();
    }

    // the world's events since the last frame to the feeds: the map's changes first, then the entities
    void Publish()
    {
        if (Context is not { } c || feeds is null) return;
        // what the feeds draw besides the entities' own events (a new building's entrance flag for its door path, a ship's
        // slipway) is announced where an edit changed it, as a tick driver does after a gap's commands
        c.Session.World.AnnounceRenderInputs();
        var events = c.Session.World.TakeEvents();
        if (events.Length == 0) return;
        c.Session.Journal.AddRange(events);
        HearAmbients(events);
        var record = new TickRecord(0, true, events, null, 0);
        feeds.NoteMapChanges(record);
        feeds.Apply(record);
        feeds.Flush();
        c.RaiseAnnounced(events);
    }

    public override void _UnhandledInput(InputEvent e)
    {
        if (Context is not { } c) return;
        // a click on the map takes the keyboard back from a text field
        if (e is InputEventMouseButton { Pressed: true } && GetViewport().GuiGetFocusOwner() is not null) GetViewport().GuiReleaseFocus();
        if (Shortcut(e, c) || CameraButtons(e) || c.Mode?.Input(e, c.Hover) == true) GetViewport().SetInputAsHandled();
    }

    // the editor's own keys: Ctrl + Z, Ctrl + Y (and Ctrl + Shift + Z), the modes' keys, Ctrl + scroll for the radius
    bool Shortcut(InputEvent e, EditorContext c)
    {
        if (e is InputEventMouseButton { Pressed: true, CtrlPressed: true, ButtonIndex: MouseButton.WheelUp or MouseButton.WheelDown } w)
        {
            if (c.Mode is not { HasRadius: true } mode) return false;
            mode.Radius += w.ButtonIndex == MouseButton.WheelUp ? 1 : -1;
            return true;
        }
        if (e is not InputEventKey { Pressed: true, Echo: false } k) return false;
        // the menus' shortcuts first (Edit, Undo is Ctrl + Z there); Ctrl + Shift + Z redoes as well
        if (Screen?.HandleShortcut(k) == true) return true;
        if (k.CtrlPressed && k.ShiftPressed && k.Keycode == Key.Z)
        {
            c.Redo();
            return true;
        }
        if (k.CtrlPressed || k.AltPressed || k.MetaPressed) return false;
        foreach (var m in MapEditorParts.Modes.All())
            if (m.Key != Key.None && m.Key == k.Keycode) return SetMode(m.Id) || true;
        return false;
    }

    // the editor's camera buttons: the middle button drags the view, with Shift it turns it (the left and the right button are
    // the tools')
    bool CameraButtons(InputEvent e)
    {
        if (e is InputEventMouseButton { ButtonIndex: MouseButton.Middle } b)
        {
            panning = b.Pressed && !b.ShiftPressed;
            turning = b.Pressed && b.ShiftPressed;
            dragFrom = b.Position;
            return true;
        }
        if (e is InputEventMouseMotion m && (panning || turning))
        {
            var d = m.Position - dragFrom;
            dragFrom = m.Position;
            if (panning) camera.Pan(new Vector3(-d.X, 0, -d.Y) * camera.Distance * 0.0015f);
            else
            {
                camera.Yaw -= d.X * 0.006f;
                camera.Tilt(d.Y * 0.006f);
            }
            return true;
        }
        return false;
    }

    // the camera takes the keys the editor does not use (the arrows, Q, E, W, D, …) and the wheel without Ctrl (with Shift only where
    // the mode does not use it); never the left and the right button, which are the tools'
    bool CameraTakes(InputEvent e) => e switch
    {
        InputEventMouseButton b => b.ButtonIndex is MouseButton.WheelUp or MouseButton.WheelDown && !b.CtrlPressed
            && !(b.ShiftPressed && Context?.Mode?.TakesShiftScroll == true),
        InputEventMouseMotion => false,
        InputEventKey k => !k.CtrlPressed && !MapEditorParts.Modes.All().Any(m => m.Key == k.Keycode) && k.Keycode != Key.Space,
        _ => true,
    };

    /// <summary>
    /// File, Exit editor: back to where the editor was opened from, after asking what becomes of unsaved changes
    /// (map-editor.md §3, File).
    /// </summary>
    public void Exit() => AskUnsaved(() => intents.Emit(Intent.Parse(back ?? "core.mainmenu.main")));

    /// <summary>
    /// Takes the map away and closes the editor (the mode was left).
    /// </summary>
    public void Close()
    {
        keyboard?.Dispose();
        keyboard = null;
        Objects.SoundPreview.Stop();
        audio?.Close();
        audio = null;
        if (Context is { } c)
        {
            MapEditorParts.RaiseClosing(c);
            c.Memory.Flush();
            c.Mode?.Dispose();
            c.Mode = null;
            Logic.LogicEditor.ForgetCopy(c);
        }
        CloseDialogs();
        foreach (var o in overlays.Values) o.Dispose();
        overlays.Clear();
        Screen?.Dispose();
        feeds?.Dispose();
        renderer.Clear();
        shown?.Dispose();
        shown = null;
        scope?.Dispose();
        scope = null;
        // the worlds of the session's line that nothing keeps now (not put aside for the next view) are dropped
        if (Context is { } shownContext) mod.Worlds.Let(shownContext.Session);
    }

    Sadk.Presentation.PresentationScope? scope;
}
