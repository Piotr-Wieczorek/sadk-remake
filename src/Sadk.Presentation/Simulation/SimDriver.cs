using System.Diagnostics;
using Godot;
using Sadk.Engine;
using Sadk.Engine.Mods;
using Sadk.Presentation.Rendering;
using Sadk.Session;

namespace Sadk.Presentation.Simulation;

/// <summary>
/// The tick driver's node (docs/remake/sim-boundary.md §4.1, §4.2): every frame it advances its host, hands the frame's tick
/// records to its consumers in order (<see cref="Published"/>), and sets Godot's time scale from the simulation's (the game
/// speed, or the local time scale over it) when it changed. Nothing else sets the time scale of a match.
/// <para>
/// A host that runs its ticks on a thread of its own (sim-boundary.md §4.3, <see cref="SimHost.StartThread"/>) paces them
/// itself, by its own clock: the advance runs no tick and waits for none, it takes the records that have arrived since the
/// last frame, with the answers to the questions asked. The driver feeds it no time and hooks nothing into Godot's drawing.
/// Input, the interface and every node's update read no live world (sim-boundary.md §4.4). A host without that thread
/// (<c>thread=false</c>) runs the due ticks inside the advance, from Godot's process step, which <c>Engine.TimeScale</c>
/// scales, and the real step of the presentation clock.
/// </para>
/// <para>
/// It keeps running while the scene tree is paused (an offline pause, <c>SceneTree.Paused</c>, which stops Godot's
/// animations, particles and timers of the world) and tells the host the pause (<see cref="ISimHost.SetPaused"/>): no
/// simulation time passes while real time does, as the original's frame loop goes on with a speed scale of 0
/// (<see cref="LocalPause"/>). So no tick becomes due, commands still run between two ticks, and the session hangs after 2 s
/// of real time and drops them, as the original's does (logic-core.md §3.2). A minimised window pauses a match the same way
/// when <see cref="PauseWhenMinimised"/> says so. It runs in <c>_Process</c>, not in the physics step: a stall or a pause
/// must not make physics frames that Godot would interpolate across (godot-capabilities.md §6). When it leaves the tree
/// the time scale goes back to 1. A simulation that throws stops: the driver keeps the exception (<see cref="Failure"/>),
/// logs it with the mods whose patches may have caused it (<see cref="FailureBlame"/>) and advances no further.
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
    /// The logic ticks handed over since the driver was made (<see cref="FrameTicks.Ticks"/>), for a performance readout.
    /// </summary>
    public long TicksTotal { get; private set; }

    /// <summary>
    /// The due ticks that had not run at the frames' advances, summed since the driver was made
    /// (<see cref="FrameTicks.Owed"/>), for a performance readout: above 0 the simulation does not keep up with the game speed.
    /// </summary>
    public long OwedTotal { get; private set; }

    /// <summary>
    /// The milliseconds the frames' records took their consumers (every handler of <see cref="Published"/> and
    /// <see cref="Advanced"/>), since the driver was made, for a performance readout.
    /// </summary>
    public double ConsumersTotalMs { get; private set; }

    /// <summary>
    /// A minimised window pauses the match (the host's pause, not the tree's: nothing of the player's own pause changes, and
    /// the match goes on when the window is back). The match sets it for a session without other machines when the setting
    /// says so.
    /// </summary>
    public bool PauseWhenMinimised { get; set; }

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
    /// The match holds (<see cref="ISimHost.SetHeld"/>): no simulation time and no real time passes for the host, so no tick
    /// becomes due and a session does not count a hang, while the questions asked of the world are answered, posted commands
    /// run and what they changed is published and drawn. For a tool that lets the match stand between its steps (an agent's
    /// clock); the player's pause is the tree's.
    /// </summary>
    [ModApi(Since = "0.3")]
    public bool Hold
    {
        get => hold;
        set
        {
            hold = value;
            // at once, not with the next frame: the ticks that run until the host has the request are few
            if (Failure is null) Host?.SetHeld(value);
        }
    }

    bool hold;

    /// <summary>
    /// The host it advances; none: the driver idles. The driver's code sets it (the match's session); a match part has the
    /// context's <c>IMatchHost</c>.
    /// </summary>
    public ISimHost? Host { get; set; }

    /// <summary>
    /// The milliseconds the host's ticks took on the thread that ran them, summed (0 without a host): the frame statistics'.
    /// </summary>
    public double TickTotalMs => Host?.TickTotalMs ?? 0;

    /// <summary>
    /// The milliseconds the host's read model publications took, summed (0 without a host): the frame statistics'.
    /// </summary>
    public double PublishTotalMs => Host?.PublishTotalMs ?? 0;

    /// <summary>
    /// The hand-overs of the host's simulation thread (<see cref="SimHost.Handovers"/>), null without a host that runs one.
    /// </summary>
    public HandoverCounts? Handovers => (Host as SimHost)?.Handovers;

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

    /// <summary>
    /// The last frame's hand-over as the profile measured it (<see cref="Profile"/>; default without it), for the per-frame
    /// record of the statistics (<c>--frame-log</c>, docs/development.md "Game").
    /// </summary>
    public DriverFrame LastFrame { get; private set; }

    public override void _Process(double delta)
    {
        if (Host is not { } host || Failure is not null) return;
        long start = 0;
        TimeSpan jitTime = default;
        long jitMethods = 0;
        int waitingBefore = 0, keptBefore = 0;
        if (Profile)
        {
            start = Stopwatch.GetTimestamp();
            jitTime = System.Runtime.JitInfo.GetCompilationTime(currentThread: true);
            jitMethods = System.Runtime.JitInfo.GetCompiledMethodCount(currentThread: true);
            FrameProfile.Begin();
            // the queue before the advance drains it: read after, it would miss the frame's peak
            if (host is SimHost threaded)
            {
                waitingBefore = threaded.RecordsWaiting;
                keptBefore = threaded.KeptBack.Records;
            }
        }
        FrameTicks frame;
        long advanced = 0;
        try
        {
            // the pause and the hold are the host's to keep: its clock stands, on whichever thread it runs
            host.SetPaused(GetTree().Paused || PauseWhenMinimised && DisplayServer.WindowGetMode() == DisplayServer.WindowMode.Minimized);
            host.SetHeld(Hold);
            using (FrameProfile.Time("advance")) frame = host.Advance(delta, PresentationClock.Current.RealDelta);
            if (Profile) advanced = Stopwatch.GetTimestamp();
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
            // by index: a foreach over the interface would make an enumerator per frame
            var records = frame.Records;
            for (int i = 0; i < records.Count; i++) Published?.Invoke(records[i]);
            Advanced?.Invoke(frame);
        }
        double consumersMs = Stopwatch.GetElapsedTime(consumers).TotalMilliseconds;
        ConsumersTotalMs += consumersMs;
        TicksTotal += frame.Ticks;
        OwedTotal += frame.Owed;
        if (Profile)
        {
            LastFrame = new DriverFrame(Godot.Engine.GetProcessFrames(), waitingBefore, keptBefore, frame.Records.Count, frame.Ticks, frame.Owed,
                Stopwatch.GetElapsedTime(start, advanced).TotalMilliseconds, consumersMs);
            Report(frame, start, jitTime, jitMethods);
        }
        float speed = host.Clock.TimeScale;
        if (speed > 0 && Math.Abs(Godot.Engine.TimeScale - speed) > 1e-6) PresentationClock.SetGameSpeed(speed);
    }

    // the frame's records and its end handed over as without the profile, each handler timed under its name
    void PublishProfiled(FrameTicks frame)
    {
        var records = frame.Records;
        for (int i = 0; i < records.Count; i++)
            if (Published is { } published)
                foreach (var (d, name) in Handlers(published, ref publishedHandlers))
                    using (FrameProfile.Time(name)) ((Action<TickRecord>)d)(records[i]);
        if (Advanced is { } advanced)
            foreach (var (d, name) in Handlers(advanced, ref advancedHandlers))
                using (FrameProfile.Time(name)) ((Action<FrameTicks>)d)(frame);
    }

    // the profile's handlers with their names, made again only when the event's delegate changed (a delegate never changes
    // in place), so a profiled frame makes neither an invocation list nor a name per record
    (Delegate Of, (Delegate Handler, string Name)[] Handlers) publishedHandlers, advancedHandlers;

    static (Delegate Handler, string Name)[] Handlers(Delegate current, ref (Delegate Of, (Delegate, string)[] Handlers) cache)
    {
        if (!ReferenceEquals(cache.Of, current))
            cache = (current, current.GetInvocationList().Select(h => (h, HandlerName(h))).ToArray());
        return cache.Handlers;
    }

    // a frame whose driver share reaches SlowFrameMs: its parts of 1 ms and more, the longest first (a part holds the parts
    // timed inside it); "owed" names the due ticks that had not run (the simulation does not keep up with the speed); "jit"
    // the time the main thread spent in it compiling methods that ran for the first time, and how many (a long frame of
    // first runs, not of work)
    static void Report(FrameTicks frame, long start, TimeSpan jitTimeAtStart, long jitMethodsAtStart)
    {
        var parts = FrameProfile.End();
        double total = Stopwatch.GetElapsedTime(start).TotalMilliseconds;
        if (parts is null || total < SlowFrameMs) return;
        double jitMs = (System.Runtime.JitInfo.GetCompilationTime(currentThread: true) - jitTimeAtStart).TotalMilliseconds;
        long jitMethods = System.Runtime.JitInfo.GetCompiledMethodCount(currentThread: true) - jitMethodsAtStart;
        // the line is built in a kept list and builder: on a big map most frames are slow, and the profile must not make the
        // garbage it measures
        slowParts.Clear();
        foreach (var p in parts)
            if (p.Value >= 1) slowParts.Add(p);
        // the longest first; parts of equal length in the dictionary's order, as a stable sort leaves them
        for (int i = 1; i < slowParts.Count; i++)
        {
            var p = slowParts[i];
            int j = i - 1;
            for (; j >= 0 && slowParts[j].Value < p.Value; j--) slowParts[j + 1] = slowParts[j];
            slowParts[j + 1] = p;
        }
        var inv = System.Globalization.CultureInfo.InvariantCulture;
        var line = slowLine.Clear();
        line.Append(inv, $"SLOW FRAME {total:0.0}ms ticks={frame.Ticks} records={frame.Records.Count} owed={frame.Owed} jit={jitMs:0.0}ms/{jitMethods} ");
        for (int i = 0; i < slowParts.Count; i++)
        {
            if (i > 0) line.Append(' ');
            // the parts in the current culture, the line's own numbers invariant, as before
            line.Append($"{slowParts[i].Key}={slowParts[i].Value:0.0}ms");
        }
        GD.Print(line.ToString());
    }

    // the slow frame line's parts and text, kept between frames (main thread)
    static readonly List<KeyValuePair<string, double>> slowParts = new();
    static readonly System.Text.StringBuilder slowLine = new();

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

/// <summary>
/// One frame's hand-over as the driver's profile measured it (<see cref="SimDriver.LastFrame"/>).
/// </summary>
/// <param name="ProcessFrame">Godot's process frame (<c>Engine.GetProcessFrames</c>) it was measured in</param>
/// <param name="WaitingBefore">the records waiting for the main thread before the advance took them (a host with the ticks on
/// their own thread, else 0)</param>
/// <param name="KeptBackBefore">the records kept back on the simulation's side then</param>
/// <param name="Records">the records the advance took</param>
/// <param name="Ticks">the logic ticks among them</param>
/// <param name="Owed">the due ticks that had not run</param>
/// <param name="AdvanceMs">the advance's milliseconds (with the pause and hold requests before it)</param>
/// <param name="ConsumersMs">the milliseconds of the records' consumers</param>
public readonly record struct DriverFrame(ulong ProcessFrame, int WaitingBefore, int KeptBackBefore, int Records, int Ticks, int Owed,
    double AdvanceMs, double ConsumersMs);
