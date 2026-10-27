using Sadk.Engine.Content;

namespace Sadk.Engine.Simulation;

/// <summary>
/// What the presentation reads of the map's info record (<c>MapInfo</c>, map-format.md "info"): its name and the players'
/// start positions.
/// </summary>
[ModApi]
public interface IMapInfoView
{
    /// <summary>
    /// The map's name: a text key in the original's maps.
    /// </summary>
    string Name { get; }

    /// <summary>
    /// The start position of each player slot, in slot order.
    /// </summary>
    IReadOnlyList<MapPos> StartPositions { get; }
}

/// <summary>
/// The pure building placement query of the placement interface (sim-boundary.md §6.1, <c>IQueries</c>): no state written,
/// no random draw.
/// </summary>
[ModApi]
public interface IBuildingPlacementQueries
{
    /// <summary>
    /// <c>GameQuery::CanPlaceBuildingTypeAt(type, cell, player)</c> S 005301c0 with its defaults: the centre not ignored, no
    /// second player, no border cell allowed.
    /// </summary>
    bool CanPlaceBuildingTypeAt(int player, BuildingDef type, MapPos cell);

    /// <summary>
    /// The type's placement rules alone (<see cref="PlacementRules.Allow"/>, mods.md §14.1): what build mode adds to the
    /// cell's construction flags, which hold the original's tests; true for a type without rules.
    /// </summary>
    bool PlacementRulesAllow(int player, BuildingDef type, MapPos cell);
}
