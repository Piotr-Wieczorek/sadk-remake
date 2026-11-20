using Sadk.Engine.Mods;
using Sadk.Engine.Simulation;

namespace SimTestTypes;

// Game rules for the rule registry's tests (GameRulesTests), some of them broken on purpose: apart from Sadk.Tests, whose
// assembly is a built-in test mod's simulation code, where every [Rule] would join the catalog.

/// <summary>
/// A test rule: the answer to a number.
/// </summary>
[GameRule("test.answer")]
public interface IAnswerRule
{
    int Answer(int x);
}

/// <summary>
/// The base implementation: the number itself.
/// </summary>
[Rule]
public sealed class AnswerIdentity : IAnswerRule
{
    public int Answer(int x) => x;
}

/// <summary>
/// A wrapper: one more than below.
/// </summary>
[Rule]
public sealed class AnswerPlusOne(IAnswerRule below) : IAnswerRule
{
    public int Answer(int x) => below.Answer(x) + 1;
}

/// <summary>
/// A wrapper: twice what is below.
/// </summary>
[Rule]
public sealed class AnswerTwice(IAnswerRule below) : IAnswerRule
{
    public int Answer(int x) => below.Answer(x) * 2;
}

/// <summary>
/// A replacement: always 42.
/// </summary>
[Rule]
public sealed class AnswerFortyTwo : IAnswerRule
{
    public int Answer(int x) => 42;
}

/// <summary>
/// A wrapper switched by its mod's startup setting <c>twice</c>.
/// </summary>
[Rule(Setting = "twice")]
public sealed class AnswerSwitchedTwice(IAnswerRule below) : IAnswerRule
{
    public int Answer(int x) => below.Answer(x) * 2;
}

/// <summary>
/// Not a rule: implements no rule interface.
/// </summary>
[Rule]
public sealed class AnswerWithoutContract
{
}

/// <summary>
/// Not a rule: a constructor of another shape.
/// </summary>
[Rule]
public sealed class AnswerWrongConstructor(int x) : IAnswerRule
{
    public int Answer(int y) => x + y;
}

/// <summary>
/// The settings stage of a test mod: <c>twice</c> (bool, startup, on) and <c>later</c> (bool, user).
/// </summary>
public sealed class AnswerSwitchSettings : ISettingsStage
{
    public void Declare(ModSettings settings)
    {
        settings.Bool("twice", true, SettingScope.Startup);
        settings.Bool("later", true, SettingScope.User);
    }
}


/// <summary>
/// A mod's <c>military.strike</c> over core.game's: every hit takes twice what the rule below says, and a strike against a
/// moving opponent is as likely as against a standing one (the moving penalty taken out of the answer below).
/// </summary>
[Rule]
public sealed class HeavyBlows(Core.Game.Military.IStrikeRule below) : Core.Game.Military.IStrikeRule
{
    public int HitThreshold(in Core.Game.Military.HitThresholdQuery q) =>
        below.HitThreshold(q) - (q.OpponentMoving ? Core.Game.Military.StrikeRules.MovingPenalty : 0);

    public int StrikeValue(in Core.Game.Military.StrikeValueQuery q) => below.StrikeValue(q);

    public int Damage(in Core.Game.Military.DamageQuery q) => 2 * below.Damage(q);
}

/// <summary>
/// The match settings of <see cref="AnswerMatchTimes"/> and <see cref="AnswerMatchReplaced"/>: switched and set during a match.
/// </summary>
public sealed class AnswerMatchSettings : ISettingsStage
{
    public void Declare(ModSettings settings)
    {
        settings.Bool("times", true, SettingScope.Match);
        settings.Int("factor", 2, 1, 9, SettingScope.Match);
        settings.Bool("replace", false, SettingScope.Match);
        settings.Int("unread", 4, 0, 9, SettingScope.Match);
    }
}

/// <summary>
/// Wraps: the answer below times the match setting <c>factor</c>, while the match setting <c>times</c> is on.
/// </summary>
[Rule(Setting = "times")]
public sealed class AnswerMatchTimes(IAnswerRule below) : IAnswerRule
{
    [MatchSetting("factor")] public int Factor { get; set; } = 1;

    public int Answer(int x) => below.Answer(x) * Factor;
}

/// <summary>
/// Replaces: 42, while the match setting <c>replace</c> is on.
/// </summary>
[Rule(Setting = "replace")]
public sealed class AnswerMatchReplaced : IAnswerRule
{
    public int Answer(int x) => 42;
}
