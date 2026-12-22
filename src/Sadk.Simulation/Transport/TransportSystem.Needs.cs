using System.Runtime.CompilerServices;
using Core.Game.Logic;
using Core.Game.Map;
using Core.Game.Net;
using Core.Game.Transport.Kernels;
using Core.Game.Village;
using Sadk.Engine;
using Sadk.Engine.Content;
using Sadk.Engine.Registry;
using Sadk.Engine.Simulation;

namespace Core.Game.Transport;

/// <summary>
/// The needs (<c>NeedSystem</c>, streets-transport.md §2.6, §3.11): the village's requests as needs, the open-need index and
/// the dispatcher that serves them every 11th tick from free packages or supplier buildings; delivery and discard.
/// </summary>
public sealed partial class TransportSystem
{
    readonly List<NeedGood> needs = new();
    readonly NeedIndex<NeedGood> openNeeds = new();
    readonly Entities.IdIndex<List<NeedGood>> needsOf = new();
    readonly Dictionary<Package, NeedGood> servedBy = new();
    RegistryEntry? carrierGood;
    bool carrierGoodLooked;

    /// <summary>
    /// The weight of a unit already in a storehouse in the category-2 score (S 00651330).
    /// </summary>
    public static int StockScoreFactor => 10;

    /// <summary>
    /// The start value of the free-package distance search (S 006502d0).
    /// </summary>
    public static int FreePackageDistanceLimit => 100000;

    /// <summary>
    /// <c>NeedSystem+0x37c</c>: every need in creation order.
    /// </summary>
    public IReadOnlyList<NeedGood> Needs => needs;

    /// <summary>
    /// <c>NeedSystem+0x0c</c>: the open needs (<c>GoodOrderStore</c>).
    /// </summary>
    public NeedIndex<NeedGood> OpenNeeds => openNeeds;

    /// <summary>
    /// A building's needs in filing order (<c>NeedGoods</c>, <c>Depot+0x44</c>).
    /// </summary>
    public IReadOnlyList<NeedGood> NeedsOf(Building b) => needsOf.TryGetValue(b.Id, out var l) ? l : Array.Empty<NeedGood>();

    /// <summary>
    /// The need a package serves, or null.
    /// </summary>
    public NeedGood? NeedServedBy(Package p) => servedBy.GetValueOrDefault(p);

    /// <summary>
    /// The settler good of the carrier a building sends out with a ware: the good whose rules name it the street carrier
    /// (<see cref="GoodRulesDef.StreetCarrier"/>; <c>good_helper</c> 0x7bff15ce in <c>SpawnCarrierWithPackage</c> S 0064d020),
    /// the first in registry order; null without one.
    /// </summary>
    public RegistryEntry? StreetCarrierGood
    {
        get
        {
            if (carrierGoodLooked) return carrierGood;
            carrierGoodLooked = true;
            if (World.Registry is { } r)
                carrierGood = r.Entries(BaseKinds.Good).FirstOrDefault(e => GoodRulesDef.Of(e)?.StreetCarrier == true);
            return carrierGood;
        }
    }

    /// <summary>
    /// <c>GoodOrder_GetCategory</c> S 006541e0: 1 without a building (a ship's need), 2 for a finished building whose type has
    /// <c>depot</c>, 0 otherwise (production input, construction material).
    /// </summary>
    public static int CategoryOf(NeedGood n) =>
        n.Building is not { } b ? 1 : b.Definition.Depot && !b.Construction.IsUnderConstruction ? 2 : 0;

    // the need's owner: the building's, or the ship's (its player index)
    int OwnerOf(NeedGood n) => n.Building?.Owner ?? ShipOwner(n.Ship);

    /// <summary>
    /// The node of a need (need vtable +0xc): its target flag, the building's entrance flag or the flag of the ship's harbour
    /// (<c>TransportTarget::GetTargetFlag</c> S 0064ef20).
    /// </summary>
    [ModApi]
    public Flag? TargetFlagOf(NeedGood n) => n.Building is { } b ? Net.FlagById(b.EntranceFlag) : ShipHarbourFlag(n.Ship);

    [ModApi]
    public Flag? EntranceFlagOf(Building b) => Net.FlagById(b.EntranceFlag);

    // ── requests (§3.11 "Creating and cancelling") ──────────────────────────────────────────────────────────────────

    /// <summary>
    /// <c>NeedGoods::AddRequest(good)</c> S 0064eb80 with <c>NeedSystem::CreateNeed</c> S 00652420: one need for one unit,
    /// stamped with the current tick, appended to the needs, to the building's list and to the open index. Draws no id.
    /// </summary>
    [ModApi]
    public NeedGood AddRequest(Building b, RegistryEntry good)
    {
        var n = new NeedGood(b, EntityId.None, good, World.Tick);
        needs.Add(n);
        if (!needsOf.TryGetValue(b.Id, out var list)) needsOf[b.Id] = list = new();
        list.Add(n);
        Open(n);
        return n;
    }

    /// <summary>
    /// <c>NeedSystem::RemoveUnassignedNeed(target, good)</c> S 00651a30: the first need of the needs vector that has no serving
    /// package, is the building's and is of the good leaves the open index and is erased (stable). False when there is none.
    /// </summary>
    public bool RemoveUnassignedNeed(Building b, RegistryEntry good)
    {
        foreach (var n in needs)
            if (n.Serving is null && ReferenceEquals(n.Building, b) && ReferenceEquals(n.Good, good))
            {
                RemoveRequest(n);
                return true;
            }
        return false;
    }

    /// <summary>
    /// <c>NeedSystem::ReleasePackageAndRemoveNeed(target, package)</c> S 00651b00: the first need served by the package
    /// unlinks it from its order (<see cref="UnlinkFromOrder"/>), clears its serving package and enters the open index again;
    /// then <see cref="RemoveUnassignedNeed"/> of the building and that need's good (the first unserved one, not necessarily
    /// the one just released); then the package becomes a free package (<c>PackageNeedSystem::AddPackage</c> S 00651180).
    /// Nothing when no need is served by the package.
    /// </summary>
    public void ReleasePackageAndRemoveNeed(Building b, EntityId package)
    {
        if (PackageById(package) is not { } p || !servedBy.TryGetValue(p, out var n)) return;
        UnlinkFromOrder(p, n);
        n.Serving = null;
        servedBy.Remove(p);
        Open(n);
        RemoveUnassignedNeed(b, n.Good);
        if (!IsFree(p)) AddFreePackage(p);
    }

    /// <summary>
    /// <c>NeedSystem::ReleaseAssignedPackage(_, package)</c> S 00651980: the first need served by the package unlinks it from
    /// its order, clears its serving package and enters the open index again; the package becomes a free package. False when no
    /// need is served by it.
    /// </summary>
    public bool ReleaseAssignedPackage(EntityId package)
    {
        if (PackageById(package) is not { } p || !servedBy.TryGetValue(p, out var n)) return false;
        ReleaseServing(n);
        Open(n);
        return true;
    }

    /// <summary>
    /// One need removed (the building's through <see cref="RemoveUnassignedNeed"/>, a ship's through its own requests): an open
    /// need leaves the index, a served one releases its package to the free packages; the need is erased (stable).
    /// </summary>
    public void RemoveRequest(NeedGood n)
    {
        if (n.IndexedCategory >= 0) Close(n);
        if (n.Serving is not null) ReleaseServing(n);
        needs.Remove(n);
        if (needsOf.TryGetValue(n.Building?.Id ?? n.Ship, out var list)) list.Remove(n);
    }

    void Open(NeedGood n)
    {
        int category = CategoryOf(n);
        openNeeds.Add(OwnerOf(n), category, n.Good, n);
        n.IndexedCategory = category;
    }

    void Close(NeedGood n)
    {
        openNeeds.Remove(OwnerOf(n), n.IndexedCategory, n.Good, n);
        n.IndexedCategory = -1;
    }

    // the serving package let go (the body of ReleaseAssignedPackage S 00651980 without the index): unlinked from its order,
    // the need's serving package cleared, the package a free package; the caller puts the need back into the open index
    void ReleaseServing(NeedGood n)
    {
        var p = n.Serving!;
        UnlinkFromOrder(p, n);
        n.Serving = null;
        servedBy.Remove(p);
        if (!IsFree(p)) AddFreePackage(p);
    }

    /// <summary>
    /// <c>TransportLink_LinkPackageToOrder(package, order)</c> S 0053c8c0: the package's target set to the need's building or
    /// ship (<c>TransportTarget::Set</c>), then <c>NeedGoods::LinkPackage</c> S 0064e800 of the order's owner: the package goes
    /// to the building's first request element of its good that has none (<see cref="WareRequests.LinkPackage"/>). A ship's
    /// requests are the navy's (<see cref="NeedGood.Ship"/>).
    /// </summary>
    void LinkToOrder(Package p, NeedGood n)
    {
        SetTarget(p, n.Building, n.Ship);
        n.Building?.Requests.LinkPackage(p);
    }

    /// <summary>
    /// <c>TransportLink_UnlinkPackageFromOrder(package, order)</c>: the package's target cleared (<c>TransportTarget::Clear</c>
    /// S 0064eee0), then <c>NeedGoods::UnlinkPackage</c> S 0064e880 of the order's owner: the element holding the package is
    /// open again.
    /// </summary>
    void UnlinkFromOrder(Package p, NeedGood n)
    {
        ClearTarget(p);
        n.Building?.Requests.UnlinkPackage(p.Id);
    }

    /// <summary>
    /// The package given to a need (<c>NeedSystem::Update</c> S 00652170 and <c>DispatchPackageFromBuilding</c> S 00651770): a
    /// free package unregistered (<c>PackageNeedSystem::UnregisterPackage</c> S 00650990), <see cref="LinkToOrder"/>, the need
    /// served by it and taken out of the open index. The route follows from the 3-tick revalidation. Both sides of the link
    /// (the package's target and the need's <see cref="NeedGood.Serving"/>); a mod gives a package to a need with it. Then
    /// <see cref="NeedServed"/>, made while wanted.
    /// </summary>
    [ModApi(Since = "0.4")]
    public void AssignToNeed(Package p, NeedGood n)
    {
        if (IsFree(p)) UnregisterFree(p);
        LinkToOrder(p, n);
        n.Serving = p;
        servedBy[p] = n;
        if (n.IndexedCategory >= 0) Close(n);
        if (World.Wants<NeedServed>())
            World.Emit(new NeedServed(p.Id, n.Good, OwnerOf(n), n.Building?.Id ?? EntityId.None, n.Ship, CategoryOf(n), n.Stamp));
    }

    // ── the dispatcher (§3.11) ──────────────────────────────────────────────────────────────────────────────────────

    /// <summary>
    /// <c>NeedSystem::Update</c> S 00652170: <see cref="SettleIdlePackages"/>, then every visit of the open index (players
    /// 0..7, the visiting order rebuilt for an active slot, categories 0..2, entries by rank, one node per goods network).
    /// </summary>
    void UpdateNeeds()
    {
        SettleIdlePackages();
        var players = World.System<PlayerTable>();
        if (!ReferenceEquals(visitPlayers, players))
        {
            visitPlayers = players;
            visitActive = players.IsActive;
        }
        visitRank ??= RankOf;
        visitNetwork ??= n => TargetFlagOf(n)?.NetContinent(0) ?? EntityId.None;
        foreach (var visit in openNeeds.Visit(visitActive!, visitRank, visitNetwork))
            Dispatch(visit);
    }

    // the dispatcher's delegates, made once (it visits every tick): the slots' activity, the ranks, a need's goods network
    PlayerTable? visitPlayers;
    Func<int, bool>? visitActive;
    Func<int, RegistryEntry, int>? visitRank;
    Func<NeedGood, EntityId>? visitNetwork;

    /// <summary>
    /// <c>NeedSystem::SettleIdlePackages</c> S 00651f10: of the needs whose package has neither a carrier nor a ship, those whose
    /// package has no next waypoint release it, and those whose package lies on the need's target flag (a building need) are
    /// delivered; the releases first, then the deliveries, each list back to front.
    /// </summary>
    void SettleIdlePackages()
    {
        var releases = new List<NeedGood>();
        var deliveries = new List<NeedGood>();
        foreach (var n in needs)
        {
            if (n.Serving is not { } p || p.Carrier.IsValid || p.CargoShip.IsValid) continue;
            if (!p.HasNextWaypoint) releases.Add(n);
            else if (p.PlacedOnFlag && n.Building is not null && p.FlagRef is { } f && ReferenceEquals(f, TargetFlagOf(n))) deliveries.Add(n);
        }
        for (int i = releases.Count - 1; i >= 0; i--)
            if (releases[i].Serving is { } p) ReleaseAssignedPackage(p.Id);
        for (int i = deliveries.Count - 1; i >= 0; i--)
            if (deliveries[i].Serving is { } p) DeliverPackage(p);
    }

    // one (entry, node) of the dispatcher, S 00652170 (the pseudocode of §3.11), its choices goodsOrders'
    // (GoodsOrders: the base game's runs the original's code); the last test is Transport_FindSupplierBuilding S 006517d0
    // with its settler spawn ready and its entrance flag not full for the good
    void Dispatch(NeedVisit<NeedGood> v)
    {
        var good = v.Bucket.Good;
        bool ignoreGoodFlags = v.Bucket.Category != 2;
        if (TargetFlagOf(v.Node) is not { } node) return;
        var c = new GoodsOrderContext(this, v.Player, good, v.Bucket.Category);
        if (OrdersHaveFreePackage(c, node) && SelectOrderForNode(c, v.Bucket, node) is { } need && TargetFlagOf(need) is { } t
            && OrdersFreePackage(c, t) is { } pkg)
        {
            var supplier = OrdersSupplier(c, t, ignoreGoodFlags);
            if (OrdersPreferPackage(c, need, pkg, supplier)) AssignToNeed(pkg, need);
            else if (supplier is not null && Village.IsReadyToSpawn(supplier)) DispatchFromBuilding(supplier, need);
            return;
        }
        var b = OrdersSupplier(c, node, ignoreGoodFlags);
        if (b is null || Village.SpawnCooldown(b) != 0 || EntranceFlagOf(b)!.Stacks.IsFullForGood(good)) return;
        if (SelectOrderForNode(c, v.Bucket, node) is { } n && TargetFlagOf(n) is { } own
            && OrdersSupplier(c, own, ignoreGoodFlags) is { } ready && Village.IsReadyToSpawn(ready)
            && !EntranceFlagOf(ready)!.Stacks.IsFullForGood(good))
            DispatchFromBuilding(b, n);
    }

    // goodsOrders' steps as the dispatcher asks them: with the base game's service alone (goodsOrdersAlone) its own steps
    // without a piece below, run without asking it
    [MethodImpl(MethodImplOptions.AggressiveInlining)]
    bool OrdersHaveFreePackage(in GoodsOrderContext c, Flag node) =>
        goodsOrdersAlone ? GoodsOrderService.HasFreePackageAlone(c, node) : goodsOrders.HasFreePackage(c, node);

    [MethodImpl(MethodImplOptions.AggressiveInlining)]
    Package? OrdersFreePackage(in GoodsOrderContext c, Flag target) =>
        goodsOrdersAlone ? GoodsOrderService.FindFreePackageAlone(c, target) : goodsOrders.FindFreePackage(c, target);

    [MethodImpl(MethodImplOptions.AggressiveInlining)]
    Building? OrdersSupplier(in GoodsOrderContext c, Flag from, bool ignoreGoodFlags) =>
        goodsOrdersAlone ? GoodsOrderService.FindSupplierAlone(c, from, ignoreGoodFlags) : goodsOrders.FindSupplier(c, from, ignoreGoodFlags);

    [MethodImpl(MethodImplOptions.AggressiveInlining)]
    bool OrdersPreferPackage(in GoodsOrderContext c, NeedGood need, Package package, Building? supplier) =>
        goodsOrdersAlone ? GoodsOrderService.PreferPackageAlone(c, need, package, supplier) : goodsOrders.PreferPackage(c, need, package, supplier);

    /// <summary>
    /// The base game's cost comparison of <c>NeedSystem::Update</c> S 00652170 (<see cref="IGoodsOrders.PreferPackage"/>): no
    /// supplier, or the kind-0 path cost from the need's target flag to the package's flag at most the cost from the
    /// supplier's entrance flag to the target.
    /// </summary>
    [ModApi(Since = "0.4")]
    public bool PrefersPackageOriginal(NeedGood need, Package package, Building? supplier) =>
        supplier is null || TargetFlagOf(need) is not { } t
        || Net.GetFlagPathCost(t, package.FlagRef!, 0) <= Net.GetFlagPathCost(EntranceFlagOf(supplier)!, t, 0);

    /// <summary>
    /// <c>PackageNeedSystem::HasFreePackageInNetwork</c> S 006501d0: a free package of the good registered on a flag in the
    /// node's goods network (the base game's <see cref="IGoodsOrders.HasFreePackage"/>).
    /// </summary>
    [ModApi(Since = "0.4")]
    public bool HasFreePackageInNetwork(RegistryEntry good, Flag node)
    {
        if (!freeByGood.TryGetValue(good, out var list)) return false;
        foreach (var e in list)
            if (e.Package.FlagRef is { } f && f.NetContinent(0) == node.NetContinent(0)) return true;
        return false;
    }

    /// <summary>
    /// <c>PackageNeedSystem::FindNearestFreePackage(good, T)</c> S 006502d0: of the free packages of the good in registration
    /// order, registered on a flag in T's goods network and not lying on T itself, the one with the smallest hex distance
    /// between the flags (below 100000), the first on a tie (the base game's <see cref="IGoodsOrders.FindFreePackage"/>).
    /// </summary>
    [ModApi(Since = "0.4")]
    public Package? FindNearestFreePackage(RegistryEntry good, Flag t)
    {
        if (!freeByGood.TryGetValue(good, out var list)) return null;
        Package? best = null;
        int bestDistance = FreePackageDistanceLimit;
        foreach (var e in list)
        {
            var p = e.Package;
            if (p.FlagRef is not { } f || f.NetContinent(0) != t.NetContinent(0) || (p.PlacedOnFlag && ReferenceEquals(f, t))) continue;
            int d = HexGrid.Distance(t.Cell, f.Cell);
            if (d < bestDistance)
            {
                best = p;
                bestDistance = d;
            }
        }
        return best;
    }

    /// <summary>
    /// <c>BuildingList_FindNearestConnectedWithGood</c> S 00557da0 over the depot list: finished buildings whose entrance flag
    /// is in the goods network of <paramref name="from"/>, whose output stock has the good and (unless
    /// <paramref name="ignoreGoodFlags"/>) whose good flag for it is off; the smallest kind-0 path cost from
    /// <paramref name="from"/>, the earlier on a tie. The original keeps a building on <c>cost &lt; best || best == −1</c> from
    /// <c>best = −1</c>, so the −2 "no connection" of <c>GetFlagPathCost</c> S 00667f30 (the path search failed although the
    /// net continents match) wins over every reachable building.
    /// </summary>
    [ModApi]
    public Building? NearestConnectedSupplier(Flag from, RegistryEntry good, bool ignoreGoodFlags)
    {
        var scratch = RentDepotScratch();
        // by index: the list is an interface, whose enumerator would be an object per search
        var depots = Village.Depots;
        for (int i = 0; i < depots.Count; i++)
        {
            var b = depots[i];
            if (b.Construction.IsUnderConstruction || EntranceFlagOf(b) is not { } e || e.NetContinent(0) != from.NetContinent(0)) continue;
            if (!b.OutputStock.HasGood(good) || (!ignoreGoodFlags && Village.IsGoodFlagEnabled(b, good))) continue;
            scratch.Add(b, e);
        }
        Span<int> costs = scratch.Count <= 256 ? stackalloc int[scratch.Count] : new int[scratch.Count];
        Net.GetFlagPathCosts(from, scratch.Flags, 0, costs);
        Building? best = null;
        int bestCost = -1;
        for (int i = 0; i < scratch.Count; i++)
            if (costs[i] < bestCost || bestCost == -1)
            {
                best = scratch.Depots[i];
                bestCost = costs[i];
            }
        ReturnDepotScratch(scratch);
        return best;
    }

    // the candidates of a depot search and their entrance flags, whose path costs are asked in one call
    // (StreetNetSystem.GetFlagPathCosts); pooled, as a mod's test inside a search may search again
    sealed class DepotScratch
    {
        public readonly List<Building> Depots = new();
        public readonly List<Flag> Flags = new();
        public int Count => Depots.Count;

        public void Add(Building depot, Flag flag)
        {
            Depots.Add(depot);
            Flags.Add(flag);
        }
    }

    readonly Stack<DepotScratch> depotScratch = new();

    DepotScratch RentDepotScratch() => depotScratch.Count > 0 ? depotScratch.Pop() : new DepotScratch();

    void ReturnDepotScratch(DepotScratch scratch)
    {
        scratch.Depots.Clear();
        scratch.Flags.Clear();
        depotScratch.Push(scratch);
    }

    /// <summary>
    /// <c>BuildingList_FindNearestConnected(list, flag, kind)</c> S 00557ef0 over the depot list: the finished building whose
    /// entrance flag is in the net continent of the kind of <paramref name="from"/> with the smallest path cost of that kind,
    /// the earlier on a tie; the −2 "no connection" cost wins as in <see cref="NearestConnectedSupplier"/>.
    /// </summary>
    [ModApi]
    public Building? NearestConnectedDepot(Flag from, int netKind) => NearestConnectedDepot(from, netKind, null);

    /// <summary>
    /// <see cref="NearestConnectedDepot(Flag, int)"/> among the depots <paramref name="accepts"/> passes (null: every one);
    /// when it passes none of the candidates, the nearest of all, as the original chooses it. Every candidate's path cost is
    /// asked first, in the original's order and with what its calls leave (<see cref="StreetNetSystem.GetFlagPathCosts"/>: the
    /// path cost cache is saved state), then the test picks among them in the same order.
    /// </summary>
    [ModApi]
    public Building? NearestConnectedDepot(Flag from, int netKind, Func<Building, bool>? accepts)
    {
        var scratch = RentDepotScratch();
        var depots = Village.Depots;
        for (int i = 0; i < depots.Count; i++)
        {
            var b = depots[i];
            if (b.Construction.IsUnderConstruction || EntranceFlagOf(b) is not { } e || e.NetContinent(netKind) != from.NetContinent(netKind)) continue;
            scratch.Add(b, e);
        }
        Span<int> costs = scratch.Count <= 256 ? stackalloc int[scratch.Count] : new int[scratch.Count];
        Net.GetFlagPathCosts(from, scratch.Flags, netKind, costs);
        Building? best = null, bestAccepted = null;
        int bestCost = -1, bestAcceptedCost = -1;
        for (int i = 0; i < scratch.Count; i++)
        {
            var b = scratch.Depots[i];
            int cost = costs[i];
            if (cost < bestCost || bestCost == -1)
            {
                best = b;
                bestCost = cost;
            }
            if (accepts is not null && (cost < bestAcceptedCost || bestAcceptedCost == -1) && accepts(b))
            {
                bestAccepted = b;
                bestAcceptedCost = cost;
            }
        }
        ReturnDepotScratch(scratch);
        return accepts is null ? best : bestAccepted ?? best;
    }

    /// <summary>
    /// The match's return-depot choice, <see cref="TransportNames.ReturnDepot"/>, asked for the package from the flag in the
    /// net kind (0 the goods net, 1 the walking net).
    /// </summary>
    [ModApi]
    public Building? ReturnDepotOf(Package p, Flag from, int netKind) => returnDepot.Choose(new ReturnDepotContext(this, p, from, netKind));

    /// <summary>
    /// <c>DispatchFromBuilding</c> S 00651770 with <c>NTransport::System::SpawnCarrierWithPackage</c> S 0064d020: nothing when
    /// the supplier's entrance flag is full for the good; else the carrier spawned (<see cref="ITransportVillage.SpawnCarrier"/>:
    /// cooldown 10, the carrier good from the stock, the settler's id), linked to the depot, one unit of the good out of the
    /// stock, the package created (its id after the settler's) in his hands and given to the need.
    /// </summary>
    void DispatchFromBuilding(Building b, NeedGood n)
    {
        if (SpawnWithPackage(b, n.Good) is { } p) AssignToNeed(p, n);
    }

    /// <summary>
    /// One unit of a good out of a depot without a need (a remake addition: the original sends goods out of a depot only for a
    /// need, <c>DispatchFromBuilding</c> S 00651770): the dispatch's own steps and tests (<see cref="ITransportVillage.IsReadyToSpawn"/>:
    /// its spawn cooldown at 0 and fewer than two settlers out; the good in its output stock; its entrance flag not full for
    /// the good; the street-carrier good), the carrier spawned with the unit in his hands. He puts it down at the entrance flag
    /// (<c>Carrier::UpdateDropOffAfterSpawn</c> S 0065ad70), where it becomes a free package and goes to the depot the match's
    /// return-depot choice gives it (<see cref="TransportNames.ReturnDepot"/>; the base choice is this depot itself, so a mod
    /// that pushes stock out lets this depot refuse the good). Null when a test fails; the package otherwise.
    /// </summary>
    [ModApi]
    public Package? SendOut(Building depot, RegistryEntry good)
    {
        if (!depot.Definition.Depot || depot.Construction.IsUnderConstruction || !Village.IsReadyToSpawn(depot) || !depot.OutputStock.HasGood(good)) return null;
        return SpawnWithPackage(depot, good);
    }

    // the part of S 00651770 / SpawnCarrierWithPackage S 0064d020 before the need: nothing when the entrance flag is full for the
    // good; else the carrier spawned, linked to the depot, one unit out of the stock, the package created in his hands
    Package? SpawnWithPackage(Building b, RegistryEntry good)
    {
        if (EntranceFlagOf(b) is not { } flag || flag.Stacks.IsFullForGood(good) || StreetCarrierGood is not { } carrier) return null;
        if (Village.SpawnCarrier(b, carrier) is not { } c) return null;
        Village.LinkSettlerToDepot(b, c.Id);
        c.SendingBuilding = b.Id;
        Village.TakeFromStock(b, good);
        var p = CreatePackage(b.Owner, good, c.Cell, c.FinePos);
        LinkCarried(p, c);
        p.RefreshCell();
        return p;
    }

    /// <summary>
    /// <c>GoodOrderIndex_SelectOrderForNode</c> S 00652e00 as the dispatcher calls it: an empty entry chooses none; for category
    /// 0 with a distribution group of the owner for the good the group's entries are marked used around the choice
    /// (S 00652b70 reads them); the choice is <c>goodsOrders</c>' <see cref="IGoodsOrders.SelectNeed"/> (with the base game's
    /// alone, its choice over the group looked up here); the chosen need's stamp becomes the current tick.
    /// <c>[decision: closed — the dispatcher's bookkeeping around transport.goodsOrders' choice]</c>
    /// </summary>
    NeedGood? SelectOrderForNode(in GoodsOrderContext c, NeedBucket<NeedGood> bucket, Flag node)
    {
        if (bucket.Needs.Count == 0) return null;
        var group = bucket.Category is not (1 or 2) ? GroupOf(c.Player, bucket.Good) : null;
        if (group is not null) foreach (var e in group.Entries) e.Used = true;
        var chosen = goodsOrdersAlone ? SelectNeedIn(c.Player, bucket, node, group) : goodsOrders.SelectNeed(c, bucket, node);
        if (group is not null) foreach (var e in group.Entries) e.Used = false;
        if (chosen is not null) chosen.Stamp = World.Tick;
        return chosen;
    }

    ArrangementGroup? GroupOf(int player, RegistryEntry good) =>
        good.Definition is GoodDef g ? World.System<PlayerTable>()[player].Arrangement.FindGroupForGood(g) : null;

    /// <summary>
    /// The base game's choice of <c>GoodOrderIndex_SelectOrderForNode</c> S 00652e00 (<see cref="IGoodsOrders.SelectNeed"/>): of
    /// the entry's needs whose target flag is in the node's goods network, by category: 2 the highest
    /// <c>(now − stamp) − 10 × stock of the good in the building</c> (S 00651330), 1 the oldest, 0 the goods distribution when
    /// the owner has a group for the good (S 00652b70, its entries marked used by the caller), else the oldest; the first on a
    /// tie. Writes no stamp.
    /// </summary>
    [ModApi(Since = "0.4")]
    public NeedGood? SelectNeedOriginal(int player, NeedBucket<NeedGood> bucket, Flag node) =>
        bucket.Needs.Count == 0 ? null : SelectNeedIn(player, bucket, node, bucket.Category is not (1 or 2) ? GroupOf(player, bucket.Good) : null);

    // SelectNeedOriginal over a non-empty entry with the owner's group for the good (null: none, or a category without one)
    NeedGood? SelectNeedIn(int player, NeedBucket<NeedGood> bucket, Flag node, ArrangementGroup? group)
    {
        if (bucket.Category == 2) return SelectByStockAndAge(bucket, node);
        if (bucket.Category == 1) return SelectOldest(bucket, node);
        return group is not null ? SelectByArrangement(player, bucket, group, node) : SelectOldest(bucket, node);
    }

    bool AtNode(NeedGood n, Flag node) => TargetFlagOf(n) is { } f && f.NetContinent(0) == node.NetContinent(0);

    // GoodOrderBucket_SelectByStockAndAge, scorer S 00651330 (bestScore from INT_MIN, a later need only when strictly greater)
    NeedGood? SelectByStockAndAge(NeedBucket<NeedGood> bucket, Flag node)
    {
        NeedGood? best = null;
        int bestScore = int.MinValue;
        // the needs by index: the list is an interface, whose enumerator would be an object per walk
        var needs = bucket.Needs;
        for (int i = 0; i < needs.Count; i++)
        {
            var n = needs[i];
            if (n.Building is not { } b || !AtNode(n, node)) continue;
            int score = unchecked(World.Tick - n.Stamp + b.OutputStock.GetCount(n.Good) * -StockScoreFactor);
            if (bestScore < score)
            {
                bestScore = score;
                best = n;
            }
        }
        return best;
    }

    // VillageOrderBucket_SelectOldestAtNode: the smallest stamp, the first on a tie
    NeedGood? SelectOldest(NeedBucket<NeedGood> bucket, Flag node)
    {
        NeedGood? best = null;
        var needs = bucket.Needs;
        for (int i = 0; i < needs.Count; i++)
        {
            var n = needs[i];
            if (AtNode(n, node) && (best is null || unchecked((uint)n.Stamp) < unchecked((uint)best.Stamp))) best = n;
        }
        return best;
    }

    /// <summary>
    /// <c>Player_FindBuildingTypeProducingTribeGoodB4</c> S 00533b20: the first building type of the owner's tribe whose
    /// product slot 0 is the tribe's construction good (<c>tp_setConstructionGoodId</c>), −1 when none.
    /// </summary>
    int DefaultBuildingType(int player)
    {
        if (World.System<PlayerTable>()[player].TribeDef is not { } tribe || tribe.ConstructionGood?.Entry is not { } construction) return -1;
        foreach (var r in tribe.Buildings)
            if (r.Entry?.Definition is BuildingDef b && ReferenceEquals(b.Production.Product.Good?.Entry, construction))
                return r.Entry.Id;
        return -1;
    }

    // a site for the arrangement: the effective construction (Building::GetConstruction S 0055bf90, an upgrade's while one
    // runs) has work left, and the type is no ship site (S 00652b70 reads it in both loops: the size mask SizeShip 0x10; the
    // placement class's ShipSite)
    bool IsSite(Building b) => b.EffectiveConstruction.IsUnderConstruction && !PlacementClasses.ClassOf(b.Definition).ShipSite;

    PlacementClassSet? placementClasses;
    PlacementClassSet PlacementClasses => placementClasses ??= World.System<MapSystem>().PlacementClasses;

    IGroupMembershipRule? groupMembership;

    /// <summary>
    /// The match's rule <c>transport.groupMembership</c> (<see cref="IGroupMembershipRule"/>, docs/remake/mods.md §14), taken from
    /// the world's rule set once: whether a need's type without an entry joins a distribution group (core.game's: always,
    /// with the type's default weight, <see cref="Rules.CoreGameGroupMembership"/>).
    /// </summary>
    public IGroupMembershipRule GroupMembership => groupMembership ??= World.Rules.Get<IGroupMembershipRule>();

    // a need's distribution type without an entry in the group (SelectByArrangement's ReleaseId found none): the rule decides
    // whether the type joins; an entry added here is released (AddEntry leaves it unused) and kept. No type (-1): nothing.
    void Admit(int player, RegistryEntry good, int typeId, bool site, ArrangementGroup group)
    {
        if (typeId == -1 || !World.Registry!.TryGetById(BaseKinds.Building, typeId, out var type)) return;
        if (GroupMembership.Admit(new GroupMembershipQuery(player, good, type, site)) is { } weight) group.AddEntry(typeId, weight);
    }

    /// <summary>
    /// <c>GoodOrderBucket_SelectByArrangement</c> S 00652b70 (the group's entries all marked used by the caller): every need at
    /// the node releases its building type (the default type for a site; <c>ArrangementBase::ReleaseId</c> S 005c3220). A type
    /// without an entry is asked to the rule <c>transport.groupMembership</c> (<see cref="GroupMembership"/>; the original's
    /// does nothing there, so the need is never picked): a weight it answers appends the type as an entry
    /// (<see cref="ArrangementGroup.AddEntry"/>, released, kept as the group's state). Then up to one round per group entry
    /// (<c>ArrangementBase::PickNext</c> S 005c30c0) the oldest need at the node whose building is of the picked type, or a site
    /// when the default type is picked; a round that saw no need at the node ends the search.
    /// </summary>
    NeedGood? SelectByArrangement(int player, NeedBucket<NeedGood> bucket, ArrangementGroup group, Flag node)
    {
        int defaultType = DefaultBuildingType(player);
        var needs = bucket.Needs;
        for (int i = 0; i < needs.Count; i++)
        {
            var n = needs[i];
            if (n.Building is not { } b || !AtNode(n, node)) continue;
            int id = IsSite(b) ? defaultType : b.TypeId;
            bool entry = false;
            foreach (var e in group.Entries)
                if (e.BuildingType == id)
                {
                    e.Used = false;
                    entry = true;
                    break;
                }
            if (!entry) Admit(player, bucket.Good, id, IsSite(b), group);
        }
        NeedGood? best = null;
        uint bestStamp = 0;
        bool noneAtNode;
        int round = 0;
        do
        {
            if (group.Entries.Count <= round) return null;
            int picked = group.PickNext();
            noneAtNode = true;
            for (int i = 0; i < needs.Count; i++)
            {
                var n = needs[i];
                if (best is not null && unchecked((uint)n.Stamp) >= bestStamp) continue;
                if (n.Building is not { } b || !AtNode(n, node)) continue;
                noneAtNode = false;
                if ((picked == defaultType && IsSite(b)) || b.TypeId == picked)
                {
                    best = n;
                    bestStamp = unchecked((uint)n.Stamp);
                }
            }
            if (best is not null) return best;
            round++;
        }
        while (!noneAtNode);
        return null;
    }

    // ── delivery and discard ────────────────────────────────────────────────────────────────────────────────────────

    /// <summary>
    /// <c>NTransport::System::DeliverPackage</c> S 0064cc60: a package that serves a need (<c>NeedSystem::DeliverPackage</c>
    /// S 00651bc0): the carrier unlinked, target and serving package cleared, the need back into the open index (the
    /// building removes it when it takes the good), <c>Depot::CollectGoods</c> on the building, the package destroyed. A free
    /// package with a return building (S 006509a0): one unit into that building's stock, the package destroyed. Each with
    /// <see cref="GoodDelivered"/> before the package's removal, made while wanted.
    /// </summary>
    [ModApi]
    public void DeliverPackage(Package p)
    {
        var carrier = p.Carrier;
        if (servedBy.TryGetValue(p, out var n))
        {
            UnlinkCarrierOf(p);
            var b = n.Building;
            UnlinkFromOrder(p, n);
            n.Serving = null;
            servedBy.Remove(p);
            Open(n);
            if (b is not null) Village.CollectGoods(b, p.Good);
            if (World.Wants<GoodDelivered>())
                World.Emit(new GoodDelivered(p.Id, p.Good, p.Owner, b?.Id ?? EntityId.None, n.Ship, carrier, false));
            RemovePackage(p);
            return;
        }
        if (freeOf.TryGetValue(p, out var e) && e.ReturnBuilding is { } rb)
        {
            UnlinkCarrierOf(p);
            UnregisterFree(p);
            Village.AddToStock(rb, p.Good);
            if (World.Wants<GoodDelivered>()) World.Emit(new GoodDelivered(p.Id, p.Good, p.Owner, rb.Id, EntityId.None, carrier, true));
            RemovePackage(p);
        }
    }

    /// <summary>
    /// <c>NTransport::System::DiscardPackage</c> S 0064cc90: a serving package unlinks its carrier (or reservation), clears its
    /// target and reopens its need; a free package is unregistered; any other unlinks its carrier; then it is destroyed.
    /// </summary>
    [ModApi]
    public void DiscardPackage(Package p)
    {
        if (servedBy.TryGetValue(p, out var n))
        {
            UnlinkCarrierOf(p);
            UnlinkFromOrder(p, n);
            n.Serving = null;
            servedBy.Remove(p);
            Open(n);
        }
        else if (IsFree(p))
        {
            UnregisterFree(p);
            if (!p.PlacedOnFlag) UnlinkCarrierOf(p);
        }
        else UnlinkCarrierOf(p);
        RemovePackage(p);
    }
}
