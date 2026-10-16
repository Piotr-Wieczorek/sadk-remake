using Sadk.Engine.Simulation;

namespace Core.Game;

// The transport's side of a ship's cargo (streets-transport.md §2.5, §3.9; navy.md §3.9), kept with the navy: a package taken off
// a harbour flag into a hold and handed back to a flag. Read 2026-10-16: S 0064cd60, S 0064d0b0, S 0053c260.
public sealed partial class TransportSystem
{
    /// <summary>
    /// <c>Transport_LoadPackageIntoHolder(ship, package)</c> S 0064cd60: detached from its flag, linked to the ship's cargo
    /// (<c>NavyLink_LinkCargoPackage</c>: the cargo's container and the package's ship reference, +0x98), <c>placedOnFlag = 0</c>.
    /// The package keeps its next waypoint, the opposite harbour's cell.
    /// </summary>
    internal void LoadPackageIntoCargo(Ship ship, Package p)
    {
        if (p.FlagRef is { } flag) DetachFromFlag(p, flag);
        ship.Packages.Add(p.Id);
        p.CargoShip = ship.Id;
        p.PlacedOnFlag = false;
        p.Cell = ship.Cell;
        p.FinePos = ship.FinePos;
    }

    /// <summary>
    /// <c>NTransport::System::UnloadPackageFromCargo(ship, package)</c> S 0064d0b0: unlinked from the cargo
    /// (<c>NavyLink_UnlinkCargoPackage</c> S 0053c260); when the ship lies still (not under way, route state 0 or 4) the package is
    /// attached to the flag of the ship's harbour and placed (<see cref="OnPlacedOnFlag"/>: the next hop from there), otherwise it
    /// is destroyed. No capacity test: its only caller asked the flag's stacks first.
    /// </summary>
    internal void UnloadPackageFromCargo(Ship ship, Package p, Flag harbourFlag)
    {
        ship.Packages.Remove(p.Id);
        p.CargoShip = EntityId.None;
        if (ship.Movement.LyingStill)
        {
            AttachToFlag(p, harbourFlag);
            OnPlacedOnFlag(p);
            return;
        }
        RemovePackage(p);
    }

    /// <summary>
    /// A package of a destroyed ship's cargo (<c>NavyCargo::ReleaseAll</c> S 005bd0f0): <see cref="DiscardPackage"/>, whose
    /// destructor unlinks it from the cargo (<c>TransportMovement_Destruct</c> S 0064f270 → <c>NavyLink_UnlinkCargoPackage</c>).
    /// </summary>
    internal void DiscardCargoPackage(Ship ship, Package p)
    {
        ship.Packages.Remove(p.Id);
        p.CargoShip = EntityId.None;
        DiscardPackage(p);
    }
}
