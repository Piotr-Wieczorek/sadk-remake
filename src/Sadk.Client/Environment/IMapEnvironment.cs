using Sadk.Engine;

namespace Core.Game.Rendering;

/// <summary>
/// The environment of the shown map as the other layers, the match and the map editor read and steer it (docs/remake/renderer.md
/// §2.2, §11.3): the light and the remake's additions blended at the camera's focus this frame (the weather, the sky's values),
/// the hour of the map's day, the clock the day and the spells run on, the seed of the random spells, and what a viewer of the
/// map sets (the map editor: the point the zones are blended at, the fog off, the preview's second and hour, everything shown).
/// core.game's map layer <c>core.game.environment</c> serves it; a mod's layer that serves it instead, or a wrap of it
/// (<see cref="MapServices"/>), drives the weather and the day for core.game's layers and the editor's controls too.
/// <code><![CDATA[
/// ctx.Register(MapServices.Registry, "mymod.dusk", MapServices.Of<IMapEnvironment>((renderer, below) => below is null ? null : new Dusk(below)));
/// ]]></code>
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
    /// Whether the day and the weather are shown whatever the player's options say (the map editor sets it while it is open).
    /// </summary>
    bool ShowAll { get; set; }

    /// <summary>
    /// The light, background and fog blended at the focus in the last frame (the map's environment and its zones,
    /// <c>MapEnvData::Update</c> S 006ae700).
    /// </summary>
    [ModApi(Since = "0.4")]
    EnvValues Current => default;

    /// <summary>
    /// The hour of the map's day in the last frame, or null when the map has no day or it is not shown.
    /// </summary>
    [ModApi(Since = "0.4")]
    float? Hour => null;

    /// <summary>
    /// Where the zones are blended instead of the camera's focus point, in the original's x, z, or null for the focus (the map
    /// editor's probe: the environment at the cursor). An environment without one ignores it.
    /// </summary>
    [ModApi(Since = "0.4")]
    (float X, float Z)? Probe { get => null; set { } }

    /// <summary>
    /// Draws the blended light without its fog while true (the map editor's View, Fog off). An environment without the switch
    /// ignores it.
    /// </summary>
    [ModApi(Since = "0.4")]
    bool NoFog { get => false; set { } }

    /// <summary>
    /// The second of a match shown while no <see cref="Clock"/> runs (the map editor's preview of the day and the weather).
    /// </summary>
    [ModApi(Since = "0.4")]
    double Preview { get => 0; set { } }

    /// <summary>
    /// An hour shown instead of the clock's while no <see cref="Clock"/> runs (the map editor's chosen hour of the day), or null.
    /// </summary>
    [ModApi(Since = "0.4")]
    float? HourShown { get => null; set { } }

    /// <summary>
    /// Takes up the shown map's environment again after it changed (<c>MapData.Environment</c> replaced, or its sky dome or the
    /// light's direction edited).
    /// </summary>
    [ModApi(Since = "0.4")]
    void Refresh() { }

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
