using Sadk.Engine.Simulation;

namespace Core.Game;

/// <summary>
/// The village's answers to the street net (<see cref="IStreetNetHooks"/>): a building's cell for the carrier taken over by
/// a split, and the building part of a flag's remove block reason. Removing a building with its flag
/// (<c>NVillage::System::RemoveBuilding</c>) and the settler orders of streets come with the village's removal and order
/// system.
/// </summary>
public sealed partial class VillageSystem : IStreetNetHooks
{
    MapPos? IStreetNetHooks.BuildingCell(EntityId building) => ById(building)?.Cell;

    /// <summary>
    /// The building part of <c>Flag::GetRemoveBlockReason</c> S 00669f70: 3 the building's military has a fight (not built
    /// yet: never), 2 the headquarters type (<c>depot</c>, <c>casern</c> and <c>territoryBuilding</c>), 4 a type that is not
    /// player-buildable (<c>constructionTime</c> below 1, <c>Entity_IsIdle_88_Flags</c>), else 0.
    /// </summary>
    int IStreetNetHooks.BuildingRemoveBlockReason(EntityId building)
    {
        if (ById(building) is not { } b) return 0;
        var d = b.Definition;
        if (d.Depot && d.Military.Casern && d.Military.TerritoryBuilding) return 2;
        if (d.Construction.ConstructionTime < 1) return 4;
        return 0;
    }
}
