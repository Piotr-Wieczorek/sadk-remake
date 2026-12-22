using Core.Game;
using Sadk.Engine.Simulation;
using Sadk.Session;
using SimTestTypes;

namespace Sadk.Tests.Simulation;

/// <summary>
/// What the simulation tests share: catalogs of core.game and the test commands and systems (the <c>SimTestTypes</c>
/// assembly, owner <c>test</c>, handed over by type with <see cref="SimulationSource.Of"/>), and offline hosts.
/// </summary>
static class SimKit
{
    /// <summary>
    /// A tick interval that is exact in binary, so tick counts follow from the arithmetic without rounding.
    /// </summary>
    public static double Interval => 0.125;

    public static SimulationSource CoreGame => new("core.game", new[] { typeof(PlayerTable).Assembly }, BuiltIn: true);

    /// <summary>
    /// The test mod rulelayers' simulation assembly (tests/TestMods/RuleLayersMod): two layers over core.game's rules, each
    /// switched by a match setting.
    /// </summary>
    public static SimulationSource RuleLayers => new("rulelayers", new[] { typeof(global::RuleLayers.RuleLayersMod).Assembly });

    /// <summary>
    /// The builderprofession mod's simulation assembly (src/Mods/BuilderProfession).
    /// </summary>
    public static SimulationSource BuilderProfession => new("builderprofession", new[] { typeof(global::BuilderProfession.BuilderProfessionMod).Assembly });

    /// <summary>
    /// The navalcombatfix mod's simulation assembly (src/Mods/NavalCombatFix/Simulation).
    /// </summary>
    public static SimulationSource NavalCombatFix => new("navalcombatfix", new[] { typeof(global::NavalCombatFix.NavalCombatFixMod).Assembly });

    public static SimulationSource Test => SimulationSource.Of("test", typeof(Note), typeof(Recorder), typeof(Wide), typeof(Later));

    /// <summary>
    /// The catalog of <paramref name="sources"/> at their settings' defaults, built without an error. core.game's own, alone and
    /// with <see cref="Test"/>, is built once for the process and shared: a catalog does not change once it is built (the game
    /// runs every match of a mod set on one), and building it costs more than the world a small test makes of it.
    /// </summary>
    public static SimulationCatalog Catalog(params SimulationSource[] sources) =>
        sources is [{ Owner: "core.game", BuiltIn: true }] ? CoreGameCatalog.Value
        : sources is [{ Owner: "core.game", BuiltIn: true }, var test] && test.Types is { } types && types.SequenceEqual(Test.Types!) ? WithTest.Value
        : Checked(sources);

    static SimulationCatalog Checked(params SimulationSource[] sources)
    {
        var c = Build(sources);
        Assert.Empty(c.Diagnostics.Errors);
        return c;
    }

    /// <summary>
    /// <see cref="SimulationCatalog.Build"/> as a mod set builds it, with the mods' declared <paramref name="settings"/>.
    /// </summary>
    public static SimulationCatalog Build(IEnumerable<SimulationSource> sources, Sadk.Engine.Mods.ModSettings? settings = null,
        IReadOnlyList<(string Id, string Version)>? matchSet = null, IReadOnlyList<(string Id, string Hash)>? contentHashes = null) =>
        SimulationCatalog.Build(sources.ToList(), settings, matchSet, contentHashes);

    static readonly Lazy<SimulationCatalog> CoreGameCatalog = new(() => Checked(CoreGame));
    static readonly Lazy<SimulationCatalog> WithTest = new(() => Checked(CoreGame, Test));

    /// <summary>
    /// The work behaviour core.game alone gives a building type (<see cref="Core.Game.Work.IWorkBehaviour"/>), for the kernels'
    /// tests without a world.
    /// </summary>
    public static Core.Game.Work.IWorkBehaviour WorkOf(Sadk.Engine.Content.BuildingDef type) =>
        CoreGameCatalog.Value.Named.TryGet<Core.Game.Work.IWorkBehaviour>(Core.Game.Work.WorkBehaviourNames.Registry,
            Core.Game.Work.WorkBehaviourNames.Of(type), out var work) ? work : throw new KeyNotFoundException(type.Name);

    public static SimHostOptions Options(double interval = 0.125) => new() { TickInterval = interval, Fences = true };

    /// <summary>
    /// A log's bytes without its checks and its end's state hash (<see cref="CommandLog.Checksums"/>, <see cref="CommandLog.EndStateHash"/>):
    /// what follows its header then reads the same in the formats before 11, so a test can put an older header before it.
    /// </summary>
    public static byte[] WithoutChecks(CommandLog log, CommandRegistry registry)
    {
        var bare = new CommandLog(log.Setup) { Identity = log.Identity, EndTick = log.EndTick };
        bare.Commands.AddRange(log.Commands);
        using var stream = new MemoryStream();
        bare.Write(stream, registry);
        return stream.ToArray();
    }

    /// <summary>
    /// The options of a host whose simulation thread runs by a clock the test moves (<see cref="ManualClock"/>).
    /// </summary>
    public static SimHostOptions Options(ManualClock clock, double interval = 0.125) => Options(interval) with { Timestamp = clock.Now };

    /// <summary>
    /// A frame of a host whose simulation thread runs by <paramref name="clock"/>: the clock moves on, the thread runs what
    /// is due and serves what was asked (<see cref="SimHost.AwaitIdle"/>), and the main thread takes what arrived.
    /// </summary>
    public static FrameTicks Frame(SimHost host, ManualClock clock, double seconds)
    {
        clock.Advance(seconds);
        host.AwaitIdle();
        return host.Advance(seconds, seconds);
    }

    /// <summary>
    /// A frame without time in which everything asked before is answered and shown: the main thread takes the last frame of
    /// the read model, the simulation thread serves and publishes, the main thread takes that.
    /// </summary>
    public static FrameTicks Settle(SimHost host)
    {
        host.Advance(0, 0);
        host.AwaitIdle();
        return host.Advance(0, 0);
    }

    /// <summary>
    /// Reads the live world of a host whose ticks run on their own thread, on that thread between two ticks (a question,
    /// as the presentation asks one), and waits for the answer: what a test compares the published values with. The world's
    /// records that arrive meanwhile are returned through <paramref name="taken"/>.
    /// </summary>
    public static T OnSimulation<T>(SimHost host, Func<World, T> read, List<TickRecord>? taken = null)
    {
        var ticket = host.Ask(Sadk.Engine.Simulation.ReadModel.WorldQuery.Of(w => read((World)w)));
        host.AwaitIdle();
        var frame = host.Advance(0, 0);
        taken?.AddRange(frame.Records);
        return ticket.Result;
    }

    /// <summary>
    /// core.game and the test types, players 0 and 1, offline.
    /// </summary>
    public static (World World, SimHost Host, OfflineTransport Transport) Offline(MatchSetup? setup = null, double interval = 0.125)
    {
        var catalog = Catalog(CoreGame, Test);
        var world = new World(catalog, setup ?? new MatchSetup { Players = new[] { 0, 1 } });
        var transport = new OfflineTransport(catalog.Commands);
        return (world, new SimHost(world, transport, Options(interval)), transport);
    }

    /// <summary>
    /// <see cref="Offline"/> with a clock the test moves: for a host whose ticks run on their own thread.
    /// </summary>
    public static (World World, SimHost Host, ManualClock Clock) Clocked(MatchSetup? setup = null, double interval = 0.125)
    {
        var catalog = Catalog(CoreGame, Test);
        var world = new World(catalog, setup ?? new MatchSetup { Players = new[] { 0, 1 } });
        var clock = new ManualClock();
        return (world, new SimHost(world, new OfflineTransport(catalog.Commands), Options(clock, interval)), clock);
    }

    public static IEnumerable<SimEvent> Events(IEnumerable<TickRecord> records) => records.SelectMany(r => r.Events.ToArray());
}

/// <summary>
/// A time source a test moves itself (<see cref="SimHostOptions.Timestamp"/>): the simulation thread of a host paces its ticks
/// by it, so a test decides when a tick is due.
/// </summary>
public sealed class ManualClock
{
    long ticks;

    public long Now() => Interlocked.Read(ref ticks);

    public void Advance(double seconds) => Interlocked.Add(ref ticks, (long)Math.Round(seconds * System.Diagnostics.Stopwatch.Frequency));
}

/// <summary>
/// A transport for the tests: boundary commands by net tick, a gate that can be closed, what it was told.
/// </summary>
sealed class ScriptedTransport : ICommandTransport
{
    public Dictionary<int, List<ScheduledCommand>> AtNetTick { get; } = new();
    public Func<NetTickState, bool> Gate { get; set; } = _ => true;
    public List<(int NetTick, int Tick, NetTickCheck Checksum)> Ended { get; } = new();
    public NetTickCheck? Started { get; private set; }

    public void Start(NetTickState state, NetTickCheck checksum) => Started = checksum;
    public void Pump(NetTickState state) { }
    public SubmitResult Submit(int sender, IGameCommand command) => SubmitResult.Dropped("scripted");
    public void TakeGapCommands(NetTickState state, ICollection<ScheduledCommand> into) { }
    public bool CanAdvance(NetTickState state) => Gate(state);

    public void TakeBoundaryCommands(NetTickState state, ICollection<ScheduledCommand> into)
    {
        if (AtNetTick.TryGetValue(state.NetTick, out var list)) foreach (var c in list) into.Add(c);
    }

    public void EndNetTick(NetTickState state, NetTickCheck checksum) => Ended.Add((state.NetTick, state.Tick, checksum));
    public bool Local { get; set; }
    public string? Waiting => "the script";
    public string? Hang => null;
}
