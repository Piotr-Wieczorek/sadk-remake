using Core.Game.Entities;
using Core.Game.Military;
using Core.Game.Military.Barracks;
using Core.Game.Net;
using Core.Game.Village;
using Sadk.Engine.Content;
using Sadk.Engine.Simulation;

namespace Refined;

// The fixes of refined, as game rules (docs/remake/mods.md §14): each wraps the implementation below it (core.game's, the
// original's, or a mod's loaded before refined) and changes only the case the original gets wrong, starting from the answer
// below, so a mod below keeps what it changes. Each is switched by a match setting ([Rule(Setting)]): a match with it off
// does not have the layer, and the implementation below runs (the faithful branch: the original's code, unchanged).

/// <summary>
/// <c>production.productAmount</c>, fixed: while the owner's blessing of the fields runs (flag 12 above 0), every product slot of
/// a building whose type works in the farming mode (<see cref="BuildingWorkingMode.Farming"/>, <c>BuildingProperty +0x80 == 2</c>)
/// yields twice its amount, whatever its good. The original doubles only the literal good <c>corn</c> 0x17626a03 (the compare at
/// S 00661c6f in <c>GetEntryWithModifiers</c> S 00661c50), so the Egyptians' blessing (<c>sacrifice_nilfloodEgypt</c>) costs its
/// goods and changes nothing: their farm (<c>farmClay</c>) makes <c>egyptCorn</c>. The farming mode is what the original's own
/// presentation of the effect marks (the farm buff of <c>S2CG::Building::Update</c> S 006abcf0 tests working mode 2). Such a
/// slot yields twice what the implementation below gives it without the blessing (so <c>corn</c>, which the original doubles
/// itself, is doubled once); every other slot is asked to the implementation below. Switch: <c>refined.fieldBlessing</c>.
/// </summary>
[Rule(Setting = RefinedSettings.FieldBlessing)]
public sealed class FieldBlessingOfEveryFarm(IProductAmountRule below) : IProductAmountRule
{
    public int Amount(in ProductAmountQuery query) =>
        query.DoublingFlag > 0 && query.Type.Production.WorkingMode == BuildingWorkingMode.Farming
            ? below.Amount(query with { DoublingFlag = 0 }) * 2
            : below.Amount(query);
}

/// <summary>
/// <c>transport.groupMembership</c>, fixed: a need whose building type has no entry in the distribution group of its good makes
/// the type an entry, with the type's default weight (<c>bp_setArrangementValue</c>; <c>ArrangementBase::AddEntry</c> S 005c38a0
/// raises a weight below 0.001 to 0.001). The original's groups hold only the types whose product needs a good of the group
/// (<c>GoodArrangement::InitFromTribe</c> S 005c1370), and <c>SelectByArrangement</c> S 00652b70 picks only entries, so a building
/// that needs a grouped good for another reason never receives it: an olympic flame (its product
/// <c>sacrificeGoodOlympicFlame</c> lists wood, coinBav, oxen, goat, gold and halberd) ordered a sacrifice that costs milk
/// never becomes ready. A weight the implementation below gives comes first; the type's default only where it admits none.
/// Switch: <c>refined.groupedGoods</c>.
/// </summary>
[Rule(Setting = RefinedSettings.GroupedGoods)]
public sealed class GroupsAdmitEveryNeed(IGroupMembershipRule below) : IGroupMembershipRule
{
    public float? Admit(in GroupMembershipQuery query) =>
        below.Admit(query) ?? (query.BuildingType.Definition is BuildingDef type ? type.Production.ArrangementValue : null);
}

/// <summary>
/// <c>net.waterStreet</c>, changed: a water street crosses water of any depth, and its crossing is limited by its length, at most
/// <see cref="MaxWaterCells"/> water cells (the setting <c>refined.waterStreetLength</c>). The original bounds a water street
/// only by the depth of each cell (<c>Map_IsShallowWaterCell</c> S 0052e550, <c>cfg_setMaxWaterStreetWaterDepth</c>) and has no
/// length rule, so a narrow but deep strait cannot be crossed while a wide shallow bay can. The territory test stays the
/// original's. A cell is asked to the implementation below with the depth bound lifted, so a mod below keeps its own tests of
/// a cell. Switch: <c>refined.longWaterStreets</c>.
/// </summary>
[Rule(Setting = RefinedSettings.LongWaterStreets)]
public sealed class WaterStreetsByLength(IWaterStreetRule below) : IWaterStreetRule
{
    /// <summary>
    /// The most water cells a water street crosses.
    /// </summary>
    [MatchSetting(RefinedSettings.WaterStreetLength)] public int MaxWaterCells { get; set; } = 12;

    public bool AllowsCell(in WaterStreetCellQuery query) => below.AllowsCell(query with { MaxDepth = int.MaxValue });

    public bool AllowsLength(in WaterStreetLengthQuery query) => query.WaterCells <= MaxWaterCells && below.AllowsLength(query);
}

/// <summary>
/// <c>net.streetSplit</c>, changed: a flag placed on a paved (upgraded) street keeps both halves paved. The original builds
/// both as land streets (<c>NNet::System::PlaceFlag</c> S 00666900, a literal type 0), so a busy street loses its upgrade for
/// at least one measuring period (6001 ticks) by a flag the player puts on it. The halves still start with fresh traffic.
/// Only the implementation below's land half of a paved street is turned paved; any other type it gives stays.
/// Switch: <c>refined.pavedSplits</c>.
/// </summary>
[Rule(Setting = RefinedSettings.PavedSplits)]
public sealed class PavedHalvesStayPaved(IStreetSplitRule below) : IStreetSplitRule
{
    public StreetType HalfType(in StreetSplitQuery query)
    {
        var half = below.HalfType(query);
        return query.Type == StreetType.Upgraded && half == StreetType.Land ? StreetType.Upgraded : half;
    }
}

/// <summary>
/// <c>village.placeBuilding</c>, fixed: a place command may place only a type the build menu offers its sender
/// (<c>RebuildBuildingButtons</c> S 00634db0, ingame-ui.md §3.8.10): one of the sender's tribe (<c>tp_addBuilding</c>), with a
/// construction time above 0 and a size mask, not locked for the sender by the map script (<c>menu.lockBuilding</c>). The
/// original's handler (<c>HandlePlaceBuilding</c> S 00781980) checks none of the three, so a command can place another tribe's
/// building, a locked one, or a castle, which completes at once. A type the implementation below refuses stays refused.
/// Switch: <c>refined.placeChecks</c>.
/// </summary>
[Rule(Setting = RefinedSettings.PlaceChecks)]
public sealed class PlaceOnlyWhatTheMenuOffers(IPlaceBuildingRule below) : IPlaceBuildingRule
{
    public bool Allows(in PlaceBuildingQuery query) =>
        below.Allows(query) && !query.Locked && query.Building.Construction.ConstructionTime > 0 && query.Building.Size != 0
        && OfTribe(query);

    static bool OfTribe(in PlaceBuildingQuery query)
    {
        if (query.Tribe is null) return false;
        foreach (var r in query.Tribe.Buildings)
            if (r.Entry?.Id == query.Type.Id) return true;
        return false;
    }
}

/// <summary>
/// <c>map.patternFlush</c>, fixed: the construction flags are recomputed 4 cells around the changed cells on every side. The
/// original (<c>MapModifier_FlushDirtyRects</c> S 006730e0) moves both corners by −4 (<c>SUB …, 4</c> where + 4 is meant for the
/// far corner), so it reaches 4 cells towards the origin only and the places right and below a map script's pattern exchange
/// keep stale flags. The rectangle below is grown to the far corner + 4, within the map. Switch: <c>refined.patternFlush</c>.
/// </summary>
[Rule(Setting = RefinedSettings.PatternFlush)]
public sealed class PatternFlushBothWays(IPatternFlushRule below) : IPatternFlushRule
{
    public GridRect ConstructionRect(in PatternFlushQuery query) =>
        below.ConstructionRect(query).Include(Math.Clamp(query.Dirty.X1 + 4, 0, query.Width - 1), Math.Clamp(query.Dirty.Y1 + 4, 0, query.Height - 1));
}

/// <summary>
/// <c>military.soldierUpgrade</c>, fixed: a barracks' promotion starts its search at level 1, so it only raises a soldier. The
/// original (<c>VillageSoldierUpgrade_Finish</c> S 00569970) starts at level 0, whose cost is a weapon and a drink: with those in
/// the output stock it trains a new soldier there and its coin stays behind in the output stock. A higher first level the
/// implementation below gives is kept. Switch: <c>refined.soldierPromotion</c>.
/// </summary>
[Rule(Setting = RefinedSettings.SoldierPromotion)]
public sealed class PromoteOnlySoldiers(ISoldierUpgradeRule below) : ISoldierUpgradeRule
{
    public int FirstLevel(in SoldierUpgradeQuery query) => Math.Max(1, below.FirstLevel(query));
}

/// <summary>
/// <c>military.strike</c>, fixed: a strike's hit roll is measured against the defender's blocking chance
/// (<c>gp_setBlockingChance</c> of the opponent's soldier good), so a higher-level defender blocks more often. The original
/// (<c>NMovie::Fight::Start</c> S 007798d0) takes the striker's own chance, which acts as the striker's miss chance and grows with
/// its level (military.md §3.7). The moving-target penalty and the bow's hit-chance factor stay; the threshold is the
/// implementation below's, asked with the defender's chance in the striker's place. Strike value and damage pass through.
/// Switch: <c>refined.defenderBlocks</c>.
/// </summary>
[Rule(Setting = RefinedSettings.DefenderBlocks)]
public sealed class DefenderBlocks(IStrikeRule below) : IStrikeRule
{
    public int HitThreshold(in HitThresholdQuery query) => below.HitThreshold(query with { BlockingChance = query.OpponentBlockingChance });

    public int StrikeValue(in StrikeValueQuery query) => below.StrikeValue(query);

    public int Damage(in DamageQuery query) => below.Damage(query);
}
