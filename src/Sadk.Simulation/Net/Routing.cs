using Core.Game.Net.Kernels;
using Sadk.Engine;
using Sadk.Engine.Simulation;

namespace Core.Game.Net;

/// <summary>
/// What <see cref="IRoutingRule.Usable"/> is asked: the flag graph search would step from one flag over a street to the
/// flag at its other end.
/// </summary>
/// <param name="Street">the street</param>
/// <param name="From">the flag the step leaves</param>
/// <param name="To">the flag the step reaches</param>
/// <param name="NetKind">the net searched: 0 the goods net, 1 the walking net (<see cref="FlagPathFinder{TFlag, TStreet, TCosts}.GoodsNet"/>)</param>
/// <param name="Usable">the original's answer, <c>usable[netKind]</c> (+0x30): for the goods net a carrier slot is valid or the street is a sea street, for the walking net always</param>
[ModApi(Since = "0.4")]
public readonly record struct LinkUsableQuery(IStreetView Street, EntityId From, EntityId To, int NetKind, bool Usable);

/// <summary>
/// What <see cref="IRoutingRule.LinkCost"/> is asked: the cost of a step the search may take (<see cref="IRoutingRule.Usable"/>).
/// </summary>
/// <param name="Street">the street</param>
/// <param name="From">the flag the step leaves</param>
/// <param name="To">the flag the step reaches</param>
/// <param name="NetKind">the net searched: 0 the goods net, 1 the walking net</param>
/// <param name="CarrierPenalty">the search counts busy streets dearer (a package's way and the path-cost cache: on; a settler's street walk: off)</param>
/// <param name="Preferred">the street is the search's preferred one (the walker's current street, S 007735b0)</param>
/// <param name="Busy">the original's penalty applies: the goods net with the carrier penalty, and no carrier slot holds a carrier with free hands (a sea street has none); false whenever the penalty is off or the net is the walking net (the carriers are not asked then)</param>
[ModApi(Since = "0.4")]
public readonly record struct LinkCostQuery(IStreetView Street, EntityId From, EntityId To, int NetKind, bool CarrierPenalty, bool Preferred, bool Busy);

/// <summary>
/// <c>net.routing</c>: which streets the flag graph search may use and what a step over one costs, for every search of the
/// street net: a package's next hop, the path-cost cache the dispatcher ranks suppliers by, a settler's street walk and the
/// computer players' route estimates. The base game's (core.game, <see cref="CoreGameRouting"/>) is the original's:
/// <c>usable[netKind]</c> (+0x30, the usable test of <c>Step</c> S 0066cc30) and <c>GetLinkCost</c> S 0066b9e0 (1 for the
/// preferred street, else the street's length, times 3 when busy).
/// <para>
/// A step is asked in its direction (<see cref="LinkUsableQuery.From"/>, <see cref="LinkUsableQuery.To"/>), so a layer can
/// make a street one-way or dearer one way. A cost is never negative, and the answers stay the same while nothing they read
/// changes: the route is walked back by asking the costs again (<c>GetPathCost</c> S 0066be20). The net continents, which
/// a search asks before it begins, keep the original's usable flags: a street a layer closes still joins its flags'
/// continents, so a search between them runs and finds no route.
/// </para>
/// <para>
/// While no mod layers it, the searches ask the original's answers directly (<see cref="NetLinkCosts"/>): the rule costs
/// nothing in the inner loop of the search.
/// </para>
/// </summary>
[ModApi(Since = "0.4")]
[Slot("net.routing")]
public interface IRoutingRule
{
    /// <summary>
    /// The search may take the step.
    /// </summary>
    bool Usable(in LinkUsableQuery query);

    /// <summary>
    /// The cost of the step, at least 0.
    /// </summary>
    int LinkCost(in LinkCostQuery query);
}

/// <summary>
/// core.game's <c>net.routing</c> (<see cref="IRoutingRule"/>): the original's usable flag and <c>GetLinkCost</c>
/// S 0066b9e0.
/// </summary>
[ModApi(Since = "0.4")]
[SlotImplementation]
public class CoreGameRouting : IRoutingRule
{
    /// <summary>
    /// The factor of a busy street (S 0066b9e0).
    /// </summary>
    public static int BusyFactor => 3;

    /// <summary>
    /// <c>usable[netKind]</c> (+0x30).
    /// </summary>
    public virtual bool Usable(in LinkUsableQuery q) => q.Usable;

    /// <summary>
    /// <c>GetLinkCost</c> S 0066b9e0: 1 for the preferred street; else the street's length, times 3 when busy.
    /// </summary>
    public virtual int LinkCost(in LinkCostQuery q) => q.Preferred ? 1 : q.Busy ? q.Street.Length * BusyFactor : q.Street.Length;
}

/// <summary>
/// The street net's link answers for its flag graph search (<see cref="ILinkCosts{TFlag, TStreet}"/>): the original's
/// directly while the match's <c>net.routing</c> is the base game's alone (one test of a field per link), else the rule's
/// top layer, asked with the step's query.
/// </summary>
[ModApi(Since = "0.4")]
public readonly struct NetLinkCosts : ILinkCosts<Flag, Street>
{
    readonly IRoutingRule? rule;

    /// <summary>
    /// The answers of <paramref name="rule"/>, or the original's when it is null.
    /// </summary>
    public NetLinkCosts(IRoutingRule? rule) => this.rule = rule;

    /// <summary>
    /// The answers of a match's <c>net.routing</c>: the original's while its stack is the base game's alone.
    /// </summary>
    public static NetLinkCosts Of(World world)
    {
        var slot = world.Rules.Slot<IRoutingRule>();
        return new NetLinkCosts(slot.IsBase ? null : slot.Top);
    }

    /// <summary>
    /// Whether a mod's layer answers.
    /// </summary>
    public bool Layered => rule is not null;

    /// <inheritdoc/>
    public bool Usable(Flag from, Flag to, Street street, int netKind)
    {
        bool usable = street.IsUsable(netKind);
        return rule is null ? usable : rule.Usable(new LinkUsableQuery(street, from.Id, to.Id, netKind, usable));
    }

    /// <inheritdoc/>
    public int Cost(Flag from, Flag to, Street street, int netKind, bool carrierPenalty, ulong? preferredStreet)
    {
        if (rule is null) return OriginalLinkCosts<Flag, Street>.LinkCost(street, netKind, carrierPenalty, preferredStreet);
        bool preferred = preferredStreet is { } p && unchecked((ulong)street.Id.Value) == p;
        bool busy = netKind == 0 && carrierPenalty && !street.HasCarrierWithFreeHands;
        int cost = rule.LinkCost(new LinkCostQuery(street, from.Id, to.Id, netKind, carrierPenalty, preferred, busy));
        return cost < 0 ? 0 : cost;
    }
}
