using Sadk.Engine;
using Sadk.Engine.Content;
using Sadk.Engine.Simulation;

namespace Core.Game.AI.Economy;

/// <summary>
/// The roles the computer players' economy looks building types and goods up by (ai-player.md §6.4), by name: a building
/// type's role is asked of <c>ai.buildingRole</c> (<see cref="IAiBuildingRoleRule"/>), a good's is its
/// <see cref="AiGoodRolesDef"/>. A mod gives its own type or good a base role, or names a role of its own for its own tasks
/// (<see cref="EconomyTribe.FindBuildingWithRole"/>, <see cref="AiGoodRolesDef.Has"/>).
/// </summary>
[ModApi(Since = "0.4")]
public static class AiRoleNames
{
    /// <summary>
    /// A building type: the mine, <c>size</c> 8 (<c>AiTribe_FindMode6Size8BuildingForResource</c> S 0059f850, the normal and
    /// special producer maps of <c>NeedsConstruction::RebuildTypeMaps</c> S 005936e0, <c>ScoreSite</c> S 00534830, the AI
    /// building's mine flag); where the original asks working mode 6 as well, its caller asks that beside the role.
    /// </summary>
    public const string Mine = "mine";

    /// <summary>
    /// A building type: the shipyard, <c>size</c> bit 0x10 (<c>AiTribe_FindBuildingWithSizeBit10</c> S 0059f580).
    /// </summary>
    public const string Shipyard = "shipyard";

    /// <summary>
    /// A building type: the plain depot, <c>depot</c> and not both casern and territory building
    /// (<c>AiTribe_FindPlainDepotBuilding</c> S 0059f940).
    /// </summary>
    public const string PlainDepot = "plainDepot";

    /// <summary>
    /// A building type: the hunter, a slot-0 product and working mode 7 (<c>AiTribe_FindProducerWithWorkingMode7</c> S 0059f5f0).
    /// </summary>
    public const string Hunter = "hunter";

    /// <summary>
    /// A building type: the gatherer of a resource, a slot-0 product and working mode 1 (<c>AiTribe_FindMode1ProducerOfResource…</c>
    /// S 0059f9d0, S 0059fa60: the woodcutter and the stone gatherer of the cell clearing).
    /// </summary>
    public const string Gatherer = "gatherer";

    /// <summary>
    /// A building type: the fisher, a slot-0 product and working mode 3 (<c>AiTribe_FindMode3ProducerOfResource…</c> S 0059fb80).
    /// </summary>
    public const string Fisher = "fisher";

    /// <summary>
    /// A building type: the planter, a planting deposit (<c>BuildingProperty</c> +0xd4; <c>AiTribe_FindBuildingPlantingResource…</c>
    /// S 0059f6f0: the forester).
    /// </summary>
    public const string Planter = "planter";

    /// <summary>
    /// A building type: the sacrifice site, working mode 9 (<c>AiTribe_GetGoodOfWorkingMode9Building</c> S 0059f670, the AI
    /// building's sacrifice flag).
    /// </summary>
    public const string Sacrifice = "sacrifice";

    /// <summary>
    /// A good: the timber the woodcutters gather and the foresters plant (<see cref="AiGoodRolesDef.Timber"/>).
    /// </summary>
    public const string Timber = "timber";

    /// <summary>
    /// A good: the stone of the stone gatherers and the stone mine (<see cref="AiGoodRolesDef.Stone"/>).
    /// </summary>
    public const string Stone = "stone";

    /// <summary>
    /// A good: the fish whose fisher's product the production control switches (<see cref="AiGoodRolesDef.Fish"/>).
    /// </summary>
    public const string Fish = "fish";

    /// <summary>
    /// A good: the ship a shipyard produces (<see cref="AiGoodRolesDef.Ship"/>).
    /// </summary>
    public const string Ship = "ship";
}

/// <summary>
/// What <see cref="IAiBuildingRoleRule.Has"/> is asked: whether a building type has a role (<see cref="AiRoleNames"/>, or a
/// mod's own name).
/// </summary>
/// <param name="Type">the building type</param>
/// <param name="Role">the role's name</param>
[ModApi(Since = "0.4")]
public readonly record struct AiBuildingRoleQuery(BuildingDef Type, string Role);

/// <summary>
/// <c>ai.buildingRole</c>: whether a building type has a role in the computer players' economy (ai-player.md §6.4): the tribe
/// finders (<see cref="EconomyTribe"/>: the first tribe type with the role, in script order), the mines of the producer
/// priority and the stone mine, the site score's mine test and the AI building's flags ask it. The base game's (core.game,
/// <see cref="CoreGameAiBuildingRole"/>) answers the original's tests of each role (<see cref="AiRoleNames"/>) and no other
/// name; a mod's building of its own placement class is the computer players' mine or shipyard where its layer says so.
/// <code><![CDATA[
/// [SlotImplementation]
/// public sealed class DeepMines(IAiBuildingRoleRule below) : AiBuildingRoleLayer(below)
/// {
///     public override bool Has(in AiBuildingRoleQuery q) =>
///         (q.Role == AiRoleNames.Mine && q.Type.Entry?.Key == "deep.mine") || base.Has(q);
/// }
/// ]]></code>
/// <para>
/// A pure function of its query, asked while the computer players activate and as they build (the site score asks it for
/// every site it weighs).
/// </para>
/// </summary>
[ModApi(Since = "0.4")]
[Slot("ai.buildingRole")]
public interface IAiBuildingRoleRule
{
    /// <summary>
    /// The type has the role.
    /// </summary>
    bool Has(in AiBuildingRoleQuery q);
}

/// <summary>
/// core.game's <c>ai.buildingRole</c> (<see cref="IAiBuildingRoleRule"/>): the original's test of each role
/// (<see cref="Original"/>).
/// </summary>
[ModApi(Since = "0.4")]
[SlotImplementation]
public class CoreGameAiBuildingRole : IAiBuildingRoleRule
{
    /// <summary>
    /// The one object a world without a rule set falls back on (tests).
    /// </summary>
    public static CoreGameAiBuildingRole Instance { get; } = new();

    /// <summary>
    /// The original's test of the role (<see cref="Original"/>).
    /// </summary>
    public virtual bool Has(in AiBuildingRoleQuery q) => Original(q.Type, q.Role);

    /// <summary>
    /// The original's test of a role (the addresses at <see cref="AiRoleNames"/>); false for a name the original has no test of.
    /// </summary>
    public static bool Original(BuildingDef b, string role) => role switch
    {
        AiRoleNames.Mine => b.Size == 8,
        AiRoleNames.Shipyard => (b.Size & 0x10) != 0,
        AiRoleNames.PlainDepot => b.Depot && !(b.Military.Casern && b.Military.TerritoryBuilding),
        AiRoleNames.Hunter => AiData.HasProduct(b, 0) && b.Production.WorkingMode == BuildingWorkingMode.Hunting,
        AiRoleNames.Gatherer => AiData.HasProduct(b, 0) && b.Production.WorkingMode == BuildingWorkingMode.Mining,
        AiRoleNames.Fisher => AiData.HasProduct(b, 0) && b.Production.WorkingMode == BuildingWorkingMode.Fishing,
        AiRoleNames.Planter => AiData.PlantedGood(b) != -1,
        AiRoleNames.Sacrifice => b.Production.WorkingMode == BuildingWorkingMode.Sacrifice,
        _ => false,
    };
}
