using Core.Game.Rendering.Objects;
using Godot;

namespace Core.Game.Rendering;

/// <summary>
/// The map view's statistics (<c>core.game.mapview?stats=true</c>; renderer.md §20): after three seconds to settle, every
/// two seconds of real time one log line with the averages since the last: frames per second, the longest frame (real
/// time), the longest process step and the terrain's longest main-thread share of a frame (rebuild stutter), the .NET garbage
/// collector's longest pause in a frame, its collections per generation, the managed bytes allocated per second (the
/// workers' allocations pause the main thread too) and the managed heap's size after the last collection, the main view's and the
/// mirror's CPU and GPU render time as Godot measures them (<c>ViewportSetMeasureRenderTime</c>), draw calls, primitives
/// and objects of the frame, and the map objects' visibility (renderer.md §4.7): in batches against those with a
/// notifier, in view, changes and batch uploads per frame, the milliseconds per frame their bookkeeping took, and the
/// objects the main camera (and the mirror's, in frames it draws) would see but which were not in their batches (the
/// most in one frame and the average).
/// </summary>
public sealed partial class MapViewStats : Node
{
    const double Settle = 3, Window = 2;

    readonly MapRenderer renderer = null!;
    readonly Sadk.Presentation.Rendering.FrustumPlanes frustum = new();
    double clock, window;
    int frames;
    double mainCpu, mainGpu, mirrorCpu, mirrorGpu, draws, primitives, objects, changes, uploads, bookkeeping, missed, mirrorMissed;
    int missedMost, mirrorMissedMost;
    double terrainRebuilds, terrainMs, terrainBuilt, terrainReused, terrainRebuilt;
    // the view's jumps in the window and the longest a jump's levels took to build
    int terrainJumps;
    double worstJump;
    // the longest frame of the window (real time), the longest process step and the terrain's longest main-thread share
    double worstFrame, worstProcess, worstTerrain;
    // the collector's longest pause in one frame of the window, and where the window started (pauses, collections, bytes)
    double worstGc;
    TimeSpan gcPause = GC.GetTotalPauseDuration();
    int gen0 = GC.CollectionCount(0), gen1 = GC.CollectionCount(1), gen2 = GC.CollectionCount(2);
    long allocated = GC.GetTotalAllocatedBytes();

    /// <summary>
    /// For Godot, which makes a node type's objects itself in some cases.
    /// </summary>
    public MapViewStats() { }

    public MapViewStats(MapRenderer renderer)
    {
        Name = "Stats";
        this.renderer = renderer;
    }

    public override void _Ready()
    {
        RenderingServer.ViewportSetMeasureRenderTime(GetViewport().GetViewportRid(), true);
        RenderingServer.ViewportSetMeasureRenderTime(renderer.Environment.Mirror.GetViewportRid(), true);
    }

    public override void _Process(double delta)
    {
        double real = PresentationClock.Current.RealDelta;
        clock += real;
        var layer = renderer.Layer<ObjectLayer>();
        var counters = layer?.TakeCounters() ?? default;
        var terrain = renderer.Layer<Terrain.TerrainLayer>();
        var tc = terrain?.TakeCounters() ?? default;
        var pause = GC.GetTotalPauseDuration();
        double gcMs = (pause - gcPause).TotalMilliseconds;
        gcPause = pause;
        if (clock < Settle)
        {
            (gen0, gen1, gen2, allocated) = (GC.CollectionCount(0), GC.CollectionCount(1), GC.CollectionCount(2), GC.GetTotalAllocatedBytes());
            return;
        }
        worstGc = Math.Max(worstGc, gcMs);
        terrainRebuilds += tc.Rebuilds;
        terrainMs += tc.Milliseconds;
        worstFrame = Math.Max(worstFrame, real * 1000);
        worstProcess = Math.Max(worstProcess, Performance.GetMonitor(Performance.Monitor.TimeProcess) * 1000);
        worstTerrain = Math.Max(worstTerrain, tc.Milliseconds);
        terrainBuilt += tc.Built;
        terrainReused += tc.Reused;
        terrainRebuilt += tc.Rebuilt;
        terrainJumps += tc.Jumps;
        worstJump = Math.Max(worstJump, tc.LongestJumpMilliseconds);
        var main = GetViewport().GetViewportRid();
        var mirror = renderer.Environment.Mirror.GetViewportRid();
        frames++;
        window += real;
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
        if (layer is not null)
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
        if (window < Window) return;
        double n = frames;
        var (withVisual, inView, inBatches) = layer?.Visibility() ?? default;
        var c = System.Globalization.CultureInfo.InvariantCulture;
        int g0 = GC.CollectionCount(0), g1 = GC.CollectionCount(1), g2 = GC.CollectionCount(2);
        long bytes = GC.GetTotalAllocatedBytes();
        GD.Print(string.Create(c, $"STATS t={clock:0.0}s fps={n / window:0.0} worst frame={worstFrame:0.0}ms process={worstProcess:0.0}ms terrain={worstTerrain:0.00}ms")
                 + string.Create(c, $" gc={worstGc:0.0}ms gen0/1/2={g0 - gen0}/{g1 - gen1}/{g2 - gen2} alloc={(bytes - allocated) / 1048576.0 / window:0.0}MB/s heap={GC.GetGCMemoryInfo().HeapSizeBytes / 1048576.0:0}MB")
                 + MemoryLine()
                 + string.Create(c, $" main cpu={mainCpu / n:0.00}ms gpu={mainGpu / n:0.00}ms")
                 + string.Create(c, $" mirror cpu={mirrorCpu / n:0.00}ms gpu={mirrorGpu / n:0.00}ms draws={draws / n:0} primitives={primitives / n:0}")
                 + string.Create(c, $" instances={objects / n:0} | map objects in batches={inBatches}/{withVisual} in view={inView}")
                 + string.Create(c, $" changes/frame={changes / n:0.0} uploads/frame={uploads / n:0.0} bookkeeping={bookkeeping / n:0.000}ms/frame")
                 + string.Create(c, $" missed main={missedMost}/{missed / n:0.0} mirror={mirrorMissedMost}/{mirrorMissed / n:0.0}")
                 + OcclusionLine()
                 + TerrainLine(terrain, n));
        frames = missedMost = mirrorMissedMost = 0;
        window = mainCpu = mainGpu = mirrorCpu = mirrorGpu = draws = primitives = objects = changes = uploads = bookkeeping = 0;
        missed = mirrorMissed = 0;
        terrainRebuilds = terrainMs = terrainBuilt = terrainReused = terrainRebuilt = worstJump = 0;
        terrainJumps = 0;
        worstFrame = worstProcess = worstTerrain = worstGc = 0;
        (gen0, gen1, gen2, allocated) = (g0, g1, g2, bytes);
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

    // the terrain's levels (renderer.md §10.3): blocks per level, what is drawn, the vertex buffers, and per frame the
    // meshes rebuilt, the main thread's milliseconds for that and the levels built on workers; the view's jumps in the window
    // with the longest time a jump's levels took to build on the main thread
    string TerrainLine(Terrain.TerrainLayer? terrain, double n)
    {
        if (terrain?.Chain is not { } chain) return "";
        var st = terrain.State();
        var c = System.Globalization.CultureInfo.InvariantCulture;
        string levels = string.Join("/", st.BlocksPerLevel);
        return string.Create(c, $" | terrain {chain.Detail} levels {string.Join("/", chain.Resolutions)} blocks {levels}")
               + string.Create(c, $" vertices={st.Vertices} triangles={st.Triangles} buffers={st.GpuBytes / 1048576.0:0.0}MB normals={terrain.NormalTextureBytes / 1048576.0:0.0}MB")
               + string.Create(c, $" cached={st.Cached} ({st.CpuVertices / 1000}k vertices, {st.CpuBytes / 1048576.0:0.0}MB) cache={st.Stage} kept={st.KeptLevels} ({st.KeptBytes / 1048576.0:0.0}MB)")
               + string.Create(c, $" reused/built={terrainReused / n:0.0}/{terrainRebuilt / n:0.0} per frame rebuilds/frame={terrainRebuilds / n:0.00}")
               + string.Create(c, $" ms/frame={terrainMs / n:0.000} built/frame={terrainBuilt / n:0.00} jumps={terrainJumps} worst jump={worstJump:0.0}ms");
    }
}
