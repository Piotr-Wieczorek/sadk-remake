using Sadk.Engine.Mods;

namespace Refined;

/// <summary>
/// refined, the remake's fixes of the original's simulation bugs (docs/remake/mods.md §9.4, §14): a mod like any other, on the
/// mods screen, off by default. Each fix is a layer of one of the engine's game rules (<see cref="FieldBlessingOfEveryFarm"/>,
/// <see cref="GroupsAdmitEveryNeed"/>, <see cref="WaterStreetsByLength"/>, <see cref="PavedHalvesStayPaved"/>,
/// <see cref="PlaceOnlyWhatTheMenuOffers"/>, <see cref="PatternFlushBothWays"/>, <see cref="PromoteOnlySoldiers"/>,
/// <see cref="DefenderBlocks"/>) or of one of core.game's named pieces (<see cref="SeaAttackShipsCarryTheirFight"/>) that wraps
/// core.game's (the original's) and is switched by a match setting of its own (<see cref="RefinedSettings"/>, in its section on
/// the Game tab of the options), on by default. A fix switched off is not in the match's stack, so the match runs the original's
/// code. The mod changes the simulation: it belongs to the match set, and a match with any fix on runs by other rules than the
/// original (its checksum says so from the first net tick, <c>RuleSet.WriteChecksum</c> and the named pieces' fingerprint);
/// with every fix off its checksums are the original's.
/// </summary>
public sealed class RefinedMod : IMod
{
    public void OnLoad(ModContext ctx) => ctx.AddSettingsStage(new RefinedSettings());
}

/// <summary>
/// The switches of the fixes (mods.md §6.2): match settings, so they are part of the match (saved, logged and checksummed;
/// <c>World.MatchSettings</c>): a match starts with the options' values and keeps them; a change applies from the next match
/// (the maintainer, 2026-11-20: no switch in a running match). Labelled on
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

    /// <summary>
    /// <see cref="PlaceOnlyWhatTheMenuOffers"/> on or off.
    /// </summary>
    public const string PlaceChecks = "placeChecks";

    /// <summary>
    /// <see cref="PatternFlushBothWays"/> on or off.
    /// </summary>
    public const string PatternFlush = "patternFlush";

    /// <summary>
    /// <see cref="PromoteOnlySoldiers"/> on or off.
    /// </summary>
    public const string SoldierPromotion = "soldierPromotion";

    /// <summary>
    /// <see cref="DefenderBlocks"/> on or off.
    /// </summary>
    public const string DefenderBlocks = "defenderBlocks";

    /// <summary>
    /// <see cref="SeaAttackShipsCarryTheirFight"/> on or off.
    /// </summary>
    public const string SeaAttackShips = "seaAttackShips";

    public void Declare(ModSettings settings)
    {
        // on the engine's game tab, after core.game's options (mods.md §6.2)
        settings.Section("refined", tab: "game");
        settings.Bool(FieldBlessing, true, SettingScope.Match, "The blessing of the fields doubles every farm's harvest (the Egyptians' too)");
        settings.Bool(GroupedGoods, true, SettingScope.Match, "Grouped goods reach every building that ordered them (the olympic flame)");
        settings.Bool(LongWaterStreets, true, SettingScope.Match, "Water streets cross deep water too, limited by their length");
        settings.Int(WaterStreetLength, 12, 2, 40, SettingScope.Match, "The most water cells a water street crosses");
        settings.Bool(PavedSplits, true, SettingScope.Match, "A flag placed on a paved street keeps both halves paved");
        settings.Bool(PlaceChecks, true, SettingScope.Match, "Buildings are placed only as the build menu offers them (no castle, no locked or foreign type)");
        settings.Bool(PatternFlush, true, SettingScope.Match, "A map script's ground change updates the building places on every side of it");
        settings.Bool(SoldierPromotion, true, SettingScope.Match, "A barracks' promotion only raises soldiers and never trains one at the coin's cost");
        settings.Bool(DefenderBlocks, true, SettingScope.Match, "A strike is blocked by the defender's blocking chance, not the striker's");
        settings.Bool(SeaAttackShips, true, SettingScope.Match, "An attack by sea counts only the ships that can carry it");
    }
}
