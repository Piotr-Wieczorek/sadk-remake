using Core.Game.Map;
using Core.Game.Village;
using Godot;
using Sadk.Engine.Content;
using Sadk.Engine.Intents;
using Sadk.Engine.Simulation;
using Sadk.Formats.Map;
using Sadk.Session;
using Core.Game.Rendering.Selection;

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
    /// <c>btInfoMap2</c>: the productivity overlays on or off (the overlay panel's layer 0). The original's hotkey <c>e</c> turns
    /// the camera in the remake's keys, so this action has no default key (rebindable).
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
        (ProductivityAction, Array.Empty<InputEvent>()),
        (MilitaryAction, new InputEvent[] { new InputEventKey { PhysicalKeycode = Key.M } }),
        (ActionKey(1), new InputEvent[] { new InputEventKey { PhysicalKeycode = Key.Key1 } }),
        (ActionKey(2), new InputEvent[] { new InputEventKey { PhysicalKeycode = Key.Key2 } }),
        (ActionKey(3), new InputEvent[] { new InputEventKey { PhysicalKeycode = Key.Key3 } }),
        (ActionKey(4), new InputEvent[] { new InputEventKey { PhysicalKeycode = Key.Key4 } }),
    };

    /// <summary>
    /// The input action of an action button's hotkey (<c>btAction1..4</c>, hotkeys 1..4 in <c>menuingame.xml</c>); it emits
    /// <c>core.game.action {button}</c>.
    /// </summary>
    public static string ActionKey(int button) => $"core.game.action{button}";

    readonly MapRenderer renderer = null!;
    readonly CurrentMatch match = null!;
    readonly IntentEmitter intents = null!;
    readonly ISimHost host = null!;
    readonly BuildOverlayLayer? overlay;
    readonly BuildMenuView menu = null!;
    readonly CursorCellMarker? cursorMarker;
    readonly Control worldUi = new() { Name = "WorldUi", MouseFilter = Control.MouseFilterEnum.Ignore };
    readonly InfoMaps.InfoOverlayPanel? infoOverlays;
    readonly MeshInstance3D marker = new() { Name = "BuildMarker", Visible = false, CastShadow = GeometryInstance3D.ShadowCastingSetting.Off };
    readonly StandardMaterial3D markerMaterial = new()
    {
        ShadingMode = BaseMaterial3D.ShadingModeEnum.Unshaded, Transparency = BaseMaterial3D.TransparencyEnum.Alpha,
        CullMode = BaseMaterial3D.CullModeEnum.Disabled, DepthDrawMode = BaseMaterial3D.DepthDrawModeEnum.Disabled,
    };
    readonly Func<MapPos, uint> flags = null!;
    readonly int local;
    readonly MenuSelection selection = null!;
    readonly SelectionLayout? selectionLayout;
    readonly InfoBoxView? box;
    readonly ActionPanelView? panel;
    readonly StreetPreviewNode preview = null!;
    StreetPreview shownPreview = StreetPreview.Empty;
    bool direct;
    MapPos cell = MapPos.None, hovered = MapPos.None, markerCell = MapPos.None;
    BuildMenuEntry? chosen;
    int lastTab = -1;
    // info map: on or off, the fade's start (real seconds, −1 none), from and to, the alpha last drawn
    bool infoMap, autoInfoMap;
    double fadeStart = -1;
    float fadeFrom, fadeTo, lastDrawn;
    Vector2? leftDown, rightDown;

    public BuildController() { }

    /// <param name="renderer">the match's map renderer (picking, the overlay layer, the marker)</param>
    /// <param name="ui">the HUD's root the menu goes under</param>
    /// <param name="match">the game's current match (pause, hang)</param>
    /// <param name="intents">where the chosen building goes</param>
    /// <param name="host">the tick driver whose world's views are read</param>
    /// <param name="local">the local player's index</param>
    /// <param name="flagsOverride">a flags source instead of the world's grid (the debug rule), or null</param>
    public BuildController(MapRenderer renderer, Control ui, CurrentMatch match, IntentEmitter intents, ISimHost host, int local,
                           Func<MapPos, uint>? flagsOverride = null)
    {
        Name = "BuildMode";
        ProcessMode = ProcessModeEnum.Always;
        this.renderer = renderer;
        this.match = match;
        this.intents = intents;
        this.host = host;
        this.local = local;
        flags = flagsOverride ?? (c => host.World.Map is { } m && m.InMap(c) ? m.ConstructionFlagsAt(c, local) : 0);
        selection = new MenuSelection(() => host.World, local, flags, Submit, host.Commands);
        var rc = renderer.Context;
        var layoutDoc = rc.Document(BuildMenuLayout.LayoutFile);
        var layout = BuildMenuLayout.Read(layoutDoc, rc.Document(BuildMenuLayout.TemplatesFile));
        var frame = layoutDoc?.Root?.Element("selection")?.Element("infoboxes");
        float fadeIn = LayoutSeconds(frame, "fadeInTime", InfoBoxFadeTime);
        var icons = BuildingIcons.Read(rc.Document(BuildingIcons.File));
        foreach (var p in layout.Problems) GD.PrintErr($"core.game.build: {p}");
        if (icons.Count == 0) GD.PrintErr($"core.game.build: {BuildingIcons.File} has no <Buildings>; the menu's buttons have no icons");
        menu = new BuildMenuView(layout, icons, rc.Texture, fadeIn);
        menu.Chosen += Choose;
        menu.CloseRequested += () => Reset();
        ui.AddChild(menu);
        // the other info boxes and the action panel (ingame-ui.md §3.6, §3.7)
        selectionLayout = SelectionLayout.Read(layoutDoc, rc.Document(BuildMenuLayout.TemplatesFile));
        foreach (var p in selectionLayout.Problems) GD.PrintErr($"core.game.select: {p}");
        var goodIcons = GoodIcons.Read(rc.Document(BuildingIcons.File));
        box = new InfoBoxView(selectionLayout, icons, goodIcons, rc.Texture, fadeIn,
            new Panels.UiBuilder(rc.Document(BuildMenuLayout.TemplatesFile), rc.Texture));
        // the rich tips (TooltipCache S 0062bfd0): for the local player's tribe, with the goods' icons of iconconfig.xml
        var tipUi = new Panels.UiBuilder(rc.Document(BuildMenuLayout.TemplatesFile), rc.Texture);
        RichTips.Use(this, new RichTipSource(tipUi, () => host.World,
            () => host.World.View<IPlayersView>()?.PlayerOf(local).Tribe?.Definition as TribeDef, good => tipUi.Picture(goodIcons.Of(good.Name))));
        box.Selection = selection;
        box.Renderer = renderer;
        // the frame's out times (InfoBox::LoadFromXml S 00631310; the shipped 0.2 / 0.3, the constructor's too)
        box.FadeOutTime = LayoutSeconds(frame, "fadeOutTime", InfoBoxFadeTime);
        box.MoveOutTime = LayoutSeconds(frame, "moveOutTime", InfoBoxMoveTime);
        box.CloseRequested += () => selection.Reset();
        box.GoodClicked += good => selection.ToggleGoodFlag(good);
        box.UnitFocusRequested += FocusUnit;
        ui.AddChild(box);
        if (selectionLayout.Panel is { } panelLayout)
        {
            panel = new ActionPanelView(panelLayout, selection, rc.Texture, b => intents.Emit("core.game.action", ("button", b), ("click", true)),
                new Panels.UiBuilder(rc.Document(BuildMenuLayout.TemplatesFile), rc.Texture));
            // the panel's right press returns 0 (S 005f06f0): the in-game screen's right click runs next (S 005eab40 → S 00617bc0)
            panel.RightClickPassed += () => RightClick();
            ui.AddChild(panel);
        }
        selection.Changed += SyncSelection;
        // SetSelectionKind S 00616f40: the panel opens at the cursor with the box's focused button for the smart cursor
        var boxes = selectionLayout;
        selection.PanelRequested += () => panel?.OpenAt(clickScreen ?? GetViewport().GetMousePosition(), ActionPanelRules.FocusButton(boxes, selection.Kind));
        selection.PanelClosed += () => panel?.CloseUnlessConfirming();
        // the world hover tooltip, over every HUD widget (UpdateWorldHoverTooltip S 005ef740)
        tooltip = new WorldTooltip(HoverProbe);
        ui.AddChild(tooltip);
        selection.Sound += Sadk.Presentation.Audio.UiSounds.Play;
        // the pictures that stand on the world, under every HUD widget: the game cursor's cell marker (drawn while the world
        // renders, S 007885e0), then the info maps' overlays [known: SetupHud S 005ed700 attaches the overlay panel to the HUD
        // root before every visible HUD widget, only the hidden debug icons precede it (005ee0c4); InitAndAttachToParent
        // S 004a56d0 gives zOrder = the attach index, RenderRecursive S 004a1370 draws the children in that order, no shipped
        // layout has a zorder; the overlays join the panel when made (S 0061f980, S 0061f770, S 0061f830), so they draw in
        // creation order]
        worldUi.SetAnchorsPreset(Control.LayoutPreset.FullRect);
        ui.AddChild(worldUi);
        ui.MoveChild(worldUi, 0);
        cursorMarker = new CursorCellMarker(rc.Texture(ConstructionIcons.CursorAtlas));
        worldUi.AddChild(cursorMarker);
        if (renderer.Map is { } shown)
        {
            var templates = rc.Document(BuildMenuLayout.TemplatesFile);
            // the soldier overlays stand on their characters' tops (OverlaySettler::UpdatePositionFromSettler S 0064ba40)
            var characters = renderer.Layer<Characters.CharacterLayer>();
            infoOverlays = new InfoMaps.InfoOverlayPanel(new Panels.UiBuilder(templates, rc.Texture), templates, rc.Document(BuildingIcons.File),
                () => host.World, shown.Geometry, local, id => characters is not null && characters.TryTop(id.Value, out var top) ? (Vector3?)top : null);
            worldUi.AddChild(infoOverlays);
            infoOverlays.Sync();
        }
        overlay = renderer.Layer<BuildOverlayLayer>();
        // the overlay's player is the game screen's (its +0xfff4, the local player; Scene::RenderPostFxAndOverlay S 00680a00), and
        // AddCellsInRect S 006b36d0 draws nothing for a player whose active byte (+0x50) is clear. The byte changes only in
        // Player::Reset S 005bea50, before the map is shown, so no change of it needs to mark the overlay's blocks.
        if (overlay is not null)
            overlay.Flags = c => host.World.View<IPlayersView>() is { } players && !players.IsActive(local) ? 0 : flags(c);
        else GD.PrintErr("core.game.build: the renderer has no build overlay layer; the info map shows nothing");
        markerMaterial.RenderPriority = 1;
        marker.Layers = RenderLayers.Overlays;
        marker.MaterialOverride = markerMaterial;
        renderer.AddChild(marker);
        preview = new StreetPreviewNode(renderer);
        renderer.AddChild(preview);
        match.Build = this;
    }

    /// <summary>
    /// The build mode of a match: the world's construction flags for the local player, or the debug rule when the game was
    /// started with <see cref="DebugBuildFlags.Option"/>.
    /// </summary>
    public static BuildController ForMatch(MapRenderer renderer, Control ui, CurrentMatch match, IntentEmitter intents, ISimHost host, int local)
    {
        Func<MapPos, uint>? debug = null;
        if (DebugBuildFlags.Requested)
        {
            var starts = host.World.View<MapSystem>()?.Info.StartPositions;
            var start = starts is not null && local < starts.Count ? starts[local] : MapPos.None;
            GD.Print($"core.game.build: DEBUG construction flags from {DebugBuildFlags.Option}, not the simulation's (start {start})");
            debug = c => host.World.Map is { } m ? DebugBuildFlags.Rule(m, c, local, start) : 0;
        }
        return new BuildController(renderer, ui, match, intents, host, local, debug);
    }

    /// <summary>
    /// The info-map mode is on.
    /// </summary>
    public bool InfoMap => infoMap;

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
    public InfoBoxView? Box => box;

    /// <summary>
    /// The action panel.
    /// </summary>
    public ActionPanelView? Panel => panel;

    /// <summary>
    /// Moves the camera to a cell (the match's <c>FocusCell</c>: <c>Camera::FocusOnCell</c> S 00785fe0); set by the match.
    /// </summary>
    public Action<MapPos>? FocusCell { get; set; }

    /// <summary>
    /// <c>GoodButton::OnClicked</c> S 0062fe50: the action panel closes (<c>ActionButtonPanel::CloseUnlessConfirming</c>
    /// S 005f0510, before the unique is looked at), then a usable unique has the camera jump to its cell
    /// (<c>nMenu_FocusCameraOnUnique</c> S 00648de0, <see cref="GoodButtonRules.TryResolveCell"/>). The selection stays. The click
    /// sound and the parent's <c>OnChildClicked</c> are the button's own (<see cref="Panels.UiButton"/>, the store's toggle).
    /// <para>
    /// [TODO] S 00648de0: the map object's render instance of the unique (<c>GetInstanceByUnique</c> S 0068e0f0) pre-sets the
    /// camera's eye to its position (<c>Camera::SetEyePosition</c> S 00784f10; the eye's z is the only part that survives the
    /// next view solve, [inferred]). [TODO] S 00648de0: the second <c>CloseUnlessConfirming</c> after a focus restarts the
    /// 0.2 s fade; here the panel's fade runs once.
    /// </para>
    /// </summary>
    void FocusUnit(EntityId? unit)
    {
        panel?.CloseUnlessConfirming();
        if (GoodButtonRules.TryResolveCell(host.World, unit, out var cell)) FocusCell?.Invoke(cell);
    }

    /// <summary>
    /// The street preview drawn.
    /// </summary>
    public StreetPreviewNode Preview => preview;

    /// <summary>
    /// A cell taken for the cursor's (unattended runs, <c>core.game.hover</c>): the street preview and the cursor's cell
    /// marker follow it; none follows the mouse.
    /// </summary>
    public MapPos HoverOverride { get; set; } = MapPos.None;

    readonly WorldTooltip? tooltip;

    /// <summary>
    /// The world hover tooltip.
    /// </summary>
    public WorldTooltip? Tooltip => tooltip;

    // UpdateHoverTooltipIfCellVisible S 005efd60: no cinematic, the cursor cell in the map and explored by the local player;
    // then the settler and the building the mouse ray hits and the cell's flag, building and sign (HoverTipRules)
    HoverTip? HoverProbe()
    {
        var w = host.World;
        // nMenu::Game::Update S 005efea0 returns before the tooltip while the game is paused: the tip stays as it was
        // [TODO] S 005efd60 / S 005efea0: the cursor's visibility, the local player's active flag, the system state 3, a focus
        // dialog updated this frame and menu screen slot 1 are not tested
        if (match.Paused || match.CinematicOpen || hovered.IsNone || w.Map is not { } map || !map.InMap(hovered) || !map.IsExplored(hovered, local)) return null;
        var camera = renderer.Camera;
        var mouse = GetViewport().GetMousePosition();
        var origin = camera.ProjectRayOrigin(mouse);
        var dir = camera.ProjectRayNormal(mouse);
        var settler = renderer.Layer<Characters.CharacterLayer>() is { } characters ? HoverPicks.Character(characters, origin, dir) : EntityId.None;
        var buildings = renderer.Layer<Buildings.BuildingLayer>();
        var hits = Hits(origin, dir);
        return HoverTipRules.For(w, local, hovered, settler, hits.Building, id => buildings?.Node(id.Value) is not null, Sadk.Engine.Text.Locale.Fetch,
            hits.Ship);
    }

    readonly MapObjectPickList picks = new();

    /// <summary>
    /// The map-object layer's objects the picks walk (buildings and route buoys, in the original's list order).
    /// </summary>
    public MapObjectPickList Picks => picks;

    /// <summary>
    /// The ships' feed (their points on the ground for the ship pick); null picks no ships.
    /// </summary>
    public Characters.ShipFeed? Ships { get; set; }

    /// <summary>
    /// What the ray through a screen point hits (<see cref="WorldPicks"/>): the building and the route buoy of the map-object
    /// pick, and the ship.
    /// </summary>
    public WorldHits HitsAt(Vector2 screen)
    {
        var camera = renderer.Camera;
        return Hits(camera.ProjectRayOrigin(screen), camera.ProjectRayNormal(screen));
    }

    WorldHits Hits(Vector3 origin, Vector3 dir)
    {
        var w = host.World;
        var hit = WorldPicks.MapObject(picks, e => WorldPicks.Bounds(renderer, e), origin, dir);
        var ship = renderer.Layer<Characters.CharacterLayer>() is { } characters
            ? WorldPicks.Ship(characters, Ships, origin, dir, Sadk.Presentation.Rendering.PresentationClock.Current.Game) : EntityId.None;
        return new WorldHits(WorldPicks.Building(hit, w), ship, WorldPicks.Route(hit, w));
    }

    /// <summary>
    /// Moves the mouse onto a point of the world (unattended runs, <c>core.game.pointer</c>): a cell's point raised by
    /// <paramref name="up"/>, or, with <paramref name="settler"/>, the bounding sphere's centre of the first drawn settler of
    /// the local player of that type. The point on the screen, or null when there is none.
    /// </summary>
    public Vector2? PointAt(MapPos c, float up, SettlerType? settler)
    {
        if (renderer.Map is not { } map || GetViewport().GetCamera3D() is not { } camera) return null;
        Vector3? at = null;
        if (settler is { } type && renderer.Layer<Characters.CharacterLayer>() is { } characters)
        {
            foreach (var r in characters.Records)
                if (r.Drawn && r.Visual is { } v && v.Look.Levels.Length > 0 && host.World.TryGet<ISettlerView>(new EntityId(r.Id), out var s)
                    && s.Owner == local && s.SettlerType == type)
                {
                    at = r.Transform.Origin + HoverPicks.Sphere(v.Look.Levels[0].Positions).Centre;
                    break;
                }
        }
        else if (!c.IsNone)
        {
            var p = map.Geometry.CellCenter(c);
            p.Y = map.Geometry.HeightAt(p.X, p.Z) + up;
            at = p;
        }
        if (at is not { } point || camera.IsPositionBehind(point)) return null;
        var screen = camera.UnprojectPosition(point);
        GetViewport().WarpMouse(screen);
        return screen;
    }

    /// <summary>
    /// Moves the mouse onto a ship (unattended runs, <c>core.game.pointer {ship}</c>): its id, or <c>own</c> for the local player's
    /// first ship; the point is the centre of its pick sphere (<see cref="WorldPicks.SphereEntry"/>'s sphere). The point on the
    /// screen, or null.
    /// </summary>
    public Vector2? PointAtShip(string ship)
    {
        if (renderer.Layer<Characters.CharacterLayer>() is not { } characters || GetViewport().GetCamera3D() is not { } camera) return null;
        foreach (var r in characters.Records)
        {
            if (r.Spec.Family != Characters.CharacterFamily.Ship || r.Visual is not { } v || v.Look.Levels.Length == 0) continue;
            bool wanted = long.TryParse(ship, out var id) ? r.Id == id
                : ship == "own" && host.World.TryGet<IShipView>(new EntityId(r.Id), out var view) && view.Owner == local;
            if (!wanted) continue;
            // the hull's box centre in the world (the ship's drawn place)
            if (WorldPicks.ShipBounds(characters, r.Id, Sadk.Presentation.Rendering.PresentationClock.Current.Game) is not { } box) return null;
            var at = box.GetCenter();
            if (camera.IsPositionBehind(at)) return null;
            var screen = camera.UnprojectPosition(at);
            GetViewport().WarpMouse(screen);
            return screen;
        }
        return null;
    }

    /// <summary>
    /// Moves the mouse onto a sea route's buoy (unattended runs, <c>core.game.pointer {route, end}</c>): the centre of its box. The
    /// point on the screen, or null.
    /// </summary>
    public Vector2? PointAtBuoy(EntityId route, int end)
    {
        if (GetViewport().GetCamera3D() is not { } camera
            || WorldPicks.Bounds(renderer, new MapObjectPickList.Entry(MapObjectPickList.BuoyKind, route, end)) is not { } box) return null;
        var at = box.GetCenter();
        if (camera.IsPositionBehind(at)) return null;
        var screen = camera.UnprojectPosition(at);
        GetViewport().WarpMouse(screen);
        return screen;
    }

    /// <summary>
    /// A left click at a screen point through the viewport's input (a press and a release), as a player's click arrives.
    /// </summary>
    public void MouseClick(Vector2 at)
    {
        GetViewport().WarpMouse(at);
        foreach (bool down in new[] { true, false })
            GetViewport().PushInput(new InputEventMouseButton
            {
                ButtonIndex = MouseButton.Left, Pressed = down, Position = at, GlobalPosition = at, ButtonMask = down ? MouseButtonMask.Left : 0,
            });
        GD.Print($"core.game.pointer: left click at {at}");
    }

    readonly Queue<(int Tick, string Intent)> script = new();
    Vector2? clickScreen;

    /// <summary>
    /// Where a cell's point lies on the screen, or null when it is not in front of the camera.
    /// </summary>
    public Vector2? ScreenOf(MapPos c)
    {
        if (renderer.Map is not { } map || GetViewport().GetCamera3D() is not { } camera) return null;
        var p = map.Geometry.CellCenter(c);
        p.Y = map.Geometry.HeightAt(p.X, p.Z);
        return camera.IsPositionBehind(p) ? null : camera.UnprojectPosition(p);
    }

    /// <summary>
    /// An unattended run's interface script (<c>core.game.uiscript {file}</c>): one intent per line, <c>&lt;tick&gt; &lt;intent&gt;</c>
    /// (<c>30 core.game.street?x=46&amp;y=55</c>), emitted once the world has run that tick; <c>#</c> starts a comment. The
    /// command line's <c>--emit</c> runs before the first tick, when the session still drops commands.
    /// </summary>
    public int RunScript(string path)
    {
        foreach (var raw in File.ReadAllLines(path))
        {
            var line = raw.Trim();
            if (line.Length == 0 || line.StartsWith('#')) continue;
            var parts = line.Split(' ', 2, StringSplitOptions.TrimEntries);
            if (parts.Length == 2 && int.TryParse(parts[0], out int tick)) script.Enqueue((tick, parts[1]));
            else GD.PrintErr($"core.game.uiscript: {path}: not \"<tick> <intent>\": {line}");
        }
        return script.Count;
    }

    /// <summary>
    /// The menu.
    /// </summary>
    public BuildMenuView Menu => menu;

    /// <summary>
    /// The match's tick records: a change of the local player's construction flags rebuilds the overlay's regions under it.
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
            picks.Apply(e);
            infoOverlays?.Apply(e);
            if (e is MapChanged m) overlay?.Note(m, local);
        }
    }

    /// <summary>
    /// Takes the build mode away (the match closes).
    /// </summary>
    public void Close()
    {
        if (match.Build == this) match.Build = null;
        if (overlay is not null) { overlay.Flags = null; overlay.Alpha = 0; }
        marker.QueueFree();
        worldUi.QueueFree();
        preview.QueueFree();
    }

    /// <summary>
    /// The info maps 2 and 3 (the overlay panel).
    /// </summary>
    public InfoMaps.InfoOverlayPanel? InfoOverlays => infoOverlays;

    /// <summary>
    /// <c>btInfoMap2</c> (layer 0) or <c>btInfoMap3</c> (layer 1): <c>OverlayPanel::ToggleLayer</c> S 0061faf0, from
    /// <c>nMenu::Game::OnButtonClick</c> S 005eb850. Independent of <c>btInfoMap1</c>.
    /// </summary>
    public void ToggleInfoLayer(int layer) => infoOverlays?.ToggleLayer(layer);

    /// <summary>
    /// <c>btInfoMap1</c>: info-map mode on or off, with the fade.
    /// </summary>
    public void ToggleInfoMap()
    {
        autoInfoMap = false;
        SetInfoMap(!infoMap);
    }

    void SetInfoMap(bool on)
    {
        infoMap = on;
        fadeFrom = lastDrawn;
        fadeTo = on ? 1 : 0;
        fadeStart = Godot.Time.GetTicksUsec() / 1e6;
    }

    /// <summary>
    /// A left click on a cell, as the original's <c>MenuSelection::HandleClick</c> takes it (also the unattended
    /// <c>core.game.buildmenu?x=…&amp;y=…</c>).
    /// </summary>
    public void Click(MapPos c) => Click(c, ScreenOf(c));

    /// <summary>
    /// A left click on a cell at a screen position (where the action panel opens).
    /// </summary>
    public void Click(MapPos c, Vector2? screen)
    {
        clickScreen = screen;
        if (selection.Mode == 2)
        {
            if (chosen is { } type && !direct)
            {
                // the type-first placement: every click sends, the mode stays (S 00617a1f)
                if (InMap(c)) Send(type, c);
                return;
            }
            Reset();
        }
        if (selection.Mode == 3)
        {
            // street placement: StreetBuildMode::HandleClick and its result (always consumed)
            var r = selection.ClickInStreetMode(c);
            GD.Print($"core.game.select: street click at ({c.X}, {c.Y}): {(r?.ToString() ?? "no street mode")}, waypoints {selection.Street?.Waypoints.Count ?? 0}");
            return;
        }
        // mode 1: the object on the cell first (Cursor::SelectAtCursor, RefreshFromGameSelection), with what the ray through the
        // clicked point hits (the mouse's, or the cell's point for a click given as a cell)
        var hits = screen is { } at && renderer.IsInsideTree() ? HitsAt(at) : WorldHits.None;
        var drawnBuildings = renderer.Layer<Buildings.BuildingLayer>();
        if (selection.SelectAt(c, hits, id => drawnBuildings?.Node(id.Value) is not null)) return;
        uint f = flags(c);
        if ((f & 0x1f) != 0) BeginPlacement(c, f);
        else if (f == 0x20)
        {
            // SelectCell S 00617770: the create-flag box (0x13); the cell's marker is the selection ring's (SelectionRing)
            selection.SelectCell(c);
        }
    }

    /// <summary>
    /// A building made the selection from outside the world (<c>SacrificePanel::OnItemClicked</c> S 00624bd0, after
    /// <c>Selection::ResetHandles</c> and <c>Selection::SelectBuilding</c>): <c>MenuSelection::ResetAndRefresh(1)</c> S 00617db0 resets
    /// the menu selection (<c>ResetSelection</c> S 00615d10, the mode stays) and in mode 1 refreshes it from the building with the
    /// action panel at <paramref name="cursor"/> (<c>RefreshFromGameSelection</c> S 00617800); then, in every mode, the menu
    /// selection's cell becomes <paramref name="cell"/> (building <c>+0x20</c>/<c>+0x24</c>). The game's selection
    /// (<c>ai::game::Selection</c>, <c>Selection::SelectBuilding</c> S 005351b0) holds the building in every mode
    /// (<see cref="MenuSelection.GameTarget"/>), for its later readers; the build menu's own state of mode 2 is left as it is.
    /// </summary>
    public void SelectBuilding(EntityId building, MapPos cell, Vector2 cursor)
    {
        // [TODO] S 005eb850: two readers of the game selection (MenuSelection.GameTarget) are not built: btBack/btForward
        // (nMenu::Game::OnButtonClick -> Selection::CycleSameTypeBuilding S 00535300 / S 005354c0, then
        // RefreshFromGameSelection(0, 1) S 00617800; HudFrame draws them disabled) and NVillage::System::RemoveBuilding
        // S 00559e00 (S 005350e0, S 00535220).
        clickScreen = cursor;
        selection.SelectGame(new SelectionTarget(GameSelection.Building, building));
        selection.ResetAndRefresh(refreshPanel: true);
        selection.SetCell(cell);
    }

    /// <summary>
    /// A right click on the world (<c>HandleRightClick</c> S 00617bc0). Mode 2 (build placement) shows the create-building box
    /// again when it is hidden (<c>IsVisible</c> S 004a0100 → <c>SetVisible(1)</c> S 004a1090 on the box <c>InfoBoxCreateBuilding</c>),
    /// consumed, the mode kept; when it is visible the mode returns to 1 and the selection resets. The other modes are
    /// <see cref="MenuSelection.RightClick"/>.
    /// </summary>
    /// <returns>whether the press is consumed (see <see cref="MenuSelection.RightClick"/>)</returns>
    public bool RightClick()
    {
        if (selection.Mode != 2) return selection.RightClick();
        if (!menu.Visible)
        {
            menu.Visible = true;
            return true;
        }
        Reset();
        return false;
    }

    /// <summary>
    /// Opens the menu without a cell, type first [the remake's own].
    /// </summary>
    public void OpenTypeFirst()
    {
        Reset();
        if (Entries(0) is not { } entries) return;
        selection.Mode = 2;
        direct = false;
        menu.Open(entries, lastTab = BuildMenuModel.FirstTab(entries, 0, lastTab), BuildMenuModel.HelpKey(0));
    }

    void BeginPlacement(MapPos c, uint filter)
    {
        if (Entries(filter, c) is not { } entries) return;
        // BeginBuildPlacement S 006176d0: mode 2, the create-building box with the create-flag action; the cell's marker is
        // the selection ring's (SelectionRing)
        selection.BeginBuildPlacement(c);
        direct = true;
        cell = c;
        menu.Open(entries, lastTab = BuildMenuModel.FirstTab(entries, filter, lastTab), BuildMenuModel.HelpKey(filter));
    }

    /// <summary>
    /// The menu's buttons for the opening cell's flags (<paramref name="filter"/>, 0 without a cell) and, with a cell
    /// <paramref name="at"/>, the types' placement rules there (<see cref="RulesAllow"/>).
    /// </summary>
    List<BuildMenuEntry>? Entries(uint filter, MapPos? at = null)
    {
        var tribe = host.World.View<IPlayersView>()?.PlayerOf(local).Tribe?.Definition as TribeDef;
        if (tribe is null)
        {
            GD.PrintErr($"core.game.build: player {local} has no tribe; no build menu");
            return null;
        }
        // Player::IsLocked (menu.lockBuilding) is not in the player view yet: nothing is locked
        var skipped = new List<Sadk.Engine.Registry.RegistryEntry>();
        var list = BuildMenuModel.For(tribe, filter, null, skipped, at is { } c ? b => RulesAllow(b, c) : null);
        foreach (var s in skipped) GD.PrintErr($"core.game.build: {s} has a size mask without a plot class (bits 0..4); left out of the menu");
        return list;
    }

    /// <summary>
    /// A type's placement rules at a cell (mods.md §14.1), asked of the simulation's site check as the place command asks it
    /// (<see cref="IBuildingPlacementQueries.PlacementRulesAllow"/>); the cell's construction flags hold the original's tests.
    /// True for a type without rules, which every type of the original is.
    /// </summary>
    bool RulesAllow(BuildingDef type, MapPos c) =>
        type.Placement.Rules.Count == 0 || host.World.Map is not { } m || !m.InMap(c)
        || host.World.View<IBuildingPlacementQueries>() is not { } q || q.PlacementRulesAllow(local, type, c);

    void Choose(BuildMenuEntry e)
    {
        if (!e.Enabled || BuildParams.For(e, MapPos.None) is null) return;
        if (direct)
        {
            if (!InMap(cell)) return;
            Send(e, cell);
            Reset();
            return;
        }
        chosen = e;
        menu.Mark(e);
        if (!infoMap)
        {
            autoInfoMap = true;
            SetInfoMap(true);
        }
    }

    void Send(BuildMenuEntry e, MapPos c)
    {
        if (BuildParams.For(e, c) is { } p) intents.Emit("core.game.build", ("type", p.Type), ("x", p.X), ("y", p.Y));
    }

    /// <summary>
    /// <c>ResetSelection</c> S 00615d10 and mode 1: the box hidden, the marker cleared, the chosen type forgotten; the
    /// info map the type-first placement turned on goes off again.
    /// </summary>
    void Reset()
    {
        selection.Mode = 1;
        selection.Reset();
        ClearBuildState();
    }

    // the build menu's own state back to mode 1's
    void ClearBuildState()
    {
        direct = false;
        chosen = null;
        cell = MapPos.None;
        menu.Mark(null);
        menu.Close();
        MarkCell(MapPos.None, Neutral);
        if (autoInfoMap)
        {
            autoInfoMap = false;
            SetInfoMap(false);
        }
    }

    bool InMap(MapPos c) => renderer.Map is { } m && c.X >= 0 && c.Y >= 0 && c.X < m.Map.Width && c.Y < m.Map.Height;

    public override void _UnhandledInput(InputEvent e)
    {
        // the hotkeys click their HUD buttons while they are shown and enabled (HandleHotkey S 0049ffc0): uiClick0 first
        if (e.IsActionPressed(InfoMapAction))
        {
            GetViewport().SetInputAsHandled();
            if (!match.TakesKey(InfoMapAction)) return;
            match.Hud?.HotkeyClick("btInfoMap1");
            intents.Emit(InfoMapAction);
            return;
        }
        if (e.IsActionPressed(MenuAction))
        {
            GetViewport().SetInputAsHandled();
            if (match.TakesKey(MenuAction)) intents.Emit(MenuAction);
            return;
        }
        foreach (var (action, button) in new[] { (ProductivityAction, "btInfoMap2"), (MilitaryAction, "btInfoMap3") })
            if (e.IsActionPressed(action))
            {
                GetViewport().SetInputAsHandled();
                if (!match.TakesKey(action)) return;
                match.Hud?.HotkeyClick(button);
                intents.Emit(action);
                return;
            }
        for (int b = 1; b <= 4; b++)
            if (e.IsActionPressed(ActionKey(b)))
            {
                GetViewport().SetInputAsHandled();
                if (!match.TakesKey(ActionKey(b))) return;
                // btAction1..4 click while the panel shows them enabled (ActionButton::OnClick S 006243c0 → Button::OnClicked)
                if (panel is not null && panel.IsVisibleInTree() && panel.Button(b - 1).Enabled)
                    Sadk.Presentation.Audio.UiSounds.Play(Sadk.Presentation.Audio.UiSounds.Click);
                intents.Emit("core.game.action", ("button", b));
                return;
            }
        if (e.IsActionPressed("ui_cancel") && selection.Mode == 2)
        {
            GetViewport().SetInputAsHandled();
            Reset();
            return;
        }
        // Esc in street placement cancels it [the remake's own: the original's Esc reaches only a visible box's close button,
        // and street placement shows none]
        if (e.IsActionPressed("ui_cancel") && selection.Mode == 3)
        {
            GetViewport().SetInputAsHandled();
            selection.Cancel(silent: false);
            return;
        }
        // clicks on the world
        if (e is not InputEventMouseButton mb) return;
        if (mb.ButtonIndex == MouseButton.Left)
        {
            // left clicks on the world are swallowed while the session hangs (OnMouseButton0Down S 005eaae0)
            if (WorldClick(mb, ref leftDown) && !match.Hanging && CellUnder(mb.Position) is { } c) Click(c, mb.Position);
        }
        // no IsGameHanging gate on the right press (S 005eab40), unlike the left one
        else if (mb.ButtonIndex == MouseButton.Right && WorldClick(mb, ref rightDown)) RightClick();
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

    MapPos? CellUnder(Vector2 screen) =>
        renderer.Pick(screen) is { } p && renderer.CellAt(p.X, p.Z) is { } c ? new MapPos(c.X, c.Y) : null;

    public override void _Process(double delta)
    {
        // the fade advances only while the game is not paused (nMenu::Game::Update returns before it)
        if (fadeStart >= 0 && !match.Paused)
        {
            double t = Godot.Time.GetTicksUsec() / 1e6 - fadeStart;
            float a = t <= FadeSeconds ? fadeFrom + (float)(t / FadeSeconds) * (fadeTo - fadeFrom) : fadeTo;
            if (t > FadeSeconds) fadeStart = -1;
            if (overlay is not null) overlay.Alpha = a;
            // the overlay keeps the colour it last drew with (S 00688c40 copies it only while alpha > 0)
            if (a > 0) lastDrawn = a;
        }
        while (script.Count > 0 && host.World.Tick >= script.Peek().Tick)
        {
            var (tick, intent) = script.Dequeue();
            GD.Print($"core.game.uiscript: tick {host.World.Tick} (at {tick}): {intent}");
            intents.Emit(Sadk.Engine.Intents.Intent.Parse(intent, "core.game.uiscript"));
        }
        // the selection's per-frame rule (MenuSelection::Update S 006163f0), the box's contents, the street preview
        selection.Update();
        RefreshBox();
        UpdateStreetPreview();
        // the world's pictures stay under the HUD widgets added later
        if (worldUi.GetParent() is { } uiRoot && worldUi.GetIndex() != 0) uiRoot.MoveChild(worldUi, 0);
        // the cursor's cell, picked every frame as nGame::Cursor::Update S 0078a2b0 picks it
        hovered = !HoverOverride.IsNone ? HoverOverride
            : renderer.Map is not null && CellUnder(GetViewport().GetMousePosition()) is { } h ? h : MapPos.None;
        // the overlay skips the cursor's cell (S 006b36d0), where the cursor draws its own icon (S 007885e0)
        if (overlay is not null) overlay.Excluded = hovered;
        UpdateCursorMarker();
        if (selection.Mode == 2 && chosen is { } type && !direct)
            MarkCell(hovered, ConstructionIcons.TypeFits(flags(hovered), type.Building.Size) && RulesAllow(type.Building, hovered) ? Fits : DoesNotFit);
    }

    // Cursor::UpdateCellMarker S 007885e0 in normal mode: the cell's highlighted icon, unless its flags are 0. In placement
    // mode (street placement, mode 3) the original shows a placement picture of ui_ingame5 instead; the remake marks that
    // cell with UpdateStreetPreview's hexagon, so the icon is hidden then.
    void UpdateCursorMarker()
    {
        if (cursorMarker is null) return;
        int icon = -1;
        var ground = Vector3.Zero;
        if (!hovered.IsNone && selection.Mode != 3 && renderer.Map is { } map)
        {
            icon = ConstructionIcons.IconIndex(flags(hovered));
            ground = map.Geometry.CellCenter(hovered);
            ground.Y = map.Geometry.HeightAt(ground.X, ground.Z);
        }
        cursorMarker.Show(GetViewport().GetCamera3D(), ground, icon);
        // unattended runs say what the cursor shows on the cell they hover
        if (!HoverOverride.IsNone && (hovered, cursorMarker.Icon) != loggedHover)
        {
            loggedHover = (hovered, cursorMarker.Icon);
            GD.Print($"core.game.build: cursor on ({hovered.X}, {hovered.Y}), flags 0x{flags(hovered):x2}: icon {cursorMarker.Icon} at {cursorMarker.Position} size {cursorMarker.Size}");
        }
    }

    (MapPos, int) loggedHover = (MapPos.None, -2);

    /// <summary>
    /// The cursor's cell (picked every frame), or <see cref="MapPos.None"/>.
    /// </summary>
    public MapPos Hovered => hovered;

    /// <summary>
    /// The cursor's cell marker (the highlighted construction icon under the mouse).
    /// </summary>
    public CursorCellMarker? CursorMarker => cursorMarker;

    bool Submit(Sadk.Engine.Simulation.IGameCommand c)
    {
        var r = host.Submit(c);
        GD.Print($"core.game.select: {c}: {r}");
        return r.Queued;
    }

    // the selection changed: the info box, the action panel, the build menu and the selection marker follow
    void SyncSelection()
    {
        if (selection.Mode != 2 && (menu.Visible || chosen is not null || direct))
        {
            // the selection left build placement by itself (a cancel from the panel)
            ClearBuildState();
        }
        RefreshBox();
        panel?.Refresh();
        if (selection.Kind is not (SelectionKind.CreateFlag or SelectionKind.Street or SelectionKind.CreateBuilding) && selection.Mode != 3)
            MarkCell(MapPos.None, Neutral);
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
        e?.Attribute(name) is { } a ? (float)Atof(a.Value) : fallback;

    /// <summary>
    /// The C runtime's <c>atof</c>: leading white space, then the longest decimal number prefix; 0 when there is none.
    /// </summary>
    public static double Atof(string s)
    {
        var m = System.Text.RegularExpressions.Regex.Match(s, @"^[ \t\n\v\f\r]*([+-]?(?:\d+\.?\d*|\.\d+)(?:[eE][+-]?\d+)?)");
        return m.Success ? double.Parse(m.Groups[1].Value, System.Globalization.NumberStyles.Float, System.Globalization.CultureInfo.InvariantCulture) : 0;
    }

    void RefreshBox()
    {
        if (box is null || selectionLayout is null) return;
        int kind = selection.Kind;
        if (kind == SelectionKind.None || kind == SelectionKind.CreateBuilding)
        {
            if (box.Visible) box.Hide();
            return;
        }
        var layout = selectionLayout.Box(SelectionKind.BoxElement(kind));
        box.Show(layout, InfoBoxContent.For(host.World, kind, selection.Target, layout?.Headline ?? "", local));
    }

    // street placement: the preview for the cursor's cell (UpdatePreview, only when the cell changed) and the placement
    // cursor's marker: red where no street reaches, green where a flag may be placed, white otherwise (Cursor::UpdateCellMarker
    // S 007885e0 picks the pictures by CanStreetPassCell and CanPlaceFlagAt; the tints are the remake's)
    void UpdateStreetPreview()
    {
        if (selection.Street is not { Ended: false, Cancelled: false } s)
        {
            if (!shownPreview.Equals(StreetPreview.Empty)) preview.Show(shownPreview = StreetPreview.Empty);
            if (selection.Mode != 3 && markerCell != MapPos.None && selection.Kind is not (SelectionKind.CreateFlag or SelectionKind.Street or SelectionKind.CreateBuilding))
                MarkCell(MapPos.None, Neutral);
            return;
        }
        var cursor = !HoverOverride.IsNone ? HoverOverride
            : renderer.Map is not null && CellUnder(GetViewport().GetMousePosition()) is { } h ? h : MapPos.None;
        if (!cursor.IsNone && !s.Done) s.UpdatePreview(cursor);
        if (!s.Preview.Equals(shownPreview))
        {
            preview.Show(shownPreview = s.Preview);
            GD.Print($"core.game.select: street preview for {cursor}: street {preview.Cells.Street} cells, tail {preview.Cells.Tail} cells{(s.Preview.TailRed ? " (red)" : "")}");
        }
        if (selection.Mode != 3 || cursor.IsNone || s.Done) return;
        bool flagFits = host.World.View<IStreetNetQueries>()?.CanPlaceFlagAt(local, cursor) ?? false;
        bool reached = s.Preview.Street.Contains(cursor) || s.Preview.Tail.Contains(cursor);
        MarkCell(cursor, !reached && cursor != s.Waypoints[^1] ? DoesNotFit : flagFits ? Fits : Neutral);
    }

    // the hexagon marker's tints [the remake's own]; the original's mark of the clicked cell is the selection ring
    // (SelectionRing)
    static Color Neutral => new(1, 1, 1, 0.35f);
    static Color Fits => new(0.3f, 1, 0.3f, 0.45f);
    static Color DoesNotFit => new(1, 0.25f, 0.2f, 0.45f);

    /// <summary>
    /// Marks a cell of the remake's own type-first and street placement with a hexagon laid on the drawn terrain; the
    /// original's mark of the clicked cell (<c>x · 4</c> (+2 on odd rows), <c>y · 4</c>, size 4, S 006176d0, S 00617770) is
    /// the selection decal, drawn by <see cref="SelectionRing"/>. <see cref="MapPos.None"/> clears it.
    /// </summary>
    void MarkCell(MapPos c, Color tint)
    {
        markerMaterial.AlbedoColor = tint;
        if (c == markerCell && marker.Visible == !c.IsNone) return;
        markerCell = c;
        if (c.IsNone || renderer.Map is not { } map)
        {
            marker.Visible = false;
            return;
        }
        marker.Mesh = CellMarker.Hexagons(map.Geometry, new[] { c });
        marker.Visible = true;
    }
}
