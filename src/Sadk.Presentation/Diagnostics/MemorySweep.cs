using Godot;
using Sadk.Engine;

namespace Sadk.Presentation.Diagnostics;

/// <summary>
/// The managed heap cleared where a pause does not show: after a change of mode (the main menu, a match, the map editor,
/// a match's loading screen) and at the end of a load, behind its panel (the maintainer, 2026-12-17). What the part of the
/// game just left held, and what a load read on its way (a converted map, textures' pixels, meshes' arrays), is dead by
/// then; collected on the spot it does not cost the player pauses in the first minutes of the part they entered. The
/// collection is a blocking one of every generation, the large objects' heap compacted with it, and the finalizers run in
/// between, which is where Godot's objects that only C# still held (pictures, textures, meshes) are given back.
/// <para>
/// <b>When.</b> A node freed with <c>QueueFree</c> lives until the end of its frame, and the native object of a node
/// keeps its C# object alive, with everything its fields hold. A sweep in the frame of the change would therefore find the
/// old part still alive: <see cref="After"/> asks for one and <see cref="Frame"/>, which the host calls at the start of
/// every frame, runs it <see cref="FramesAfter"/> frames later (a node freed from another node's exit gets its frame too).
/// <see cref="Now"/> is for the code that knows the frame is right (a load's end).
/// </para>
/// Main thread only.
/// </summary>
[ModApi]
public static class MemorySweep
{
    /// <summary>
    /// The frames between <see cref="After"/> and its sweep.
    /// </summary>
    public const int FramesAfter = 2;

    static int framesLeft;
    static string? pending;

    /// <summary>
    /// Asks for a sweep <see cref="FramesAfter"/> frames from now; a second call before it ran moves it back.
    /// </summary>
    /// <param name="what">what happened, for the log's line (<c>the change to core.game.match</c>)</param>
    public static void After(string what)
    {
        pending = what;
        framesLeft = FramesAfter;
    }

    /// <summary>
    /// Drops the sweep <see cref="After"/> asked for that has not run yet, for a caller whose own sweep follows a few frames later
    /// and covers it (a loading screen's at the end of its load, <see cref="Sadk.Presentation.Ui.LoadingScreen"/>).
    /// </summary>
    /// <returns>whether one was pending</returns>
    public static bool Cancel()
    {
        bool was = pending is not null;
        pending = null;
        return was;
    }

    /// <summary>
    /// The host's call at the start of a frame: runs the sweep that is due.
    /// </summary>
    public static void Frame()
    {
        if (pending is null || --framesLeft > 0) return;
        var what = pending;
        pending = null;
        Now(what);
    }

    /// <summary>
    /// Sweeps in this call and logs what it took: <c>memory: swept after &lt;what&gt; in N ms, the heap A to B MB</c>.
    /// </summary>
    /// <param name="what">what happened, for the log's line</param>
    public static void Now(string what)
    {
        pending = null;
        long before = GC.GetTotalMemory(false), start = System.Diagnostics.Stopwatch.GetTimestamp();
        System.Runtime.GCSettings.LargeObjectHeapCompactionMode = System.Runtime.GCLargeObjectHeapCompactionMode.CompactOnce;
        GC.Collect();
        GC.WaitForPendingFinalizers();
        GC.Collect();
        GD.Print($"memory: swept after {what} in {System.Diagnostics.Stopwatch.GetElapsedTime(start).TotalMilliseconds:0} ms, the heap {before / 1048576.0:0} to {GC.GetTotalMemory(false) / 1048576.0:0} MB");
    }
}
