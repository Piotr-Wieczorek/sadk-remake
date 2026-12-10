using Sadk.Engine.Mods;

namespace Core.Game;

/// <summary>
/// core.game's match settings (mods.md §6.2, <see cref="SettingScope.Match"/>): the remake's changes of taste to the original's
/// rules, each off by default, so a match runs the original's rule unless it is switched on. They are part of the match (saved,
/// logged and checksummed with the rules they change; <c>World.MatchSettings</c>): a match starts with the options' values and
/// keeps them; a change applies from the next match. Declared by <see cref="CoreGameMod"/>; the options show them in core.game's
/// section <c>game</c> (<c>!GAME</c>) on the engine's game tab, labelled by <c>!core.game.&lt;name&gt;</c>.
/// </summary>
public sealed class CoreGameMatchSettings : ISettingsStage
{
    /// <summary>
    /// <c>core.game.longWaterStreets</c>: <see cref="Net.WaterStreetsByLength"/> on or off (off).
    /// </summary>
    public const string LongWaterStreets = "longWaterStreets";

    /// <summary>
    /// <c>core.game.waterStreetLength</c>: the most water cells a water street of <see cref="Net.WaterStreetsByLength"/> crosses
    /// (12, from 2 to 40).
    /// </summary>
    public const string WaterStreetLength = "waterStreetLength";

    public void Declare(ModSettings settings)
    {
        // the engine's game tab (EngineOptions.GameTab), in core.game's section there beside its user settings
        settings.Section("game", "!GAME", tab: "game");
        settings.Bool(LongWaterStreets, false, SettingScope.Match, "Water streets cross deep water too, limited by their length");
        settings.Int(WaterStreetLength, 12, 2, 40, SettingScope.Match, "The most water cells a water street crosses");
    }
}
