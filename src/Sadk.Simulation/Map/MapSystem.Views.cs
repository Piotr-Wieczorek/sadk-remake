using Sadk.Engine.Content;
using Sadk.Engine.Simulation;

namespace Core.Game.Map;

/// <remarks>
/// <para>
/// What the presentation reads of the map's info record and asks of the building placement (sim-boundary.md §6.1).
/// </para>
/// </remarks>
public sealed partial class MapSystem : IMapInfoView, IBuildingPlacementQueries
{
    string IMapInfoView.Name => Info.Name;

    IReadOnlyList<MapPos> IMapInfoView.StartPositions => Info.StartPositions;
    int IMapInfoView.MapType => Info.MapType;

    MapPos? IMapInfoView.StartOf(int slot) =>
        slot < 0 || slot >= Info.StartPositions.Count ? null
        : World.TryGetSystem<Village.VillageSystem>(out var village) && village.MapHeadquarters(slot) is { } headquarters ? headquarters
        : Info.StartPositions[slot];

    bool IBuildingPlacementQueries.CanPlaceBuildingTypeAt(int player, BuildingDef type, MapPos cell) =>
        Query.CanPlaceBuildingTypeAt(type, cell, player);

    bool IBuildingPlacementQueries.PlacementRulesAllow(int player, BuildingDef type, MapPos cell) =>
        PlacementRules.Allow(World, type, cell, player);
}
