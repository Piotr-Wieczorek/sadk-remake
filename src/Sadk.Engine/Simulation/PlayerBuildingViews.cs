using Sadk.Engine.Registry;

namespace Sadk.Engine.Simulation;

/// <summary>
/// What the statistics panel's buildings tab reads of a player's buildings of one type (<c>StatsBuilding::Refresh</c>
/// S 00643f60, <c>StatsBuilding::OnButtonClick</c> S 00643a90; hud-panels.md §3.1.6): the counts of the player's count cache,
/// the mean productivity and the mean hit point ratio, and the building nearest to a cell.
/// </summary>
[ModApi]
[ReadModel.Asked]
public interface IPlayerBuildingsView
{
    /// <summary>
    /// <c>Player::GetBuildingCount</c> S 005bf860 (finished) and <c>Player::GetConstructionCount</c> S 005bf880 (unfinished):
    /// the player's count cache for the type; (0, 0) for a type it holds none of.
    /// </summary>
    (int Finished, int Unfinished) CountOf(int player, RegistryEntry type);

    /// <summary>
    /// <c>GameQueryHelper::GetAverageBuildingProductivity</c> S 00533160: the mean productivity of the player's finished
    /// buildings of the type in percent, 0 when there is none.
    /// </summary>
    float AverageProductivity(int player, RegistryEntry type);

    /// <summary>
    /// <c>GameQueryHelper::GetAverageBuildingHealth</c> S 00533e60: the mean hit point ratio 0..1 of the player's buildings of
    /// the type (captured territory buildings of the same size included), 0 when there is none.
    /// </summary>
    float AverageHealth(int player, RegistryEntry type);

    /// <summary>
    /// <c>NVillage::System::FindNearestBuildingOfType(player, pos, type, completedOnly, maxDist)</c> S 00557830: the player's
    /// building of the type nearest to <paramref name="from"/> closer than <c>maxDist + 1</c>, the first of equal distances in
    /// the village's order; none when there is no such building.
    /// </summary>
    EntityId NearestOfType(int player, MapPos from, RegistryEntry type, int maxDist, bool completedOnly);
}
