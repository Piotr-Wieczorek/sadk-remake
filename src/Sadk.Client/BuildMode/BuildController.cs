using Core.Game.Map;
using Core.Game.Village;
using Godot;
using Sadk.Engine.Content;
using Sadk.Engine.Intents;
using Sadk.Engine.Simulation;
using Sadk.Formats.Map;
using Sadk.Session;
using Core.Game.Rendering.Selection;
using Sadk.Presentation.Settings;

namespace Core.Game.Rendering.BuildMode;

/// <summary>
/// A match's build mode: the original's world-click state machine for building (<c>nMenu::MenuSelection</c>, ingame-ui.md
/// §3.5, §3.8.10), the build menu (<see cref="BuildMenuView"/>), the info-map overlay (<see cref="BuildOverlayLayer"/>) and the
/// cell marker. It changes nothing in the simulation: a chosen building goes out as the intent <c>core.game.build</c>, whose
/// handler submits <see cref="PlaceBuilding"/> (<see cref="BuildHandlers"/>).
/// <para>
/// The original's flow (<c>MenuSelection::HandleClick</c> S 00617910), the default:
/// </para>
/// <list type="number">
/// <item><description>Mode 1: a left click on a cell with nothing selected reads the cell's construction flags for the local
/// player. If a building fits (<c>flags &amp; 0x1f</c>) the build menu opens for that cell (<c>BeginBuildPlacement</c>
/// S 006176d0: the flags are the menu's filter, the "direct" flag is set, mode 2, the cell marked); if only a flag fits
/// (<c>flags == 0x20</c>) the cell is selected for the create-flag box (kind 0x13; not built yet: the cell is marked).</description></item>
/// <item><description>Choosing a building in the menu sends <c>0x20002</c> for the remembered cell at once, if it is inside the
/// map, and returns to mode 1 with the selection reset (<c>OnChildClicked</c> S 006340b0): one building per opening. A
/// button whose type id is 0 does nothing (the handler tests the id against 0 and −1).</description></item>
/// <item><description>Mode 2, a left click on the world with no type chosen: mode 1, reset, and the click counts again as a
/// mode-1 click (another buildable cell opens the menu there). A right click: shows the box when it is hidden, else
/// mode 1 and reset (<c>HandleRightClick</c> S 00617bc0). The box's close button, Esc and a right click on the box
/// reset too.</description></item>
/// </list>
/// <para>
/// Type first [the remake's own, a key of its own]: the original's box also has a mode without a cell (the "direct" flag
/// clear): a click on a button marks the type, and every later left click on the world sends <c>0x20002</c> for the cell
/// under the cursor, staying in mode 2 (S 00617910, S 006340b0). The original never enters it (its only writer of the flag
/// sets it, S 006176d0); the action <see cref="MenuAction"/> (B, rebindable) opens the menu that way. While a type is chosen
/// the cursor's cell is marked green where the type fits the cell's flags (<see cref="ConstructionIcons.TypeFits"/>) and the
/// type's placement rules allow it (mods.md §14.1; the original's types have none) and red where not, and the overlay is shown
/// until the placement ends.
/// </para>
/// <para>
/// Info-map mode (<see cref="InfoMapAction"/>, the original's <c>btInfoMap1</c> with the hotkey space): toggles the overlay,
/// whose colour fades linearly over 0.2 s from its last drawn value to (1, 1, 1, on ? 1 : 0)
/// (<c>nMenu::Game::StartOverlayColorFade</c> S 005eac30, <c>nMenu::Game::Update</c> S 005efea0, which does not advance the
/// fade while paused). The overlay never depends on a chosen type: the original's icon is the cell's alone (S 006b36d0), so a
/// type's placement rules show in the cursor's mark and in the menu opened at a cell, not in the overlay. The
/// cell under the mouse is left out of the overlay and carries the game cursor's highlighted icon instead, in and out of
/// info-map mode (<see cref="CursorCellMarker"/>, S 007885e0).
/// </para>
/// <para>
/// The info maps 2 and 3 (<see cref="ProductivityAction"/>, <see cref="MilitaryAction"/>; <c>btInfoMap2</c>, <c>btInfoMap3</c>)
/// toggle the layers 0 and 1 of the overlay panel (<see cref="InfoMaps.InfoOverlayPanel"/>), independent of info-map mode.
/// </para>
/// <para>
/// The selection (<see cref="MenuSelection"/>, ingame-ui.md §3.5-§3.7): a mode-1 click first selects what lies on the cell
/// (an own flag, a building on or next to it, an own street) and shows its info box (<see cref="InfoBoxView"/>) with the
/// action panel at the cursor (<see cref="ActionPanelView"/>); only with nothing selected does it read the construction flags.
/// A cell where only a flag fits gets the create-flag box (0x13). The flag's "build street" action enters street placement
/// (mode 3, <see cref="StreetBuildMode"/>): clicks extend the street, the preview follows the cursor
/// (<see cref="StreetPreviewNode"/>), a right click cancels. The selected object and the chosen cell are marked on the terrain
/// by <see cref="SelectionRing"/>.
/// </para>
/// </summary>
public sealed partial class BuildController : Node
{
    /// <summary>
    /// The info-map toggle (<c>btInfoMap1</c> of <c>menuingame.xml</c>, hotkey space).
    /// </summary>
    public const string InfoMapAction = "core.game.infomap";

    /// <summary>
    /// Opens the build menu without a cell (type first) [the remake's own].
    /// </summary>
    public const string MenuAction = "core.game.buildmenu";

    /// <summary>
    /// <c>btInfoMap2</c>: the productivity overlays on or off (the overlay panel's layer 0), the original's hotkey <c>e</c>
    /// (rebindable). The match camera turns with Insert and Delete as the original's; the free camera's E (the engine's
    /// <c>engine.camera.turn_right</c>) is left to this action in a match.
    /// </summary>
    public const string ProductivityAction = "core.game.infomap.productivity";

    /// <summary>
    /// <c>btInfoMap3</c>: the military overlays on or off (layer 1), hotkey <c>m</c>.
    /// </summary>
    public const string MilitaryAction = "core.game.infomap.military";

    /// <summary>
    /// The info-map fade's length (S 005efea0: 0.2).
    /// </summary>
    public const double FadeSeconds = 0.2;

    /// <summary>
    /// How far the pointer may move between press and release for a click with the free camera [the remake's own: it pans with a
    /// left drag and orbits with a right drag; the original's camera clicks on the press with either button,
    /// <see cref="WorldClickFires"/>].
    /// </summary>
    public const float ClickSlop = 4;

    /// <summary>
    /// The actions with their default keys (rebindable in <c>settings.xml &lt;Input&gt;</c>).
    /// </summary>
    public static IReadOnlyList<(string Action, InputEvent[] Events)> Actions => new (string, InputEvent[])[]
    {
        (InfoMapAction, new InputEvent[] { new InputEventKey { PhysicalKeycode = Key.Space } }),
        (MenuAction, new InputEvent[] { new InputEventKey { PhysicalKeycode = Key.B } }),
        (ProductivityAction, new InputEvent[] { new InputEventKey { PhysicalKeycode = Key.E } }),
        (MilitaryAction, new InputEvent[] { new InputEventKey { PhysicalKeycode = Key.M } }),
        (ActionKey(1), new InputEvent[] { new InputEventKey { PhysicalKeycode = Key.Key1 } }),
        (ActionKey(2), new InputEvent[] { new InputEventKey { PhysicalKeycode = Key.Key2 } }),
        (ActionKey(3), new InputEvent[] { new InputEventKey { PhysicalKeycode = Key.Key3 } }),
        (ActionKey(4), new InputEvent[] { new InputEventKey { PhysicalKeycode = Key.Key4 } }),
        // the buttons past the original's four [the remake's own]: keys 5..9 and 0, free in the original's layout hotkeys
        (ActionKey(5), new InputEvent[] { new InputEventKey { PhysicalKeycode = Key.Key5 } }),
        (ActionKey(6), new InputEvent[] { new InputEventKey { PhysicalKeycode = Key.Key6 } }),
        (ActionKey(7), new InputEvent[] { new InputEventKey { PhysicalKeycode = Key.Key7 } }),
        (ActionKey(8), new InputEvent[] { new InputEventKey { PhysicalKeycode = Key.Key8 } }),
        (ActionKey(9), new InputEvent[] { new InputEventKey { PhysicalKeycode = Key.Key9 } }),
        (ActionKey(10), new InputEvent[] { new InputEventKey { PhysicalKeycode = Key.Key0 } }),
    };

    /// <summary>
    /// The action buttons with a hotkey: the original's four (<c>btAction1..4</c>) and six more for a mod's actions past them.
    /// </summary>
    public const int ActionHotkeys = 10;

    /// <summary>
    /// The input action of an action button's hotkey (<c>btAction1..4</c>, hotkeys 1..4 in <c>menuingame.xml</c>; 5..10 the
    /// remake's keys 5..9 and 0 for the buttons past them); it emits <c>core.game.action {button}</c>.
    /// </summary>
    public static string ActionKey(int button) => $"core.game.action{button}";

    readonly MapRenderer renderer = null!;
    readonly CurrentMatch match = null!;
    readonly IntentEmitter intents = null!;
    readonly IMatchHost host = null!;
    readonly PlayerRoster? players;
    readonly Action<string> hotkeyClick = null!;
    readonly Func<MapPos, uint> flags = null!;
    readonly int local;
    readonly MenuSelection selection = null!;
    readonly Control worldUi = new() { Name = "WorldUi", MouseFilter = Control.MouseFilterEnum.Ignore };
    Vector2? leftDown, rightDown;

    public BuildController() { }

    /// <param name="renderer">the match's map renderer (picking, the overlay layer, the marker)</param>
    /// <param name="ui">the HUD's root the menu goes under</param>
    /// <param name="match">the game's current match (pause, hang)</param>
    /// <param name="intents">where the chosen building goes</param>
    /// <param name="host">the tick driver whose world's views are read</param>
    /// <param name="local">the local player's index</param>
    /// <param name="iconConfig">the match's <c>iconconfig.xml</c></param>
    /// <param name="hotkeyClick">clicks a HUD button of the frame for its hotkey (<c>HandleHotkey</c> S 0049ffc0) while it is shown</param>
    /// <param name="flagsOverride">a flags source instead of the world's grid (the debug rule), or null</param>
    /// <param name="players">the match's roster (the local player's tribe for the rich tips), or null</param>
    public BuildController(MapRenderer renderer, Control ui, CurrentMatch match, IntentEmitter intents, IMatchHost host, int local,
                           Panels.IconConfig iconConfig, Action<string> hotkeyClick, Func<MapPos, uint>? flagsOverride = null,
                           PlayerRoster? players = null)
    {
        Name = "BuildMode";
        ProcessMode = ProcessModeEnum.Always;
        this.renderer = renderer;
        this.match = match;
        this.intents = intents;
        this.host = host;
        this.local = local;
        this.players = players;
        this.hotkeyClick = hotkeyClick;
        flags = flagsOverride ?? (c => host.World.Map is { } m && m.InMap(c) ? m.ConstructionFlagsAt(c, local) : 0);
        // the mod set's decisions of the box and the actions (selection.box, selection.actions), fetched once
        selection = new MenuSelection(() => host.World, local, flags, Submit, () => host, SelectionDecisions.From(renderer.Context.Rules));
        Automation = new UiAutomation(this, renderer, host, intents, local, selection);
        Pointer = new WorldPointer(this, renderer, host, match, local, flags);
        var rc = renderer.Context;
        var layoutDoc = rc.Document(UiLayout.IngameFile);
        var layout = BuildMenuLayout.Read(layoutDoc, rc.Document(UiLayout.TemplatesFile));
        var frame = layoutDoc?.Root?.Element("selection")?.Element("infoboxes");
        float fadeIn = LayoutSeconds(frame, "fadeInTime", InfoBoxFadeTime);
        foreach (var p in layout.Problems) GD.PrintErr($"core.game.build: {p}");
        if (iconConfig.Buildings.Count == 0) GD.PrintErr($"core.game.build: {UiLayout.IconConfigFile} has no <Buildings>; the menu's buttons have no icons");
        // the boxes' builder (templates.xml): the info boxes' members, and the default tip popup of the menu and the world tooltip
        var boxUi = new UiBuilder(rc.Document(UiLayout.TemplatesFile), rc.Texture);
        // the HUD's children in this order: the build menu, the info box, the action panel, the world tooltip
        var menu = new BuildMenuView(layout, iconConfig.Buildings, rc.Texture, fadeIn, boxUi);
        ui.AddChild(menu);
        // the other info boxes and the action panel (ingame-ui.md §3.6, §3.7)
        var selectionLayout = SelectionLayout.Read(layoutDoc, rc.Document(UiLayout.TemplatesFile));
        foreach (var p in selectionLayout.Problems) GD.PrintErr($"core.game.select: {p}");
        SelectionUi = new SelectionController(this, ui, selection, selectionLayout, renderer, host, intents, local, iconConfig, boxUi, frame,
            fadeIn, Pointer.Probe, () => players?.TribeOf(local));
        SelectionUi.RightClickPassed += () => RightClick();
        // the pictures that stand on the world, under every HUD widget: the game cursor's cell marker (drawn while the world
        // renders, S 007885e0), then the info maps' overlays [known: SetupHud S 005ed700 attaches the overlay panel to the HUD
        // root before every visible HUD widget, only the hidden debug icons precede it (005ee0c4); InitAndAttachToParent
        // S 004a56d0 gives zOrder = the attach index, RenderRecursive S 004a1370 draws the children in that order, no shipped
        // layout has a zorder; the overlays join the panel when made (S 0061f980, S 0061f770, S 0061f830), so they draw in
        // creation order]
        worldUi.SetAnchorsPreset(Control.LayoutPreset.FullRect);
        ui.AddChild(worldUi);
        ui.MoveChild(worldUi, 0);
        worldUi.AddChild(Pointer.CursorMarker);
        // the street placement's pictures are the same cursor's (S 0078a2b0 draws them before its cell marker; only one of the
        // two shows at a time)
        worldUi.AddChild(Pointer.StreetMarkers);
        Placement = new BuildPlacement(renderer, host, intents, selection, flags, local, menu, worldUi, iconConfig, players);
        selection.Changed += SyncSelection;
    }

    /// <summary>
    /// The build mode of a match: the world's construction flags for the local player, or the debug rule when the game was
    /// started with <see cref="DebugBuildFlags.Option"/>.
    /// </summary>
    public static BuildController ForMatch(MapRenderer renderer, Control ui, CurrentMatch match, IntentEmitter intents, IMatchHost host, int local,
                                           Panels.IconConfig iconConfig, Action<string> hotkeyClick, PlayerRoster? players = null, MapFacts? map = null)
    {
        Func<MapPos, uint>? debug = null;
        if (DebugBuildFlags.Requested)
        {
            var start = map?.StartOf(local) ?? MapPos.None;
            GD.Print($"core.game.build: DEBUG construction flags from {DebugBuildFlags.Option}, not the simulation's (start {start})");
            debug = c => host.World.Map is { } m ? DebugBuildFlags.Rule(m, c, local, start) : 0;
        }
        return new BuildController(renderer, ui, match, intents, host, local, iconConfig, hotkeyClick, debug, players);
    }

    /// <summary>
    /// The pointer on the world: the cursor's cell and its marker, the picks, the hover tooltip's probe.
    /// </summary>
    public WorldPointer Pointer { get; } = null!;

    /// <summary>
    /// The info box, the action panel and the world tooltip of the selection.
    /// </summary>
    public SelectionController SelectionUi { get; } = null!;

    /// <summary>
    /// The build placement: the build menu's mode 2, the info map, the street preview.
    /// </summary>
    public BuildPlacement Placement { get; } = null!;

    /// <summary>
    /// The info-map mode is on.
    /// </summary>
    public bool InfoMap => Placement.InfoMap;

    /// <summary>
    /// 1 normal, 2 build placement, 3 street placement (the original's <c>MenuSelection</c> modes).
    /// </summary>
    public int Mode => selection.Mode;

    /// <summary>
    /// The selection: the selected object, its kind, the actions and the street placement.
    /// </summary>
    public MenuSelection Selection => selection;

    /// <summary>
    /// The info box shown (not the build menu).
    /// </summary>
    public InfoBoxView Box => SelectionUi.Box;

    /// <summary>
    /// The match's host (the world's questions of the interface's checks).
    /// </summary>
    internal IMatchHost Host => host;

    /// <summary>
    /// The local player's index.
    /// </summary>
    internal int Local => local;

    /// <summary>
    /// The local player's tribe, null without a roster.
    /// </summary>
    internal TribeDef? LocalTribe => players?.TribeOf(local);

    /// <summary>
    /// The action panel.
    /// </summary>
    public ActionPanelView? Panel => SelectionUi.Panel;

    /// <summary>
    /// The menu.
    /// </summary>
    public BuildMenuView Menu => Placement.Menu;

    /// <summary>
    /// Moves the camera to a cell (the match's <c>FocusCell</c>: <c>Camera::FocusOnCell</c> S 00785fe0); set by the match.
    /// </summary>
    public Action<MapPos>? FocusCell
    {
        get => SelectionUi.FocusCell;
        set => SelectionUi.FocusCell = value;
    }

    /// <summary>
    /// A cell taken for the cursor's (unattended runs, <c>core.game.hover</c>; <see cref="WorldPointer.HoverOverride"/>).
    /// </summary>
    public MapPos HoverOverride
    {
        get => Pointer.HoverOverride;
        set => Pointer.HoverOverride = value;
    }

    /// <summary>
    /// The ships' feed (their points on the ground for the ship pick); null picks no ships.
    /// </summary>
    public Characters.ShipFeed? Ships
    {
        get => Pointer.Ships;
        set => Pointer.Ships = value;
    }

    /// <summary>
    /// The interface script and the mouse of tests and unattended runs (<c>core.game.uiscript</c>, <c>core.game.pointer</c>).
    /// </summary>
    public UiAutomation Automation { get; } = null!;

    /// <summary>
    /// The match's tick records, each event to the selection, the picks and the placement's overlays in this order: a change
    /// of the local player's construction flags rebuilds the overlay's regions under it.
    /// </summary>
    public void Apply(TickRecord record)
    {
        foreach (var e in record.Events.Span)
        {
            if (e is StreetPlannerChanged sp && sp.Player == local)
                GD.Print($"core.game.select: tick {record.Tick}: planner state {sp.State} after {sp.Command:x}, path {sp.Path.Count} cells");
            else if (e is StreetAdded sa && sa.Owner == local)
                GD.Print($"core.game.select: tick {record.Tick}: street {sa.Id} added, {sa.Path.Count} cells from {sa.Path[0]} to {sa.Path[^1]}");
            selection.Apply(e);
            Pointer.Picks.Apply(e);
            Placement.Apply(e);
        }
    }

    /// <summary>
    /// Takes the build mode away (the match closes).
    /// </summary>
    public void Close()
    {
        Placement.Close();
        worldUi.QueueFree();
    }

    /// <summary>
    /// <c>btInfoMap2</c> (layer 0) or <c>btInfoMap3</c> (layer 1): <see cref="BuildPlacement.ToggleInfoLayer"/>.
    /// </summary>
    public void ToggleInfoLayer(int layer) => Placement.ToggleInfoLayer(layer);

    /// <summary>
    /// <c>btInfoMap1</c>: info-map mode on or off, with the fade.
    /// </summary>
    public void ToggleInfoMap() => Placement.ToggleInfoMap();

    /// <summary>
    /// A left click on a cell, as the original's <c>MenuSelection::HandleClick</c> takes it (also the unattended
    /// <c>core.game.buildmenu?x=…&amp;y=…</c>).
    /// </summary>
    public void Click(MapPos c) => Click(c, Pointer.ScreenOf(c));

    /// <summary>
    /// <see cref="Click(MapPos)"/> with a continuation: <paramref name="then"/> runs once the click is taken. A click that
    /// selects is asked of the thread that holds the world (sim-boundary.md §4.4), so in a match it is taken with the frame
    /// after it, and never when another click took its place before; without a simulation thread at once.
    /// </summary>
    public void Click(MapPos c, Action then) => Click(c, Pointer.ScreenOf(c), then);

    /// <summary>
    /// A left click on a cell at a screen position (where the action panel opens); <paramref name="then"/> as in
    /// <see cref="Click(MapPos, Action)"/>.
    /// </summary>
    public void Click(MapPos c, Vector2? screen, Action? then = null)
    {
        SelectionUi.ClickScreen = screen;
        if (selection.Mode == 2 && Placement.Click(c))
        {
            then?.Invoke();
            return;
        }
        if (selection.Mode == 3)
        {
            // street placement: StreetBuildMode::HandleClick and its result (always consumed)
            var r = selection.ClickInStreetMode(c);
            GD.Print($"core.game.select: street click at ({c.X}, {c.Y}): {(r?.ToString() ?? "no street mode")}, waypoints {selection.Street?.Waypoints.Count ?? 0}");
            then?.Invoke();
            return;
        }
        // mode 1: the object on the cell first (Cursor::SelectAtCursor, RefreshFromGameSelection), with what the ray through the
        // clicked point hits (the mouse's, or the cell's point for a click given as a cell)
        var hits = screen is { } at && renderer.IsInsideTree() ? Pointer.HitsAt(at) : WorldHits.None;
        var drawnBuildings = renderer.Services.Get<Buildings.IBuildingPlaces>();
        // the pick is asked of the thread that holds the world (sim-boundary.md §4.4): the click selects, or begins a placement,
        // with the frame its answer comes with; another click before that takes its place
        selection.SelectAt(c, hits, id => drawnBuildings?.Node(id.Value) is not null, selected =>
        {
            uint f = flags(c);
            GD.Print($"core.game.select: click at ({c.X}, {c.Y}), ray building {hits.Building.Value}: "
                + (selected ? $"{selection.GameTarget.Kind} {selection.GameTarget.Id.Value}, kind {selection.Kind}" : $"nothing, flags 0x{f:x2}"));
            if (!selected)
            {
                if ((f & 0x1f) != 0) Placement.Begin(c, f);
                else if (f == 0x20)
                {
                    // SelectCell S 00617770: the create-flag box (0x13); the cell's marker is the selection ring's (SelectionRing)
                    selection.SelectCell(c);
                }
            }
            then?.Invoke();
        });
    }

    /// <summary>
    /// A building made the selection from outside the world (<see cref="SelectionController.SelectBuilding"/>).
    /// </summary>
    public void SelectBuilding(EntityId building, MapPos cell, Vector2 cursor) => SelectionUi.SelectBuilding(building, cell, cursor);

    /// <summary>
    /// A right click on the world (<c>HandleRightClick</c> S 00617bc0): mode 2 is the build placement's
    /// (<see cref="BuildPlacement.RightClick"/>), the other modes <see cref="MenuSelection.RightClick"/>.
    /// </summary>
    /// <returns>whether the press is consumed (see <see cref="MenuSelection.RightClick"/>)</returns>
    public bool RightClick() => selection.Mode != 2 ? selection.RightClick() : Placement.RightClick();

    /// <summary>
    /// Opens the menu without a cell, type first [the remake's own].
    /// </summary>
    public void OpenTypeFirst() => Placement.OpenTypeFirst();

    public override void _UnhandledInput(InputEvent e)
    {
        // the hotkeys click their HUD buttons while they are shown and enabled (HandleHotkey S 0049ffc0): uiClick0 first
        if (e.IsActionPressed(InputActions.Name(InfoMapAction)))
        {
            GetViewport().SetInputAsHandled();
            if (!match.TakesKey(InfoMapAction)) return;
            hotkeyClick("btInfoMap1");
            intents.Emit(InfoMapAction);
            return;
        }
        if (e.IsActionPressed(InputActions.Name(MenuAction)))
        {
            GetViewport().SetInputAsHandled();
            if (match.TakesKey(MenuAction)) intents.Emit(MenuAction);
            return;
        }
        foreach (var (action, button) in new[] { (ProductivityAction, "btInfoMap2"), (MilitaryAction, "btInfoMap3") })
            if (e.IsActionPressed(InputActions.Name(action)))
            {
                GetViewport().SetInputAsHandled();
                if (!match.TakesKey(action)) return;
                hotkeyClick(button);
                intents.Emit(action);
                return;
            }
        for (int b = 1; b <= ActionHotkeys; b++)
            if (e.IsActionPressed(InputActions.Name(ActionKey(b))))
            {
                GetViewport().SetInputAsHandled();
                if (!match.TakesKey(ActionKey(b))) return;
                // btAction1..4 click while the panel shows them enabled (ActionButton::OnClick S 006243c0 → Button::OnClicked)
                if (SelectionUi.HotkeyClicks(b - 1)) Sadk.Presentation.Audio.UiSounds.Play(Sadk.Presentation.Audio.UiSounds.Click);
                intents.Emit("core.game.action", ("button", b));
                return;
            }
        if (e.IsActionPressed(InputActions.Name("ui_cancel")) && selection.Mode == 2)
        {
            GetViewport().SetInputAsHandled();
            Placement.Reset();
            return;
        }
        // Esc in street placement cancels it [the remake's own: the original's Esc reaches only a visible box's close button,
        // and street placement shows none]
        if (e.IsActionPressed(InputActions.Name("ui_cancel")) && selection.Mode == 3)
        {
            GetViewport().SetInputAsHandled();
            selection.Cancel(silent: false);
            return;
        }
        // clicks on the world; none while the HUD is hidden (MatchView.HideHud: its selection and placement are not seen)
        if (e is not InputEventMouseButton mb) return;
        if (mb.ButtonIndex == MouseButton.Left)
        {
            // left clicks on the world are swallowed while the session hangs (OnMouseButton0Down S 005eaae0)
            if (WorldClick(mb, ref leftDown) && !match.Hanging && match.HudShown && Pointer.CellUnder(mb.Position) is { } c) Click(c, mb.Position);
        }
        // no IsGameHanging gate on the right press (S 005eab40), unlike the left one
        else if (mb.ButtonIndex == MouseButton.Right && WorldClick(mb, ref rightDown) && match.HudShown) RightClick();
    }

    /// <summary>
    /// One frame, in the original's order: the info map's fade, the interface script, the selection's per-frame rule
    /// (<c>MenuSelection::Update</c> S 006163f0), the box's contents, the street preview, then the cursor's cell (picked as
    /// <c>nGame::Cursor::Update</c> S 0078a2b0 picks it), its marker and the type-first placement's mark on it.
    /// </summary>
    public override void _Process(double delta)
    {
        using var timedFrame = Sadk.Presentation.Simulation.FrameProfile.Time(this, "_Process");
        Placement.Fade(match.Paused);
        Automation.Step();
        using (UiFrameProfile.Time("selection.Update")) selection.Update();
        using (UiFrameProfile.Time("infoBox")) SelectionUi.RefreshBox();
        using (UiFrameProfile.Time("streetPreview")) Placement.UpdateStreetPreview(cursorCell ??= Pointer.CursorCell);
        // the world's pictures stay under the HUD widgets added later
        if (worldUi.GetParent() is { } uiRoot && worldUi.GetIndex() != 0) uiRoot.MoveChild(worldUi, 0);
        MapPos hovered;
        using (UiFrameProfile.Time("cursorPick")) hovered = Pointer.Pick();
        Placement.Exclude(hovered);
        Placement.TakeAnswers();
        selection.TakeAnswers();
        using (UiFrameProfile.Time("cursorMarker")) Pointer.UpdateCursorMarker(selection.Street);
        Placement.MarkChosenType(hovered);
    }

    // the pointer's cursor cell as the street preview reads it, made once (a method group passed on makes a delegate per frame)
    Func<MapPos>? cursorCell;

    bool Submit(Sadk.Engine.Simulation.IGameCommand c)
    {
        var r = host.Submit(c);
        GD.Print($"core.game.select: {c}: {r}");
        return r.Queued;
    }

    // the selection changed: the build menu, the info box, the action panel and the hexagon marker follow
    void SyncSelection()
    {
        Placement.FollowSelection();
        SelectionUi.Refresh();
        Placement.UnmarkForSelection();
    }

    /// <summary>
    /// Whether a button event is a click on the world (<see cref="WorldClickFires"/> with the match's camera), keeping where the
    /// button went down for the free camera's release.
    /// </summary>
    /// <param name="mb">the event</param>
    /// <param name="down">where the button went down, for the free camera; null otherwise</param>
    bool WorldClick(InputEventMouseButton mb, ref Vector2? down)
    {
        bool fires = WorldClickFires(match.CameraStyle, mb.Pressed, mb.DoubleClick, down, mb.Position);
        down = mb.Pressed && match.CameraStyle != MatchCameraStyle.Original ? mb.Position : null;
        return fires;
    }

    /// <summary>
    /// Whether a left or right button event is a click on the world. The original's rule (the original's camera): the click is
    /// the <b>press</b>, for either button.
    /// <para>
    /// Left: <c>nMenu::Game::OnMouseButton0Down</c> S 005eaae0 → <c>Cursor::SelectAtCursor</c> S 00788370,
    /// <c>MenuSelection::HandleClick</c> S 00617910; the release (<c>nUi::Object::OnMouseButton0Up</c> S 005f1150) does nothing,
    /// no distance between press and release is looked at (the Game desktop has no mouse-move handler, S 0072db80), and the second
    /// press of a double click is another event (<c>WM_LBUTTONDBLCLK</c> → S 005eab30, which only sets the focus state), so it
    /// clicks nothing [known]. Nothing in the original's camera scrolls with the left button (<c>UpdateStandardMode</c>
    /// S 00786e70), so a press that becomes a drag has acted already, as in the original.
    /// </para>
    /// <para>
    /// Right: <c>nMenu::Game::OnMouseButton1Down</c> S 005eab40 → <c>MenuSelection::HandleRightClick</c> S 00617bc0
    /// (<see cref="RightClick"/>); it acts at once, with no distance threshold and no position stored, and the same press sets the
    /// "right held" byte <c>Game+0x3a</c> that starts the look-around, so a right drag has acted (deselected) before it turns the
    /// view. The release (<c>nUi::Event::OnMouseButton1Up</c> S 005eab70, the stock handler, dispatched only when a press set the
    /// flag, S 0049ff40) only clears that flag. The second press of a double click is <c>WM_RBUTTONDBLCLK</c> → S 0072db80
    /// (returns 0), so it clicks nothing [known].
    /// </para>
    /// <para>
    /// The free camera pans with a left drag and orbits with a right drag [the remake's own], so there the press does not click:
    /// the release does, when the pointer stayed within <see cref="ClickSlop"/> of the press.
    /// </para>
    /// </summary>
    /// <param name="style">the match camera</param>
    /// <param name="pressed">the event is a press (else a release)</param>
    /// <param name="doubleClick">the press is the second of a double click (Godot's <c>InputEventMouseButton.DoubleClick</c>)</param>
    /// <param name="pressedAt">where the button went down, for the free camera</param>
    /// <param name="at">the event's position</param>
    public static bool WorldClickFires(MatchCameraStyle style, bool pressed, bool doubleClick, Vector2? pressedAt, Vector2 at)
    {
        if (style == MatchCameraStyle.Original) return pressed && !doubleClick;
        return !pressed && pressedAt is { } d && d.DistanceTo(at) <= ClickSlop;
    }

    /// <summary>
    /// The info box's default <c>fadeInTime</c> and <c>fadeOutTime</c>: 0.2 s (<c>InfoBox::ctor</c> S 00631820 stores the float
    /// at S 007d7090 into <c>+0x4d0</c> and <c>+0x4d4</c>).
    /// </summary>
    public const float InfoBoxFadeTime = 0.2f;

    /// <summary>
    /// The info box's default <c>moveInTime</c>, <c>moveOutTime</c> and <c>zoomTime</c>: 0.3 s (<c>InfoBox::ctor</c> S 00631820 stores
    /// the float at S 007e2a70 into <c>+0x4c4</c>, <c>+0x4d8</c> and <c>+0x4dc</c>).
    /// </summary>
    public const float InfoBoxMoveTime = 0.3f;

    /// <summary>
    /// A time attribute of the layout [known]: <c>XmlDoc::GetAttrFloat</c> S 006e7bd0 keeps the field (the constructor's
    /// <paramref name="fallback"/>) when the attribute is absent and otherwise stores <c>(float)atof(value)</c>.
    /// </summary>
    public static float LayoutSeconds(System.Xml.Linq.XElement? e, string name, float fallback) =>
        e?.Attribute(name) is { } a ? (float)Sadk.Presentation.Ui.CrtNumbers.Atof(a.Value) : fallback;
}
