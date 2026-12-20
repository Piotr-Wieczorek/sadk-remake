using Sadk.Engine;
using Core.Game.Rendering.Selection;
using Core.Game.Village;
using Godot;
using Sadk.Engine.Content;
using Sadk.Engine.Intents;
using Sadk.Engine.Simulation;
using Sadk.Engine.Simulation.ReadModel;
using Sadk.Session;

namespace Core.Game.Rendering.BuildMode;

/// <summary>
/// The build mode's placement (<see cref="BuildController"/>): the state machine of the build menu's mode 2 (the menu opened
/// at a cell or type first, the chosen type, the sends of <c>core.game.build</c>; <c>MenuSelection::HandleClick</c> S 00617910,
/// <c>HandleRightClick</c> S 00617bc0, <c>OnChildClicked</c> S 006340b0), the info map (the overlay layer's fade and the
/// overlay panel's layers), the street placement's preview and the remake's hexagon marker of the type-first placement's cell
/// and of a selected cell.
/// </summary>
public sealed class BuildPlacement
{
    readonly MapRenderer renderer;
    readonly ISimHost host;
    // the world's mod set, whose placement classes' looks (PlotLooks) the menu's tabs and help read
    readonly NamedImplementations? named;

    // the looks of the world's placement classes in the current registry (made once per set, then a lookup)
    PlotLookSet Looks => PlotLooks.For(named);
    readonly IntentEmitter intents;
    readonly MenuSelection selection;
    readonly Func<MapPos, uint> flags;
    readonly int local;
    readonly BuildMenuView menu;
    readonly PlayerRoster? players;
    // the building types a map script locked for the local player (menu.lockBuilding), watched for the whole match: the menu
    // opens with a click, at once, with the locks of the last tick
    readonly WatchedAnswer<LockedBuildingsQuestion, LockedBuildings> locks = new();
    LockedBuildingsQuestion? locksQuestion;
    readonly IBuildOverlay? overlay;
    readonly InfoMaps.InfoOverlayPanel? infoOverlays;
    readonly MeshInstance3D marker = new() { Name = "BuildMarker", Visible = false, CastShadow = GeometryInstance3D.ShadowCastingSetting.Off };
    readonly StandardMaterial3D markerMaterial = new()
    {
        ShadingMode = BaseMaterial3D.ShadingModeEnum.Unshaded, Transparency = BaseMaterial3D.TransparencyEnum.Alpha,
        CullMode = BaseMaterial3D.CullModeEnum.Disabled, DepthDrawMode = BaseMaterial3D.DepthDrawModeEnum.Disabled,
    };
    readonly StreetPreviewNode preview;
    StreetPreview shownPreview = StreetPreview.Empty;
    bool direct;
    // the placement rules of the types the menu at a cell shows, asked once per opening (sim-boundary.md §4.4): until the answer
    // is handed over a type with rules is shown disabled, then the menu is shown again
    readonly AskedAnswer<Core.Game.ReadModel.Queries.PlacementRulesRefuse, HashSet<BuildingDef>> rules = new();
    readonly List<BuildingDef> ruled = new();
    uint menuFilter;
    bool rulesPending;
    MapPos cell = MapPos.None, markerCell = MapPos.None;
    BuildMenuEntry? chosen;
    int lastTab = -1;
    // info map: on or off, the fade's start (real seconds, −1 none), from and to, the alpha last drawn
    bool infoMap, autoInfoMap;
    double fadeStart = -1;
    float fadeFrom, fadeTo, lastDrawn;

    /// <param name="renderer">the match's map renderer (the overlay layer, the marker and the preview)</param>
    /// <param name="host">the tick driver whose world's views are read</param>
    /// <param name="intents">where the chosen building goes</param>
    /// <param name="selection">the menu selection whose mode 2 this is</param>
    /// <param name="flags">the local player's construction flags of a cell</param>
    /// <param name="local">the local player</param>
    /// <param name="menu">the build menu (in the HUD already)</param>
    /// <param name="worldUi">the HUD's control of world pictures the info maps' overlays join (after the cursor marker)</param>
    /// <param name="iconConfig">the match's <c>iconconfig.xml</c></param>
    /// <param name="players">the match's roster (the local player's tribe and whether he plays); without one there is no
    /// build menu</param>
    public BuildPlacement(MapRenderer renderer, ISimHost host, IntentEmitter intents, MenuSelection selection, Func<MapPos, uint> flags,
                          int local, BuildMenuView menu, Control worldUi, Panels.IconConfig iconConfig, PlayerRoster? players = null)
    {
        this.players = players;
        this.renderer = renderer;
        this.host = host;
        named = (host as SimHost)?.Named;
        this.intents = intents;
        this.selection = selection;
        this.flags = flags;
        this.local = local;
        this.menu = menu;
        menu.Chosen += Choose;
        menu.CloseRequested += () => Reset();
        var rc = renderer.Context;
        if (renderer.Map is { } shown)
        {
            var templates = rc.Document(UiLayout.TemplatesFile);
            // the soldier overlays stand on their characters' tops (OverlaySettler::UpdatePositionFromSettler S 0064ba40)
            var characters = renderer.Services.Get<Characters.ICharacterPlaces>();
            infoOverlays = new InfoMaps.InfoOverlayPanel(new UiBuilder(templates, rc.Texture), templates, iconConfig,
                () => host.World, shown.Geometry, local, id => characters is not null && characters.TryTop(id.Value, out var top) ? (Vector3?)top : null,
                PlayerPalette.Of(rc), () => host);
            worldUi.AddChild(infoOverlays);
            infoOverlays.Sync();
        }
        overlay = renderer.Services.Get<IBuildOverlay>();
        // the overlay's player is the game screen's (its +0xfff4, the local player; Scene::RenderPostFxAndOverlay S 00680a00), and
        // AddCellsInRect S 006b36d0 draws nothing for a player whose active byte (+0x50) is clear. The byte changes only in
        // Player::Reset S 005bea50, before the map is shown, so no change of it needs to mark the overlay's blocks.
        if (overlay is not null)
        {
            overlay.Looks = Looks;
            overlay.Flags = c => players is not null && !players.IsActive(local) ? 0 : flags(c);
        }
        else GD.PrintErr("core.game.build: the renderer has no build overlay layer; the info map shows nothing");
        markerMaterial.RenderPriority = 1;
        marker.Layers = RenderLayers.Overlays;
        marker.MaterialOverride = markerMaterial;
        renderer.AddChild(marker);
        preview = new StreetPreviewNode(renderer);
        renderer.AddChild(preview);
    }

    /// <summary>
    /// The menu.
    /// </summary>
    public BuildMenuView Menu => menu;

    /// <summary>
    /// The info-map mode is on.
    /// </summary>
    public bool InfoMap => infoMap;

    /// <summary>
    /// The info maps 2 and 3 (the overlay panel).
    /// </summary>
    public InfoMaps.InfoOverlayPanel? InfoOverlays => infoOverlays;

    /// <summary>
    /// The street preview drawn.
    /// </summary>
    public StreetPreviewNode Preview => preview;

    /// <summary>
    /// A tick record's event: the overlay panel's units and a change of the local player's construction flags, which rebuilds
    /// the overlay's regions under it.
    /// </summary>
    public void Apply(SimEvent e)
    {
        infoOverlays?.Apply(e);
        if (e is MapChanged m) overlay?.Note(m, local);
    }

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
    /// The frame's step of the info map's fade (S 005efea0), which does not advance while the game is paused
    /// (<c>nMenu::Game::Update</c> returns before it).
    /// </summary>
    public void Fade(bool paused)
    {
        if (fadeStart < 0 || paused) return;
        double t = Godot.Time.GetTicksUsec() / 1e6 - fadeStart;
        float a = t <= BuildController.FadeSeconds ? fadeFrom + (float)(t / BuildController.FadeSeconds) * (fadeTo - fadeFrom) : fadeTo;
        if (t > BuildController.FadeSeconds) fadeStart = -1;
        if (overlay is not null) overlay.Alpha = a;
        // the overlay keeps the colour it last drew with (S 00688c40 copies it only while alpha > 0)
        if (a > 0) lastDrawn = a;
    }

    /// <summary>
    /// The overlay skips the cursor's cell (S 006b36d0), where the cursor draws its own icon (S 007885e0).
    /// </summary>
    public void Exclude(MapPos hovered)
    {
        if (overlay is not null) overlay.Excluded = hovered;
    }

    /// <summary>
    /// A left click in mode 2: the type-first placement sends for every click and stays (S 00617a1f), consumed; otherwise mode
    /// 1 and reset, and the click counts again as a mode-1 click (false).
    /// </summary>
    public bool Click(MapPos c)
    {
        if (chosen is { } type && !direct)
        {
            if (InMap(c)) Send(type, c);
            return true;
        }
        Reset();
        return false;
    }

    /// <summary>
    /// A right click in mode 2 (<c>HandleRightClick</c> S 00617bc0): shows the create-building box again when it is hidden
    /// (<c>IsVisible</c> S 004a0100 → <c>SetVisible(1)</c> S 004a1090 on the box <c>InfoBoxCreateBuilding</c>), consumed, the mode
    /// kept; when it is visible the mode returns to 1 and the selection resets.
    /// </summary>
    /// <returns>whether the press is consumed</returns>
    public bool RightClick()
    {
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
        menu.Open(entries, lastTab = BuildMenuModel.FirstTab(entries, 0, lastTab, Looks), BuildMenuModel.HelpKey(0, Looks));
    }

    /// <summary>
    /// <c>BeginBuildPlacement</c> S 006176d0 for a cell whose flags fit a building (<paramref name="filter"/>, the menu's
    /// filter): mode 2, the create-building box with the create-flag action, the "direct" flag set; the cell's marker is the
    /// selection ring's (<see cref="SelectionRing"/>).
    /// </summary>
    public void Begin(MapPos c, uint filter)
    {
        if (Entries(filter, c) is not { } entries) return;
        selection.BeginBuildPlacement(c);
        direct = true;
        cell = c;
        menuFilter = filter;
        menu.Open(entries, lastTab = BuildMenuModel.FirstTab(entries, filter, lastTab, Looks), BuildMenuModel.HelpKey(filter, Looks));
    }

    /// <summary>
    /// The menu's buttons for the opening cell's flags (<paramref name="filter"/>, 0 without a cell) and, with a cell
    /// <paramref name="at"/>, the types' placement rules there (<see cref="RulesAllow"/>).
    /// </summary>
    List<BuildMenuEntry>? Entries(uint filter, MapPos? at = null)
    {
        var tribe = players?.TribeOf(local);
        if (tribe is null)
        {
            GD.PrintErr($"core.game.build: player {local} has no tribe; no build menu");
            return null;
        }
        // RebuildBuildingButtons S 00634db0: a type the map script locked for the local player (menu.lockBuilding) is disabled
        if (locksQuestion is null || locksQuestion.Tribe != tribe) locksQuestion = new LockedBuildingsQuestion(local, tribe);
        Func<Sadk.Engine.Registry.RegistryEntry, bool>? locked =
            locks.TryAnswer(host, host.World, locksQuestion, out var lockedNow) && lockedNow.Ids.Count > 0 ? type => lockedNow.Ids.Contains(type.Id) : null;
        var skipped = new List<Sadk.Engine.Registry.RegistryEntry>();
        ruled.Clear();
        var list = BuildMenuModel.For(tribe, filter, locked, skipped, at is { } c ? b => RulesAllow(b, c) : null, Looks);
        rulesPending = false;
        if (at is { } cellAt && ruled.Count > 0)
        {
            var question = new Core.Game.ReadModel.Queries.PlacementRulesRefuse(local, cellAt, ruled.ToArray());
            bool known = question.Equals(rules.Answered);
            if (!known && rules.Ask(host, host.World, question))
            {
                skipped.Clear();
                ruled.Clear();
                list = BuildMenuModel.For(tribe, filter, locked, skipped, b => RulesAllow(b, cellAt), Looks);
            }
            rulesPending = !known && !rules.Current;
        }
        foreach (var s in skipped) GD.PrintErr($"core.game.build: {s} has a size mask without a plot class (bits 0..4); left out of the menu");
        return list;
    }

    /// <summary>
    /// A type's placement rules at a cell (mods.md §14.1), asked of the simulation's site check as the place command asks it
    /// (<see cref="IBuildingPlacementQueries.PlacementRulesAllow"/>); the cell's construction flags hold the original's tests.
    /// True for a type without rules, which every type of the original is.
    /// </summary>
    bool RulesAllow(BuildingDef type, MapPos c)
    {
        if (type.Placement.Rules.Count == 0) return true;
        ruled.Add(type);
        return rules.Answered is { } answered && answered.Cell == c && answered.Player == local && Array.IndexOf(answered.Types, type) >= 0
            && !rules.Last.Contains(type);
    }

    /// <summary>
    /// Per frame: the placement rules asked for the menu at a cell (<see cref="Core.Game.ReadModel.Queries.PlacementRulesRefuse"/>)
    /// handed over → the menu shown again with them.
    /// </summary>
    public void TakeAnswers()
    {
        // the locks are watched from the match's first frame on, so that the first opening of the menu has them
        if (locksQuestion is null && players?.TribeOf(local) is { } tribe)
            locks.TryAnswer(host, host.World, locksQuestion = new LockedBuildingsQuestion(local, tribe), out _);
        if (!rulesPending || !rules.Take()) return;
        rulesPending = false;
        if (!direct || !menu.Visible || cell.IsNone || Entries(menuFilter, cell) is not { } entries) return;
        menu.Open(entries, lastTab, BuildMenuModel.HelpKey(menuFilter, Looks));
    }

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
    public void Reset()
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

    /// <summary>
    /// The selection changed: when it left build placement by itself (a cancel from the panel), the build menu's state goes
    /// back to mode 1's.
    /// </summary>
    public void FollowSelection()
    {
        if (selection.Mode != 2 && (menu.Visible || chosen is not null || direct)) ClearBuildState();
    }

    /// <summary>
    /// The selection changed: the hexagon marker goes unless the selection is a cell's (create flag, street, create building).
    /// </summary>
    public void UnmarkForSelection()
    {
        if (selection.Kind is not (SelectionKind.CreateFlag or SelectionKind.Street or SelectionKind.CreateBuilding))
            MarkCell(MapPos.None, Neutral);
    }

    /// <summary>
    /// The type-first placement's mark of the cursor's cell: green where the chosen type fits the cell's flags
    /// (<see cref="ConstructionIcons.TypeFits"/>) and its placement rules allow it, red where not.
    /// </summary>
    public void MarkChosenType(MapPos hovered)
    {
        if (selection.Mode == 2 && chosen is { } type && !direct)
            MarkCell(hovered, ConstructionIcons.TypeFits(flags(hovered), type.Building.Size) && RulesAllow(type.Building, hovered) ? Fits : DoesNotFit);
    }

    bool InMap(MapPos c) => renderer.Map is { } m && c.X >= 0 && c.Y >= 0 && c.X < m.Map.Width && c.Y < m.Map.Height;

    /// <summary>
    /// Street placement's preview for the cursor's cell (<c>StreetBuildMode::UpdatePreview</c> S 0078bbe0, only when the cell
    /// changed), every frame while the street mode exists and is not cancelled (<c>nGame::System::Render</c> S 007835d0), also
    /// while it waits for the simulation to finish the street. The cursor's pictures on the cells are the pointer's
    /// (<see cref="StreetCursorMarkers"/>).
    /// </summary>
    /// <param name="cursor">the cursor's cell now (read only while a street is placed)</param>
    public void UpdateStreetPreview(Func<MapPos> cursor)
    {
        if (selection.Street is not { Ended: false, Cancelled: false } s)
        {
            if (!shownPreview.Equals(StreetPreview.Empty)) preview.Show(shownPreview = StreetPreview.Empty);
            return;
        }
        var at = cursor();
        if (!at.IsNone) s.UpdatePreview(at);
        if (!s.Preview.Equals(shownPreview))
        {
            preview.Show(shownPreview = s.Preview);
            GD.Print($"core.game.select: street preview for {at}: street {preview.Cells.Street} cells, tail {preview.Cells.Tail} cells{(s.Preview.TailRed ? " (red)" : "")}");
        }
    }

    // the hexagon marker's tints [the remake's own]; the original's mark of the clicked cell is the selection ring
    // (SelectionRing)
    static Color Neutral => new(1, 1, 1, 0.35f);
    static Color Fits => new(0.3f, 1, 0.3f, 0.45f);
    static Color DoesNotFit => new(1, 0.25f, 0.2f, 0.45f);

    /// <summary>
    /// Marks a cell of the remake's own type-first placement or a selected cell with a hexagon laid on the drawn terrain; the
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
        // a new marker for every cell the cursor reaches: the last one freed at once (OwnedMeshes)
        OwnedMeshes.Replace(marker, CellMarker.Hexagons(map.Geometry, new[] { c }));
        marker.Visible = true;
    }

    /// <summary>
    /// Takes the placement's pictures away (the match closes): the overlay's flags and alpha, the marker and the preview.
    /// </summary>
    public void Close()
    {
        if (overlay is not null) { overlay.Flags = null; overlay.Alpha = 0; }
        locks.Dispose();
        marker.QueueFree();
        preview.QueueFree();
    }
}

/// <summary>
/// The answer of <see cref="LockedBuildingsQuestion"/>: the ids of the locked building types, filled again with every answer.
/// </summary>
[ModApi(Since = "0.3")]
public sealed class LockedBuildings
{
    /// <summary>The locked types' registry ids.</summary>
    public readonly HashSet<int> Ids = new();
}

/// <summary>
/// The building types of a tribe that the map script locked for a player (<c>Player::IsLocked(0, type)</c>, set with
/// <c>menu.lockBuilding</c>; <c>RebuildBuildingButtons</c> S 00634db0 disables their buttons), watched by the build menu
/// (sim-boundary.md §4.4).
/// </summary>
[ModApi(Since = "0.3")]
public sealed record LockedBuildingsQuestion(int Local, TribeDef Tribe) : IWorldRefill<LockedBuildings>
{
    /// <inheritdoc/>
    public LockedBuildings Answer(IWorldView live, LockedBuildings? into)
    {
        var answer = into ?? new LockedBuildings();
        answer.Ids.Clear();
        if (live.View<IMapScriptView>() is not { } script) return answer;
        foreach (var r in Tribe.Buildings)
            if (r.Entry is { } type && script.IsLocked(Local, Core.Game.MapScript.PlayerLocks.Buildings, type.Id)) answer.Ids.Add(type.Id);
        return answer;
    }
}
