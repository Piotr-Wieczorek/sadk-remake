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
/// (<see cref="CoreGameStreetSplit"/>) keeps a paved street's halves paved and makes every other street's land streets.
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
/// core.game's <c>net.streetSplit</c>: both halves of a paved (upgraded) street are paved streets, the halves of any other
/// street land streets (<c>BuildStreet(player, path, type)</c> for both halves, S 00666900). The halves still start with fresh
/// traffic.
/// <para>
/// [original-bug] S 00666900: <c>NNet::System::PlaceFlag</c> passes a literal type 0 for both halves, so a busy street loses its
/// upgrade for at least one measuring period (6001 ticks) by a flag the player puts on it. The remake keeps it paved.
/// </para>
/// </summary>
[ModApi(Since = "0.3")]
[Rule]
public class CoreGameStreetSplit : IStreetSplitRule
{
    /// <inheritdoc/>
    public virtual StreetType HalfType(in StreetSplitQuery query) => query.Type == StreetType.Upgraded ? StreetType.Upgraded : StreetType.Land;
}

/// <summary>
/// The former name of <see cref="CoreGameStreetSplit"/>, from when core.game's <c>net.streetSplit</c> was the original's. It
/// registers no rule of its own.
/// </summary>
[ModApi]
[Obsolete("renamed CoreGameStreetSplit, core.game's net.streetSplit (it keeps a paved street's halves paved); removed in 0.4", DiagnosticId = "SADK0002")]
public class OriginalStreetSplit : CoreGameStreetSplit
{
}
