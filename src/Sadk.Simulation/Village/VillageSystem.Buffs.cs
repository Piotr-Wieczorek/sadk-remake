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
    /// product rule. The active military building is <c>Military::IsActiveMilitaryBuilding</c> S 0055fea0
    /// (<see cref="Military.Catapults.IsActiveMilitaryBuilding"/>): a headquarters type, a catapult, or a type with a soldier
    /// limit whose territory updater is active (building <c>+0xc4</c>, <c>TerritoryUpdater</c>, its <c>bActive</c> <c>+0x08</c>,
    /// the member <c>Building::StoreSavegame</c> S 0055c470 stores after the field connection).
    /// </summary>
    public BuildingBuffState BuffsOf(EntityId building)
    {
        if (ById(building) is not { } b || World.View<ISacrificesView>() is not { } sacrifices) return default;
        var def = b.Definition;
        int owner = b.Owner;
        bool military = Military.Catapults.IsActiveMilitaryBuilding(b);
        var productAmount = World.Rules.TryGet<IProductAmountRule>(out var rule) ? rule : null;
        return BuildingBuffRules.All(def, WorkOf(def), new BuffInputs(t => sacrifices.Effective(owner, t), t => sacrifices.Flag(owner, t), military,
            owner, productAmount));
    }
}
