using System.Diagnostics;
using Godot;

namespace Core.Game.Rendering.BuildMode;

/// <summary>
/// The timed parts of the match UI's own per-frame work (the build controller's <c>_Process</c>: the selection, the info box,
/// the cursor's pick and marker; the selection ring's marker that follows a ship), which the tick driver's profile
/// (<c>FrameProfile</c>) does not see because it runs outside the driver's frame. <c>core.game.match?stats=true</c> switches it
/// on with the driver's; a frame whose timed parts reach <see cref="SlowMs"/> is logged as <c>SLOW UI</c> with the parts of
/// 0.5 ms and more, the longest first. Main thread only; without it on a scope is a test and nothing else. The parts are one
/// dictionary emptied for every frame, so the profile makes no garbage of its own in a frame that is not logged.
/// </summary>
public static class UiFrameProfile
{
    static readonly Dictionary<string, double> parts = new();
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
        // the performance display's watch takes the part as well, whether the UI's own profile is on or not
        var watched = Sadk.Presentation.Simulation.FrameProfile.Time(name);
        if (!Enabled) return new Scope(null, watched);
        ulong now = Godot.Engine.GetProcessFrames();
        if (now != frame)
        {
            Report();
            frame = now;
            parts.Clear();
        }
        return new Scope(name, watched);
    }

    // the last frame's parts when they reach SlowMs
    static void Report()
    {
        if (parts.Count == 0) return;
        double total = 0;
        foreach (var part in parts) total += part.Value;
        if (total < SlowMs) return;
        var slow = parts.Where(x => x.Value >= 0.5).OrderByDescending(x => x.Value).Select(x => $"{x.Key}={x.Value:0.0}ms");
        GD.Print($"SLOW UI {total:0.0}ms {string.Join(' ', slow)}");
    }

    /// <summary>
    /// A timed step; its end adds its milliseconds to its name.
    /// </summary>
    public readonly struct Scope : IDisposable
    {
        readonly string? name;
        readonly long start;
        readonly Sadk.Presentation.Simulation.FrameProfile.Scope watched;

        internal Scope(string? name, Sadk.Presentation.Simulation.FrameProfile.Scope watched)
        {
            this.name = name;
            this.watched = watched;
            start = name is null ? 0 : Stopwatch.GetTimestamp();
        }

        public void Dispose()
        {
            if (name is not null && parts is { } p) p[name] = p.GetValueOrDefault(name) + Stopwatch.GetElapsedTime(start).TotalMilliseconds;
            watched.Dispose();
        }
    }
}
