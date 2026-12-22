using Sadk.Engine.Simulation;
using Sadk.Engine.Simulation.ReadModel;

namespace Sadk.Session;

/// <summary>
/// What one tick published (docs/remake/sim-boundary.md §4.1, §5.2): its events in emission order and, on a net tick
/// boundary, the world's check of the net tick (<see cref="NetTickCheck"/>). Immutable once published (the motion samples for a limited time, <see cref="Motion"/>); the presentation applies the records of a frame in order
/// (sim-boundary.md §4.2 step 3). The commands executed between two ticks (offline, as the original executes them inside
/// the interface call) publish a record of their own with <see cref="BetweenTicks"/> set, so their feedback shows even when
/// no tick runs in that frame.
/// </summary>
public sealed class TickRecord
{
    public TickRecord(int tick, bool betweenTicks, ReadOnlyMemory<SimEvent> events, NetTickCheck? checksum, int netTick,
        ReadOnlyMemory<MotionSample> motion = default)
    {
        Motion = motion;
        Tick = tick;
        BetweenTicks = betweenTicks;
        Events = events;
        Checksum = checksum;
        NetTick = netTick;
    }

    /// <summary>
    /// The tick that ran; for <see cref="BetweenTicks"/>, the tick after which the commands ran.
    /// </summary>
    public int Tick { get; }

    /// <summary>
    /// The record holds the events of commands executed between <c>Tick</c> and the next tick, not a tick.
    /// </summary>
    public bool BetweenTicks { get; }

    /// <summary>
    /// The events in emission order: the commands of the tick first, then the systems in their order. An event's
    /// <c>(tick, seq)</c> is the record's tick and its index here.
    /// </summary>
    public ReadOnlyMemory<SimEvent> Events { get; }

    /// <summary>
    /// The world's check taken at this tick's net tick boundary (after its commands, before its systems,
    /// <see cref="World.ComputeNetTickCheck"/>), else null.
    /// </summary>
    public NetTickCheck? Checksum { get; }

    /// <summary>
    /// The motion samples at the end of the tick (sim-boundary.md §6.2): the entities that moved or changed, from the
    /// <see cref="IMotionSource"/> systems in tick order. Empty for a record of commands between ticks. Valid through the frame
    /// that receives the record and the next one: the host then reuses the samples' array for a later tick (SimHost.Motion.cs),
    /// so a consumer that keeps samples longer copies them.
    /// </summary>
    public ReadOnlyMemory<MotionSample> Motion { get; internal set; }

    /// <summary>
    /// The changed values of the published grids (sim-boundary.md §4.4, <see cref="GridPatcher"/>), one patch per
    /// <see cref="MapChanged"/> of a published grid among <see cref="Events"/>, in their order; empty unless the host makes them
    /// (<see cref="SimHost.GridPatches"/>). Valid as long as <see cref="Motion"/>.
    /// </summary>
    public ReadOnlyMemory<GridPatch> Grids { get; init; }

    /// <summary>
    /// The net tick that was running when the record was made (the new one, when this tick began it).
    /// </summary>
    public int NetTick { get; }

    /// <summary>
    /// More records of the same advance follow this one (set when the advance hands its records over; false for the last one
    /// and for a record made outside a host). The presentation does the work it does once per frame, not per tick, with the last
    /// record (sim-boundary.md §4.2): every record's events still reach it, in order.
    /// </summary>
    public bool MoreFollow { get; internal set; }

    public override string ToString() =>
        $"{(BetweenTicks ? "after tick" : "tick")} {Tick}: {Events.Length} events{(Checksum is { } c ? $", net tick {NetTick} check {c}" : "")}";
}

/// <summary>
/// The outcome of one advance: the records published, in order, how many logic ticks ran, whether the transport refused a
/// due tick, and how many due ticks were owed when the records were taken (a drawing ended before them, SimHost.Thread.cs;
/// they run in the next drawing). What a match's frame consumers get (<c>MatchEvents.OnFrame</c>).
/// </summary>
[Sadk.Engine.ModApi(Since = "0.4")]
public readonly record struct FrameTicks(IReadOnlyList<TickRecord> Records, int Ticks, bool Stalled, int Owed = 0)
{
    public static FrameTicks Empty => new(Array.Empty<TickRecord>(), 0, false);
}
