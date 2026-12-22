using System.Buffers;
using System.Collections.Concurrent;
using System.Diagnostics;
using System.Runtime.ExceptionServices;
using System.Runtime.InteropServices;
using Sadk.Engine.Simulation;

namespace Sadk.Session;

/// <summary>
/// The simulation thread's clock as the main thread reads it (docs/remake/sim-boundary.md §4.3): the values of one turn of the
/// thread's loop, with the moment they were taken, so the main thread carries the accumulated time on to its own frame
/// (<see cref="Now"/> plus the real time since <see cref="Timestamp"/> times <see cref="Rate"/>) without asking the thread.
/// </summary>
/// <param name="Tick">the last tick that ran</param>
/// <param name="NextTickTime">when the next tick is due, in simulation seconds</param>
/// <param name="Now">the accumulated simulation seconds at <paramref name="Timestamp"/></param>
/// <param name="Timestamp">the moment of the values, in the host's time source's units (<see cref="SimHostOptions.Timestamp"/>)</param>
/// <param name="Rate">simulation seconds per real second from then on: the time scale, 0 while the game stands (a pause, a
/// hold, the lockstep gate)</param>
/// <param name="TimeScale">the time scale the presentation follows (the session's speed or the local one over it)</param>
/// <param name="GameSpeed">the session's game speed</param>
/// <param name="Stalled">the transport's gate refused the due tick</param>
/// <param name="Hang">the session's hang state</param>
/// <param name="Net">the net tick state after <paramref name="Tick"/></param>
/// <param name="Owed">the due ticks that have not run (above 0 the simulation does not keep up with the speed)</param>
/// <param name="NetTickLength">the session's net tick length</param>
/// <param name="LocalTimeScale">the presentation's local time scale while it holds, else null</param>
/// <param name="Control">the number of the last pause, hold or time scale request the thread has served</param>
public sealed record ClockStamp(int Tick, float NextTickTime, double Now, long Timestamp, double Rate, float TimeScale, int GameSpeed,
    bool Stalled, HangState Hang, NetTickState Net, int Owed, int NetTickLength, float? LocalTimeScale, long Control);

/// <summary>
/// What the hand-over of the records between the simulation thread and the main thread did since the host was made
/// (<see cref="SimHost.Handovers"/>; sim-boundary.md §4.3), for a performance readout: whether a stall of the main thread made the
/// simulation thread keep records back and compact their motion samples, and how much the main thread took at once. Every value
/// but the maxima only grows; a reader takes the difference of two readouts. No part of the simulation.
/// </summary>
/// <param name="Handovers">the turns that handed records over (simulation thread)</param>
/// <param name="KeepBacks">the hand-overs kept back on the simulation's side, behind a full queue
/// (<see cref="SimHostOptions.RecordQueueLimit"/>) or behind others kept back</param>
/// <param name="Thinned">the kept-back records that lost superseded motion samples and were compacted</param>
/// <param name="ThinnedAgain">of those, records compacted before (their samples copied once more)</param>
/// <param name="CompactedArrays">the motion arrays the compaction made (a record with samples left)</param>
/// <param name="SamplesCopied">the motion samples copied into those arrays</param>
/// <param name="PoolRebuilds">the hand-overs whose list of pooled motion arrays was made again without a freed one</param>
/// <param name="Releases">the times the kept-back records followed into the queue at once</param>
/// <param name="ReleasedMost">the most records that followed at once</param>
/// <param name="WaitingMost">the most records that waited in the queue for the main thread</param>
/// <param name="KeptBackMost">the most records kept back at the end of a turn</param>
/// <param name="Takes">the main thread's advances that took records</param>
/// <param name="TakenRecords">the records they took</param>
/// <param name="TakenMost">the most records one advance took</param>
public readonly record struct HandoverCounts(long Handovers, long KeepBacks, long Thinned, long ThinnedAgain, long CompactedArrays,
    long SamplesCopied, long PoolRebuilds, long Releases, long ReleasedMost, long WaitingMost, long KeptBackMost, long Takes,
    long TakenRecords, long TakenMost);

/// <remarks>
/// <para>
/// The simulation on its own clock (docs/remake/sim-boundary.md §4.3; the maintainer's decision 2026-12-17, pattern 3). From
/// <see cref="StartThread"/> to <see cref="StopThread"/> the world is the simulation thread's alone, and that thread paces the
/// ticks itself: every turn of its loop it serves the requests the main thread posted (commands, the pause, the local time
/// scale, a save, the log's end: SimHost.Requests.cs), reads a monotonic clock, feeds the accumulator the real time since the
/// last turn times the time scale (the driver's rules: the frame clamp, the owed time kept up to
/// <see cref="SimHostOptions.MaxFrameSeconds"/>, the lockstep gate's roll-back), runs the gap's commands and one due tick,
/// hands the records over, answers the questions asked and publishes a frame of the read model when one is wanted; then it
/// sleeps until the next tick is due, a request wakes it, or it runs on at once while ticks are due. No value from the main
/// thread paces it: a frame of any length, or none, changes nothing of when a tick runs.
/// </para>
/// <para>
/// The main thread never waits for it. <see cref="Advance"/> takes the records that have arrived (in order, each tick's
/// events whole), applies their grid patches to the mirror, takes the newest published frame and the answers, and works out
/// the shown clock from the stamp that came with the newest records and its own time source, so the interpolation factor
/// moves with simulation time between two ticks and holds at 1 while the next tick is late. The order of the work inside the
/// simulation is the synchronous driver's, and every command is logged with the tick and phase it ran at, so a session's log
/// replays on the synchronous driver to the same checksums at every net tick.
/// </para>
/// <para>
/// A main thread that takes nothing (a stall of seconds, a dragged window) does not hold the thread up, and what waits for
/// it does not grow with the stall's length but for what happened: once <see cref="SimHostOptions.RecordQueueLimit"/> records
/// wait, the newer ones are kept back on the simulation's side, where a motion sample is dropped as soon as a newer record
/// holds one of the same entity (a position at a tick the main thread will never draw; each entity keeps its newest sample, in
/// the record of its tick). No record, event, grid patch or checksum is ever dropped or merged. When the main thread takes
/// records again, everything kept back follows at once.
/// </para>
/// <para>
/// With the fences on (debug builds, tests, <c>guard=true</c>) the world's thread guard
/// (<see cref="Sadk.Engine.Simulation.World.GuardThread"/>) is pinned to the simulation thread for as long as it runs. An
/// exception on the simulation thread ends its loop and is thrown again by the next <see cref="Advance"/>.
/// </para>
/// </remarks>
public sealed partial class SimHost
{
    Thread? simThread;
    volatile bool threaded;
    volatile bool stopping;
    int mainThread;
    volatile Exception? simFailure;
    // wakes the simulation thread from its sleep between two ticks: a request, a question, a frame taken, the stop
    readonly AutoResetEvent wake = new(false);
    readonly Func<long> timestamp;

    /// <summary>
    /// The simulation thread's stack: 16 MiB.
    /// </summary>
    public const int StackBytes = 16 << 20;

    // the longest sleep of the simulation thread in a session with other machines, in milliseconds: the transport is pumped
    // at least this often (a local session's: SimHostOptions.LongestSleepMilliseconds)
    const int NetMs = 2;

    /// <summary>
    /// Whether the ticks run on the simulation thread (<see cref="StartThread"/>).
    /// </summary>
    public bool Threaded => threaded;

    /// <summary>
    /// From now on the ticks run on a thread of their own, on its own clock; the calling thread is the main thread, the only
    /// one that may call the host afterwards, and it reads the world only through what is published to it. Called between
    /// two frames.
    /// </summary>
    public void StartThread()
    {
        if (threaded) return;
        if (advancing) throw new InvalidOperationException("the simulation thread starts between two frames");
        mainThread = Environment.CurrentManagedThreadId;
        stopping = false;
        simFailure = null;
        // what the main thread shows until the first records arrive: the clock as it stands
        frameTimestamp = timestamp();
        stamp = null!;
        stamp = shownStamp = StampNow(frameTimestamp, paused || held);
        shownClock = ClockOf(shownStamp, stamp, now, 0);
        // a stack as large as a game's main thread has (the ticks ran there before; searches and fills may go deep)
        simThread = new Thread(Loop, StackBytes) { IsBackground = true, Name = "simulation" };
        // from here on the main thread reads only what is published to it (sim-boundary.md §4.4): the facade refuses live
        // reads, and with the fences the world itself lets in only the simulation thread
        shownControl.Seal(true, world.Tick, world.Session);
        if (options.Fences) world.GuardThread(simThread.ManagedThreadId);
        threaded = true;
        simThread.Start();
    }

    /// <summary>
    /// Ends the simulation thread after the tick that runs; the host runs its ticks in <see cref="Advance"/> again. Records
    /// that were not taken yet are dropped; the requests still waiting are served.
    /// </summary>
    public void StopThread()
    {
        if (!threaded) return;
        CheckMainThread();
        stopping = true;
        wake.Set();
        simThread!.Join();
        simThread = null;
        threaded = false;
        simFailure = null;
        world.GuardThread(0);
        shownControl.Seal(false, world.Tick, world.Session);
        advancing = false;
        while (arrived.TryDequeue(out var h)) Return(h);
        foreach (var h in backlog) Return(h);
        backlog.Clear();
        newest.Clear();
        foreach (var h in takenNow) Return(h);
        foreach (var h in takenLast) Return(h);
        takenNow.Clear();
        takenLast.Clear();
        long t = timestamp();
        while (motionBack.TryDequeue(out var array)) FreeMotion(array, t);
        Volatile.Write(ref waiting, 0);
        published.Clear();
        // the requests still waiting are served, and the reads are live again: no thread publishes (the match's teardown)
        ServeInbox();
        publication.ServeAsked();
        publication.TakeFrame();
        publication.DropFront();
        shownControl.Show(null);
        // a save still being written is waited for, so whoever asked is told
        var spin = new SpinWait();
        while (savesAsked.Exists(t => !t.IsDone)) spin.SpinOnce();
        PumpSaves();
    }

    void Loop()
    {
        // the thread's time begins when it was started, not when the system first ran it
        long last = frameTimestamp;
        try
        {
            while (!stopping)
            {
                long t = timestamp();
                double real = Math.Max(0, Stopwatch.GetElapsedTime(last, t).TotalSeconds);
                last = t;
                int sleep = Turn(real, t);
                if (stopping) break;
                if (sleep > 0) wake.WaitOne(sleep);
            }
        }
        catch (Exception e)
        {
            simFailure = e;
        }
    }

    // the requests asked to be waited for (AwaitIdle), and the newest of them the thread has met standing idle
    long idleAsked, idleServed;
    long turns;

    /// <summary>
    /// The turns of the simulation thread's loop since the host was made, for a performance readout and the tests: between
    /// two ticks the thread sleeps, so they are a few per tick and one per frame that wakes it; from any thread.
    /// </summary>
    public long Turns => Interlocked.Read(ref turns);

    /// <summary>
    /// One turn of the simulation thread: the requests, the clock, the gap's commands and at most one due tick, the hand-over,
    /// the questions and a publication. Returns how long to sleep, in milliseconds: 0 not at all (a tick is due, or a request
    /// came meanwhile). The sleep ends with the millisecond in which the next tick becomes due, so a tick starts up to a
    /// millisecond late and the thread never spins; the accumulator keeps the rate exact.
    /// </summary>
    int Turn(double real, long t)
    {
        long asked = Interlocked.Read(ref idleAsked);
        Interlocked.Increment(ref turns);
        while (motionBack.TryDequeue(out var array)) FreeMotion(array, t);
        ServeInbox();
        bool stands = paused || held;
        float scale = TimeScaleOver(world.Session.GameSpeed);
        // the pause feeds no simulation time, the hold no time at all (LocalPause; the session does not hang while held)
        BeginBatch(stands ? 0 : real * scale, held ? 0 : real);
        // the game stands at once: the due ticks that have not run do not run on into the pause (the original's frame before
        // the pause had run its due ticks)
        if (stands && nextTickTime <= now) now = Math.BitDecrement((double)nextTickTime);
        RunDue(most: 1);
        advancing = false;
        HandOver(t, stands);
        ServeAndPublish();
        bool due = nextTickTime <= now && !stalled;
        if (due || stopping || Waiting) return 0;
        // nothing is due and nothing waits: whoever waits for that is told (AwaitIdle)
        Volatile.Write(ref idleServed, asked);
        int longest = Math.Max(1, options.LongestSleepMilliseconds);
        if (!transport.Local) longest = Math.Min(longest, NetMs);
        // the game stands (the hang's real time still counts), or the gate refused the tick: until the transport has
        // something new
        if (stands || stalled) return longest;
        double ms = (nextTickTime - now) / TimeScaleOver(world.Session.GameSpeed) * 1000;
        return ms >= longest ? longest : Math.Max(1, (int)Math.Ceiling(ms));
    }

    /// <summary>
    /// Waits until the simulation thread has served every request posted before the call and stands with no tick due by its
    /// clock (tests and tools that step a host whose time source they move themselves, <see cref="SimHostOptions.Timestamp"/>;
    /// with a running clock a tick may be due again at once). Throws what the thread threw.
    /// </summary>
    public void AwaitIdle()
    {
        if (!threaded) return;
        CheckMainThread();
        long want = Interlocked.Increment(ref idleAsked);
        wake.Set();
        var spin = new SpinWait();
        while (Interlocked.Read(ref idleServed) < want)
        {
            ThrowSimFailure();
            if (simThread is not { IsAlive: true }) throw new InvalidOperationException("the simulation thread ended");
            spin.SpinOnce();
        }
    }

    // what the simulation thread threw is thrown again on the main thread, once
    void ThrowSimFailure()
    {
        if (simFailure is not { } failure) return;
        simFailure = null;
        ExceptionDispatchInfo.Capture(failure).Throw();
    }

    // ── the hand-over ────────────────────────────────────────────────────

    // what one turn of the simulation thread hands the main thread: its records, the clock after them, and the pooled
    // buffers the records' motion samples and grid patches live in (returned when their readers are done)
    sealed class Handover(TickRecord[] records, ClockStamp stamp, MotionSample[][] motion, byte[][] grids)
    {
        public readonly TickRecord[] Records = records;
        public readonly ClockStamp Stamp = stamp;
        public MotionSample[][] Motion = motion;
        public readonly byte[][] Grids = grids;
    }

    // the hand-overs the main thread has not taken; the records in them (both threads count)
    readonly ConcurrentQueue<Handover> arrived = new();
    int waiting;
    // how often the main thread has taken records (it counts; the simulation thread compares)
    int takes;
    // the hand-overs kept back on the simulation's side while the queue is full, the take count when the first was kept back,
    // and where each entity's newest motion sample among them lies (simulation thread only)
    readonly List<Handover> backlog = new();
    int backlogTakes;
    readonly Dictionary<long, (Handover In, int Record, int Index)> newest = new();
    readonly HashSet<(Handover In, int Record)> thinned = new();
    // the motion arrays the main thread is done with, on their way back to the free list
    readonly ConcurrentQueue<MotionSample[]> motionBack = new();
    // main thread: the hand-overs this advance took and those of the advance before (their buffers stay valid that long)
    List<Handover> takenNow = new(), takenLast = new();
    readonly List<TickRecord> takenRecords = new();
    // the newest clock of the simulation thread, and the one that came with the newest records the main thread took
    volatile ClockStamp stamp = null!;
    ClockStamp shownStamp = null!;
    long frameTimestamp;
    SimClock shownClock;

    /// <summary>
    /// The records that wait for the main thread with all their motion samples
    /// (<see cref="SimHostOptions.RecordQueueLimit"/>, but for what was kept back and has followed since); from any thread.
    /// </summary>
    public int RecordsWaiting => Volatile.Read(ref waiting);

    /// <summary>
    /// The records kept back on the simulation's side because the main thread took nothing for longer than the queue holds,
    /// and the motion samples they still hold (one per entity at most): the simulation thread's own counts, written at the end
    /// of each of its turns; from any thread.
    /// </summary>
    public (int Records, int MotionSamples) KeptBack => (Volatile.Read(ref keptRecords), Volatile.Read(ref keptSamples));

    int keptRecords, keptSamples;

    /// <summary>
    /// What the hand-over did since the host was made (<see cref="HandoverCounts"/>), for a performance readout: the simulation
    /// thread's counts and the main thread's, each written by its own thread only and read here one by one, so two of them may
    /// be a turn apart. They are no part of the simulation: not hashed, not saved, in no record.
    /// </summary>
    public HandoverCounts Handovers => new(
        Volatile.Read(ref counts.Handovers), Volatile.Read(ref counts.KeepBacks), Volatile.Read(ref counts.Thinned),
        Volatile.Read(ref counts.ThinnedAgain), Volatile.Read(ref counts.CompactedArrays), Volatile.Read(ref counts.SamplesCopied),
        Volatile.Read(ref counts.PoolRebuilds), Volatile.Read(ref counts.Releases), Volatile.Read(ref counts.ReleasedMost),
        Volatile.Read(ref counts.WaitingMost), Volatile.Read(ref counts.KeptBackMost),
        Volatile.Read(ref takeCounts.Takes), Volatile.Read(ref takeCounts.Records), Volatile.Read(ref takeCounts.Most));

    // the simulation thread's counts of the hand-over (HandoverCounts)
    struct SimCounts
    {
        public long Handovers, KeepBacks, Thinned, ThinnedAgain, CompactedArrays, SamplesCopied, PoolRebuilds, Releases, ReleasedMost,
            WaitingMost, KeptBackMost;
    }

    // the main thread's counts of its takes (HandoverCounts)
    struct TakeCounts
    {
        public long Takes, Records, Most;
    }

    SimCounts counts;
    TakeCounts takeCounts;

    // a count of the owning thread, raised and published for the readers on other threads
    static void Raise(ref long count, long by = 1) => Volatile.Write(ref count, count + by);

    static void RaiseTo(ref long most, long value)
    {
        if (value > most) Volatile.Write(ref most, value);
    }

    ClockStamp StampNow(long t, bool stands)
    {
        float scale = TimeScaleOver(world.Session.GameSpeed);
        double rate = stands || stalled ? 0 : scale;
        // the last stamp still tells this moment: nothing but the time changed, and the time went on at the stamp's rate,
        // which is how the main thread carries it on (most turns between two ticks)
        if (stamp is { } last && last.Tick == world.Tick && last.NextTickTime == nextTickTime && last.Rate == rate && last.TimeScale == scale
            && last.GameSpeed == world.Session.GameSpeed && last.Stalled == stalled && last.Owed == LiveOwed && last.Control == controlServed
            && last.NetTickLength == world.Session.NetTickLength && last.LocalTimeScale == localTimeScale && last.Net == State && last.Hang == LiveHang
            && Math.Abs(last.Now + Math.Max(0, Stopwatch.GetElapsedTime(last.Timestamp, t).TotalSeconds) * last.Rate - now) < 1e-6)
            return last;
        return new ClockStamp(world.Tick, nextTickTime, now, t, rate, scale, world.Session.GameSpeed, stalled,
            LiveHang, State, LiveOwed, world.Session.NetTickLength, localTimeScale, controlServed);
    }

    // the turn's records to the main thread's queue, or behind the ones kept back; the clock after them
    void HandOver(long t, bool stands)
    {
        DropLocalTimeScaleOnSpeedChange(published);
        var s = StampNow(t, stands);
        if (published.Count > 0)
        {
            var h = new Handover(published.ToArray(), s, TakeMotion(), patcher.TakeRented());
            published.Clear();
            Raise(ref counts.Handovers);
            if (backlog.Count == 0 && Volatile.Read(ref waiting) < options.RecordQueueLimit) Send(h);
            else KeepBack(h, t);
        }
        // the main thread has taken records since the first was kept back: all of them follow, in order
        if (backlog.Count > 0 && Volatile.Read(ref takes) != backlogTakes)
        {
            long released = 0;
            foreach (var h in backlog)
            {
                released += h.Records.Length;
                Send(h);
            }
            backlog.Clear();
            newest.Clear();
            Raise(ref counts.Releases);
            RaiseTo(ref counts.ReleasedMost, released);
        }
        Volatile.Write(ref keptRecords, backlog.Count == 0 ? 0 : backlog.Sum(static h => h.Records.Length));
        Volatile.Write(ref keptSamples, newest.Count);
        RaiseTo(ref counts.KeptBackMost, keptRecords);
        TrimMotion(t);
        stamp = s;
    }

    void Send(Handover h)
    {
        RaiseTo(ref counts.WaitingMost, Interlocked.Add(ref waiting, h.Records.Length));
        arrived.Enqueue(h);
    }

    // a hand-over waits on the simulation's side: every motion sample of an entity that an older kept-back record holds is
    // superseded (a position at a tick nobody will draw) and goes; a sample without a newer one stays in its record (an
    // animal that stopped, a settler that went in). The records that lost samples keep the rest in an array of their own and
    // give their pooled one back at once, so what is kept back holds one sample per entity at most.
    void KeepBack(Handover h, long t)
    {
        Raise(ref counts.KeepBacks);
        if (backlog.Count == 0) backlogTakes = Volatile.Read(ref takes);
        backlog.Add(h);
        thinned.Clear();
        for (int r = 0; r < h.Records.Length; r++)
        {
            var samples = h.Records[r].Motion.Span;
            for (int i = 0; i < samples.Length; i++)
            {
                long id = samples[i].Id.Value;
                if (newest.TryGetValue(id, out var old))
                {
                    MemoryMarshal.TryGetArray(old.In.Records[old.Record].Motion, out ArraySegment<MotionSample> at);
                    at.Array![at.Offset + old.Index] = at.Array[at.Offset + old.Index] with { Id = EntityId.None };
                    thinned.Add((old.In, old.Record));
                }
                newest[id] = (h, r, i);
            }
        }
        foreach (var (kept, r) in thinned)
        {
            var record = kept.Records[r];
            var samples = record.Motion.Span;
            int left = 0;
            foreach (var m in samples)
                if (m.Id.IsValid) left++;
            var own = left == 0 ? Array.Empty<MotionSample>() : new MotionSample[left];
            Raise(ref counts.Thinned);
            if (left > 0)
            {
                Raise(ref counts.CompactedArrays);
                Raise(ref counts.SamplesCopied, left);
            }
            int n = 0;
            foreach (var m in samples)
            {
                if (!m.Id.IsValid) continue;
                own[n] = m;
                newest[m.Id.Value] = (kept, r, n++);
            }
            // the record's pooled array is free again (a record of an own array has none among the hand-over's)
            bool again = true;
            if (MemoryMarshal.TryGetArray(record.Motion, out ArraySegment<MotionSample> pooled) && pooled.Array is { } array)
            {
                int index = Array.IndexOf(kept.Motion, array);
                if (index >= 0)
                {
                    again = false;
                    if (kept.Motion.Length > 1) Raise(ref counts.PoolRebuilds);
                    var remaining = kept.Motion.Length == 1 ? Array.Empty<MotionSample[]>() : new MotionSample[kept.Motion.Length - 1][];
                    kept.Motion.AsSpan(0, index).CopyTo(remaining);
                    kept.Motion.AsSpan(index + 1).CopyTo(remaining.AsSpan(index));
                    kept.Motion = remaining;
                    FreeMotion(array, t);
                }
            }
            // a record thinned before holds an own array already: its samples were copied once more
            if (again) Raise(ref counts.ThinnedAgain);
            record.Motion = own;
        }
    }

    // a frame of the main thread: the records that have arrived, the clock that came with the newest of them carried on to
    // this frame, the read model's newest frame and the answers. It waits for nothing.
    FrameTicks AdvanceThreaded(double realSeconds)
    {
        CheckMainThread();
        ThrowSimFailure();
        // the buffers of the advance before the last are free again (the records' lifetime: the frame that receives them and
        // the next one)
        foreach (var h in takenLast) Return(h);
        takenLast.Clear();
        (takenLast, takenNow) = (takenNow, takenLast);
        takenRecords.Clear();
        // the frame and the answers first, then the records: the simulation thread hands a turn's records over before it
        // answers and publishes, so what an answer knows of, the records taken with it or before have told (but for records
        // kept back behind a full queue)
        TakeFrame();
        int ticks = 0;
        while (arrived.TryDequeue(out var h))
        {
            Interlocked.Add(ref waiting, -h.Records.Length);
            takenNow.Add(h);
            shownStamp = h.Stamp;
            foreach (var r in h.Records)
            {
                takenRecords.Add(r);
                if (!r.BetweenTicks) ticks++;
            }
        }
        // the main thread takes again: what was kept back follows (the simulation thread compares the count)
        Interlocked.Increment(ref takes);
        if (takenRecords.Count > 0)
        {
            Raise(ref takeCounts.Takes);
            Raise(ref takeCounts.Records, takenRecords.Count);
            RaiseTo(ref takeCounts.Most, takenRecords.Count);
        }
        for (int i = 0; i < takenRecords.Count; i++) takenRecords[i].MoreFollow = i < takenRecords.Count - 1;
        MirrorRecords(takenRecords);
        PumpSaves();
        var live = stamp;
        double before = shownClock.Now;
        frameTimestamp = timestamp();
        shownClock = ClockOf(shownStamp, live, before, realSeconds > 0 ? realSeconds : 0);
        shownControl.ShowTick(shownClock.Tick, live.GameSpeed, live.NetTickLength);
        // the thread publishes for the next frame, and what it kept back follows
        wake.Set();
        // Each handover owns its record array. Only a frame combining turns needs another array.
        var records = takenNow.Count == 1 ? takenNow[0].Records : takenRecords.ToArray();
        return new FrameTicks(records, ticks, live.Stalled, live.Owed);
    }

    // the clock the main thread shows: the tick of the newest records it took, with the accumulated time carried on from the
    // simulation thread's newest report of that tick to the frame's own moment, never past the time the next tick is due
    // (the interpolation factor holds at 1 while the next tick is late or its records have not been taken)
    SimClock ClockOf(ClockStamp taken, ClockStamp live, double before, double realSeconds)
    {
        var basis = live.Tick == taken.Tick ? live : taken;
        double elapsed = Math.Max(0, Stopwatch.GetElapsedTime(basis.Timestamp, frameTimestamp).TotalSeconds);
        // newer ticks ran whose records have not been taken: the shown tick's interval is over
        double shownNow = live.Tick == taken.Tick ? Math.Min(basis.Now + elapsed * basis.Rate, basis.NextTickTime) : basis.NextTickTime;
        return new SimClock(basis.Tick, options.TickInterval, basis.NextTickTime, shownNow, Math.Max(0, shownNow - before), realSeconds,
            live.TimeScale, live.GameSpeed, live.Stalled, live.Hang);
    }

    // a hand-over's buffers back to their pools: the grid patches' to the shared pool, the motion arrays to the simulation
    // thread's free list
    void Return(Handover h)
    {
        foreach (var b in h.Grids) ArrayPool<byte>.Shared.Return(b);
        foreach (var m in h.Motion) motionBack.Enqueue(m);
    }

    void CheckMainThread()
    {
        if (Environment.CurrentManagedThreadId != mainThread)
            throw new InvalidOperationException($"the host was called on thread {Environment.CurrentManagedThreadId}; with the ticks on their own thread only the main thread {mainThread} calls it (sim-boundary.md §4.3)");
    }
}
