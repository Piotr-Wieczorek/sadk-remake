using Sadk.Engine;
using Core.Game.Settlers;
using Core.Game.Village;
using Core.Game.ReadModel.Queries;
using Godot;
using Sadk.Engine.Assets;
using Sadk.Engine.Intents;
using Sadk.Engine.Mods;
using Sadk.Engine.Registry;
using Sadk.Engine.Simulation;
using Sadk.Presentation.Ui;
using Sadk.Session;
using Core.Game.Rendering.Buildings;
using Core.Game.Rendering.Characters;
using Core.Game.Rendering.LivingMap;
using Core.Game.Rendering.Lobby;
using Core.Game.Rendering.Messages;
using Core.Game.Rendering.Objects;
using Sadk.Formats.Settings;
using Sadk.Session.Net;

namespace Core.Game.Rendering;

/// <summary>
/// <c>core.game.match {map?, slots?, resources?, reveal?, win?, back?, x?, z?, yaw?, pitch?, distance?, ticks?, quit?, log?,
/// stats?, missed?, hide?, settlers?, place?, replay?, hud?, load?, god?, victory?, thread?, guard?, seed?}</c>: an offline free game on a map (docs/remake/sim-boundary.md §4, §5): the simulation builds the world from the
/// map in the tick driver (<see cref="World"/>, <see cref="SimHost"/>), the renderer shows the map as the world holds it,
/// and the map objects come from the world's entity events (<see cref="SimulationObjects"/>), not from the map's lists.
/// The match owns its tick driver (<see cref="MatchSession"/>: the driver, the pause and speed keys, an unattended run's stop);
/// the debug panel (<see cref="SimDebugView"/>) only shows it.
/// <para>
/// <c>map</c> is a package's logical path or name (the first map package when absent); <c>slots</c> changes the map's own
/// slots (<see cref="MatchSetups.ParseSlots"/>: <c>human:bavarians,computer:egyptians::2</c>); <c>resources</c> is the start
/// resources 0..3 (2), <c>reveal</c> turns the fog of war off, <c>win</c> is the win condition 0..3, <c>victory</c> names a
/// mod's victory condition instead (<see cref="MatchSetup.Victory"/>). The camera is the one
/// core.game's user setting <see cref="CoreGameSettings.CameraStyle"/> names: the original's (<see cref="Camera.MatchCamera"/>)
/// starts on the local player's first finished storage building, the free orbit camera over the local player's start position;
/// either at <c>x</c>, <c>z</c> when given. <c>yaw</c>, <c>pitch</c> (degrees) and <c>distance</c> pose the free camera, so a run
/// that gives any of them sees the match through the free camera. <c>ticks</c>, <c>quit</c> and <c>log</c> run the match unattended as the debug world does.
/// <c>settlers</c> (debug) has the local player's start position send that many NPCs, the first NPC profession of the data,
/// to the cells around a point eight cells east, and half as many workers without a workplace out of a building, through
/// the debug command <see cref="DebugSpawnSettlers"/> after the first tick; the settlers are drawn by the character layer
/// (<see cref="Characters.SettlerFeed"/>). <c>place</c> (debug) places a construction site for the local player after the first
/// tick through the game command <see cref="PlaceBuilding"/> (0x20002): <c>place=&lt;building key&gt;</c> at the placeable cell
/// nearest to the start position, or <c>place=&lt;key&gt;@x,y</c>, a type the local player's build menu offers (the command's
/// <c>village.placeBuilding</c> refuses others); its levelled ground, flag and territory reach the renderer
/// as the world's map changes (<see cref="MapChangeRelay"/>).
/// <c>loading=true</c> shows the original's loading panel (<see cref="Sadk.Presentation.Ui.LoadingPanel"/>) while the match is built, a frame at a
/// time with the original's stages (<see cref="LoadStages"/>), as the free-game panel's start does; without it the same load runs to
/// its end at once (unattended runs that emit intents right after).
/// <c>hud=false</c> hides the panels for pictures of the world. The game screen's frame of the original (<see cref="Hud.HudFrame"/>:
/// the selection picture's buttons, the minimap, the message list) is the HUD; <c>debug=true</c> shows the debug panel (the
/// tick driver's status, speed, pause, log) and the build's report as well. <c>load</c> builds the world from a save (a
/// <c>.aav</c> path, or a name in the save folder, <see cref="CurrentMatch.SaveFolder"/>) instead of the map; the key F5 saves the
/// running match there as the quick save and F9 loads it (<see cref="QuickSave"/>), <c>cbMenu</c>'s <c>!Save</c> under a name
/// typed in the save panel.
/// <c>god</c> (debug, the remake's own) makes players gods (<see cref="MatchSetup.GodPlayers"/>, core.game's
/// <c>GodModeSystem</c>: buildings placed complete, depots always full, soldiers of every level, the whole map seen):
/// <c>god=true</c> the local player, <c>god=0,2</c> the named slots.
/// <c>replay</c> (a <c>.sadkreplay</c>, the headless <c>world --commands=... --log=...</c>
/// writes one) feeds the logged commands in at their ticks instead of taking the player's.
/// The ticks run on a thread of their own, on its own clock (<see cref="SimHost.StartThread"/>, sim-boundary.md §4.3);
/// <c>thread=false</c> runs them in the frame instead. <c>guard=true</c> turns the host's fences and the world's thread guard on
/// in a release build too (a debug build has them), so a read of the world from the wrong thread throws. <c>seed=N</c> gives the
/// setup a lobby game seed (<see cref="MatchSetup.GameSeed"/>), as a network match has, so the map's chests are distributed
/// (<c>Game_DistributeChestsForNetworkMatch</c> S 00775dd0); for tests and pictures:
/// </para>
/// <code><![CDATA[
/// --emit=core.game.match?map=MP_2P_steinfjord --shot-after=15 --shot=out.png
/// --emit=core.game.match?map=MP_4P_icicles&slots=human:egyptians,computer&ticks=100&quit=true&log=/tmp/m.sadkreplay
/// --emit=core.game.match?map=MP_2P_steinfjord&reveal=true&settlers=12 --shot-after=40 --shot=settlers.png
/// ]]></code>
/// </summary>
[Mode("core.game.match")]
public sealed class MatchMode : Mode<MatchParams>, IMapMode
{
    readonly CurrentMatch match;
    readonly MatchHandlers handlers;
    readonly NetworkMatchBridge networkMatch;
    readonly ModContext ctx;
    MatchView? view;

    public MatchMode(CurrentMatch match, MatchHandlers handlers, NetworkMatchBridge networkMatch, ModContext ctx)
    {
        this.match = match;
        this.handlers = handlers;
        this.networkMatch = networkMatch;
        this.ctx = ctx;
    }

    /// <summary>
    /// The map the match is on: a save's is the one it was started from (<see cref="SaveGame.ReadStart"/>).
    /// </summary>
    public MapUse? MapOf(Intent args)
    {
        var p = IntentParams.Create<MatchParams>(args);
        var map = p.Load is { Length: > 0 } save ? SaveGame.ReadStart(MatchView.SaveFile(save)).Setup?.Map?.Path
            : p.Map ?? networkMatch.Map ?? ctx.Vfs.Enumerate(AssetKinds.Map).FirstOrDefault()?.Path;
        // a match with other players: everyone runs the map's code
        return map is null ? null : new MapUse(map, RunsScript: true, CodeRequired: networkMatch.Map is not null);
    }

    protected override object? Enter(MatchParams p)
    {
        var rc = new RenderContext(ctx);
        networkMatch.TryTake(out var activeNet);
        var map = p.Map ?? activeNet?.Session.Description.MapName ?? rc.Vfs.Enumerate(AssetKinds.Map).FirstOrDefault()?.Path;
        var made = view = new MatchView(rc, ctx, match, handlers, Intents, map, p, activeNet);
        made.Finished += ok =>
        {
            if (p.Quit) Intents.Emit("engine.quit", ("code", ok ? 0 : 1));
        };
        // the host's world for this player (a resync, docs/remake/multiplayer.md §5), or the save the host loads into the running match
        // (§9): the match again from it, the session carried on
        void Again(ActiveNetworkMatch net, ResyncLoad load, bool loadsIntoMatch)
        {
            var folder = Path.Combine(Sadk.Engine.UserData.Root, "resync");
            Directory.CreateDirectory(folder);
            var file = Path.Combine(folder, "resync" + SaveGame.ExtendedFileExtension);
            SaveGame.WriteFile(file, load.Save);
            GD.Print(loadsIntoMatch
                ? $"core.game.match: the host loads the save into the match at net tick {load.At.NetTick}: the match again from it"
                : $"core.game.match: the host's world arrived (round {load.Round}, tick {load.At.Tick}): the match again from it");
            networkMatch.Stage(net.Carry(load, loadsIntoMatch, made.KeptMessages));
            Intents.Emit(Hud.LoadSavePanel.LoadIntent(file, p.Back));
        }
        made.ResyncRequested += (net, load) => Again(net, load, false);
        made.MatchLoadRequested += (net, load) => Again(net, load, true);
        made.Refused += reason =>
        {
            if (p.Quit) { Intents.Emit("engine.quit", ("code", 1)); return; }
            Intents.Emit(Intent.Parse(p.Back ?? "core.mainmenu.main"));
            Intents.Emit(EngineIds.Message, ("title", "!engine.map.title"), ("text", Sadk.Engine.Text.Locale.Format("!engine.map.refused", reason)));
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

    public override void Exit()
    {
        view?.Close();
        // the script's assembly is checked when the view is freed and the next mode stands, as the mods' is after an unload
        if (view is { HadMapCode: true } && Engine.GetMainLoop() is SceneTree tree)
            tree.CreateTimer(1.0, processAlways: true, processInPhysics: false, ignoreTimeScale: true).Timeout += CheckMapCode;
        view = null;
    }

    static void CheckMapCode()
    {
        if (MapScriptCode.StillLoaded() is { Count: > 0 } left)
            GD.PrintErr($"map scripts still loaded after their match (restart to remove them): {string.Join(", ", left)}");
    }
}

public sealed record MatchParams(string? Map = null, string? Slots = null, int Resources = 2, bool Reveal = false, int Win = 0,
    string? Back = null, float? X = null, float? Z = null, float? Yaw = null, float? Pitch = null, float? Distance = null,
    int Ticks = 0, bool Quit = false, string? Log = null, bool Stats = false, bool Missed = false, string? Hide = null, int Settlers = 0, string? Place = null, string? Replay = null,
    bool Hud = true, bool Debug = false, bool Loading = false, string? Load = null, string? God = null, string? Victory = null,
    bool Thread = true, bool Guard = false, int Seed = 0, int Watch = -1, bool Passes = false);

/// <summary>
/// The match's node: the renderer, the match camera (the original's or the engine's orbit camera), the game screen's frame
/// (<see cref="MatchHud"/> with the minimap and the message list), a back button, the match's session whose tick driver runs
/// the world and, with <c>debug</c>, the build's report and the debug panel that shows the session (hidden otherwise). Each
/// published tick record goes to the map objects in order.
/// <para>
/// The view builds the match's context (<see cref="Load"/>): its own nodes (the renderer, the HUD's layer and root, the debug
/// box, the back button), the world and its host, the players, the questions, the shown map, the match's scope of registries
/// and the <see cref="MatchContext"/> with the context's own record consumers (the messages, the quests, the map script's
/// requests; the players' rows and the answers after a frame). Then it installs every registered match part
/// (<see cref="MatchParts"/>; the base game's are <see cref="BaseMatchParts"/>) in order, each with the context, and
/// <see cref="Close"/> undoes them, and the context, in the reverse order. A record goes to its consumers through the match's
/// events (<see cref="MatchEvents"/>, <see cref="BaseRecordConsumers"/>), in their order.
/// </para>
/// </summary>
public sealed partial class MatchView : Node3D, Sadk.Presentation.Ui.IPreparingView, IMatchCamera
{
    MapRenderer renderer = null!;

    /// <summary>
    /// Whether the renderer still makes the first picture of the match's world in the background
    /// (<see cref="WorldRenderer.Preparing"/>); false before the view is in the tree.
    /// </summary>
    public bool Preparing => renderer is not null && renderer.Preparing;
    // the match camera: the original's or the free orbit camera (CoreGameSettings.CameraStyle; a pose of the run's asks for the
    // free one)
    OrbitCamera? orbit;
    Camera.MatchCamera? original;
    bool posed;
    MapPos startCell = MapPos.None;
    string? loadPath;
    // the slot the match is shown as, once per match (MatchSeat.Of)
    MatchSeat seat;
    readonly Label report = new() { AutowrapMode = TextServer.AutowrapMode.WordSmart, CustomMinimumSize = new Vector2(520, 0) };
    readonly CurrentMatch match = null!;
    readonly MatchHandlers handlers = null!;
    // what the load installed, undone by Close in the reverse order
    readonly MatchInstalls installs = new();
    WorldFeeds feeds = null!;
    readonly List<string> summary = new();
    MapViewStats? stats;
    IMatchHost? host;
    // the match's context, once built
    MatchContext? context;

    /// <summary>
    /// The launch option <c>--stats</c> (after Godot's <c>--</c>): every match runs as with <c>stats=true</c>, a free game started
    /// from the menu too, so its slow frames, slow interface frames and picture renders are logged.
    /// </summary>
    public static bool StatsFromLaunch => OS.GetCmdlineUserArgs().Contains("--stats");
    MapData? map;
    double sinceReport;
    // the local player's messages and the quest slots the quest log lists (hud-panels.md §3.5, §3.7)
    readonly Messages.MessageStore messages = new();

    /// <summary>
    /// The part of a loaded save's box when mods of its match set are not loaded now (<see cref="World.MissingMods"/>), with
    /// their names.
    /// </summary>
    public const string MissingModsKey = "!core.game.load.modsmissing";

    /// <summary>
    /// The parts of a save's box that goes on with something else than it was made with: mods whose saved state nothing reads
    /// (<see cref="World.DroppedMods"/>), mods that are new to it (<see cref="World.AddedMods"/>), mods in another version or with other
    /// files (<see cref="MatchIdentity.ChangedMods"/>), and a map package that was changed or is gone
    /// (<see cref="LoadedMap.SinceSave"/>), each with the names.
    /// </summary>
    public const string DroppedModsKey = "!core.game.load.modsdropped", AddedModsKey = "!core.game.load.modsadded";

    /// <inheritdoc cref="DroppedModsKey"/>
    public const string ChangedModsKey = "!core.game.load.modschanged", ChangedMapKey = "!core.game.load.mapchanged", MissingMapKey = "!core.game.load.mapmissing";

    /// <summary>
    /// The message of a match whose map has content of mods that are not loaded, since their code was declined
    /// (<see cref="MapContent.LeftOut(World)"/>): what is missing on it.
    /// </summary>
    public const string LeftOutKey = "!core.game.load.leftout";

    // what a loaded save or a map has to say, until it is said (PostLoadNotes): a save's as one box, the map's in the message
    // list; the text key and the names in it
    readonly List<(string Key, string Names)> loadNotes = new();
    string loadText = "";

    void PostLoadNotes()
    {
        foreach (var (key, names) in loadNotes)
            messages.Post(new MessagePosted(seat.Slot, key, Autosave.MessageType, MapPos.None) { TextFormat = "{0} {1}", Args = new[] { names } });
        loadNotes.Clear();
        if (loadText.Length == 0) return;
        intents?.Emit(EngineIds.Message, ("title", "!core.game.load.title"), ("text", loadText));
        loadText = "";
    }

    // what is another than the save was made with, what is lost first: the mods' state nothing reads, the mods that are off, the
    // map's package, the mods that are new or others
    void NoteLoad(LoadedMap loaded, ModSettings mods, IReadOnlyList<string> dropped, IReadOnlyList<string> missing, IReadOnlyList<string> added,
        IReadOnlyList<string> changed)
    {
        var parts = new List<string>();
        void Add(string key, IEnumerable<string> names)
        {
            var list = string.Join(", ", names);
            if (list.Length > 0) parts.Add(Sadk.Engine.Text.Locale.Format(key, list));
        }
        var map = new[] { System.IO.Path.GetFileNameWithoutExtension(loaded.Ref.Path) };
        Add(DroppedModsKey, dropped.Select(mods.TitleOf));
        Add(MissingModsKey, missing.Select(mods.TitleOf));
        if (loaded.SinceSave == SavedMapState.Missing) Add(MissingMapKey, map);
        if (loaded.SinceSave == SavedMapState.Changed) Add(ChangedMapKey, map);
        Add(AddedModsKey, added.Select(mods.TitleOf));
        // "id version" or "id version → version": the title in the id's place
        Add(ChangedModsKey, changed.Select(c => c.Split(' ', 2) is [var id, var version] ? $"{mods.TitleOf(id)} {version}" : c));
        loadText = string.Join("\n\n", parts);
    }
    readonly Hud.QuestBook quests = new();
    // the map script's requests the presentation shows (texts in the message list, cinematics skipped)
    ScriptUiPresenter? scriptUi;
    Sadk.Engine.Text.TextService? mapTexts;
    CanvasLayer? hudLayer;
    PanelContainer? debugBox;
    Button? back;
    bool showDebug;
    float tickSeconds = 0.1f;
    // the world's build on its worker thread (Load), whether the load took its world, and whether the match was closed
    Task? worldBuild;
    bool worldTaken, closed;

    /// <summary>
    /// For Godot, which makes a node type's objects itself in some cases.
    /// </summary>
    public MatchView() { }

    /// <summary>
    /// Makes the match's view; nothing is built yet: <see cref="Loading"/> builds it, run to its end before the view enters
    /// the tree.
    /// </summary>
    public MatchView(RenderContext rc, ModContext ctx, CurrentMatch match, MatchHandlers handlers, IntentEmitter intents, string? mapPath, MatchParams p, ActiveNetworkMatch? activeNet = null)
    {
        Name = "MatchView";
        this.match = match;
        this.handlers = handlers;
        this.intents = intents;
        Loading = new MatchLoad(Load(rc, ctx, intents, mapPath, p, activeNet), OS.IsStdOutVerbose() ? line => GD.Print(line) : null);
    }

    /// <summary>
    /// The match's load (<see cref="Load"/>): run to its end at once, or a frame at a time under the loading panel
    /// (<see cref="FreeGame.MatchLoadingView"/>).
    /// </summary>
    public MatchLoad Loading { get; } = null!;

    /// <summary>
    /// How many building visuals the load prepares between two frames of the loading panel (the remake's choice).
    /// </summary>
    const int PreparedPerFrame = 8;

    /// <summary>
    /// The match's build in the original's loading stages (<see cref="LoadStages"/>, <c>nMenu::Game::OnEnter</c> S 005eed00):
    /// every report comes before the work of its stage, as the original's <c>EmitTick</c> S 00683b50 comes before the work;
    /// the world is built on a worker thread (<see cref="LoadStep.Await"/>). A failure the player can meet (a map or save
    /// that does not read) ends the build early with the report's text; any other exception reaches the load's runner.
    /// </summary>
    IEnumerable<LoadStep> Load(RenderContext rc, ModContext ctx, IntentEmitter intents, string? mapPath, MatchParams p, ActiveNetworkMatch? activeNet)
    {
        if (activeNet is not null) installs.Add(activeNet, "network");
        network = activeNet;
        yield return LoadStages.Scene;
        renderer = new MapRenderer(rc, rc.Settings);
        AddChild(renderer);
        // the renderer's map goes last of all (the feeds' and the HUD's undos still read it)
        installs.Add(() =>
        {
            renderer.Clear();
            map?.Dispose();
            map = null;
        }, "renderer");
        feeds = new WorldFeeds(PlayerPalette(rc));
        loadPath = p.Load is { Length: > 0 } saveFile ? saveFile : null;
        var ui = BuildScreen(intents, p);
        if (mapPath is null && p.Load is not { Length: > 0 }) { report.Text = "!core.game.match.nomap"; yield break; }
        report.AutoTranslateMode = AutoTranslateModeEnum.Disabled;      // the report is data, not text keys

        var catalog = ctx.Simulation ?? throw new InvalidOperationException("the mod set has no simulation code");
        yield return LoadStages.MapRenderer;
        if (PrepareWorld(rc, ctx, catalog, mapPath, p, activeNet?.Session) is not { } create) yield break;
        // the config and the building configs: the layers read their tables when they are shown (LoadStages)
        yield return LoadStages.Config;
        // CCharacterMgr::LoadCharacterDefs S 00694c00: the settlers', animals' and ships' definitions, the shared library the
        // character layer takes
        yield return LoadStages.Characters;
        CharacterLibrary.Of(rc);
        yield return LoadStages.BuildingConfigs;
        // BuildWorld S 00784d40 under "Loading rest": the map script and the world, built on a worker thread while the panel
        // is drawn (Close waits for it when the match is left meanwhile); it takes one of the threads the presentation's loops
        // share, so the loading work leaves two cores to the frame and the music's mixer (ParallelWork, issue #3)
        yield return LoadStages.Rest;
        var building = Sadk.Presentation.Rendering.ParallelWork.Run(create);
        worldBuild = building;
        yield return LoadStep.Await(building);
        worldTaken = true;
        if (TakeWorld(building, mapPath) is not { } built) yield break;
        var (world, loaded) = built;
        // the view owns the built world until its host does: a load that ends before the host is made drops it here (World.Drop),
        // and the host's own drop (SimHost.Dispose) makes this one do nothing
        installs.Add(world.Drop, "world");
        // what the presentation reads of the world from here on: its read-only views (sim-boundary.md §6.1) and its setup
#pragma warning disable CA1859 // the boundary is the type: the presentation reads the views, never the concrete world (ClientBoundaryTests)
        IWorldView shown = world;
#pragma warning restore CA1859
        var setup = runningSetup = world.Setup;
        seat = MatchSeat.Of(setup, p.Watch);
        int local = seat.Slot;
        ICommandTransport transport;
        IChatTransport? netChat = null;
        if (activeNet is not null)
        {
            netSession = activeNet.Session;
            activeNet.Session.StateHashes = world.ComputeStateHashes;
            activeNet.Session.CheckParts = world.CheckParts;
            transport = activeNet.Session;
            var chat = new NetChat(activeNet.Session);
            installs.Add(chat, "chat");
            netChat = chat;
        }
        else
        {
            transport = new OfflineTransport(catalog.Commands);
            if (p.Replay is { Length: > 0 } replay)
                try { transport = new ReplayTransport(CommandLog.Read(replay, catalog.Commands)); }
                catch (Exception e) when (e is IOException or InvalidDataException or UnauthorizedAccessException)
                {
                    summary.Add($"replay {replay}: {e.Message}");
                }
        }
        // the mods' transports wrap the one chosen (docs/remake/multiplayer.md §2 "Links")
        transport = CommandTransports.Apply(transport, setup, local);
        var options = SimHostOptions.For(ctx, local) with { Watching = !seat.Plays };
        // guard=true: the fences, and the main thread reads nothing of the live world while the match runs (sim-boundary.md §10)
        if (p.Guard) options = options with { Fences = true };
        // a resync's view goes on from the host's tick (docs/remake/multiplayer.md §5)
        // the host's own load into the running match goes on from the held net tick at the save's tick (§9)
        var running = activeNet?.Resync is { } resume
            ? SimHost.Resume(world, transport, options, activeNet.LoadsIntoMatch ? resume.At with { Tick = world.Tick } : resume.At)
            : new SimHost(world, transport, options);
        // the host owns the world from here on: the close disposes it after the thread stopped and the parts are gone, which drops
        // the world (OnWorldDropped), on the main thread, before the map's script goes
        installs.Add(running, "host");
        // a network match's autosave after the same ticks on every game: the host's interval in game seconds as ticks (§9)
        if (activeNet is not null && activeNet.Session.AutosaveSeconds is > 0 and var autosave)
            running.SaveEvery = Math.Max(1, (int)Math.Round(autosave / options.TickInterval));
        host = running;
        driver = running;
        // the presentation's grids from the read model (sim-boundary.md §4.4): a copy of the built world's grids that the records'
        // patches keep current, which the shown world's map reads from now on
        running.MirrorGrids();
        // the players and the map's info as the main thread reads them from here on (sim-boundary.md §4.4): read now, at the
        // set-up, and the players kept by a standing question once the simulation runs on its own thread
        players = new PlayerRoster(world);
        installs.Add(players, "players");
        var mapInfo = MapFacts.Of(world, PlayerTable.SlotCount);
        questions = new Questions(() => host, () => running.Shown);
        scriptUi = new ScriptUiPresenter(m => messages.Post(m), c => running.Submit(c).Queued, local);
        // the local player's list of the view before a resync or a load into the match, its letters included (the host's world
        // brings only the host's list; a load's own list for the host replaces this one once its first record comes)
        if (activeNet?.Messages is { } kept)
        {
            messages.Restore(kept, letters: true);
            // the loaded world announces a list for every active player (MessagesLoaded): this machine's record of its own player is
            // not in the host's world, so it keeps the carried one; the host's own load into the match keeps the save's
            keepsMessages = !(activeNet.LoadsIntoMatch && activeNet.Session.IsHost);
        }
        // a save made while a map's cinematic played keeps its pause (the sacrifices' record tail): nothing plays it after the load, so
        // the match ends it at once, as a skipped one; offline and on a network host, not on a resynced player (the host's ends it).
        // Forced: the host has run no tick yet, and a command the player gives while the match hangs is dropped
        if (world.LoadedFromSave && (activeNet?.Resync is null || activeNet.LoadsIntoMatch) && (activeNet is null || activeNet.Session.IsHost)
            && world.View<ISacrificesView>() is { Paused: true })
        {
            var ended = running.Submit(new global::Core.Game.MapScript.CinematicFinished(), force: true);
            GD.Print($"core.game.match: the save was made while a cinematic played: ended as a skipped one ({(ended.Queued ? "queued" : ended.Reason)})");
        }
        tickSeconds = (float)running.Clock.TickInterval;
        // the game screen opens with the world (its end, undone late, comes after the parts installed below are gone)
        match.Begin(running, mapInfo);
        installs.Add(() => match.End(running), "begin");
        installs.Add(match.MessageArchive.Bind(new Messages.LocalMessageArchive(messages, local)), "messageArchive");
        installs.Add(match.View.Bind(this), "viewBinding");
        Summarise(loaded, world);
        // the players' colours for flags and borders, known before their events reach the renderer
        var colours = new PlayerColours(global::Core.Game.Rendering.PlayerPalette.Of(rc));
        foreach (var pl in players.Active) colours.Set(pl.Index, pl.ColorIndex);
        feeds.Objects.Colours = colours;

        TakeGrids(loaded.Map, world.Map!, local);
        if (ReadMapData(rc, loaded, mapPath, colours) is not { } shownMap) yield break;
        map = shownMap;
        shownMap.ViewingPlayer = local;
        // what a street's number is in the match's mod set: its look is its kind's (StreetLookTable)
        shownMap.StreetKinds = Selection.StreetBuildMode.KindsOf(host);
        // TerrainMesh::UpdateVertexPositions S 006bec70 ("Building Elevation Map"): the layers are shown one by one, the stage's
        // weight shared among them; the terrain's first picture is built when the view enters the tree
        float layerWeight = LoadStages.Elevation / Math.Max(1, renderer.Layers.Count);
        foreach (var _ in renderer.ShowStepwise(shownMap))
            yield return new LoadStep(LoadStages.ElevationKey, layerWeight);
        // every building type the match's tribes can build, in memory before the first tick (Scene_LoadBuildingsXml S 006821b0
        // has every type loaded under "Loading building configs"), a frame drawn after every few
        if (renderer.Layer<Buildings.BuildingLayer>() is { } buildingLayer)
        {
            var tribes = players.Active.Select(r => r.Tribe).OfType<RegistryEntry>().Distinct().ToList();
            int prepared = 0;
            foreach (var _ in buildingLayer.Prepare(tribes))
                if (++prepared % PreparedPerFrame == 0) yield return new LoadStep(LoadStages.BuildingConfigs.Key, 0f);
            // and every settler, ship and animal type they can show, so none is read and baked when it first appears
            if (renderer.Layer<Characters.CharacterLayer>() is { } characterLayer)
                foreach (var _ in characterLayer.Prepare(tribes, world.Registry))
                    if (++prepared % PreparedPerFrame == 0) yield return new LoadStep(LoadStages.Characters.Key, 0f);
            // and every good's and tool's visual, so none is built when it first shows
            if (renderer.Layer<Goods.ItemLayer>() is { } itemLayer)
                foreach (var _ in itemLayer.Prepare())
                    if (++prepared % PreparedPerFrame == 0) yield return new LoadStep(LoadStages.Characters.Key, 0f);
        }
        // the quest log's slots as the world has them now (the victory code's slot 0 is filled before the first record); later
        // changes come with the records (QuestChanged)
        if (world.View<IMapScriptView>() is { } questScript)
            foreach (var quest in questScript.Quests) quests.Note(quest, world.Tick);
        // a loaded save made with other mods: a box says what is lost and what differs once the match runs (the match runs on)
        if (p.Load is { Length: > 0 }) NoteLoad(loaded, ctx.Settings, world.DroppedMods, world.MissingMods, world.AddedMods, world.ChangedMods);
        else if (loaded.Content.LeftOut(world) is { Count: > 0 } left) loadNotes.Add((LeftOutKey, string.Join(", ", left.Select(r => r.Text))));
        startCell = mapInfo.StartOf(local) ?? MapPos.None;
        // the match's scope of registries: what is registered from here on goes with the match (mods.md §14.5)
        var scope = Sadk.Presentation.PresentationCatalog.OpenScope(Sadk.Presentation.PresentationCatalog.Match);
        installs.Add(scope, "scope");
        // what the parts installed from here on share
        var c = context = new MatchContext
        {
            Registries = scope.Registries,
            Render = rc, Intents = intents, Params = p, View = this, Match = match, Handlers = handlers, Host = running, Driver = running, World = running.Shown,
            Setup = setup, Seat = seat, Registry = world.Registry, Renderer = renderer, Map = shownMap, Ui = ui,
            PanelUi = new UiBuilder(rc.Document(UiLayout.TemplatesFile), rc.Texture) { Intents = intents },
            Icons = Panels.IconConfig.Read(rc.Document(UiLayout.IconConfigFile)),
            Colours = colours, Messages = messages, TickSeconds = tickSeconds, Chat = netChat,
            Players = players, MapInfo = mapInfo, Questions = questions,
            Loaded = loaded, Quests = quests, ScriptUi = scriptUi, Feeds = feeds, Network = netSession,
        };
        // the save handler asks the match's services for its driver (IMatchDriver) while the match runs
        installs.Add(match.Services.Bind(c.Services), "services");
        // the layouts' in-game avatars (controltype="avatar": the statistics' and the diplomacy's player rows)
        Avatars.AvatarView.Register(c.Registries.For("core.game"), rc);
        // the context's own consumers of the records and frames (BaseRecordConsumers): the messages, the quests, the map script's
        // requests; after a frame's ticks, before every other consumer, the players' rows and the answers
        c.Events.OnRecord(BaseRecordConsumers.Messages, TakeMessages, "core.game", BaseRecordConsumers.Order.Messages);
        c.Events.OnRecord(BaseRecordConsumers.Quests, TakeQuests, "core.game", BaseRecordConsumers.Order.Quests);
        c.Events.OnRecord(BaseRecordConsumers.ScriptUi, r => scriptUi.Apply(r.Events.Span, r.Tick), "core.game", BaseRecordConsumers.Order.ScriptUi);
        c.Events.OnFrame(BaseRecordConsumers.Answers, TakeAnswers, "core.game", BaseRecordConsumers.FrameOrder.Answers);
        // NLogic::System::PostLoad S 005273d0 ("Finalizing world"): ten steps of a tenth, the first before the parts, the last
        // at the end, the eight between them shared among the parts
        yield return LoadStages.Finalizing;
        var parts = c.Registries.Get(MatchParts.Registry).Entries;
        float share = LoadStages.Finalizing.Weight * 8 / Math.Max(1, parts.Count);
        bool servicesApplied = false;
        foreach (var part in parts)
        {
            yield return new LoadStep(LoadStages.Finalizing.Key, share);
            // the mods' match services over the base game's, once the base game's range of parts is installed
            if (!servicesApplied && part.Order >= MatchParts.DefaultOrder)
            {
                MatchServices.ApplyAll(c);
                servicesApplied = true;
            }
            if (MatchParts.Install(part, c) is { } undo) installs.Add(undo, part.Name);
        }
        if (!servicesApplied) MatchServices.ApplyAll(c);
        // the session's ends: an unattended run's, a simulation that throws (it names the mods whose patches may have caused it,
        // in the log and on the screen: P10); the match's rows in the performance display (F3)
        bool withStats = p.Stats || StatsFromLaunch;
        if (c.Services.Get<MatchSession>() is { } session)
        {
            session.Finished += ok => Finished?.Invoke(ok);
            session.Driver.Patchers = ctx.PatchersOf;
            simDriver = session.Driver;
            session.Driver.Failed += e => ShowFailure(session.Host.Clock.Tick, e, session.Driver.FailureBlame);
            c.Registries.Register(Sadk.Presentation.Diagnostics.PerformanceHud.Sources, "core.game.match",
                new MatchPerformance(session.Driver, c.Services.Get<IMatchDriver>() ?? session.Service, renderer), "core.game");
            if (withStats) { stats = new MapViewStats(renderer, session.Driver, p.Missed) { Passes = p.Passes }; session.Driver.Profile = true; }
        }
        BuildMode.UiFrameProfile.Enabled = withStats;
        // hide: the named render layers left out of the views, for measuring what a kind of content costs (renderer.md §20)
        if (p.Hide is { } hide)
        {
            // "mapobjects": the map objects alone (their records leave their batches, ObjectLayer.Hide), not the rest of the
            // objects' render layer (the ground decals, borders, goods and flags)
            var names = hide.Split(',', StringSplitOptions.RemoveEmptyEntries | StringSplitOptions.TrimEntries);
            if (names.Contains("mapobjects", StringComparer.OrdinalIgnoreCase) && renderer.Layer<Objects.ObjectLayer>() is { } mapObjects)
                installs.Add(mapObjects.Hide(_ => true).Dispose, "hide");
            hide = string.Join(',', names.Where(n => !n.Equals("mapobjects", StringComparison.OrdinalIgnoreCase)));
            uint hidden = Sadk.Presentation.Rendering.RenderLayers.Parse(hide);
            // the minimap's layer too: the terrain, the water and some objects carry it beside their own, and the main
            // view needs nothing that only it would show
            renderer.Camera.CullMask &= ~(hidden | Sadk.Presentation.Rendering.RenderLayers.Overview);
            renderer.Environment.Mirror.Hidden = hidden;
            renderer.Environment.Mirror.Apply(renderer.Settings);
        }
        ShowReport();
        GD.Print(string.Join("\n", summary));
        // a resync's world stands and is shown: the session goes on from the host's tick; the host's own load hands the loaded world to
        // the players as a resync's world (§9), saved here before the simulation's thread runs
        if (activeNet?.Resync is { } resynced)
        {
            if (activeNet.LoadsIntoMatch) activeNet.Session.ProvideMatchLoad(resynced.At, world.Tick, running.Save());
            else activeNet.Session.ResyncDone(resynced.Round);
        }
        // the match is set up: from here on the ticks run on the simulation thread and the main thread reads nothing of the
        // live world (sim-boundary.md §4.4). The thread is the first thing a close ends, so the parts are taken down, as they
        // were set up, with the world on the main thread.
        if (p.Thread)
        {
            // the simulation's thread pumps the session from here on: its events stay the main thread's
            if (activeNet is not null) activeNet.Session.EventThread = System.Environment.CurrentManagedThreadId;
            running.StartThread();
            installs.Add(running.StopThread, "thread");
        }
        // the last of the ten reports stands before the view enters the tree: the renderer's first picture (the terrain's blocks
        // at their levels, TerrainMesh::UpdateVertexPositions S 006bec70 in the remake) is built then
        yield return LoadStages.Finalizing;
    }

    /// <summary>
    /// The view's own screen: the HUD's layer (hidden by <c>hud=false</c> for unattended pictures of the world) with its root,
    /// the debug box with the outcome and the build's report (shown by <c>debug=true</c>) and the way back
    /// (<see cref="BackButton"/>). The HUD's root.
    /// </summary>
    Control BuildScreen(IntentEmitter intents, MatchParams p)
    {
        var hudLayer = this.hudLayer = new CanvasLayer { Name = "Hud", ProcessMode = ProcessModeEnum.Always };
        AddChild(hudLayer);
        // hud=false: the HUD toggle's hiding from the start (F10 shows it)
        if (!p.Hud) ToggleHud();
        var ui = UiTheme.Root("Ui");
        hudLayer.AddChild(ui);
        var panel = debugBox = new PanelContainer { Position = new Vector2(8, 8), ThemeTypeVariation = ThemeVariations.Hud };
        ui.AddChild(panel);
        var box = new VBoxContainer();
        panel.AddChild(box);
        showDebug = p.Debug;
        // the way back: at the place of the original's game menu cbMenu (top right, 124 × 32, offset −428 0; its "Main Menu"
        // entry, ingame-ui.md §3.8.8), which the remake does not build yet
        var back = this.back = new Button { Name = "Back", Text = "!core.game.match.back" };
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
        return ui;
    }

    /// <summary>
    /// The way back out of the match at the place of the original's game menu <c>cbMenu</c>, which hides it once the HUD has
    /// that menu (<see cref="BaseMatchParts.Hud"/>); null before the view's screen is built.
    /// </summary>
    public Button? BackButton => back;

    /// <summary>
    /// The debug box's line of the match's end (<see cref="MatchOutcome"/>): the text key shown.
    /// </summary>
    public void ShowOutcome(string key)
    {
        outcome.Text = key;
        outcome.Visible = true;
    }

    // the debug box's line of the match's end
    readonly Label outcome = new() { Visible = false };

    /// <summary>
    /// The renderer reads the grids as the world holds them after its build (the start buildings levelled the ground), and the
    /// fog of war the local player's exploration (renderer.md §4.5).
    /// </summary>
    static void TakeGrids(Sadk.Formats.Map.S2mMap shown, IMapView world, int local)
    {
        shown.Heights = world.Heights.ToArray();
        shown.Patterns = world.Patterns.ToArray();
        shown.GridStates = world.GridStates.ToArray();
        shown.Territory = world.Territory.ToArray();
        var explored = new byte[world.Width * world.Height];
        for (int y = 0; y < world.Height; y++)
            for (int x = 0; x < world.Width; x++)
                explored[y * world.Width + x] = world.IsExplored(new MapPos(x, y), local) ? (byte)1 : (byte)0;
        shown.Exploration[local] = explored;
    }

    /// <summary>
    /// The camera of the run (<see cref="CoreGameSettings.Camera"/>, the free one for a posed run) at the run's point and pose
    /// (the part <see cref="BaseMatchParts.Camera"/>).
    /// </summary>
    public void StartCamera(MatchParams p)
    {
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
    }

    /// <summary>
    /// A new offline match's own seed (<see cref="MatchSetup.MatchSeed"/>: what differs from one match to the next outside the
    /// simulation, the random weather): drawn anew, never 0; a replay's is the one its log's setup keeps (0 when the log has none
    /// or does not read), so it shows the weather of the match it recorded.
    /// </summary>
    static uint MatchSeedFor(MatchParams p)
    {
        if (p.Replay is { Length: > 0 } replay)
            try { return CommandLog.ReadHeader(File.ReadAllBytes(replay)).Setup.MatchSeed; }
            catch (Exception e) when (e is IOException or InvalidDataException or UnauthorizedAccessException) { return 0; }
        uint seed;
        do seed = BitConverter.ToUInt32(System.Security.Cryptography.RandomNumberGenerator.GetBytes(4));
        while (seed == 0);
        return seed;
    }

    /// <summary>
    /// The map or save read and the world's build prepared (a map: its package, setup, texts and script read here; a save
    /// (<c>load=</c>, <see cref="ReadSave"/>): the file, and the texts and script of the package it was started from,
    /// <see cref="MatchMaps.ForSave"/>; the world made in the build); null when the map does not read (reported).
    /// </summary>
    Func<(World World, LoadedMap Map)>? PrepareWorld(RenderContext rc, ModContext ctx, SimulationCatalog catalog, string? mapPath,
        MatchParams p, NetSession? netSession = null)
    {
        var registry = rc.Registry;
        try
        {
            // a save: its own world part under the package it was started from, whose texts and map script it runs with
            // (GameFile_LoadMap S 005aa7b0: a save finds the script of the map it was started from)
            var save = p.Load is { Length: > 0 } file ? ReadSave(registry, file) : null;
            // a match started from a save in the room (docs/remake/multiplayer.md §9): the host's save as it came, this player's seats
            // in it and its own copy of the save's map
            bool roomSave = false;
            if (save is null && netSession?.StartSave is { } started)
            {
                save = SaveGame.Parse(started, registry);
                netSession.SeatSave(save, mapPath is { Length: > 0 } local ? new MapRef(local, save.SavedSetup.Map?.ContentHash ?? "") : null);
                roomSave = true;
            }
            // a network match's save loaded offline: the other humans are computer players (§9)
            if (save is not null && netSession is null && save.TakeOffline(NetSession.FormerHumanLevel))
                GD.Print("core.game.match: a network match's save loaded offline: the other humans are computer players");
            var loaded = save is not null ? MatchMaps.ForSave(rc.Vfs, save) : MatchMaps.Load(rc.Vfs, registry, mapPath!);
            // the host's world in a network match (a resync): this player's seats, as its world as built had them
            if (save is not null && netSession is not null && !roomSave)
            {
                var own = netSession.Description.Setup is not null ? netSession.LocalSetup
                    : netSession.BuildRoomSetup(loaded.Ref);
                save.Seats = own.Slots.Select(s => s.Kind).ToArray();
            }
            mapContent = loaded.Content;
            MatchSetup? setup = null;
            IReadOnlyList<(string Name, string Value)>? matchSettings = null;
            // a new match's setup (a save brings its own, SaveGame.LoadSetup)
            if (save is null && netSession is not null)
            {
                setup = netSession.Description.Setup is not null
                    ? netSession.LocalSetup
                    : netSession.BuildRoomSetup(loaded.Ref);
                matchSettings = netSession.MatchSettings;
            }
            else if (save is null)
            {
                setup = MatchSetups.ForMap(loaded, registry, p.Slots) with { StartResources = p.Resources, RevealMap = p.Reveal, WinCondition = p.Win, GameSeed = unchecked((uint)p.Seed), Victory = p.Victory is { Length: > 0 } v ? v : null };
                setup = setup with { GodPlayers = MatchSetups.GodPlayers(p.God, setup.Slots), MatchSeed = MatchSeedFor(p) };
            }
            // the map's own texts (its quests, briefings and cinematic pages; txt.isValid of the script sees them too)
            if (ctx.Text is { } texts && rc.Vfs.Find(loaded.Ref.Path) is { } packageEntry)
            {
                using var package = MapPackage.Open(rc.Vfs, packageEntry);
                texts.EnterMap(package.Files);
                mapTexts = texts;
            }
            // the script's log, each distinct line once (an error in onLogicTick repeats every tick)
            var printed = new HashSet<string>(StringComparer.Ordinal);
            // a C# script runs when the player let the map's code in (docs/remake/map-editor.md §6.3); in a network match it runs for
            // everyone or the match does not start
            bool runCode = ctx.EnteredMap is { ScriptAllowed: true } entered && string.Equals(entered.Map, loaded.Ref.Path, StringComparison.OrdinalIgnoreCase);
            if (netSession is not null && loaded.CodeFiles.Count > 0 && !runCode)
                throw new InvalidDataException(Sadk.Engine.Text.Locale.Fetch("!core.game.mapscript.notallowed"));
            installs.Add(EndMapScript, "mapScript");
            return () =>
            {
                // compiled and loaded here, on the world's worker thread: a script that does not compile is a map that does not read
                var script = mapScript = ctx.MatchScripts is { } support
                    ? loaded.ScriptSource(rc.Vfs, support, line => { if (printed.Add(line)) GD.Print(line); }, runCode)
                    : null;
                return (save is not null ? World.Load(catalog, registry, save, script)
                    : new World(catalog, setup!, new WorldInputs(registry, loaded.Map, script) { MatchSettings = matchSettings }), loaded);
            };
        }
        catch (Exception e) when (IsReadFailure(e))
        {
            Fail(mapPath, e);
            return null;
        }
    }

    // the map's script as the world got it: its C# assembly goes with the match
    MapScriptSource? mapScript;

    /// <summary>
    /// The map's C# script was loaded for this match (<see cref="MapScriptCode"/>): its assembly must be gone once the view is.
    /// </summary>
    internal bool HadMapCode { get; private set; }

    void EndMapScript()
    {
        HadMapCode = mapScript?.Code is not null;
        mapScript?.Dispose();
        mapScript = null;
    }

    /// <summary>
    /// The built world, or null when it does not read (reported); any other failure of the build is thrown.
    /// </summary>
    (World World, LoadedMap Map)? TakeWorld(Task<(World World, LoadedMap Map)> build, string? mapPath)
    {
        try { return build.GetAwaiter().GetResult(); }
        catch (MissingTribeException e)
        {
            // back to where the match was started from, with the reason in a message of its own
            Fail(mapPath, e);
            Refused?.Invoke(e.Text(mapContent));
            return null;
        }
        catch (Exception e) when (IsReadFailure(e))
        {
            Fail(mapPath, e);
            return null;
        }
    }

    /// <summary>
    /// The shown map's assets for the world's map, or null when they do not read (reported).
    /// </summary>
    MapData? ReadMapData(RenderContext rc, LoadedMap loaded, string? mapPath, PlayerColours colours)
    {
        try { return MapData.Load(rc, loaded.Ref.Path, loaded.Map, feeds.Objects, colours); }
        catch (Exception e) when (e is IOException or InvalidDataException or KeyNotFoundException)
        {
            Fail(mapPath, e);
            return null;
        }
    }

    // a map or save that does not read: the player's data, not the program's fault
    static bool IsReadFailure(Exception e) =>
        e is IOException or InvalidDataException or FormatException or KeyNotFoundException or ArgumentException or SaveFormatException;

    void Fail(string? mapPath, Exception e)
    {
        report.Text = $"{loadPath ?? mapPath ?? ""}: {e.Message}";
        GD.PrintErr(report.Text);
        if (e is MapScriptException script) report.Text = $"{Sadk.Engine.Text.Locale.Format("!core.game.mapscript.errors", script.Map)}\n\n{script.Errors}";
        // on the screen as well: the player sees why nothing came (the report's box is the debug box otherwise)
        showDebug = true;
        report.Visible = true;
    }

    // what the map notes of its mods' content, from its reading on
    MapContent mapContent = MapContent.None;

    /// <summary>
    /// The match cannot start (<see cref="MissingTribeException"/>): the reason for the player.
    /// </summary>
    public event Action<string>? Refused;

    /// <summary>
    /// The host's world came for this player (a resync, docs/remake/multiplayer.md §5): the match is to be built again from it, the
    /// session carried on (<see cref="ActiveNetworkMatch.Carry"/>).
    /// </summary>
    public event Action<ActiveNetworkMatch, ResyncLoad>? ResyncRequested;

    /// <summary>
    /// The save the host loads into the running network match is due (docs/remake/multiplayer.md §9, <see cref="LoadIntoMatch"/>): every
    /// player is held and this host's driver stands at the boundary; the match is to be built again from the save, the session carried
    /// on (<see cref="ActiveNetworkMatch.Carry"/> with <c>loadsIntoMatch</c>). The <see cref="ResyncLoad.Round"/> is 0.
    /// </summary>
    public event Action<ActiveNetworkMatch, ResyncLoad>? MatchLoadRequested;

    /// <summary>
    /// Whether this machine hosts the network match the view drives: its match menu loads a save into the running match
    /// (<see cref="LoadIntoMatch"/>).
    /// </summary>
    public bool HostsNetworkMatch => network?.Session.IsHost == true;

    /// <summary>
    /// This machine came to host the network match, or stopped hosting it (a host change, docs/remake/multiplayer.md §5): the match
    /// menu's entries are asked again (<see cref="Hud.IGameMenuHud.Refresh"/>: <c>!Load</c> for the host). Told on the main thread, in the frame that sees it.
    /// </summary>
    public event Action<bool>? HostingChanged;

    // whether this machine hosted the network match at the last frame
    bool? hosting;

    /// <summary>
    /// The host loads the save file at <paramref name="path"/> into the running network match (<see cref="NetSession.LoadIntoMatch"/>,
    /// docs/remake/multiplayer.md §9): true when the session took it; the match then holds every player and the view is built again from
    /// the save (<see cref="MatchLoadRequested"/>). A save the session refuses (another map, other humans, a resync or a reconnect under
    /// way, not the host) is named to the player in a message.
    /// </summary>
    public bool LoadIntoMatch(string path)
    {
        if (netSession is not { IsHost: true } session) return false;
        byte[] save;
        try { save = SaveGame.ReadPlain(path); }
        catch (Exception e) when (e is IOException or InvalidDataException or UnauthorizedAccessException)
        {
            GD.PrintErr($"core.game.net.load: {path}: {e.Message}");
            return false;
        }
        if (runningSetup is not null && session.LoadIntoMatch(save, runningSetup))
        {
            GD.Print($"core.game.net.load: {Path.GetFileName(path)} loads into the match");
            return true;
        }
        GD.Print($"core.game.net.load: {Path.GetFileName(path)} refused");
        intents?.Emit(EngineIds.Message, ("title", "!core.game.net.load"), ("text", "!core.game.net.loadrefused"));
        return false;
    }

    // the intents the view emits (the host's refused load's message); none for Godot's own instance
    readonly IntentEmitter? intents;

    // the setup the running world was built on (a record the simulation never changes): what a save loaded into a network match
    // must fit
    MatchSetup? runningSetup;

    /// <summary>
    /// The local player's message list with its letters, for the next view of the match after a resync or a load into it
    /// (<see cref="Lobby.ActiveNetworkMatch.Messages"/>).
    /// </summary>
    internal IReadOnlyList<SavedMessage> KeptMessages => messages.Archive();

    // the view keeps the list it carried from the view before (a resync), not the loaded world's record of it
    bool keepsMessages;

    /// <summary>
    /// The network info dialog of a network match (<see cref="Hud.NetInfoDialog"/>, the part <see cref="BaseMatchParts.NetInfo"/>),
    /// null offline.
    /// </summary>
    public Hud.NetInfoDialog? NetInfo => context?.Services.Get<Hud.NetInfoDialog>();

    /// <summary>
    /// The key <c>x</c>: the network info dialog opened or closed (network roles only, <c>nMenu::Game::OnChar</c> S 005eb180).
    /// </summary>
    public void ToggleNetInfo() => NetInfo?.Toggle();

    // the network match this view drives, its simulation's driver
    ActiveNetworkMatch? network;
    SimHost? driver;
    bool resyncAsked, resyncSaveAsked, matchLoadAsked;
    // the tick driver's node (the pause of a minimised window is told to it every frame, from the setting)
    Sadk.Presentation.Simulation.SimDriver? simDriver;

    /// <summary>
    /// A network match's resync in the frame (docs/remake/multiplayer.md §5): the host asks for a save of its world when a
    /// resync wants it (the session holds the ticks at the wanted net tick; the simulation's thread captures the world there,
    /// between two ticks); a player whose host's world came has the match built again from it.
    /// </summary>
    void PumpResync()
    {
        if (netSession is null || driver is null) return;
        bool hosts = netSession.IsHost;
        if (hosting != hosts)
        {
            bool told = hosting is not null;
            hosting = hosts;
            if (told)
            {
                GD.Print($"core.game.match: this machine {(hosts ? "hosts the match now" : "no longer hosts the match")}");
                HostingChanged?.Invoke(hosts);
            }
        }
        if (netSession.ResyncSaveWanted is { } at && !resyncSaveAsked && driver.Net == at) RequestResyncSave(driver, netSession, at);
        if (netSession.ResyncWanted is { } load && !resyncAsked && network is not null && network.Resync?.Round != load.Round)
        {
            resyncAsked = true;
            ResyncRequested?.Invoke(network, load);
        }
        // the host's load into the match, once every player is held and this driver stands at the boundary
        if (netSession.MatchLoadWanted is { } wanted && !matchLoadAsked && network is not null && driver.Net == wanted.At)
        {
            matchLoadAsked = true;
            MatchLoadRequested?.Invoke(network, new ResyncLoad(0, wanted.Save, wanted.At));
        }
    }

    // the host's save for a resync, asked once; a method of its own: its lambda makes its closure where the method that holds it
    // begins, and PumpResync runs every frame
    void RequestResyncSave(SimHost driver, NetSession session, NetTickState at)
    {
        resyncSaveAsked = true;
        driver.RequestSave(null, null, ticket =>
        {
            resyncSaveAsked = false;
            if (ticket.Error is { } error) GD.PrintErr($"core.game.match: the resync's save failed: {error.Message}");
            else if (ticket.Net == at) session.ProvideResyncSave(at, ticket.Bytes!);
        });
    }

    /// <summary>
    /// After an unattended run (<c>ticks</c>): whether it went well.
    /// </summary>
    public event Action<bool>? Finished;

    /// <summary>
    /// A tick record's part of the local player's messages (the record consumer <see cref="BaseRecordConsumers.Messages"/>):
    /// their time falls per tick; a posted message of the local player, the list a loaded save brings for it (with the load's
    /// notes after it) and what is wrong with a map's C# script, in the record's order; a save without the local player's list
    /// gets the notes once the ticks run.
    /// </summary>
    void TakeMessages(TickRecord record)
    {
        if (record.Tick >= 0) messages.Tick(tickSeconds);
        foreach (var e in record.Events.Span)
        {
            if (e is MessagePosted m && m.Player == seat.Slot) messages.Post(m);
            if (e is MessagesLoaded ml && ml.Player == seat.Slot)
            {
                if (!keepsMessages) messages.Restore(ml.Messages);
                PostLoadNotes();
            }
            // what is wrong with a map's C# script, where its author and the player see it; the original discards a Lua script's errors
            if (e is ScriptReport wrong && host?.World.Setup.RunsMapScript == true)
                messages.Post(new MessagePosted(seat.Slot, "!core.game.mapscript.failed", ScriptUiPresenter.LetterMessageType, MapPos.None) { Args = [wrong.Message] });
        }
        if (record.Tick >= 0) PostLoadNotes();
    }

    /// <summary>
    /// A tick record's part of the quest slots (the record consumer <see cref="BaseRecordConsumers.Quests"/>): the tick the quest
    /// lines compare the quests' start with, and the changed quests.
    /// </summary>
    void TakeQuests(TickRecord record)
    {
        if (record.Tick >= 0) quests.Advance(record.Tick);
        foreach (var e in record.Events.Span)
            if (e is QuestChanged q) quests.Note(q, record.Tick);
    }

    PlayerRoster? players;
    Questions? questions;

    // after a frame's ticks, before every other consumer (BaseRecordConsumers.Answers): the players' rows of the frame shown now,
    // and the continuations of the one-shot questions answered since (sim-boundary.md §4.4)
    void TakeAnswers(FrameTicks frame)
    {
        if (host is null) return;
        players?.Take(host, host.World);
        questions?.Take();
    }

    /// <summary>
    /// The camera to a cell (a message row's left click, a good button: <c>FocusOnCell</c> S 00785fe0); nothing while another
    /// owner has the camera (<see cref="TakeCamera"/>).
    /// </summary>
    public void FocusCell(MapPos cell)
    {
        if (map is null || CameraOwner is not null || !map.Geometry.Map.InMap(cell.X, cell.Y)) return;
        if (original is not null) original.FocusOn(map.Geometry.CellCenter(cell));
        else orbit?.JumpTo(map.Geometry.CellCenter(cell));
    }

    /// <summary>
    /// The camera to a ground point in Godot's world (the run's <c>x</c>, <c>z</c>): the original's to the nearest vertex
    /// (<c>FocusOnVertex</c> S 00786060), the free one to the point.
    /// </summary>
    void FocusPoint(Vector3 at)
    {
        if (map is null || CameraOwner is not null) return;
        if (original is not null) original.FocusOnPoint(at, map.Geometry);
        else orbit?.JumpTo(at);
    }

    /// <summary>
    /// The camera to a vertex (the minimap's <c>FocusCameraOnCursor</c> S 005f1520 → <c>FocusOnVertex</c> S 00786060), the
    /// free one to the vertex's point. <paramref name="jump"/> marks a jump of the view (<see cref="WorldRenderer.JumpView"/>,
    /// the terrain made for the new place before the frame): the press; the moves of a left drag, which the original focuses
    /// on every mouse move (<c>OnMouseMove_Face8</c> S 005f2130), are not, so a drag does not rebuild the terrain per frame.
    /// </summary>
    internal void FocusVertex(int vx, int vy, bool jump)
    {
        if (map is null || CameraOwner is not null) return;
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
            var made = original = new Camera.MatchCamera(renderer, new Camera.MapCameraTerrain(map.Geometry), HomeBuilding);
            AddChild(original);
            // from the free camera: the point it looked at stays in the middle (not focused as a minimap point, 18 units before it)
            if (keep is { } k) original.TakeOver(k);
            else
            {
                original.Activate();
                // [inferred] no finished storage building of the local player: the original's view stays at its reset point near
                // the map's corner; the remake starts on the start position instead
                var shownMap = map;
                HomeBuilding(home =>
                {
                    if (home is null && !startCell.IsNone && original == made) made.FocusOn(shownMap.Geometry.CellCenter(startCell));
                });
            }
            return;
        }
        // the game screen's own keys stay the game screen's (E the productivity overlay, the original's hotkey, and not the free
        // camera's turn as well)
        orbit = new OrbitCamera(renderer) { Takes = e => !IsScreenKey(e) };
        AddChild(orbit);
        if (keep is { } f) orbit.Focus = f;
        else if (!startCell.IsNone) orbit.Focus = map.Geometry.CellCenter(startCell);
        orbit.Apply();
    }

    // the game screen's key actions (BuildController.Actions), named once
    static string[]? screenKeys;

    // whether an event is one of the game screen's key actions, which the free camera leaves to it
    static bool IsScreenKey(InputEvent e)
    {
        screenKeys ??= BuildMode.BuildController.Actions.Select(a => a.Action).ToArray();
        foreach (var action in screenKeys)
            if (InputMap.HasAction(action) && e.IsAction(Sadk.Presentation.Settings.InputActions.Name(action))) return true;
        return false;
    }

    /// <summary>
    /// <c>FocusOnLocalPlayerBuilding</c> S 007860e0 with <c>NVillage::System::FindCompletedBuildingOfPlayerInList20</c> S 00558730:
    /// the cell of the local player's first building of a storage type (<c>depot</c>, the village's list +0x20) whose two
    /// construction fractions are both at most 0, as a Godot position; null without one. The list's order is the order the
    /// buildings were added in, the remake's ids' order [inferred].
    /// </summary>
    void HomeBuilding(Action<Vector3?> then)
    {
        if (questions is null || map is not { } shownMap)
        {
            then(null);
            return;
        }
        questions.Ask(new HomeBuildingCell(seat.Slot), cell => then(cell is { } c ? shownMap.Geometry.CellCenter(c) : null));
    }

    /// <summary>
    /// A message row's jump (<c>Messages::Update</c> S 005f86a0): a camera in another mode goes back to the standard one before
    /// the jump to the cell.
    /// </summary>
    internal void GoToMessage(MapPos cell)
    {
        if (CameraOwner is not null) return;
        original?.ToStandardMode();
        FocusCell(cell);
    }

    /// <inheritdoc/>
    public void ToggleFreeFlight()
    {
        if (CameraOwner is null) original?.ToggleFreeFlight();
    }

    /// <inheritdoc/>
    public string? ModeName => CameraOwner is null ? original?.ModeName : null;

    /// <inheritdoc/>
    public bool EnterMode(string name) => CameraOwner is null && original is { } camera && camera.EnterMode(name);

    /// <inheritdoc/>
    public void ToStandardMode()
    {
        if (CameraOwner is null) original?.ToStandardMode();
    }

    /// <summary>
    /// The players' colours in the world by colour index (<see cref="global::Core.Game.Rendering.PlayerPalette"/>: <c>g_PlayerColors</c>
    /// S 0087ead8 as <c>menu.cfg</c> sets it, then core.game's; the military flags' cloth).
    /// </summary>
    public static Func<int, Color> PlayerPalette(RenderContext rc) => global::Core.Game.Rendering.PlayerPalette.Of(rc).Of;

    // the world as built: the map, the counter, the players, the entities by kind, the build's warnings
    [Sadk.Engine.Simulation.ReadModel.ReadsWorld]
    void Summarise(LoadedMap loaded, World world)
    {
        summary.Add($"match on {loaded.Ref.Path} ({loaded.Map.Width} × {loaded.Map.Height}), unique id counter {world.Ids.Next}, " +
                    $"check {world.ComputeNetTickCheck(0)}, local player {seat.Slot}{(seat.Plays ? "" : " (watched: no local human)")}");
        // the game rules a mod changed (docs/remake/mods.md §14): the base game's alone are not listed
        if (world.Rules.Layered) summary.Add($"rules {world.Rules.Fingerprint}");
        if (world.View<IMapScriptView>() is { HasScript: true } script)
            summary.Add($"map script {(world.Setup.RunsMapScript ? "in C#" : loaded.Script?.Name)}: {script.ErrorCount} script errors in the build" +
                        (script.Reports.Count > 0 ? $"; {string.Join("; ", script.Reports.Take(3))}" : ""));
        foreach (var pl in players?.Active ?? [])
            summary.Add($"  player {pl.Index}: {pl.Kind} {pl.Name}{(pl.NameIsKey ? " (text key)" : "")}, {pl.Tribe?.Key ?? "no tribe"}, colour {pl.ColorIndex}, team {pl.Team}");
        foreach (var w in world.BuildWarnings.Take(10)) summary.Add($"  warning: {w}");
    }

    // the simulation's failure as the report shows it from then on (ShowFailure); null while it runs
    string? failure;

    /// <summary>
    /// The simulation stopped (<see cref="Sadk.Presentation.Simulation.SimDriver.Failed"/>): the report's box shows why, as
    /// it does for a map that does not read (<see cref="Fail"/>), with the mods whose patches may have caused it
    /// (mod-surface.md §3.2 P10, <see cref="Sadk.Presentation.Simulation.SimDriver.FailureBlame"/>). The remake's own box:
    /// the original's simulation does not throw, it crashes.
    /// </summary>
    void ShowFailure(int tick, Exception e, PatchBlame blame)
    {
        var lines = new List<string> { Sadk.Engine.Text.Locale.Format("!core.game.match.simfailed", tick), $"{e.GetType().Name}: {e.Message}" };
        lines.AddRange(blame.Lines);
        failure = string.Join("\n", lines);
        report.Text = failure;
        showDebug = true;
        report.Visible = true;
    }

    void ShowReport()
    {
        if (failure is not null)
        {
            report.Text = failure;
            return;
        }
        var lines = new List<string>(summary);
        lines.AddRange(renderer.Report());
        lines.Add(feeds.Report());
        report.Text = string.Join("\n", lines.Take(22));
    }

    public override void _Ready()
    {
        if (stats is not null) AddChild(stats);
        // the launch option --alloc-bench: the allocation bench over this match (MatchView.AllocBench.cs)
        if (context is not null && AllocBenchOption() is { } benchFolder) AddChild(new AllocBench(this, context, benchFolder, AllocBenchFrames(), AllocBenchSegments()));
    }

    public override void _ExitTree() => LeaveMapTexts();

    // the match's map scope of the texts ends with the match
    void LeaveMapTexts()
    {
        mapTexts?.LeaveMap();
        mapTexts = null;
    }

    // a network match's session, whose notices the view takes every frame
    NetSession? netSession;

    // the notices for the message sink taken before the match's world stands, posted once it does
    readonly List<SessionNotice> pendingLetters = new();

    /// <summary>
    /// The session's notices of a network match (joins, leaves, a kick, a lost connection, the checksum letters) to the log,
    /// and those the original's session manager hands its message sink (<see cref="SessionNotice.Message"/>: S 0040e3d0,
    /// S 0040e3a0, S 0040e370) as letters into the local player's message list (<see cref="SessionLetters"/>,
    /// <c>nMenu::Game::ShowCommMessageAsLetter</c> S 005eb120). The original registers the game screen as the sink before it
    /// builds the world and reads the local player only after it; the remake keeps a notice of the build until the world
    /// stands.
    /// </summary>
    void TakeSessionNotices()
    {
        if (netSession is null) return;
        // the simulation's thread pumps the session; its events (the chat, the room's description) are raised here
        netSession.RaiseEvents();
        while (netSession.TryTakeNotice(out var notice))
        {
            GD.Print($"core.game.match: session {notice.Kind}: {notice.Text}");
            if (notice.Message is not null) pendingLetters.Add(notice);
        }
        if (map is not null && pendingLetters.Count > 0)
        {
            foreach (var notice in pendingLetters)
                if (SessionLetters.For(notice, seat.Slot) is { } letter) messages.Post(letter);
            pendingLetters.Clear();
        }
        // the log of a stall while it lasts (what the lockstep gate waits for), and the session's state once a minute
        sinceNetLog += PresentationClock.Current.RealDelta;
        var stall = netSession.Stall;
        bool stalled = stall is { Seconds: > 2 } || netSession.Failure is not null;
        if (sinceNetLog < (stalled ? 5 : 60)) return;
        sinceNetLog = 0;
        string failure = netSession.Failure is { } f ? $", ended: {f}" : "";
        GD.Print($"core.game.match: session {netSession.State}, tick {host?.Clock.Tick}, net tick length {netSession.NetTickLength}, " +
                 $"in sync {netSession.InSync}{(stall is { } st ? $", stalled {st.Seconds:0} s: {st}" : "")}{failure}");
    }

    double sinceNetLog;

    public override void _Process(double delta)
    {
        using var timedFrame = Sadk.Presentation.Simulation.FrameProfile.Time(this, "_Process");
        TakeSessionNotices();
        PumpResync();
        // a match without other machines stands while its window is minimised, when the setting says so
        if (simDriver is not null && GodotObject.IsInstanceValid(simDriver))
            simDriver.PauseWhenMinimised = host is { Local: true } && CoreGameSettings.PauseMinimised;
        if (debugBox is not null) debugBox.Visible = showDebug;
        if (map is null) return;
        // the camera setting changed in the options: the other camera at once (not for a posed run)
        if (!posed && CameraOwner is null && CoreGameSettings.Camera != match.CameraStyle) UseCamera(CoreGameSettings.Camera);
        feeds.Frame();
        // the build's report shows only in the debug box: it is built once a second while the box shows (the map objects' part
        // groups every object)
        if (!showDebug) return;
        sinceReport += PresentationClock.Current.RealDelta;
        if (sinceReport < 1) return;
        sinceReport = 0;
        ShowReport();
    }

    /// <summary>
    /// Stops the world and takes the map away (the mode was left), also in the middle of the load: the load ends where it
    /// stands, and a world still being built is waited for, so no worker outlives the match (it reads the registry, the file
    /// system and the texts, which the next mode may change). Then the installed parts are undone in the reverse order of
    /// their installation (<see cref="Load"/>). A second call does nothing.
    /// </summary>
    public void Close()
    {
        if (closed) return;
        closed = true;
        EndScreen();
        Loading?.Dispose();
        if (worldBuild is not null)
        {
            Task.WaitAny(worldBuild);
            // a failed build the load did not take any more: observed here, not at the finalizer
            _ = worldBuild.Exception;
            // a world built after the load stopped waiting for it: nobody took it, so the view drops it (World.Drop)
            if (!worldTaken && worldBuild is Task<(World World, LoadedMap Map)> { IsCompletedSuccessfully: true } built) built.Result.World.Drop();
        }
        LeaveMapTexts();
        installs.Dispose();
        // what was undone, in its order: the parts by their names (the view's own steps by theirs)
        GD.Print($"core.game.match: closed: {string.Join(", ", installs.Undone)}");
    }
}
