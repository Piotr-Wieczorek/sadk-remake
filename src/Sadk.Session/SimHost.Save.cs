using Sadk.Engine.Simulation;

namespace Sadk.Session;

/// <summary>
/// A save asked of the thread that holds the world (<see cref="SimHost.RequestSave"/>; docs/remake/sim-boundary.md §9). It has two
/// phases: the capture, by that thread between two ticks (the world written into <see cref="Bytes"/> with the driver's
/// timing), and, for a save into a file, the writing of the file on a worker thread; the main thread is told when both are
/// done (the request's continuation, run by the host's next <see cref="SimHost.Advance"/>).
/// </summary>
[Sadk.Engine.ModApi(Since = "0.4")]
public sealed class SaveTicket : HostRequest
{
    readonly IMessageArchive? messages;
    readonly int? gate;
    volatile bool captured, done;
    volatile Exception? error;

    internal SaveTicket(string? path, IMessageArchive? messages, int? gate, Action<SaveTicket>? then)
    {
        Path = path;
        this.messages = messages;
        this.gate = gate;
        Then = then;
    }

    /// <summary>
    /// The file the save is written to; null for a save that is only captured.
    /// </summary>
    public string? Path { get; }

    internal Action<SaveTicket>? Then { get; }

    /// <summary>
    /// Whether the world was captured (<see cref="Bytes"/>, <see cref="Tick"/> and <see cref="Net"/> are valid), or failed to be.
    /// </summary>
    public bool IsCaptured => captured;

    /// <summary>
    /// Whether the save is complete: captured and, with a <see cref="Path"/>, written; or failed (<see cref="Error"/>).
    /// </summary>
    public bool IsDone => done;

    /// <summary>
    /// What went wrong, in the capture or in the writing; null when nothing did.
    /// </summary>
    public Exception? Error => error;

    /// <summary>
    /// The tick the world stood after when it was captured.
    /// </summary>
    public int Tick { get; private set; }

    /// <summary>
    /// The net tick state at the capture.
    /// </summary>
    public NetTickState Net { get; private set; }

    /// <summary>
    /// The save's plaintext (<see cref="World.Save(LogicClock, IMessageArchive)"/>); null until captured or when the capture failed.
    /// </summary>
    public byte[]? Bytes { get; private set; }

    internal override void Serve(SimHost host) => Capture(host, inline: !host.Threaded);

    // phase one, by the thread that holds the world between two ticks; phase two on a worker (inline: on this thread)
    void Capture(SimHost host, bool inline)
    {
        try
        {
            (Tick, Net, Bytes) = host.CaptureSave(messages);
        }
        catch (Exception e)
        {
            error = e;
        }
        // a save every machine takes after the same tick: the ticks go on once the world is captured
        if (gate is { } tick) host.SaveTaken(tick);
        captured = true;
        if (Path is null || error is not null) done = true;
        else if (inline) Write();
        else Task.Run(Write);
    }

    void Write()
    {
        try
        {
            SaveGame.WriteFile(Path!, Bytes!);
        }
        catch (Exception e)
        {
            error = e;
        }
        done = true;
    }
}

/// <remarks>
/// Saves (docs/remake/sim-boundary.md §9). The world is captured between two ticks by the thread that holds it; with the ticks
/// on a thread of their own a save is a request (<see cref="RequestSave"/>) with two phases, the capture on that thread and
/// the writing of the file on a worker, so neither a frame nor a tick waits for the disk.
/// </remarks>
public sealed partial class SimHost
{
    /// <summary>
    /// The world as a save, between two ticks (docs/remake/sim-boundary.md §9: never mid-tick): the plaintext of
    /// <see cref="World.Save(LogicClock, IMessageArchive)"/> with the driver's timing as the logic record's floats (the last frame's scaled
    /// delta, the time the next tick is due, the accumulated time; logic-core.md §3.1). Refused while an advance, step or flush
    /// runs. Saving changes nothing; commands that were submitted but have not run yet are not in the save (as in the
    /// original, save-format.md §7). <paramref name="messages"/>: the presentation's message lists (sim-boundary.md §7), none
    /// for a run without a presentation.
    /// <para>
    /// With the ticks on a thread of their own this call waits for that thread's capture (<see cref="RequestSave"/>; at most
    /// the tick that runs, then the capture itself): for tools and tests. The game asks with <see cref="RequestSave"/> and is
    /// told.
    /// </para>
    /// </summary>
    public byte[] Save(IMessageArchive? messages = null)
    {
        if (!threaded) return CaptureSave(messages).Bytes;
        var ticket = RequestSave(null, messages);
        AwaitService(() => ticket.IsCaptured);
        if (ticket.Error is { } error) System.Runtime.ExceptionServices.ExceptionDispatchInfo.Capture(error).Throw();
        return ticket.Bytes!;
    }

    /// <summary>
    /// <see cref="Save"/> into a save file (<see cref="SaveGame.WriteFile"/>: the original's container, keyed by the file's name).
    /// </summary>
    public void SaveFile(string path, IMessageArchive? messages = null) => SaveGame.WriteFile(path, Save(messages));

    /// <summary>
    /// Asks for a save without waiting for it (docs/remake/sim-boundary.md §9). The thread that holds the world captures it at
    /// its next service point, between two ticks (phase one: <see cref="SaveTicket.Bytes"/>, with the tick and the net tick
    /// state of the capture); with a <paramref name="path"/> a worker thread then writes the file (phase two); then
    /// <paramref name="then"/> is called on the main thread, by the next <see cref="Advance"/> (failed or not:
    /// <see cref="SaveTicket.Error"/>). Without the simulation thread all of it happens inside this call.
    /// </summary>
    /// <param name="path">the save file, null for a save that is only captured (a resync's)</param>
    /// <param name="messages">the presentation's message lists; they are copied here, on the calling thread, so the capture
    /// reads no state of the main thread's</param>
    /// <param name="then">called on the main thread when the save is complete or has failed</param>
    /// <param name="gate">the tick of a save every machine takes after the same tick (<see cref="SaveDue"/>): the capture
    /// lets the ticks go on (<see cref="SaveTaken"/>)</param>
    public SaveTicket RequestSave(string? path, IMessageArchive? messages = null, Action<SaveTicket>? then = null, int? gate = null)
    {
        var ticket = new SaveTicket(path, threaded && messages is not null ? new MessageSnapshot(messages) : messages, gate, then);
        if (threaded) savesAsked.Add(ticket);
        PostRequest(ticket);
        if (!threaded) then?.Invoke(ticket);
        return ticket;
    }

    // the saves asked for whose end the main thread has not been told
    readonly List<SaveTicket> savesAsked = new();

    // the main thread's frame: the saves that are complete are told
    void PumpSaves()
    {
        for (int i = 0; i < savesAsked.Count; i++)
        {
            var ticket = savesAsked[i];
            if (!ticket.IsDone) continue;
            savesAsked.RemoveAt(i--);
            ticket.Then?.Invoke(ticket);
        }
    }

    // phase one, by the thread that holds the world, between two ticks
    internal (int Tick, NetTickState Net, byte[] Bytes) CaptureSave(IMessageArchive? messages)
    {
        if (advancing) throw new InvalidOperationException("a save is written between two ticks, not while the driver advances");
        return (world.Tick, State, world.Save(CurrentLogicClock, messages));
    }

    // the message lists as they stood when the save was asked for
    sealed class MessageSnapshot : IMessageArchive
    {
        readonly IReadOnlyList<SavedMessage>?[] lists = new IReadOnlyList<SavedMessage>?[MatchSetup.SlotCount];

        public MessageSnapshot(IMessageArchive source)
        {
            for (int p = 0; p < lists.Length; p++) lists[p] = source.MessagesOf(p)?.ToArray();
        }

        public IReadOnlyList<SavedMessage>? MessagesOf(int player) => player >= 0 && player < lists.Length ? lists[player] : null;
    }

    /// <summary>
    /// The driver's timing as the original's logic system keeps it (<c>NLogic::System</c> +0x74, +0x78, +0x7c), in float32 as
    /// the save stores it. <c>nextTickTime</c> is simulation state: the catapult reads it (<c>GameSystem+0x78</c>,
    /// <c>MilitarySystem.NextTickTime</c>) as the world's start value plus the f32 tick interval added once per tick in
    /// float32, as the original's loop adds it after each tick (logic-core.md §3.1); the driver keeps that sum, so a loaded
    /// world's catapults read the same times. The frame delta and the accumulated time only decide when the next tick fires
    /// in real time.
    /// <para>
    /// The accumulated time is saved below the next tick time, as the original's loop always leaves it between two ticks
    /// (S 00527070 returns once <c>accumulatedTime &lt; nextTickTime</c>): the driver's double can lie within half a float32
    /// step below the next tick time and would round onto it, and the load rule (<c>World.LoadLogic</c>, the accumulated
    /// time set to the next tick time − 0.01) would then change the loaded world's clock, so a re-save would differ.
    /// </para>
    /// </summary>
    public LogicClock CurrentLogicClock
    {
        get
        {
            float accumulated = (float)now;
            if (!(accumulated < nextTickTime)) accumulated = MathF.BitDecrement(nextTickTime);
            return new((float)simDelta, nextTickTime, accumulated);
        }
    }

    int saveEvery, savedAt = int.MinValue;
    volatile int saveDue = -1;

    /// <summary>
    /// The interval in ticks of a save every machine of a network match writes after the same tick (docs/remake/multiplayer.md §9,
    /// the autosave of network matches): after each tick that is a multiple of it the driver stops before the next tick, as the
    /// lockstep's gate stops it, until the save of that tick is taken (<see cref="SaveDue"/>, then <see cref="RequestSave"/> with
    /// that tick as its gate, or <see cref="SaveTaken"/>); not right
    /// after the world was built (tick 0) or loaded (a save loaded at such a tick was taken there). 0: none. Set before the ticks run on
    /// their own thread.
    /// </summary>
    public int SaveEvery
    {
        get => saveEvery;
        set => saveEvery = Math.Max(0, value);
    }

    /// <summary>
    /// The tick whose save the driver waits for (<see cref="SaveEvery"/>), null while it waits for none. The world stands after that
    /// tick until <see cref="SaveTaken"/>; safe from any thread.
    /// </summary>
    public int? SaveDue => saveDue is >= 0 and var t ? t : null;

    /// <summary>
    /// The save of <paramref name="tick"/> (<see cref="SaveDue"/>) was taken: the ticks go on. By the thread that holds the
    /// world (a save asked with the tick as its gate calls it when the world is captured).
    /// </summary>
    public void SaveTaken(int tick)
    {
        if (saveDue != tick) return;
        savedAt = tick;
        saveDue = -1;
    }

    // the save gate before the next tick: the world stands after a multiple of the interval whose save is not taken yet
    bool HoldsForSave()
    {
        if (saveEvery <= 0) return false;
        int tick = world.Tick;
        if (tick <= 0 || tick == world.BuiltTick || tick % saveEvery != 0 || tick == savedAt) return false;
        saveDue = tick;
        return true;
    }
}
