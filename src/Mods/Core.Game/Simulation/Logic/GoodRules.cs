using Sadk.Engine.Content;
using Sadk.Engine.Registry;

namespace Core.Game.Logic;

/// <summary>
/// The rules the original ties to single goods by comparing a <b>literal good id</b> in the code (tribes-content.md, the
/// table of ids the code names). The remake has no such special cases: each rule is a flag on the good, a component the
/// data stage attaches, so a mod can give the rule to another good or take it away.
/// <list type="bullet">
/// <item><see cref="DoubledByCornSacrifice"/>: <c>corn</c> 0x17626a03 in <c>SacrificePlayerTableRef::GetEntryWithModifiers</c>
/// S 00661c50 → S 00663450.</item>
/// <item><see cref="TimedWhileWorked"/>: <c>wood</c> 0xcd6ec133 in <c>NMovie::Working::Start</c> S 0077eda0.</item>
/// <item><see cref="FreeDepositNeedsNoTimer"/>: <c>wood</c> 0xcd6ec133 and <c>stone</c> 0x55e952d3 in
/// <c>FreeResourceSearch::IsTarget</c> S 00542a30.</item>
/// <item><see cref="StreetCarrier"/>: <c>good_helper</c> 0x7bff15ce in <c>Street::Update</c> S 00668e10, S 00668be0 and
/// <c>SpawnCarrierWithPackage</c> S 0064d020.</item>
/// <item><see cref="GroundResourceOnWater"/>: <c>fish</c> 0x4012e5a3 in <c>CanHoldResourceAtCell</c> S 00674210.</item>
/// </list>
/// <para>
/// core.game's data stage attaches the component to those goods after the original's property scripts ran
/// (<see cref="ApplyOriginalRules"/>), so a converted installation behaves as the original; a mod may move a rule to another
/// good in its own stage.
/// </para>
/// </summary>
public sealed class GoodRulesDef : ComponentDef
{
    bool doubledByCornSacrifice, timedWhileWorked, freeDepositNeedsNoTimer, streetCarrier, groundResourceOnWater;

    /// <summary>
    /// A product slot holding this good yields twice its amount while the owner's sacrifice modifier flag 12
    /// (<c>Effect_CornDoubleProduction</c>) is above 0 (S 00661c50, S 00663450; village-buildings.md §3.7).
    /// </summary>
    public bool DoubledByCornSacrifice { get => doubledByCornSacrifice; set => Set(ref doubledByCornSacrifice, value); }

    /// <summary>
    /// A deposit of this good gets a time-to-live of <c>workDuration + 5</c> while a worker works it
    /// (<c>NMovie::Working::Start</c> S 0077eda0; map-resources.md §3.9).
    /// </summary>
    public bool TimedWhileWorked { get => timedWhileWorked; set => Set(ref timedWhileWorked, value); }

    /// <summary>
    /// The free-deposit search for this (mining) good skips deposits with a running time-to-live
    /// (<c>FreeResourceSearch::IsTarget</c> S 00542a30; map-resources.md §3.9).
    /// </summary>
    public bool FreeDepositNeedsNoTimer { get => freeDepositNeedsNoTimer; set => Set(ref freeDepositNeedsNoTimer, value); }

    /// <summary>
    /// The settler good a street orders for its first carrier and a building sends a ware out with (S 00668e10,
    /// S 00668be0, S 0064d020; streets-transport.md §3.7, §3.11).
    /// </summary>
    public bool StreetCarrier { get => streetCarrier; set => Set(ref streetCarrier, value); }

    /// <summary>
    /// As a ground resource this good lies on water cells next to the shore and never on land (<c>CanHoldResourceAtCell</c>
    /// S 00674210; map-resources.md §3.8); every other ground resource lies on mining ground only.
    /// </summary>
    public bool GroundResourceOnWater { get => groundResourceOnWater; set => Set(ref groundResourceOnWater, value); }

    /// <summary>
    /// The good ids the executable compares, with the rule each one stands for (the literals at the addresses of the class
    /// remarks): corn 0x17626a03 (S 00663450), wood 0xcd6ec133 (S 0077eda0, S 00542a30), stone 0x55e952d3 (S 00542a30),
    /// <c>good_helper</c> 0x7bff15ce (S 00668e10, S 00668be0, S 0064d020), <c>fish</c> 0x4012e5a3 (S 00674210).
    /// </summary>
    static readonly (uint Id, Action<GoodRulesDef> Set)[] OriginalRules =
    {
        (0x17626a03, r => r.DoubledByCornSacrifice = true),
        (0xcd6ec133, r => r.TimedWhileWorked = true),
        (0xcd6ec133, r => r.FreeDepositNeedsNoTimer = true),
        (0x55e952d3, r => r.FreeDepositNeedsNoTimer = true),
        (0x7bff15ce, r => r.StreetCarrier = true),
        (0x4012e5a3, r => r.GroundResourceOnWater = true),
    };

    /// <summary>
    /// The original's rules attached to the goods with the ids the executable names (<see cref="OriginalRules"/>): the
    /// good's component is made when missing. A good the registry lacks is reported and its rule left out.
    /// </summary>
    public static void ApplyOriginalRules(Sadk.Engine.Registry.Registry registry, Action<string> warn)
    {
        foreach (var (id, set) in OriginalRules)
        {
            if (!registry.TryGetByOriginalId(BaseKinds.Good, unchecked((int)id), out var entry) || entry.Definition is not GoodDef good)
            {
                warn($"good rules: no good {id:x8} for the executable's rule");
                continue;
            }
            if (!good.TryGet<GoodRulesDef>(out var rules)) good.Add(rules = new GoodRulesDef());
            set(rules);
        }
    }

    /// <summary>
    /// The rules of a good; null when the data stage attached none.
    /// </summary>
    public static GoodRulesDef? Of(GoodDef good) => good.TryGet<GoodRulesDef>(out var rules) ? rules : null;

    /// <summary>
    /// The rules of a good's registry entry; null when it has none or is not a good.
    /// </summary>
    public static GoodRulesDef? Of(RegistryEntry good) => good.Definition is GoodDef g ? Of(g) : null;
}
