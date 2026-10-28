using Core.Game.Navy;
using Core.Game.Net;
using Sadk.Engine.Registry;
using Sadk.Engine.Simulation;
using Sadk.Engine;

namespace Core.Game.Transport;

/// <remarks>
/// <para>
/// The transport's side of a ship's cargo (streets-transport.md §2.5, §3.9; navy.md §3.9; the navy's <c>ShipCargo</c> calls
/// it): a package taken off a harbour flag into a hold and handed back to a flag, and a ship's requests. Read 2026-10-16:
/// S 0064cd60, S 0064d0b0, S 0053c260.
/// </para>
/// </remarks>
public sealed partial class TransportSystem
{
    /// <summary>
    /// <c>Transport_LoadPackageIntoHolder(ship, package)</c> S 0064cd60: detached from its flag, linked to the ship's cargo
    /// (<c>NavyLink_LinkCargoPackage</c>: the cargo's container and the package's ship reference, +0x98), <c>placedOnFlag = 0</c>.
    /// The package keeps its next waypoint, the opposite harbour's cell.
    /// </summary>
    [ModApi]
    public void LoadPackageIntoCargo(Ship ship, Package p)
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
    [ModApi]
    public void UnloadPackageFromCargo(Ship ship, Package p, Flag harbourFlag)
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
    [ModApi]
    public void DiscardCargoPackage(Ship ship, Package p)
    {
        ship.Packages.Remove(p.Id);
        p.CargoShip = EntityId.None;
        DiscardPackage(p);
    }

    // ── a ship's requests (an expedition's building materials, need category 1) ─────────────────────────────────────

    NavySystem? Navy { get; set; }

    // the player index of a ship (0 when it is gone, the building-less default)
    int ShipOwner(EntityId ship) => Navy?.ShipById(ship)?.Owner ?? 0;

    // the flag of the ship's harbour (S 0064ef20's ship branch: ship +0x24 → +0x60 → harbour +0x38)
    Flag? ShipHarbourFlag(EntityId ship) => Navy?.HarbourFlagOf(ship);

    /// <summary>
    /// The ship's requests (<c>NeedGoods</c> of the expedition, <c>Expedition +0x20</c>) in element order.
    /// </summary>
    public IReadOnlyList<NeedGood> NeedsOf(EntityId owner) => needsOf.TryGetValue(owner, out var l) ? l : Array.Empty<NeedGood>();

    /// <summary>
    /// <c>NeedGoods::AddRequests</c> S 0064ea00, one unit: an element appended and <c>NeedSystem::CreateNeed(owner = ship, good)</c>:
    /// stamped with the current tick, appended to the needs, to the ship's list and to the open index (category 1).
    /// </summary>
    public NeedGood AddShipRequest(Ship ship, RegistryEntry good)
    {
        var n = new NeedGood(null, ship.Id, good, World.Tick);
        needs.Add(n);
        if (!needsOf.TryGetValue(ship.Id, out var list)) needsOf[ship.Id] = list = new();
        list.Add(n);
        Open(n);
        return n;
    }

    /// <summary>
    /// <c>NeedGoods::CancelRequestForPackage(package)</c> S 0064e500 with <c>NeedSystem::ReleasePackageAndRemoveNeed</c> S 00651b00:
    /// the ship's request served by the package lets it go (its target cleared, the need open again, the package a free package
    /// although it lies in the hold), then <c>RemoveUnassignedNeed(ship, good)</c> S 00651a30 removes the first need of the needs
    /// vector that is unserved, of this ship and of this good (not necessarily the one just released).
    /// </summary>
    public void CancelShipRequestForPackage(Ship ship, Package p)
    {
        if (!needsOf.TryGetValue(ship.Id, out var list) || list.Find(x => ReferenceEquals(x.Serving, p)) is not { } n) return;
        ReleaseServing(n);
        Open(n);
        RemoveUnassignedShipNeed(ship.Id, n.Good);
    }

    /// <summary>
    /// <c>NeedGoods::ClearAll</c> S 0064e5d0 on a ship's requests, per element in order: a served one releases its package
    /// (<c>ReleasePackageAndRemoveNeed</c>), an unserved one does not; then the first unserved need of the ship and the good goes.
    /// </summary>
    public void ClearShipRequests(EntityId ship)
    {
        if (!needsOf.TryGetValue(ship, out var list)) return;
        foreach (var n in list.ToArray())
        {
            if (!needs.Contains(n)) continue;
            if (n.Serving is not null)
            {
                ReleaseServing(n);
                Open(n);
            }
            RemoveUnassignedShipNeed(ship, n.Good);
        }
    }

    // NeedSystem::RemoveUnassignedNeed(ship, good) S 00651a30: the first unserved need of the ship and the good in the needs vector
    void RemoveUnassignedShipNeed(EntityId ship, RegistryEntry good)
    {
        foreach (var n in needs)
            if (n.Ship == ship && n.Serving is null && ReferenceEquals(n.Good, good))
            {
                RemoveRequest(n);
                return;
            }
    }
}
