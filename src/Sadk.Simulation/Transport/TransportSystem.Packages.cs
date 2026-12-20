using Core.Game.Net;
using Core.Game.Settlers;
using Core.Game.Transport.Kernels;
using Core.Game.Village;
using Sadk.Engine;
using Sadk.Engine.Registry;
using Sadk.Engine.Simulation;

namespace Core.Game.Transport;

/// <summary>
/// The packages (<c>PackageSystem</c>, streets-transport.md §2.5, §2.6): their life cycle, the links to flags and settlers, and
/// their routing (§3.6).
/// </summary>
public sealed partial class TransportSystem : IEntityProvider, IPackageRouting<Package, MapPos>
{
    readonly List<Package> packages = new();
    readonly List<Package>[] packagesByPlayer = Enumerable.Range(0, PlayerTable.SlotCount).Select(_ => new List<Package>()).ToArray();
    readonly Entities.IdIndex<Package> packageById = new();

    /// <summary>
    /// The revalidation limit: a waiting package searches its route again after this many successful checks (S 0064f510).
    /// </summary>
    public static int RevalidationLimit => 200;

    /// <summary>
    /// <c>PackageSystem+0x04</c>: every package in creation order.
    /// </summary>
    [ModApi]
    public IReadOnlyList<Package> Packages => packages;

    /// <summary>
    /// A player's packages in creation order.
    /// </summary>
    public IReadOnlyList<Package> PackagesOf(int player) => packagesByPlayer[player];

    /// <summary>
    /// A package by id, or null.
    /// </summary>
    [ModApi]
    public Package? PackageById(EntityId id) => id.IsValid ? packageById.GetValueOrDefault(id) : null;

    // ── life cycle ──────────────────────────────────────────────────────────────────────────────────────────────────

    /// <summary>
    /// <c>PackageSystem::CreatePackage</c> S 0064fb10: the package (S 00651670: owner, good, empty movement and target, ticket
    /// and blocked count 0), then one id drawn, then "package created" (slot 0x60); appended to the packages and the owner's.
    /// <para>
    /// The original raises "package created" in the constructor, before its caller links the package to a hand or a flag; its
    /// observer reads the position later from the movement. The event here carries a cell, so <paramref name="cell"/> and
    /// <paramref name="fine"/> name where the package will be (the hands of the settler it goes to, the flag it is put on)
    /// and are set before the event; the event keeps its place in the original's order.
    /// </para>
    /// </summary>
    [ModApi]
    public Package CreatePackage(int owner, RegistryEntry good, MapPos cell, FinePos fine)
    {
        var p = new Package(this, owner, good) { Cell = cell, FinePos = fine };
        p.Id = World.Ids.NewId();
        World.Emit(p.Added(AddReason.Spawned));
        packages.Add(p);
        packagesByPlayer[owner].Add(p);
        packageById[p.Id] = p;
        return p;
    }

    /// <summary>
    /// <c>PackageSystem::RemovePackage(id)</c> S 0064f780 with the destructor S 006514b0: stable-erased from the owner's list,
    /// "package destroyed" (slot 0x64) raised first, then <c>TransportMovement::Destruct</c> S 0064f270: a package registered on
    /// a flag is detached from it ("detached", the flag's ticket reset) and only then its carrier reference unlinked; then
    /// stable-erased from the packages. The caller unlinks the carrier of a package in a hand first.
    /// </summary>
    [ModApi]
    public void RemovePackage(Package p)
    {
        if (!packageById.Remove(p.Id)) return;
        packagesByPlayer[p.Owner].Remove(p);
        p.RefreshCell();
        World.Emit(p.Removed(RemoveReason.Removed));
        if (p.FlagRef is { } flag)
        {
            DetachFromFlag(p, flag);
            if (p.Carrier.IsValid) UnlinkCarrierOf(p);
        }
        packages.Remove(p);
    }

    // ── links ───────────────────────────────────────────────────────────────────────────────────────────────────────

    /// <summary>
    /// <c>TransportLink_AttachPackageToFlag(pkg, flag)</c> S 0053c980: the flag reference set, the package onto a stack
    /// (<see cref="FlagStacks{TPackage}.Attach"/>: ticket and blocked count 0, the flag's ticket −1), "attached" raised.
    /// </summary>
    [ModApi]
    public void AttachToFlag(Package p, Flag flag)
    {
        p.FlagRef = flag;
        flag.Stacks.Attach<MapPos>(p, this);
        p.RefreshCell();
        World.Emit(new PackagePile(p.Id, flag.Id, true));
    }

    /// <summary>
    /// <c>TransportLink_DetachPackageFromFlag(pkg, flag)</c> S 0053c9d0: "detached" raised, off its stack, the flag's ticket −1,
    /// ticket and blocked count 0, the flag reference cleared.
    /// </summary>
    [ModApi]
    public void DetachFromFlag(Package p, Flag flag)
    {
        World.Emit(new PackagePile(p.Id, flag.Id, false));
        flag.Stacks.Detach(p);
        p.FlagRef = null;
    }

    /// <summary>
    /// <c>TransportLink_LinkCarriedPackage(pkg, settler)</c>: the package's carrier reference and the settler's package
    /// reference (a carried or a claimed package).
    /// </summary>
    [ModApi]
    public void LinkCarried(Package p, Settler s)
    {
        p.Carrier = s.Id;
        s.SetPackage(p.Id, p.Good);
    }

    /// <summary>
    /// <c>TransportLink_UnlinkCarriedPackage(pkg, settler)</c>: both references cleared.
    /// </summary>
    [ModApi]
    public void UnlinkCarried(Package p, Settler s)
    {
        if (p.Carrier == s.Id) p.Carrier = EntityId.None;
        if (s.Package == p.Id) s.SetPackage(EntityId.None, null);
    }

    /// <summary>
    /// The carrier reference of a package dropped on both sides: his carried or claimed package, or his exchange reservation.
    /// </summary>
    internal void UnlinkCarrierOf(Package p)
    {
        var s = SettlerOf(p.Carrier);
        p.Carrier = EntityId.None;
        if (s is null) return;
        if (s.Package == p.Id) s.SetPackage(EntityId.None, null);
        if (s is Carrier c && c.ReservedPackage == p.Id) c.ReservedPackage = EntityId.None;
    }

    /// <summary>
    /// <c>TransportLink_LinkReservedPackage</c>: the carrier's exchange reservation (<c>Carrier+0x1e0</c>) and the partner's
    /// carrier reference.
    /// </summary>
    [ModApi]
    public void LinkReserved(Package p, Carrier c)
    {
        p.Carrier = c.Id;
        c.ReservedPackage = p.Id;
    }

    /// <summary>
    /// <c>TransportLink_UnlinkReservedPackage</c>: both references cleared.
    /// </summary>
    [ModApi]
    public void UnlinkReserved(Carrier c)
    {
        if (PackageById(c.ReservedPackage) is { } p && p.Carrier == c.Id) p.Carrier = EntityId.None;
        c.ReservedPackage = EntityId.None;
    }

    // ── routing (§3.6) ──────────────────────────────────────────────────────────────────────────────────────────────

    /// <summary>
    /// <c>ai::transport::TransportTarget::GetTargetFlag</c> S 0064ef20: the target building's entrance flag, or the flag of the
    /// target ship's harbour (ship +0x24 → +0x60 → harbour +0x38); null without one.
    /// </summary>
    public Flag? TargetFlagOf(Package p) =>
        p.TargetBuilding is { } b ? Net.FlagById(b.EntranceFlag) : p.TargetShip.IsValid ? ShipHarbourFlag(p.TargetShip) : null;

    /// <summary>
    /// <c>TransportMovement::GetNextWaypoint</c> S 0064ef90: the next waypoint while <c>hasNextWaypoint</c>; else the cell of
    /// the flag it is registered on; else the cell of its carrier when his movement is not busy; else none.
    /// </summary>
    [ModApi]
    public MapPos GetNextWaypoint(Package p)
    {
        if (p.HasNextWaypoint) return p.NextWaypoint;
        if (p.FlagRef is { } f) return f.Cell;
        if (SettlerOf(p.Carrier) is { } s && !s.Movement.IsBusy) return s.Cell;
        return MapPos.None;
    }

    /// <summary>
    /// <c>TransportMovement::ComputeNextHop(fromCell, force)</c> S 0064f3a0: a one-entry cache keyed by the cell and the kind-0
    /// net continent of the owner's flag there; on a miss or when forced, <c>GetNextHopFlagCell(flag at fromCell, target flag,
    /// 0, penalty)</c> S 006666d0 (<see cref="NextHopOf"/>), stored in the cache. None without a flag or a target.
    /// </summary>
    [ModApi]
    public MapPos ComputeNextHop(Package p, MapPos from, bool force)
    {
        var flag = Net.FindFlagAt(p.Owner, from);
        var netId = flag?.NetContinent(0) ?? EntityId.None;
        if (!force && p.CachedFrom == from && p.CachedFromNet == netId) return p.CachedHop;
        var target = TargetFlagOf(p);
        var hop = flag is not null && target is not null
            ? NextHopOf(p, flag, target, force ? NextHopPurpose.Route : NextHopPurpose.Probe) : MapPos.None;
        p.CachedHop = hop;
        p.CachedFrom = from;
        p.CachedFromNet = netId;
        return hop;
    }

    /// <summary>
    /// The cell of the package's next flag after <paramref name="from"/> toward <paramref name="target"/>, uncached: the
    /// next-hop rule <see cref="TransportNames.NextHop"/> (<see cref="NetNextHop"/>, <c>GetNextHopFlagCell</c> S 006666d0).
    /// The transport asks it forced as a <see cref="NextHopPurpose.Route"/> (the answer becomes the next waypoint), otherwise as a
    /// <see cref="NextHopPurpose.Probe"/>.
    /// </summary>
    [ModApi]
    public MapPos NextHopOf(Package p, Flag from, Flag target, NextHopPurpose purpose) =>
        nextHop.NextHop(new NextHopContext(this, p, from, target, purpose));

    /// <summary>
    /// <c>TransportMovement::SetNextWaypoint</c> S 0064ef60: the cell stored, <c>hasNextWaypoint = (x != −1)</c>, the next-hop
    /// cache cleared.
    /// </summary>
    [ModApi]
    public void SetNextWaypoint(Package p, MapPos cell)
    {
        p.NextWaypoint = cell;
        p.HasNextWaypoint = cell.X != -1;
        p.CachedHop = MapPos.None;
        p.CachedFrom = MapPos.None;
        p.CachedFromNet = EntityId.None;
    }

    /// <summary>
    /// <c>TransportMovement::SetNextHop(cell)</c> S 0064f470: <see cref="ComputeNextHop"/> forced, then
    /// <see cref="SetNextWaypoint"/>.
    /// </summary>
    [ModApi]
    public void SetNextHop(Package p, MapPos from) => SetNextWaypoint(p, ComputeNextHop(p, from, true));

    /// <summary>
    /// <c>TransportTarget::Set</c> S 0064edb0: <c>hasTarget = 1</c>, <c>hasNextWaypoint = 0</c>, the waypoint and the cache
    /// cleared; no search yet.
    /// <c>[decision: closed — one side of a link: AssignToNeed and the return building's assignment set both]</c>
    /// </summary>
    internal void SetTarget(Package p, Building? building, EntityId ship)
    {
        p.TargetBuilding = building;
        p.TargetShip = ship;
        p.HasTarget = true;
        SetNextWaypoint(p, MapPos.None);
    }

    /// <summary>
    /// The target cleared (S 0064eee0): <c>hasTarget = 0</c>, the cache cleared, the waypoint left as it is.
    /// <c>[decision: closed — one side of a link: ReleaseAssignedPackage and the return building's release clear both]</c>
    /// </summary>
    internal void ClearTarget(Package p)
    {
        p.TargetBuilding = null;
        p.TargetShip = EntityId.None;
        p.HasTarget = false;
        p.CachedHop = MapPos.None;
        p.CachedFrom = MapPos.None;
        p.CachedFromNet = EntityId.None;
    }

    /// <summary>
    /// <c>TransportMovement::OnPlacedOnFlag</c> S 0064f4c0: <c>placedOnFlag = 1</c>, the waypoint cleared; with a target the
    /// next hop from the flag's cell; <c>revalidateCount = 0</c>.
    /// </summary>
    public void OnPlacedOnFlag(Package p)
    {
        p.PlacedOnFlag = true;
        p.NextWaypoint = MapPos.None;
        p.HasNextWaypoint = false;
        if (p.HasTarget && p.FlagRef is { } f) SetNextHop(p, f.Cell);
        p.RevalidateCount = 0;
        p.RefreshCell();
    }

    /// <summary>
    /// <c>ai::transport::TransportMovement::IsNextWaypointTargetFlag</c>: the package has a next waypoint and it is its target
    /// flag's cell.
    /// </summary>
    [ModApi]
    public bool IsNextWaypointTargetFlag(Package p) =>
        p.HasNextWaypoint && TargetFlagOf(p) is { } t && t.Cell == p.NextWaypoint;

    /// <summary>
    /// <c>PackageSystem::Update</c>, every 3rd tick: <c>RevalidateNextHop</c> S 0064f510 for every package in creation order
    /// that has a target, is registered on a flag and has no carrier reference. With a waypoint, fewer than 200 successful
    /// checks, the owner's flag on the waypoint cell in the target flag's kind-0 net continent and directly linked to the
    /// package's flag by any street (<see cref="Flag.FindLinkToFlag"/>): the count grows; otherwise it is reset and the route
    /// searched again from the package's flag.
    /// </summary>
    void RevalidatePackages()
    {
        foreach (var p in packages)
        {
            if (!p.HasTarget || p.FlagRef is not { } flag || p.Carrier.IsValid) continue;
            if (p.HasNextWaypoint && p.RevalidateCount < RevalidationLimit
                && Net.FindFlagAt(p.Owner, p.NextWaypoint) is { } next && TargetFlagOf(p) is { } target
                && next.NetContinent(0) == target.NetContinent(0) && flag.FindLinkToFlag(next) is not null)
            {
                p.RevalidateCount++;
                continue;
            }
            p.RevalidateCount = 0;
            SetNextHop(p, flag.Cell);
        }
    }

    // ── IPackageRouting: the stack rules' view of a package ─────────────────────────────────────────────────────────

    bool IPackageRouting<Package, MapPos>.IsRouted(Package p) => p.HasTarget && p.HasNextWaypoint;

    bool IPackageRouting<Package, MapPos>.HasNextWaypoint(Package p) => p.HasNextWaypoint;

    MapPos IPackageRouting<Package, MapPos>.NextWaypoint(Package p) => GetNextWaypoint(p);

    MapPos IPackageRouting<Package, MapPos>.FollowingHop(Package p) => ComputeNextHop(p, GetNextWaypoint(p), false);

    // ── entities ────────────────────────────────────────────────────────────────────────────────────────────────────

    public bool TryGetEntity(EntityId id, out object entity)
    {
        if (PackageById(id) is { } p)
        {
            p.RefreshCell();
            entity = p;
            return true;
        }
        entity = null!;
        return false;
    }

    public void Query(EntityKind kind, GridRect cells, ICollection<EntityId> into)
    {
        if (kind != EntityKind.Package) return;
        foreach (var p in packageById.Values.OrderBy(p => p.Id.Value))
        {
            p.RefreshCell();
            if (cells.Contains(p.Cell)) into.Add(p.Id);
        }
    }
}
