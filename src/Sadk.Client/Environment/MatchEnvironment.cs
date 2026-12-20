namespace Core.Game.Rendering;

/// <summary>
/// The match's part of the map's day and weather (docs/remake/renderer.md §11.3, map-editor.md §3.3): it hands the map's environment
/// (<see cref="IMapEnvironment"/>) the match's clock (the tick and the frame's share of the next, times the tick's length: the simulation's time, which a
/// replay and a loaded save run again) and the match's weather seed (<see cref="WeatherPlan.SeedOf"/> from the setup's seeds and the
/// map's identity), so every player of a match sees the same hour and the same rain, and nothing of it is saved. Registered by
/// core.game as a match part any mod could register (<see cref="MatchParts"/>).
/// </summary>
public static class MatchEnvironment
{
    /// <summary>
    /// The part's name (<see cref="MatchParts.Registry"/>; <see cref="BaseMatchParts.Order.Environment"/>).
    /// </summary>
    public const string PartName = "core.game.environment";

    /// <summary>
    /// Installs the part in a match: the clock and the seed set; its undo takes the clock back.
    /// </summary>
    public static IDisposable? Install(MatchContext c)
    {
        if (c.Renderer.Services.Get<IMapEnvironment>() is not { } layer) return null;
        var host = c.Host;
        layer.Clock = () =>
        {
            var k = host.Clock;
            return Math.Max(0, (k.Tick + k.Alpha(false)) * k.TickInterval);
        };
        layer.WeatherSeed = WeatherPlan.SeedOf(c.Setup.RandomSeed, c.Setup.GameSeed, c.Setup.MatchSeed, c.Map.Map.Info.Guid);
        return new Undo(() => layer.Clock = null);
    }
}
