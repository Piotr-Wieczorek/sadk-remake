using System.Diagnostics;
using Godot;
using Sadk.Presentation.Rendering;
using Sadk.Session;

namespace Sadk.Presentation.Simulation;

/// <summary>
/// The tick driver's node (docs/remake/sim-boundary.md §4.1, §4.2): every frame it advances its host with Godot's process
/// step, which <c>Engine.TimeScale</c> scales (so the game speed is the time scale), and the real step of the presentation
/// clock; then it hands the frame's tick records to its consumers in order (<see cref="Published"/>), and sets the time
/// scale from the simulation's game speed when the speed command changed it. Nothing else sets the time scale of a match.
/// <para>
/// It keeps running while the scene tree is paused (an offline pause, <c>SceneTree.Paused</c>, which stops Godot's
/// animations, particles and timers of the world): it then feeds the host no simulation seconds and the real ones, as the
/// original's frame loop goes on with a speed scale of 0 (<see cref="LocalPause"/>). So no tick becomes due, commands
/// still run at once, and the session hangs after 2 s of real time and drops them, as the original's does
/// (logic-core.md §3.2). It runs in <c>_Process</c>, not in the physics step: a stall or a pause must not make physics
/// frames that Godot would interpolate across (godot-capabilities.md §6). When it leaves the tree the time scale goes back
/// to 1. A simulation that throws stops: the driver keeps the exception (<see cref="Failure"/>) and advances no further.
/// </para>
/// </summary>
public sealed partial class SimDriver : Node
{
    public SimDriver()
    {
        Name = "SimDriver";
        ProcessMode = ProcessModeEnum.Always;
    }

    /// <summary>
    /// The host it advances; none: the driver idles.
    /// </summary>
    public ISimHost? Host { get; set; }

    /// <summary>
    /// Each published tick record, in order, after the frame's advance.
    /// </summary>
    public event Action<TickRecord>? Published;

    /// <summary>
    /// After every frame's advance and its records.
    /// </summary>
    public event Action<FrameTicks>? Advanced;

    /// <summary>
    /// The simulation threw; the driver stopped.
    /// </summary>
    public event Action<Exception>? Failed;

    public Exception? Failure { get; private set; }

    /// <summary>
    /// Times the advance and every consumer of the frame (each handler of <see cref="Published"/> and <see cref="Advanced"/>)
    /// and logs a frame whose share reaches <see cref="SlowFrameMs"/>, with the parts of 1 ms and more, the longest first
    /// (<c>core.game.match?stats=true</c> sets it; renderer.md §20).
    /// </summary>
    public bool Profile { get; set; }

    /// <summary>
    /// The driver's share of a frame from which <see cref="Profile"/> logs it, in milliseconds.
    /// </summary>
    public const double SlowFrameMs = 10;

    public override void _Process(double delta)
    {
        if (Host is not { } host || Failure is not null) return;
        long start = 0;
        if (Profile)
        {
            start = Stopwatch.GetTimestamp();
            FrameProfile.Begin();
        }
        FrameTicks frame;
        try
        {
            using (FrameProfile.Time("advance"))
                frame = host.Advance(LocalPause.SimSeconds(GetTree().Paused, delta), PresentationClock.Current.RealDelta);
        }
        catch (Exception e)
        {
            FrameProfile.End();
            Failure = e;
            GD.PrintErr($"the simulation stopped at tick {host.Clock.Tick}: {e}");
            Failed?.Invoke(e);
            return;
        }
        if (FrameProfile.On) PublishProfiled(frame);
        else
        {
            foreach (var record in frame.Records) Published?.Invoke(record);
            Advanced?.Invoke(frame);
        }
        if (Profile) Report(frame, start);
        float speed = host.Clock.TimeScale;
        if (speed > 0 && Math.Abs(Godot.Engine.TimeScale - speed) > 1e-6) PresentationClock.SetGameSpeed(speed);
    }

    // the frame's records and its end handed over as without the profile, each handler timed under its name
    void PublishProfiled(FrameTicks frame)
    {
        foreach (var record in frame.Records)
            if (Published is { } published)
                foreach (Action<TickRecord> h in published.GetInvocationList())
                    using (FrameProfile.Time(HandlerName(h))) h(record);
        if (Advanced is { } advanced)
            foreach (Action<FrameTicks> h in advanced.GetInvocationList())
                using (FrameProfile.Time(HandlerName(h))) h(frame);
    }

    // a frame whose driver share reaches SlowFrameMs: its parts of 1 ms and more, the longest first (a part holds the parts
    // timed inside it)
    static void Report(FrameTicks frame, long start)
    {
        var parts = FrameProfile.End();
        double total = Stopwatch.GetElapsedTime(start).TotalMilliseconds;
        if (parts is null || total < SlowFrameMs) return;
        var slow = parts.Where(p => p.Value >= 1).OrderByDescending(p => p.Value).Select(p => $"{p.Key}={p.Value:0.0}ms");
        GD.Print($"SLOW FRAME {total:0.0}ms ticks={frame.Records.Count} {string.Join(' ', slow)}");
    }

    // a handler's class and method; a lambda's class is the one it was written in
    static string HandlerName(Delegate d)
    {
        var type = d.Method.DeclaringType;
        while (type is { DeclaringType: { } outer } && type.Name.StartsWith('<')) type = outer;
        return $"{type?.Name}.{d.Method.Name}";
    }

    public override void _ExitTree()
    {
        if (Godot.Engine.TimeScale != 1) PresentationClock.SetGameSpeed(1);
    }
}
