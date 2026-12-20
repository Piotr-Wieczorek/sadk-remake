using Core.Game;
using Sadk.Engine.Mods;
using Sadk.Engine.Simulation;

namespace SimTestTypes;

/// <summary>
/// Records what the subscriptions of a <see cref="GameSystem"/> hand it (FriendlyFormTests).
/// </summary>
[SimSystem("test.recorder", After = "core.game.village", Before = "core.game.village.remakestate")]
public sealed class FriendlyRecorder : GameSystem
{
    public List<(string What, EntityId Id, string? Type)> Seen { get; } = new();

    public override void Start(MatchSetup setup)
    {
        OnBuildingPlaced(b => Seen.Add(("placed", b.Id, b.Type?.Key)));
        OnBuildingTypeChanged(b => Seen.Add(("typeChanged", b.Id, b.Type?.Key)));
        OnBuildingCompleted(b => Seen.Add(("completed", b.Id, b.Type?.Key)));
        OnBuildingRemoved(e => Seen.Add(("removed", e.Id, e.Type?.Key)));
    }
}

/// <summary>
/// The startup settings of the switches' and parameters' tests (SettingSwitchTests).
/// </summary>
public sealed class ParameterSettings : ISettingsStage
{
    public void Declare(ModSettings settings)
    {
        settings.Bool("on", true, SettingScope.Startup);
        settings.Int("factor", 3, 1, 9, SettingScope.Startup);
        settings.Float("ratio", 0.5f, SettingScope.Startup);
        settings.Int("later", 1, SettingScope.User);
    }
}

/// <summary>
/// A rule parametrised by two startup settings: the answer below times <c>factor</c>, plus <c>ratio</c> rounded down.
/// </summary>
[SlotImplementation]
public sealed class AnswerScaled(IAnswerRule below) : IAnswerRule
{
    [StartupSetting("factor")] public int Factor { get; set; } = 1;
    [StartupSetting("ratio")] public float Ratio { get; set; }

    public int Answer(int x) => below.Answer(x) * Factor + (int)Ratio;
}

/// <summary>
/// A parameter of the wrong type (the setting is a float).
/// </summary>
[SlotImplementation]
public sealed class AnswerWrongParameter(IAnswerRule below) : IAnswerRule
{
    [StartupSetting("ratio")] public int Ratio { get; set; }

    public int Answer(int x) => below.Answer(x) + Ratio;
}

/// <summary>
/// A parameter that is a user setting, not a startup one.
/// </summary>
[SlotImplementation]
public sealed class AnswerUserParameter(IAnswerRule below) : IAnswerRule
{
    [StartupSetting("later")] public int Later { get; set; }

    public int Answer(int x) => below.Answer(x) + Later;
}

/// <summary>
/// A placement rule registered under <c>test.switched</c> by a first mod.
/// </summary>
[SlotImplementation("test.switched")]
public sealed class SwitchedBelow : IPlacementRule
{
    public bool Allows(in PlacementSite site) => true;
}

/// <summary>
/// A later mod's replacement of <c>test.switched</c>, switched by <c>on</c> and parametrised by <c>factor</c>.
/// </summary>
[SlotImplementation("test.switched", Setting = "on")]
public sealed class SwitchedAbove : IPlacementRule
{
    [StartupSetting("factor")] public int Factor { get; set; }

    public bool Allows(in PlacementSite site) => Factor > 0;
}

/// <summary>
/// A system switched by <c>on</c>.
/// </summary>
[SimSystem("test.switchedSystem", Setting = "on")]
public sealed class SwitchedSystem : SimSystem;
