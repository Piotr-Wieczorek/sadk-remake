namespace Sadk.Presentation.Diagnostics;

/// <summary>
/// One row a part of the game adds to the performance display (<see cref="PerformanceHud"/>): a label, its value as text
/// and, when the value is a share of something, a bar.
/// </summary>
/// <param name="Label">the row's label, plain text (the display is not translated)</param>
/// <param name="Value">the value as shown</param>
/// <param name="Fraction">the bar's fill, 0 to 1; negative for a row without a bar</param>
[Sadk.Engine.ModApi(Since = "0.4")]
public readonly record struct PerformanceRow(string Label, string Value, float Fraction = -1f);

/// <summary>
/// A part of the game that has numbers of its own for the performance display: a match its simulation's, an editor its
/// tools', a mod whatever it runs. The display shows the engine's own numbers on every screen and, under them, the rows of
/// every source registered at the moment (<see cref="PerformanceHud.Sources"/>).
/// <code><![CDATA[
/// sealed class PathfinderLoad(MyPathfinder finder) : IPerformanceSource
/// {
///     long searchesAt;
///     public string Title => "My pathfinder";
///     public void Sample(double seconds, List<PerformanceRow> rows)
///     {
///         rows.Add(new("Searches", $"{(finder.Searches - searchesAt) / seconds:0} per second"));
///         searchesAt = finder.Searches;
///     }
/// }
/// // while the mod's match runs:
/// c.Registries.Register(PerformanceHud.Sources, "mymod.pathfinder", new PathfinderLoad(finder), owner: "mymod");
/// ]]></code>
/// </summary>
[Sadk.Engine.ModApi(Since = "0.4")]
public interface IPerformanceSource
{
    /// <summary>
    /// The heading over the source's rows, plain text (the display is not translated).
    /// </summary>
    string Title { get; }

    /// <summary>
    /// Adds the source's rows for the time since its last call. Called on the main thread about twice a second, and only
    /// while the display shows, so a source that reports rates keeps the totals it last saw and divides by
    /// <paramref name="seconds"/>.
    /// </summary>
    /// <param name="seconds">the real time since the last call (since the display opened, at the first)</param>
    /// <param name="rows">the list to add to</param>
    void Sample(double seconds, List<PerformanceRow> rows);

    /// <summary>
    /// The milliseconds a frame the graphics processor spends on views of the source's own (a mirror, a preview), which
    /// the display adds to the main view's when it says what limits the frame rate; 0 without such a view.
    /// </summary>
    double ExtraGpuMs => 0;
}
