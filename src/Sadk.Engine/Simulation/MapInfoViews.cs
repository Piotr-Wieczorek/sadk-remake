using Sadk.Engine.Content;

namespace Sadk.Engine.Simulation;

/// <summary>
/// What the presentation reads of the map's info record (<c>MapInfo</c>, map-format.md "info"): its name and the players'
/// start positions.
/// </summary>
[ModApi]
[ReadModel.Asked]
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

    /// <summary>
    /// Where a player slot's game starts: the start position, unless the map says otherwise (core.game: the headquarters that the
    /// map has for the player, docs/remake/map-editor.md §6); null for a slot without one.
    /// </summary>
    MapPos? StartOf(int slot) => slot >= 0 && slot < StartPositions.Count ? StartPositions[slot] : null;

    /// <summary>
    /// <c>MapInfo+0x1d0</c>: the type the match was started as (<see cref="MapTypes"/>), which a save keeps; the setup of a
    /// loaded match says <see cref="MapTypes.Save"/> instead. The original's player lists, names and avatars ask this one
    /// (<c>Player::IsShownInPlayerLists</c> S 005be7a0, <c>Player_GetDisplayName</c> S 00645da0, <c>Avatar::SetupForPlayer</c>
    /// S 0060eac0), so a loaded campaign shows its players as the campaign did.
    /// </summary>
    int MapType { get; }
}

/// <summary>
/// The pure building placement query of the placement interface (sim-boundary.md §6.1, <c>IQueries</c>): no state written,
/// no random draw.
/// </summary>
[ModApi]
[ReadModel.Asked]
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
