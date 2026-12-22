using Sadk.Engine.Simulation;

namespace Sadk.Session;

/// <summary>
/// A net tick whose check in the replay differs from the log's (<see cref="NetTickCheck"/>), with what differs, named
/// (<see cref="NetTickCheck.Difference"/>: the random generator, the id counter, or the part in turn by its name).
/// </summary>
public readonly record struct ChecksumMismatch(int NetTick, int Tick, NetTickCheck Logged, NetTickCheck Replayed, string Difference)
{
    public override string ToString() => $"net tick {NetTick} (tick {Tick}): {Difference}";
}

/// <summary>
/// Feeds a <see cref="CommandLog"/> back into a tick driver: every command at the tick and in the phase it ran, in its
/// order, and compares every net tick's check with the logged one. It takes no new commands.
/// </summary>
public sealed class ReplayTransport : ICommandTransport
{
    readonly List<LoggedCommand> commands;
    readonly Dictionary<int, LoggedChecksum> checksums = new();
    readonly List<ChecksumMismatch> mismatches = new();
    int next;

    public ReplayTransport(CommandLog log)
    {
        commands = log.Commands;
        foreach (var c in log.Checksums) checksums[c.NetTick] = c;
    }

    /// <summary>
    /// The names of the check's parts (<see cref="World.CheckParts"/>), for the mismatches' text; null: by their numbers.
    /// </summary>
    public IReadOnlyList<string>? Parts { get; set; }

    /// <summary>
    /// The net ticks whose checks differed, in order.
    /// </summary>
    public IReadOnlyList<ChecksumMismatch> Mismatches => mismatches;

    /// <summary>
    /// Net ticks whose check was compared.
    /// </summary>
    public int Compared { get; private set; }

    /// <summary>
    /// Commands of the log not run yet.
    /// </summary>
    public int Remaining => commands.Count - next;

    public void Start(NetTickState state, NetTickCheck check) => Compare(0, state.Tick, check);

    public void Pump(NetTickState state) { }

    public SubmitResult Submit(int sender, IGameCommand command) => SubmitResult.Dropped("a replay takes no commands");

    public void TakeGapCommands(NetTickState state, ICollection<ScheduledCommand> into) => Take(state.Tick, CommandPhase.BetweenTicks, into);

    public bool CanAdvance(NetTickState state) => true;

    public void TakeBoundaryCommands(NetTickState state, ICollection<ScheduledCommand> into) => Take(state.Tick, CommandPhase.NetTickBoundary, into);

    public void EndNetTick(NetTickState state, NetTickCheck check) => Compare(state.NetTick, state.Tick, check);

    public bool Local => true;

    public string? Waiting => null;

    public string? Hang => null;

    void Take(int tick, CommandPhase phase, ICollection<ScheduledCommand> into)
    {
        while (next < commands.Count)
        {
            var c = commands[next];
            if (c.Tick < tick || (c.Tick == tick && c.Phase == CommandPhase.NetTickBoundary && phase == CommandPhase.BetweenTicks))
                throw new InvalidDataException($"the log's command {next} ({c.Command.GetType().Name}, {c.Phase} at tick {c.Tick}) was not reached in order; the replay is at tick {tick}");
            if (c.Tick != tick || c.Phase != phase) return;
            into.Add(new ScheduledCommand(c.Sender, c.Command));
            next++;
        }
    }

    void Compare(int netTick, int tick, NetTickCheck value)
    {
        if (!checksums.TryGetValue(netTick, out var logged)) return;
        Compared++;
        if (logged.Value == value && logged.Tick == tick) return;
        string what = logged.Tick != tick ? $"the log's net tick began at tick {logged.Tick}, the replay's at {tick}" : logged.Value.Difference(value, Parts)!;
        mismatches.Add(new ChecksumMismatch(netTick, tick, logged.Value, value, what));
    }
}

/// <summary>
/// What a replay found: the ticks it ran, the net ticks compared and those that differed, the state hash at its end and the
/// log's, when it has one.
/// </summary>
public sealed record ReplayResult(int EndTick, uint EndStateHash, uint? LoggedEndStateHash, int Compared, IReadOnlyList<ChecksumMismatch> Mismatches, int CommandsLeft)
{
    /// <summary>
    /// Every compared check matched, the end matched (when the log has one) and every command ran.
    /// </summary>
    public bool Matches => Mismatches.Count == 0 && (LoggedEndStateHash is null || LoggedEndStateHash == EndStateHash) && CommandsLeft == 0;

    /// <summary>
    /// The replay proved something: a check or the end was compared (false for a log of a format before
    /// <see cref="CommandLog.FirstCheckedFormat"/>, whose checksums this build does not compute).
    /// </summary>
    public bool Proven => Compared > 0 || LoggedEndStateHash is not null;
}

/// <summary>
/// Runs a world again from a command log (sim-boundary.md §2: the simulation is a function of initial state and command
/// stream): the same setup, then the logged commands at their ticks.
/// </summary>
public static class Replay
{
    /// <summary>
    /// Builds the log's world from <c>catalog</c> (and, for a world from a map, the registry and the map the log's setup
    /// names) and runs <c>ticks</c> ticks (by default as many as the logged session ran), then the commands that ran after
    /// its last tick. The world starts with the match settings the log records (<see cref="MatchIdentity.MatchSettings"/>; a log
    /// of before them with each one's default) unless <c>inputs</c> name others.
    /// </summary>
    /// <exception cref="InvalidOperationException">The log begins from a loaded world (<see cref="CommandLog.StartTick"/>) and
    /// <c>inputs</c> carry no save.</exception>
    public static ReplayResult Run(SimulationCatalog catalog, CommandLog log, SimHostOptions options, int? ticks = null, WorldInputs? inputs = null)
    {
        inputs ??= new WorldInputs();
        if (log.StartTick > 0 && inputs.Save is null)
            throw new InvalidOperationException($"the log begins at tick {log.StartTick} from a loaded world (a continued match or a resync): its replay needs the save of that tick");
        // a world from a save takes the save's map part, as a load does (World.Load)
        if (inputs.Save is { } save && inputs.Map is null) inputs = inputs with { Map = save.Map };
        if (inputs.MatchSettings is null && inputs.Save is null)
            inputs = inputs with { MatchSettings = log.Identity.MatchSettings ?? Array.Empty<(string, string)>() };
        var world = new World(catalog, log.Setup, inputs);
        var transport = new ReplayTransport(log) { Parts = world.CheckParts };
        using var host = new SimHost(world, transport, options);
        int n = ticks ?? log.EndTick - world.Tick;
        host.Step(n);
        host.Flush();
        bool atEnd = world.Tick == log.EndTick;
        return new ReplayResult(world.Tick, host.FinishLog().EndStateHash!.Value, atEnd ? log.EndStateHash : null,
                                transport.Compared, transport.Mismatches, atEnd ? transport.Remaining : 0);
    }
}
