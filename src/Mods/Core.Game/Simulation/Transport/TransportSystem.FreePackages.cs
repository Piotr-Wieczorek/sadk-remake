using Core.Game.Map.Kernels;
using Sadk.Engine.Registry;
using Sadk.Engine.Simulation;

namespace Core.Game;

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
    public IReadOnlyList<FreePackage> FreePackages => free;

    /// <summary>
    /// <c>PackageNeedSystem::ContainsPackage</c>.
    /// </summary>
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
    /// <c>EraseTarget</c> S 00650430: a return building unlinked (the package's target with it), the entry erased from its
    /// good's vector and the registration vector (both stable), and for a package lying on a flag with a carrier reference
    /// that carrier's claim, or his exchange reservation, dropped.
    /// </summary>
    internal void UnregisterFree(Package p)
    {
        if (!freeOf.Remove(p, out var e)) return;
        if (e.ReturnBuilding is not null)
        {
            e.ReturnBuilding = null;
            ClearTarget(p);
        }
        freeByGood[p.Good].Remove(e);
        free.Remove(e);
        if (p.PlacedOnFlag && p.Carrier.IsValid) UnlinkCarrierOf(p);
    }

    /// <summary>
    /// <c>PackageNeedSystem::Update</c> S 006506a0, every 5th tick, the free packages in registration order:
    /// <list type="bullet">
    /// <item>with a return building: without a carrier and without a next waypoint the assignment is dropped;</item>
    /// <item>without one, lying on a flag: the nearest connected finished building of the depot list by kind-0 path cost
    /// (<see cref="NearestConnectedDepot"/>); when its entrance flag is the package's flag the unit goes into its stock and
    /// the package is destroyed, else the building is assigned (target, next hop) and a carrier's exchange reservation of it
    /// dropped;</item>
    /// <item>without one, in a carrier's hands: the nearest building from the flag the carrier heads for, assigned only when
    /// the next hop toward it lies on his street.</item>
    /// </list>
    /// </summary>
    void UpdateFreePackages()
    {
        for (int i = 0; i < free.Count;)
        {
            var e = free[i];
            var p = e.Package;
            if (e.ReturnBuilding is not null)
            {
                if (!p.Carrier.IsValid && !p.HasNextWaypoint)
                {
                    e.ReturnBuilding = null;
                    ClearTarget(p);
                }
            }
            else if (p.PlacedOnFlag)
            {
                if (p.FlagRef is { } flag && NearestConnectedDepot(flag, 0) is { } b)
                {
                    if (ReferenceEquals(EntranceFlagOf(b), flag))
                    {
                        UnregisterFree(p);
                        Village.AddToStock(b, p.Good);
                        RemovePackage(p);
                        continue;
                    }
                    e.ReturnBuilding = b;
                    SetTarget(p, b, EntityId.None);
                    SetNextHop(p, flag.Cell);
                    if (SettlerOf(p.Carrier) is Carrier c && c.ReservedPackage == p.Id) UnlinkReserved(c);
                }
            }
            else if (SettlerOf(p.Carrier) is Carrier c && Net.FindStreet(c.Street) is { Start: { } a, End: { } z } street)
                AssignInHand(e, c, street, a, z);
            i++;
        }
    }

    // the in-hand case of S 006506a0 [inferred: the flag the carrier heads for is his route target; the hop is stored as the
    // package's next waypoint]
    void AssignInHand(FreePackage e, Carrier c, Street street, Flag a, Flag z)
    {
        var heading = Net.FindFlagAt(c.Player, MapGrid.Of(c.Movement.RouteTarget));
        if (heading is null || NearestConnectedDepot(heading, 0) is not { } b || EntranceFlagOf(b) is not { } target) return;
        var hop = Net.GetNextHopFlagCell(heading, target, 0, true);
        if (!street.Path.Contains(hop))
        {
            var far = ReferenceEquals(heading, a) ? z : a;
            hop = Net.GetNextHopFlagCell(far, target, 0, true);
            if (!street.Path.Contains(hop)) return;
        }
        e.ReturnBuilding = b;
        SetTarget(e.Package, b, EntityId.None);
        SetNextWaypoint(e.Package, hop);
    }
}
