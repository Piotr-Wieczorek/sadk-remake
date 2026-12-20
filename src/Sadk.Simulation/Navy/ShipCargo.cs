using Core.Game.Map;
using Core.Game.Net;
using Core.Game.Settlers;
using Core.Game.Settlers.Kernels;
using Core.Game.Transport;
using Sadk.Engine;
using Sadk.Engine.Simulation;

namespace Core.Game.Navy;

/// <summary>
/// A ship's cargo (<c>ai::navy::NavyCargo</c>, navy.md §2.7, §3.9): packages and settlers aboard, loading and unloading at the
/// harbour flags, boarding and disembarking. Read 2026-10-16: S 005bd4e0, S 005bcea0, S 005bcfa0, S 005bcd10, S 005bd270,
/// S 005bd3b0, S 005bd0f0, S 005bce30, S 005bb420, S 00651620, S 0064cd60, S 0064d0b0, NNet_FlagPackageStacks_IterNext
/// S 0066cdd0.
/// <para>
/// The operations a mod's ferry or mission calls are marked (<c>navy.Cargo</c>; on a ship their friendly forms,
/// <c>ship.UnloadStep()</c> and the others); <see cref="ReleaseAll"/> is the ship's destructor's and goes with
/// <see cref="NavySystem.EraseShip"/>. [TODO] No event announces a passenger linked, boarded or put ashore, or a package
/// loaded or unloaded (mod-surface.md P16); the presentation follows the settlers' motion samples.
/// </para>
/// </summary>
public sealed class ShipCargo(NavySystem navy) : NavyPart(navy)
{
    internal Package? PackageOf(EntityId id) => Transport?.PackageById(id);

    internal Settler? SettlerOf(EntityId id) => Settlers?.ById(id);

    [ModApi]
    public static bool IsAboard(SettlerMovement m) => m.Ship >= 0 && !m.IsQueued && m.FlagWaitState == 4;

    /// <summary>
    /// <c>NavyCargo::IsEmpty</c> S 005bcc60: no package and no settler aboard.
    /// </summary>
    [ModApi]
    public bool IsEmpty(Ship s)
    {
        if (s.Packages.Count != 0) return false;
        foreach (var id in s.Settlers)
            if (SettlerOf(id) is { } settler && IsAboard(settler.Movement)) return false;
        return true;
    }

    /// <summary>
    /// <c>NavyCargo_IsFull</c> S 005bcc30: the package count reached the ship's capacity for goods (<c>navy.shipCapacity</c>,
    /// <see cref="NavySystem.CapacityOf"/>: the original's <c>stockLimit</c> of the ship's type, <see cref="Ship.Type"/>); settlers
    /// do not count.
    /// </summary>
    [ModApi]
    public bool IsFull(Ship s) => s.Packages.Count >= Navy.CapacityOf(s, false);

    /// <summary>
    /// <c>Package::IsUntargetedOrAtPosition</c> S 00651620: the package has neither a building nor a ship target, or its next
    /// waypoint is the cell.
    /// [decision: closed — a step of HasPackageForCurrentHarbour, which is open]
    /// </summary>
    bool IsUntargetedOrAtPosition(Package p, MapPos cell) =>
        !p.HasTargetReference || Transport!.GetNextWaypoint(p) == cell;

    /// <summary>
    /// <c>NavyCargo::HasPackageForCurrentHarbor</c> S 005bce30.
    /// </summary>
    public bool HasPackageForCurrentHarbour(Ship s)
    {
        if (HarbourById(s.Movement.TargetHarbour) is not { } h) return false;
        foreach (var id in s.Packages)
            if (PackageOf(id) is { } p && IsUntargetedOrAtPosition(p, h.Cell)) return true;
        return false;
    }

    /// <summary>
    /// <c>NavyHarbor_HasPendingCargoFor(flagA, flagB)</c> S 005bb420: a settler queued at flag A has flag B's cell as its next flag,
    /// or a package on A's stacks is routed (+0x25) with B's cell as its next waypoint.
    /// </summary>
    [ModApi]
    public bool HasPendingCargoFor(Flag a, Flag b)
    {
        foreach (var id in a.WaitingSettlers)
            if (SettlerOf(id) is { } settler && MapGrid.Of(settler.Movement.NextFlag) == b.Cell) return true;
        if (Transport is not { } t) return false;
        foreach (var p in a.Stacks.Packages)
            if (p.HasNextWaypoint && t.GetNextWaypoint(p) == b.Cell) return true;
        return false;
    }

    /// <summary>
    /// <c>NavyLink_LinkCargoSettler</c> S 0053c280: the settler joins the cargo's list and its movement's ship reference is set.
    /// </summary>
    [ModApi]
    public static void LinkCargoSettler(Ship s, Settler settler)
    {
        s.Settlers.Add(settler.Id);
        settler.Movement.Ship = s.Id.Value;
    }

    /// <summary>
    /// <c>NavyLink_UnlinkCargoSettler</c> S 0053c2a0: out of the cargo's list, the movement's ship reference cleared.
    /// </summary>
    [ModApi]
    public static void UnlinkCargoSettler(Ship s, Settler settler)
    {
        s.Settlers.Remove(settler.Id);
        settler.Movement.Ship = -1;
    }

    /// <summary>
    /// <c>NavyCargo::AssignWaitingSettlers</c> S 005bd270: over a copy of the waiting list of the current harbour's flag, every
    /// settler whose next flag is the opposite harbour's cell and who has no ship yet is linked to this ship.
    /// </summary>
    [ModApi]
    public void AssignWaitingSettlers(Ship s)
    {
        if (!TryHarbours(s, out var here, out var there) || Net?.FlagById(here.Flag) is not { } flag) return;
        foreach (var id in flag.WaitingSettlers.ToArray())
            if (SettlerOf(id) is { } settler && MapGrid.Of(settler.Movement.NextFlag) == there.Cell && settler.Movement.Ship < 0)
                LinkCargoSettler(s, settler);
    }

    // the ship's harbour and the opposite end of its route
    bool TryHarbours(Ship s, out Harbour here, out Harbour there)
    {
        here = there = null!;
        if (HarbourById(s.Movement.TargetHarbour) is not { } h || RouteById(s.Movement.Route) is not { } r
            || HarbourById(r.Opposite(h.Id)) is not { } o) return false;
        here = h;
        there = o;
        return true;
    }

    /// <summary>
    /// <c>NavyCargo::UnassignPendingSettlers</c> S 005bd3b0: over a copy, every linked settler that references this ship and is not
    /// aboard is unlinked.
    /// </summary>
    [ModApi]
    public void UnassignPendingSettlers(Ship s)
    {
        foreach (var id in s.Settlers.ToArray())
            if (SettlerOf(id) is { } settler && settler.Movement.Ship == s.Id.Value && !IsAboard(settler.Movement))
                UnlinkCargoSettler(s, settler);
    }

    /// <summary>
    /// <c>NavyCargo::ReleaseAll</c> S 005bd0f0, the cargo's destructor: every package discarded, then every settler aboard removed
    /// from the game and every other one unlinked.
    /// [decision: closed — the cargo's destructor, a step of the ship's removal (EraseShip, the sinking)]
    /// </summary>
    internal void ReleaseAll(Ship s)
    {
        foreach (var id in s.Packages.ToArray())
            if (PackageOf(id) is { } p) Transport!.DiscardCargoPackage(s, p);
        s.Packages.Clear();
        foreach (var id in s.Settlers.ToArray())
        {
            if (SettlerOf(id) is not { } settler) continue;
            if (IsAboard(settler.Movement))
            {
                s.Settlers.Remove(id);
                Settlers!.RemoveSettler(settler);
            }
            else UnlinkCargoSettler(s, settler);
        }
        s.Settlers.Clear();
    }

    /// <summary>
    /// <c>NavyCargo::UnloadOnePackage(throttled)</c> S 005bcea0: throttled and <c>(tick + id) % 3 != 0</c> → whether packages are
    /// aboard. Else the first package aboard that is untargeted or bound for the current harbour's cell and that the harbour flag's
    /// stacks can take is handed to the flag (<see cref="TransportSystem.UnloadPackageFromCargo"/>) → true; none → false.
    /// </summary>
    [ModApi]
    public bool UnloadOnePackage(Ship s, bool throttled)
    {
        if (throttled && !Phase(s, 3)) return s.Packages.Count != 0;
        if (HarbourById(s.Movement.TargetHarbour) is not { } h || Transport is not { } t) return false;
        var flag = Net?.FlagById(h.Flag);
        foreach (var id in s.Packages)
        {
            if (PackageOf(id) is not { } p || !IsUntargetedOrAtPosition(p, h.Cell)) continue;
            // [deviation: crash] S 005bcea0: the original reads the flag unchecked; a harbour without a flag takes nothing
            if (flag is null || flag.Stacks.CannotTakePackage(p)) continue;
            t.UnloadPackageFromCargo(s, p, flag);
            return true;
        }
        return false;
    }

    /// <summary>
    /// <c>NavyCargo::UnloadStep</c> S 005bcfa0: <c>(tick + id) % 3 != 0</c> → whether anything is linked or aboard. Else the first
    /// settler aboard that is homeless (state 3) or whose next flag is the current harbour's cell disembarks → true; else
    /// <see cref="UnloadOnePackage"/> (throttled).
    /// </summary>
    [ModApi]
    public bool UnloadStep(Ship s)
    {
        if (!Phase(s, 3)) return s.Packages.Count != 0 || s.Settlers.Count != 0;
        var harbourCell = HarbourById(s.Movement.TargetHarbour)?.Cell ?? MapPos.None;
        foreach (var id in s.Settlers)
        {
            if (SettlerOf(id) is not { } settler || !IsAboard(settler.Movement)) continue;
            if (settler.State == SettlerStates.GoingHome || MapGrid.Of(settler.Movement.NextFlag) == harbourCell)
            {
                UnlinkCargoSettler(s, settler);
                DisembarkAt(settler, s);
                return true;
            }
        }
        return UnloadOnePackage(s, true);
    }

    /// <summary>
    /// <c>NavyCargo::DisembarkOneSettler</c> S 005bcd10 (idle ships, the military mission): <c>(tick + id) % 5 != 0</c> → whether
    /// a settler is linked. Else the first settler aboard: its movement aborted, unlinked, disembarked → true; none → false.
    /// </summary>
    [ModApi]
    public bool DisembarkOneSettler(Ship s) => DisembarkOneSettler(s, out _);

    /// <summary>
    /// <see cref="DisembarkOneSettler(Ship)"/> with the settler that left (null when none did; the military mission's out
    /// parameter, S 005ba250 state 7).
    /// </summary>
    [ModApi]
    public bool DisembarkOneSettler(Ship s, out Settler? left)
    {
        left = null;
        if (!Phase(s, 5)) return s.Settlers.Count != 0;
        foreach (var id in s.Settlers)
        {
            if (SettlerOf(id) is not { } settler || !IsAboard(settler.Movement)) continue;
            settler.Movement.Abort();
            UnlinkCargoSettler(s, settler);
            DisembarkAt(settler, s);
            left = settler;
            return true;
        }
        return false;
    }

    /// <summary>
    /// <c>SettlerMovement::DisembarkAt(ship)</c> S 00657d90 (navy.md §3.9): street mode and wait state cleared; with a harbour the
    /// settler is put on the harbour cell (the owner's slot 0, S 006567b0) and, if it was street-walking, its street route is
    /// restarted there (<see cref="SettlerMovement.RestartStreetRoute"/>); without one on the first walkable in-map cell of the
    /// ship cell's ring (direction-4 neighbour, then one step in each of the directions 0..4), or nowhere new when none is
    /// walkable.
    /// </summary>
    [ModApi]
    public void DisembarkAt(Settler settler, Ship s)
    {
        var m = settler.Movement;
        bool streetWalk = m.StreetMode == 1;
        m.StreetMode = 0;
        m.FlagWaitState = 0;
        if (HarbourById(s.Movement.TargetHarbour) is { } h)
        {
            m.SetCellPosition(MapGrid.Of(h.Cell));
            if (streetWalk) m.RestartStreetRoute();
            return;
        }
        var n = HexGrid.Step(s.Movement.Cell, 4);
        for (int dir = 0; dir < 6; dir++)
        {
            if (Map.InMap(n) && Map.Grid.IsWalkable(MapGrid.Of(n)))
            {
                m.SetCellPosition(MapGrid.Of(n));
                return;
            }
            n = HexGrid.Step(n, dir);
        }
    }

    /// <summary>
    /// <c>SettlerMovement::EnterShip(ship, unlinkFromFlag)</c> S 00657cd0: with <paramref name="unlinkFromFlag"/> the settler leaves
    /// the flag it waits at (<see cref="FlagQueue.UnlinkWaitingSettler"/>); then everything is stopped and the wait state is 4
    /// (aboard, <see cref="SettlerMovement.EnterShip"/>). The ship argument is not read: the cargo link was made before.
    /// </summary>
    [ModApi]
    public void EnterShip(Settler settler, bool unlinkFromFlag)
    {
        var m = settler.Movement;
        if (unlinkFromFlag)
        {
            if (Net?.FlagById(new EntityId(m.WaitFlag)) is { } flag) FlagQueue.UnlinkWaitingSettler(flag, settler);
            else m.DetachFromFlag();
        }
        m.EnterShip();
    }

    /// <summary>
    /// <c>NavyCargo::LoadAtHarbor</c> S 005bd4e0 (navy.md §3.9), returns "worked": off phase (<c>(tick + id) % 3 != 0</c>) → true
    /// with nothing done. Else <see cref="AssignWaitingSettlers"/>; the waiting list of the harbour flag (a copy): every settler
    /// bound for the opposite harbour sets "worked", the first in wait state 2 or 7 boards and the scan stops; the same list
    /// again (live, after the boarding): the same test, the first standing still with a parking cell in wait state 2, 3 or 7 is
    /// called out of its parking place (<see cref="SettlerMovement.RecallFromParkingCell"/>);
    /// then the packages on the flag's stacks in iterator order: stop when the hold is full and nothing aboard is for this harbour;
    /// a routed package lying on the flag with the opposite harbour's cell as next waypoint is loaded, then one package unloaded;
    /// when that failed a pending unload is counted, otherwise the call ends; after the loop the pending unloads are made.
    /// </summary>
    [ModApi]
    public bool LoadAtHarbour(Ship s)
    {
        if (!Phase(s, 3)) return true;
        AssignWaitingSettlers(s);
        if (!TryHarbours(s, out var here, out var there) || Net?.FlagById(here.Flag) is not { } flag || Transport is not { } t) return false;
        bool worked = false;
        foreach (var id in flag.WaitingSettlers.ToArray())
        {
            if (SettlerOf(id) is not { } settler || MapGrid.Of(settler.Movement.NextFlag) != there.Cell) continue;
            worked = true;
            if (settler.Movement.FlagWaitState is 2 or 7)
            {
                EnterShip(settler, true);
                break;
            }
        }
        // the same list again, live: the first one standing still with a parking cell in wait state 2, 3 or 7 is called out
        foreach (var id in flag.WaitingSettlers)
        {
            if (SettlerOf(id) is not { } settler || MapGrid.Of(settler.Movement.NextFlag) != there.Cell) continue;
            worked = true;
            var m = settler.Movement;
            if (!m.Interpolator.IsMoving && m.ParkingCell.X != -1 && m.FlagWaitState is 2 or 3 or 7)
            {
                m.RecallFromParkingCell();
                break;
            }
        }
        int pending = 0;
        for (int stack = 0; stack < 6; stack++)
        {
            var packages = flag.Stacks[stack].Packages;
            // NNet_FlagPackageStacks_IterNext: an index per stack, so taking a package off skips the one moving into its place
            for (int index = 0; index < packages.Count; index++)
            {
                if (IsFull(s) && !HasPackageForCurrentHarbour(s)) goto done;
                var p = packages[index];
                if (!p.HasNextWaypoint || !p.PlacedOnFlag || t.GetNextWaypoint(p) != there.Cell) continue;
                t.LoadPackageIntoCargo(s, p);
                worked = true;
                if (!UnloadOnePackage(s, false)) pending++;
                if (pending == 0) return worked;
            }
        }
        done:
        for (; pending > 0; pending--) UnloadOnePackage(s, false);
        return worked;
    }
}
