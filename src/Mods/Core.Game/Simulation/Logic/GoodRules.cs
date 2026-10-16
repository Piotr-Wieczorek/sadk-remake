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
/// TODO (core.game's data stage): attach this component to <c>corn</c>, <c>wood</c>, <c>stone</c>, <c>good_helper</c> and <c>fish</c>
/// with the flags above when the original's property scripts have run, so a converted installation behaves as the
/// original. Until then no good carries a rule.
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
    /// The rules of a good; null when the data stage attached none.
    /// </summary>
    public static GoodRulesDef? Of(GoodDef good) => good.TryGet<GoodRulesDef>(out var rules) ? rules : null;

    /// <summary>
    /// The rules of a good's registry entry; null when it has none or is not a good.
    /// </summary>
    public static GoodRulesDef? Of(RegistryEntry good) => good.Definition is GoodDef g ? Of(g) : null;
}
