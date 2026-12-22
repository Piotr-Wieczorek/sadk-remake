using Sadk.Engine.Registry;

namespace Sadk.Engine.Simulation;

/// <summary>
/// The kind of a street (<c>NNet::Street +0xe4</c>, streets-transport.md §2.3).
/// </summary>
[ModApi]
public enum StreetType
{
    /// <summary>
    /// A land street with one carrier.
    /// </summary>
    Land = 0,

    /// <summary>
    /// An upgraded land street: a second carrier is ordered.
    /// </summary>
    Upgraded = 1,

    /// <summary>
    /// A water street over shallow water.
    /// </summary>
    Water = 2,

    /// <summary>
    /// The street-graph image of a ship route between two harbour flags; no map registration, no carrier.
    /// </summary>
    Sea = 3,
}

/// <summary>
/// A street was attached to both its flags (the original's "street added", callback slot +0x3c, raised once by
/// <c>NNet::System::BuildStreet</c> S 00666d00 after the flags are linked, and by <c>Street::PostLoad</c> after a load;
/// sim-boundary.md §5.1): the common part of <see cref="EntityAdded"/> (the cell is the street's middle cell) with what its
/// drawing needs: the cell path from the start flag's cell to the end flag's, the type and both flags. A sea street (type 3)
/// raises none. A street under construction is not attached and raises none either; its cells come with
/// <see cref="StreetPlannerChanged"/>.
/// </summary>
[ModApi]
public sealed record StreetAdded(EntityId Id, int Owner, MapPos Cell, FinePos FinePos, AddReason Reason, IReadOnlyList<MapPos> Path,
    StreetType StreetType, EntityId StartFlag, EntityId EndFlag)
    : EntityAdded(Id, EntityKind.Street, null, Owner, Cell, FinePos, Reason);

/// <summary>
/// A land street became an upgraded street (type 1) at the end of a measuring period (<c>NNet::Street::Update</c>
/// S 00668e10, callback slot +0x44): the original's scene draws it with texture set 1 from then on and promotes the crossings
/// at both ends (world-objects-rendering.md §3.6).
/// </summary>
[ModApi]
public sealed record StreetUpgraded(EntityId Street, int Owner) : SimEvent;

/// <summary>
/// A player's street planner changed (presentation only, new in the remake; streets-transport.md §3.2, game-commands.md §2.6):
/// it replaces the original executors' direct calls into the local street placement mode (close the mode, remove the last
/// waypoint) and shows the street under construction, which raises no entity events because it is not attached.
/// <c>State</c> is the planner's: 1 no route found, 2 part of the path committed, 3 extended, 4 path taken (built), 5
/// construction started, 6 cancelled. <c>Path</c> is the street under construction's cell path (empty when none) and
/// <c>Street</c> its id (<see cref="EntityId.None"/> when none). <c>Command</c> is the original command id that caused the
/// change (0 for the per-tick validity check).
/// </summary>
[ModApi]
public sealed record StreetPlannerChanged(int Player, int State, IReadOnlyList<MapPos> Path, StreetType StreetType, EntityId Street,
    int Command) : SimEvent;

/// <summary>
/// What the presentation and the panels read of one street (sim-boundary.md §6.1).
/// </summary>
[ModApi]
[ReadModel.Streamed(typeof(StreetAdded), typeof(StreetUpgraded), typeof(EntityRemoved))]
public interface IStreetView : IEntityView
{
    /// <summary>
    /// Every cell from the start flag's cell to the end flag's (or to the open end of a street under construction).
    /// </summary>
    IReadOnlyList<MapPos> Path { get; }

    StreetType StreetType { get; }

    /// <summary>
    /// Both flag references are valid; a street under construction is not attached.
    /// </summary>
    bool Attached { get; }

    EntityId StartFlag { get; }
    EntityId EndFlag { get; }

    /// <summary>
    /// The first carrier slot (+0x78), <see cref="EntityId.None"/> when empty.
    /// </summary>
    EntityId Carrier { get; }

    /// <summary>
    /// The second carrier slot (+0x98): the pack animal or second helper of an upgraded street.
    /// </summary>
    EntityId SecondCarrier { get; }

    /// <summary>
    /// The edge weight (+0xd4).
    /// </summary>
    int Length { get; }
}

/// <summary>
/// One link of a flag: the flag at the other end and the street (<c>NNet::FlagLink</c>).
/// </summary>
[ModApi]
public readonly record struct FlagLinkView(EntityId Other, EntityId Street);

/// <summary>
/// One of a flag's six package stacks: the good it holds (null when empty), how many, and its packages in push order (the
/// stack's <c>PackageContainer</c> vector, <c>PackageStack::Push</c> S 006713a0; a package a carrier has taken in hand stays
/// in it until it is detached).
/// </summary>
[ModApi]
public readonly record struct FlagStackView(RegistryEntry? Good, int Count, int Capacity)
{
    /// <summary>
    /// The stack's packages in push order.
    /// </summary>
    public IReadOnlyList<EntityId> Packages { get; init; } = Array.Empty<EntityId>();
}

/// <summary>
/// The street net of a world as the presentation reads it (sim-boundary.md §6.1; streets-transport.md §2): flags and streets
/// per player in creation order, streets under construction included. Valid between two advances of the tick driver.
/// </summary>
[ModApi]
[ReadModel.Asked]
public interface IStreetNetView
{
    /// <summary>
    /// A player's flags in creation order.
    /// </summary>
    IReadOnlyList<IEntityView> FlagsOf(int player);

    /// <summary>
    /// A player's streets in creation order, including a street under construction.
    /// </summary>
    IReadOnlyList<IStreetView> StreetsOf(int player);

    /// <summary>
    /// A street by id (any player), or null.
    /// </summary>
    IStreetView? Street(EntityId id);

    /// <summary>
    /// The links of a flag in attach order; false for an unknown flag.
    /// </summary>
    bool LinksOf(EntityId flag, List<FlagLinkView> into);

    /// <summary>
    /// The six stacks of a flag; false for an unknown flag.
    /// </summary>
    bool StacksOf(EntityId flag, List<FlagStackView> into);
}

/// <summary>
/// The pure street queries of the placement interface (sim-boundary.md §6.1, <c>IQueries</c>): their own scratch buffers and
/// their own cell search, no random draw, never the street net's checksummed path-cost cache or the flags' search marks.
/// </summary>
[ModApi]
[ReadModel.Asked]
public interface IStreetNetQueries
{
    /// <summary>
    /// <c>GameQuery::CanPlaceFlagAt(cell, player, allowBorder = false)</c> S 0052f8a0.
    /// </summary>
    bool CanPlaceFlagAt(int player, MapPos cell);

    /// <summary>
    /// The street placement preview (<c>ai::game::StreetBuildMode</c>, which runs its own planner on points only): the street
    /// search of <paramref name="type"/> from the last cell of <paramref name="path"/> (its cells so far, starting at a flag)
    /// to <paramref name="to"/>, with the original's step costs and tie-breaks. Writes the found cells (the path's last cell
    /// first, <paramref name="to"/> last) and returns true, or false when there is no route.
    /// </summary>
    bool PreviewStreet(int player, StreetType type, IReadOnlyList<MapPos> path, MapPos to, List<MapPos> cells) =>
        PreviewStreet(player, type, path, to, cells, EntityId.None);

    /// <summary>
    /// <see cref="PreviewStreet(int, StreetType, IReadOnlyList{MapPos}, MapPos, List{MapPos})"/> with the street whose cells the
    /// search may cross (the points planner's reference street, <c>StreetConstructorPoints +0x28/+0x2c</c>, which
    /// <c>StreetBuildMode::RebuildPath</c> S 0078b510 sets to the player's street under construction).
    /// </summary>
    bool PreviewStreet(int player, StreetType type, IReadOnlyList<MapPos> path, MapPos to, List<MapPos> cells, EntityId street);

    /// <summary>
    /// <c>GameQuery::CanStreetPassCell(cell, player, type, street)</c> S 0052fb10.
    /// </summary>
    bool CanStreetPassCell(MapPos cell, int player, StreetType type, EntityId street);

    /// <summary>
    /// <c>GameQuery::CanStreetStepTo(from, to, player, pathSoFar = null, street)</c> S 0052f5c0.
    /// </summary>
    bool CanStreetStepTo(MapPos from, MapPos to, int player, EntityId street) => CanStreetStepTo(from, to, player, null, street);

    /// <summary>
    /// <c>GameQuery::CanStreetStepTo(from, to, player, pathSoFar, street)</c> S 0052f5c0: from the second cell of
    /// <paramref name="pathSoFar"/> on, the step must start in water (the street cursor's slope markers pass the street's path,
    /// <c>Cursor::DrawStreetSlopeMarkers</c> S 00788f90).
    /// </summary>
    bool CanStreetStepTo(MapPos from, MapPos to, int player, IReadOnlyList<MapPos>? pathSoFar, EntityId street);

    /// <summary>
    /// <c>GameQuery::IsPlayerUnlinkedShoreFlagAt(cell, player)</c> S 0052daa0: the cell is on the map, the player has a flag
    /// there (<c>NNet::System::FindFlagAt</c>) and it may start a water street (<c>Flag::CanConnectWaterStreet</c>).
    /// </summary>
    bool IsPlayerUnlinkedShoreFlagAt(int player, MapPos cell);

    /// <summary>
    /// The street the player's planner is building while its construction is active (<c>StreetPlanner::IsConstructionActive</c>
    /// S 00663780, then <c>FindStreet</c>), <see cref="EntityId.None"/> otherwise.
    /// </summary>
    EntityId ConstructionStreetOf(int player);

    /// <summary>
    /// <c>StreetPlanner::IsPathValid</c> S 00663900 of the player's planner.
    /// </summary>
    bool IsPlannerPathValid(int player);

    /// <summary>
    /// <c>GameQuery::CanCompleteStreet</c> S 005300e0 for a path of cells.
    /// </summary>
    bool CanCompleteStreet(int player, StreetType type, IReadOnlyList<MapPos> path);

    /// <summary>
    /// <c>Flag::GetRemoveBlockReason</c> S 00669f70: 0 removable, else the reason (game-commands.md, 0x20005); -1 for an
    /// unknown flag.
    /// </summary>
    int GetRemoveBlockReason(EntityId flag);

    /// <summary>
    /// <c>Flag::GetWaterStreetBlockReason</c> S 0066a020: 0 a water street may start here, 1 harbour-linked, 2 not a shore
    /// cell; -1 for an unknown flag.
    /// </summary>
    int GetWaterStreetBlockReason(EntityId flag);
}
