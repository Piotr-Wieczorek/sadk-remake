using Sadk.Engine.Simulation;

namespace Sadk.Session;

/// <summary>
/// The net tick counters the driver keeps (logic-core.md §2.9, §3.2), as its transport sees them.
/// </summary>
/// <param name="Tick">the world's tick: the last executed one between ticks, the running one inside a tick</param>
/// <param name="NetTick">the running net tick (the original's manager +0x2c), 0 at the start</param>
/// <param name="SubTick">logic ticks done inside the running net tick (+0x40)</param>
/// <param name="TicksPerNetTick">logic ticks per net tick, <c>S = netTickLength × gameSpeed</c> (+0x34)</param>
[Sadk.Engine.ModApi(Since = "0.4")]
public readonly record struct NetTickState(int Tick, int NetTick, int SubTick, int TicksPerNetTick)
{
    /// <summary>
    /// The next logic tick closes the running net tick (it is its <c>S</c>-th).
    /// </summary>
    public bool NextTickClosesNetTick => SubTick + 1 >= TicksPerNetTick;
}

/// <summary>
/// A command with the player index that sent it (-1: the session itself).
/// </summary>
[Sadk.Engine.ModApi(Since = "0.4")]
public readonly record struct ScheduledCommand(int Sender, IGameCommand Command);

/// <summary>
/// What became of a submitted command: queued for execution, or dropped with the reason (while the session hangs,
/// game-commands.md §3.1; by a transport that takes no commands).
/// </summary>
[Sadk.Engine.ModApi(Since = "0.4")]
public readonly record struct SubmitResult(bool Queued, string? Reason)
{
    public static SubmitResult Ok => new(true, null);
    public static SubmitResult Dropped(string reason) => new(false, reason);
    public override string ToString() => Queued ? "queued" : $"dropped ({Reason})";
}

/// <summary>
/// The seam between the tick driver and the way commands travel (docs/remake/sim-boundary.md §4.1, §7): the original's
/// <c>NComm_Manager</c> with its transport, reduced to what the driver needs. The driver keeps the clock, the tick counter
/// and the net tick counters, and asks the transport, in this order:
/// <list type="number">
/// <item><see cref="Start"/> once, with the check of the world as built (net tick 0);</item>
/// <item>per frame <see cref="Pump"/>, then <see cref="TakeGapCommands"/> for the commands to run before the next tick; the
/// same right after every <see cref="Submit"/> outside a frame's advance (offline commands run at once);</item>
/// <item>per due tick <see cref="CanAdvance"/> (the lockstep gate; a refusal stalls the clock);</item>
/// <item>on the tick that closes a net tick, right after the tick counter: <see cref="TakeBoundaryCommands"/>, executed
/// before the tick's systems; then, with the net tick raised and its check taken, <see cref="EndNetTick"/>.</item>
/// </list>
/// <para>
/// <see cref="OfflineTransport"/> is the original's offline game (role 0, <c>DummyNetwork</c>): commands run between two
/// ticks, the gate never closes. The lockstep transport (<see cref="Net.NetSession"/>) implements the same members with the original's protocol
/// (network-session.md §3.7) without any change to the driver or its callers: <see cref="Submit"/> appends to the
/// outgoing package of the running net tick; <see cref="Pump"/> takes the received packages (the host merges the players'
/// blocks in arrival order); <see cref="CanAdvance"/> is <c>CanAdvanceTick</c> (the host needs every occupied slot's block of
/// <c>N−1</c>, everyone the merged package of <c>N−2</c>); <see cref="TakeBoundaryCommands"/> decodes the merged package of
/// <c>N−2</c> (its check events go to the transport's checksum log, a net tick length change comes out as the engine's
/// <c>SetNetTickLength</c> command); <see cref="EndNetTick"/> distributes, hands in the own package, starts the next one with
/// the check and compares the checks that came in. The world it drives is built from a setup with
/// <see cref="MatchSetup.Network"/> set (the original's role 1..4), which the lockstep transport fills in when it builds the
/// setup from the session; the simulation reads the mode from there, never from the transport, so a replay of a network match
/// (a local transport) keeps it.
/// </para>
/// </summary>
[Sadk.Engine.ModApi(Since = "0.4")]
public interface ICommandTransport
{
    /// <summary>
    /// The session begins; <c>check</c> is the world's as built, the one of net tick 0 (<see cref="World.ComputeNetTickCheck"/>).
    /// </summary>
    void Start(NetTickState state, NetTickCheck check);

    /// <summary>
    /// Once per frame before any tick: what arrived.
    /// </summary>
    void Pump(NetTickState state);

    /// <summary>
    /// A command of a local player; the driver has checked that the session does not hang.
    /// </summary>
    SubmitResult Submit(int sender, IGameCommand command);

    /// <summary>
    /// The commands to execute now, between two ticks (<c>state.Tick</c> is the last executed tick).
    /// </summary>
    void TakeGapCommands(NetTickState state, ICollection<ScheduledCommand> into);

    /// <summary>
    /// Whether the next logic tick may run.
    /// </summary>
    bool CanAdvance(NetTickState state);

    /// <summary>
    /// The tick <c>state.Tick</c> closes net tick <c>state.NetTick</c>: the commands to execute at its start.
    /// </summary>
    void TakeBoundaryCommands(NetTickState state, ICollection<ScheduledCommand> into);

    /// <summary>
    /// The boundary is done: <c>state.NetTick</c> is the new net tick, <c>check</c> the world's check of it
    /// (<see cref="World.ComputeNetTickCheck"/>) after the boundary's commands, before the tick's systems.
    /// </summary>
    void EndNetTick(NetTickState state, NetTickCheck check);

    /// <summary>
    /// The session has no other machines (the original's network role 0: offline, and a replay): a pause and the offline
    /// cheats are allowed (<c>TogglePause</c> S 005da400 does nothing in roles 1..4).
    /// </summary>
    bool Local { get; }

    /// <summary>
    /// What the transport waits for while it refuses ticks (<c>player 2's package of net tick 17</c>), else null.
    /// </summary>
    string? Waiting { get; }

    /// <summary>
    /// A reason of the transport's own why the session hangs now (a reconnect, a lost connection), else null.
    /// </summary>
    string? Hang { get; }
}
