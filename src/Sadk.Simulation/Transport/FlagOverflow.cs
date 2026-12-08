using Sadk.Engine;
using Sadk.Engine.Simulation;

namespace Core.Game.Transport;

/// <summary>
/// What <see cref="IFlagOverflowRule"/> is asked: a flag of <paramref name="Player"/> being made (placed or loaded).
/// </summary>
/// <param name="Player">the flag's owner</param>
[ModApi]
public readonly record struct FlagOverflowQuery(int Player);

/// <summary>
/// <c>transport.flagOverflow</c>: how many packages a flag holds beyond its six stacks, in its overflow place
/// (<see cref="Kernels.FlagStacks{TPackage}.Overflow"/>; a remake addition: the original's flag has the six stacks of
/// <c>FlagPackageStacks::Init</c> S 0066b640 only). A package that no stack takes goes there while it has room
/// (<see cref="Kernels.FlagStacks{TPackage}.AddPackage"/>), the default chooser and the views see it, and a carrier lets go of
/// it there (<see cref="FlagAdmission.CanDrop"/>). The base game's (core.game): 0, the original's flag; asked once per flag
/// when it is made.
/// </summary>
[ModApi]
[GameRule("transport.flagOverflow")]
public interface IFlagOverflowRule
{
    /// <summary>
    /// The flag's overflow capacity, 0 for none.
    /// </summary>
    int Capacity(in FlagOverflowQuery query);
}

/// <summary>
/// The base of a layer of <c>transport.flagOverflow</c> (<see cref="StackedRule{TRule}"/>): every member
/// asks the layer below. A mod's layer derives from it, passes the rule's interface on and overrides what it changes;
/// <c>base.Member(query)</c> is the answer below.
/// </summary>
/// <param name="below">the implementation below this layer</param>
[ModApi]
public abstract class FlagOverflowLayer(IFlagOverflowRule below) : StackedRule<IFlagOverflowRule>(below), IFlagOverflowRule
{
    /// <inheritdoc cref="IFlagOverflowRule.Capacity"/>
    public virtual int Capacity(in FlagOverflowQuery query) => Below.Capacity(query);
}

/// <summary>
/// core.game's <c>transport.flagOverflow</c> (<see cref="IFlagOverflowRule"/>): no overflow place, as the original.
/// </summary>
[Rule]
public sealed class OriginalFlagOverflow : IFlagOverflowRule
{
    public int Capacity(in FlagOverflowQuery query) => 0;
}
