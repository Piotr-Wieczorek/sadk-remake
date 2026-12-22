using System.Runtime.CompilerServices;
using Sadk.Engine;
using Sadk.Engine.Registry;
using Sadk.Engine.Simulation;

namespace Core.Game.Net.Kernels;

/// <summary>
/// One step of a street path for its length: the slope class from the step's first cell to the second, the class back,
/// and whether either cell is water.
/// </summary>
/// <param name="ClassForward">The slope class from cell <c>a</c> to cell <c>b</c> (<c>GetSlopeClassFromHeight</c>).</param>
/// <param name="ClassBackward">The slope class from <c>b</c> to <c>a</c>.</param>
/// <param name="Water">Either cell is water.</param>
[ModApi(Since = "0.4")]
public readonly record struct StreetStep(int ClassForward, int ClassBackward, bool Water);

/// <summary>
/// <c>Street::UpdateLength</c> S 00668f90 (streets-transport.md §3.4, §8): the length of a street, its edge weight in the
/// flag graph, is the sum over consecutive path cells of <c>1 / f(a→b) + 1 / f(b→a)</c>, with the speed factor
/// <c>f</c> of <c>Movement_GetSlopeSpeedFactorOnLand</c> S 0052e250 / S 0052d9e0. All of it is float32: the first quotient
/// and each step's sum are stored as float32 (S 0052e320), the running total after every step (S 00668fbe, S 00669023),
/// and the total is truncated to int once at the end. So a level step adds 2.0, a class-1 step 2.25, a class-3 or 4 step
/// 3.5, and a class-2 step the float32 <c>0x402AAAAA</c> = 2.6666665…, below 8/3: three class-2 steps give 7, not 8.
/// These are the original's factors; the street net measures with its world's <c>terrain.walk</c> table
/// (<see cref="Core.Game.Map.Kernels.TerrainWalk.StepTerm"/>), the same numbers unless a mod layers the rule.
/// </summary>
public static class StreetLength
{
    /// <summary>
    /// The speed factor of slope class 1 (float32 constant, S 0052d9e0).
    /// </summary>
    public static float FactorClass1 => 0.8f;

    /// <summary>
    /// The speed factor of slope class 2 (float32 constant, S 0052d9e0).
    /// </summary>
    public static float FactorClass2 => 0.6f;

    /// <summary>
    /// The speed factor of slope classes 3 and 4 (float32 constant, S 0052d9e0).
    /// </summary>
    public static float FactorClass3And4 => 0.4f;

    /// <summary>
    /// The speed factor of a step: 1.0 when either cell is water (S 0052e250); else by the slope class: 1 → 0.8,
    /// 2 → 0.6, 3 and 4 → 0.4, every other value (level and downhill) → 1.0 (S 0052d9e0).
    /// </summary>
    public static float SpeedFactor(int slopeClass, bool water)
    {
        if (water) return 1f;
        return slopeClass switch
        {
            1 => FactorClass1,
            2 => FactorClass2,
            3 or 4 => FactorClass3And4,
            _ => 1f,
        };
    }

    /// <summary>
    /// The float32 term of one step: <c>float(1 / f(a→b)) + 1 / f(b→a)</c>, rounded to float32.
    /// </summary>
    public static float StepTerm(StreetStep step)
    {
        float forward = 1f / SpeedFactor(step.ClassForward, step.Water);
        return forward + 1f / SpeedFactor(step.ClassBackward, step.Water);
    }

    /// <summary>
    /// The length of a path: the float32 running sum of the step terms, truncated once.
    /// </summary>
    public static int Measure(IEnumerable<StreetStep> steps)
    {
        float total = 0f;
        foreach (var s in steps) total += StepTerm(s);
        return (int)total;
    }
}

/// <summary>
/// What <see cref="StreetTraffic.Update"/> asks the street net to order (the answer of <see cref="IStreetUpgradeRule.Order"/>).
/// </summary>
[ModApi]
public enum StreetOrder
{
    /// <summary>
    /// No order.
    /// </summary>
    None,

    /// <summary>
    /// A first carrier: the street-carrier settler good (<c>GoodRulesDef.StreetCarrier</c>; <c>good_helper</c> in the
    /// original).
    /// </summary>
    FirstCarrier,

    /// <summary>
    /// A second carrier: the owner tribe's second-carrier good (<c>TribeDef.SecondCarrier</c>).
    /// </summary>
    SecondCarrier,
}

/// <summary>
/// The traffic measurement and the carrier orders of <c>NNet::Street::Update</c> S 00668e10 (streets-transport.md §3.7),
/// once per tick for every attached street: a measuring period of 6001 updates averages the traffic, and a busy land
/// street is upgraded when its tribe has a second carrier.
/// <code><![CDATA[
/// tickCounter += 1
/// if tickCounter > 6000:
///     n = trafficCount; tickCounter = 0; trafficCount = 0
///     avgTraffic = (avgTraffic + float(length * n)) * 0.5          # float32
///     if tribe has a second carrier and type == Land and avgTraffic > 130.0: type = Upgraded     # net.streetUpgrade
/// ]]></code>
/// </summary>
[ModApi]
public sealed class StreetTraffic
{
    /// <summary>
    /// The measuring limit: the period ends when the counter exceeds it, i.e. every 6001 updates (S 00668e10).
    /// </summary>
    public static int MeasuringLimit => 6000;

    /// <summary>
    /// The average above which a land street is upgraded (130.0, S 00668e10).
    /// </summary>
    public static float UpgradeThreshold => 130f;

    /// <summary>
    /// The weight of the running average: the old average and the period's <c>length × deliveries</c> are summed and
    /// halved (0.5, S 00668e10).
    /// </summary>
    public static float AverageWeight => 0.5f;

    /// <summary>
    /// Deliveries in the current period (+0xd8): a carrier counts one per delivery into a building and one per put-down
    /// on a flag (S 0065b200).
    /// </summary>
    public int TrafficCount { get; set; }

    /// <summary>
    /// Updates in the current period (+0xdc).
    /// </summary>
    public int TickCounter { get; set; }

    /// <summary>
    /// The float32 average (+0xe0).
    /// </summary>
    public float AvgTraffic { get; set; }

    /// <summary>
    /// The street type (+0xe4).
    /// </summary>
    public StreetType Type { get; set; }

    /// <summary>
    /// One update of an attached street: the measuring period counted, at its end the average recomputed and, for a kind that
    /// upgrades (<see cref="StreetKind.UpgradesTo"/>), the street made that kind when the rule says so
    /// (<see cref="IStreetUpgradeRule.Upgrades"/>; <c>upgraded</c>: it became the upgraded street in this update, raise "street
    /// upgraded"), then the order the rule gives (<see cref="IStreetUpgradeRule.Order"/>). <paramref name="query"/> carries the
    /// owner's and the slots' part and the kind of the traffic's type; the type and the average are the traffic's own.
    /// </summary>
    public StreetOrder Update(int length, IStreetUpgradeRule rule, StreetUpgradeQuery query, out bool upgraded)
    {
        upgraded = false;
        if (PeriodEnded(length) && query.Kind?.UpgradesTo is { } target && rule.Upgrades(query with { Type = Type, AverageTraffic = AvgTraffic }))
        {
            Type = target.Type;
            query = query with { Kind = target };
            upgraded = true;
        }
        return rule.Order(query with { Type = Type, AverageTraffic = AvgTraffic });
    }

    // Update with core.game's rule as the match's alone (CoreGameStreetUpgrade's answers over the parts of the query they
    // read, without the query): the street's kind, the tribe's second carrier, the slots and the open order
    internal StreetOrder UpdateAlone(int length, StreetKind kind, RegistryEntry? secondCarrier, bool firstCarrierValid, bool secondCarrierValid,
        bool hasOpenOrders, out bool upgraded)
    {
        upgraded = false;
        if (PeriodEnded(length) && kind.UpgradesTo is { } target && CoreGameStreetUpgrade.UpgradesAlone(secondCarrier, kind, AvgTraffic))
        {
            Type = target.Type;
            kind = target;
            upgraded = true;
        }
        return CoreGameStreetUpgrade.OrderAlone(hasOpenOrders, kind, firstCarrierValid, secondCarrierValid);
    }

    // the measuring period of Update: one more update counted; at its end (true) the counters restart and the average is
    // recomputed
    [MethodImpl(MethodImplOptions.AggressiveInlining)]
    bool PeriodEnded(int length)
    {
        TickCounter++;
        if (TickCounter <= MeasuringLimit) return false;
        int n = TrafficCount;
        TickCounter = 0;
        TrafficCount = 0;
        AvgTraffic = (AvgTraffic + (float)(length * n)) * AverageWeight;
        return true;
    }
}
