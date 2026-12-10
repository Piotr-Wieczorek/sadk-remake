using Core.Game.Net.Kernels;
using Sadk.Engine;
using Sadk.Engine.Content;
using Sadk.Engine.Registry;
using Sadk.Engine.Simulation;

namespace Core.Game.Net;

/// <summary>
/// What <see cref="IStreetUpgradeRule"/> is asked: an attached street of <paramref name="Player"/> in its update
/// (<c>NNet::Street::Update</c> S 00668e10).
/// </summary>
/// <param name="Player">the street's owner</param>
/// <param name="Tribe">the owner's tribe (null for none)</param>
/// <param name="Type">the street's type now (land, upgraded, water, sea)</param>
/// <param name="AverageTraffic">the float32 running average of the traffic (<see cref="StreetTraffic.AvgTraffic"/>), just
/// recomputed when a measuring period ends</param>
/// <param name="SecondCarrier">the tribe's second-carrier good (<c>tp_setSecondCarrierId</c> S 0054ad40: the Bavarians' oxen,
/// the Egyptians' helper; null for a tribe without one, the Scots)</param>
/// <param name="FirstCarrierValid">the street's first carrier slot holds a settler</param>
/// <param name="SecondCarrierValid">the street's second carrier slot holds a settler</param>
/// <param name="HasOpenOrders">the street has an open settler order</param>
[ModApi]
public readonly record struct StreetUpgradeQuery(int Player, TribeDef? Tribe, StreetType Type, float AverageTraffic,
    RegistryEntry? SecondCarrier, bool FirstCarrierValid, bool SecondCarrierValid, bool HasOpenOrders);

/// <summary>
/// <c>net.streetUpgrade</c>: when a busy street is upgraded and which carrier a street orders (<c>NNet::Street::Update</c>
/// S 00668e10, streets-transport.md §3.7; the kernel <see cref="StreetTraffic.Update"/> asks it). The base game's (core.game,
/// <see cref="CoreGameStreetUpgrade"/>): a land street of a tribe with a second carrier becomes upgraded when the average
/// traffic is above 130 at the end of a measuring period; a land or water street orders a first carrier, an upgraded street
/// a first carrier when its first slot is empty and else a second one, a sea street nobody. A mod upgrades the streets of a tribe without a second carrier (whose upgraded
/// street then orders a first carrier) or changes the threshold, and reads the upgraded type in
/// <c>movement.stepSpeed</c> (<see cref="Settlers.IStepSpeedRule"/>).
/// </summary>
[ModApi]
[GameRule("net.streetUpgrade")]
public interface IStreetUpgradeRule
{
    /// <summary>
    /// At the end of a measuring period: the street becomes <see cref="StreetType.Upgraded"/> (the "street upgraded" event
    /// follows).
    /// </summary>
    bool Upgrades(in StreetUpgradeQuery query);

    /// <summary>
    /// Every update, after the upgrade: which carrier the street orders now (<see cref="StreetOrder.None"/> for none). An order
    /// is filed only while the street has no open one; the settler takes the first slot when it is empty, else the second.
    /// </summary>
    StreetOrder Order(in StreetUpgradeQuery query);
}

/// <summary>
/// The base of a layer of <c>net.streetUpgrade</c> (<see cref="StackedRule{TRule}"/>): every member
/// asks the layer below. A mod's layer derives from it, passes the rule's interface on and overrides what it changes;
/// <c>base.Member(query)</c> is the answer below.
/// </summary>
/// <param name="below">the implementation below this layer</param>
[ModApi]
public abstract class StreetUpgradeLayer(IStreetUpgradeRule below) : StackedRule<IStreetUpgradeRule>(below), IStreetUpgradeRule
{
    /// <inheritdoc cref="IStreetUpgradeRule.Upgrades"/>
    public virtual bool Upgrades(in StreetUpgradeQuery query) => Below.Upgrades(query);

    /// <inheritdoc cref="IStreetUpgradeRule.Order"/>
    public virtual StreetOrder Order(in StreetUpgradeQuery query) => Below.Order(query);
}

/// <summary>
/// core.game's <c>net.streetUpgrade</c> (<see cref="IStreetUpgradeRule"/>), the original's switch of S 00668e10 with its
/// bug fixed (<see cref="Order"/>).
/// </summary>
[ModApi(Since = "0.3")]
[Rule]
public class CoreGameStreetUpgrade : IStreetUpgradeRule
{
    /// <summary>
    /// A land street of a tribe with a second carrier whose average is above <see cref="StreetTraffic.UpgradeThreshold"/>.
    /// </summary>
    public virtual bool Upgrades(in StreetUpgradeQuery q) =>
        q.SecondCarrier is not null && q.Type == StreetType.Land && q.AverageTraffic > StreetTraffic.UpgradeThreshold;

    /// <summary>
    /// A land or water street whose first slot is empty asks for a first carrier; an upgraded street asks for a first carrier
    /// when its first slot is empty, else for a second carrier when its second slot is empty; a sea street orders nobody;
    /// nothing while an order is open.
    /// <para>
    /// [original-bug] S 00668e10: the original's upgraded street orders only a second carrier, so one whose first carrier is
    /// gone never gets one again and moves goods only with its second, or with none while that one is still on its way. A paved
    /// street split by a flag (<see cref="CoreGameStreetSplit"/>: both halves paved, the old first carrier on one of them)
    /// would leave the other half so. The remake orders the first carrier.
    /// </para>
    /// </summary>
    public virtual StreetOrder Order(in StreetUpgradeQuery q)
    {
        if (q.HasOpenOrders) return StreetOrder.None;
        if (q.Type is StreetType.Land or StreetType.Water) return !q.FirstCarrierValid ? StreetOrder.FirstCarrier : StreetOrder.None;
        if (q.Type == StreetType.Upgraded)
            return !q.FirstCarrierValid ? StreetOrder.FirstCarrier : !q.SecondCarrierValid ? StreetOrder.SecondCarrier : StreetOrder.None;
        return StreetOrder.None;
    }
}

/// <summary>
/// The former name of <see cref="CoreGameStreetUpgrade"/>, from when core.game's <c>net.streetUpgrade</c> was the original's.
/// It registers no rule of its own.
/// </summary>
[ModApi]
[Obsolete("renamed CoreGameStreetUpgrade, core.game's net.streetUpgrade (an upgraded street without its first carrier orders one); removed in 0.4", DiagnosticId = "SADK0002")]
public class OriginalStreetUpgrade : CoreGameStreetUpgrade
{
}
