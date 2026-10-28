using System.Diagnostics;
using Godot;

namespace Core.Game.Rendering.BuildMode;

/// <summary>
/// The timed parts of the match UI's own per-frame work (the build controller's <c>_Process</c>: the selection, the info box,
/// the cursor's pick and marker; the selection ring's marker that follows a ship), which the tick driver's profile
/// (<c>FrameProfile</c>) does not see because it runs outside the driver's frame. <c>core.game.match?stats=true</c> switches it
/// on with the driver's; a frame whose timed parts reach <see cref="SlowMs"/> is logged as <c>SLOW UI</c> with the parts of
/// 0.5 ms and more, the longest first. Main thread only; without it on a scope is a test and nothing else.
/// </summary>
public static class UiFrameProfile
{
    static Dictionary<string, double>? parts;
    static ulong frame = ulong.MaxValue;

    /// <summary>
    /// Whether the UI's frames are profiled.
    /// </summary>
    public static bool Enabled { get; set; }

    /// <summary>
    /// The sum of a frame's timed parts from which it is logged, in milliseconds.
    /// </summary>
    public const double SlowMs = 4;

    /// <summary>
    /// Times a step under a name until the scope ends.
    /// </summary>
    public static Scope Time(string name)
    {
        if (!Enabled) return default;
        ulong now = Godot.Engine.GetProcessFrames();
        if (now != frame)
        {
            Report();
            frame = now;
            parts = new();
        }
        return new Scope(name);
    }

    // the last frame's parts when they reach SlowMs
    static void Report()
    {
        if (parts is not { Count: > 0 } p) return;
        double total = p.Values.Sum();
        if (total < SlowMs) return;
        var slow = p.Where(x => x.Value >= 0.5).OrderByDescending(x => x.Value).Select(x => $"{x.Key}={x.Value:0.0}ms");
        GD.Print($"SLOW UI {total:0.0}ms {string.Join(' ', slow)}");
    }

    /// <summary>
    /// A timed step; its end adds its milliseconds to its name.
    /// </summary>
    public readonly struct Scope : IDisposable
    {
        readonly string? name;
        readonly long start;

        internal Scope(string name)
        {
            this.name = name;
            start = Stopwatch.GetTimestamp();
        }

        public void Dispose()
        {
            if (name is not null && parts is { } p) p[name] = p.GetValueOrDefault(name) + Stopwatch.GetElapsedTime(start).TotalMilliseconds;
        }
    }
}
