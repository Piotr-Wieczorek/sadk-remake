using System.Diagnostics;

namespace Sadk.Presentation.Simulation;

/// <summary>
/// The timed parts of a frame (renderer.md §20): a step wrapped in <see cref="Time(string)"/> has its milliseconds summed
/// under that name for the frame. Two readers take them: the tick driver's profile (<see cref="SimDriver.Profile"/>), which
/// logs a slow frame of its own share with its parts, and the performance display, which watches every frame while it is
/// shown (<see cref="Watch"/>) and names the parts of the slowest update. With neither a scope is a test and nothing else.
/// Main thread only.
/// <code><![CDATA[
/// using (FrameProfile.Time(layer, "MapChanged")) layer.MapChanged(changes);
/// ]]></code>
/// </summary>
public static class FrameProfile
{
    static Dictionary<string, double>? parts;
    // the watched frame's parts (the same dictionary every frame), the sum of the scopes that lie in no other scope, and
    // how many scopes are open
    static Dictionary<string, double>? watched;
    static double watchedOuter;
    static int depth;
    static readonly Dictionary<(Type, string), string> names = new();

    /// <summary>
    /// A frame is being timed, for the tick driver's profile or the performance display.
    /// </summary>
    public static bool On => parts is not null || watched is not null;

    /// <summary>
    /// Times a step under a name until the scope ends.
    /// </summary>
    public static Scope Time(string name) => new(On ? name : null);

    /// <summary>
    /// Times a step under its owner's type name and a word; the name is made once per type and word, and only while a frame
    /// is timed.
    /// </summary>
    public static Scope Time(object owner, string what) => new(On ? NameOf(owner.GetType(), what) : null);

    /// <summary>
    /// Adds <paramref name="ticks"/> (<see cref="Stopwatch"/> ticks the caller measured) to a part, as a scope of that length
    /// would: for a step that runs many times a frame between other steps (a consumer's work per event of a record), which a
    /// scope per run would time at the cost of a dictionary write each. Nothing while no frame is timed.
    /// </summary>
    public static void Add(string name, long ticks)
    {
        if (!On) return;
        double ms = ticks * 1000.0 / Stopwatch.Frequency;
        if (parts is { } p) p[name] = p.GetValueOrDefault(name) + ms;
        if (watched is { } w)
        {
            w[name] = w.GetValueOrDefault(name) + ms;
            if (depth == 0) watchedOuter += ms;
        }
    }

    static string NameOf(Type type, string what)
    {
        if (!names.TryGetValue((type, what), out var name)) names[(type, what)] = name = $"{type.Name}.{what}";
        return name;
    }

    // the profiled frame's parts, one dictionary for every frame: what End returns is read before the next Begin
    static readonly Dictionary<string, double> frameParts = new();

    internal static void Begin()
    {
        frameParts.Clear();
        parts = frameParts;
    }

    /// <summary>
    /// The profiled frame's parts, valid until the next <see cref="Begin"/>; null when no frame was begun.
    /// </summary>
    internal static Dictionary<string, double>? End()
    {
        var p = parts;
        parts = null;
        return p;
    }

    /// <summary>
    /// Switches the watch of every frame on or off (the performance display while it is shown).
    /// </summary>
    internal static void Watch(bool on)
    {
        watched = on ? watched ?? new() : null;
        watchedOuter = 0;
    }

    /// <summary>
    /// A watched frame's updates begin: its parts start empty.
    /// </summary>
    internal static void WatchFrame()
    {
        watched?.Clear();
        watchedOuter = 0;
    }

    /// <summary>
    /// The watched frame's parts so far, by name (a part holds the parts timed inside it), or null without a watch.
    /// </summary>
    internal static Dictionary<string, double>? Watched => watched;

    /// <summary>
    /// The milliseconds of the watched frame's parts that lie in no other part: what of the frame has a name.
    /// </summary>
    internal static double WatchedOuter => watchedOuter;

    /// <summary>
    /// A timed step; its end adds its milliseconds to its name.
    /// </summary>
    public readonly struct Scope : IDisposable
    {
        readonly string? name;
        readonly long start;
        readonly bool outer;

        internal Scope(string? name)
        {
            this.name = name;
            if (name is null) return;
            start = Stopwatch.GetTimestamp();
            outer = depth++ == 0;
        }

        public void Dispose()
        {
            if (name is null) return;
            depth = Math.Max(0, depth - 1);
            double ms = Stopwatch.GetElapsedTime(start).TotalMilliseconds;
            if (parts is { } p) p[name] = p.GetValueOrDefault(name) + ms;
            if (watched is { } w)
            {
                w[name] = w.GetValueOrDefault(name) + ms;
                if (outer) watchedOuter += ms;
            }
        }
    }
}
