using Sadk.Engine;
using Core.Game.Entities;
using Sadk.Engine.Registry;
using Sadk.Engine.Simulation;

namespace Core.Game.Navy;

/// <summary>
/// A sea route between two harbours (<c>ai::navy::NavyShipRoute</c>, 0xa0 bytes, navy.md §2.3; map-format.md §6.2): the harbour
/// at <c>path[0]</c> and the one at the last cell, the ships assigned to it (+0x58, in assignment order; at most one per player,
/// <see cref="SeaRoutes.CanPlayerAssignShip"/>), its sea street (+0x68, the street of type 3 while it exists) and the stored
/// path from A's exit to B's exit. Its cell is the path's first cell.
/// </summary>
[ModApi]
public sealed class ShipRoute : MapEntity, IShipRouteView
{
    public override EntityKind Kind => EntityKind.ShipRoute;

    IReadOnlyList<EntityId> IShipRouteView.Ships => Ships;
    IReadOnlyList<MapPos> IShipRouteView.Path => Path;

    /// <summary>
    /// +0x18: the harbour at <c>path[0]</c>.
    /// </summary>
    public EntityId HarbourA { get; set; } = EntityId.None;

    /// <summary>
    /// +0x38: the harbour at the last path cell.
    /// </summary>
    public EntityId HarbourB { get; set; } = EntityId.None;

    /// <summary>
    /// +0x68: the sea street (type 3) while it exists.
    /// </summary>
    public EntityId Street { get; set; } = EntityId.None;

    /// <summary>
    /// +0x88: the cells from A's exit to B's exit, hex-adjacent.
    /// </summary>
    public List<MapPos> Path { get; } = new();

    /// <summary>
    /// +0x58 (<c>ReferencesShip</c>): the ships assigned to the route, in assignment order.
    /// </summary>
    public List<EntityId> Ships { get; } = new();

    /// <summary>
    /// Both ends have a harbour: the route is drawn with a buoy at each end.
    /// </summary>
    public bool Linked => HarbourA.IsValid && HarbourB.IsValid;

    /// <summary>
    /// The end opposite a harbour: B when <paramref name="harbour"/> is A, else A (the comparison of <c>LoadAtHarbor</c>
    /// S 005bd4e0 and <c>SailToOppositeRouteEnd</c> S 005b9990).
    /// </summary>
    public EntityId Opposite(EntityId harbour) => harbour == HarbourA ? HarbourB : HarbourA;

    /// <summary>
    /// Whether the route was last announced as served (<see cref="NavySystem.AnnounceRenderInputs"/>): the presentation's
    /// bookkeeping, neither saved nor hashed.
    /// </summary>
    internal bool AnnouncedServed { get; set; }

    public override EntityAdded Added(AddReason reason)
    {
        // the presentation makes the route's buoys again with its added event, unlit
        AnnouncedServed = false;
        return new ShipRouteAdded(Id, Type, Owner, Cell, FinePos, reason, Path.ToArray(), Linked);
    }
}

/// <summary>
/// A sea route appeared: with its path and whether both ends have a harbour, which its drawing needs.
/// </summary>
public sealed record ShipRouteAdded(EntityId Id, RegistryEntry? Type, int Owner, MapPos Cell, FinePos FinePos, AddReason Reason,
    IReadOnlyList<MapPos> Path, bool Linked) : EntityAdded(Id, EntityKind.ShipRoute, Type, Owner, Cell, FinePos, Reason);

/// <summary>
/// A docking position of a harbour exit (<c>NNavy::DockingPosition</c>, 0x30 bytes, navy.md §2.2): its water cell (+0x28) and the
/// ship that reserved it (+0x08, none = free). A ship reserves it the moment it is ordered to the harbour.
/// </summary>
[ModApi]
public sealed class DockingPosition
{
    internal DockingPosition(HarbourExit exit, MapPos cell, EntityId ship)
    {
        Exit = exit;
        Cell = cell;
        Ship = ship;
    }

    /// <summary>
    /// +0x04: the exit it belongs to.
    /// </summary>
    public HarbourExit Exit { get; }

    /// <summary>
    /// +0x28: the water cell.
    /// </summary>
    public MapPos Cell { get; }

    /// <summary>
    /// +0x08: the occupant; none when free.
    /// </summary>
    public EntityId Ship { get; internal set; }
}

/// <summary>
/// One exit of a harbour (<c>ai::navy::HarborExit</c>, 0x40 bytes, navy.md §2.2): its water cell (+0x38), the route leaving there
/// (+0x18, at most one; none = unused exit) and its docking positions (+0x08, two per exit in all shipped data).
/// </summary>
[ModApi]
public sealed class HarbourExit
{
    readonly List<DockingPosition> docks = new();

    internal HarbourExit(Harbour harbour, MapPos cell, EntityId route)
    {
        Harbour = harbour;
        Cell = cell;
        Route = route;
    }

    /// <summary>
    /// +0x00: the owning harbour.
    /// </summary>
    public Harbour Harbour { get; }

    /// <summary>
    /// +0x38: the exit's water cell.
    /// </summary>
    public MapPos Cell { get; }

    /// <summary>
    /// +0x18: the route through the exit (set by the map editor's routes, <see cref="NavySystem.LinkHarbourRoutes"/>).
    /// </summary>
    public EntityId Route { get; internal set; }

    /// <summary>
    /// +0x08: the docking positions in stored order.
    /// </summary>
    public IReadOnlyList<DockingPosition> Docks => docks;

    internal void AddDock(MapPos cell, EntityId ship) => docks.Add(new DockingPosition(this, cell, ship));
}

/// <summary>
/// A harbour (<c>ai::navy::Harbor</c>, 0x58 bytes, navy.md §2.2; map-format.md §6.2): its facing type, its owner (the owner of the
/// flag on its cell, −1 without one), its cell, its exits in stored order and the flag on its cell.
/// </summary>
[ModApi]
public sealed class Harbour : MapEntity
{
    readonly List<HarbourExit> exits = new();

    public override EntityKind Kind => EntityKind.Harbour;

    /// <summary>
    /// +0x2c: the exits in direction order as stored in the map.
    /// </summary>
    public IReadOnlyList<HarbourExit> Exits => exits;

    /// <summary>
    /// +0x38: the flag on the harbour cell; none = no flag, no owner.
    /// </summary>
    public EntityId Flag { get; set; } = EntityId.None;

    internal void AddExit(HarbourExit exit) => exits.Add(exit);

    /// <summary>
    /// <c>Harbor::FindExitForRoute</c>: the first exit whose route is <paramref name="route"/>, or null.
    /// </summary>
    public HarbourExit? ExitForRoute(EntityId route)
    {
        foreach (var e in exits)
            if (e.Route == route) return e;
        return null;
    }

    /// <summary>
    /// The owner's player index (<c>playerIdx</c>, +0x08): the same as <see cref="MapEntity.Owner"/>.
    /// </summary>
    internal void SetOwner(int player) => Owner = player;
}
