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
    BuildingBuffSet? buffKinds;
    Core.Game.Sacrifices.SacrificeModifierSet? buffModifiers;

    /// <summary>
    /// The building buffs of the match (<see cref="IBuildingBuff"/>, resolved once): the original's six and a mod's after them.
    /// </summary>
    public BuildingBuffSet BuffKinds => buffKinds ??= BuildingBuffSet.Resolve(World.Named);

    // the sacrifice modifiers the buffs read: the sacrifice system's, or the match's pieces without one
    Core.Game.Sacrifices.SacrificeModifierSet BuffModifiers => buffModifiers ??=
        World.TryGetSystem<Core.Game.Sacrifices.SacrificeSystem>(out var s) ? s.ModifierKinds : Core.Game.Sacrifices.SacrificeModifierSet.Resolve(World.Named);

    /// <summary>
    /// The buff tests of a building (<see cref="BuildingBuffSet.All"/>) over its owner's sacrifice modifiers and the match's
    /// product rule. The active military building is <c>Military::IsActiveMilitaryBuilding</c> S 0055fea0
    /// (<see cref="Military.Catapults.IsActiveMilitaryBuilding"/>): a headquarters type, a catapult, or a type with a soldier
    /// limit whose territory updater is active (building <c>+0xc4</c>, <c>TerritoryUpdater</c>, its <c>bActive</c> <c>+0x08</c>,
    /// the member <c>Building::StoreSavegame</c> S 0055c470 stores after the field connection).
    /// </summary>
    public BuildingBuffState BuffsOf(EntityId building) => ById(building) is { } b ? BuffsOf(b) : default;

    /// <summary>
    /// <see cref="BuffsOf(EntityId)"/> of a building at hand.
    /// </summary>
    public BuildingBuffState BuffsOf(Building b) =>
        World.View<ISacrificesView>() is { } sacrifices ? BuffsOf(b, sacrifices, World.Rules.TryGet<IProductAmountRule>(out var rule) ? rule : null) : default;

    // BuffsOf with the two lookups made by the caller, which asks for every building in a row (AnnounceRenderInputs)
    BuildingBuffState BuffsOf(Building b, ISacrificesView sacrifices, IProductAmountRule? productAmount)
    {
        var def = b.Definition;
        return BuffKinds.All(def, WorkOf(def), new BuffInputs(BuffModifiers, sacrifices, b.Owner, Military.Catapults.IsActiveMilitaryBuilding(b), productAmount));
    }
}
