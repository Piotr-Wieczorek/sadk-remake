using Core.Game.AI;
using Core.Game.Map;
using Core.Game.Map.Kernels;
using Core.Game.Net;
using Core.Game.Village;
using Sadk.Engine.Simulation;

namespace Core.Game.Navy;

// The harbours (navy.md §3.1): the flag on the harbour cell and the owner it gives, the loss of that flag, the docking positions.
public sealed partial class NavySystem
{
    /// <summary>
    /// <c>Harbor::PlaceFlagAndRevealExitsForCellOwner</c> S 005b5670 (read 2026-10-16), every tick for every harbour (and after an
    /// expedition founds its building): only while the harbour has no flag; the owner of its cell in the territory grid, none on a
    /// border cell (bit 0x20); with an owner, a flag placed for it when no flag stands on the cell (<c>Logic_PlaceFlag</c>, which
    /// links the harbour, <see cref="AttachFlag"/>), then radius 1 explored for the owner around every exit that has a route.
    /// </summary>
    void PlaceFlagAndRevealExitsForCellOwner(Harbour h)
    {
        if (h.Flag.IsValid) return;
        var map = Map;
        if (!map.InMap(h.Cell)) return;
        int owner = -1;
        if (!map.HasBits(h.Cell, GridBits.Border)) owner = map.TerritoryAt(h.Cell);
        if (owner == -1 || !PlayerTable.IsSlot(owner)) return;
        if (!map.ObjectAt(h.Cell, CellLayer.Flag).IsValid) Net?.LogicPlaceFlag(owner, h.Cell);
        foreach (var e in h.Exits)
            if (e.Route.IsValid) map.ExploreArea(e.Cell, 1, owner);
    }

    /// <summary>
    /// <c>NavyLink_LinkHarborBuilding</c> S 0053c1d0 from <c>Logic_PlaceFlag</c> S 00538cd0 when a harbour stands on the flag's
    /// cell: <c>Harbor::AttachFlag</c> S 005b49f0 (the harbour's flag reference, the flag owner's index as the harbour's owner,
    /// and the sea street of every exit's route refreshed, <see cref="UpdateSeaStreet"/>, in exit order), then
    /// <c>Flag::LinkNavyObject</c> S 00669e60: the flag's harbour reference and the computer players told
    /// (<c>AIPlayers_NotifyHarborAdded</c> S 0053be50, <see cref="INavyAi"/>). The remake sets the flag's reference first; nothing
    /// between reads it.
    /// </summary>
    public void AttachFlag(Harbour h, Flag flag)
    {
        flag.Harbour = h.Id;
        h.Flag = flag.Id;
        h.SetOwner(flag.Owner);
        World.Emit(new HarbourLinked(h.Id, flag.Id, h.Owner));
        foreach (var e in h.Exits)
            if (RouteById(e.Route) is { } r) UpdateSeaStreet(r);
        Ai?.HarborAdded(flag);
    }

    /// <summary>
    /// <c>NavyLink_UnlinkHarborBuilding</c> S 0053c1f0 from the flag's destructor: <c>Harbor::DetachFlag</c> S 005b5370: the flag
    /// reference cleared, <c>UnlinkExitOwnerShips</c> S 005b5110 (per exit, <c>NavyHarborExit_UnlinkOwnerShips</c> S 005bc1c0: every
    /// docked ship of the harbour's owner released from its docking position, then the owner's ships taken off the exit's route,
    /// <see cref="UnlinkMovementsOfPlayer"/>), the owner −1.
    /// </summary>
    public void DetachFlag(Harbour h)
    {
        h.Flag = EntityId.None;
        foreach (var e in h.Exits)
        {
            foreach (var d in e.Docks)
                if (ShipById(d.Ship) is { } ship && ship.Owner == h.Owner) UnlinkMovementDocking(ship, h);
            if (RouteById(e.Route) is { } r) UnlinkMovementsOfPlayer(r, h.Owner);
        }
        h.SetOwner(-1);
        World.Emit(new HarbourLinked(h.Id, EntityId.None, -1));
    }

    // ── Docking positions ──────────────────────────────────────────────────────────────────────────────────────────

    /// <summary>
    /// <c>Harbor::FindDockingPositionForShip</c> S 005b4a90 (navy.md §3.1 rule 3): the ship's route bound to an exit of this harbour
    /// → that exit's answer (possibly none); otherwise the first exit with a route that yields a position (the original's
    /// water-body test compares the ship's cell with itself).
    /// </summary>
    DockingPosition? FindDockingPositionForShip(Harbour h, Ship ship)
    {
        if (ship.Movement.Route.IsValid && h.ExitForRoute(ship.Movement.Route) is { } own) return FindNearestFreeDockingPosition(own, ship);
        foreach (var e in h.Exits)
            if (e.Route.IsValid && FindNearestFreeDockingPosition(e, ship) is { } d) return d;
        return null;
    }

    /// <summary>
    /// <c>HarborExit::FindNearestFreeDockingPosition</c> S 005bc060: the docking positions in order; one occupied by a ship of the
    /// same player → none; of the free ones the nearest to the ship's cell, the first on ties.
    /// </summary>
    DockingPosition? FindNearestFreeDockingPosition(HarbourExit exit, Ship ship)
    {
        DockingPosition? best = null;
        int bestDistance = int.MaxValue;
        foreach (var d in exit.Docks)
        {
            if (d.Ship.IsValid)
            {
                if (ShipById(d.Ship) is { } other && other.Owner == ship.Owner) return null;
                continue;
            }
            int distance = HexGrid.Distance(d.Cell, ship.Movement.Cell);
            if (distance < bestDistance)
            {
                best = d;
                bestDistance = distance;
            }
        }
        return best;
    }

    /// <summary>
    /// <c>Harbor::FindDockingPositionOf</c> S 005b4da0: the position the ship reserved; null where the original returns its static
    /// empty position (cell (−1, −1)).
    /// </summary>
    static DockingPosition? FindDockingPositionOf(Harbour h, Ship ship)
    {
        foreach (var e in h.Exits)
            foreach (var d in e.Docks)
                if (d.Ship == ship.Id) return d;
        return null;
    }

    static MapPos DockCellOf(Harbour? h, Ship ship) => h is not null && FindDockingPositionOf(h, ship) is { } d ? d.Cell : MapPos.None;

    /// <summary>
    /// <c>NavyLink_LinkMovementDocking</c> S 0053c2d0: the ship's harbour reference, then the docking position the harbour chooses
    /// for it (<see cref="FindDockingPositionForShip"/>) takes the ship. The original writes through the result without a test
    /// (navy.md §3.1 rule 3); the game's rules do not reach the empty case, the remake reserves nothing then.
    /// </summary>
    void LinkMovementDocking(Ship ship, Harbour h)
    {
        ship.Movement.TargetHarbour = h.Id;
        if (FindDockingPositionForShip(h, ship) is { } d) d.Ship = ship.Id;
    }

    /// <summary>
    /// <c>NavyLink_UnlinkMovementDocking</c> S 0053c300: the ship's harbour reference and its docking position cleared.
    /// </summary>
    void UnlinkMovementDocking(Ship ship, Harbour h)
    {
        ship.Movement.TargetHarbour = EntityId.None;
        if (FindDockingPositionOf(h, ship) is { } d) d.Ship = EntityId.None;
    }

    // ── Water queries ──────────────────────────────────────────────────────────────────────────────────────────────

    /// <summary>
    /// <c>GameQuery::IsFreeWaterCell</c> S 0052e360: water (0x4) and no logic object (0x400).
    /// </summary>
    internal bool IsFreeWaterCell(MapPos c) => Map.InMap(c) && (Map.GridStateAt(c) & (GridBits.Water | GridBits.LogicObject)) == GridBits.Water;

    /// <summary>
    /// <c>GameQuery::IsWaterCellAtPlayerCoast(cell, player, ignoreShipTile)</c> S 0052f0c0 (read 2026-10-16): the cell has the
    /// water bit, no street bit and (unless <paramref name="ignoreShipTile"/>) no anchorage bit 0x10000; and one in-map cell of
    /// its ring (the neighbour in direction 4, then one step in each of the directions 0..4) has the shore bit without the border
    /// bit, belongs to the player in the territory grid, and the player has a territory building with an active source on that
    /// cell's continent (<see cref="IsMilitaryBuildingOnContinent"/>).
    /// </summary>
    internal bool IsWaterCellAtPlayerCoast(MapPos cell, int player, bool ignoreShipTile)
    {
        var map = Map;
        if (!map.InMap(cell)) return false;
        uint s = map.GridStateAt(cell);
        if (!ignoreShipTile && (s & GridBits.ShipTile) != 0) return false;
        if ((s & GridBits.Water) == 0 || (s & GridBits.Street) != 0) return false;
        var n = HexGrid.Step(cell, 4);
        for (int dir = 0; dir < 6; dir++)
        {
            if (map.InMap(n))
            {
                uint ns = map.GridStateAt(n);
                if ((ns & GridBits.Shore) != 0 && (ns & GridBits.Border) == 0 && map.TerritoryAt(n) == player
                    && IsMilitaryBuildingOnContinent(player, map.ContinentAt(n))) return true;
            }
            n = HexGrid.Step(n, dir);
        }
        return false;
    }

    /// <summary>
    /// <c>GameQuery_IsMilitaryBuildingOnContinent</c> S 00534000: the village's territory buildings (<c>NVillage::System +0x3c</c>)
    /// hold one of the player whose territory source is active and whose cell lies on the continent.
    /// </summary>
    bool IsMilitaryBuildingOnContinent(int player, int continent)
    {
        if (Village is not { } village) return false;
        foreach (var b in village.TerritoryBuildings)
            if (b.Owner == player && b.TerritoryActive && Map.InMap(b.Cell) && Map.ContinentAt(b.Cell) == continent) return true;
        return false;
    }

    /// <summary>
    /// <c>NNavy::System::FloodSearchShipTile(origin, radius, player)</c> S 005b4430: the breadth-first search (<see cref="FloodFill"/>)
    /// from the ship's cell over free water cells within <paramref name="radius"/> of the origin (<c>ShipTileSearch::CanVisit</c>
    /// S 005bbeb0); the first cell that is water at the player's coast (<c>ShipTileSearch::IsGoal</c> S 005bbf00, the origin
    /// tested first). (−1, −1) when none.
    /// </summary>
    internal MapPos FloodSearchShipTile(MapPos origin, int radius, int player)
    {
        var search = new ShipTileSearch(this, origin, radius, player);
        Flood.Run(MapGrid.Of(origin), search);
        return search.Found;
    }

    /// <summary>
    /// <c>NNavy::System::FindShipPlacement(origin, radius, player)</c> S 005b4370: the breadth-first search from the building cell over
    /// walkable cells within <paramref name="radius"/> (<c>ShipPlacementSearch::CanVisit</c> S 005bbcc0); the goal
    /// (<c>ShipPlacementSearch::IsGoal</c> S 005bbd10) is a shore cell on the origin's continent with a ring cell that is water at the
    /// player's coast: the shore cell and that water cell. Water (−1, −1) when none.
    /// </summary>
    public (MapPos Water, MapPos Shore) FindShipPlacement(MapPos origin, int radius, int player)
    {
        var search = new ShipPlacementSearch(this, origin, radius, player);
        Flood.Run(MapGrid.Of(origin), search);
        return (search.Water, search.Shore);
    }

    sealed class ShipTileSearch(NavySystem navy, MapPos origin, int radius, int player) : IFloodFillPredicate
    {
        public MapPos Found { get; private set; } = MapPos.None;

        public bool CanExpand(GridCell from, GridCell to) =>
            from == to || (navy.IsFreeWaterCell(MapGrid.Of(to)) && HexGrid.Distance(MapGrid.Of(to), origin) <= radius);

        public bool Visit(GridCell cell)
        {
            if (!navy.IsWaterCellAtPlayerCoast(MapGrid.Of(cell), player, false)) return false;
            Found = MapGrid.Of(cell);
            return true;
        }
    }

    sealed class ShipPlacementSearch(NavySystem navy, MapPos origin, int radius, int player) : IFloodFillPredicate
    {
        public MapPos Shore { get; private set; } = MapPos.None;

        public MapPos Water { get; private set; } = MapPos.None;

        public bool CanExpand(GridCell from, GridCell to) =>
            from == to || (navy.Map.Grid.IsWalkable(to) && HexGrid.Distance(MapGrid.Of(to), origin) <= radius);

        public bool Visit(GridCell cell)
        {
            var map = navy.Map;
            var c = MapGrid.Of(cell);
            if (!map.HasBits(c, GridBits.Shore) || map.ContinentAt(c) != map.ContinentAt(origin)) return false;
            Shore = c;
            var n = HexGrid.Step(c, 4);
            for (int dir = 0; dir < 6; dir++)
            {
                if (map.InMap(n) && navy.IsWaterCellAtPlayerCoast(n, player, false))
                {
                    Water = n;
                    return true;
                }
                n = HexGrid.Step(n, dir);
            }
            return false;
        }
    }
}
