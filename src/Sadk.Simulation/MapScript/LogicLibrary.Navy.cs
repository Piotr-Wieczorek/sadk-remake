using Core.Game.Navy;
using Sadk.Engine.Lua;
using Sadk.Engine.Simulation;

namespace Core.Game.MapScript;

/// <remarks>
/// <para>
/// logic.na_* (lua-runtime.md §3.6 "Ships", navy.md; read in Ghidra 2026-10-16). "The ship at the cell" is the first ship in
/// the navy's vector whose movement cell is the cell (NNavy::System::FindShipAtPosition S 005b3960); "the route through the
/// cell" the first route whose path holds it (ShipRouteList::FindByPathCell). Guards: the cell first, then the player.
/// </para>
/// </remarks>
public sealed partial class LogicLibrary
{
    /// <summary>
    /// The player's ship at the cell, or null.
    /// </summary>
    static Ship? OwnShipAt(int player, MapPos cell) =>
        Sys<NavySystem>()?.FindShipAtPosition(cell) is { } s && s.Owner == player ? s : null;

    /// <summary>
    /// <c>logic.na_getShipCount(p)</c> S 005b0c90: the player's ships in the navy's vector whose construction is complete (both
    /// remaining-work floats +0x48, +0x4c ≤ 0).
    /// </summary>
    [LuaFunction("na_getShipCount", Class = BindingClass.Query)]
    public LuaResult GetShipCount(LuaArgs a)
    {
        int player = a.Int(0);
        if (!ValidPlayer(player)) return LuaResult.None;
        return LuaResult.Of(Sys<NavySystem>()?.Ships.Count(s => s.Finished && s.Owner == player) ?? 0);
    }

    /// <summary>
    /// <c>logic.na_isShipAtPosition(p, x, y)</c> S 005af0c0: the ship at the cell exists and is the player's.
    /// </summary>
    [LuaFunction("na_isShipAtPosition", Class = BindingClass.Query)]
    public LuaResult IsShipAtPosition(LuaArgs a)
    {
        if (!ValidCell(a.Int(1), a.Int(2)) || !ValidPlayer(a.Int(0))) return LuaResult.None;
        return LuaResult.Of(OwnShipAt(a.Int(0), Cell(a, 1)) is not null);
    }

    /// <summary>
    /// <c>logic.na_isShipOnRoute(p, x, y)</c> S 005aefe0: the route through the cell has a ship of the player in its list
    /// (<c>NavyShipRoute::HasPlayerEntry</c> S 005b6bb0); <b>no value</b> when no route passes the cell.
    /// </summary>
    [LuaFunction("na_isShipOnRoute", Class = BindingClass.Query)]
    public LuaResult IsShipOnRoute(LuaArgs a)
    {
        if (!ValidCell(a.Int(1), a.Int(2)) || !ValidPlayer(a.Int(0))) return LuaResult.None;
        if (Sys<NavySystem>() is not { } navy || navy.FindRouteByPathCell(Cell(a, 1)) is not { } route) return LuaResult.None;
        return LuaResult.Of(navy.HasPlayerShip(route, a.Int(0)));
    }

    /// <summary>
    /// <c>logic.na_isShipAtRoutePosition(p, x, y)</c> S 005aff90: the ship at the cell is the player's and its movement's route
    /// reference (+0x80) is valid and is the route through the cell; not a position test despite the name. No value when no
    /// route passes the cell.
    /// </summary>
    [LuaFunction("na_isShipAtRoutePosition", Class = BindingClass.Query)]
    public LuaResult IsShipAtRoutePosition(LuaArgs a)
    {
        if (!ValidCell(a.Int(1), a.Int(2)) || !ValidPlayer(a.Int(0))) return LuaResult.None;
        var cell = Cell(a, 1);
        if (Sys<NavySystem>() is not { } navy || navy.FindRouteByPathCell(cell) is not { } route) return LuaResult.None;
        var ship = OwnShipAt(a.Int(0), cell);
        return LuaResult.Of(ship is not null && ship.Movement.Route.IsValid && ship.Movement.Route == route.Id);
    }

    /// <summary>
    /// <c>logic.na_createShip(p, x, y)</c> S 005af4a0: <c>NNavy::System::CreateShip(player, cell)</c>, with no water or ownership
    /// test.
    /// </summary>
    [LuaFunction("na_createShip", Class = BindingClass.Sim)]
    public LuaResult CreateShip(LuaArgs a)
    {
        if (!ValidCell(a.Int(1), a.Int(2)) || !ValidPlayer(a.Int(0))) return LuaResult.None;
        Sys<NavySystem>()?.CreateShip(a.Int(0), Cell(a, 1));
        return LuaResult.None;
    }

    /// <summary>
    /// <c>logic.na_sendShip(p, x, y, tx, ty)</c> S 005af390: the target must pass the cell guard; the player's ship at the cell
    /// sails to it (<c>NNavy::Movement::MoveToTile</c> S 005b9920, <see cref="NavySystem.MoveToTile"/>).
    /// </summary>
    [LuaFunction("na_sendShip", Class = BindingClass.Sim)]
    public LuaResult SendShip(LuaArgs a)
    {
        if (!ValidCell(a.Int(1), a.Int(2)) || !ValidPlayer(a.Int(0)) || !ValidCell(a.Int(3), a.Int(4))) return LuaResult.None;
        if (OwnShipAt(a.Int(0), Cell(a, 1)) is { } ship) Sys<NavySystem>()!.MoveToTile(ship, Cell(a, 3));
        return LuaResult.None;
    }

    /// <summary>
    /// <c>logic.na_sinkShipOnRoute(p, x, y)</c> S 005af1a0: on the route through the cell with a ship of the player, that ship
    /// (<c>NavyShipRoute::GetPlayerEntryOrFirst</c> S 005b6ca0) sinks at once (<c>Ship::ScheduleSinkingNoDelay</c> S 005bb250)
    /// unless it is already going down (<c>IsSinkingOrSunk</c> S 005ac8d0).
    /// </summary>
    [LuaFunction("na_sinkShipOnRoute", Class = BindingClass.Sim)]
    public LuaResult SinkShipOnRoute(LuaArgs a)
    {
        if (!ValidCell(a.Int(1), a.Int(2)) || !ValidPlayer(a.Int(0))) return LuaResult.None;
        int player = a.Int(0);
        if (Sys<NavySystem>() is not { } navy || navy.FindRouteByPathCell(Cell(a, 1)) is not { } route) return LuaResult.None;
        if (!navy.HasPlayerShip(route, player)) return LuaResult.None;
        if (navy.PlayerShipOn(route, player) is { } ship && !NavySystem.IsSinkingOrSunk(ship)) navy.ScheduleSinkingNoDelay(ship);
        return LuaResult.None;
    }

    /// <summary>
    /// <c>logic.na_destroyShip(p, x, y)</c> S 005af2a0: the player's ship at the cell is erased at once
    /// (<c>NNavy::System::EraseShipByUnique</c> S 005b3890).
    /// </summary>
    [LuaFunction("na_destroyShip", Class = BindingClass.Sim)]
    public LuaResult DestroyShip(LuaArgs a)
    {
        if (!ValidCell(a.Int(1), a.Int(2)) || !ValidPlayer(a.Int(0))) return LuaResult.None;
        if (OwnShipAt(a.Int(0), Cell(a, 1)) is { } ship) Sys<NavySystem>()!.EraseShip(ship.Id);
        return LuaResult.None;
    }
}
