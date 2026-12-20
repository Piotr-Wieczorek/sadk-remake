using Sadk.Engine.Simulation;

namespace Sadk.Session;

/// <remarks>
/// <para>
/// The motion samples of the published records (<see cref="TickRecord.Motion"/>) live in arrays of the host's own, which go
/// round instead of a new array per tick. The rule: a record's samples stay valid through the frame that receives the record
/// and the next frame (headless: the <see cref="Step"/> or <see cref="Flush"/> that returns it and the next one); the ticks
/// after that reuse their array. The presentation applies a frame's records in the frame that receives them, so it reads
/// them in time; whoever keeps samples longer copies them.
/// </para>
/// <para>
/// Only the thread that holds the world touches the free list (sim-boundary.md §4.3): a tick takes an array
/// (<see cref="MotionOfTick"/>), and the start of an advance (<see cref="RecycleMotion"/>) hands back those of the advance
/// before the last. An array is as large as the largest tick it served: a tick with more samples than any free array takes a
/// new one.
/// </para>
/// <para>
/// With the ticks on a thread of their own the arrays travel with their records (<see cref="TakeMotion"/>, the hand-over of
/// SimHost.Thread.cs): the main thread sends them back through a queue when the frame after the one that took the records
/// begins, and the simulation thread puts them on the free list at the start of its next turn (<see cref="FreeMotion"/>).
/// </para>
/// <para>
/// The free list is a stack: an array comes back on top, and a tick takes the topmost that fits, so the arrays at the bottom
/// are those the ticks have needed least recently. An array that has lain there for
/// <see cref="SimHostOptions.MotionKeepSeconds"/> of the host's time without a tick taking it goes to the garbage collector
/// (<see cref="TrimMotion"/>). So the free list holds what the ticks used within that time: the larger frames of a high
/// game speed and a frame held up by the collector come back within it and find their arrays, and a steady match allocates
/// none; after the main thread stood still (up to <see cref="SimHostOptions.RecordQueueLimit"/> records wait with their
/// samples) the arrays its waiting records held go once that time has passed without a need for them. Counted in turns
/// instead of time, the measure forgot a frame that came back every second or two at speed 20 and made its arrays again.
/// </para>
/// </remarks>
public sealed partial class SimHost
{
    // the arrays free for a tick with the moment each came back (the host's time source), oldest first; those of the records the
    // current advance publishes; those of the last advance's records
    readonly List<(MotionSample[] Array, long Since)> motionFree = new();
    List<MotionSample[]> motionNow = new(), motionLast = new();
    // the arrays given to records and not yet back, and the arrays made since the host was made (a readout)
    int motionOut;
    long motionMade;

    /// <summary>
    /// The tick's motion samples (<see cref="motion"/>) copied into an array of the host's, as the record's samples.
    /// </summary>
    ReadOnlyMemory<MotionSample> MotionOfTick()
    {
        int n = motion.Count;
        if (n == 0) return default;
        MotionSample[]? array = null;
        // the most recently freed that fits: the stack's bottom stays the least recently needed
        for (int i = motionFree.Count - 1; i >= 0; i--)
            if (motionFree[i].Array.Length >= n)
            {
                array = motionFree[i].Array;
                motionFree.RemoveAt(i);
                break;
            }
        if (array is null)
        {
            // none large enough: a new one, with the sample list's headroom
            array = new MotionSample[motion.Capacity];
            motionMade++;
        }
        motion.CopyTo(array);
        motionNow.Add(array);
        motionOut++;
        return new ReadOnlyMemory<MotionSample>(array, 0, n);
    }

    /// <summary>
    /// At the start of an advance: the arrays of the advance before the last are free again, and those no tick has taken
    /// for <see cref="SimHostOptions.MotionKeepSeconds"/> go.
    /// </summary>
    void RecycleMotion()
    {
        long t = timestamp();
        motionOut -= motionLast.Count;
        foreach (var array in motionLast) motionFree.Add((array, t));
        motionLast.Clear();
        (motionLast, motionNow) = (motionNow, motionLast);
        TrimMotion(t);
    }

    // the arrays of the records made since the last call: they go with the records' hand-over (the simulation thread)
    MotionSample[][] TakeMotion()
    {
        if (motionNow.Count == 0) return Array.Empty<MotionSample[]>();
        var taken = motionNow.ToArray();
        motionNow.Clear();
        return taken;
    }

    // an array is free again (the simulation thread), at the moment t of the host's time source: on top of the stack
    void FreeMotion(MotionSample[] array, long t)
    {
        motionOut--;
        motionFree.Add((array, t));
    }

    /// <summary>
    /// The arrays at the bottom of the free list that no tick has taken for <see cref="SimHostOptions.MotionKeepSeconds"/>
    /// before <paramref name="t"/> go to the garbage collector (the advance's start, the end of the simulation thread's turn).
    /// </summary>
    void TrimMotion(long t)
    {
        long before = t - (long)(options.MotionKeepSeconds * System.Diagnostics.Stopwatch.Frequency);
        int stale = 0;
        while (stale < motionFree.Count && motionFree[stale].Since < before) stale++;
        if (stale > 0) motionFree.RemoveRange(0, stale);
    }

    /// <summary>
    /// The motion arrays on the host's free list, the arrays its records hold that are not yet back, the samples the free
    /// arrays have room for, and the arrays the host has made since it was made (sim-boundary.md §4.3): a readout of the
    /// pool's size, read while the simulation thread is idle (<see cref="AwaitIdle"/>) or without it.
    /// </summary>
    public (int Free, int Out, long FreeSamples, long Made) MotionPool
    {
        get
        {
            long samples = 0;
            foreach (var (array, _) in motionFree) samples += array.Length;
            return (motionFree.Count, motionOut, samples, motionMade);
        }
    }
}
