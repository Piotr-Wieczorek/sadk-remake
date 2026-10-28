using Sadk.Engine;
using Sadk.Engine.Simulation;

namespace Core.Game.Military;

/// <summary>
/// The query of <c>military.groupSuperiority</c> (<see cref="IGroupSuperiorityRule"/>): the striker's owner, the members of
/// its sword group standing (not moving), and the sacrifices' view, through which a rule asks what runs for the owner
/// (<see cref="ISacrificesView.RunningOf"/>).
/// </summary>
[ModApi]
public readonly record struct GroupSuperiorityQuery(int Player, int Standing, ISacrificesView? Sacrifices);

/// <summary>
/// The superiority per extra member of a sword group (<c>FightGroup::GetStrikeMultiplier</c> S 005735b0, the f32 0.2 at
/// S 007e6d70): each strike of a member is <c>armour + (damage − armour) × f</c>, <c>f = (1 + s(r − 1)) / r</c> for
/// <c>r</c> members standing, so a group deals <c>1 + s(r − 1)</c> times one soldier's net damage. 0 makes a group as strong
/// as one soldier, 1 removes the dampening; a value above 1 is taken as 1 (a group would outgrow its numbers), one below 0
/// as 0. Asked only for sword soldiers in a group (a bow's multiplier is 1).
/// <code><![CDATA[
/// [Rule]
/// public sealed class HumanWave(IGroupSuperiorityRule below) : IGroupSuperiorityRule
/// {
///     public double Superiority(in GroupSuperiorityQuery q) => Doctrine.RunsFor(q) ? 0.5 : below.Superiority(q);
/// }
/// ]]></code>
/// </summary>
[ModApi]
[GameRule("military.groupSuperiority")]
public interface IGroupSuperiorityRule
{
    double Superiority(in GroupSuperiorityQuery query);
}

/// <summary>
/// core.game's <c>military.groupSuperiority</c> (<see cref="IGroupSuperiorityRule"/>), the original's: the constant
/// <see cref="StrikeRules.Superiority"/> (S 007e6d70) for every player.
/// </summary>
[Rule]
public sealed class OriginalGroupSuperiority : IGroupSuperiorityRule
{
    /// <summary>
    /// The one object the formulas fall back on without a world (tests).
    /// </summary>
    public static OriginalGroupSuperiority Instance { get; } = new();

    public double Superiority(in GroupSuperiorityQuery query) => StrikeRules.Superiority;
}
