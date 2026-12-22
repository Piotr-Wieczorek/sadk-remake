using Godot;
using Sadk.Engine.Mods;
using Sadk.Presentation.Simulation;

namespace Core.Game.Rendering;

/// <summary>
/// The base game's match parts (<see cref="MatchParts"/>), registered by core.game's client entry under these names and orders
/// as any mod registers its own: the view (<see cref="MatchView"/>) builds the match's context (the renderer and the HUD's
/// root, the world and its host, the shown map, the players and the questions) and then installs every registered part in
/// order, each once with the <see cref="MatchContext"/>, and undoes them in the reverse order when the match closes. A mod
/// replaces a part by its name, wraps it (<c>ctx.Wrap</c>), leaves it out (an entry under its name that returns null) or puts
/// its own between two (an order between theirs, or <c>after:</c>):
/// <code><![CDATA[
/// ctx.Register(MatchParts.Registry, "mymod.sky", c => new MySky(c), order: BaseMatchParts.Order.Hud + 5);   // after the HUD
/// ctx.Register(MatchParts.Registry, BaseMatchParts.QuickSave, _ => null);                                   // no quick save
/// ]]></code>
/// The parts share what they make through the match's services (<see cref="MatchContext.Services"/>): the session offers its
/// <see cref="MatchSession"/>, the build mode its <see cref="BuildMode.BuildController"/>, the HUD its <see cref="MatchHud"/>,
/// the network info its dialog, the end of the game its <see cref="IMatchOutcome"/>.
/// <list type="table">
/// <item><term>100 <see cref="Feeds"/></term><description>the renderer's feeds of the world's records (<see cref="WorldFeeds"/>),
/// their record consumers (<see cref="BaseRecordConsumers.MapChanges"/>, <see cref="BaseFeeds"/>) and services</description></item>
/// <item><term>110 <see cref="Effects"/></term><description>the feeds' scene effects</description></item>
/// <item><term>200 <see cref="Audio"/></term><description>the game screen's audio (<c>GameMusic_Init</c> at the end of
/// <c>BuildWorld</c> S 00784d40)</description></item>
/// <item><term>210 <see cref="ScriptUi"/></term><description>the map script's screens: the cinematic screen, the book</description></item>
/// <item><term>300 <see cref="DebugCommands"/></term><description>the run's debug commands (<c>settlers</c>, <c>place</c>)</description></item>
/// <item><term>310 <see cref="Camera"/></term><description>the match camera at the run's start point and pose</description></item>
/// <item><term>400 <see cref="Autosave"/></term><description>the autosave timer (<c>nGame::Autosave</c>)</description></item>
/// <item><term>410 <see cref="QuickSave"/></term><description>F5 and F9</description></item>
/// <item><term>420 <see cref="Session"/></term><description>the tick driver (<see cref="MatchSession"/>), whose records and frames
/// go to the match's events (<see cref="MatchEvents"/>), and the debug panel</description></item>
/// <item><term>500 <see cref="Build"/></term><description>the build mode</description></item>
/// <item><term>600 <see cref="Settings"/></term><description>the in-game settings panel</description></item>
/// <item><term>700 <see cref="Hud"/></term><description>the game screen's frame (<see cref="MatchHud"/>) with its widgets</description></item>
/// <item><term>710 <see cref="NetInfo"/></term><description>the network info dialog of a network match</description></item>
/// <item><term>720 <see cref="GameEnd"/></term><description>the end-of-game dialogs and the outcome (<see cref="MatchOutcome"/>)</description></item>
/// <item><term>800 <see cref="Environment"/></term><description>the map's day and weather (<see cref="MatchEnvironment"/>)</description></item>
/// </list>
/// The order is load-bearing where the parts share the tree: the HUD's root keeps its children in the order they come (the
/// debug box and the back button of the view's screen, the book, the quick save, the debug panel, the session's node, the
/// build menu, the info box, the action panel, the world tooltip, the settings panel, the network info and the end-of-game
/// dialogs; the build mode's world pictures and then the frame are moved to the back), which is the order they draw and take
/// the mouse in. The feeds come before the build mode, which takes their ship feed; the build mode before the HUD, which shows
/// its selection; the HUD before the end of the game, whose dialogs show its statistics panel. The parts of a lower order than
/// <see cref="MatchParts.DefaultOrder"/> are the base game's range: the mods' match services
/// (<see cref="MatchServices"/>) are put over the match's after them.
/// </summary>
[Sadk.Engine.ModApi(Since = "0.4")]
public static class BaseMatchParts
{
    /// <summary>The renderer's feeds.</summary>
    public const string Feeds = "core.game.feeds";
    /// <summary>The feeds' scene effects.</summary>
    public const string Effects = "core.game.effects";
    /// <summary>The game screen's audio.</summary>
    public const string Audio = "core.game.audio";
    /// <summary>The map script's screens.</summary>
    public const string ScriptUi = "core.game.scriptUi";
    /// <summary>The run's debug commands.</summary>
    public const string DebugCommands = "core.game.debugCommands";
    /// <summary>The match camera.</summary>
    public const string Camera = "core.game.camera";
    /// <summary>The autosave timer.</summary>
    public const string Autosave = "core.game.autosave";
    /// <summary>The quick save and load keys.</summary>
    public const string QuickSave = "core.game.quickSave";
    /// <summary>The tick driver and the debug panel.</summary>
    public const string Session = "core.game.session";
    /// <summary>The build mode.</summary>
    public const string Build = "core.game.build";
    /// <summary>The in-game settings panel.</summary>
    public const string Settings = "core.game.settings";
    /// <summary>The game screen's frame.</summary>
    public const string Hud = "core.game.hud";
    /// <summary>The network info dialog.</summary>
    public const string NetInfo = "core.game.netInfo";
    /// <summary>The end-of-game dialogs.</summary>
    public const string GameEnd = "core.game.gameEnd";
    /// <summary>The map's day and weather.</summary>
    public const string Environment = MatchEnvironment.PartName;

    /// <summary>
    /// The parts' orders.
    /// </summary>
    public static class Order
    {
        public const int Feeds = 100, Effects = 110, Audio = 200, ScriptUi = 210, DebugCommands = 300, Camera = 310, Autosave = 400,
            QuickSave = 410, Session = 420, Build = 500, Settings = 600, Hud = 700, NetInfo = 710, GameEnd = 720, Environment = 800;
    }

    /// <summary>
    /// Registers the base game's parts (core.game's client entry).
    /// </summary>
    public static void Register(Registrar to)
    {
        to.Register(MatchParts.Registry, Feeds, InstallFeeds, Order.Feeds);
        to.Register(MatchParts.Registry, Effects, InstallEffects, Order.Effects);
        to.Register(MatchParts.Registry, Audio, InstallAudio, Order.Audio);
        to.Register(MatchParts.Registry, ScriptUi, InstallScriptUi, Order.ScriptUi);
        to.Register(MatchParts.Registry, DebugCommands, InstallDebugCommands, Order.DebugCommands);
        to.Register(MatchParts.Registry, Camera, InstallCamera, Order.Camera);
        to.Register(MatchParts.Registry, Autosave, InstallAutosave, Order.Autosave);
        to.Register(MatchParts.Registry, QuickSave, InstallQuickSave, Order.QuickSave);
        to.Register(MatchParts.Registry, Session, InstallSession, Order.Session);
        to.Register(MatchParts.Registry, Build, InstallBuild, Order.Build);
        to.Register(MatchParts.Registry, Settings, InstallSettings, Order.Settings);
        to.Register(MatchParts.Registry, Hud, InstallHud, Order.Hud);
        to.Register(MatchParts.Registry, NetInfo, InstallNetInfo, Order.NetInfo);
        to.Register(MatchParts.Registry, GameEnd, InstallGameEnd, Order.GameEnd);
        to.Register(MatchParts.Registry, Environment, MatchEnvironment.Install, Order.Environment);
    }

    /// <summary>
    /// The renderer's feeds (<see cref="WorldFeeds.Install(MatchContext)"/>) with their record consumers: the map's changes
    /// first of all (<see cref="BaseRecordConsumers.MapChanges"/>), the feeds' own in their order (<see cref="BaseFeeds"/>), and
    /// the map's changes drawn after a frame's ticks; the services they keep (<see cref="WorldFeeds.Offer"/>:
    /// <see cref="IBuildingInputs"/>, <see cref="ISettlerInputs"/>, <see cref="IShipInputs"/> and the layers' sources, which the
    /// layers take once the mods' match services are over them). Its undo takes the consumers and services away and the feeds
    /// down.
    /// </summary>
    public static IDisposable? InstallFeeds(MatchContext c)
    {
        if (c.Feeds is not { } feeds) return null;
        feeds.Install(c);
        var notes = c.Events.OnRecord(BaseRecordConsumers.MapChanges, feeds.NoteMapChanges, "core.game", BaseRecordConsumers.Order.MapChanges);
        var offered = feeds.Offer(c.Events, c.Services);
        var flush = c.Events.OnFrame(BaseRecordConsumers.MapChanges, _ => feeds.Flush(), "core.game", BaseRecordConsumers.FrameOrder.MapChanges);
        return Undo.All(flush, offered, notes, feeds);
    }

    /// <summary>
    /// The feeds' scene effects (<see cref="WorldFeeds.InstallEffects"/>) and their record consumer
    /// (<see cref="BaseFeeds.Effects"/>); its undo takes the consumer away.
    /// </summary>
    public static IDisposable? InstallEffects(MatchContext c)
    {
        if (c.Feeds?.InstallEffects(c) is not { } effects) return null;
        return c.Events.OnRecord(effects.Name, effects.Apply, "core.game", effects.Order);
    }

    /// <summary>
    /// The game screen's audio, after the world is built (<c>GameMusic_Init</c> at the end of <c>BuildWorld</c> S 00784d40): the
    /// listener, the game speed, the pause (<see cref="CurrentMatch.PauseChanged"/>), the music and the map's ambient emitters
    /// (<c>Ambients::PostLoad</c> S 005366f0 → <c>Sound_AddEmitterAtCell</c> S 0078c320). Its undo closes it: the playlist reset, the
    /// emitters gone; a pause still on is ended by the close itself (<c>MatchAudio.Close</c> resumes the sounds first), so the
    /// game screen's end (<see cref="CurrentMatch.End"/>), undone later, finds the sounds resumed either way. The match's
    /// audio and the run's are the match's services (<c>c.Services.Get&lt;MatchAudio&gt;()</c>, <c>Get&lt;AudioService&gt;()</c>)
    /// while it runs.
    /// </summary>
    public static IDisposable? InstallAudio(MatchContext c)
    {
        var geometry = c.Geometry;
        var service = Sadk.Presentation.Audio.AudioService.Current;
        var audio = new Sadk.Presentation.Audio.MatchAudio(service, c.Host, c.Renderer.Camera,
            (x, z) => geometry.HeightAt(x, z), c.Local);
        c.View.AddChild(audio);
        c.Match.PauseChanged += audio.SetPaused;
        audio.PlaceEmitters(Rendering.Audio.MapAmbients.Emitters((c.Loaded?.Map ?? c.Map.Map).Ambients, cell => geometry.CellCenter(cell)));
        var offered = c.Services.Provide(audio);
        var run = service is null ? null : c.Services.Provide(service);
        return new Undo(() =>
        {
            run?.Dispose();
            offered.Dispose();
            c.Match.PauseChanged -= audio.SetPaused;
            audio.Close();
        });
    }

    /// <summary>
    /// The map script's screens (<see cref="ScriptUiPresenter.Install"/>): the cinematic with the map's camera paths, the book.
    /// Without them a cinematic is ended at once and the book's pages become messages.
    /// </summary>
    public static IDisposable? InstallScriptUi(MatchContext c) =>
        c.ScriptUi is { } presenter && c.Loaded is { } loaded ? new Undo(presenter.Install(c, loaded)) : null;

    /// <summary>
    /// The run's debug commands (<see cref="MatchDebugCommands"/>: <c>settlers</c>, <c>place</c>), sent after the first tick by
    /// the record consumer <see cref="BaseRecordConsumers.DebugCommands"/>.
    /// </summary>
    public static IDisposable? InstallDebugCommands(MatchContext c)
    {
        var commands = new MatchDebugCommands(c.Registry, c.Local, c.Params, c.MapInfo.StartOf(c.Local), c.Questions);
        var host = c.Host;
        return c.Events.OnRecord(BaseRecordConsumers.DebugCommands, r => commands.Apply(r, host), "core.game", BaseRecordConsumers.Order.DebugCommands);
    }

    /// <summary>
    /// The match camera of the run (<see cref="MatchView.StartCamera"/>): the one core.game's camera setting names, at the run's
    /// point and pose; offered as the match's <see cref="IMatchCamera"/>.
    /// </summary>
    public static IDisposable? InstallCamera(MatchContext c)
    {
        c.View.StartCamera(c.Params);
        return c.Services.Provide<IMatchCamera>(c.View);
    }

    /// <summary>
    /// The autosave timer (<c>nGame::Autosave</c>, ticked by <c>nGame::System::Update</c> S 00780d20 every frame), a node of the
    /// match's view.
    /// </summary>
    public static IDisposable? InstallAutosave(MatchContext c)
    {
        // the driver's service is the session part's, installed after this one: asked for when a save is due
        var services = c.Services;
        c.View.AddChild(new Autosave(c.Host, () => services.Get<IMatchDriver>(), c.Match, c.Messages, c.Local, (name, gate) => c.Match.SaveNow(name, gate)));
        return null;
    }

    /// <summary>
    /// The quick save and load (F5, F9; <see cref="Rendering.QuickSave"/>), a node of the HUD's root.
    /// </summary>
    public static IDisposable? InstallQuickSave(MatchContext c)
    {
        c.Ui.AddChild(new QuickSave(c.Host, c.Match, c.Messages, c.Intents, c.Local, c.Params.Back));
        return null;
    }

    /// <summary>
    /// The match's clock: the tick driver (<see cref="MatchSession"/>), whose records and frames go to the match's events
    /// (<see cref="MatchEvents.Publish"/>, <see cref="MatchEvents.PublishFrame"/>) and through them to the consumers in their
    /// order, and the debug panel that shows the session (its close button hides it, the match runs on), with the session's
    /// node right after the panel under the HUD's root. Offered as the match's <see cref="MatchSession"/> and as its
    /// <see cref="IMatchDriver"/> (the saves, the local time scale, the command log), and in a network match the session's
    /// messages as its <see cref="Sadk.Session.Net.ISessionMessages"/>. Nothing without the match's driver (a context a mod made).
    /// Its undo stops the driver.
    /// </summary>
    public static IDisposable? InstallSession(MatchContext c)
    {
        if (c.Driver is not { } host) return null;
        var intents = c.Intents;
        var running = new MatchSession(host, c.Match, intents, c.Params.Ticks, c.Params.Log, c.HotkeyClick);
        var events = c.Events;
        running.Driver.Published += events.Publish;
        running.Driver.Advanced += events.PublishFrame;
        var debug = new SimDebugView(running, c.Match, intents, new SimDebugParams(), "!core.game.match.title");
        debug.CloseRequested += () => debug.Visible = false;
        debug.Visible = c.Params.Debug;
        c.Ui.AddChild(debug);
        c.Ui.AddChild(running);
        var offered = c.Services.Provide(running);
        var driver = c.Services.Provide<IMatchDriver>(running.Service);
        // a network match's session messages for the mods' parts (docs/remake/multiplayer.md §5 "Session messages")
        var messages = c.Network is { } net ? c.Services.Provide<Sadk.Session.Net.ISessionMessages>(net.Messages) : null;
        return new Undo(() =>
        {
            messages?.Dispose();
            driver.Dispose();
            offered.Dispose();
            running.Driver.Published -= events.Publish;
            running.Driver.Advanced -= events.PublishFrame;
            running.Stop();
        });
    }

    /// <summary>
    /// The build mode (the build menu, the placement clicks, the info-map overlay, the selection's boxes;
    /// <see cref="BuildMode.BuildController"/>): fed the tick records by the record consumer
    /// <see cref="BaseRecordConsumers.Build"/>, bound as the target of the selection's, the build mode's and the sacrifice
    /// boxes' intents, offered as the match's <see cref="BuildMode.BuildController"/>.
    /// </summary>
    public static IDisposable? InstallBuild(MatchContext c)
    {
        var made = BuildMode.BuildController.ForMatch(c.Renderer, c.Ui, c.Match, c.Intents, c.Host, c.Local, c.Icons, c.HotkeyClick, c.Players, c.MapInfo);
        made.Ships = c.Feeds?.Ships;
        made.FocusCell = c.View.FocusCell;
        var consumer = c.Events.OnRecord(BaseRecordConsumers.Build, made.Apply, "core.game", BaseRecordConsumers.Order.Build);
        c.View.AddChild(made);
        var bound = c.Handlers.BindBuild(made);
        var offered = c.Services.Provide(made);
        return new Undo(() =>
        {
            offered.Dispose();
            consumer.Dispose();
            made.Close();
            bound.Dispose();
        });
    }

    /// <summary>
    /// The in-game settings panel (<c>btSettings</c>, the key L): transport priorities, goods distribution, military sliders;
    /// bound as the target of <c>core.game.settings…</c>.
    /// </summary>
    public static IDisposable? InstallSettings(MatchContext c)
    {
        var host = c.Host;
        var panel = new Panels.IngameSettingsPanel(c.PanelUi, c.Render.Document(Panels.IngameSettingsPanel.LayoutFile), host, c.Local,
            cmd => host.Submit(cmd).Queued, c.Icons, c.Match, c.Intents, c.HotkeyClick, c.Colours.Palette, c.Players, c.MapInfo, c.Questions);
        c.Ui.AddChild(panel);
        return c.Handlers.BindSettings(panel);
    }

    /// <summary>
    /// The game screen's frame behind every panel (<see cref="MatchHud"/>: the selection picture's buttons, the minimap, the
    /// message list, …) over the build mode's selection, its widgets built from the layout, the map script's minimap symbols
    /// sent to its minimap, its record and frame consumers (<see cref="BaseRecordConsumers.Hud"/>); <c>cbMenu</c> takes the
    /// view's back button's place. Offered as the match's <see cref="MatchHud"/>. Without the build mode there is no HUD.
    /// </summary>
    public static IDisposable? InstallHud(MatchContext c)
    {
        if (c.Services.Get<BuildMode.BuildController>() is not { } build)
        {
            GD.PrintErr($"core.game.match: no build mode (the part {Build}): the HUD is not built");
            return null;
        }
        var hud = new MatchHud(c, build);
        if (c.ScriptUi is { } script) script.MinimapSymbols = () => c.Frame.Target?.Minimap?.Symbols;
        hud.AttachPanels(build, c.Quests);
        if (hud.Frame.Menu is not null && c.View.BackButton is { } back) back.Visible = false;
        var notes = c.Events.OnRecord(BaseRecordConsumers.Hud, r =>
        {
            foreach (var e in r.Events.Span) hud.Note(e, r.Tick);
        }, "core.game", BaseRecordConsumers.Order.Hud);
        var flush = c.Events.OnFrame(BaseRecordConsumers.Hud, _ => hud.Flush(), "core.game", BaseRecordConsumers.FrameOrder.Hud);
        var offered = c.Services.Provide(hud);
        return new Undo(() =>
        {
            offered.Dispose();
            flush.Dispose();
            notes.Dispose();
            hud.Dispose();
        });
    }

    /// <summary>
    /// The network info dialog (key x) of a network match (<see cref="Rendering.Hud.NetInfoDialog"/>), offered as the match's;
    /// nothing offline.
    /// </summary>
    public static IDisposable? InstallNetInfo(MatchContext c)
    {
        if (c.Network is not { } session) return null;
        var info = new Rendering.Hud.NetInfoDialog(c.PanelUi, c.Render.Document(Rendering.Hud.NetInfoDialog.LayoutFile), session, c.Players, c.Colours);
        c.Ui.AddChild(info);
        var offered = c.Services.Provide(info);
        return new Undo(() =>
        {
            offered.Dispose();
            if (GodotObject.IsInstanceValid(info)) info.QueueFree();
        });
    }

    /// <summary>
    /// The end of the game for the local player (<see cref="MatchOutcome"/>): the end-of-game dialogs with the HUD's statistics
    /// panel, fed by the record consumer <see cref="BaseRecordConsumers.Outcome"/>, bound as the target of
    /// <c>core.game.gameend…</c> and offered as the match's <see cref="IMatchOutcome"/>.
    /// </summary>
    public static IDisposable? InstallGameEnd(MatchContext c)
    {
        var outcome = new MatchOutcome(c, c.Frame.Target?.Statistics);
        var consumer = c.Events.OnRecord(BaseRecordConsumers.Outcome, outcome.Apply, "core.game", BaseRecordConsumers.Order.Outcome);
        var offered = c.Services.Provide<IMatchOutcome>(outcome);
        var bound = c.Handlers.BindGameEnd(outcome.Dialog);
        return new Undo(() =>
        {
            offered.Dispose();
            consumer.Dispose();
            bound.Dispose();
        });
    }
}

/// <summary>
/// The match's camera as a service of the match (<see cref="MatchContext.Services"/>, offered by the part
/// <see cref="BaseMatchParts.Camera"/>): what the typed command <c>ThatsANiceView</c> and a mod reach without the view.
/// </summary>
[Sadk.Engine.ModApi(Since = "0.4")]
public interface IMatchCamera
{
    /// <summary>
    /// The original's camera in or out of free flight (<c>ResetView(2)</c> / <c>ResetView(0)</c> S 007867c0); nothing while
    /// another owner has the camera.
    /// </summary>
    void ToggleFreeFlight();

    /// <summary>
    /// The name of the original camera's mode (<see cref="Camera.CameraModes"/>); null while the free camera shows the match or
    /// another owner has the camera. A camera of the service's own without modes: null.
    /// </summary>
    string? ModeName => null;

    /// <summary>
    /// Puts the original camera in the mode of <paramref name="name"/> (<see cref="Camera.CameraModes.Registry"/>: one of the
    /// original's names, or a mode a mod registers; <see cref="Camera.MatchCamera.EnterMode"/>). False while the free camera
    /// shows the match, another owner has the camera, or the scope has no mode of the name. A camera of the service's own
    /// without modes: false.
    /// </summary>
    bool EnterMode(string name) => false;

    /// <summary>
    /// The original camera back in its standard mode from any other (<c>ResetToStandardMode</c> S 00784eb0); nothing while
    /// another owner has the camera.
    /// </summary>
    void ToStandardMode() { }
}
