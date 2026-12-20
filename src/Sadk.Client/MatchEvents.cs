using Godot;
using Sadk.Engine;
using Sadk.Engine.Mods;
using Sadk.Engine.Simulation;
using Sadk.Presentation.Simulation;
using Sadk.Session;

namespace Core.Game.Rendering;

/// <summary>
/// The match's events on the main thread (docs/remake/mods.md §14, sim-boundary.md §4.3, §5): every published tick record, in
/// order, after the ticks ran, while the world is the main thread's. A handler may read the world's views and change Godot
/// nodes, the interface and sounds. It is the presentation's twin of <see cref="World.On{T}"/>, which runs inside the tick on
/// the simulation thread and may change the world but touch no Godot object. A mod that reacts in the tick and shows something
/// emits an event of its own there and shows it here:
/// <code><![CDATA[
/// // in the simulation (a system of the mod):   On<BuildingCompleted>(e => World.Emit(new GuildHallBlessed(e.Id)));
/// // in the match (a part, MatchParts.Registry): return c.Events.On<GuildHallBlessed>(e => ShowBlessing(c, e.Building));
/// ]]></code>
/// An event arrives one frame after its tick at the latest (the ticks run while the frame before is drawn). A handler that
/// throws is reported and removed; the match goes on.
/// <para>
/// <b>The record's consumers.</b> A record goes first to the match's consumers of whole records, one after the other in the
/// order of the registry <see cref="Records"/> (lower first): the base game's under the names and orders of
/// <see cref="BaseRecordConsumers"/> (the map's changes, the messages, the quests, the HUD, the map script's requests, the
/// renderer's feeds, the outcome, the run's debug commands, the build mode), then a mod's (<see cref="OnRecord(Action{TickRecord})"/>
/// takes the registry's default order 1000). Then its events go to the handlers of <see cref="On{T}"/>. After a frame's ticks
/// and their records come the consumers of the frame (<see cref="Frames"/>: the players' rows and the questions' answers,
/// the map's changes drawn, the HUD's changes drawn). The consumers are entries of the match's scope of registries
/// (<see cref="MatchContext.Registries"/>), registered by the parts that make them: a mod's part replaces one by its name,
/// wraps it (<see cref="RegistrySet.Wrap{T}"/>), leaves it out (an entry under its name that does nothing) or puts its own
/// between two (an order between theirs, or <c>after:</c>):
/// <code><![CDATA[
/// c.Events.OnRecord("mymod.tally", r => Tally(r), "mymod", after: BaseRecordConsumers.Messages);
/// c.Registries.Wrap(MatchEvents.Records, BaseRecordConsumers.Messages, below => r => { if (!Muted) below(r); }, "mymod");
/// ]]></code>
/// </para>
/// <para>
/// The handlers of <see cref="On{T}"/> are kept by the engine's <see cref="EventDispatcher"/>, the same as the world's: a
/// handler of a type also receives the types derived from it, in subscription order, and a publication allocates nothing.
/// </para>
/// </summary>
[ModApi]
public sealed class MatchEvents
{
    /// <summary>
    /// The match's consumers of whole tick records by name (an entry of a later order gets the record after the earlier ones;
    /// the base game's are below 1000, <see cref="BaseRecordConsumers"/>).
    /// </summary>
    [ModApi(Since = "0.4")]
    public static readonly RegistryKey<Action<TickRecord>> Records = new("core.game.matchRecords", RegistryTie.Registration) { DefaultOrder = 1000 };

    /// <summary>
    /// The match's consumers of a frame's ticks by name, after the frame's records (the base game's are below 1000,
    /// <see cref="BaseRecordConsumers"/>).
    /// </summary>
    [ModApi(Since = "0.4")]
    public static readonly RegistryKey<Action<FrameTicks>> Frames = new("core.game.matchFrames", RegistryTie.Registration) { DefaultOrder = 1000 };

    readonly EventDispatcher handlers;
    readonly Registry<Action<TickRecord>> records;
    readonly Registry<Action<FrameTicks>> frames;
    // the consumers that threw, left out from then on (an entry under the name with another value takes its place again)
    readonly HashSet<object> failed = new();
    long unnamed;

    /// <summary>
    /// The events of a match whose consumers are entries of <paramref name="scope"/> (the match's scope of registries).
    /// </summary>
    [ModApi(Since = "0.4")]
    public MatchEvents(RegistrySet scope)
    {
        ArgumentNullException.ThrowIfNull(scope);
        Scope = scope;
        handlers = new() { HandlerFailed = (_, ex) => Report("a match event handler", ex) };
        records = scope.Get(Records);
        frames = scope.Get(Frames);
    }

    /// <summary>
    /// The events of a match with a scope of registries of their own (a tool, a test).
    /// </summary>
    public MatchEvents() : this(new RegistrySet("match")) { }

    /// <summary>
    /// The scope of registries the consumers are entries of.
    /// </summary>
    [ModApi(Since = "0.4")]
    public RegistrySet Scope { get; }

    /// <summary>
    /// Where a handler or consumer that failed is reported (the game's log by default).
    /// </summary>
    public Action<string> Log { get; init; } = static line => GD.PrintErr(line);

    /// <summary>
    /// The tick of the record being handed out (-1 for the events of the world's build and of a gap before the first tick).
    /// </summary>
    public int Tick { get; private set; } = -1;

    /// <summary>
    /// <paramref name="handler"/> receives every event of the type <typeparamref name="T"/> and of every type derived from it
    /// (as <see cref="World.On{T}"/> matches them: a handler of <see cref="EntityAdded"/> also gets a
    /// <see cref="BuildingAdded"/>), in the records' order, after the record's consumers; one event's handlers in the order they
    /// subscribed. Dispose the result to stop.
    /// </summary>
    public IDisposable On<T>(Action<T> handler) where T : SimEvent
    {
        var subscription = handlers.On(handler);
        return Interest is { } interest ? new Both(subscription, interest.Want(typeof(T))) : subscription;
    }

    /// <summary>
    /// The world's declared event interest (<see cref="World.Interest"/>, docs/remake/mod-api.md M5): every handler of
    /// <see cref="On{T}"/> declares its type there while it is subscribed, so the moments the simulation makes only while they are
    /// wanted (a good delivered, a need served, ...) are made for it; null for a match of a tool or a test, whose moments are
    /// then made only for the world's own handlers.
    /// </summary>
    [ModApi(Since = "0.4")]
    public EventInterest? Interest { get; init; }

    /// <summary>
    /// Declares that a record consumer of the match (<see cref="OnRecord(string, Action{TickRecord}, string, int?, string?, string?)"/>)
    /// reads the events of <typeparamref name="T"/> from the records, so the simulation makes them while they are wanted only
    /// (<see cref="Interest"/>); dispose the result to stop. A handler of <see cref="On{T}"/> needs no declaration.
    /// </summary>
    [ModApi(Since = "0.4")]
    public IDisposable Want<T>() where T : SimEvent => Interest?.Want(typeof(T)) ?? Nothing.Instance;

    sealed class Both(IDisposable first, IDisposable second) : IDisposable
    {
        public void Dispose()
        {
            first.Dispose();
            second.Dispose();
        }
    }

    sealed class Nothing : IDisposable
    {
        public static readonly Nothing Instance = new();
        public void Dispose() { }
    }

    /// <summary>
    /// <paramref name="handler"/> receives every published tick record whole (its events, motion samples, checksum), after the
    /// base game's consumers and before the record's events go to the handlers of <see cref="On{T}"/>; dispose the result to
    /// stop. Its motion samples (<see cref="TickRecord.Motion"/>) are the host's reused arrays: read them in this call, and copy
    /// what you keep for a later frame. A consumer the base game's or another mod's should be able to name (to replace it, or to
    /// go before or after it) is registered with a name instead (<see cref="OnRecord(string, Action{TickRecord}, string, int?, string?, string?)"/>).
    /// </summary>
    public IDisposable OnRecord(Action<TickRecord> handler)
    {
        ArgumentNullException.ThrowIfNull(handler);
        return records.Register($"match.record{++unnamed}", handler, "match");
    }

    /// <summary>
    /// Registers <paramref name="handler"/> as the record consumer <paramref name="name"/> of the mod <paramref name="owner"/> in
    /// the match's scope (<see cref="Records"/>): over a consumer of that name, at <paramref name="order"/> (the registry's
    /// default 1000 when null) or right after or before the consumer <paramref name="after"/> / <paramref name="before"/>.
    /// Dispose the result to take it away; the match's end takes it away by itself.
    /// </summary>
    [ModApi(Since = "0.4")]
    public IDisposable OnRecord(string name, Action<TickRecord> handler, string owner, int? order = null, string? after = null, string? before = null)
    {
        ArgumentNullException.ThrowIfNull(handler);
        return records.Register(name, handler, owner, order, after, before);
    }

    /// <summary>
    /// Registers <paramref name="handler"/> as the frame consumer <paramref name="name"/> of the mod <paramref name="owner"/> in
    /// the match's scope (<see cref="Frames"/>): it runs once per frame after the frame's records, at its order among the others.
    /// </summary>
    [ModApi(Since = "0.4")]
    public IDisposable OnFrame(string name, Action<FrameTicks> handler, string owner, int? order = null, string? after = null, string? before = null)
    {
        ArgumentNullException.ThrowIfNull(handler);
        return frames.Register(name, handler, owner, order, after, before);
    }

    /// <summary>
    /// A published record: to the consumers in order, then its events to the handlers of <see cref="On{T}"/> (the match's
    /// driver hands each one over, <see cref="SimDriver.Published"/>).
    /// </summary>
    public void Publish(TickRecord record)
    {
        Tick = record.Tick;
        var consumers = records.Entries;
        for (int i = 0; i < consumers.Count; i++)
        {
            var e = consumers[i];
            if (failed.Count != 0 && failed.Contains(e)) continue;
            try
            {
                using (FrameProfile.Time(e.Name)) e.Value(record);
            }
            catch (Exception ex)
            {
                failed.Add(e);
                Report($"the record consumer {e.Name}", ex);
            }
        }
        if (handlers.IsEmpty) return;
        foreach (var ev in record.Events.Span) handlers.Dispatch(ev);
    }

    /// <summary>
    /// A frame's ticks after their records: to the frame's consumers in order (<see cref="SimDriver.Advanced"/>).
    /// </summary>
    public void PublishFrame(FrameTicks frame)
    {
        var consumers = frames.Entries;
        for (int i = 0; i < consumers.Count; i++)
        {
            var e = consumers[i];
            if (failed.Count != 0 && failed.Contains(e)) continue;
            try
            {
                using (FrameProfile.Time(e.Name)) e.Value(frame);
            }
            catch (Exception ex)
            {
                failed.Add(e);
                Report($"the frame consumer {e.Name}", ex);
            }
        }
    }

    void Report(string what, Exception ex) =>
        Log($"core.game.match: {what} failed and was removed: {ex.GetType().Name}: {ex.Message}");
}

/// <summary>
/// The base game's consumers of a match's tick records and frames (<see cref="MatchEvents.Records"/>,
/// <see cref="MatchEvents.Frames"/>), by name and order: what a mod names to replace one, to wrap it, to leave it out or to go
/// between two. A record goes to them in this order (the original has no such list: the order is the remake's, each consumer
/// reads only its own part of the record):
/// <list type="table">
/// <item><term>100 <see cref="MapChanges"/></term><description>the map's changes to the renderer's layers, first, so the entity
/// events after them see the new ground (the feeds' part)</description></item>
/// <item><term>200 <see cref="Messages"/></term><description>the local player's messages (their time falls per tick), a
/// loaded save's list and notes, a map script's reports</description></item>
/// <item><term>300 <see cref="Quests"/></term><description>the quest slots the quest log and lines list</description></item>
/// <item><term>400 <see cref="Hud"/></term><description>the HUD's widgets (<c>IHudWidget.Note</c>: the statistics' samples,
/// the minimap's changes, the sacrifice effect, the tutorial's pages)</description></item>
/// <item><term>500 <see cref="ScriptUi"/></term><description>the map script's requests (cinematics, letters, the book, minimap
/// symbols)</description></item>
/// <item><term>600 <see cref="Feeds"/></term><description>the renderer's feeds (the map objects, buildings, settlers, ships,
/// goods)</description></item>
/// <item><term>700 <see cref="Outcome"/></term><description>the match's end for the local player (the end dialogs)</description></item>
/// <item><term>800 <see cref="DebugCommands"/></term><description>the run's debug commands</description></item>
/// <item><term>900 <see cref="Build"/></term><description>the build mode (its menu, the placement, the selection)</description></item>
/// </list>
/// The frame's: 100 <see cref="Answers"/> (the players' rows and the one-shot questions' continuations), 200
/// <see cref="MapChanges"/> (the map's changes drawn), 300 <see cref="Hud"/> (the widgets' <c>Flush</c>: the minimap's).
/// </summary>
[ModApi(Since = "0.4")]
public static class BaseRecordConsumers
{
    /// <summary>The map's changes (records and frames).</summary>
    public const string MapChanges = "core.game.mapChanges";
    /// <summary>The local player's messages.</summary>
    public const string Messages = "core.game.messages";
    /// <summary>The quest slots.</summary>
    public const string Quests = "core.game.quests";
    /// <summary>The HUD's widgets (records and frames).</summary>
    public const string Hud = "core.game.hud";
    /// <summary>The map script's requests.</summary>
    public const string ScriptUi = "core.game.scriptUi";
    /// <summary>The renderer's feeds.</summary>
    public const string Feeds = "core.game.feeds";
    /// <summary>The match's end for the local player.</summary>
    public const string Outcome = "core.game.outcome";
    /// <summary>The run's debug commands.</summary>
    public const string DebugCommands = "core.game.debugCommands";
    /// <summary>The build mode.</summary>
    public const string Build = "core.game.build";
    /// <summary>The players' rows and the questions' answers (frames).</summary>
    public const string Answers = "core.game.answers";

    /// <summary>
    /// The orders of the record consumers.
    /// </summary>
    public static class Order
    {
        public const int MapChanges = 100, Messages = 200, Quests = 300, Hud = 400, ScriptUi = 500, Feeds = 600, Outcome = 700,
            DebugCommands = 800, Build = 900;
    }

    /// <summary>
    /// The orders of the frame consumers.
    /// </summary>
    public static class FrameOrder
    {
        public const int Answers = 100, MapChanges = 200, Hud = 300;
    }
}
