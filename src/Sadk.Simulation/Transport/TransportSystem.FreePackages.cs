using Core.Game.Map;
using Core.Game.Map.Kernels;
using Core.Game.Net;
using Core.Game.Settlers;
using Core.Game.Village;
using Sadk.Engine.Registry;
using Sadk.Engine.Simulation;
using Sadk.Engine;

namespace Core.Game.Transport;

/// <summary>
/// The free packages (<c>PackageNeedSystem</c>, +0xa0; streets-transport.md §2.6, §3.12): packages without a need, in
/// registration order and by good, each drifting to the nearest connected storehouse unless a need takes it first.
/// </summary>
public sealed partial class TransportSystem
{
    readonly List<FreePackage> free = new();
    readonly Dictionary<RegistryEntry, List<FreePackage>> freeByGood = new();
    readonly Dictionary<Package, FreePackage> freeOf = new();

    /// <summary>
    /// <c>PackageNeedSystem+0x04</c>: the free packages in registration order.
    /// </summary>
    [ModApi]
    public IReadOnlyList<FreePackage> FreePackages => free;

    /// <summary>
    /// <c>PackageNeedSystem::ContainsPackage</c>.
    /// </summary>
    [ModApi]
    public bool IsFree(Package p) => freeOf.ContainsKey(p);

    /// <summary>
    /// <c>PackageNeedSystem::AddPackage</c>: appended to the registration vector and to its good's.
    /// </summary>
    internal void AddFreePackage(Package p)
    {
        var e = new FreePackage(p);
        free.Add(e);
        if (!freeByGood.TryGetValue(p.Good, out var list)) freeByGood[p.Good] = list = new();
        list.Add(e);
        freeOf[p] = e;
    }

    /// <summary>
    /// <c>PackageNeedSystem::UnregisterPackage</c> S 00650990 → <c>RemovePackage(pkg, destroy = false)</c> S 006505d0 →
    /// <c>EraseTarget</c> S 00650430: a return building unlinked (<see cref="UnlinkReturningPackage"/>, the package's target
    /// with it) and cleared, the entry erased from its good's vector and the registration vector (both stable), and for a
    /// package lying on a flag with a carrier reference that carrier's claim, or his exchange reservation, dropped.
    /// </summary>
    internal void UnregisterFree(Package p)
    {
        if (!freeOf.Remove(p, out var e)) return;
        if (e.ReturnBuilding is { } rb)
        {
            UnlinkReturningPackage(p, rb);
            e.ReturnBuilding = null;
        }
        freeByGood[p.Good].Remove(e);
        free.Remove(e);
        if (p.PlacedOnFlag && p.Carrier.IsValid) UnlinkCarrierOf(p);
    }

    /// <summary>
    /// <c>TransportLink_LinkReturningPackage(package, building)</c> S 0053c920: the package's target set to the building
    /// (<c>TransportTarget::Set</c> S 0064edb0), the package appended to the building's returning packages
    /// (<c>ReturningGoodSystem::AddPackage</c> S 0055f8a0, <see cref="Building.ReturningPackages"/>).
    /// </summary>
    void LinkReturningPackage(Package p, Building b)
    {
        SetTarget(p, b, EntityId.None);
        b.ReturningPackages.Add(p.Id);
    }

    /// <summary>
    /// <c>TransportLink_UnlinkReturningPackage(package, building)</c> S 0053c950: the package's target cleared
    /// (<c>TransportTarget::Clear</c> S 0064eee0), the first entry of the package erased from the building's returning packages
    /// (<c>ReturningGoodSystem::RemovePackage</c> S 0055f3e0).
    /// </summary>
    void UnlinkReturningPackage(Package p, Building b)
    {
        ClearTarget(p);
        b.ReturningPackages.Remove(p.Id);
    }

    /// <summary>
    /// <c>PackageNeedTarget_AssignBuilding(target, building, destCell)</c> S 0064fd80: <see cref="LinkReturningPackage"/>, the
    /// entry's return building set, the next hop from <paramref name="from"/> (<c>RecomputeNextHop</c> S 0064f470); then a
    /// carrier reference of the package that is a street carrier with an exchange reservation drops that reservation, whichever
    /// package it holds (<c>TransportLink_UnlinkReservedPackage</c>).
    /// </summary>
    void AssignReturnBuilding(FreePackage e, Building b, MapPos from)
    {
        var p = e.Package;
        LinkReturningPackage(p, b);
        e.ReturnBuilding = b;
        SetNextHop(p, from);
        if (SettlerOf(p.Carrier) is Carrier c && c.ReservedPackage.IsValid) UnlinkReserved(c);
    }

    /// <summary>
    /// <c>ReturningGoodSystem::dtor</c> S 0055f330, run by <c>Depot::dtor</c> S 0055af70 between the depot's settler references
    /// and its requests (<c>Building::dtor</c> S 0055ce70): while the building has returning packages,
    /// <c>PackageNeedSystem::ReleaseTargetsOfBuilding</c> S 00650120: every free package whose return building it is, in
    /// registration order, is unlinked (<see cref="UnlinkReturningPackage"/>: its target cleared) and its return building
    /// cleared; the entry stays registered, so the next <see cref="UpdateFreePackages"/> sends it to another storehouse.
    /// <para>
    /// The original loops until the list is empty, and that loop always terminates: [known] returning-list entries are made only
    /// by <c>PackageNeedTarget_AssignBuilding</c> S 0064fd80 (<c>TransportLink_LinkReturningPackage</c> S 0053c920, with the
    /// target's building id set in the same call) and always removed together with that id (S 00650120,
    /// <c>PackageNeedSystem::RemovePackage</c> S 006505d0, <c>Clear</c> S 00650aa0, <c>Update</c> at 0065095d). The remake's stop
    /// after a pass that released nothing is a guard for that unreachable state.
    /// </para>
    /// </summary>
    public void ReleaseReturningPackages(Building b)
    {
        while (b.ReturningPackages.Count > 0)
        {
            int before = b.ReturningPackages.Count;
            foreach (var e in free)
                if (e.ReturnBuilding is { } rb && rb.Id == b.Id)
                {
                    UnlinkReturningPackage(e.Package, rb);
                    e.ReturnBuilding = null;
                }
            if (b.ReturningPackages.Count == before) b.ReturningPackages.Clear();
        }
    }

    /// <summary>
    /// <c>PackageNeedSystem::Update</c> S 006506a0, every 5th tick, the free packages in registration order:
    /// <list type="bullet">
    /// <item>with a return building: without a carrier and without a next waypoint it is unlinked
    /// (<see cref="UnlinkReturningPackage"/>) and cleared;</item>
    /// <item>without one, lying on a flag (flag reference valid and <c>placedOnFlag</c>): the nearest connected finished
    /// building of the depot list by kind-0 path cost (<see cref="NearestConnectedDepot(Flag, int)"/>, asked through the match's
    /// return-depot choice <see cref="TransportNames.ReturnDepot"/>); when its entrance flag is the
    /// package's flag the unit goes into its stock and the entry is erased with the package destroyed (<c>EraseTarget</c>
    /// S 00650430 with <c>destroy</c>), else the building is assigned from the flag's cell
    /// (<see cref="AssignReturnBuilding"/>);</item>
    /// <item>otherwise, with a carrier reference (any settler) whose movement has a next flag (<c>SettlerMovement+0x140</c>):
    /// the owner's flag there, the nearest connected building from it, and the next hop from that flag toward the building's
    /// flag (<see cref="NextHopOf"/>); on the street of the settler's movement (<c>+0xa0</c>, cached at <c>+0xb8</c>) the
    /// building is assigned from that flag, else the hop from the street's other end (the start flag <c>+0x38</c> when the heading flag is the end flag
    /// <c>+0x58</c>, else the end flag) is tried and, when on the street, assigned from that end.</item>
    /// </list>
    /// </summary>
    void UpdateFreePackages()
    {
        for (int i = 0; i < free.Count;)
        {
            var e = free[i];
            var p = e.Package;
            if (e.ReturnBuilding is { } rb)
            {
                if (!p.Carrier.IsValid && !p.HasNextWaypoint)
                {
                    UnlinkReturningPackage(p, rb);
                    e.ReturnBuilding = null;
                }
            }
            else if (p.FlagRef is { } flag && p.PlacedOnFlag)
            {
                if (ReturnDepotOf(p, flag, 0) is { } b)
                {
                    if (b.EntranceFlag == flag.Id)
                    {
                        Village.AddToStock(b, p.Good);
                        UnregisterFree(p);
                        RemovePackage(p);
                        continue;
                    }
                    AssignReturnBuilding(e, b, flag.Cell);
                }
            }
            else if (SettlerOf(p.Carrier) is { } s) AssignInHand(e, s);
            i++;
        }
    }

    // the in-hand branch of S 006506a0 (see UpdateFreePackages); [deviation: crash] S 006506a0: the original dereferences the
    // movement's street without a test, the remake skips a settler whose movement has none
    void AssignInHand(FreePackage e, Settler s)
    {
        var next = s.Movement.NextFlag;
        if (next.X == -1) return;
        if (Net.FindFlagAt(s.Player, MapGrid.Of(next)) is not { } heading || ReturnDepotOf(e.Package, heading, 0) is not { } b) return;
        if (Net.FlagById(b.EntranceFlag) is not { } target || Net.FindStreet(new EntityId(s.Movement.Rough.Path.Street.CurrentStreet)) is not { } street) return;
        if (street.Path.Contains(NextHopOf(e.Package, heading, target, NextHopPurpose.Probe)))
        {
            AssignReturnBuilding(e, b, heading.Cell);
            return;
        }
        var far = street.End is { } end && end.Cell == heading.Cell ? street.Start : street.End;
        if (far is null) return;
        if (street.Path.Contains(NextHopOf(e.Package, far, target, NextHopPurpose.Probe))) AssignReturnBuilding(e, b, far.Cell);
    }
}
