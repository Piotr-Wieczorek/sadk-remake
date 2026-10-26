using Sadk.Engine.Simulation;

namespace Core.Game.Navy;

// What the map script's bindings need of the navy beyond the other partial files (MapScript/LogicLibrary.Navy.cs).
public sealed partial class NavySystem
{
    /// <summary>
    /// <c>NNavy::Movement::MoveToTile(target)</c> S 005b9920 (<c>logic.na_sendShip</c>): the ship's anchorage released when it has
    /// one (<c>UnmarkTile</c>, inlined), then the target reserved as its anchorage and sailed to (<c>MarkTileAndMoveTo</c>
    /// S 005b98a0). Nothing tests that the target is water or reachable.
    /// </summary>
    public void MoveToTile(Ship s, MapPos target)
    {
        if (!s.Movement.MarkedTile.IsNone) UnmarkTile(s);
        MarkTileAndMoveTo(s, target);
    }

    /// <summary>
    /// <c>ShipRouteList::FindByPathCell</c>: the first route in list order whose path holds the cell, or null.
    /// </summary>
    public ShipRoute? FindRouteByPathCell(MapPos cell)
    {
        foreach (var r in routes)
            if (r.Path.Contains(cell)) return r;
        return null;
    }

    /// <summary>
    /// <c>NNavy::Ship::IsSinkingOrSunk</c> S 005ac8d0: the ship's state is 6 (sinking), 7 (sunk) or 8 (sinking scheduled).
    /// </summary>
    public static bool IsSinkingOrSunk(Ship s) => s.State is ShipStates.Sinking or ShipStates.Sunk or ShipStates.SinkScheduled;
}
