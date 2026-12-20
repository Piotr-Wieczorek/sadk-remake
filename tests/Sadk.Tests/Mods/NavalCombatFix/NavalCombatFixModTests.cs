using Sadk.Engine.Mods;
using Sadk.Engine.Simulation;
using Sadk.Tests.Simulation;
using Xunit;

namespace Sadk.Tests.Mods.NavalCombatFix;

/// <summary>
/// navalcombatfix (src/Mods/NavalCombatFix) builds into a catalog beside core.game without errors, and declares its twelve
/// match settings with the original mod's <c>navalcombatfix.ini</c> defaults.
/// </summary>
public class NavalCombatFixModTests
{
    [Fact]
    public void Builds_beside_core_game()
    {
        // the pieces' [MatchSetting] properties name the mod's settings: the catalog checks them against the declared ones
        var c = SimKit.Build(new[] { SimKit.CoreGame, SimKit.NavalCombatFix }, Declared());
        Assert.Empty(c.Diagnostics.Errors);
    }

    /// <summary>
    /// The mod's settings stage run as the mod loader runs it.
    /// </summary>
    public static ModSettings Declared()
    {
        var settings = new ModSettings();
        settings.DeclareMod("navalcombatfix", new[] { typeof(global::NavalCombatFix.NavalSettings).Assembly });
        return settings;
    }

    [Fact]
    public void Declares_the_ini_settings_as_match_settings()
    {
        var settings = Declared();
        string[] names =
        [
            "attackersBySea", "defendersBySea", "attackFromOwnLanding", "validRetreatHarbors", "proximityOverOwnRoutes",
            "neutralLandings", "crossingDistance", "pickupTimeout", "landingReach", "shipLostOnDefeat",
            "harborMustHaveGarrison", "borrowStreetShips",
        ];
        foreach (var name in names)
        {
            var d = settings.Find("navalcombatfix." + name);
            Assert.NotNull(d);
            Assert.Equal(SettingScope.Match, d!.Scope);
        }
        Assert.Equal(global::NavalCombatFix.RetreatHarbours.Neutral, settings.Find("navalcombatfix.validRetreatHarbors")!.Default);
        Assert.Equal(1200, settings.Find("navalcombatfix.pickupTimeout")!.Default);
        Assert.Equal(9, settings.Find("navalcombatfix.landingReach")!.Default);
        Assert.Equal(false, settings.Find("navalcombatfix.shipLostOnDefeat")!.Default);
    }
}
