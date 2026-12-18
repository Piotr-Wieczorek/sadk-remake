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
/// </remarks>
public sealed partial class SimHost
{
    // the arrays free for a tick, those of the records the current advance publishes, those of the last advance's records
    readonly List<MotionSample[]> motionFree = new();
    List<MotionSample[]> motionNow = new(), motionLast = new();

    /// <summary>
    /// The tick's motion samples (<see cref="motion"/>) copied into an array of the host's, as the record's samples.
    /// </summary>
    ReadOnlyMemory<MotionSample> MotionOfTick()
    {
        int n = motion.Count;
        if (n == 0) return default;
        MotionSample[]? array = null;
        for (int i = motionFree.Count - 1; i >= 0; i--)
            if (motionFree[i].Length >= n)
            {
                array = motionFree[i];
                motionFree.RemoveAt(i);
                break;
            }
        // none large enough: a new one, with the sample list's headroom
        array ??= new MotionSample[motion.Capacity];
        motion.CopyTo(array);
        motionNow.Add(array);
        return new ReadOnlyMemory<MotionSample>(array, 0, n);
    }

    // the most ticks an advance of the current stretch ran, and the advances the stretch has left
    int motionPeak, motionStretch;

    /// <summary>
    /// How many advances a stretch lasts: the free list is as long as the stretch's largest advance, then measured anew.
    /// </summary>
    const int MotionStretch = 256;

    /// <summary>
    /// At the start of an advance: the arrays of the advance before the last are free again. The free list keeps as many
    /// arrays as the largest of the recent advances took (<see cref="MotionStretch"/> of them): at a high game speed the
    /// ticks an advance runs vary from frame to frame, and a list cut to the last advance's count made every larger one
    /// allocate anew. The rest go to the garbage collector.
    /// </summary>
    void RecycleMotion()
    {
        motionFree.AddRange(motionLast);
        motionLast.Clear();
        (motionLast, motionNow) = (motionNow, motionLast);
        if (motionStretch-- <= 0)
        {
            motionStretch = MotionStretch;
            motionPeak = 0;
        }
        motionPeak = Math.Max(motionPeak, motionLast.Count);
        int keep = Math.Max(motionPeak, 1);
        if (motionFree.Count > keep)
        {
            // keep the largest: they fit every tick the smaller ones fit
            motionFree.Sort(static (a, b) => a.Length.CompareTo(b.Length));
            motionFree.RemoveRange(0, motionFree.Count - keep);
        }
    }

    // the arrays of the records made since the last call: they go with the records' hand-over (the simulation thread)
    MotionSample[][] TakeMotion()
    {
        if (motionNow.Count == 0) return Array.Empty<MotionSample[]>();
        var taken = motionNow.ToArray();
        motionNow.Clear();
        return taken;
    }

    // an array is free again (the simulation thread): the free list keeps as many as records may wait with their samples,
    // which is as many as can be out at once but for the main thread's two frames; the rest go to the garbage collector
    void FreeMotion(MotionSample[] array)
    {
        if (motionFree.Count < options.RecordQueueLimit) motionFree.Add(array);
    }
}
