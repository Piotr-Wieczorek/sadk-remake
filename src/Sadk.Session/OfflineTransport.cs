using Sadk.Engine.Simulation;

namespace Sadk.Session;

/// <summary>
/// The offline game's transport (the original's role 0 with <c>DummyNetwork</c>, network-session.md §2.7, §3.3): nothing is
/// sent, the gate never closes, and a submitted command runs at once, between two ticks, with the tick counter of the
/// previous tick, as the original runs it inside the interface call (<c>QueueGameCommand</c> S 00408b10 →
/// <c>DispatchEventLocal</c>, game-commands.md §3.1, §3.2): the driver takes it back right after the submission. The
/// driver's command log keeps each with its tick and order, so a replay runs it at the same place. Its world's setup leaves
/// <see cref="MatchSetup.Network"/> false (role 0).
/// <para>
/// A command is encoded when submitted and decoded when it runs, as a peer's would be: what runs is what a replay or
/// another machine reads, never an object the interface still holds.
/// </para>
/// </summary>
public sealed class OfflineTransport : ICommandTransport
{
    readonly CommandRegistry commands;
    readonly List<(int Sender, byte[] Data)> pending = new();

    public OfflineTransport(CommandRegistry commands) => this.commands = commands;

    /// <summary>
    /// Commands submitted and not yet run.
    /// </summary>
    public int Pending => pending.Count;

    public void Start(NetTickState state, NetTickCheck check) { }

    public void Pump(NetTickState state) { }

    public SubmitResult Submit(int sender, IGameCommand command)
    {
        pending.Add((sender, commands.Encode(command)));
        return SubmitResult.Ok;
    }

    public void TakeGapCommands(NetTickState state, ICollection<ScheduledCommand> into)
    {
        foreach (var (sender, data) in pending) into.Add(new ScheduledCommand(sender, commands.Decode(data)));
        pending.Clear();
    }

    public bool CanAdvance(NetTickState state) => true;

    public void TakeBoundaryCommands(NetTickState state, ICollection<ScheduledCommand> into) { }

    // offline the package of a net tick holds no commands and nobody compares the checksum (the original's is 0 in
    // role 0, logic-core.md §3.6); the driver's log keeps it for replays
    public void EndNetTick(NetTickState state, NetTickCheck check) { }

    public bool Local => true;

    public string? Waiting => null;

    public string? Hang => null;
}
