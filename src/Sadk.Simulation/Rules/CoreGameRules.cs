using Core.Game.Logic;
using Sadk.Engine.Content;
using Sadk.Engine.Simulation;

namespace Core.Game.Rules;

/// <summary>
/// core.game's <c>production.productAmount</c> (<see cref="IProductAmountRule"/>): while the owner's blessing of the fields runs
/// (flag 12, <c>Effect_CornDoubleProduction</c>, <c>SacrificeModifiers +0x30</c>, above 0), a product slot yields twice its amount
/// when its building's type works in the farming mode (<see cref="BuildingWorkingMode.Farming"/>, <c>BuildingProperty +0x80 == 2</c>)
/// or its good carries the good rule <see cref="GoodRulesDef.DoubledByCornSacrifice"/> (<c>corn</c>, which core.game's data stage
/// gives it, quests-sacrifices-stats.md §3.2.5); otherwise the slot's amount unchanged. The farming mode is what the original's own
/// presentation of the effect marks (the farm buff of <c>S2CG::Building::Update</c> S 006abcf0 tests working mode 2).
/// <para>
/// [original-bug] S 00661c6f: <c>SacrificePlayerTableRef::GetEntryWithModifiers</c> S 00661c50 compares the slot's good with the
/// literal id <c>0x17626a03</c> (<c>corn</c>, <c>CMP [EAX],0x17626a03</c>) and only then asks
/// <c>SacrificeModifiers::ApplyAmountDoubling</c> S 00663450 (<c>GoodAmount::Set</c> S 00552c10 with <c>amount × 2</c>), so the
/// Egyptians' blessing (<c>sacrifice_nilfloodEgypt</c>) costs its goods and doubles nothing: their farm (<c>farmClay</c>) makes
/// <c>egyptCorn</c>. The remake doubles every farm's product.
/// </para>
/// </summary>
[SlotImplementation]
public sealed class CoreGameProductAmount : IProductAmountRule
{
    /// <summary>
    /// The one object the kernels and the presentation fall back on when they run without a world (tests).
    /// </summary>
    public static CoreGameProductAmount Instance { get; } = new();

    public int Amount(in ProductAmountQuery query) =>
        query.DoublingFlag > 0
        && (query.Type.Production.WorkingMode == BuildingWorkingMode.Farming || GoodRulesDef.Of(query.Good)?.DoubledByCornSacrifice == true)
            ? query.Amount * 2
            : query.Amount;
}

/// <summary>
/// core.game's <c>transport.groupMembership</c> (<see cref="IGroupMembershipRule"/>): a need whose building type has no entry in
/// the distribution group of its good makes the type an entry, with the type's default weight (<c>bp_setArrangementValue</c>,
/// <see cref="ProductionSection.ArrangementValue"/>; <c>ArrangementBase::AddEntry</c> S 005c38a0 raises a weight below 0.001 to
/// 0.001); a type that is no building type stays out.
/// <para>
/// [original-bug] S 005c1370: the original's groups hold only the types whose product needs a good of the group
/// (<c>GoodArrangement::InitFromTribe</c> S 005c1370), a need whose type has no entry is never picked
/// (<c>ArrangementBase::ReleaseId</c> S 005c3220 finds no entry and does nothing, <c>SelectByArrangement</c> S 00652b70 picks
/// only entries), so a building that needs a grouped good for another reason never receives it: an olympic flame (its product
/// <c>sacrificeGoodOlympicFlame</c> lists wood, coinBav, oxen, goat, gold and halberd) ordered a sacrifice that costs milk never
/// becomes ready. The remake admits every need.
/// </para>
/// </summary>
[SlotImplementation]
public sealed class CoreGameGroupMembership : IGroupMembershipRule
{
    public float? Admit(in GroupMembershipQuery query) =>
        query.BuildingType.Definition is BuildingDef type ? type.Production.ArrangementValue : null;
}
