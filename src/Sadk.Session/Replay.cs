using Sadk.Engine.Simulation;

namespace Sadk.Session;

/// <summary>
/// A net tick whose checksum in the replay differs from the log's.
/// </summary>
public readonly record struct ChecksumMismatch(int NetTick, int Tick, uint Logged, uint Replayed);

/// <summary>
/// Feeds a <see cref="CommandLog"/> back into a tick driver: every command at the tick and in the phase it ran, in its
/// order, and compares every net tick's checksum with the logged one. It takes no new commands.
/// </summary>
public sealed class ReplayTransport : ICommandTransport
{
    readonly IReadOnlyList<LoggedCommand> commands;
    readonly Dictionary<int, LoggedChecksum> checksums = new();
    readonly List<ChecksumMismatch> mismatches = new();
    int next;

    public ReplayTransport(CommandLog log)
    {
        commands = log.Commands;
        foreach (var c in log.Checksums) checksums[c.NetTick] = c;
    }

    /// <summary>
    /// The net ticks whose checksums differed, in order.
    /// </summary>
    public IReadOnlyList<ChecksumMismatch> Mismatches => mismatches;

    /// <summary>
    /// Net ticks whose checksum was compared.
    /// </summary>
    public int Compared { get; private set; }

    /// <summary>
    /// Commands of the log not run yet.
    /// </summary>
    public int Remaining => commands.Count - next;

    public void Start(NetTickState state, uint checksum) => Compare(0, state.Tick, checksum);

    public void Pump(NetTickState state) { }

    public SubmitResult Submit(int sender, IGameCommand command) => SubmitResult.Dropped("a replay takes no commands");

    public void TakeGapCommands(NetTickState state, ICollection<ScheduledCommand> into) => Take(state.Tick, CommandPhase.BetweenTicks, into);

    public bool CanAdvance(NetTickState state) => true;

    public void TakeBoundaryCommands(NetTickState state, ICollection<ScheduledCommand> into) => Take(state.Tick, CommandPhase.NetTickBoundary, into);

    public void EndNetTick(NetTickState state, uint checksum) => Compare(state.NetTick, state.Tick, checksum);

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

    void Compare(int netTick, int tick, uint value)
    {
        if (!checksums.TryGetValue(netTick, out var logged)) return;
        Compared++;
        if (logged.Value != value || logged.Tick != tick) mismatches.Add(new ChecksumMismatch(netTick, tick, logged.Value, value));
    }
}

/// <summary>
/// What a replay found: the ticks it ran, the net ticks compared and those that differed, the checksum at its end and the
/// log's, when it has one.
/// </summary>
public sealed record ReplayResult(int EndTick, uint EndChecksum, uint? LoggedEndChecksum, int Compared, IReadOnlyList<ChecksumMismatch> Mismatches, int CommandsLeft)
{
    /// <summary>
    /// Every compared checksum matched, the end matched (when the log has one) and every command ran.
    /// </summary>
    public bool Matches => Mismatches.Count == 0 && (LoggedEndChecksum is null || LoggedEndChecksum == EndChecksum) && CommandsLeft == 0;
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
    public static ReplayResult Run(SimulationCatalog catalog, CommandLog log, SimHostOptions options, int? ticks = null, WorldInputs? inputs = null)
    {
        inputs ??= new WorldInputs();
        if (inputs.MatchSettings is null && inputs.Save is null)
            inputs = inputs with { MatchSettings = log.Identity.MatchSettings ?? Array.Empty<(string, string)>() };
        var world = new World(catalog, log.Setup, inputs);
        var transport = new ReplayTransport(log);
        var host = new SimHost(world, transport, options);
        int n = ticks ?? log.EndTick - world.Tick;
        host.Step(n);
        host.Flush();
        bool atEnd = world.Tick == log.EndTick;
        return new ReplayResult(world.Tick, host.FinishLog().EndChecksum!.Value, atEnd ? log.EndChecksum : null,
                                transport.Compared, transport.Mismatches, atEnd ? transport.Remaining : 0);
    }
}
