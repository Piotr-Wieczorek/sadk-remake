using Core.Game.Logic;
using Sadk.Engine.Simulation;

namespace Core.Game.Rules;

/// <summary>
/// core.game's <c>production.productAmount</c> (<see cref="IProductAmountRule"/>), the original's:
/// <c>SacrificePlayerTableRef::GetEntryWithModifiers</c> S 00661c50 compares the slot's good with the literal id
/// <c>0x17626a03</c> (<c>corn</c>, <c>CMP [EAX],0x17626a03</c> at S 00661c6f) and only then asks
/// <c>SacrificeModifiers::ApplyAmountDoubling</c> S 00663450, which doubles the amount while the owner's flag 12
/// (<c>Effect_CornDoubleProduction</c>, <c>+0x30</c>) is above 0 (<c>GoodAmount::Set</c> S 00552c10 with <c>amount × 2</c>);
/// otherwise the slot's pair unchanged. The literal id is the good rule <see cref="GoodRulesDef.DoubledByCornSacrifice"/>, which
/// core.game's data stage gives that id (quests-sacrifices-stats.md §3.2.5). [original-bug] S 00661c50: so the Egyptians'
/// blessing (<c>sacrifice_nilfloodEgypt</c>) doubles nothing, their farms make <c>egyptCorn</c> (the remake's
/// docs/known-bugs.md); the Refined mod fixes it.
/// </summary>
[Rule]
public sealed class OriginalProductAmount : IProductAmountRule
{
    /// <summary>
    /// The one object the kernels and the presentation fall back on when they run without a world (tests).
    /// </summary>
    public static OriginalProductAmount Instance { get; } = new();

    public int Amount(in ProductAmountQuery query) =>
        GoodRulesDef.Of(query.Good)?.DoubledByCornSacrifice == true && query.DoublingFlag > 0 ? query.Amount * 2 : query.Amount;
}

/// <summary>
/// core.game's <c>transport.groupMembership</c> (<see cref="IGroupMembershipRule"/>), the original's: a distribution group
/// keeps the entries <c>GoodArrangement::InitFromTribe</c> S 005c1370 gave it; a need whose type has no entry is never picked
/// (<c>ArrangementBase::ReleaseId</c> S 005c3220 finds no entry and does nothing, <c>SelectByArrangement</c> S 00652b70 picks
/// only entries). [original-bug] S 005c1370: so an olympic flame ordered a sacrifice that costs milk never receives the milk
/// (the remake's docs/known-bugs.md); the Refined mod fixes it.
/// </summary>
[Rule]
public sealed class OriginalGroupMembership : IGroupMembershipRule
{
    public float? Admit(in GroupMembershipQuery query) => null;
}
