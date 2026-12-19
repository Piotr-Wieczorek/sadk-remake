using Sadk.Engine;
using Sadk.Engine.Simulation;
using Sadk.Engine.Simulation.ReadModel;

namespace Core.Game.Rendering.Selection;

/// <summary>
/// What a click on a good button focuses (<c>GoodButton::OnClicked</c> S 0062fe50 → <c>nMenu_FocusCameraOnUnique</c> S 00648de0):
/// the cell of the unique stored in the button, a package or a settler. Presentation only: it only reads the world views.
/// </summary>
public static class GoodButtonRules
{
    /// <summary>
    /// The cell <c>nMenu_FocusCameraOnUnique</c> (S 00648de0) focuses for a unique; false when it does nothing.
    /// <para>
    /// Only a usable unique is looked at: <c>GoodButton::OnClicked</c> (S 0062fe50) tests the high dword of the button's
    /// unique for <c>0 ≤ hi ≤ 0x7fffffff</c>, -1 is the default entry's "none" [known] (here no unique or an invalid one).
    /// </para>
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
    /// <param name="unit">the unique stored in the button, null for an entry without one</param>
    /// <param name="cell">the cell to focus</param>
    [ReadsWorld]
    public static bool TryResolveCell(IWorldView world, EntityId? unit, out MapPos cell)
    {
        cell = MapPos.None;
        if (unit is not { IsValid: true } id) return false;
        if (world.TryGet<IPackageView>(id, out var package))
        {
            if (package.PlacedOnFlag) cell = CellOf(world, package.Flag);
            else if (package.Carrier.IsValid) cell = CellOf(world, package.Carrier);
            else if (world.TryGet<IPackageCargoView>(id, out var cargo) && cargo.CargoShip.IsValid) cell = CellOf(world, cargo.CargoShip);
            else return false;
        }
        else if (world.TryGet<ISettlerView>(id, out var settler))
        {
            // the ship reference counts only while IsAboardShip holds (S 00648de0: the ship's cell, else the settler's own)
            if (settler.AboardShip && settler.Ship.IsValid && world.TryGet<IShipView>(settler.Ship, out var ship)) cell = ship.Cell;
            else cell = settler.Cell;
        }
        else return false;
        return !cell.IsNone && (world.Map is not { } map || map.InMap(cell));
    }

    [ReadsWorld]
    static MapPos CellOf(IWorldView world, EntityId id) => world.TryGet<IEntityView>(id, out var view) ? view.Cell : MapPos.None;
}

/// <summary>
/// The cell a click on a good button focuses (<see cref="GoodButtonRules.TryResolveCell"/>), asked once per click
/// (sim-boundary.md §4.4): <see cref="MapPos.None"/> when the click focuses nothing.
/// </summary>
[ModApi(Since = "0.3")]
public sealed record GoodButtonCellQuery(EntityId? Unit) : IWorldQuery<MapPos>
{
    /// <inheritdoc/>
    public MapPos Answer(IWorldView live) => GoodButtonRules.TryResolveCell(live, Unit, out var cell) ? cell : MapPos.None;
}
