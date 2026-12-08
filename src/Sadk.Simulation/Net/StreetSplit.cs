using Sadk.Engine;
using Sadk.Engine.Simulation;

namespace Core.Game.Net;

/// <summary>
/// What <see cref="IStreetSplitRule"/> is asked: a street of <paramref name="Player"/> of <paramref name="Type"/> and its
/// running traffic average that a flag placed on it splits (<c>NNet::System::PlaceFlag</c> S 00666900).
/// </summary>
[ModApi]
public readonly record struct StreetSplitQuery(int Player, StreetType Type, float AverageTraffic);

/// <summary>
/// <c>net.streetSplit</c>: the type both halves of a street get when a flag placed on it splits it (<c>NNet::System::PlaceFlag</c>
/// S 00666900, streets-transport.md §3.1). The halves start with fresh traffic whatever the type. The base game's
/// (<see cref="OriginalStreetSplit"/>) makes both land streets, so an upgraded street loses its upgrade.
/// </summary>
[ModApi]
[GameRule("net.streetSplit")]
public interface IStreetSplitRule
{
    /// <summary>
    /// The type of the two new streets.
    /// </summary>
    StreetType HalfType(in StreetSplitQuery query);
}

/// <summary>
/// The base of a layer of <c>net.streetSplit</c> (<see cref="StackedRule{TRule}"/>): every member
/// asks the layer below. A mod's layer derives from it, passes the rule's interface on and overrides what it changes;
/// <c>base.Member(query)</c> is the answer below.
/// </summary>
/// <param name="below">the implementation below this layer</param>
[ModApi]
public abstract class StreetSplitLayer(IStreetSplitRule below) : StackedRule<IStreetSplitRule>(below), IStreetSplitRule
{
    /// <inheritdoc cref="IStreetSplitRule.HalfType"/>
    public virtual StreetType HalfType(in StreetSplitQuery query) => Below.HalfType(query);
}

/// <summary>
/// core.game's <c>net.streetSplit</c>: the original's <c>BuildStreet(player, path, 0)</c> for both halves (S 00666900 passes a
/// literal type 0), land streets whatever the street was.
/// </summary>
[ModApi]
[Rule]
public class OriginalStreetSplit : IStreetSplitRule
{
    /// <inheritdoc/>
    public virtual StreetType HalfType(in StreetSplitQuery query) => StreetType.Land;
}
