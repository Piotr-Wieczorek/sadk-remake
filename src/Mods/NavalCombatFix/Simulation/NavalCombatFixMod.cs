using Sadk.Engine.Mods;

namespace NavalCombatFix;

/// <summary>
/// navalcombatfix, the maintainer's mod for the original game (sadk-resurrected <c>mods/navalcombatfix</c>, its rules in
/// <c>docs/navy-and-military.md</c> §2–§7) on the remake's marked surface, without Harmony: soldiers cross the water through
/// their own harbours, attackers and defenders alike, and land at own or neutral harbours; a ship picks stranded soldiers up;
/// an expedition ship scouts, invades and takes unguarded harbours over. Each rule is a layer over one of core.game's named
/// pieces (<c>military.seaLink</c>, <c>navy.militaryMission</c>, <c>navy.expedition</c>, <c>navy.ferry</c>,
/// <c>settlers.noHome</c>) or rules, switched by a match setting of its own (<see cref="NavalSettings"/>); a switch off passes
/// that case to the layer below, so it runs core.game's code. The mod changes the simulation: it belongs to the match set, and
/// a match with it runs by other rules than the original's.
/// </summary>
public sealed class NavalCombatFixMod : IMod
{
    public void OnLoad(ModContext ctx) => ctx.AddSettingsStage(new NavalSettings());
}

/// <summary>
/// The harbours a ship picks stranded soldiers up from (the original mod's <c>ValidRetreatHarbors</c>): <see cref="Own"/> is
/// the game's rule (a soldier walks to an own building only, so a ship picks nobody up).
/// </summary>
public enum RetreatHarbours
{
    /// <summary>None but the game's own way home: the pickup is off.</summary>
    Own,
    /// <summary>The player's own harbours and neutral ones.</summary>
    Neutral,
    /// <summary>As <see cref="Neutral"/>, and the team mates' harbours.</summary>
    Friendly,
    /// <summary>As <see cref="Friendly"/>, and the enemies' harbours.</summary>
    All,
}

/// <summary>
/// The mod's switches and values, the original mod's <c>navalcombatfix.ini</c> section <c>[NavalCombatFix]</c> with its
/// defaults: match settings (mods.md §6.2), so a match starts with the options' values and keeps them (saved, logged and
/// checksummed; a joiner takes the host's). Labelled on the Options screen by <c>!navalcombatfix.&lt;name&gt;</c>. A piece
/// reads one through a <c>[MatchSetting]</c> property.
/// </summary>
public sealed class NavalSettings : ISettingsStage
{
    /// <summary>Attackers gather through their own harbours: a building across the water sends its soldiers by ship.</summary>
    public const string AttackersBySea = "attackersBySea";

    /// <summary>Defenders cross the water the same way, with the defender's own ships.</summary>
    public const string DefendersBySea = "defendersBySea";

    /// <summary>An own harbour within a target's range makes the target attackable.</summary>
    public const string AttackFromOwnLanding = "attackFromOwnLanding";

    /// <summary>The harbours ships pick stranded soldiers up from (<see cref="RetreatHarbours"/>).</summary>
    public const string ValidRetreatHarbors = "validRetreatHarbors";

    /// <summary>Own sea routes count for the enemy distance (the flag stripes and the attackability).</summary>
    public const string ProximityOverOwnRoutes = "proximityOverOwnRoutes";

    /// <summary>Neutral harbours without room for a colony are landings.</summary>
    public const string NeutralLandings = "neutralLandings";

    /// <summary>The cells a sea crossing counts as.</summary>
    public const string CrossingDistance = "crossingDistance";

    /// <summary>The ticks a ship waits for soldiers (pickups, the invasion's boarding).</summary>
    public const string PickupTimeout = "pickupTimeout";

    /// <summary>The cells a landing harbour may lie beyond a target's territory range + 1; 0: the game's rule.</summary>
    public const string LandingReach = "landingReach";

    /// <summary>A lost attack by sea sinks the attacker's ship, a defence lost with its harbour the defender's.</summary>
    public const string ShipLostOnDefeat = "shipLostOnDefeat";

    /// <summary>An enemy harbour without a land street to a finished military building of its owner can be taken over.</summary>
    public const string HarborMustHaveGarrison = "harborMustHaveGarrison";

    /// <summary>A fight over a route without a ship may take the player's nearest ship from another sea street.</summary>
    public const string BorrowStreetShips = "borrowStreetShips";

    public void Declare(ModSettings settings)
    {
        // on the engine's game tab, after core.game's options (mods.md §6.2)
        settings.Section("navalcombatfix", tab: "game");
        settings.Bool(AttackersBySea, true, SettingScope.Match, "Attackers gather through their own harbours");
        settings.Bool(DefendersBySea, true, SettingScope.Match, "Defenders cross the water");
        settings.Bool(AttackFromOwnLanding, true, SettingScope.Match, "An own harbour within a target's range makes it attackable");
        settings.Enum(ValidRetreatHarbors, RetreatHarbours.Neutral, SettingScope.Match, "The harbours ships pick stranded soldiers up from");
        settings.Bool(ProximityOverOwnRoutes, true, SettingScope.Match, "Own sea routes count for the enemy distance");
        settings.Bool(NeutralLandings, true, SettingScope.Match, "Neutral harbours without room for a colony are landings");
        settings.Int(CrossingDistance, 0, 0, 24, SettingScope.Match, "The cells a sea crossing counts as");
        settings.Int(PickupTimeout, 1200, 0, 12000, SettingScope.Match, "The ticks a ship waits for soldiers");
        settings.Int(LandingReach, 9, 0, 24, SettingScope.Match, "The cells a landing may lie beyond a target's range (0: the game's rule)");
        settings.Bool(ShipLostOnDefeat, false, SettingScope.Match, "A lost fight by sea sinks its ship");
        settings.Bool(HarborMustHaveGarrison, true, SettingScope.Match, "A harbour without a street to a military building can be taken over");
        settings.Bool(BorrowStreetShips, true, SettingScope.Match, "A fight may borrow the ship of another sea street");
    }
}
