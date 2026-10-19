using Sadk.Engine.Content;
using Sadk.Engine.Simulation;

namespace Refined;

// The fixes of refined, as game rules (docs/remake/mods.md §14): each wraps the implementation below it (core.game's, the
// original's) and changes only the case the original gets wrong.

/// <summary>
/// <c>production.productAmount</c>, fixed: while the owner's blessing of the fields runs (flag 12 above 0), every product slot of
/// a building whose type works in the farming mode (<see cref="BuildingWorkingMode.Farming"/>, <c>BuildingProperty +0x80 == 2</c>)
/// yields twice its amount, whatever its good. The original doubles only the literal good <c>corn</c> 0x17626a03 (the compare at
/// S 00661c6f in <c>GetEntryWithModifiers</c> S 00661c50), so the Egyptians' blessing (<c>sacrifice_nilfloodEgypt</c>) costs its
/// goods and changes nothing: their farm (<c>farmClay</c>) makes <c>egyptCorn</c>. The farming mode is what the original's own
/// presentation of the effect marks (the farm buff of <c>S2CG::Building::Update</c> S 006abcf0 tests working mode 2). Every
/// other slot is asked to the implementation below. Switch: <c>refined.fieldBlessing</c>.
/// </summary>
[Rule(Setting = RefinedSettings.FieldBlessing)]
public sealed class FieldBlessingOfEveryFarm(IProductAmountRule below) : IProductAmountRule
{
    public int Amount(in ProductAmountQuery query) =>
        query.DoublingFlag > 0 && query.Type.Production.WorkingMode == BuildingWorkingMode.Farming ? query.Amount * 2 : below.Amount(query);
}

/// <summary>
/// <c>transport.groupMembership</c>, fixed: a need whose building type has no entry in the distribution group of its good makes
/// the type an entry, with the type's default weight (<c>bp_setArrangementValue</c>; <c>ArrangementBase::AddEntry</c> S 005c38a0
/// raises a weight below 0.001 to 0.001). The original's groups hold only the types whose product needs a good of the group
/// (<c>GoodArrangement::InitFromTribe</c> S 005c1370), and <c>SelectByArrangement</c> S 00652b70 picks only entries, so a building
/// that needs a grouped good for another reason never receives it: an olympic flame (its product
/// <c>sacrificeGoodOlympicFlame</c> lists wood, coinBav, oxen, goat, gold and halberd) ordered a sacrifice that costs milk
/// never becomes ready. Switch: <c>refined.groupedGoods</c>.
/// </summary>
[Rule(Setting = RefinedSettings.GroupedGoods)]
public sealed class GroupsAdmitEveryNeed(IGroupMembershipRule below) : IGroupMembershipRule
{
    public float? Admit(in GroupMembershipQuery query) =>
        query.BuildingType.Definition is BuildingDef type ? type.Production.ArrangementValue : below.Admit(query);
}
