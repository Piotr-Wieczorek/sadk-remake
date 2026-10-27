using Core.Game.Entities;
using Sadk.Engine.Simulation;

namespace Core.Game.Village;

/// <remarks>
/// <para>
/// The village's links to the resources (core.game's ResourceSystem; map-resources.md §3.9, §3.10): the linked deposit and hunted
/// animal of a building, forgotten when the resources break the link.
/// </para>
/// </remarks>
public sealed partial class VillageSystem : IResourceLinkHandler
{
    internal ResourceSystem? ResourceSys { get; private set; }

    /// <summary>
    /// A deposit reserved by the building went away (<c>VillageLink_UnlinkDeposit</c>): the building forgets it.
    /// </summary>
    public void DepositUnlinked(EntityId building, Deposit deposit)
    {
        if (ById(building) is { } b && b.Deposit == deposit.Id) b.Deposit = EntityId.None;
    }

    /// <summary>
    /// The hunt link of the building broke (<c>VillageLink_UnlinkHuntedAnimal</c>): the building forgets the animal.
    /// </summary>
    public void HuntedAnimalUnlinked(EntityId building, Animal animal)
    {
        if (ById(building) is { } b && b.Animal == animal.Id) b.Animal = EntityId.None;
    }
}
