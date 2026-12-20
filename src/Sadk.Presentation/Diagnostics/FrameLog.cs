using System.Diagnostics;
using System.Globalization;
using System.Text;

namespace Sadk.Presentation.Diagnostics;

/// <summary>
/// One frame of the per-frame record (<see cref="FrameLog"/>): numbers only, taken at one point of the main thread's frame, so
/// the time between two samples and what the collector paused between them belong to the same interval.
/// </summary>
public struct FrameSample
{
    /// <summary>The sample's moment, <see cref="Stopwatch.GetTimestamp"/> (the clock the runtime's event traces use).</summary>
    public long Timestamp;
    /// <summary>Godot's process frame.</summary>
    public ulong ProcessFrame;
    /// <summary>The frame's real length as the presentation clock took it, in milliseconds.</summary>
    public float RealMs;
    /// <summary>The collector's pause time since the sample before, in milliseconds (<see cref="GC.GetTotalPauseDuration"/>).</summary>
    public float GcMs;
    /// <summary>The collections since the sample before, per generation.</summary>
    public int Gen0, Gen1, Gen2;
    /// <summary>The bytes the whole process allocated since the sample before (<see cref="GC.GetTotalAllocatedBytes"/>).</summary>
    public long Allocated;
    /// <summary>The main thread's time compiling methods since the sample before, in milliseconds.</summary>
    public float JitMs;
    /// <summary>The last drawing's length (Godot's frame signals), in milliseconds.</summary>
    public float DrawingMs;
    /// <summary>The process frame of the driver's measurement this sample carries; -1 none (outside a match).</summary>
    public long DriverFrame;
    /// <summary>The driver's hand-over in that frame (<c>SimDriver.LastFrame</c>).</summary>
    public int WaitingBefore, KeptBackBefore, Records, Ticks, Owed;
    /// <summary>The driver's advance and its consumers, in milliseconds.</summary>
    public float AdvanceMs, ConsumersMs;
    /// <summary>The host's hand-over counts since the sample before (<c>SimHost.Handovers</c>).</summary>
    public int KeepBacks, Thinned, ThinnedAgain, CompactedArrays, Releases;
    /// <summary>The motion samples the compaction copied since the sample before.</summary>
    public long SamplesCopied;
    /// <summary>The bytes the main thread allocated since the sample before (<see cref="GC.GetAllocatedBytesForCurrentThread"/>,
    /// exact: the frame's own garbage, without the simulation's and the workers').</summary>
    public long MainAllocated;
}

/// <summary>
/// The per-frame record of the statistics (<c>--frame-log=&lt;file&gt;</c> with <c>--stats</c> or <c>stats=true</c>;
/// docs/development.md "Game"): every frame of a match one <see cref="FrameSample"/> into a ring of a fixed size made at the
/// start, which makes no strings and prints nothing in the frame; a writer thread of its own writes the samples as comma-separated
/// lines when the main thread says a window is over (<see cref="Flush"/>) and at the end (<see cref="Dispose()"/>), so neither a
/// frame nor the quit waits for the file. A ring the writer has not caught up with before it wraps loses its oldest samples,
/// and the file says how many.
/// </summary>
public sealed class FrameLog : IDisposable
{
    /// <summary>
    /// The samples the ring holds: about four minutes at 60 frames a second; the writer empties it every window.
    /// </summary>
    public const int Capacity = 16384;

    /// <summary>
    /// The file's first line: the columns. <c>interval_ms</c> is the time since the sample before (the first: 0).
    /// </summary>
    public const string Header = "seq,process_frame,timestamp,interval_ms,real_ms,gc_ms,gen0,gen1,gen2,alloc_kb,jit_ms,drawing_ms,"
        + "driver_frame,waiting_before,kept_back_before,records,ticks,owed,advance_ms,consumers_ms,"
        + "keep_backs,thinned,thinned_again,compacted_arrays,samples_copied,releases,main_alloc_b";

    readonly FrameSample[] ring = new FrameSample[Capacity];
    readonly string path;
    readonly Thread writer;
    readonly AutoResetEvent wake = new(false);
    long added;                 // samples added (main thread)
    long flushed;               // samples the main thread has released to the writer
    volatile bool ending;

    /// <param name="path">the file, made anew</param>
    public FrameLog(string path)
    {
        this.path = path;
        Directory.CreateDirectory(Path.GetDirectoryName(Path.GetFullPath(path))!);
        writer = new Thread(Write) { IsBackground = true, Name = "frame log" };
        writer.Start();
    }

    /// <summary>
    /// The samples added so far.
    /// </summary>
    public long Count => added;

    /// <summary>
    /// A frame's sample (the main thread).
    /// </summary>
    public void Add(in FrameSample sample) => ring[added++ % Capacity] = sample;

    /// <summary>
    /// The samples so far go to the file (the main thread, after a window).
    /// </summary>
    public void Flush()
    {
        Volatile.Write(ref flushed, added);
        wake.Set();
    }

    /// <summary>
    /// The rest goes to the file; waits for the writer at most <paramref name="milliseconds"/>.
    /// </summary>
    public void Dispose(int milliseconds)
    {
        if (ending) return;
        Flush();
        ending = true;
        wake.Set();
        writer.Join(milliseconds);
    }

    /// <inheritdoc cref="Dispose(int)"/>
    public void Dispose() => Dispose(2000);

    /// <summary>
    /// Why the file could not be written, else null (read after <see cref="Dispose(int)"/>).
    /// </summary>
    public string? Failure { get; private set; }

    void Write()
    {
        try
        {
            WriteAll();
        }
        catch (Exception e) when (e is IOException or UnauthorizedAccessException)
        {
            Failure = $"{path}: {e.Message}";
        }
    }

    void WriteAll()
    {
        var c = CultureInfo.InvariantCulture;
        using var file = new StreamWriter(path, false, new UTF8Encoding(false), 1 << 16);
        file.WriteLine(Header);
        var line = new StringBuilder(256);
        long written = 0, before = 0;
        while (true)
        {
            bool last = ending;
            long upTo = Volatile.Read(ref flushed);
            if (upTo - written > Capacity)
            {
                // the main thread has wrapped the ring over samples not yet written
                file.WriteLine(string.Create(c, $"# {upTo - Capacity - written} samples lost"));
                written = upTo - Capacity;
                before = 0;
            }
            for (; written < upTo; written++)
            {
                var s = ring[written % Capacity];
                double interval = before == 0 ? 0 : Stopwatch.GetElapsedTime(before, s.Timestamp).TotalMilliseconds;
                before = s.Timestamp;
                line.Clear();
                line.Append(c, $"{written},{s.ProcessFrame},{s.Timestamp},{interval:0.###},{s.RealMs:0.###},{s.GcMs:0.###},{s.Gen0},{s.Gen1},{s.Gen2},");
                line.Append(c, $"{s.Allocated / 1024.0:0.#},{s.JitMs:0.###},{s.DrawingMs:0.###},{s.DriverFrame},{s.WaitingBefore},{s.KeptBackBefore},");
                line.Append(c, $"{s.Records},{s.Ticks},{s.Owed},{s.AdvanceMs:0.###},{s.ConsumersMs:0.###},");
                line.Append(c, $"{s.KeepBacks},{s.Thinned},{s.ThinnedAgain},{s.CompactedArrays},{s.SamplesCopied},{s.Releases},{s.MainAllocated}");
                file.WriteLine(line);
            }
            file.Flush();
            if (last) return;
            wake.WaitOne();
        }
    }
}
