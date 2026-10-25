using Godot;
using Sadk.Engine.Assets;
using Sadk.Engine.Intents;
using Sadk.Engine.Mods;
using Sadk.Engine.Simulation;
using Sadk.Presentation.Ui;
using Sadk.Session;
using Core.Game.Rendering.Buildings;
using Core.Game.Rendering.Characters;
using Core.Game.Rendering.LivingMap;
using Core.Game.Rendering.Objects;
using Sadk.Formats.Settings;

namespace Core.Game.Rendering;

/// <summary>
/// <c>core.game.match {map?, slots?, resources?, reveal?, win?, back?, x?, z?, yaw?, pitch?, distance?, ticks?, quit?, log?,
/// stats?, settlers?, place?, replay?, hud?, load?, god?}</c>: an offline free game on a map (docs/remake/sim-boundary.md §4, §5): the simulation builds the world from the
/// map in the tick driver (<see cref="World"/>, <see cref="SimHost"/>), the renderer shows the map as the world holds it,
/// and the map objects come from the world's entity events (<see cref="SimulationObjects"/>), not from the map's lists.
/// The tick driver, the pause and the debug panel are the debug world's (<see cref="SimDebugView"/>).
/// <para>
/// <c>map</c> is a package's logical path or name (the first map package when absent); <c>slots</c> changes the map's own
/// slots (<see cref="MatchSetups.ParseSlots"/>: <c>human:bavarians,computer:egyptians::2</c>); <c>resources</c> is the start
/// resources 0..3 (2), <c>reveal</c> turns the fog of war off, <c>win</c> is the win condition 0..3. The camera is the one
/// core.game's user setting <see cref="CoreGameSettings.CameraStyle"/> names: the original's (<see cref="Camera.MatchCamera"/>)
/// starts on the local player's first finished storage building, the free orbit camera over the local player's start position;
/// either at <c>x</c>, <c>z</c> when given. <c>yaw</c>, <c>pitch</c> (degrees) and <c>distance</c> pose the free camera, so a run
/// that gives any of them sees the match through the free camera. <c>ticks</c>, <c>quit</c> and <c>log</c> run the match unattended as the debug world does.
/// <c>settlers</c> (debug) has the local player's start position send that many NPCs, the first NPC profession of the data,
/// to the cells around a point eight cells east, and half as many workers without a workplace out of a building, through
/// the debug command <see cref="DebugSpawnSettlers"/> after the first tick; the settlers are drawn by the character layer
/// (<see cref="Characters.SettlerFeed"/>). <c>place</c> (debug) places a construction site for the local player after the first
/// tick through the game command <see cref="PlaceBuilding"/> (0x20002): <c>place=&lt;building key&gt;</c> at the placeable cell
/// nearest to the start position, or <c>place=&lt;key&gt;@x,y</c>; its levelled ground, flag and territory reach the renderer
/// as the world's map changes (<see cref="MapChangeRelay"/>).
/// <c>loading=true</c> shows the original's loading panel (<see cref="FreeGame.LoadingPanel"/>) while the match is built, a frame at a
/// time with the original's stages (<see cref="LoadStages"/>), as the free-game panel's start does; without it the same load runs to
/// its end at once (unattended runs that emit intents right after).
/// <c>hud=false</c> hides the panels for pictures of the world. The game screen's frame of the original (<see cref="Hud.HudFrame"/>:
/// the selection picture's buttons, the minimap, the message list) is the HUD; <c>debug=true</c> shows the debug panel (the
/// tick driver's status, speed, pause, log) and the build's report as well. <c>load</c> builds the world from a save (a
/// <c>.aav</c> path, or a name in the save folder, <see cref="CurrentMatch.SaveFolder"/>) instead of the map; the key F5 saves the
/// running match there under the default name (<see cref="CurrentMatch.SaveAction"/>), <c>cbMenu</c>'s <c>!Save</c> under a name
/// typed in the save panel.
/// <c>god</c> (debug, the remake's own) makes players gods (<see cref="MatchSetup.GodPlayers"/>, core.game's
/// <c>GodModeSystem</c>: buildings placed complete, depots always full, soldiers of every level, the whole map seen):
/// <c>god=true</c> the local player, <c>god=0,2</c> the named slots.
/// <c>replay</c> (a <c>.sadkreplay</c>, the headless <c>world --commands=... --log=...</c>
/// writes one) feeds the logged commands in at their ticks instead of taking the player's:
/// </para>
/// <code><![CDATA[
/// --emit=core.game.match?map=MP_2P_steinfjord --shot-after=15 --shot=out.png
/// --emit=core.game.match?map=MP_4P_icicles&slots=human:egyptians,computer&ticks=100&quit=true&log=/tmp/m.sadkreplay
/// --emit=core.game.match?map=MP_2P_steinfjord&reveal=true&settlers=12 --shot-after=40 --shot=settlers.png
/// ]]></code>
/// </summary>
[Mode("core.game.match")]
public sealed class MatchMode : Mode<MatchParams>
{
    readonly CurrentMatch match;
    readonly ModContext ctx;
    MatchView? view;

    public MatchMode(CurrentMatch match, ModContext ctx)
    {
        this.match = match;
        this.ctx = ctx;
    }

    protected override object? Enter(MatchParams p)
    {
        var rc = new RenderContext(ctx);
        var map = p.Map ?? rc.Vfs.Enumerate(AssetKinds.Map).FirstOrDefault()?.Path;
        var made = view = new MatchView(rc, ctx, match, Intents, map, p);
        made.Finished += ok =>
        {
            if (p.Quit) Intents.Emit("engine.quit", ("code", ok ? 0 : 1));
        };
        // loading=true: the loading panel over the screen while the load runs, a frame at a time (FreeGame.MatchLoadingView);
        // a failure there goes the way of a mode that fails to enter (the intent bus's engine.shell)
        if (p.Loading)
            return new FreeGame.MatchLoadingView(rc, made, e => Intents.Emit("engine.shell",
                ("reason", $"the mode core.game.match failed: {e.GetType().Name}: {e.Message}")));
        try { made.Loading.RunToEnd(); }
        catch
        {
            // the bus reports the failure; the half-built view goes
            made.Close();
            made.Free();
            view = null;
            throw;
        }
        GD.Print($"core.game.match: loaded in {made.Loading.ElapsedMs} ms");
        return made;
    }

    public override void Exit() => view?.Close();
}

public sealed record MatchParams(string? Map = null, string? Slots = null, int Resources = 2, bool Reveal = false, int Win = 0,
    string? Back = null, float? X = null, float? Z = null, float? Yaw = null, float? Pitch = null, float? Distance = null,
    int Ticks = 0, bool Quit = false, string? Log = null, bool Stats = false, int Settlers = 0, string? Place = null, string? Replay = null,
    bool Hud = true, bool Debug = false, bool Loading = false, string? Load = null, string? God = null);

/// <summary>
/// The match's node: the renderer, the match camera (the original's or the engine's orbit camera), the game screen's frame (<see cref="Hud.HudFrame"/> with the
/// minimap and the message list), a back button and, with <c>debug</c>, the build's report and the debug panel whose tick
/// driver runs the world (hidden otherwise, it runs all the same). Each published tick record goes to the map objects in
/// order.
/// </summary>
public sealed partial class MatchView : Node3D
{
    MapRenderer renderer = null!;
    // the match camera: the original's or the free orbit camera (CoreGameSettings.CameraStyle; a pose of the run's asks for the
    // free one)
    OrbitCamera? orbit;
    Camera.MatchCamera? original;
    bool posed;
    MapPos startCell = MapPos.None;
    readonly Label report = new() { AutowrapMode = TextServer.AutowrapMode.WordSmart, CustomMinimumSize = new Vector2(520, 0) };
    readonly CurrentMatch match = null!;
    readonly SimulationObjects objects = new();
    SimulationBuildings buildings = null!;
    readonly Streets.SimulationStreets streets = new();
    // the living map's presentation: growing and disappearing deposits, the animals
    readonly AnimalFeed animals = new();
    DepositGrowth? growth;
    readonly List<string> summary = new();
    MapViewStats? stats;
    int debugSettlers;
    string? debugPlace;
    PlayerColours? colours;
    MapChangeRelay? mapChanges;
    World? simWorld;
    Characters.SettlerFeed? settlers;
    Characters.EntrancePasses? doors;
    Characters.ShipFeed? ships;
    Goods.GoodsFeed? goods;
    // the scene's effect callbacks: sacrifice movies, strikes, building buffs (particles.md §3.13)
    Particles.SceneEffects? effects;
    SimDebugView? debug;
    BuildMode.BuildController? build;
    SimHost? host;
    MapData? map;
    double sinceReport;
    // the game screen's frame, the local player's messages and the minimap (hud-panels.md §3.5, §3.7)
    readonly Messages.MessageStore messages = new();
    // the map script's requests the presentation shows (texts in the message list, cinematics skipped)
    ScriptUiPresenter? scriptUi;
    Sadk.Engine.Text.TextService? mapTexts;
    Hud.HudFrame? frame;
    // the quest slots the quest log lists
    readonly Hud.QuestBook quests = new();
    Minimap.MinimapView? minimap;
    PanelContainer? debugBox;
    bool showDebug;
    float tickSeconds = 0.1f;
    // the match's audio, the engine's (Sadk.Presentation.Audio.MatchAudio): listener, game speed, pause, music
    Sadk.Presentation.Audio.MatchAudio? audio;
    // the world's build on its worker thread (Load), and whether the match was closed
    Task? worldBuild;
    bool closed;

    /// <summary>
    /// For Godot, which makes a node type's objects itself in some cases.
    /// </summary>
    public MatchView() { }

    /// <summary>
    /// Makes the match's view; nothing is built yet: <see cref="Loading"/> builds it, run to its end before the view enters
    /// the tree.
    /// </summary>
    public MatchView(RenderContext rc, ModContext ctx, CurrentMatch match, IntentEmitter intents, string? mapPath, MatchParams p)
    {
        Name = "MatchView";
        this.match = match;
        Loading = new MatchLoad(Load(rc, ctx, intents, mapPath, p), OS.IsStdOutVerbose() ? line => GD.Print(line) : null);
    }

    /// <summary>
    /// The match's load (<see cref="Load"/>): run to its end at once, or a frame at a time under the loading panel
    /// (<see cref="FreeGame.MatchLoadingView"/>).
    /// </summary>
    public MatchLoad Loading { get; } = null!;

    /// <summary>
    /// The match's build in the original's loading stages (<see cref="LoadStages"/>, <c>nMenu::Game::OnEnter</c> S 005eed00):
    /// every report comes before the work of its stage, as the original's <c>EmitTick</c> S 00683b50 comes before the work;
    /// the world is built on a worker thread (<see cref="LoadStep.Await"/>). A failure the player can meet (a map or save
    /// that does not read) ends the build early with the report's text; any other exception reaches the load's runner.
    /// </summary>
    IEnumerable<LoadStep> Load(RenderContext rc, ModContext ctx, IntentEmitter intents, string? mapPath, MatchParams p)
    {
        yield return LoadStages.Scene;
        renderer = new MapRenderer(rc, rc.Settings);
        AddChild(renderer);
        buildings = new SimulationBuildings(PlayerPalette(rc));
        // hud=false hides the panels (unattended pictures of the world)
        var hud = new CanvasLayer { Name = "Hud", ProcessMode = ProcessModeEnum.Always, Visible = p.Hud };
        AddChild(hud);
        var ui = UiTheme.Root("Ui");
        hud.AddChild(ui);
        var panel = debugBox = new PanelContainer { Position = new Vector2(8, 8), ThemeTypeVariation = ThemeVariations.Hud };
        ui.AddChild(panel);
        var box = new VBoxContainer();
        panel.AddChild(box);
        showDebug = p.Debug;
        // the way back: at the place of the original's game menu cbMenu (top right, 124 × 32, offset −428 0; its "Main Menu"
        // entry, ingame-ui.md §3.8.8), which the remake does not build yet
        var back = new Button { Name = "Back", Text = "!core.game.match.back" };
        back.SetAnchorsPreset(Control.LayoutPreset.TopRight);
        back.OffsetLeft = -428 - 124;
        back.OffsetRight = -428;
        back.OffsetTop = 0;
        back.OffsetBottom = 32;
        back.Pressed += () => intents.Emit(Intent.Parse(p.Back ?? "core.mainmenu.main"));
        ui.AddChild(back);
        box.AddChild(outcome);
        box.AddChild(report);
        report.Visible = showDebug;
        panel.Visible = showDebug;
        if (mapPath is null) { report.Text = "!core.game.match.nomap"; yield break; }
        report.AutoTranslateMode = AutoTranslateModeEnum.Disabled;      // the report is data, not text keys

        var catalog = ctx.Simulation ?? throw new InvalidOperationException("the mod set has no simulation code");
        yield return LoadStages.MapRenderer;
        if (PrepareWorld(rc, ctx, catalog, mapPath, p) is not { } create) yield break;
        // the config and the building configs: the layers read their tables when they are shown (LoadStages)
        yield return LoadStages.Config;
        // CCharacterMgr::LoadCharacterDefs S 00694c00: the settlers', animals' and ships' definitions, the shared library the
        // character layer takes
        yield return LoadStages.Characters;
        CharacterLibrary.Of(rc);
        yield return LoadStages.BuildingConfigs;
        // BuildWorld S 00784d40 under "Loading rest": the map script and the world, built on a worker thread while the panel
        // is drawn (Close waits for it when the match is left meanwhile)
        yield return LoadStages.Rest;
        var building = Task.Run(create);
        worldBuild = building;
        yield return LoadStep.Await(building);
        if (TakeWorld(building, mapPath) is not { } built) yield break;
        var (world, loaded) = built;
        int local = Enumerable.Range(0, world.Setup.Slots.Count).FirstOrDefault(i => world.Setup.Slots[i].Kind == SlotKind.LocalHuman);
        localPlayer = local;
        ICommandTransport transport = new OfflineTransport(catalog.Commands);
        if (p.Replay is { Length: > 0 } replay)
            try { transport = new ReplayTransport(CommandLog.Read(replay, catalog.Commands)); }
            catch (Exception e) when (e is IOException or InvalidDataException or UnauthorizedAccessException)
            {
                summary.Add($"replay {replay}: {e.Message}");
            }
        host = new SimHost(world, transport, SimHostOptions.For(ctx, local));
        var scriptHost = host;
        scriptUi = new ScriptUiPresenter(messages, c => scriptHost.Submit(c).Queued, local);
        tickSeconds = (float)host.Clock.TickInterval;
        match.Begin(host);
        match.MessageArchive = new Messages.LocalMessageArchive(messages, local);
        Summarise(loaded, world, local);
        // the players' colours for flags and borders, known before their events reach the renderer
        colours = new PlayerColours(PlayerPalette(rc));
        if (world.TryGetSystem<PlayerTable>(out var table))
            foreach (var pl in table.ActivePlayers) colours.Set(pl.Index, pl.ColorIndex);
        objects.Colours = colours;
        objects.ServesHarbour = id => world.TryGet<IFlagView>(id, out var f) && f.Harbour.IsValid;

        // the renderer reads the grids as the world holds them after its build (the start buildings levelled the ground)
        var view = world.Map!;
        loaded.Map.Heights = view.Heights.ToArray();
        loaded.Map.Patterns = view.Patterns.ToArray();
        loaded.Map.GridStates = view.GridStates.ToArray();
        loaded.Map.Territory = view.Territory.ToArray();
        // the fog of war shows the local player's exploration (renderer.md §4.5)
        var explored = new byte[view.Width * view.Height];
        for (int y = 0; y < view.Height; y++)
            for (int x = 0; x < view.Width; x++)
                explored[y * view.Width + x] = view.IsExplored(new MapPos(x, y), local) ? (byte)1 : (byte)0;
        loaded.Map.Exploration[local] = explored;
        if (ReadMapData(rc, loaded, mapPath) is not { } shownMap) yield break;
        map = shownMap;
        shownMap.ViewingPlayer = local;
        // TerrainMesh::UpdateVertexPositions S 006bec70 ("Building Elevation Map"): the layers are shown one by one, the stage's
        // weight shared among them; the terrain's first picture is built when the view enters the tree
        float layerWeight = LoadStages.Elevation / Math.Max(1, renderer.Layers.Count);
        foreach (var _ in renderer.ShowStepwise(shownMap))
            yield return new LoadStep(LoadStages.ElevationKey, layerWeight);
        // NLogic::System::PostLoad S 005273d0 ("Finalizing world"): ten steps of a tenth, the feeds and the game screen
        yield return LoadStages.Finalizing;
        // the world's map changes reach the shown map and its layers (renderer.md §10.1, §15.2)
        mapChanges = new MapChangeRelay(renderer, view);
        if (renderer.Layer<BuildingLayer>() is { } layer)
        {
            layer.Source = buildings;
            // the doors run on the logic clock (timeInfo[0]), and the settlers passing the entrances open them (S 006c7510)
            var doorClock = host;
            layer.LogicTime = () => doorClock.Clock.NextTickTime;
            doors = new Characters.EntrancePasses { Buildings = layer };
        }
        if (renderer.Layer<Streets.StreetLayer>() is { } streetLayer) streetLayer.Source = streets;
        growth = new DepositGrowth(MapObjectVisuals.Parse(rc.Document("visuals/map-objects.xml")));
        // a tree's fall sound at the tree (TreeInstance::StartFalling S 006dd050)
        var treeSounds = Audio.WorldSounds.Of(rc);
        growth.FallStarted += (_, tree) => treeSounds.TreeFalls(tree);
        if (renderer.Layer<Characters.CharacterLayer>() is { } characters)
        {
            var simHost = host;
            characters.Clock = () => new Characters.CharacterClock(simHost.Clock.Tick, simHost.Clock.Alpha(true), simHost.Clock.TickInterval);
            // g_AnimTimeScale also slows the start of a tree's fall (TreeInstance::StartFalling S 006dd050)
            if (characters.Library is { } animLibrary) growth.AnimSpeed = animLibrary.Settings.GlobalSpeed;
            settlers = new Characters.SettlerFeed(characters, map.Geometry) { Doors = doors };
            // a worker's work drives its workplace's animations while it is not away from it, and turns its figure to the work
            // (CharacterWorker::Update S 006c8ab0 reads the logic worker: Worker::IsAwayFromWorkplace S 0065cd70, the speed
            // factor, the work's target)
            if (world.TryGetSystem<SettlerSystem>(out var settlerSystem) && world.TryGetSystem<VillageSystem>(out var village))
            {
                settlers.WorkTarget = id => settlerSystem.ById(new EntityId(id)) is Worker w ? Characters.WorkTargets.Of(world, w) : null;
                settlers.WorkObjectOf = id => settlerSystem.ById(new EntityId(id)) is Worker w ? Characters.WorkTargets.DepositOf(world, w) : null;
                // the felled trees fall on the map objects layer (CharacterWorker::UpdateFellingObject S 006c87d0)
                if (renderer.Layer<ObjectLayer>() is { } workObjects) settlers.WorkObjects = new DepositWorkObjects(growth, workObjects, map);
                // what the other render logics face (CharacterConstructor::Update S 006c8480, CharacterSettler::Update S 006c7640)
                settlers.SiteTarget = id => settlerSystem.ById(new EntityId(id)) is Constructor c ? Characters.WorkTargets.SiteOf(world, c) : null;
                settlers.ShipTarget = id => settlerSystem.ById(new EntityId(id)) is { } s ? Characters.WorkTargets.ShipRideOf(world, s) : null;
                settlers.LookAt = id => world.TryGet<ISettlerView>(new EntityId(id), out var view) ? view.LookAt : null;
                settlers.FightTarget = id => Characters.WorkTargets.OpponentOf(world, id);
                // the route splines of the walks (CharacterMovement::SetPath S 006c5160, StepAlongSpline S 006c4d90): the street
                // in object layer 2 of a cell and the logic path
                settlers.Evasion.Paths = id => settlerSystem.ById(new EntityId(id)) is { } walker ? Characters.WorkTargets.WalkPathOf(walker) : null;
                settlers.Evasion.StreetAt = cell => world.Map is { } streetMap && cell.X >= 0 && cell.Y >= 0 && cell.X < streetMap.Width
                                                    && cell.Y < streetMap.Height && streetMap.ObjectAt(cell, CellLayer.Street) is { IsValid: true } street
                    ? street.Value : -1;
                // the inside flag of a soldier (CharacterSoldier::UpdateAttachedItem S 006c7b50 → Soldier::IsPresentInBuilding)
                if (doors is not null && world.TryGetSystem<MilitarySystem>(out var military))
                    doors.SoldierInBuilding = id => military.SoldierById(new EntityId(id)) is { } soldier && military.IsPresentInBuilding(soldier, true);
                if (renderer.Layer<BuildingLayer>() is { } workplaces)
                {
                    settlers.Workplaces = workplaces;
                    settlers.WorkplaceAnimSpeed = id =>
                        settlerSystem.ById(new EntityId(id)) is Worker { IsAwayFromWorkplace: false } w ? village.WorkAnimSpeedFactor(w) : null;
                }
            }
            // the street evasion resolves only the streets in view (CCharacterMgr::Update S 00692a30)
            settlers.Evasion.Frustum = () => renderer.Camera.GetFrustum().ToArray();
            if (renderer.Layer<Streets.StreetLayer>() is { } evasionStreets)
                settlers.Evasion.StreetBounds = id => evasionStreets.Node(id) is { } n ? n.GlobalTransform * n.GetAabb() : null;
            // the frames of the ships on the slipway stand beside the hulls (ShipMgr::RenderVisibleShips S 00697e70); the swell
            // phases go on from the process's last ship, as the original's global S 0088d9b0 does
            ships = new Characters.ShipFeed(characters, map.Geometry,
                characters.Root is { } shipRoot && characters.Library is { } shipLibrary ? new Characters.ShipFrames(shipLibrary, shipRoot) : null,
                Characters.ShipSwell.Process);
        }
        // the goods at flags, in hands and on sites (renderer.md §14); a held good picks the settler's clips
        if (renderer.Layer<Goods.ItemLayer>() is { } items)
        {
            var feed = goods = new Goods.GoodsFeed(items, map.Geometry);
            items.HeldChanged += (id, good) => settlers?.Hold(id, good, feed.Tick);
            // a settler's own tool or weapon, drawn at its link bone and a selection key when items.xml draws it
            // (InitAttachedItem S 006c7850, ItemTypes_HasTypeForGood S 0069c660)
            if (settlers is not null)
            {
                settlers.DrawsItem = good => items.Settings?.TypeOf(good) is not null;
                settlers.Tools = items;
            }
            // a carrier turns to the stack he puts a good on or takes it from (CCharacter +0x98, S 006909f0)
            items.DirectionHanded += (id, angle) => settlers?.Face(id, angle, feed.Tick);
        }
        yield return LoadStages.Finalizing;
        effects = new Particles.SceneEffects(renderer, map.Geometry, local, tickSeconds);
        yield return LoadStages.Finalizing;
        // the game screen's audio, after the world is built (GameMusic_Init at the end of BuildWorld S 00784d40)
        var geometry = map.Geometry;
        audio = new Sadk.Presentation.Audio.MatchAudio(Sadk.Presentation.Audio.AudioService.Current, host, renderer.Camera,
            (x, z) => geometry.HeightAt(x, z), local);
        AddChild(audio);
        match.PauseChanged += audio.SetPaused;
        // the map's ambient emitters (Ambients::PostLoad S 005366f0 → Sound_AddEmitterAtCell S 0078c320)
        audio.PlaceEmitters(Audio.MapAmbients.Emitters(loaded.Map.Ambients, c => geometry.CellCenter(c)));
        yield return LoadStages.Finalizing;
        debugSettlers = p.Settlers;
        debugPlace = p.Place;
        simWorld = world;
        var start = world.TryGetSystem<MapSystem>(out var ms) && local < ms.Info.StartPositions.Count ? ms.Info.StartPositions[local] : MapPos.None;
        startCell = start;
        posed = p.Yaw is not null || p.Pitch is not null || p.Distance is not null;
        if (posed && CoreGameSettings.Camera == MatchCameraStyle.Original)
            GD.Print("core.game.match: yaw, pitch or distance given: the free camera for this run");
        UseCamera(posed ? MatchCameraStyle.Free : CoreGameSettings.Camera);
        if (p.X is not null || p.Z is not null) FocusPoint(new Vector3(p.X ?? 0, 0, p.Z ?? 0));
        if (orbit is not null)
        {
            if (p.Yaw is { } yaw) orbit.Yaw = Mathf.DegToRad(yaw);
            if (p.Pitch is { } pitch) orbit.Pitch = Mathf.DegToRad(pitch);
            if (p.Distance is { } d) orbit.Distance = d;
            orbit.Apply();
        }
        yield return LoadStages.Finalizing;
        // the autosave timer (nGame::Autosave, ticked by nGame::System::Update S 00780d20 every frame)
        AddChild(new Autosave(host, match, messages, local, () => intents.Emit("core.game.save", ("name", Autosave.SaveName))));

        // the tick driver lives in the debug panel; its records feed the map objects (the build's record comes first)
        debug = new SimDebugView(host, match, intents, new SimDebugParams(p.Ticks, p.Quit, p.Log), "!core.game.match.title");
        debug.Driver.Published += Apply;
        debug.Driver.Advanced += FlushMapChanges;
        debug.Driver.Advanced += Sample;
        debug.Finished += ok => Finished?.Invoke(ok);
        // its close button hides it; the match runs on. Hidden unless asked for (debug=true): the tick driver runs all the same
        debug.CloseRequested += () => debug.Visible = false;
        debug.Visible = showDebug;
        ui.AddChild(debug);
        yield return LoadStages.Finalizing;
        // the build menu, the placement clicks and the info-map overlay
        build = BuildMode.BuildController.ForMatch(renderer, ui, match, intents, host, local);
        build.Ships = ships;
        build.FocusCell = FocusCell;
        debug.Driver.Published += build.Apply;
        AddChild(build);
        yield return LoadStages.Finalizing;
        // the in-game settings panel (btSettings, the key L): transport priorities, goods distribution, military sliders
        var panelUi = new Panels.UiBuilder(rc.Document(BuildMode.BuildMenuLayout.TemplatesFile), rc.Texture);
        var settingsHost = host;
        match.Settings = new Panels.IngameSettingsPanel(panelUi, rc.Document(Panels.IngameSettingsPanel.LayoutFile), host, local,
            c => settingsHost.Submit(c).Queued, Selection.GoodIcons.Read(rc.Document(BuildMode.BuildingIcons.File)),
            BuildMode.BuildingIcons.Read(rc.Document(BuildMode.BuildingIcons.File)), match, intents,
            rc.Document(BuildMode.BuildingIcons.File));
        ui.AddChild(match.Settings);
        yield return LoadStages.Finalizing;
        // the game screen's frame behind every panel: the selection picture's buttons, the minimap, the message list
        frame = new Hud.HudFrame(panelUi, rc.Document(BuildMode.BuildMenuLayout.LayoutFile), rc, intents, host);
        ui.AddChild(frame);
        ui.MoveChild(frame, 0);
        match.Hud = frame;
        // the selection picture bottom left: the selected object drawn once per selection; its marker on the ground
        frame.AttachSelectionPreview(new Hud.SelectionPreview(renderer, build.Selection));
        // the marker turns with the simulation's accumulated seconds (SelectionMarker::UpdateDecal S 006b0d00)
        var ringHost = host;
        renderer.AddChild(new Selection.SelectionRing(renderer, build.Selection, local) { SimTime = () => ringHost.Clock.Now });
        yield return LoadStages.Finalizing;
        if (frame.Root is { } gameRoot)
        {
            minimap = new Minimap.MinimapView(panelUi, gameRoot.Child("miniMap"), rc, map, world, local, colours, FocusVertex, renderer,
                Minimap.MinimapSymbols.Read(rc.Document(Minimap.MinimapSymbols.File)));
            frame.AttachMinimap(panelUi, minimap, intents);
            var list = new Messages.MessageListView(panelUi, gameRoot.Child("messages"), messages, rc.Texture);
            // Messages::Update S 005f86a0: a camera in another mode goes back to the standard one before the jump
            list.GoTo += cell =>
            {
                original?.ToStandardMode();
                FocusCell(cell);
            };
            list.Symbol += (type, cell) => minimap.Symbols.Add(type, cell.X, cell.Y);
            frame.AttachMessages(list);
            var statistics = new Hud.StatisticsPanel(panelUi, rc.Document(Hud.StatisticsPanel.LayoutFile), host, local, colours,
                rc.Document(BuildMode.BuildingIcons.File));
            frame.AttachStatistics(statistics);
            // a building row's click (StatsBuilding::OnButtonClick S 00643a90): Selection::ResetHandles and SelectBuilding, the
            // building's cell into the menu selection, RefreshFromGameSelection(0, 1): no panel, the camera to the cell
            if (build is { } statisticsBuild)
                statistics.BuildingChosen += (id, cell) =>
                {
                    statisticsBuild.Selection.SelectGame(new Selection.SelectionTarget(Selection.GameSelection.Building, id));
                    statisticsBuild.Selection.SetCell(cell);
                    statisticsBuild.Selection.RefreshFromGame(refreshPanel: false);
                    FocusCell(cell);
                };
            // the top right bar: the goods bar and the drop-downs cbMessages and cbMenu, which takes the back button's place
            frame.AttachTopBar(panelUi, Hud.GoodSets.Read(rc.Document(Hud.GoodSets.File)),
                Hud.SmallGoodIcons.Read(rc.Document(BuildMode.BuildingIcons.File)), local, entry => frame.MenuChosen(entry, intents));
            if (frame.Menu is not null) back.Visible = false;
            // cbMenu's panels: the load panel (menuLoadSave.xml), the requester of Main Menu and Quit (menurequester.xml)
            var loadSaveLayout = rc.Document(Hud.LoadSavePanel.LayoutFile);
            frame.AttachMenuPanels(new Hud.LoadSavePanel(panelUi, loadSaveLayout, () => CurrentMatch.SaveFolder),
                new Hud.LoadSavePanel(panelUi, loadSaveLayout, () => CurrentMatch.SaveFolder, Hud.LoadSavePanel.SaveMode,
                    () => CurrentMatch.DefaultSaveText(match.MapName, DateTime.Now)),
                new Hud.Requester(panelUi, rc.Document(Hud.Requester.LayoutFile)));
            // the save panel's save: GameFile_Save(0x6e, name) S 005aa260 through the save intent
            if (frame.SavePanel is { } savePanel)
                savePanel.SaveRequested += name => intents.Emit(Intent.Of(CurrentMatch.SaveAction, ("name", name)));
            if (frame.LoadPanel is { } loadPanel)
                loadPanel.LoadRequested += path =>
                {
                    // the menu system starts the save (StartPendingMap): the match mode again from it, with the loading panel
                    var args = new List<(string, object)> { ("load", path), ("loading", true) };
                    if (p.Back is { } way) args.Add(("back", way));
                    intents.Emit(Intent.Of("core.game.match", args.ToArray()));
                };
            if (frame.LeaveRequester is { } requester)
                requester.Confirmed += type =>
                {
                    // ExecuteConfirmed S 006008b0: type 1 quits the program, type 2 returns to the main screen
                    if (type == Hud.Requester.ExitToDesktop) intents.Emit("engine.quit", ("code", 0));
                    else intents.Emit(Intent.Parse(p.Back ?? "core.mainmenu.main"));
                };
            // the sacrifice target chooser behind action 22 of a sacrifice aimed at other players
            frame.AttachSacrificeTargets(panelUi, build.Selection, () => host.World, slot => slot < world.Setup.Slots.Count
                && world.Setup.Slots[slot].Kind != SlotKind.Closed, world.Setup.MapType == 1, local, colours!);
            // the sacrifice bar right of the goods bar and the sacrifice effect (ingame-ui.md §3.8.9); a click on a bar button selects
            // its building
            frame.AttachSacrifices(panelUi, Selection.GoodIcons.Read(rc.Document(BuildMode.BuildingIcons.File)), local);
            if (frame.Sacrifices is { } sacrificeBar && build is { } sacrificeBuild && host is { } sacrificeHost)
                sacrificeBar.BuildingClicked += (id, cursor) => Hud.Sacrifices.SacrificeBar.SelectBuilding(sacrificeBuild, sacrificeHost.World, id, cursor);
            // the quest log behind btQuests, from the quest slots (the victory code's slot 0 is filled before the first record)
            if (world.TryGetSystem<MapScriptSystem>(out var script))
                foreach (var slot in script.Quests.All)
                    if (slot.InUse) quests.Note(slot.ToEvent(), world.Tick);
            int difficulty = world.View<IPlayersView>() is { } players && players.IsActive(local) ? players.PlayerOf(local).State : 2; // Player::ctor S 005bfed0: state 2
            frame.AttachQuestLog(panelUi, quests, difficulty);
            // the quest lines at the right edge (questInfo), standing still while the game is paused
            frame.AttachQuestInfo(panelUi, quests, () => match.Paused);
            frame.Paused = () => match.Paused;
            // the chat with the offline session's chat; offline, the typed cheats: the world's as commands of the local player,
            // the camera's and the map completion here
            var cheatHost = host;
            bool network = world.Setup.Network;
            frame.AttachChat(panelUi, new OfflineChat(local, OfflineChat.LocalName(null)), () => !network, new Hud.TypedCheats
            {
                Submit = c => cheatHost.Submit(c),
                ToggleView = () => original?.ToggleFreeFlight(),
                MapCompleted = CompleteMapLocally,
            });
        }
        // the end-of-game dialogs (menuGameEnd.xml); leaving through them goes the back button's way
        gameEnd = new Hud.GameEndDialog(panelUi, rc.Document(Hud.GameEndDialog.LayoutFile), frame.Statistics);
        gameEnd.Leave += () => intents.Emit(Intent.Parse(p.Back ?? "core.mainmenu.main"));
        ui.AddChild(gameEnd);
        match.GameEnd = gameEnd;
        if (p.Stats) stats = new MapViewStats(renderer);
        ShowReport();
        GD.Print(string.Join("\n", summary));
        // the last of the ten reports stands before the view enters the tree: the renderer's first picture (the terrain's blocks
        // at their levels, TerrainMesh::UpdateVertexPositions S 006bec70 in the remake) is built then
        yield return LoadStages.Finalizing;
    }

    /// <summary>
    /// The map or save read and the world's build prepared (<c>load=</c>: all of it in the build, <see cref="LoadSave"/>; a
    /// map: its package, setup, texts and script read here, the world made in the build); null when the map does not read
    /// (reported).
    /// </summary>
    Func<(World World, LoadedMap Map)>? PrepareWorld(RenderContext rc, ModContext ctx, SimulationCatalog catalog, string mapPath,
        MatchParams p)
    {
        var registry = rc.Registry;
        try
        {
            if (p.Load is { Length: > 0 } save) return () => LoadSave(catalog, registry, save);
            var loaded = MatchMaps.Load(rc.Vfs, registry, mapPath);
            var setup = MatchSetups.ForMap(loaded, registry, p.Slots) with { StartResources = p.Resources, RevealMap = p.Reveal, WinCondition = p.Win };
            setup = setup with { GodPlayers = MatchSetups.GodPlayers(p.God, setup.Slots) };
            // the map's own texts (its quests, briefings and cinematic pages; txt.isValid of the script sees them too)
            if (ctx.Text is { } texts && rc.Vfs.Find(loaded.Ref.Path) is { } packageEntry)
            {
                using var package = MapPackage.Open(rc.Vfs, packageEntry);
                texts.EnterMap(package.Files);
                mapTexts = texts;
            }
            // the script's log, each distinct line once (an error in onLogicTick repeats every tick)
            var printed = new HashSet<string>(StringComparer.Ordinal);
            var script = ctx.MatchScripts is { } support
                ? loaded.ScriptSource(rc.Vfs, support, line => { if (printed.Add(line)) GD.Print(line); })
                : null;
            return () => (new World(catalog, setup, new WorldInputs(registry, loaded.Map, script)), loaded);
        }
        catch (Exception e) when (IsReadFailure(e))
        {
            Fail(mapPath, e);
            return null;
        }
    }

    /// <summary>
    /// The built world, or null when it does not read (reported); any other failure of the build is thrown.
    /// </summary>
    (World World, LoadedMap Map)? TakeWorld(Task<(World World, LoadedMap Map)> build, string mapPath)
    {
        try { return build.GetAwaiter().GetResult(); }
        catch (Exception e) when (IsReadFailure(e))
        {
            Fail(mapPath, e);
            return null;
        }
    }

    /// <summary>
    /// The shown map's assets for the world's map, or null when they do not read (reported).
    /// </summary>
    MapData? ReadMapData(RenderContext rc, LoadedMap loaded, string mapPath)
    {
        try { return MapData.Load(rc, loaded.Ref.Path, loaded.Map, objects, colours); }
        catch (Exception e) when (e is IOException or InvalidDataException or KeyNotFoundException)
        {
            Fail(mapPath, e);
            return null;
        }
    }

    // a map or save that does not read: the player's data, not the program's fault
    static bool IsReadFailure(Exception e) =>
        e is IOException or InvalidDataException or FormatException or KeyNotFoundException or ArgumentException or SaveFormatException;

    void Fail(string mapPath, Exception e)
    {
        report.Text = $"{mapPath}: {e.Message}";
        GD.PrintErr(report.Text);
    }

    /// <summary>
    /// After an unattended run (<c>ticks</c>): whether it went well.
    /// </summary>
    public event Action<bool>? Finished;

    void Apply(TickRecord record)
    {
        // the map's changes first, so the entity events of the records see the new ground; the build's record is in the
        // shown map already
        if (record.Tick >= 0 && mapChanges is { } relay)
            foreach (var e in record.Events.Span)
                if (e is MapChanged mc) relay.Note(mc);
        // the local player's messages (their time falls per tick) and the minimap's changes
        if (record.Tick >= 0) messages.Tick(tickSeconds);
        // the tick the quest lines compare the quests' start with
        if (record.Tick >= 0) quests.Advance(record.Tick);
        foreach (var e in record.Events.Span)
        {
            if (e is MessagePosted m && m.Player == localPlayer) messages.Post(m);
            if (e is MessagesLoaded ml && ml.Player == localPlayer) messages.Restore(ml.Messages);
            if (e is StatisticsSampled ss && frame?.Statistics is { } statistics) statistics.Note(ss);
            if (e is QuestChanged q) quests.Note(q, record.Tick);
            if (record.Tick >= 0) minimap?.Note(e);
        }
        scriptUi?.Apply(record.Events.Span);
        // the sacrifice effect; not for the build's record (a load's restarted sacrifices): [known] Game::OnSacrificeStarted
        // S 005eae20 returns while Game+0xfff4 localPlayerEntry is null; the ctor S 005ee5d0 and OnLeave S 005eb030 null it, and
        // OnEnter S 005eed00 sets it only after BuildWorld S 00784d40, inside which a load's PostLoad (GameFile_FinishLoad
        // S 005aa1b0 → S 0065f540) raises the sacrifices' start. The minimap still hears it (S 005eb2e0 forwards to it first).
        if (record.Tick >= 0) frame?.SacrificeEffect?.Apply(record.Events.Span);
        var characters = renderer.Layer<CharacterLayer>();
        foreach (var e in record.Events.Span)
        {
            objects.Apply(e);
            buildings.Apply(e);
            streets.Apply(e);
            growth?.Apply(e);
            ApplyOutcome(e);
            if (characters is not null && map is not null) animals.Apply(e, record.Tick, characters, map.Geometry);
        }
        // the buildings' door paths, once their entrance flags are there
        streets.Settle(host?.World);
        // the map renderer's logic tick runs before the characters' (Scene::SyncLogicTick S 00680550 → CMapRenderer::SyncLogicTick
        // S 006882c0: the buildings, then the map objects with the trees)
        if (record.Tick >= 0 && tickSeconds > 0) renderer.Layer<BuildingLayer>()?.LogicTick(tickSeconds);
        if (record.Tick >= 0 && tickSeconds > 0) growth?.Tick(1f / tickSeconds);
        doors?.Apply(record);
        settlers?.Apply(record);
        ships?.Apply(record, host?.World);
        goods?.Apply(record);
        // after the feeds: the characters and buildings the effects are placed on exist
        effects?.Apply(record, host?.World);
        if (debugSettlers > 0 && record.Tick >= 0 && host is { } h && simWorld is { } w) SpawnDebugSettlers(h, w);
        if (debugPlace is not null && record.Tick >= 0 && host is { } h2 && simWorld is { } w2) PlaceDebugBuilding(h2, w2);
    }

    void FlushMapChanges(FrameTicks frame)
    {
        mapChanges?.Flush();
        minimap?.Flush();
    }

    /// <summary>
    /// The camera to a cell (a message row's left click, a good button: <c>FocusOnCell</c> S 00785fe0).
    /// </summary>
    public void FocusCell(MapPos cell)
    {
        if (map is null || !map.Geometry.Map.InMap(cell.X, cell.Y)) return;
        if (original is not null) original.FocusOn(map.Geometry.CellCenter(cell));
        else orbit?.JumpTo(map.Geometry.CellCenter(cell));
    }

    /// <summary>
    /// The camera to a ground point in Godot's world (the run's <c>x</c>, <c>z</c>): the original's to the nearest vertex
    /// (<c>FocusOnVertex</c> S 00786060), the free one to the point.
    /// </summary>
    void FocusPoint(Vector3 at)
    {
        if (map is null) return;
        if (original is not null) original.FocusOnPoint(at, map.Geometry);
        else orbit?.JumpTo(at);
    }

    /// <summary>
    /// The camera to a vertex (the minimap's <c>FocusCameraOnCursor</c> S 005f1520 → <c>FocusOnVertex</c> S 00786060), the
    /// free one to the vertex's point. <paramref name="jump"/> marks a jump of the view (<see cref="WorldRenderer.JumpView"/>,
    /// the terrain made for the new place before the frame): the press; the moves of a left drag, which the original focuses
    /// on every mouse move (<c>OnMouseMove_Face8</c> S 005f2130), are not, so a drag does not rebuild the terrain per frame.
    /// </summary>
    void FocusVertex(int vx, int vy, bool jump)
    {
        if (map is null) return;
        var at = map.Geometry.Vertex(vx, vy);
        if (original is not null)
        {
            if (jump) original.FocusOn(at);
            else original.MoveFocus(at);
        }
        else if (orbit is not null)
        {
            if (jump) orbit.JumpTo(at);
            else
            {
                orbit.Focus = at;
                orbit.Apply();
            }
        }
    }

    /// <summary>
    /// Shows the match through the given camera, keeping the ground point the other one looked at; the original's starts on the
    /// local player's storage building (<c>Activate</c> S 007868f0), else on the start position.
    /// </summary>
    void UseCamera(MatchCameraStyle style)
    {
        if (map is null) return;
        // the ground point the view looks at: the original's view ray on the ground, the free camera's focus
        Vector3? keep = original?.LookedAt ?? orbit?.Focus;
        if (original is not null) { RemoveChild(original); original.QueueFree(); original = null; }
        if (orbit is not null) { RemoveChild(orbit); orbit.QueueFree(); orbit = null; }
        match.CameraStyle = style;
        if (style == MatchCameraStyle.Original)
        {
            original = new Camera.MatchCamera(renderer, new Camera.MapCameraTerrain(map.Geometry), HomeBuilding);
            AddChild(original);
            // from the free camera: the point it looked at stays in the middle (not focused as a minimap point, 18 units before it)
            if (keep is { } k) original.TakeOver(k);
            else
            {
                original.Activate();
                // [inferred] no finished storage building of the local player: the original's view stays at its reset point near
                // the map's corner; the remake starts on the start position instead
                if (HomeBuilding() is null && !startCell.IsNone) original.FocusOn(map.Geometry.CellCenter(startCell));
            }
            return;
        }
        orbit = new OrbitCamera(renderer);
        AddChild(orbit);
        if (keep is { } f) orbit.Focus = f;
        else if (!startCell.IsNone) orbit.Focus = map.Geometry.CellCenter(startCell);
        orbit.Apply();
    }

    /// <summary>
    /// <c>FocusOnLocalPlayerBuilding</c> S 007860e0 with <c>NVillage::System::FindCompletedBuildingOfPlayerInList20</c> S 00558730:
    /// the cell of the local player's first building of a storage type (<c>depot</c>, the village's list +0x20) whose two
    /// construction fractions are both at most 0, as a Godot position; null without one. The list's order is the order the
    /// buildings were added in, the remake's ids' order [inferred].
    /// </summary>
    Vector3? HomeBuilding()
    {
        if (simWorld is not { Map: { } m } w || map is null) return null;
        var ids = new List<EntityId>();
        w.Query(EntityKind.Building, new GridRect(0, 0, m.Width - 1, m.Height - 1), ids);
        int local = localPlayer;
        foreach (var id in ids.OrderBy(i => i))
            if (w.TryGet<IBuildingView>(id, out var b) && b.Owner == local && b.Type?.Definition is Sadk.Engine.Content.BuildingDef { Depot: true }
                && b.RemainingA <= 0 && b.RemainingB <= 0)
                return map.Geometry.CellCenter(b.Cell);
        return null;
    }

    // the debug command of the place parameter (place=<building key>[@x,y]), once, after the first tick: a construction
    // site of that type for the local player at the cell, or at the placeable cell nearest to its start position
    void PlaceDebugBuilding(SimHost h, World world)
    {
        var spec = debugPlace!;
        debugPlace = null;
        if (world.Registry is not { } registry || !world.TryGetSystem<MapSystem>(out var ms)) return;
        int local = Enumerable.Range(0, world.Setup.Slots.Count).FirstOrDefault(i => world.Setup.Slots[i].Kind == SlotKind.LocalHuman);
        var parts = spec.Split('@');
        if (!registry.TryGet(Sadk.Engine.Content.BaseKinds.Building, parts[0], out var entry) || entry.Definition is not Sadk.Engine.Content.BuildingDef def)
        {
            GD.PrintErr($"place: no building {parts[0]}");
            return;
        }
        MapPos? cell = null;
        if (parts.Length > 1 && parts[1].Split(',') is [var xs, var ys] && int.TryParse(xs, out int x) && int.TryParse(ys, out int y)) cell = new MapPos(x, y);
        else if (local < ms.Info.StartPositions.Count)
            foreach (var c in HexGrid.Spiral(ms.Info.StartPositions[local], 20))
                if (ms.InMap(c) && ms.Query.CanPlaceBuildingTypeAt(def, c, local)) { cell = c; break; }
        if (cell is not { } at) { GD.PrintErr($"place: no cell for {parts[0]}"); return; }
        if (entry.OriginalId is not { } type) { GD.PrintErr($"place: {parts[0]} has no original id"); return; }
        var result = h.Submit(new PlaceBuilding(type, at.X, at.Y));
        GD.Print($"place: {parts[0]} ({entry.OriginalId:x}) at {at}: {result}");
    }

    // after a frame's ticks: the state the scene samples per tick (sim-boundary.md §6.2)
    void Sample(FrameTicks frame)
    {
        if (host is null || map is null || frame.Records.Count == 0) return;
        if (renderer.Layer<ObjectLayer>() is { } layer) growth?.Update(host.World, layer, map);
        if (renderer.Layer<CharacterLayer>() is { } characters) animals.Sample(host.World, characters, map.Geometry);
        goods?.Sample(host.World);
        buildings.Sample(host.World);
    }

    // the player colours of menu.cfg by colour index (g_PlayerColors S 0087ead8; the military flags' cloth)
    internal static Func<int, Color> PlayerPalette(RenderContext rc)
    {
        string text = "";
        if (rc.Vfs.Find("game/scripts/menu.cfg") is { } e)
        {
            using var s = rc.Vfs.Open(e);
            using var r = new StreamReader(s, System.Text.Encoding.Latin1);
            text = r.ReadToEnd();
        }
        var colours = SettlerColours.PlayerColours(text);
        return i => i >= 0 && i < colours.Length ? new Color(colours[i][0], colours[i][1], colours[i][2]) : Colors.White;
    }

    // the debug command of the settlers parameter, once, after the first tick (commands before tick 0 are dropped)
    void SpawnDebugSettlers(SimHost h, World world)
    {
        int count = debugSettlers;
        debugSettlers = 0;
        if (world.Registry is not { } registry || !world.TryGetSystem<MapSystem>(out var ms)) return;
        int local = Enumerable.Range(0, world.Setup.Slots.Count).FirstOrDefault(i => world.Setup.Slots[i].Kind == SlotKind.LocalHuman);
        if (local >= ms.Info.StartPositions.Count) return;
        var start = ms.Info.StartPositions[local];
        int? Good(Sadk.Engine.Content.SettlerType type) => registry.EntriesByOriginalId(Sadk.Engine.Content.BaseKinds.Good)
            .FirstOrDefault(e => e.Definition is Sadk.Engine.Content.GoodDef g && g.SettlerType == type)?.OriginalId;
        if (Good(Sadk.Engine.Content.SettlerType.Npc) is { } npc)
            h.Submit(new DebugSpawnSettlers(local, npc, start.X, start.Y, count, start.X + 8, start.Y));
        if (Good(Sadk.Engine.Content.SettlerType.Worker) is { } worker && count / 2 > 0)
            h.Submit(new DebugSpawnSettlers(local, worker, start.X, start.Y, count / 2, LeaveBuilding: true));
    }

    // the world as built: the map, the counter, the players, the entities by kind, the build's warnings
    void Summarise(LoadedMap loaded, World world, int local)
    {
        summary.Add($"match on {loaded.Ref.Path} ({loaded.Map.Width} × {loaded.Map.Height}), unique id counter {world.Ids.Next}, " +
                    $"checksum {world.ComputeChecksum():x8}, local player {local}");
        // the game rules a mod changed (docs/remake/mods.md §14): the base game's alone are not listed
        if (world.Rules.Layered) summary.Add($"rules {world.Rules.Fingerprint}");
        if (world.View<IMapScriptView>() is { HasScript: true } script)
            summary.Add($"map script {loaded.Script?.Name}: {script.ErrorCount} Lua errors in the build" +
                        (script.Reports.Count > 0 ? $"; {string.Join("; ", script.Reports.Take(3))}" : ""));
        if (world.TryGetSystem<PlayerTable>(out var players))
            foreach (var pl in players.ActivePlayers)
                summary.Add($"  player {pl.Index}: {pl.Kind} {pl.Name}{(pl.NameIsKey ? " (text key)" : "")}, {pl.Tribe?.Key ?? "no tribe"}, colour {pl.ColorIndex}, team {pl.Team}");
        foreach (var w in world.BuildWarnings.Take(10)) summary.Add($"  warning: {w}");
    }

    void ShowReport()
    {
        var lines = new List<string>(summary);
        lines.AddRange(renderer.Report());
        lines.Add($"map objects from the simulation: {objects.Count}, buildings: {buildings.Count}, animals: {animals.Count}, " +
                  $"growing deposits: {growth?.Count ?? 0}, felled: {growth?.Felled ?? 0}");
        report.Text = string.Join("\n", lines.Take(22));
    }

    public override void _Ready()
    {
        if (stats is not null) AddChild(stats);
    }

    public override void _ExitTree() => LeaveMapTexts();

    // the match's map scope of the texts ends with the match
    void LeaveMapTexts()
    {
        mapTexts?.LeaveMap();
        mapTexts = null;
    }

    public override void _Process(double delta)
    {
        if (debugBox is not null) debugBox.Visible = showDebug;
        if (map is null) return;
        // the camera setting changed in the options: the other camera at once (not for a posed run)
        if (!posed && CoreGameSettings.Camera != match.CameraStyle) UseCamera(CoreGameSettings.Camera);
        // the hulls on the slipway rise within the tick, as the poses move (Ship::UpdateVisuals S 006a5cc0)
        if (ships is not null && renderer.Layer<CharacterLayer>()?.Clock?.Invoke() is { } shipClock) ships.Frame(shipClock.Tick, shipClock.Alpha);
        sinceReport += PresentationClock.Current.RealDelta;
        if (sinceReport < 1) return;
        sinceReport = 0;
        ShowReport();
    }

    /// <summary>
    /// Stops the world and takes the map away (the mode was left), also in the middle of the load: the load ends where it
    /// stands, and a world still being built is waited for, so no worker outlives the match (it reads the registry, the file
    /// system and the texts, which the next mode may change). A second call does nothing.
    /// </summary>
    public void Close()
    {
        if (closed) return;
        closed = true;
        Loading?.Dispose();
        if (worldBuild is not null)
        {
            Task.WaitAny(worldBuild);
            // a failed build the load did not take any more: observed here, not at the finalizer
            _ = worldBuild.Exception;
        }
        LeaveMapTexts();
        if (renderer is null) return;
        if (renderer.Layer<BuildingLayer>() is { } layer) layer.Source = null;
        if (renderer.Layer<Streets.StreetLayer>() is { } streetLayer) streetLayer.Source = null;
        if (debug is not null)
        {
            debug.Driver.Published -= Apply;
            debug.Driver.Advanced -= FlushMapChanges;
            if (build is not null) debug.Driver.Published -= build.Apply;
            debug.Driver.Advanced -= Sample;
            debug.Stop();
        }
        build?.Close();
        match.Settings = null;
        match.MessageArchive = null;
        match.Hud = null;
        match.GameEnd = null;
        if (host is not null) match.End(host);
        // after the pause ended with the game screen (its sounds resumed): the playlist reset, the emitters gone
        if (audio is not null)
        {
            match.PauseChanged -= audio.SetPaused;
            audio.Close();
        }
        animals.Clear();
        renderer.Clear();
        map?.Dispose();
        map = null;
    }
}
