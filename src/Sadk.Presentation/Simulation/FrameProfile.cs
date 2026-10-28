using System.Diagnostics;

namespace Sadk.Presentation.Simulation;

/// <summary>
/// The timed parts of a frame while the tick driver profiles it (<see cref="SimDriver.Profile"/>, renderer.md §20): a
/// consumer wraps a step in <see cref="Time(string)"/> and its milliseconds are summed under that name for the frame. Without
/// a profile a scope is a test and nothing else. Main thread only.
/// <code><![CDATA[
/// using (FrameProfile.Time(layer, "MapChanged")) layer.MapChanged(changes);
/// ]]></code>
/// </summary>
public static class FrameProfile
{
    static Dictionary<string, double>? parts;

    /// <summary>
    /// A frame is being profiled.
    /// </summary>
    public static bool On => parts is not null;

    /// <summary>
    /// Times a step under a name until the scope ends.
    /// </summary>
    public static Scope Time(string name) => new(parts is null ? null : name);

    /// <summary>
    /// Times a step under its owner's type name and a word; the name is made only while profiling.
    /// </summary>
    public static Scope Time(object owner, string what) => new(parts is null ? null : $"{owner.GetType().Name}.{what}");

    internal static void Begin() => parts = new();

    internal static Dictionary<string, double>? End()
    {
        var p = parts;
        parts = null;
        return p;
    }

    /// <summary>
    /// A timed step; its end adds its milliseconds to its name.
    /// </summary>
    public readonly struct Scope : IDisposable
    {
        readonly string? name;
        readonly long start;

        internal Scope(string? name)
        {
            this.name = name;
            start = name is null ? 0 : Stopwatch.GetTimestamp();
        }

        public void Dispose()
        {
            if (name is not null && parts is { } p) p[name] = p.GetValueOrDefault(name) + Stopwatch.GetElapsedTime(start).TotalMilliseconds;
        }
    }
}
