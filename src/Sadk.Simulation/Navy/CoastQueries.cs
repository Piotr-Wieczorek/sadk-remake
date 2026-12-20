using Core.Game.Map;
using Core.Game.Map.Kernels;
using Sadk.Engine.Simulation;

namespace Core.Game.Navy;

/// <summary>
/// The water and coast queries of the navy (navy.md §3.1, §3.3, §3.5): free water, water at a player's coast, the anchorage
/// search and the ship placement of a ship-building site, both breadth-first searches over the map (read 2026-10-16).
/// </summary>
public sealed class CoastQueries(NavySystem navy) : NavyPart(navy)
{
    FloodFill? flood;

    FloodFill Flood => flood ??= new FloodFill(Map.Grid);

    /// <summary>
    /// <c>GameQuery::IsFreeWaterCell</c> S 0052e360: water (0x4) and no logic object (0x400).
    /// </summary>
    public bool IsFreeWaterCell(MapPos c) => Map.InMap(c) && (Map.GridStateAt(c) & (GridBits.Water | GridBits.LogicObject)) == GridBits.Water;

    /// <summary>
    /// <c>GameQuery::IsWaterCellAtPlayerCoast(cell, player, ignoreShipTile)</c> S 0052f0c0 (read 2026-10-16): the cell has the
    /// water bit, no street bit and (unless <paramref name="ignoreShipTile"/>) no anchorage bit 0x10000; and one in-map cell of
    /// its ring (the neighbour in direction 4, then one step in each of the directions 0..4) has the shore bit without the border
    /// bit, belongs to the player in the territory grid, and the player has a territory building with an active source on that
    /// cell's continent (<see cref="IsMilitaryBuildingOnContinent"/>).
    /// </summary>
    public bool IsWaterCellAtPlayerCoast(MapPos cell, int player, bool ignoreShipTile)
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
    public bool IsMilitaryBuildingOnContinent(int player, int continent)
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
    public MapPos FloodSearchShipTile(MapPos origin, int radius, int player)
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

    sealed class ShipTileSearch(CoastQueries coast, MapPos origin, int radius, int player) : IFloodFillPredicate
    {
        public MapPos Found { get; private set; } = MapPos.None;

        public bool CanExpand(GridCell from, GridCell to) =>
            from == to || (coast.IsFreeWaterCell(MapGrid.Of(to)) && HexGrid.Distance(MapGrid.Of(to), origin) <= radius);

        public bool Visit(GridCell cell)
        {
            if (!coast.IsWaterCellAtPlayerCoast(MapGrid.Of(cell), player, false)) return false;
            Found = MapGrid.Of(cell);
            return true;
        }
    }

    sealed class ShipPlacementSearch(CoastQueries coast, MapPos origin, int radius, int player) : IFloodFillPredicate
    {
        public MapPos Shore { get; private set; } = MapPos.None;

        public MapPos Water { get; private set; } = MapPos.None;

        public bool CanExpand(GridCell from, GridCell to) =>
            from == to || (coast.Map.Grid.IsWalkable(to) && HexGrid.Distance(MapGrid.Of(to), origin) <= radius);

        public bool Visit(GridCell cell)
        {
            var map = coast.Map;
            var c = MapGrid.Of(cell);
            if (!map.HasBits(c, GridBits.Shore) || map.ContinentAt(c) != map.ContinentAt(origin)) return false;
            Shore = c;
            var n = HexGrid.Step(c, 4);
            for (int dir = 0; dir < 6; dir++)
            {
                if (map.InMap(n) && coast.IsWaterCellAtPlayerCoast(n, player, false))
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
