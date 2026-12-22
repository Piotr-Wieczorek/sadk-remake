using System.Diagnostics;
using System.Globalization;
using Godot;
using Sadk.Presentation.Settings;
using Sadk.Presentation.Simulation;

namespace Sadk.Presentation.Diagnostics;

/// <summary>
/// The performance display: a panel over every screen of the game (the menus, a loading screen, a match, the map editor),
/// shown with <see cref="InterfaceSettings.Performance"/> and switched by the key of <see cref="Action"/> (F3). It is the
/// game's own, not the original's (which has none), and is made for telling what a slow or uneven picture comes from
/// without a tool beside the game.
/// <para>
/// <b>The graph</b> holds the last <see cref="History"/> frames, one column each, to the scale of its guide lines (60 and
/// 30 pictures a second): the main thread's updates (from the first node's update to the start of the drawing: every
/// node's <c>_Process</c>, the game's own code in it, the deferred calls after it), the renderer's work on the processor,
/// and the rest of the frame up to its real length (the wait for the graphics processor, V-Sync or the frame limit, and
/// the input handlers and physics steps between two frames); a mark at the graphics processor's own time for the frame,
/// and a collector pause in red at the column's foot.
/// </para>
/// <para>
/// <b>The rows</b>, made again twice a second: pictures per second with the mean frame and the slowest hundredth, the
/// three times as bars against the frame, what limits the frame rate, what of a frame the main thread worked and what
/// it waited (the system's count of the thread's processor time, <see cref="ThreadCpuTime"/>: an update that is long
/// while the thread works little is a wait inside it, for the graphics processor or a lock), the slowest update of the
/// last five seconds with its timed parts of 1 ms and more (<see cref="FrameProfile"/>, watched while the display is
/// shown: the tick driver's hand-over and what its consumers time inside it, every layer's frame, every node's update of
/// the match; a part holds the parts timed inside it, "after the nodes" is the time from the last node's update to the
/// drawing, where the deferred calls and the interface's redraws run, and "not timed" is what lies in none), the processor time of the
/// whole process (every thread: the simulation's and the workers' too) in cores, the managed garbage a second with the collections and the longest pause, the methods the runtime compiled and the time
/// that took (code running for the first time waits for it), the memory (the managed heap, the process, the video memory), what is drawn (draw calls,
/// triangles, nodes), and under them the rows of whoever registered a source (<see cref="Register"/>: a match its
/// simulation's).
/// </para>
/// <para>
/// Its own texts are plain English in the code, as a diagnostic's are: no text keys to translate. The setting and the key
/// have their names in the text tables with the other options.
/// </para>
/// <para>
/// Hidden it costs one test a frame. Shown it asks Godot to time the main view (two timestamps a frame, left on afterwards
/// since the match's <c>stats=true</c> reads the same times), and draws its graph as one mesh.
/// </para>
/// </summary>
public sealed partial class PerformanceHud : Control
{
    /// <summary>
    /// The input action that shows and hides the display (settings.xml <c>&lt;Input&gt;</c>; F3).
    /// </summary>
    public const string Action = "engine.performance";

    /// <summary>
    /// The action with its default key, for <see cref="InputActions.Declare"/>.
    /// </summary>
    public static IReadOnlyList<(string Action, InputEvent[] Events)> Defaults => new (string, InputEvent[])[]
    {
        (Action, new InputEvent[] { new InputEventKey { PhysicalKeycode = Key.F3 } }),
    };

    /// <summary>
    /// The frames the graph holds.
    /// </summary>
    public const int History = 300;

    /// <summary>
    /// The sources whose rows the display shows under the engine's own, by name in the order registered (docs/remake/mods.md
    /// §14.5). A match registers its own in the match's scope, so it goes with the match; a mod that measures all the time
    /// registers in its <c>OnLoad</c>.
    /// <code><![CDATA[
    /// c.Registries.Register(PerformanceHud.Sources, "mymod.pathfinder", new PathfinderLoad(finder), owner: "mymod");
    /// ]]></code>
    /// </summary>
    [Sadk.Engine.ModApi(Since = "0.4")]
    public static readonly Sadk.Engine.Mods.RegistryKey<IPerformanceSource> Sources = new("engine.performanceSources", Sadk.Engine.Mods.RegistryTie.Registration);

    static IEnumerable<IPerformanceSource> sources => Sadk.Engine.Mods.RegistrySet.Current.Get(Sources).Entries.Select(e => e.Value);

    // the layout, in the interface's own pixels (the window's content scale enlarges it with the rest)
    const float Pad = 8, GraphHeight = 56, RowHeight = 15, BarHeight = 5, FontSize = 12, Width = History + 2 * Pad;
    static readonly Color Back = new(0.05f, 0.06f, 0.08f, 0.78f), Guide = new(1, 1, 1, 0.22f), Text = new(0.92f, 0.93f, 0.95f),
        Dim = new(0.62f, 0.65f, 0.70f), MainColour = new(0.36f, 0.62f, 0.98f), RenderColour = new(0.30f, 0.82f, 0.72f),
        RestColour = new(0.60f, 0.63f, 0.70f, 0.75f), GpuColour = new(1.0f, 0.66f, 0.20f), PauseColour = new(0.96f, 0.30f, 0.30f),
        BarBack = new(1, 1, 1, 0.10f);

    // per frame: the frame's real length, the main thread's work before the drawing, the renderer's on the processor, the
    // graphics processor's time and the collector's pause (milliseconds), a ring written at head
    readonly float[] frameMs = new float[History], mainMs = new float[History], renderMs = new float[History],
        gpuMs = new float[History], pauseMs = new float[History];
    readonly float[] sorted = new float[History];
    int head, count;

    // the frame signals' times (Stopwatch ticks) and what they measured for the frame in progress
    long lastProcess, processStart;
    double updateFrame;
    TimeSpan pauseAt;
    bool measuring;

    // the graph's mesh: four quads a column (main, renderer, rest, the graphics processor's mark), drawn by a canvas item of its own
    Rid graphItem;
    readonly Vector2[] points = new Vector2[History * 16];
    readonly Color[] colours = new Color[History * 16];
    readonly int[] indices = new int[History * 24];
    float scaleMs = 1000f / 30f;

    // the rows as last made, and where their window started
    readonly List<(string Label, string Value, float Fraction, Color Colour, bool Heading)> lines = new();
    readonly List<PerformanceRow> sourceRows = new();
    string headline = "";
    double sinceRows = double.MaxValue, windowSeconds;
    int windowFrames;
    long allocatedAt;
    int gen0At, gen1At, gen2At;
    double worstPause;
    TimeSpan cpuAt, jitAt;
    long jitMethodsAt;
    // the main thread's processor time at the window's start (null where the system gives none)
    double? threadCpuAt;
    Probe? probe;
    LastProbe? lastProbe;

    // the slowest update of the last SlowestSeconds: its length, its timed parts of 1 ms and more (the longest first; a part
    // holds the parts timed inside it), what of it lies in a timed part at all, and the seconds since it
    const double SlowestSeconds = 5;
    const int SlowestParts = 7;
    readonly List<(string Name, double Ms)> slowest = new();
    static readonly Comparison<(string Name, double Ms)> ByMs = (a, b) => b.Ms.CompareTo(a.Ms);
    double slowestMs, slowestNamed, slowestAfter, slowestAge;

    /// <summary>
    /// The first node of a frame to be updated (the lowest process priority): its time is where the frame's updates start.
    /// </summary>
    sealed partial class Probe : Node
    {
        public long Started;

        public Probe()
        {
            Name = "FrameStart";
            ProcessPriority = int.MinValue;
            ProcessMode = ProcessModeEnum.Always;
        }

        public override void _Process(double delta)
        {
            Started = Stopwatch.GetTimestamp();
            FrameProfile.WatchFrame();
        }
    }

    /// <summary>
    /// The last node of a frame to be updated (the highest process priority): from its time to the start of the drawing run
    /// the deferred calls, the redraws of the interface and the nodes freed at the frame's end.
    /// </summary>
    sealed partial class LastProbe : Node
    {
        public long Ended;

        public LastProbe()
        {
            Name = "FrameEnd";
            ProcessPriority = int.MaxValue;
            ProcessMode = ProcessModeEnum.Always;
        }

        public override void _Process(double delta) => Ended = Stopwatch.GetTimestamp();
    }

    public PerformanceHud()
    {
        Name = "PerformanceHud";
        MouseFilter = MouseFilterEnum.Ignore;
        ProcessMode = ProcessModeEnum.Always;
        Position = new Vector2(Pad, Pad);
        for (int q = 0; q < History * 4; q++)
        {
            int v = q * 4, i = q * 6;
            (indices[i], indices[i + 1], indices[i + 2], indices[i + 3], indices[i + 4], indices[i + 5]) = (v, v + 1, v + 2, v, v + 2, v + 3);
        }
    }

    public override void _Ready()
    {
        graphItem = RenderingServer.CanvasItemCreate();
        RenderingServer.CanvasItemSetParent(graphItem, GetCanvasItem());
        probe = new Probe();
        AddChild(probe);
        lastProbe = new LastProbe();
        AddChild(lastProbe);
        // Godot processes a node whose script has _Process from its ready on: off until the display shows (Measure), which
        // starts as not measuring (the allocation bench found the hidden display reading its rows every frame)
        SetProcess(false);
        probe.SetProcess(false);
        lastProbe.SetProcess(false);
        InterfaceSettings.Current.Changed += Apply;
        Apply();
    }

    public override void _ExitTree()
    {
        InterfaceSettings.Current.Changed -= Apply;
        Measure(false);
        if (graphItem.IsValid) RenderingServer.FreeRid(graphItem);
        graphItem = default;
    }

    /// <summary>
    /// The action's key switches the display on every screen, a text field's too (F3 types nothing).
    /// </summary>
    public override void _Input(InputEvent @event)
    {
        if (!@event.IsActionPressed(InputActions.Name(Action)) || @event.IsEcho()) return;
        InterfaceSettings.Current.Performance = !InterfaceSettings.Current.Performance;
        InterfaceSettings.Current.NotifyChanged();
        GetViewport().SetInputAsHandled();
    }

    void Apply()
    {
        bool show = InterfaceSettings.Current.Performance;
        if (show == Visible && show == measuring) return;
        Visible = show;
        Measure(show);
    }

    // the frame signals and Godot's timing of the main view, while the display shows
    void Measure(bool on)
    {
        if (on == measuring) return;
        measuring = on;
        SetProcess(on);
        probe?.SetProcess(on);
        lastProbe?.SetProcess(on);
        FrameProfile.Watch(on);
        slowest.Clear();
        slowestMs = slowestNamed = slowestAfter = slowestAge = 0;
        if (on)
        {
            RenderingServer.FramePreDraw += OnPreDraw;
            RenderingServer.ViewportSetMeasureRenderTime(GetViewport().GetViewportRid(), true);
            head = count = 0;
            lastProcess = 0;
            updateFrame = 0;
            if (probe is not null) probe.Started = 0;
            pauseAt = GC.GetTotalPauseDuration();
            sinceRows = double.MaxValue;
            MarkWindow();
        }
        else
        {
            RenderingServer.FramePreDraw -= OnPreDraw;
        }
    }

    // from the first node's update to the start of the drawing: the main thread's updates for the frame
    void OnPreDraw()
    {
        if (probe is not { Started: not 0 } p) return;
        updateFrame = Stopwatch.GetElapsedTime(p.Started).TotalMilliseconds;
        if (FrameProfile.Watched is not { } parts || (updateFrame <= slowestMs && slowestAge <= SlowestSeconds)) return;
        slowestMs = updateFrame;
        slowestNamed = FrameProfile.WatchedOuter;
        slowestAfter = lastProbe is { Ended: var ended } && ended >= p.Started ? Stopwatch.GetElapsedTime(ended).TotalMilliseconds : 0;
        slowestAge = 0;
        slowest.Clear();
        foreach (var part in parts)
            if (part.Value >= 1) slowest.Add((part.Key, part.Value));
        slowest.Sort(ByMs);
    }

    void MarkWindow()
    {
        windowSeconds = 0;
        windowFrames = 0;
        worstPause = 0;
        allocatedAt = GC.GetTotalAllocatedBytes();
        (gen0At, gen1At, gen2At) = (GC.CollectionCount(0), GC.CollectionCount(1), GC.CollectionCount(2));
        cpuAt = System.Environment.CpuUsage.TotalTime;
        jitAt = System.Runtime.JitInfo.GetCompilationTime();
        jitMethodsAt = System.Runtime.JitInfo.GetCompiledMethodCount();
        threadCpuAt = ThreadCpuTime.Milliseconds();
    }

    public override void _Process(double delta)
    {
        using var timedFrame = FrameProfile.Time("PerformanceHud._Process");
        long now = Stopwatch.GetTimestamp();
        if (lastProcess == 0) { lastProcess = now; return; }
        // the frame that just ended: its real length, and what the signals and Godot measured for it
        double frame = Stopwatch.GetElapsedTime(lastProcess, now).TotalMilliseconds;
        lastProcess = now;
        var view = GetViewport().GetViewportRid();
        var pause = GC.GetTotalPauseDuration();
        double paused = (pause - pauseAt).TotalMilliseconds;
        pauseAt = pause;
        frameMs[head] = (float)frame;
        mainMs[head] = (float)Math.Min(updateFrame, frame);
        renderMs[head] = (float)(RenderingServer.ViewportGetMeasuredRenderTimeCpu(view) + RenderingServer.GetFrameSetupTimeCpu());
        gpuMs[head] = (float)RenderingServer.ViewportGetMeasuredRenderTimeGpu(view);
        pauseMs[head] = (float)paused;
        head = (head + 1) % History;
        count = Math.Min(count + 1, History);
        windowSeconds += frame / 1000;
        windowFrames++;
        worstPause = Math.Max(worstPause, paused);
        slowestAge += frame / 1000;
        sinceRows += frame / 1000;
        if (sinceRows >= 0.5)
        {
            MakeRows();
            sinceRows = 0;
            QueueRedraw();
        }
        DrawGraph();
    }

    // the graph's columns as one mesh, the oldest frame at the left
    void DrawGraph()
    {
        float bottom = Pad + RowHeight + GraphHeight, perMs = GraphHeight / scaleMs;
        int q = 0;
        for (int n = 0; n < History; n++)
        {
            float x = Pad + n;
            if (n < History - count)
            {
                for (int k = 0; k < 4; k++) Quad(q++, x, bottom, 0, default);
                continue;
            }
            int i = (head - History + n + History * 2) % History;
            float main = Math.Min(mainMs[i], scaleMs), render = Math.Min(renderMs[i], scaleMs - main);
            float frame = Math.Min(frameMs[i], scaleMs), rest = Math.Max(0, frame - main - render);
            Quad(q++, x, bottom, main * perMs, pauseMs[i] >= 1 ? PauseColour : MainColour);
            Quad(q++, x, bottom - main * perMs, render * perMs, RenderColour);
            Quad(q++, x, bottom - (main + render) * perMs, rest * perMs, RestColour);
            Quad(q++, x, bottom - Math.Min(gpuMs[i], scaleMs) * perMs + 1, gpuMs[i] > 0 ? 2 : 0, GpuColour);
        }
        RenderingServer.CanvasItemClear(graphItem);
        RenderingServer.CanvasItemAddTriangleArray(graphItem, indices, points, colours);
    }

    // a column's part: a quad one pixel wide rising from y
    void Quad(int q, float x, float y, float height, Color colour)
    {
        int v = q * 4;
        points[v] = new Vector2(x, y - height);
        points[v + 1] = new Vector2(x + 1, y - height);
        points[v + 2] = new Vector2(x + 1, y);
        points[v + 3] = new Vector2(x, y);
        colours[v] = colours[v + 1] = colours[v + 2] = colours[v + 3] = colour;
    }

    static string F(FormattableString s) => s.ToString(CultureInfo.InvariantCulture);

    // the rows for the window since they were last made
    void MakeRows()
    {
        lines.Clear();
        if (count == 0 || windowFrames == 0) return;
        double frame = 0, main = 0, render = 0, gpu = 0;
        for (int n = 0; n < Math.Min(count, windowFrames); n++)
        {
            int i = (head - 1 - n + History * 2) % History;
            frame += frameMs[i];
            main += mainMs[i];
            render += renderMs[i];
            gpu += gpuMs[i];
        }
        int taken = Math.Min(count, windowFrames);
        (frame, main, render, gpu) = (frame / taken, main / taken, render / taken, gpu / taken);
        // the slowest hundredth of the frames the graph holds
        Array.Copy(frameMs, sorted, History);
        Array.Sort(sorted, 0, History);
        float low = sorted[History - 1 - Math.Min(History - 1, Math.Max(0, count / 100))];
        // the graph's scale: 30 pictures a second at the top, coarser while the frames are longer
        scaleMs = 1000f / 30f;
        while (scaleMs < low * 1.05f && scaleMs < 2000) scaleMs *= 2;
        headline = F($"{1000 / Math.Max(frame, 0.001):0} fps   {frame:0.0} ms   slowest 1 %: {1000 / Math.Max(low, 0.001f):0}");

        double extraGpu = 0;
        foreach (var s in sources) extraGpu += s.ExtraGpuMs;
        double allGpu = gpu + extraGpu, cpu = main + render;
        Bar("Updates (main thread)", main, frame, MainColour);
        Bar("Renderer (CPU)", render, frame, RenderColour);
        Bar("GPU", allGpu, frame, GpuColour);
        // the frame length a cap allows: the frame limit's, the screen's with V-Sync (60 pictures a second where the screen
        // names no rate); a frame well above it is not the cap's doing, though V-Sync rounds it up to whole pictures
        bool vsync = DisplayServer.WindowGetVsyncMode() != DisplayServer.VSyncMode.Disabled;
        float refresh = DisplayServer.ScreenGetRefreshRate();
        double capMs = Math.Max(Godot.Engine.MaxFps > 0 ? 1000.0 / Godot.Engine.MaxFps : 0, vsync ? 1000.0 / (refresh > 0 ? refresh : 60) : 0);
        string limit = allGpu >= 0.85 * frame ? "the GPU"
            : cpu >= 0.85 * frame ? "the main thread"
            : capMs > 0 && frame <= 1.15 * capMs ? "V-Sync or the frame limit"
            : cpu >= allGpu ? vsync ? "the main thread (V-Sync rounds up)" : "mostly the main thread"
            : vsync ? "the GPU (V-Sync rounds up)" : "mostly the GPU";
        Row("Limited by", limit);
        double seconds = Math.Max(windowSeconds, 0.001);
        // what of a frame the main thread worked, by the system's count of its processor time; the rest it waited (for the
        // graphics processor, the frame limit, a lock)
        if (threadCpuAt is { } workedAt && ThreadCpuTime.Milliseconds() is { } workedNow)
        {
            double each = seconds * 1000 / windowFrames, worked = Math.Min((workedNow - workedAt) / windowFrames, each);
            Row("Main thread works / waits", F($"{worked:0.0} / {each - worked:0.0} ms"));
        }
        if (slowestMs > 0)
        {
            Row(F($"Slowest update ({SlowestSeconds:0} s)"), F($"{slowestMs:0.0} ms"));
            for (int i = 0; i < Math.Min(slowest.Count, SlowestParts); i++) Row("   " + slowest[i].Name, F($"{slowest[i].Ms:0.0} ms"));
            if (slowestAfter >= 1) Row("   after the nodes' updates", F($"{slowestAfter:0.0} ms"));
            double untimed = slowestMs - slowestNamed - slowestAfter;
            if (untimed >= 1) Row("   not timed", F($"{untimed:0.0} ms"));
        }
        Row("Process CPU (all threads)", F($"{(System.Environment.CpuUsage.TotalTime - cpuAt).TotalSeconds / seconds:0.00} cores"));
        long allocated = GC.GetTotalAllocatedBytes();
        Row("Garbage", F($"{(allocated - allocatedAt) / 1048576.0 / seconds:0.00} MB/s"));
        Row("Collections gen 0 / 1 / 2", F($"{GC.CollectionCount(0) - gen0At} / {GC.CollectionCount(1) - gen1At} / {GC.CollectionCount(2) - gen2At}"));
        Row("Longest GC pause", F($"{worstPause:0.0} ms"));
        // the methods the runtime compiled in the window, on every thread: code that runs for the first time waits for its
        // compilation, which shows as a single long frame
        Row("Compiled methods / time", F($"{System.Runtime.JitInfo.GetCompiledMethodCount() - jitMethodsAt} / {(System.Runtime.JitInfo.GetCompilationTime() - jitAt).TotalMilliseconds:0.0} ms"));
        Row("Heap / process / video", F($"{GC.GetTotalMemory(false) / 1048576.0:0} / {System.Environment.WorkingSet / 1048576.0:0} / {RenderingServer.GetRenderingInfo(RenderingServer.RenderingInfo.VideoMemUsed) / 1048576.0:0} MB"));
        Row("Draw calls / triangles / nodes", F($"{Performance.GetMonitor(Performance.Monitor.RenderTotalDrawCallsInFrame):0} / {Performance.GetMonitor(Performance.Monitor.RenderTotalPrimitivesInFrame) / 1000:0} k / {Performance.GetMonitor(Performance.Monitor.ObjectNodeCount):0}"));

        foreach (var s in sources)
        {
            sourceRows.Clear();
            s.Sample(seconds, sourceRows);
            if (sourceRows.Count == 0) continue;
            lines.Add((s.Title, "", -1, Dim, true));
            foreach (var r in sourceRows) lines.Add((r.Label, r.Value, r.Fraction, Dim, false));
        }
        MarkWindow();
        // the panel as tall as its rows: the headline, the graph, the legend, the rows
        float height = Pad + RowHeight + GraphHeight + 4 + RowHeight;
        foreach (var l in lines) height += RowHeight + (l.Fraction >= 0 ? BarHeight + 2 : 0);
        Size = new Vector2(Width, height + Pad);

        void Bar(string label, double ms, double of, Color colour) =>
            lines.Add((label, F($"{ms:0.0} ms"), (float)Math.Clamp(ms / Math.Max(of, 0.001), 0, 1), colour, false));
        void Row(string label, string value) => lines.Add((label, value, -1, Dim, false));
    }

    public override void _Draw()
    {
        var font = GetThemeDefaultFont();
        int size = (int)FontSize;
        DrawRect(new Rect2(Vector2.Zero, Size), Back);
        float baseline = font.GetAscent(size);
        DrawString(font, new Vector2(Pad, Pad + baseline - 2), headline, HorizontalAlignment.Left, -1, size, Text);
        // the guide lines: 60 and 30 pictures a second, where the scale holds them
        float top = Pad + RowHeight, bottom = top + GraphHeight;
        DrawRect(new Rect2(Pad, top, History, GraphHeight), BarBack);
        GuideLine(1000f / 60f);
        GuideLine(1000f / 30f);
        void GuideLine(float ms)
        {
            if (ms > scaleMs + 0.01f) return;
            float at = bottom - ms / scaleMs * GraphHeight;
            DrawLine(new Vector2(Pad, at), new Vector2(Pad + History, at), Guide);
        }
        DrawString(font, new Vector2(Pad + 2, top + baseline - 2), F($"{scaleMs:0.#} ms"), HorizontalAlignment.Left, -1, size - 2, Dim);
        // the legend
        float y = bottom + 4, x = Pad;
        foreach (var (label, colour) in new (string, Color)[] { ("updates", MainColour), ("renderer", RenderColour),
                     ("wait", RestColour), ("GPU", GpuColour), ("GC", PauseColour) })
        {
            DrawRect(new Rect2(x, y + 4, 6, 6), colour);
            DrawString(font, new Vector2(x + 8, y + baseline - 3), label, HorizontalAlignment.Left, -1, size - 2, Dim);
            x += 12 + font.GetStringSize(label, HorizontalAlignment.Left, -1, size - 2).X;
        }
        y += RowHeight;
        foreach (var l in lines)
        {
            DrawString(font, new Vector2(Pad, y + baseline - 2), l.Label, HorizontalAlignment.Left, -1, size, l.Heading ? Text : Dim);
            DrawString(font, new Vector2(Pad, y + baseline - 2), l.Value, HorizontalAlignment.Right, History, size, Text);
            y += RowHeight;
            if (l.Fraction < 0) continue;
            DrawRect(new Rect2(Pad, y, History, BarHeight), BarBack);
            DrawRect(new Rect2(Pad, y, History * l.Fraction, BarHeight), l.Colour);
            y += BarHeight + 2;
        }
    }
}
