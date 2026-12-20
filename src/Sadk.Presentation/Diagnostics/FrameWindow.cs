namespace Sadk.Presentation.Diagnostics;

/// <summary>
/// The statistics' window over the frames (core.game's <c>MapViewStats</c>, the <c>STATS</c> line; docs/development.md "Game"): a
/// settling time after the start whose frames count nowhere, then windows of a fixed length of real time, each with its frame
/// count, its longest frame, the collector's pause inside that frame and the window's longest pause of any frame. The longest
/// frame and the longest pause may be two different frames; only the pause inside the longest frame says whether that frame
/// was the collector's. Without Godot, so it is tested on its own.
/// </summary>
public sealed class FrameWindow
{
    readonly double settle, length;
    double clock, window;

    /// <param name="settleSeconds">the real time from the start whose frames count nowhere</param>
    /// <param name="windowSeconds">the real time a window lasts</param>
    public FrameWindow(double settleSeconds, double windowSeconds)
    {
        settle = settleSeconds;
        length = windowSeconds;
    }

    /// <summary>
    /// The real seconds since the start, the settling time included.
    /// </summary>
    public double Clock => clock;

    /// <summary>
    /// The real seconds the current window holds.
    /// </summary>
    public double Seconds => window;

    /// <summary>
    /// The frames the current window holds.
    /// </summary>
    public int Frames { get; private set; }

    /// <summary>
    /// The longest frame of the current window, in milliseconds.
    /// </summary>
    public double WorstFrameMs { get; private set; }

    /// <summary>
    /// The collector's pause inside the longest frame of the current window, in milliseconds.
    /// </summary>
    public double WorstFrameGcMs { get; private set; }

    /// <summary>
    /// The collector's longest pause in one frame of the current window, in milliseconds.
    /// </summary>
    public double WorstGcMs { get; private set; }

    /// <summary>
    /// Whether the start's settling time still runs (true before the first frame too).
    /// </summary>
    public bool Settling => clock < settle;

    /// <summary>
    /// A frame: its real length in seconds and the collector's pause time since the frame before, in milliseconds. Returns
    /// whether it counted (false while the start settles); <see cref="Full"/> then says whether the window is complete.
    /// </summary>
    public bool Add(double realSeconds, double gcMs)
    {
        clock += realSeconds;
        if (clock < settle) return false;
        WorstGcMs = Math.Max(WorstGcMs, gcMs);
        double ms = realSeconds * 1000;
        if (ms > WorstFrameMs)
        {
            WorstFrameMs = ms;
            WorstFrameGcMs = gcMs;
        }
        Frames++;
        window += realSeconds;
        return true;
    }

    /// <summary>
    /// The current window holds its length of real time: report it, then <see cref="Reset"/>.
    /// </summary>
    public bool Full => window >= length;

    /// <summary>
    /// A new window begins (the clock goes on).
    /// </summary>
    public void Reset()
    {
        window = 0;
        Frames = 0;
        WorstFrameMs = WorstFrameGcMs = WorstGcMs = 0;
    }
}
