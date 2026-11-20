using Core.Game.Net;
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
