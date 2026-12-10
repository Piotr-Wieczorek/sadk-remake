using Sadk.Engine.Content;
using Sadk.Engine.Registry;

namespace Sadk.Engine.Simulation;

/// <summary>
/// What <see cref="IProductAmountRule"/> is asked: a product slot of a building about to yield its good.
/// </summary>
/// <param name="Type">the building's type</param>
/// <param name="Slot">the product slot, 0 or 1 (<c>BuildingProperty::GetGoods</c> S 00552f30)</param>
/// <param name="Good">the slot's good</param>
/// <param name="Amount">the slot's amount as the type defines it</param>
/// <param name="Player">the building's owner</param>
/// <param name="DoublingFlag">the owner's sacrifice modifier flag 12 (<see cref="SacrificeEffectType.CornDoubleProduction"/>,
/// <c>SacrificeModifiers +0x30</c>): above 0 while a blessing of the fields of the owner runs, 0 otherwise</param>
[ModApi]
public readonly record struct ProductAmountQuery(BuildingDef Type, int Slot, RegistryEntry Good, int Amount, int Player, int DoublingFlag);

/// <summary>
/// <c>production.productAmount</c>: how many units of its good a product slot yields when a building delivers it. The base
/// game's (core.game, after <c>SacrificePlayerTableRef::GetEntryWithModifiers</c> S 00661c50 →
/// <c>SacrificeModifiers::ApplyAmountDoubling</c> S 00663450): the amount doubled while <see cref="ProductAmountQuery.DoublingFlag"/>
/// is above 0 and the building is a farm (working mode 2) or the good is <c>corn</c> 0x17626a03 (the only good the original
/// compares, S 00661c6f; its fix doubles every farm's product). Asked by the
/// delivery of a finished cycle (<c>DeliverProducts</c> S 00565990), the extra packages a gatherer puts down
/// (<c>PutDownPackage</c> S 0077a8e0) and the building's sacrifice buff in the presentation (<c>S2CG::Building::Update</c>
/// S 006abcf0).
/// </summary>
[ModApi]
[GameRule("production.productAmount")]
public interface IProductAmountRule
{
    /// <summary>
    /// The units the slot yields (the query's <see cref="ProductAmountQuery.Amount"/> unchanged when nothing applies).
    /// </summary>
    int Amount(in ProductAmountQuery query);
}

/// <summary>
/// The base of a layer of <c>production.productAmount</c> (<see cref="StackedRule{TRule}"/>): every member
/// asks the layer below. A mod's layer derives from it, passes the rule's interface on and overrides what it changes;
/// <c>base.Member(query)</c> is the answer below.
/// </summary>
/// <param name="below">the implementation below this layer</param>
[ModApi]
public abstract class ProductAmountLayer(IProductAmountRule below) : StackedRule<IProductAmountRule>(below), IProductAmountRule
{
    /// <inheritdoc cref="IProductAmountRule.Amount"/>
    public virtual int Amount(in ProductAmountQuery query) => Below.Amount(query);
}

/// <summary>
/// What <see cref="IGroupMembershipRule"/> is asked: a need at the served node whose building has no entry in the
/// distribution group of the good it needs.
/// </summary>
/// <param name="Player">the group's owner</param>
/// <param name="Good">the needed good, whose group (<c>GoodArrangement::FindGroupForGood</c>) is selecting</param>
/// <param name="BuildingType">the need's building type as the distribution counts it: the building's type, for a construction
/// site the owner's default type (<c>Player_FindBuildingTypeProducingTribeGoodB4</c> S 00533b20)</param>
/// <param name="Site">the need is a construction site's</param>
[ModApi]
public readonly record struct GroupMembershipQuery(int Player, RegistryEntry Good, RegistryEntry BuildingType, bool Site);

/// <summary>
/// <c>transport.groupMembership</c>: which buildings a goods distribution group serves. A group (<c>NPlayer::GoodArrangement</c>,
/// built by <c>InitFromTribe</c> S 005c1370 from the types whose product needs a good of the group) hands its good out by
/// turns to its entries' building types (<c>GoodOrderBucket_SelectByArrangement</c> S 00652b70, from
/// <c>SelectOrderForNode</c> S 00652e00); a need whose type has no entry is never picked. The rule decides, when such a need is
/// met, whether its type joins the group. The base game's (core.game): always, with the type's default weight; the original
/// never admits one (<c>ArrangementBase::ReleaseId</c> S 005c3220 finds no entry and does nothing), so a building that needs a
/// grouped good for another reason than its product never receives it.
/// </summary>
[ModApi]
[GameRule("transport.groupMembership")]
public interface IGroupMembershipRule
{
    /// <summary>
    /// The weight with which the need's type becomes an entry of the group (appended and kept from then on, at least 0.001:
    /// <c>ArrangementBase::AddEntry</c> S 005c38a0), or null: it stays out.
    /// </summary>
    float? Admit(in GroupMembershipQuery query);
}

/// <summary>
/// The base of a layer of <c>transport.groupMembership</c> (<see cref="StackedRule{TRule}"/>): every member
/// asks the layer below. A mod's layer derives from it, passes the rule's interface on and overrides what it changes;
/// <c>base.Member(query)</c> is the answer below.
/// </summary>
/// <param name="below">the implementation below this layer</param>
[ModApi]
public abstract class GroupMembershipLayer(IGroupMembershipRule below) : StackedRule<IGroupMembershipRule>(below), IGroupMembershipRule
{
    /// <inheritdoc cref="IGroupMembershipRule.Admit"/>
    public virtual float? Admit(in GroupMembershipQuery query) => Below.Admit(query);
}
