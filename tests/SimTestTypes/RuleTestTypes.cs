using Sadk.Engine.Mods;
using Sadk.Engine.Simulation;

namespace SimTestTypes;

// Game rules for the rule registry's tests (GameRulesTests), some of them broken on purpose: apart from Sadk.Tests, whose
// assembly is a built-in test mod's simulation code, where every [SlotImplementation] would join the catalog.

/// <summary>
/// A test rule: the answer to a number.
/// </summary>
[Slot("test.answer")]
public interface IAnswerRule
{
    int Answer(int x);
}

/// <summary>
/// The base implementation: the number itself.
/// </summary>
[SlotImplementation]
public sealed class AnswerIdentity : IAnswerRule
{
    public int Answer(int x) => x;
}

/// <summary>
/// A wrapper: one more than below.
/// </summary>
[SlotImplementation]
public sealed class AnswerPlusOne(IAnswerRule below) : IAnswerRule
{
    public int Answer(int x) => below.Answer(x) + 1;
}

/// <summary>
/// A wrapper: twice what is below.
/// </summary>
[SlotImplementation]
public sealed class AnswerTwice(IAnswerRule below) : IAnswerRule
{
    public int Answer(int x) => below.Answer(x) * 2;
}

/// <summary>
/// A replacement: always 42.
/// </summary>
[SlotImplementation]
public sealed class AnswerFortyTwo : IAnswerRule
{
    public int Answer(int x) => 42;
}

/// <summary>
/// A wrapper switched by its mod's startup setting <c>twice</c>.
/// </summary>
[SlotImplementation(Setting = "twice")]
public sealed class AnswerSwitchedTwice(IAnswerRule below) : IAnswerRule
{
    public int Answer(int x) => below.Answer(x) * 2;
}

/// <summary>
/// Not a rule: implements no rule interface.
/// </summary>
[SlotImplementation]
public sealed class AnswerWithoutContract
{
}

/// <summary>
/// Not a rule: a constructor of another shape.
/// </summary>
[SlotImplementation]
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
[SlotImplementation]
public sealed class HeavyBlows(Core.Game.Military.IStrikeRule below) : Core.Game.Military.StrikeLayer(below)
{
    public override int HitThreshold(in Core.Game.Military.HitThresholdQuery q) =>
        base.HitThreshold(q) - (q.OpponentMoving ? Core.Game.Military.StrikeRules.MovingPenalty : 0);

    public override int Damage(in Core.Game.Military.DamageQuery q) => 2 * base.Damage(q);
}

/// <summary>
/// The match settings of <see cref="AnswerMatchTimes"/> and <see cref="AnswerMatchReplaced"/>: switched and set for each match.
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
[SlotImplementation(Setting = "times")]
public sealed class AnswerMatchTimes(IAnswerRule below) : IAnswerRule
{
    [MatchSetting("factor")] public int Factor { get; set; } = 1;

    public int Answer(int x) => below.Answer(x) * Factor;
}

/// <summary>
/// Replaces: 42, while the match setting <c>replace</c> is on.
/// </summary>
[SlotImplementation(Setting = "replace")]
public sealed class AnswerMatchReplaced : IAnswerRule
{
    public int Answer(int x) => 42;
}

/// <summary>
/// A test rule that grew a member with a default body (docs/remake/mod-surface.md §3.1 P2): <see cref="More"/> came after
/// <see cref="Base"/>, and its default answers from the old member.
/// </summary>
[Slot("test.grown")]
public interface IGrownRule
{
    int Base(int x);

    /// <summary>
    /// The member added later: by default the base answer plus 100.
    /// </summary>
    int More(int x) => Base(x) + 100;
}

/// <summary>
/// The test rule's layer class, as the engine and core.game give every rule one: every member asks the layer below.
/// </summary>
public abstract class GrownLayer(IGrownRule below) : StackedRule<IGrownRule>(below), IGrownRule
{
    public virtual int Base(int x) => Below.Base(x);

    public virtual int More(int x) => Below.More(x);
}

/// <summary>
/// The base implementation, which answers the new member itself.
/// </summary>
[SlotImplementation]
public sealed class GrownOriginal : IGrownRule
{
    public int Base(int x) => x;

    public int More(int x) => x + 1000;
}

/// <summary>
/// A base implementation from before the new member: it leaves it to the default.
/// </summary>
[SlotImplementation]
public sealed class GrownBeforeMore : IGrownRule
{
    public int Base(int x) => x;
}

/// <summary>
/// A wrapper written against the interface before the new member: the default runs on it and silences the layers below.
/// </summary>
[SlotImplementation]
public sealed class GrownDirect(IGrownRule below) : IGrownRule
{
    public int Base(int x) => below.Base(x) + 1;
}

/// <summary>
/// The same wrapper on the layer class: the new member reaches the layers below.
/// </summary>
[SlotImplementation]
public sealed class GrownLayered(IGrownRule below) : GrownLayer(below)
{
    public override int Base(int x) => base.Base(x) + 1;
}

/// <summary>
/// A replacement that leaves the new member to the default: it ends the chain, so it silences nothing.
/// </summary>
[SlotImplementation]
public sealed class GrownReplaced : IGrownRule
{
    public int Base(int x) => 7;
}

/// <summary>
/// A rule that one layer answers alone, with a parameter of each match (<see cref="TollPerMatch"/>): its value must enter the
/// match's checksum and identity although no mod layers the rule (RuleMatchChecksumTests).
/// </summary>
[Slot("test.toll")]
public interface ITollRule
{
    int Toll(int routes);
}

/// <summary>
/// <c>test.toll</c>'s only implementation: a toll per route, a match setting (<see cref="RuleTollSettings"/>).
/// </summary>
[SlotImplementation]
public sealed class TollPerMatch : ITollRule
{
    [MatchSetting("coins")] public int Coins { get; set; } = 2;

    public int Toll(int routes) => routes * Coins;
}

/// <summary>
/// The match setting of <see cref="TollPerMatch"/>.
/// </summary>
public sealed class RuleTollSettings : ISettingsStage
{
    public void Declare(ModSettings settings) => settings.Int("coins", 2, 1, 9, SettingScope.Match);
}

/// <summary>
/// A class with both constructors (the one slot core's two-constructor rule): it wraps the layer below when there is one
/// (one more than below), else it replaces (the number plus a hundred).
/// </summary>
[SlotImplementation]
public sealed class AnswerBothWays : IAnswerRule
{
    readonly IAnswerRule? below;

    public AnswerBothWays() { }

    public AnswerBothWays(IAnswerRule below) => this.below = below;

    public int Answer(int x) => below is null ? x + 100 : below.Answer(x) + 1;
}
