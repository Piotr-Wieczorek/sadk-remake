using Core.Game.Net;
using Sadk.Engine.Registry;
using Sadk.Engine.Simulation;

namespace Core.Game.Village;

/// <summary>
/// The village's answers to the street net (<see cref="IStreetNetHooks"/>), owned by the <see cref="VillageSystem"/>: a
/// building's cell for the carrier taken over by a split, the building part of a flag's remove block reason, the building of a
/// removed flag (<c>RemoveBuilding</c> with spilling) and the settler orders of streets (the order system).
/// </summary>
/// <param name="village">The village: its buildings and its order system.</param>
public sealed class VillageStreetNetHooks(VillageSystem village) : IStreetNetHooks
{
    /// <inheritdoc/>
    public MapPos? BuildingCell(EntityId building) => village.ById(building)?.Cell;

    /// <summary>
    /// The last step of <c>NNet::System::RemoveFlag</c> S 00665c10: <c>NVillage::System::RemoveBuilding(building, true)</c>.
    /// </summary>
    public void RemoveBuilding(EntityId building)
    {
        if (village.ById(building) is { } b) village.RemoveBuilding(b, true);
    }

    /// <summary>
    /// <c>OrderSystem::CreateOrder(good)</c> linked to the street (<c>Street::Update</c> S 00668e10), its target the street's
    /// start flag (<c>street +0x38</c>).
    /// </summary>
    public EntityId? CreateStreetOrder(Street street, RegistryEntry good) =>
        street.Start is { } flag ? village.CreateStreetOrder(street.Id, flag, good).Id : null;

    /// <summary>
    /// <c>OrderSystem::RemoveOrder</c>: a pending order of a removed street or flag goes.
    /// </summary>
    public void RemoveOrder(EntityId order)
    {
        if (village.OrderById(order) is { } o) village.RemoveOrder(o);
    }

    /// <summary>
    /// The building part of <c>Flag::GetRemoveBlockReason</c> S 00669f70: 3 the building's military has a valid fight reference
    /// (<c>Military+0x70</c>, id high dword at +0x84, <see cref="Building.Fight"/>; the destroy button then shows
    /// <c>Action_Flag_Destroy_3</c>), 2 the headquarters type (<c>depot</c>, <c>casern</c> and <c>territoryBuilding</c>), 4 a type
    /// that is not player-buildable (<c>constructionTime</c> below 1, <c>Entity_IsIdle_88_Flags</c>), else 0.
    /// </summary>
    public int BuildingRemoveBlockReason(EntityId building)
    {
        if (village.ById(building) is not { } b) return 0;
        if (b.Fight.IsValid) return 3;
        var d = b.Definition;
        if (d.Depot && d.Military.Casern && d.Military.TerritoryBuilding) return 2;
        if (d.Construction.ConstructionTime < 1) return 4;
        return 0;
    }
}
