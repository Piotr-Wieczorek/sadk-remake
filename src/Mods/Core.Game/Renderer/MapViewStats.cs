using Core.Game.Rendering.Objects;
using Godot;

namespace Core.Game.Rendering;

/// <summary>
/// The map view's statistics (<c>core.game.mapview?stats=true</c>; renderer.md §20): after three seconds to settle, every
/// two seconds of real time one log line with the averages since the last: frames per second, the main view's and the
/// mirror's CPU and GPU render time as Godot measures them (<c>ViewportSetMeasureRenderTime</c>), draw calls, primitives
/// and objects of the frame, and the map objects' visibility (renderer.md §4.7): in batches against those with a
/// notifier, in view, changes and batch uploads per frame, and the milliseconds per frame their bookkeeping took.
/// </summary>
public sealed partial class MapViewStats : Node
{
    const double Settle = 3, Window = 2;

    readonly MapRenderer renderer = null!;
    double clock, window;
    int frames;
    double mainCpu, mainGpu, mirrorCpu, mirrorGpu, draws, primitives, objects, changes, uploads, bookkeeping;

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
        if (clock < Settle) return;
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
        if (window < Window) return;
        double n = frames;
        var (withVisual, inView, inBatches) = layer?.Visibility() ?? default;
        var c = System.Globalization.CultureInfo.InvariantCulture;
        GD.Print(string.Create(c, $"STATS t={clock:0.0}s fps={n / window:0.0} main cpu={mainCpu / n:0.00}ms gpu={mainGpu / n:0.00}ms")
                 + string.Create(c, $" mirror cpu={mirrorCpu / n:0.00}ms gpu={mirrorGpu / n:0.00}ms draws={draws / n:0} primitives={primitives / n:0}")
                 + string.Create(c, $" instances={objects / n:0} | map objects in batches={inBatches}/{withVisual} in view={inView}")
                 + string.Create(c, $" changes/frame={changes / n:0.0} uploads/frame={uploads / n:0.0} bookkeeping={bookkeeping / n:0.000}ms/frame"));
        frames = 0;
        window = mainCpu = mainGpu = mirrorCpu = mirrorGpu = draws = primitives = objects = changes = uploads = bookkeeping = 0;
    }
}
