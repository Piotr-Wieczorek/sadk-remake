using Core.Game.Village.Kernels;
using Sadk.Engine.Simulation;

namespace Core.Game.Village;

/// <remarks>
/// <para>
/// The buildings' buff tests as the presentation reads them (IBuildingBuffsView; S2CG::Building::Update S 006abcf0): reads only,
/// no state written, no random draw.
/// </para>
/// </remarks>
public sealed partial class VillageSystem : IBuildingBuffsView
{
    /// <summary>
    /// The buff tests of a building (<see cref="BuildingBuffRules.All"/>) over its owner's sacrifice modifiers and the match's
    /// product rule. The active military building (<c>Military::IsActiveMilitaryBuilding</c> S 0055fea0) [known]: a headquarters
    /// type (type <c>+0x54</c>, <c>+0xf1</c>, <c>+0xf5</c>), a catapult (<c>+0xb0</c>), or a type with a soldier limit
    /// (<c>+0x98</c>) whose building's object at <c>+0xc4</c> has its byte <c>+0x08</c> set. [TODO] S 0055fea0: that byte is not
    /// identified; the building's announced zone (<see cref="GarrisonChanged.Zone"/>) being set stands in for it [inferred].
    /// </summary>
    public BuildingBuffState BuffsOf(EntityId building)
    {
        if (ById(building) is not { } b || World.View<ISacrificesView>() is not { } sacrifices) return default;
        var def = b.Definition;
        int owner = b.Owner;
        bool military = IsHeadquartersType(def) || def.Military.Catapult || def.Military.SoldierLimit != 0 && b.ViewZone >= 0;
        var productAmount = World.Rules.TryGet<IProductAmountRule>(out var rule) ? rule : null;
        return BuildingBuffRules.All(def, WorkOf(def), new BuffInputs(t => sacrifices.Effective(owner, t), t => sacrifices.Flag(owner, t), military,
            owner, productAmount));
    }
}
