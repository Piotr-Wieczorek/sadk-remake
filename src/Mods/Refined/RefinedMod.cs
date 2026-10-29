using Sadk.Engine.Mods;

namespace Refined;

/// <summary>
/// refined, the remake's fixes of the original's simulation bugs (docs/remake/mods.md §9.4, §14): a mod like any other, on the
/// mods screen, off by default. Each fix is an implementation of one of the engine's game rules
/// (<see cref="FieldBlessingOfEveryFarm"/>, <see cref="GroupsAdmitEveryNeed"/>, <see cref="WaterStreetsByLength"/>)
/// that wraps core.game's (the original's) and is switched by a startup setting of its own (<see cref="RefinedSettings"/>, in
/// its section on core.game's GAME tab of the options), on by default. A fix switched off leaves the rule as the original has
/// it. The mod changes the simulation: it belongs to the match set, and a match with any fix on runs by other rules than the original
/// (its checksum says so from the first net tick, <c>RuleSet.WriteChecksum</c>).
/// </summary>
public sealed class RefinedMod : IMod
{
    public void OnLoad(ModContext ctx) => ctx.AddSettingsStage(new RefinedSettings());
}

/// <summary>
/// The switches of the fixes (mods.md §6.2): startup settings, so they belong to the mod set (the host's values win in
/// multiplayer) and the rules are resolved once from them; a change takes effect when the mods are loaded again. Labelled on
/// the Options screen by <c>!refined.&lt;name&gt;</c>.
/// </summary>
public sealed class RefinedSettings : ISettingsStage
{
    /// <summary>
    /// <see cref="FieldBlessingOfEveryFarm"/> on or off.
    /// </summary>
    public const string FieldBlessing = "fieldBlessing";

    /// <summary>
    /// <see cref="GroupsAdmitEveryNeed"/> on or off.
    /// </summary>
    public const string GroupedGoods = "groupedGoods";

    /// <summary>
    /// <see cref="WaterStreetsByLength"/> on or off.
    /// </summary>
    public const string LongWaterStreets = "longWaterStreets";

    /// <summary>
    /// The most water cells a water street of <see cref="WaterStreetsByLength"/> crosses.
    /// </summary>
    public const string WaterStreetLength = "waterStreetLength";

    /// <summary>
    /// <see cref="PavedHalvesStayPaved"/> on or off.
    /// </summary>
    public const string PavedSplits = "pavedSplits";

    public void Declare(ModSettings settings)
    {
        // beside the game's options on core.game's tab (a tab of refined's own when core.game adds none, mods.md §6.2)
        settings.Section("refined", tab: "game");
        settings.Bool(FieldBlessing, true, SettingScope.Startup, "The blessing of the fields doubles every farm's harvest (the Egyptians' too)");
        settings.Bool(GroupedGoods, true, SettingScope.Startup, "Grouped goods reach every building that ordered them (the olympic flame)");
        settings.Bool(LongWaterStreets, true, SettingScope.Startup, "Water streets cross deep water too, limited by their length");
        settings.Int(WaterStreetLength, 12, 2, 40, SettingScope.Startup, "The most water cells a water street crosses");
        settings.Bool(PavedSplits, true, SettingScope.Startup, "A flag placed on a paved street keeps both halves paved");
    }
}
