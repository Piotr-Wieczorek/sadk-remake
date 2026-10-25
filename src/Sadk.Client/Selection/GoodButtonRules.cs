using Sadk.Engine.Simulation;

namespace Core.Game.Rendering.Selection;

/// <summary>
/// What a click on a good button focuses (<c>GoodButton::OnClicked</c> S 0062fe50 → <c>nMenu_FocusCameraOnUnique</c> S 00648de0):
/// the cell of the unique stored in the button, a package or a settler. Presentation only, no simulation state is read
/// for writing.
/// </summary>
public static class GoodButtonRules
{
    /// <summary>
    /// The unique is usable: <c>GoodButton::OnClicked</c> tests the high dword of the button's unique for <c>0 ≤ hi ≤ 0x7fffffff</c>
    /// (S 0062fe50), -1 is the default entry's "none" [known].
    /// </summary>
    public static bool HasUnique(EntityId unit) => unit.IsValid;

    /// <summary>
    /// The cell <c>nMenu_FocusCameraOnUnique</c> (S 00648de0) focuses for a unique; false when it does nothing.
    /// <para>
    /// A package (found in the transport system's package list, S 00573720): the flag it lies on when placed on one
    /// (<c>+0x70</c>, flag <c>+0x48</c>), else its carrier's cell (<c>+0x28</c>; the carrier's movement cell), else the cell of
    /// the ship it is in (<c>+0x98</c>); none of the three leaves the cell at (-1, -1). Otherwise a settler
    /// (<c>FindSettlerByUnique</c> S 006546b0): the cell of the ship it is aboard (ship reference and
    /// <c>SettlerMovement::IsAboardShip</c> S 005b9d00), else its own movement cell. No unit with the unique, or a cell outside
    /// the map, and nothing happens. Nothing tests visibility, fog or ownership [known].
    /// </para>
    /// </summary>
    /// <param name="world">the world views</param>
    /// <param name="unit">the unique stored in the button</param>
    /// <param name="cell">the cell to focus</param>
    public static bool TryResolveCell(IWorldView world, EntityId unit, out MapPos cell)
    {
        cell = MapPos.None;
        if (!HasUnique(unit)) return false;
        if (world.TryGet<IPackageView>(unit, out var package))
        {
            if (package.PlacedOnFlag) Cell(world, package.Flag, ref cell);
            else if (package.Carrier.IsValid) Cell(world, package.Carrier, ref cell);
            else if (world.TryGet<IPackageCargoView>(unit, out var cargo) && cargo.CargoShip.IsValid) Cell(world, cargo.CargoShip, ref cell);
            else return false;
        }
        else if (world.TryGet<ISettlerView>(unit, out var settler))
        {
            // the ship reference counts only while IsAboardShip holds (S 00648de0: the ship's cell, else the settler's own)
            if (settler.AboardShip && settler.Ship.IsValid && world.TryGet<IShipView>(settler.Ship, out var ship)) cell = ship.Cell;
            else cell = settler.Cell;
        }
        else return false;
        return !cell.IsNone && (world.Map is not { } map || map.InMap(cell));
    }

    static void Cell(IWorldView world, EntityId id, ref MapPos cell)
    {
        if (world.TryGet<IEntityView>(id, out var view)) cell = view.Cell;
        else cell = MapPos.None;
    }
}
