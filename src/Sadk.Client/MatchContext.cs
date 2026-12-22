using Sadk.Engine;
using Godot;
using Sadk.Engine.Intents;
using Sadk.Engine.Simulation;
using Sadk.Engine.Simulation.ReadModel;
using Sadk.Presentation.Ui;
using Sadk.Session;

namespace Core.Game.Rendering;

/// <summary>
/// What a match's installers share (<see cref="MatchView"/>): the run's context and parameters, the world's host and its
/// read-only views, the slot the match is shown as, the shown map, the HUD's root and the one UI builder and icon config of
/// the match's panels. Made once the world is built and its map shown.
/// </summary>
public sealed record MatchContext
{
    /// <summary>
    /// What the match's renderer reads from the loaded mod set (<see cref="RenderContext"/>): the file system, the asset
    /// cache, the registry and the presentation documents as the mods merged and patched them
    /// (<see cref="RenderContext.Document"/>).
    /// </summary>
    [ModApi(Since = "0.4")]
    public required RenderContext Render { get; init; }
    [ModApi]
    public required IntentEmitter Intents { get; init; }
    public required MatchParams Params { get; init; }
    [ModApi]
    public required MatchView View { get; init; }
    public required CurrentMatch Match { get; init; }

    /// <summary>
    /// The handlers whose targets the installers bind (<see cref="MatchHandlers"/>).
    /// </summary>
    public required MatchHandlers Handlers { get; init; }

    /// <summary>
    /// The match's tick driver as a part sees it (<see cref="IMatchHost"/>, docs/remake/mod-api.md §5.2): the clock, the shown
    /// world, the commands, the questions. It neither advances, pauses nor holds the ticks; a save, the local time scale and the
    /// command log are the match's service <see cref="IMatchDriver"/> (<c>c.Services.Get&lt;IMatchDriver&gt;()</c>).
    /// </summary>
    [ModApi(Since = "0.4")]
    public required IMatchHost Host { get; init; }

    /// <summary>
    /// The driver itself, for the base game's session part (<see cref="BaseMatchParts.InstallSession"/>), which advances it.
    /// </summary>
    internal SimHost? Driver { get; init; }

    /// <summary>
    /// The clock of the ticks shown (<see cref="IMatchHost.Clock"/>): the tick, the tick interval, the time scale, the hang.
    /// </summary>
    [ModApi(Since = "0.4")]
    public SimClock Clock => Host.Clock;

    /// <summary>
    /// A command of the local player (<see cref="IMatchHost.Submit"/>): dropped while the session hangs; with the ticks on their
    /// own thread it is posted to that thread and runs between two ticks, its effect shown with a later frame.
    /// <code><![CDATA[
    /// if (!ctx.Submit(new MyCommand(ctx.Local, cell)).Queued) ShowRefusal();
    /// ]]></code>
    /// </summary>
    [ModApi(Since = "0.4")]
    public SubmitResult Submit(IGameCommand command) => Host.Submit(command);

    /// <summary>
    /// A question answered with every frame from now on (<see cref="IMatchHost.Watch"/>, sim-boundary.md §4.4): what a part
    /// shows every frame. Read the frame's answer with <see cref="IMatchHost.TryAnswer"/>; dispose it to stop (a part's undo).
    /// <code><![CDATA[
    /// var count = ctx.Watch(new MyCount(ctx.Local));
    /// // every frame:
    /// if (ctx.Host.TryAnswer(count, out int n)) label.Text = n.ToString();
    /// ]]></code>
    /// </summary>
    [ModApi(Since = "0.4")]
    public StandingQuery<TResult> Watch<TResult>(IWorldQuery<TResult> query) => Host.Watch(query);

    /// <summary>
    /// The match's scope of registries (mods.md §14.5): everything the mod set registered, and over it what is registered for
    /// this match alone, which goes when the match closes. A part that adds something only while its match runs (an action,
    /// a tip kind, a performance source) registers here, naming its mod as the owner.
    /// <code><![CDATA[
    /// c.Registries.Register(SelectionActions.Registry, "mymod.once", action, owner: "mymod");
    /// ]]></code>
    /// </summary>
    [ModApi(Since = "0.4")]
    public Sadk.Engine.Mods.RegistrySet Registries { get; init; } = Sadk.Engine.Mods.RegistrySet.Current;

    /// <summary>
    /// The match's services by interface (mods.md §14.5): what the match's parts offer one another and a mod wraps or replaces
    /// (<see cref="MatchServices"/>). They go when the match closes.
    /// </summary>
    [ModApi(Since = "0.4")]
    public Sadk.Engine.Mods.ServiceContainer Services => Registries.Services;

    /// <summary>
    /// The match's events on the main thread, after the ticks ran (<see cref="MatchEvents"/>): where a part reacts to what the
    /// simulation did and shows it, and where the record's consumers stand in order (their entries are the scope's,
    /// <see cref="Registries"/>).
    /// </summary>
    [ModApi(Since = "0.4")]
    public MatchEvents Events
    {
        get => events ??= new MatchEvents(Registries) { Interest = (World as Sadk.Engine.Simulation.ReadModel.ShownWorld)?.Interest };
        init => events = value;
    }

    MatchEvents? events;

    /// <summary>
    /// The world as the main thread may read it (sim-boundary.md §4.4): the host's
    /// <see cref="Sadk.Engine.Simulation.ReadModel.ShownWorld"/>. While the match's simulation runs on its own thread it
    /// answers the match's fixed values (<c>Setup</c>, <c>Rules</c>, <c>MatchSettings</c>, <c>Registry</c>), the grids
    /// (<c>Map</c>, the grid mirror), the shown tick and session values and the views that are published and switched over;
    /// any other read (<c>View</c>, <c>TryGet</c>, <c>Query</c>) throws. Ask a question instead
    /// (<see cref="Ask{TResult}(IWorldQuery{TResult}, Action{TResult})"/>, <see cref="Watch{TResult}"/>).
    /// </summary>
    [ModApi]
    public required IWorldView World { get; init; }

    /// <summary>
    /// The match's players as the main thread reads them (<see cref="PlayerRoster"/>): a copy the simulation's thread keeps
    /// current with every frame.
    /// </summary>
    [ModApi(Since = "0.3")]
    public required PlayerRoster Players { get; init; }

    /// <summary>
    /// What the map's info record says (its name, its type, the slots' starts), fixed for the match.
    /// </summary>
    [ModApi(Since = "0.3")]
    public required MapFacts MapInfo { get; init; }

    /// <summary>
    /// The match's one-shot questions (docs/remake/sim-boundary.md §4.4): <see cref="Ask{TResult}(IWorldQuery{TResult}, Action{TResult})"/>
    /// asks through it, and the match runs the continuations of the answered ones once per frame.
    /// </summary>
    [ModApi(Since = "0.3")]
    public Questions Questions
    {
        get => questions ??= new Questions(() => Host, () => World);
        init => questions = value;
    }

    Questions? questions;

    /// <summary>
    /// Asks the simulation's thread <paramref name="query"/> once; <paramref name="then"/> runs with the answer on the main
    /// thread, with the frame the answer comes with (at once where no simulation thread runs). This is how a part of the
    /// interface reads the world when something is clicked or shown: the main thread itself reads nothing of the live world
    /// while the match runs. What is shown every frame is a standing question instead (<see cref="Watch{TResult}"/>).
    /// <code><![CDATA[
    /// ctx.Ask(new NearestBuilding(type, ctx.Local, cell), id => { if (id.IsValid) Focus(id); });
    /// ctx.Ask(world => world.View<IMyView>()?.CountOf(ctx.Local) ?? 0, count => label.Text = count.ToString());
    /// ]]></code>
    /// </summary>
    [ModApi(Since = "0.3")]
    public void Ask<TResult>(IWorldQuery<TResult> query, Action<TResult> then) => Questions.Ask(query, then);

    /// <summary>
    /// <see cref="Ask{TResult}(IWorldQuery{TResult}, Action{TResult})"/> for a question written as a function of the world, which
    /// runs on the simulation's thread and returns plain data (no view, nothing of the interface).
    /// </summary>
    [ModApi(Since = "0.3")]
    public void Ask<TResult>(Func<IWorldView, TResult> read, Action<TResult> then) => Questions.Ask(read, then);

    /// <summary>
    /// The world's grids as the main thread may read them at any time: the grid mirror, which the tick records' patches keep
    /// (sim-boundary.md §4.4, "Grids and queries"); null while the world has no map. It is what the world's drawing reads
    /// beside the records, and all it reads of the world.
    /// </summary>
    [ModApi(Since = "0.3")]
    public IMapView? Grids => World.Map;

    public required MatchSetup Setup { get; init; }
    public required MatchSeat Seat { get; init; }
    /// <summary>
    /// The registry the world's types come from (the debug commands look their types up in it).
    /// </summary>
    public required Sadk.Engine.Registry.Registry? Registry { get; init; }
    [ModApi]
    public required MapRenderer Renderer { get; init; }

    /// <summary>
    /// The shown map (its geometry: <see cref="Geometry"/>).
    /// </summary>
    public required MapData Map { get; init; }

    /// <summary>
    /// The HUD's root control.
    /// </summary>
    public required Control Ui { get; init; }

    /// <summary>
    /// The map or save as loaded: its package, its map script and the script's files (the cinematics' camera paths).
    /// </summary>
    public LoadedMap? Loaded { get; init; }

    /// <summary>
    /// The quest slots the quest log and lines list, filled at the match's set-up and then by the records
    /// (<see cref="BaseRecordConsumers.Quests"/>).
    /// </summary>
    public Hud.QuestBook Quests { get; init; } = new();

    /// <summary>
    /// The presentation of the map script's requests (<see cref="ScriptUiPresenter"/>); its screens are the part
    /// <see cref="BaseMatchParts.ScriptUi"/>'s.
    /// </summary>
    public ScriptUiPresenter? ScriptUi { get; init; }

    /// <summary>
    /// The renderer's feeds of the world's records (<see cref="WorldFeeds"/>); installed by the part
    /// <see cref="BaseMatchParts.Feeds"/>.
    /// </summary>
    public WorldFeeds? Feeds { get; init; }

    /// <summary>
    /// The session of a network match; null offline.
    /// </summary>
    public Sadk.Session.Net.NetSession? Network { get; init; }

    /// <summary>
    /// The panels' builder (<c>templates.xml</c>), shared by the settings panel and the HUD's panels.
    /// </summary>
    public required UiBuilder PanelUi { get; init; }

    /// <summary>
    /// <c>iconconfig.xml</c>, read once for every panel that shows its icons.
    /// </summary>
    public required Panels.IconConfig Icons { get; init; }

    public required PlayerColours Colours { get; init; }

    /// <summary>
    /// The local player's messages (hud-panels.md §3.7).
    /// </summary>
    public required Messages.MessageStore Messages { get; init; }

    /// <summary>
    /// The logic tick's length in seconds.
    /// </summary>
    public required float TickSeconds { get; init; }

    /// <summary>
    /// Optional chat transport for a networked match (<see cref="Sadk.Session.Net.NetChat"/>); null uses <see cref="OfflineChat"/>.
    /// </summary>
    public IChatTransport? Chat { get; init; }

    /// <summary>
    /// The local player's slot (<see cref="MatchSeat.Slot"/>).
    /// </summary>
    [ModApi]
    public int Local => Seat.Slot;

    [ModApi]
    public MapGeometry Geometry => Map.Geometry;

    /// <summary>
    /// The game screen's frame once the HUD is installed (<see cref="MatchHud"/>); the hotkeys of the parts installed before it
    /// click its buttons through <see cref="HotkeyClick"/>.
    /// </summary>
    public MatchBinding<Hud.HudFrame> Frame { get; } = new();

    /// <summary>
    /// A hotkey clicks its HUD button while it is shown and enabled (<c>HandleHotkey</c> S 0049ffc0); nothing before the HUD is
    /// installed.
    /// </summary>
    public void HotkeyClick(string button) => Frame.Target?.HotkeyClick(button);

    /// <summary>
    /// The way back out of the match (the run's <c>back</c>, else the main menu).
    /// </summary>
    public Intent Back => Intent.Parse(Params.Back ?? "core.mainmenu.main");
}

/// <summary>
/// A handler's target for one match: the intents are declared once in the mod's table (docs/remake/mods.md §11a), but what
/// their handlers act on (the build mode, a panel, the HUD) exists only while a match's view has installed it. The installer
/// binds it and the binding's disposal takes it back; outside a match the target is null and the handler does nothing.
/// </summary>
public sealed class MatchBinding<T> where T : class
{
    /// <summary>
    /// The bound target, or null.
    /// </summary>
    public T? Target { get; private set; }

    /// <summary>
    /// Binds the target until the returned binding is disposed (a later binding replaces it; disposing an older one leaves the
    /// later one bound).
    /// </summary>
    public IDisposable Bind(T target)
    {
        Target = target;
        return new Undo(() => { if (ReferenceEquals(Target, target)) Target = null; });
    }
}

/// <summary>
/// What a match installed, undone in the reverse order of installation (<see cref="MatchView.Close"/>), each undo under the
/// name of what it undoes.
/// </summary>
public sealed class MatchInstalls : IDisposable
{
    readonly Stack<(IDisposable Undo, string Name)> installed = new();
    readonly List<string> undone = new();

    /// <summary>
    /// The installed part's undo, run before every part installed earlier.
    /// </summary>
    public T Add<T>(T undo, string name) where T : IDisposable
    {
        installed.Push((undo, name));
        return undo;
    }

    /// <summary>
    /// <see cref="Add{T}"/> for an action.
    /// </summary>
    public void Add(Action undo, string name) => installed.Push((new Undo(undo), name));

    /// <summary>
    /// The names of what is installed, in the order it is undone (the latest first).
    /// </summary>
    public IReadOnlyList<string> Names => installed.Select(i => i.Name).ToList();

    /// <summary>
    /// The names of what was undone, in the order it was.
    /// </summary>
    public IReadOnlyList<string> Undone => undone;

    public void Dispose()
    {
        while (installed.Count > 0)
        {
            var (undo, name) = installed.Pop();
            undone.Add(name);
            undo.Dispose();
        }
    }
}

/// <summary>
/// An action run once, on the first disposal.
/// </summary>
public sealed class Undo : IDisposable
{
    Action? undo;

    public Undo(Action undo) => this.undo = undo;

    /// <summary>
    /// The undos in order as one.
    /// </summary>
    public static IDisposable All(params IDisposable[] undos) => new Undo(() => { foreach (var u in undos) u.Dispose(); });

    public void Dispose()
    {
        var run = undo;
        undo = null;
        run?.Invoke();
    }
}
