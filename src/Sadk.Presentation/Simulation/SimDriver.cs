using System.Diagnostics;
using Godot;
using Sadk.Engine.Mods;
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
/// to 1. A simulation that throws stops: the driver keeps the exception (<see cref="Failure"/>), logs it with the mods whose
/// patches may have caused it (<see cref="FailureBlame"/>) and advances no further.
/// </para>
/// <para>
/// With a host that runs its ticks on a thread of its own (sim-boundary.md §4.3, <see cref="SimHost.StartThread"/>) it hands
/// the world over at Godot's drawing: when the frame's drawing begins (<c>RenderingServer.FramePreDraw</c>) the host starts
/// the due ticks on that thread (<see cref="ISimHost.BeginDraw"/>), and when it ends (<c>FramePostDraw</c>) the driver takes
/// the world back at the next tick boundary (<see cref="ISimHost.EndDraw"/>; the ticks that did not run are owed to the next
/// drawing), so input, the interface and every node's update read the world on the main thread as before. Their records
/// come with the next frame's advance.
/// </para>
/// </summary>
public sealed partial class SimDriver : Node
{
    public SimDriver()
    {
        Name = "SimDriver";
        ProcessMode = ProcessModeEnum.Always;
    }

    double drawWaitMs;

    /// <summary>
    /// The milliseconds the main thread has waited, since the driver was made, for the tick that ran when a drawing ended
    /// (<see cref="ISimHost.EndDraw"/>), for a performance readout.
    /// </summary>
    public double DrawWaitTotalMs { get; private set; }

    /// <summary>
    /// The logic ticks handed over since the driver was made (<see cref="FrameTicks.Ticks"/>), for a performance readout.
    /// </summary>
    public long TicksTotal { get; private set; }

    /// <summary>
    /// The due ticks owed at the frames' hand-overs, summed since the driver was made (<see cref="FrameTicks.Owed"/>: a
    /// drawing ended before them), for a performance readout: above 0 the simulation does not keep up with the game speed.
    /// </summary>
    public long OwedTotal { get; private set; }

    /// <summary>
    /// The milliseconds the frames' records took their consumers (every handler of <see cref="Published"/> and
    /// <see cref="Advanced"/>), since the driver was made, for a performance readout.
    /// </summary>
    public double ConsumersTotalMs { get; private set; }

    public override void _EnterTree()
    {
        RenderingServer.FramePreDraw += OnPreDraw;
        RenderingServer.FramePostDraw += OnPostDraw;
    }

    // the frame's drawing begins: the simulation thread runs the frame's ticks
    void OnPreDraw()
    {
        if (Host is not { } host || Failure is not null) return;
        try
        {
            host.BeginDraw();
        }
        catch (Exception e)
        {
            Fail(host, e);
        }
    }

    // the drawing ended: the world is the main thread's again
    void OnPostDraw()
    {
        if (Host is not { } host) return;
        double waited = host.EndDraw();
        drawWaitMs += waited;
        DrawWaitTotalMs += waited;
    }

    void Fail(ISimHost host, Exception e)
    {
        Failure = e;
        GD.PrintErr($"the simulation stopped at tick {host.Clock.Tick}: {e}");
        FailureBlame = BlameOf(e);
        foreach (var line in FailureBlame.Lines) GD.PrintErr(line);
        Failed?.Invoke(e);
    }

    // the patchers of a failure; a failure to name them is logged, never thrown over the simulation's own
    PatchBlame BlameOf(Exception e)
    {
        if (Patchers is not { } patchers) return PatchBlame.None;
        try { return patchers(e); }
        catch (Exception x)
        {
            GD.PrintErr($"the patchers of the failure could not be named: {x.Message}");
            return PatchBlame.None;
        }
    }

    /// <summary>
    /// What names the patchers of a failure (mod-surface.md §3.2 P10): the mod set's, through a mod's context
    /// (<see cref="ModContext.PatchersOf"/>); none: no patcher is named.
    /// </summary>
    public Func<Exception, PatchBlame>? Patchers { get; set; }

    /// <summary>
    /// The patchers of <see cref="Failure"/> (<see cref="Patchers"/>), logged after it: the mods whose patched methods are on
    /// its stack and every patch of the set on simulation code; <see cref="PatchBlame.None"/> before a failure or without
    /// patches.
    /// </summary>
    public PatchBlame FailureBlame { get; private set; } = PatchBlame.None;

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
            bool paused = GetTree().Paused;
            // the ticks that earlier drawings left do not run on into the pause
            if (paused && host is SimHost owing) owing.DropOwed();
            using (FrameProfile.Time("advance"))
                frame = host.Advance(LocalPause.SimSeconds(paused, delta), PresentationClock.Current.RealDelta);
        }
        catch (Exception e)
        {
            FrameProfile.End();
            Fail(host, e);
            return;
        }
        long consumers = Stopwatch.GetTimestamp();
        // the profile names every handler (which costs the invocation lists and the names); the performance display's watch
        // takes the hand-over as one part, with the parts the consumers time themselves inside it
        if (Profile) PublishProfiled(frame);
        else
        {
            using var _ = FrameProfile.Time("tick changes");
            foreach (var record in frame.Records) Published?.Invoke(record);
            Advanced?.Invoke(frame);
        }
        ConsumersTotalMs += Stopwatch.GetElapsedTime(consumers).TotalMilliseconds;
        TicksTotal += frame.Ticks;
        OwedTotal += frame.Owed;
        if (Profile) Report(frame, start, drawWaitMs);
        drawWaitMs = 0;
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
    // timed inside it); with the ticks on their own thread, the wait for the tick that ran when the last drawing ended
    // ("drawwait") is a part, and the due ticks owed at the hand-over are named ("owed")
    static void Report(FrameTicks frame, long start, double drawWait)
    {
        var parts = FrameProfile.End();
        double total = Stopwatch.GetElapsedTime(start).TotalMilliseconds + drawWait;
        if (parts is null || total < SlowFrameMs) return;
        if (drawWait > 0) parts["drawwait"] = drawWait;
        var slow = parts.Where(p => p.Value >= 1).OrderByDescending(p => p.Value).Select(p => $"{p.Key}={p.Value:0.0}ms");
        GD.Print($"SLOW FRAME {total:0.0}ms ticks={frame.Ticks} records={frame.Records.Count} owed={frame.Owed} {string.Join(' ', slow)}");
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
        RenderingServer.FramePreDraw -= OnPreDraw;
        RenderingServer.FramePostDraw -= OnPostDraw;
        // ticks the last drawing started finish before the world is the main thread's for good
        Host?.EndDraw();
        if (Godot.Engine.TimeScale != 1) PresentationClock.SetGameSpeed(1);
    }
}
