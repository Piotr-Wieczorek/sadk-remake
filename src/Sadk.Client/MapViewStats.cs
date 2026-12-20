using Core.Game.Rendering.Objects;
using Godot;

namespace Core.Game.Rendering;

/// <summary>
/// The map view's statistics (<c>core.game.mapview?stats=true</c>; renderer.md §20): after three seconds to settle, every
/// two seconds of real time one log line with the averages since the last: frames per second, the longest frame (real
/// time), the longest process step, where a frame's time went on the main thread (from the end of the last drawing to the
/// start of this one: input, the nodes' updates, the simulation's records; the drawing: the rendering server's setup, the
/// views' recording and submission, the wait for the graphics processor and the presentation; the wait for the simulation's tick
/// that ran when it ended), the logic ticks handed over per frame, the due ticks owed at the hand-over (above 0 the simulation
/// does not keep up with the game speed, sim-boundary.md §4.3), the milliseconds the records' consumers took per frame, the
/// rendering server's CPU time to set up a frame (<c>GetFrameSetupTimeCpu</c>), the terrain's longest main-thread share of a frame (rebuild stutter), the .NET garbage
/// collector's longest pause in a frame, its collections per generation, the managed bytes allocated per second (the
/// workers' allocations pause the main thread too) and the managed heap's size after the last collection, the main view's and the
/// mirror's CPU and GPU render time as Godot measures them (<c>ViewportSetMeasureRenderTime</c>), draw calls, primitives
/// and objects of the frame, and the map objects' visibility (renderer.md §4.7): in batches against those with a
/// notifier, in view, changes and batch uploads per frame, the milliseconds per frame their bookkeeping took, and, when
/// asked for (<see cref="CheckMissed"/>), the objects the main camera (and the mirror's, in frames it draws) would see but
/// which were not in their batches (the most in one frame and the average).
/// </summary>
public sealed partial class MapViewStats : Node
{
    const double Settle = 3, Window = 2;

    readonly MapRenderer renderer = null!;
    readonly Sadk.Presentation.Simulation.SimDriver? driver;
    // the frame signals' times (Stopwatch ticks) and the driver's wait total at the last window's end
    long preDraw, postDraw;
    double betweenFrame, drawingFrame, tickMsAt;
    // the driver's ticks, owed ticks, consumer and publication milliseconds at the last window's end
    long ticksAt, owedAt;
    double consumersAt, publishAt;

    // the window starts at the driver's totals now
    void MarkDriver()
    {
        tickMsAt = driver?.Host?.TickTotalMs ?? 0;
        ticksAt = driver?.TicksTotal ?? 0;
        owedAt = driver?.OwedTotal ?? 0;
        consumersAt = driver?.ConsumersTotalMs ?? 0;
        publishAt = driver?.Host?.PublishTotalMs ?? 0;
    }
    readonly Sadk.Presentation.Rendering.FrustumPlanes frustum = new();
    // the settling time, the window, its frames, its longest frame with the collector's pause in it and its longest pause
    readonly Sadk.Presentation.Diagnostics.FrameWindow frameWindow = new(Settle, Window);
    double between, drawing, setup, mainCpu, mainGpu, mirrorCpu, mirrorGpu, draws, primitives, objects, changes, uploads, bookkeeping, missed, mirrorMissed;
    int missedMost, mirrorMissedMost;
    double terrainMs;
    // the longest process step and the terrain's longest main-thread share of the window
    double worstProcess, worstTerrain;
    // Godot's pipeline compilations by cause (RenderingServer.RenderingInfo: while drawing, building the surface cache, loading
    // a mesh, optimizing in the background), as counted at the last frame and at the window's start
    readonly long[] pipelinesNow = new long[4], pipelinesAtWindow = new long[4];
    bool pipelinesRead;
    static readonly RenderingServer.RenderingInfo[] PipelineCauses =
    [
        RenderingServer.RenderingInfo.PipelineCompilationsDraw, RenderingServer.RenderingInfo.PipelineCompilationsSurface,
        RenderingServer.RenderingInfo.PipelineCompilationsMesh, RenderingServer.RenderingInfo.PipelineCompilationsSpecialization,
    ];
    TimeSpan gcPause = GC.GetTotalPauseDuration();
    int gen0 = GC.CollectionCount(0), gen1 = GC.CollectionCount(1), gen2 = GC.CollectionCount(2);
    long allocated = GC.GetTotalAllocatedBytes();

    /// <summary>
    /// For Godot, which makes a node type's objects itself in some cases.
    /// </summary>
    public MapViewStats() { }

    /// <param name="renderer">the map's renderer</param>
    /// <param name="driver">the match's tick driver, whose wait for the ticks after a drawing is reported; none outside a match</param>
    /// <param name="checkMissed">whether to count the objects missed by the batches (<see cref="CheckMissed"/>)</param>
    public MapViewStats(MapRenderer renderer, Sadk.Presentation.Simulation.SimDriver? driver = null, bool checkMissed = false)
    {
        CheckMissed = checkMissed;
        Name = "Stats";
        this.renderer = renderer;
        this.driver = driver;
        // after every other node's update, so a frame's sample holds the driver's advance of the same frame
        ProcessPriority = int.MaxValue - 1;
    }

    /// <summary>
    /// Whether each frame counts the objects a camera would see but which are not in their batches (the check that the
    /// notifiers answer in time; <c>missed=true</c>). It tests every object not drawn against the frustum, about 11,000 on
    /// MP_6P_ship_ahoi near the ground and twice in frames the mirror draws, which took two thirds of the main thread's
    /// time there (unoptimized build), so the frame times are measured without it.
    /// </summary>
    public bool CheckMissed { get; }

    /// <summary>
    /// Whether each window adds a <c>PASSES</c> line: the draws and primitives of the main view's and the mirror's visible and
    /// shadow passes apart (<c>RenderingServer.ViewportGetRenderInfo</c>), for telling which pass a kind of content costs in
    /// (<c>passes=true</c>).
    /// </summary>
    public bool Passes { get; init; }

    // the window's sums: (main, mirror) × (visible, shadow) × (draws, primitives)
    readonly double[] passSums = new double[8];
    int passFrames;

    public override void _EnterTree()
    {
        RenderingServer.FramePreDraw += OnPreDraw;
        RenderingServer.FramePostDraw += OnPostDraw;
        if (frameLog is null && FrameLogFromLaunch is { } path)
        {
            try
            {
                frameLog = new Sadk.Presentation.Diagnostics.FrameLog(path);
                (sampleGen0, sampleGen1, sampleGen2) = (GC.CollectionCount(0), GC.CollectionCount(1), GC.CollectionCount(2));
                (sampleAllocated, sampleJit) = (GC.GetTotalAllocatedBytes(), System.Runtime.JitInfo.GetCompilationTime(currentThread: true));
                sampleMainAllocated = GC.GetAllocatedBytesForCurrentThread();
                if (driver?.Host is Sadk.Session.SimHost host) sampleHandovers = host.Handovers;
                GD.Print($"core.game.stats: every frame recorded to {path}");
            }
            catch (Exception e) when (e is IOException or UnauthorizedAccessException or ArgumentException)
            {
                GD.PrintErr($"core.game.stats: the frame log {path} cannot be written: {e.Message}");
            }
        }
    }

    public override void _ExitTree()
    {
        RenderingServer.FramePreDraw -= OnPreDraw;
        RenderingServer.FramePostDraw -= OnPostDraw;
        if (frameLog is { } log)
        {
            frameLog = null;
            log.Dispose();
            if (log.Failure is { } failure) GD.PrintErr($"core.game.stats: the frame log failed: {failure}");
            else GD.Print($"core.game.stats: {log.Count} frames recorded");
        }
    }

    void OnPreDraw()
    {
        preDraw = System.Diagnostics.Stopwatch.GetTimestamp();
        if (postDraw != 0) betweenFrame += System.Diagnostics.Stopwatch.GetElapsedTime(postDraw, preDraw).TotalMilliseconds;
    }

    void OnPostDraw()
    {
        postDraw = System.Diagnostics.Stopwatch.GetTimestamp();
        if (preDraw != 0) drawingFrame += System.Diagnostics.Stopwatch.GetElapsedTime(preDraw, postDraw).TotalMilliseconds;
    }

    public override void _Ready()
    {
        RenderingServer.ViewportSetMeasureRenderTime(GetViewport().GetViewportRid(), true);
        RenderingServer.ViewportSetMeasureRenderTime(renderer.Environment.Mirror.GetViewportRid(), true);
    }

    /// <summary>
    /// From how many milliseconds on a frame gets a <c>LONG FRAME</c> line.
    /// </summary>
    public const double LongFrameMs = 50;

    // a frame of LongFrameMs or more, or one in which the graphics driver built pipelines while drawing or for the surface
    // cache (the two causes that hold a frame: a look drawn for the first time): its length, the engine's own times for it
    // (the set-up before the views are drawn, the two views' drawing on the processor) and the pipelines built by cause.
    // SLOW FRAME names the driver's share of a frame; this line the engine's, which no section of ours times
    void TakePipelines(double real, double gcMs)
    {
        Span<long> made = stackalloc long[4];
        for (int i = 0; i < 4; i++)
        {
            long total = (long)RenderingServer.GetRenderingInfo(PipelineCauses[i]);
            made[i] = total - pipelinesNow[i];
            pipelinesNow[i] = total;
        }
        if (!pipelinesRead)
        {
            pipelinesRead = true;
            pipelinesNow.CopyTo(pipelinesAtWindow, 0);
            return;
        }
        if (frameWindow.Settling || (made[0] + made[1] == 0 && real * 1000 < LongFrameMs)) return;
        GD.Print(string.Create(System.Globalization.CultureInfo.InvariantCulture,
            $"LONG FRAME t={frameWindow.Clock:0.0}s frame={real * 1000:0.0}ms setup={RenderingServer.GetFrameSetupTimeCpu():0.0}ms")
            + string.Create(System.Globalization.CultureInfo.InvariantCulture,
                $" main cpu={RenderingServer.ViewportGetMeasuredRenderTimeCpu(GetViewport().GetViewportRid()):0.0}ms mirror cpu={RenderingServer.ViewportGetMeasuredRenderTimeCpu(renderer.Environment.Mirror.GetViewportRid()):0.0}ms")
            + $" pipelines draw/surface/mesh/background={made[0]}/{made[1]}/{made[2]}/{made[3]}"
            + string.Create(System.Globalization.CultureInfo.InvariantCulture, $" gc={gcMs:0.0}ms"));
    }

    // the window's pipeline compilations by cause
    string PipelinesLine()
    {
        var line = $" pipelines draw/surface/mesh/background={pipelinesNow[0] - pipelinesAtWindow[0]}/{pipelinesNow[1] - pipelinesAtWindow[1]}/{pipelinesNow[2] - pipelinesAtWindow[2]}/{pipelinesNow[3] - pipelinesAtWindow[3]}";
        pipelinesNow.CopyTo(pipelinesAtWindow, 0);
        return line;
    }

    // the frame's draws and primitives per view and pass
    void TakePasses()
    {
        var views = new[] { GetViewport().GetViewportRid(), renderer.Environment.Mirror.GetViewportRid() };
        for (int v = 0; v < 2; v++)
        {
            int k = v * 4;
            passSums[k] += RenderingServer.ViewportGetRenderInfo(views[v], RenderingServer.ViewportRenderInfoType.Visible, RenderingServer.ViewportRenderInfo.DrawCallsInFrame);
            passSums[k + 1] += RenderingServer.ViewportGetRenderInfo(views[v], RenderingServer.ViewportRenderInfoType.Visible, RenderingServer.ViewportRenderInfo.PrimitivesInFrame);
            passSums[k + 2] += RenderingServer.ViewportGetRenderInfo(views[v], RenderingServer.ViewportRenderInfoType.Shadow, RenderingServer.ViewportRenderInfo.DrawCallsInFrame);
            passSums[k + 3] += RenderingServer.ViewportGetRenderInfo(views[v], RenderingServer.ViewportRenderInfoType.Shadow, RenderingServer.ViewportRenderInfo.PrimitivesInFrame);
        }
        passFrames++;
    }

    // the window's mean draws and primitives per view and pass
    string PassesLine()
    {
        var c = System.Globalization.CultureInfo.InvariantCulture;
        double n = Math.Max(1, passFrames);
        var line = string.Create(c, $"PASSES t={frameWindow.Clock:0.0}s main visible draws={passSums[0] / n:0} primitives={passSums[1] / n:0}")
                   + string.Create(c, $" shadow draws={passSums[2] / n:0} primitives={passSums[3] / n:0}")
                   + string.Create(c, $" | mirror visible draws={passSums[4] / n:0} primitives={passSums[5] / n:0}")
                   + string.Create(c, $" shadow draws={passSums[6] / n:0} primitives={passSums[7] / n:0}");
        Array.Clear(passSums);
        passFrames = 0;
        return line;
    }

    public override void _Process(double delta)
    {
        using var timedFrame = Sadk.Presentation.Simulation.FrameProfile.Time(this, "_Process");
        double real = PresentationClock.Current.RealDelta;
        var layer = renderer.Layer<ObjectLayer>();
        var counters = layer?.TakeCounters() ?? default;
        var terrain = renderer.Layer<Terrain.TerrainLayer>();
        var tc = terrain?.TakeCounters() ?? default;
        var pause = GC.GetTotalPauseDuration();
        double gcMs = (pause - gcPause).TotalMilliseconds;
        gcPause = pause;
        if (frameLog is not null) Sample(real, gcMs);
        // the collector's pause inside the window's longest frame beside the window's longest pause: the two maxima can be
        // different frames, and only the first says whether the long frame was the collector's
        bool counted = frameWindow.Add(real, gcMs);
        TakePipelines(real, gcMs);
        if (!counted)
        {
            (gen0, gen1, gen2, allocated) = (GC.CollectionCount(0), GC.CollectionCount(1), GC.CollectionCount(2), GC.GetTotalAllocatedBytes());
            betweenFrame = drawingFrame = 0;
            MarkDriver();
            return;
        }
        if (Passes) TakePasses();
        terrainMs += tc.Milliseconds;
        worstProcess = Math.Max(worstProcess, Performance.GetMonitor(Performance.Monitor.TimeProcess) * 1000);
        between += betweenFrame;
        drawing += drawingFrame;
        betweenFrame = drawingFrame = 0;
        setup += RenderingServer.GetFrameSetupTimeCpu();
        worstTerrain = Math.Max(worstTerrain, tc.Milliseconds);
        var main = GetViewport().GetViewportRid();
        var mirror = renderer.Environment.Mirror.GetViewportRid();
        mainCpu += RenderingServer.ViewportGetMeasuredRenderTimeCpu(main);
        mainGpu += RenderingServer.ViewportGetMeasuredRenderTimeGpu(main);
        mirrorCpu += RenderingServer.ViewportGetMeasuredRenderTimeCpu(mirror);
        mirrorGpu += RenderingServer.ViewportGetMeasuredRenderTimeGpu(mirror);
        draws += Performance.GetMonitor(Performance.Monitor.RenderTotalDrawCallsInFrame);
        primitives += Performance.GetMonitor(Performance.Monitor.RenderTotalPrimitivesInFrame);
        objects += Performance.GetMonitor(Performance.Monitor.RenderTotalObjectsInFrame);
        changes += counters.Changes;
        uploads += counters.Uploads;
        bookkeeping += counters.Milliseconds;
        if (layer is not null && CheckMissed)
        {
            int m = layer.Missed(frustum.Read(renderer.Camera));
            missed += m;
            missedMost = Math.Max(missedMost, m);
            if (renderer.Environment.Mirror.BoxesInView > 0 && renderer.Environment.Mirror.GetCamera3D() is { } mirrorCamera)
            {
                int mm = layer.Missed(frustum.Read(mirrorCamera));
                mirrorMissed += mm;
                mirrorMissedMost = Math.Max(mirrorMissedMost, mm);
            }
        }
        if (!frameWindow.Full) return;
        double n = frameWindow.Frames, window = frameWindow.Seconds;
        var (withVisual, inView, inBatches) = layer?.Visibility() ?? default;
        var c = System.Globalization.CultureInfo.InvariantCulture;
        int g0 = GC.CollectionCount(0), g1 = GC.CollectionCount(1), g2 = GC.CollectionCount(2);
        long bytes = GC.GetTotalAllocatedBytes();
        GD.Print(string.Create(c, $"STATS t={frameWindow.Clock:0.0}s fps={n / window:0.0} worst frame={frameWindow.WorstFrameMs:0.0}ms process={worstProcess:0.0}ms between={between / n:0.0}ms drawing={drawing / n:0.0}ms sim={((driver?.Host?.TickTotalMs ?? 0) - tickMsAt) / (window * 10):0}% ticks/frame={((driver?.TicksTotal ?? 0) - ticksAt) / n:0.0} owed/frame={((driver?.OwedTotal ?? 0) - owedAt) / n:0.0} consumers={((driver?.ConsumersTotalMs ?? 0) - consumersAt) / n:0.0}ms publish={((driver?.Host?.PublishTotalMs ?? 0) - publishAt) / n:0.00}ms setup={setup / n:0.0}ms terrain={worstTerrain:0.00}ms")
                 + string.Create(c, $" gc={frameWindow.WorstGcMs:0.0}ms gc in worst frame={frameWindow.WorstFrameGcMs:0.0}ms gen0/1/2={g0 - gen0}/{g1 - gen1}/{g2 - gen2} alloc={(bytes - allocated) / 1048576.0 / window:0.0}MB/s heap={GC.GetGCMemoryInfo().HeapSizeBytes / 1048576.0:0}MB")
                 + MemoryLine()
                 + PipelinesLine()
                 + string.Create(c, $" main cpu={mainCpu / n:0.00}ms gpu={mainGpu / n:0.00}ms")
                 + string.Create(c, $" mirror cpu={mirrorCpu / n:0.00}ms gpu={mirrorGpu / n:0.00}ms draws={draws / n:0} primitives={primitives / n:0}")
                 + string.Create(c, $" instances={objects / n:0} | map objects in batches={inBatches}/{withVisual} in view={inView}")
                 + string.Create(c, $" changes/frame={changes / n:0.0} uploads/frame={uploads / n:0.0} bookkeeping={bookkeeping / n:0.000}ms/frame")
                 + (CheckMissed ? string.Create(c, $" missed main={missedMost}/{missed / n:0.0} mirror={mirrorMissedMost}/{mirrorMissed / n:0.0}") : "")
                 + OcclusionLine()
                 + TerrainLine(terrain, n));
        if (Passes) GD.Print(PassesLine());
        frameWindow.Reset();
        missedMost = mirrorMissedMost = 0;
        MarkDriver();
        between = drawing = setup = mainCpu = mainGpu = mirrorCpu = mirrorGpu = draws = primitives = objects = changes = uploads = bookkeeping = 0;
        missed = mirrorMissed = 0;
        terrainMs = 0;
        worstProcess = worstTerrain = 0;
        (gen0, gen1, gen2, allocated) = (g0, g1, g2, bytes);
        // the window's frames go to the file on the log's own thread
        frameLog?.Flush();
    }

    /// <summary>
    /// The launch option <c>--frame-log=&lt;file&gt;</c> (after Godot's <c>--</c>): with the statistics on, every frame of the
    /// match is recorded (<see cref="Sadk.Presentation.Diagnostics.FrameLog"/>) and written to the file as comma-separated
    /// lines; null without it.
    /// </summary>
    public static string? FrameLogFromLaunch
    {
        get
        {
            foreach (var a in OS.GetCmdlineUserArgs())
                if (a.StartsWith("--frame-log=", StringComparison.Ordinal) && a.Length > "--frame-log=".Length) return a["--frame-log=".Length..];
            return null;
        }
    }

    Sadk.Presentation.Diagnostics.FrameLog? frameLog;
    // the values at the last sample: collections per generation, bytes allocated, the main thread's compile time, the host's
    // hand-over counts
    int sampleGen0, sampleGen1, sampleGen2;
    long sampleAllocated, sampleMainAllocated;
    TimeSpan sampleJit;
    Sadk.Session.HandoverCounts sampleHandovers;

    // this frame's sample: numbers only (FrameSample), the driver's measurement of its advance in this frame (the node runs after
    // the others, ProcessPriority) and the host's hand-over counts since the last sample
    void Sample(double real, double gcMs)
    {
        int g0 = GC.CollectionCount(0), g1 = GC.CollectionCount(1), g2 = GC.CollectionCount(2);
        long bytes = GC.GetTotalAllocatedBytes();
        long mainBytes = GC.GetAllocatedBytesForCurrentThread();
        var jit = System.Runtime.JitInfo.GetCompilationTime(currentThread: true);
        var s = new Sadk.Presentation.Diagnostics.FrameSample
        {
            Timestamp = System.Diagnostics.Stopwatch.GetTimestamp(),
            ProcessFrame = Godot.Engine.GetProcessFrames(),
            RealMs = (float)(real * 1000),
            GcMs = (float)gcMs,
            Gen0 = g0 - sampleGen0, Gen1 = g1 - sampleGen1, Gen2 = g2 - sampleGen2,
            Allocated = bytes - sampleAllocated,
            MainAllocated = mainBytes - sampleMainAllocated,
            JitMs = (float)(jit - sampleJit).TotalMilliseconds,
            DrawingMs = (float)drawingFrame,
            DriverFrame = -1,
        };
        (sampleGen0, sampleGen1, sampleGen2, sampleAllocated, sampleMainAllocated, sampleJit) = (g0, g1, g2, bytes, mainBytes, jit);
        if (driver is not null)
        {
            var d = driver.LastFrame;
            s.DriverFrame = (long)d.ProcessFrame;
            (s.WaitingBefore, s.KeptBackBefore, s.Records, s.Ticks, s.Owed) = (d.WaitingBefore, d.KeptBackBefore, d.Records, d.Ticks, d.Owed);
            (s.AdvanceMs, s.ConsumersMs) = ((float)d.AdvanceMs, (float)d.ConsumersMs);
            if (driver.Host is Sadk.Session.SimHost host)
            {
                var h = host.Handovers;
                s.KeepBacks = (int)(h.KeepBacks - sampleHandovers.KeepBacks);
                s.Thinned = (int)(h.Thinned - sampleHandovers.Thinned);
                s.ThinnedAgain = (int)(h.ThinnedAgain - sampleHandovers.ThinnedAgain);
                s.CompactedArrays = (int)(h.CompactedArrays - sampleHandovers.CompactedArrays);
                s.SamplesCopied = h.SamplesCopied - sampleHandovers.SamplesCopied;
                s.Releases = (int)(h.Releases - sampleHandovers.Releases);
                sampleHandovers = h;
            }
        }
        frameLog!.Add(s);
    }

    // the process's memory beside the managed heap: its resident set, Godot's own allocations, its objects and resources and the
    // video memory, so a growth shows whose it is (the managed heap, Godot objects or resources a layer keeps, the GPU)
    static string MemoryLine()
    {
        var c = System.Globalization.CultureInfo.InvariantCulture;
        return string.Create(c, $" rss={System.Environment.WorkingSet / 1048576.0:0}MB godot={Performance.GetMonitor(Performance.Monitor.MemoryStatic) / 1048576.0:0}MB")
               + string.Create(c, $" objects={Performance.GetMonitor(Performance.Monitor.ObjectCount):0} resources={Performance.GetMonitor(Performance.Monitor.ObjectResourceCount):0}")
               + string.Create(c, $" nodes={Performance.GetMonitor(Performance.Monitor.ObjectNodeCount):0} orphans={Performance.GetMonitor(Performance.Monitor.ObjectOrphanNodeCount):0}")
               + string.Create(c, $" vram={Performance.GetMonitor(Performance.Monitor.RenderVideoMemUsed) / 1048576.0:0}MB");
    }

    // the ground shading's work in the window (its bakes and updates on the workers, the uploads on the main thread)
    string OcclusionLine()
    {
        if (renderer.Layer<Terrain.GroundOcclusionLayer>()?.TakeCounters() is not { } o || o.Bakes + o.Updates == 0) return "";
        var c = System.Globalization.CultureInfo.InvariantCulture;
        return string.Create(c, $" | occlusion bakes={o.Bakes} updates={o.Updates} texels={o.UpdateTexels} worker={o.BakeMilliseconds + o.UpdateMilliseconds:0}ms upload={o.UploadMilliseconds:0.0}ms");
    }

    // the terrain's levels (renderer.md §10.3): blocks per level, the quads drawn per level and their triangles, the map data's
    // textures and the baked normals, and the main thread's milliseconds per frame (choosing the levels, the instance lists)
    string TerrainLine(Terrain.TerrainLayer? terrain, double n)
    {
        if (terrain?.Chain is not { } chain) return "";
        var st = terrain.State();
        var c = System.Globalization.CultureInfo.InvariantCulture;
        string levels = string.Join("/", st.BlocksPerLevel);
        return string.Create(c, $" | terrain {chain.Detail} levels {string.Join("/", chain.Resolutions)} blocks {levels}")
               + string.Create(c, $" quads={string.Join("/", st.QuadsPerLevel)} triangles={st.Triangles} lists={st.Nodes} data={st.DataBytes / 1048576.0:0.0}MB normals={terrain.NormalTextureBytes / 1048576.0:0.0}MB kept={terrain.KeptBytes / 1048576.0:0.0}MB")
               + string.Create(c, $" ms/frame={terrainMs / n:0.000}");
    }
}
