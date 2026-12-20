using Sadk.Engine.Mods;
using Sadk.Engine.Simulation;

namespace SimTestTypes;

/// <summary>
/// The match settings of the match-scope pieces' and systems' tests (MatchPieceTests), declared under the owner <c>m</c>:
/// a switch and a parameter.
/// </summary>
public sealed class PieceMatchSettings : ISettingsStage
{
    public void Declare(ModSettings settings)
    {
        settings.Bool("on", true, SettingScope.Match);
        settings.Int("factor", 3, 1, 9, SettingScope.Match);
    }
}

/// <summary>
/// A later mod's wrapper of <c>test.switched</c> (<see cref="SwitchedBelow"/> below it), in or out of each match by the match
/// setting <c>on</c>, parametrised by the match setting <c>factor</c>.
/// </summary>
[SlotImplementation("test.switched", Setting = "on")]
public sealed class MatchSwitchedAbove(IPlacementRule below) : IPlacementRule
{
    [MatchSetting("factor")] public int Factor { get; set; }

    public bool Allows(in PlacementSite site) => Factor > 0 && below.Allows(site);
}

/// <summary>
/// A class switched by a match setting under a name nothing is registered under before it: an error, as a match with it off
/// would have none.
/// </summary>
[SlotImplementation("test.alone", Setting = "on")]
public sealed class MatchSwitchedAlone : IPlacementRule
{
    public bool Allows(in PlacementSite site) => true;
}

/// <summary>
/// A system that counts its ticks.
/// </summary>
[SimSystem("test.loud")]
public sealed class LoudSystem : SimSystem
{
    public int Ticks { get; private set; }

    public override void Update() => Ticks++;
}

/// <summary>
/// A later mod's system that takes <see cref="LoudSystem"/>'s slot in each match whose match setting <c>on</c> is on.
/// </summary>
[SimSystem("m.quiet", Replaces = "test.loud", Setting = "on")]
public sealed class QuietSystem : SimSystem
{
    public int Ticks { get; private set; }

    public override void Update() => Ticks++;
}

/// <summary>
/// A system that replaces <see cref="QuietSystem"/>, which a match setting switches: an error.
/// </summary>
[SimSystem("m.replacesQuiet", Replaces = "m.quiet")]
public sealed class ReplacesQuiet : SimSystem;
