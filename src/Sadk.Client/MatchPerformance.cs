using System.Globalization;
using Godot;
using Sadk.Presentation.Diagnostics;
using Sadk.Presentation.Rendering;
using Sadk.Presentation.Simulation;

namespace Core.Game.Rendering;

/// <summary>
/// A match's rows in the performance display (<see cref="PerformanceHud"/>): how many ticks a second the simulation runs
/// and what one costs on its thread, how busy that thread is, what the main thread spends waiting for a tick and taking
/// over the ticks' changes (sim-boundary.md §4.3), and the mirror view's time on the graphics processor, which the display
/// adds to the main view's.
/// </summary>
sealed class MatchPerformance : IPerformanceSource
{
    readonly SimDriver driver;
    readonly IMatchDriver match;
    readonly Rid mirror;
    long ticksAt;
    double tickMsAt, consumersAt;

    /// <param name="driver">the match's tick driver node (the ticks run, the consumers' time)</param>
    /// <param name="match">the match's driver service (the time per tick, the ticks owed)</param>
    /// <param name="renderer">the match's renderer (its mirror view is timed while the match runs)</param>
    public MatchPerformance(SimDriver driver, IMatchDriver match, MapRenderer renderer)
    {
        this.driver = driver;
        this.match = match;
        mirror = renderer.Environment.Mirror.GetViewportRid();
        RenderingServer.ViewportSetMeasureRenderTime(mirror, true);
        Mark();
    }

    public string Title => "Simulation";

    public double ExtraGpuMs => RenderingServer.ViewportGetMeasuredRenderTimeGpu(mirror);

    void Mark()
    {
        ticksAt = driver.TicksTotal;
        tickMsAt = match.TickTotalMs;
        consumersAt = driver.ConsumersTotalMs;
    }

    public void Sample(double seconds, List<PerformanceRow> rows)
    {
        var c = CultureInfo.InvariantCulture;
        long ticks = driver.TicksTotal - ticksAt;
        double tickMs = match.TickTotalMs - tickMsAt;
        rows.Add(new("Ticks per second", string.Create(c, $"{ticks / seconds:0.0}")));
        rows.Add(new("One tick", ticks > 0 ? string.Create(c, $"{tickMs / ticks:0.00} ms") : "-"));
        float busy = (float)Math.Clamp(tickMs / (seconds * 1000), 0, 1);
        rows.Add(new("Simulation thread busy", string.Create(c, $"{busy * 100:0} %"), busy));
        rows.Add(new("Due ticks not run", string.Create(c, $"{match.Owed}")));
        rows.Add(new("Taking over tick changes", string.Create(c, $"{(driver.ConsumersTotalMs - consumersAt) / seconds:0.0} ms/s")));
        rows.Add(new("Mirror view (GPU)", string.Create(c, $"{ExtraGpuMs:0.0} ms")));
        Mark();
    }
}
