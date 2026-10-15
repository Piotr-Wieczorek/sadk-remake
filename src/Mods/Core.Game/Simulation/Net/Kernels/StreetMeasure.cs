namespace Core.Game.Net.Kernels;

/// <summary>
/// <c>Street.streetType</c> (+0xe4; streets-transport.md §2.3).
/// </summary>
public enum StreetType
{
    /// <summary>
    /// A land street with one carrier.
    /// </summary>
    Land = 0,

    /// <summary>
    /// An upgraded land street: a second carrier is ordered.
    /// </summary>
    Upgraded = 1,

    /// <summary>
    /// A water street over shallow water.
    /// </summary>
    Water = 2,

    /// <summary>
    /// The street-graph image of a ship route between two harbour flags; no map registration, no carrier.
    /// </summary>
    Sea = 3,
}

/// <summary>
/// One step of a street path for its length: the slope class from the step's first cell to the second, the class back,
/// and whether either cell is water.
/// </summary>
/// <param name="ClassForward">The slope class from cell <c>a</c> to cell <c>b</c> (<c>GetSlopeClassFromHeight</c>).</param>
/// <param name="ClassBackward">The slope class from <c>b</c> to <c>a</c>.</param>
/// <param name="Water">Either cell is water.</param>
public readonly record struct StreetStep(int ClassForward, int ClassBackward, bool Water);

/// <summary>
/// <c>Street::UpdateLength</c> S 00668f90 (streets-transport.md §3.4, §8): the length of a street, its edge weight in the
/// flag graph, is the sum over consecutive path cells of <c>1 / f(a→b) + 1 / f(b→a)</c>, with the speed factor
/// <c>f</c> of <c>Movement_GetSlopeSpeedFactorOnLand</c> S 0052e250 / S 0052d9e0. All of it is float32: the first quotient
/// and each step's sum are stored as float32 (S 0052e320), the running total after every step (S 00668fbe, S 00669023),
/// and the total is truncated to int once at the end. So a level step adds 2.0, a class-1 step 2.25, a class-3 or 4 step
/// 3.5, and a class-2 step the float32 <c>0x402AAAAA</c> = 2.6666665…, below 8/3: three class-2 steps give 7, not 8.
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
/// What <see cref="StreetTraffic.Update"/> asks the street net to order.
/// </summary>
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
///     if tribe has a second carrier and type == Land and avgTraffic > 130.0: type = Upgraded
/// ]]></code>
/// </summary>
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
    /// One update of an attached street. <c>length</c> is the street's length; <c>tribeHasSecondCarrier</c>: the owner
    /// tribe's <c>tp_setSecondCarrierId</c> is set. The order part: a land or water street whose first carrier slot is
    /// empty and which has no open order asks for a first carrier; an upgraded street whose second slot is empty and
    /// which has no open order asks for a second carrier (it never orders a first carrier again); a sea street orders
    /// nobody. <c>upgraded</c>: the street became type 1 in this update (raise "street upgraded").
    /// </summary>
    public StreetOrder Update(int length, bool tribeHasSecondCarrier, bool firstCarrierValid, bool secondCarrierValid, bool hasOpenOrders,
        out bool upgraded)
    {
        upgraded = false;
        TickCounter++;
        if (TickCounter > MeasuringLimit)
        {
            int n = TrafficCount;
            TickCounter = 0;
            TrafficCount = 0;
            AvgTraffic = (AvgTraffic + (float)(length * n)) * AverageWeight;
            if (tribeHasSecondCarrier && Type == StreetType.Land && AvgTraffic > UpgradeThreshold)
            {
                Type = StreetType.Upgraded;
                upgraded = true;
            }
        }
        if (Type is StreetType.Land or StreetType.Water)
            return !firstCarrierValid && !hasOpenOrders ? StreetOrder.FirstCarrier : StreetOrder.None;
        if (Type == StreetType.Upgraded)
            return !secondCarrierValid && !hasOpenOrders ? StreetOrder.SecondCarrier : StreetOrder.None;
        return StreetOrder.None;
    }
}
