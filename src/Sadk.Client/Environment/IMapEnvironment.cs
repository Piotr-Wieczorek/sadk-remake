using Sadk.Engine;

namespace Core.Game.Rendering;

/// <summary>
/// The environment of the shown map as the other layers and the match read it (docs/remake/renderer.md §2.2, §11.3): the
/// remake's additions blended at the camera's focus this frame (the weather, the sky's values), the clock the day and the spells
/// run on, and the seed of the random spells. core.game's <see cref="MapEnvironmentLayer"/> serves it; a mod's layer that serves
/// it instead (<see cref="MapServices"/>) drives the weather and the day for core.game's layers too.
/// </summary>
[ModApi(Since = "0.3")]
public interface IMapEnvironment
{
    /// <summary>
    /// The additions blended at the focus in the last frame: the weather's kinds and wind, the sky's colour overhead, the exposure,
    /// the sun's disc.
    /// </summary>
    ExtraValues Extras { get; }

    /// <summary>
    /// Whether the day and the weather are shown whatever the player's options say (the map editor).
    /// </summary>
    bool ShowAll { get; }

    /// <summary>
    /// The seconds of the match's clock the day and the spells run on (the simulation's tick and the frame's fraction; a match
    /// part sets it); null: the preview's seconds.
    /// </summary>
    Func<double>? Clock { get; set; }

    /// <summary>
    /// The seed the random weather spells are drawn from (<see cref="WeatherPlan.SeedOf"/>).
    /// </summary>
    ulong WeatherSeed { get; set; }
}
