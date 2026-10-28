using Core.Game.Map;
using Sadk.Engine;
using Sadk.Engine.Content;
using Sadk.Engine.Simulation;

namespace Core.Game.Village;

/// <summary>
/// The friendly forms of core.game's building operations on the objects they act on (the SDK guide, "Friendly forms"):
/// lookups on the registry and the world, the site tests on a building type. The definitions are the engine's, which knows
/// nothing of core.game, so their forms are extension methods here; each calls the operation it names.
/// </summary>
[ModApi]
public static class BuildingExtensions
{
    /// <summary>
    /// The building type of <paramref name="key"/> (<see cref="Sadk.Engine.Registry.Registry.Get{T}(string)"/>).
    /// </summary>
    public static BuildingDef Building(this Sadk.Engine.Registry.Registry registry, string key) => registry.Get<BuildingDef>(key);

    /// <summary>
    /// The good of <paramref name="key"/> (<see cref="Sadk.Engine.Registry.Registry.Get{T}(string)"/>).
    /// </summary>
    public static GoodDef Good(this Sadk.Engine.Registry.Registry registry, string key) => registry.Get<GoodDef>(key);

    /// <summary>
    /// The building with the id (<see cref="VillageSystem.ById"/>), or null.
    /// </summary>
    public static Building? Building(this World world, EntityId id) => world.System<VillageSystem>().ById(id);

    /// <summary>
    /// The building anchored on the cell (<see cref="VillageSystem.BuildingAt"/>), or null.
    /// </summary>
    public static Building? BuildingAt(this World world, MapPos cell) => world.System<VillageSystem>().BuildingAt(cell);

    /// <summary>
    /// The place command's whole site test (<see cref="GameQuery.CanPlaceBuildingTypeAt"/>, <c>GameQuery::CanPlaceBuildingTypeAt</c>
    /// S 005301c0 with the type's placement rules): whether <paramref name="player"/> may place the type on
    /// <paramref name="cell"/> now; false in a world without a map.
    /// </summary>
    public static bool CanPlaceAt(this BuildingDef type, World world, MapPos cell, int player) =>
        world.TryGetSystem<MapSystem>(out var map) && map.Query.CanPlaceBuildingTypeAt(type, cell, player);

    /// <summary>
    /// Only the type's placement rules (<see cref="PlacementRules.Allow"/>), without the original's tests of the ground: what
    /// a building that already stands on <paramref name="cell"/> asks of another type it could become.
    /// </summary>
    public static bool RulesAllowAt(this BuildingDef type, World world, MapPos cell, int player) =>
        PlacementRules.Allow(world, type, cell, player);
}
