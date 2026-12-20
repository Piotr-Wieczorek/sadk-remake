using System.Runtime.CompilerServices;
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
    RegistryEntry? SecondCarrier, bool FirstCarrierValid, bool SecondCarrierValid, bool HasOpenOrders)
{
    /// <summary>
    /// The kind of <see cref="Type"/>, whose flags the rule reads (the world's, <see cref="StreetNetSystem.StreetKinds"/>; when
    /// a query is made without it, the base game's kind of the type, null for a type the base game does not have).
    /// </summary>
    [ModApi(Since = "0.4")]
    public StreetKind? Kind { get; init; } = StreetKindSet.Base.Find(Type);
}

/// <summary>
/// <c>net.streetUpgrade</c>: when a busy street is upgraded and which carrier a street orders (<c>NNet::Street::Update</c>
/// S 00668e10, streets-transport.md §3.7; the kernel <see cref="StreetTraffic.Update"/> asks it). The base game's (core.game,
/// <see cref="CoreGameStreetUpgrade"/>): a street whose kind upgrades (the land street) of a tribe with a second carrier
/// becomes its kind's upgrade (the upgraded street) when the average traffic is above 130 at the end of a measuring period; a
/// street whose kind uses carriers orders a first one, a kind with a second carrier (the upgraded street) a second one once the
/// first slot is filled, a kind without carriers (the sea street) nobody. A mod upgrades the streets of a tribe without a
/// second carrier (whose upgraded street then orders a first carrier) or changes the threshold, and reads the upgraded type in
/// <c>movement.stepSpeed</c> (<see cref="Settlers.IStepSpeedRule"/>).
/// </summary>
[ModApi]
[Slot("net.streetUpgrade")]
public interface IStreetUpgradeRule
{
    /// <summary>
    /// At the end of a measuring period: the street becomes its kind's upgrade (<see cref="StreetKind.UpgradesTo"/>, the
    /// upgraded street for the land street; the "street upgraded" event follows). Asked only for a kind that has one.
    /// </summary>
    bool Upgrades(in StreetUpgradeQuery query);

    /// <summary>
    /// Every update, after the upgrade: which carrier the street orders now (<see cref="StreetOrder.None"/> for none). An order
    /// is filed only while the street has no open one; the settler takes the first slot when it is empty, else the second.
    /// </summary>
    StreetOrder Order(in StreetUpgradeQuery query);
}

/// <summary>
/// core.game's <c>net.streetUpgrade</c> (<see cref="IStreetUpgradeRule"/>), the original's switch of S 00668e10 with its
/// bug fixed (<see cref="Order"/>).
/// </summary>
[ModApi(Since = "0.3")]
[SlotImplementation]
public class CoreGameStreetUpgrade : IStreetUpgradeRule
{
    /// <summary>
    /// A street whose kind upgrades (<see cref="StreetKind.UpgradesTo"/>: the land street) of a tribe with a second carrier
    /// whose average is above <see cref="StreetTraffic.UpgradeThreshold"/>.
    /// </summary>
    public virtual bool Upgrades(in StreetUpgradeQuery q) => UpgradesAlone(q.SecondCarrier, q.Kind, q.AverageTraffic);

    /// <summary>
    /// A street whose kind uses carriers (<see cref="StreetKind.UsesCarriers"/>: the land, the upgraded and the water street)
    /// asks for a first carrier when its first slot is empty; a kind with a second carrier (<see cref="StreetKind.SecondCarrier"/>:
    /// the upgraded street) then for a second one when its second slot is empty; a kind without carriers (the sea street)
    /// orders nobody; nothing while an order is open.
    /// <para>
    /// [original-bug] S 00668e10: the original's upgraded street orders only a second carrier, so one whose first carrier is
    /// gone never gets one again and moves goods only with its second, or with none while that one is still on its way. A paved
    /// street split by a flag (<see cref="CoreGameStreetSplit"/>: both halves paved, the old first carrier on one of them)
    /// would leave the other half so. The remake orders the first carrier.
    /// </para>
    /// </summary>
    public virtual StreetOrder Order(in StreetUpgradeQuery q) => OrderAlone(q.HasOpenOrders, q.Kind, q.FirstCarrierValid, q.SecondCarrierValid);

    // the two answers over the query's parts they read: the steps above and the street net's direct path while this rule is
    // the match's alone (StreetTraffic.UpdateAlone), so both give the same by construction
    [MethodImpl(MethodImplOptions.AggressiveInlining)]
    internal static bool UpgradesAlone(RegistryEntry? secondCarrier, StreetKind? kind, float averageTraffic) =>
        secondCarrier is not null && kind is { UpgradesTo: not null } && averageTraffic > StreetTraffic.UpgradeThreshold;

    [MethodImpl(MethodImplOptions.AggressiveInlining)]
    internal static StreetOrder OrderAlone(bool hasOpenOrders, StreetKind? kind, bool firstCarrierValid, bool secondCarrierValid)
    {
        if (hasOpenOrders || kind is not { UsesCarriers: true } k) return StreetOrder.None;
        if (!firstCarrierValid) return StreetOrder.FirstCarrier;
        return k.SecondCarrier && !secondCarrierValid ? StreetOrder.SecondCarrier : StreetOrder.None;
    }
}
