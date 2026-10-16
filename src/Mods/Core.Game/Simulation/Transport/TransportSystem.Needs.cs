using Core.Game.Logic;
using Core.Game.Transport.Kernels;
using Sadk.Engine.Content;
using Sadk.Engine.Registry;
using Sadk.Engine.Simulation;

namespace Core.Game;

/// <summary>
/// The needs (<c>NeedSystem</c>, streets-transport.md §2.6, §3.11): the village's requests as needs, the open-need index and
/// the dispatcher that serves them every 11th tick from free packages or supplier buildings; delivery and discard.
/// </summary>
public sealed partial class TransportSystem
{
    readonly List<NeedGood> needs = new();
    readonly NeedIndex<NeedGood> openNeeds = new();
    readonly Dictionary<EntityId, List<NeedGood>> needsOf = new();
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
    /// The size of the ship site, which never counts as a building site in the goods distribution (S 00652b70).
    /// </summary>
    public static int ShipSiteSize => 0x10;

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

    static int OwnerOf(NeedGood n) => n.Building?.Owner ?? 0;

    /// <summary>
    /// The node of a need (need vtable +0xc): its target flag, the building's entrance flag.
    /// </summary>
    public Flag? TargetFlagOf(NeedGood n) => n.Building is { } b ? Net.FlagById(b.EntranceFlag) : null;

    Flag? EntranceFlagOf(Building b) => Net.FlagById(b.EntranceFlag);

    // ── requests (§3.11 "Creating and cancelling") ──────────────────────────────────────────────────────────────────

    /// <summary>
    /// <c>NeedGoods::AddRequest(good)</c> S 0064eb80 with <c>NeedSystem::CreateNeed</c> S 00652420: one need for one unit,
    /// stamped with the current tick, appended to the needs, to the building's list and to the open index. Draws no id.
    /// </summary>
    public NeedGood AddRequest(Building b, RegistryEntry good, object? request = null)
    {
        var n = new NeedGood(b, EntityId.None, good, World.Tick) { Request = request };
        needs.Add(n);
        if (!needsOf.TryGetValue(b.Id, out var list)) needsOf[b.Id] = list = new();
        list.Add(n);
        Open(n);
        return n;
    }

    /// <summary>
    /// <c>NeedGoods::CancelRequest(good)</c> S 0064e3a0: the first open request of the good goes; when every one is served,
    /// the last one with a package, whose package becomes a free package. False when there is none.
    /// </summary>
    public bool CancelRequest(Building b, RegistryEntry good)
    {
        if (!needsOf.TryGetValue(b.Id, out var list)) return false;
        var n = list.FirstOrDefault(x => ReferenceEquals(x.Good, good) && x.Serving is null)
                ?? list.LastOrDefault(x => ReferenceEquals(x.Good, good) && x.Serving is not null);
        if (n is null) return false;
        RemoveRequest(n);
        return true;
    }

    /// <summary>
    /// One request removed (cancelled, cleared, the building gone): an open need leaves the index, a served one releases its
    /// package to the free packages; the need is erased (stable).
    /// </summary>
    public void RemoveRequest(NeedGood n)
    {
        if (n.IndexedCategory >= 0) Close(n);
        if (n.Serving is not null) ReleaseServing(n);
        needs.Remove(n);
        if (n.Building is { } b && needsOf.TryGetValue(b.Id, out var list)) list.Remove(n);
    }

    /// <summary>
    /// <c>NeedGoods::ClearAll</c>: every request of the building, the last first.
    /// </summary>
    public void ClearRequests(Building b)
    {
        if (!needsOf.TryGetValue(b.Id, out var list)) return;
        for (int i = list.Count - 1; i >= 0; i--) RemoveRequest(list[i]);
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

    // the serving package let go: its target cleared, the need open again, the package a free package
    void ReleaseServing(NeedGood n)
    {
        var p = n.Serving!;
        n.Serving = null;
        servedBy.Remove(p);
        ClearTarget(p);
        if (!IsFree(p)) AddFreePackage(p);
    }

    /// <summary>
    /// <c>TransportLink_LinkPackageToOrder</c> S 0053c8c0, "take pkg": a free package unregistered
    /// (<c>PackageNeedSystem::RemovePackage(pkg, destroy = false)</c> S 006505d0), the target set to the need's building or
    /// ship, the need served by it and taken out of the open index. The route follows from the 3-tick revalidation.
    /// </summary>
    void AssignToNeed(Package p, NeedGood n)
    {
        if (IsFree(p)) UnregisterFree(p);
        SetTarget(p, n.Building, n.Ship);
        n.Serving = p;
        servedBy[p] = n;
        if (n.IndexedCategory >= 0) Close(n);
        Village.RequestServed(n);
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
        foreach (var visit in openNeeds.Visit(players.IsActive, RankOf, n => TargetFlagOf(n)?.NetContinent(0) ?? EntityId.None))
            Dispatch(visit);
    }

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
        {
            ReleaseServing(releases[i]);
            Open(releases[i]);
        }
        for (int i = deliveries.Count - 1; i >= 0; i--)
            if (deliveries[i].Serving is { } p) DeliverPackage(p);
    }

    // one (entry, node) of the dispatcher, S 00652170 (the pseudocode of §3.11)
    void Dispatch(NeedVisit<NeedGood> v)
    {
        var good = v.Bucket.Good;
        bool ignoreGoodFlags = v.Bucket.Category != 2;
        if (TargetFlagOf(v.Node) is not { } node) return;
        if (HasFreePackageInNetwork(good, node) && SelectOrderForNode(v.Player, v.Bucket, node) is { } need && TargetFlagOf(need) is { } t
            && FindNearestFreePackage(good, t) is { } pkg)
        {
            var supplier = NearestConnectedSupplier(t, good, ignoreGoodFlags);
            if (supplier is null || Net.GetFlagPathCost(t, pkg.FlagRef!, 0) <= Net.GetFlagPathCost(EntranceFlagOf(supplier)!, t, 0))
                AssignToNeed(pkg, need);
            else if (Village.IsReadyToSpawn(supplier)) DispatchFromBuilding(supplier, need);
            return;
        }
        var b = NearestConnectedSupplier(node, good, ignoreGoodFlags);
        if (b is null || Village.SpawnCooldown(b) != 0 || EntranceFlagOf(b)!.Stacks.IsFullForGood(good)) return;
        if (SelectOrderForNode(v.Player, v.Bucket, node) is { } n && TargetFlagOf(n) is { } own
            && FindSupplierBuilding(own, good, true, ignoreGoodFlags) is not null)
            DispatchFromBuilding(b, n);
    }

    /// <summary>
    /// <c>PackageNeedSystem::HasFreePackageInNetwork</c> S 006501d0: a free package of the good registered on a flag in the
    /// node's goods network.
    /// </summary>
    bool HasFreePackageInNetwork(RegistryEntry good, Flag node)
    {
        if (!freeByGood.TryGetValue(good, out var list)) return false;
        foreach (var e in list)
            if (e.Package.FlagRef is { } f && f.NetContinent(0) == node.NetContinent(0)) return true;
        return false;
    }

    /// <summary>
    /// <c>PackageNeedSystem::FindNearestFreePackage(good, T)</c> S 006502d0: of the free packages of the good in registration
    /// order, registered on a flag in T's goods network and not lying on T itself, the one with the smallest hex distance
    /// between the flags (below 100000), the first on a tie.
    /// </summary>
    Package? FindNearestFreePackage(RegistryEntry good, Flag t)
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
    /// <paramref name="from"/>, the earlier on a tie.
    /// </summary>
    public Building? NearestConnectedSupplier(Flag from, RegistryEntry good, bool ignoreGoodFlags)
    {
        Building? best = null;
        int bestCost = int.MaxValue;
        foreach (var b in Village.Depots)
        {
            if (b.Construction.IsUnderConstruction || EntranceFlagOf(b) is not { } e || e.NetContinent(0) != from.NetContinent(0)) continue;
            if (!b.OutputStock.HasGood(good) || (!ignoreGoodFlags && Village.IsGoodFlagEnabled(b, good))) continue;
            int cost = Net.GetFlagPathCost(from, e, 0);
            if (cost >= 0 && cost < bestCost)
            {
                best = b;
                bestCost = cost;
            }
        }
        return best;
    }

    /// <summary>
    /// <c>BuildingList_FindNearestConnected(list, flag, kind)</c> S 00557ef0 over the depot list: the finished building whose
    /// entrance flag is in the net continent of the kind of <paramref name="from"/> with the smallest path cost of that kind,
    /// the earlier on a tie.
    /// </summary>
    public Building? NearestConnectedDepot(Flag from, int netKind)
    {
        Building? best = null;
        int bestCost = int.MaxValue;
        foreach (var b in Village.Depots)
        {
            if (b.Construction.IsUnderConstruction || EntranceFlagOf(b) is not { } e || e.NetContinent(netKind) != from.NetContinent(netKind)) continue;
            int cost = Net.GetFlagPathCost(from, e, netKind);
            if (cost >= 0 && cost < bestCost)
            {
                best = b;
                bestCost = cost;
            }
        }
        return best;
    }

    /// <summary>
    /// <c>Transport_FindSupplierBuilding</c> S 006517d0: <see cref="NearestConnectedSupplier"/>, then, when asked, its settler
    /// spawn must be ready and its entrance flag not full for the good.
    /// </summary>
    Building? FindSupplierBuilding(Flag from, RegistryEntry good, bool requireReady, bool ignoreGoodFlags)
    {
        var b = NearestConnectedSupplier(from, good, ignoreGoodFlags);
        if (b is null || !requireReady) return b;
        return Village.IsReadyToSpawn(b) && !EntranceFlagOf(b)!.Stacks.IsFullForGood(good) ? b : null;
    }

    /// <summary>
    /// <c>DispatchFromBuilding</c> S 00651770 with <c>NTransport::System::SpawnCarrierWithPackage</c> S 0064d020: nothing when
    /// the supplier's entrance flag is full for the good; else the carrier spawned (<see cref="ITransportVillage.SpawnCarrier"/>:
    /// cooldown 10, the carrier good from the stock, the settler's id), linked to the depot, one unit of the good out of the
    /// stock, the package created (its id after the settler's) in his hands and given to the need.
    /// </summary>
    void DispatchFromBuilding(Building b, NeedGood n)
    {
        if (EntranceFlagOf(b) is not { } flag || flag.Stacks.IsFullForGood(n.Good) || StreetCarrierGood is not { } carrier) return;
        if (Village.SpawnCarrier(b, carrier) is not { } c) return;
        Village.LinkSettlerToDepot(b, c.Id);
        c.SendingBuilding = b.Id;
        Village.TakeFromStock(b, n.Good);
        var p = CreatePackage(b.Owner, n.Good);
        LinkCarried(p, c);
        p.RefreshCell();
        AssignToNeed(p, n);
    }

    /// <summary>
    /// <c>GoodOrderIndex_SelectOrderForNode</c> S 00652e00: of the entry's needs whose target flag is in the node's goods
    /// network, by category: 2 the highest <c>(now − stamp) − 10 × stock of the good in the building</c> (S 00651330), 1 the
    /// oldest, 0 the goods distribution when the owner has a group for the good (S 00652b70), else the oldest; the first on a
    /// tie. The chosen need's stamp becomes the current tick.
    /// </summary>
    NeedGood? SelectOrderForNode(int player, NeedBucket<NeedGood> bucket, Flag node)
    {
        if (bucket.Needs.Count == 0) return null;
        NeedGood? chosen;
        if (bucket.Category == 2) chosen = SelectByStockAndAge(bucket, node);
        else if (bucket.Category == 1) chosen = SelectOldest(bucket, node);
        else
        {
            var arrangement = World.System<PlayerTable>()[player].Arrangement;
            var group = FindGroupForGood(arrangement, bucket.Good);
            if (group is null) chosen = SelectOldest(bucket, node);
            else
            {
                foreach (var e in group.Entries) e.Used = true;
                chosen = SelectByArrangement(player, bucket, group, node);
                foreach (var e in group.Entries) e.Used = false;
            }
        }
        if (chosen is not null) chosen.Stamp = World.Tick;
        return chosen;
    }

    bool AtNode(NeedGood n, Flag node) => TargetFlagOf(n) is { } f && f.NetContinent(0) == node.NetContinent(0);

    // GoodOrderBucket_SelectByStockAndAge, scorer S 00651330 (bestScore from INT_MIN, a later need only when strictly greater)
    NeedGood? SelectByStockAndAge(NeedBucket<NeedGood> bucket, Flag node)
    {
        NeedGood? best = null;
        int bestScore = int.MinValue;
        foreach (var n in bucket.Needs)
        {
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
        foreach (var n in bucket.Needs)
            if (AtNode(n, node) && (best is null || unchecked((uint)n.Stamp) < unchecked((uint)best.Stamp))) best = n;
        return best;
    }

    /// <summary>
    /// <c>NPlayer::GoodArrangement::FindGroupForGood</c> S 005c10f0: the group whose id is the good's arrangement group
    /// (<c>GoodProperty+0x78</c>, <c>gp_setArrangementGoodId</c>), as <see cref="GoodArrangement.InitFromTribe"/> keys them.
    /// </summary>
    static ArrangementGroup? FindGroupForGood(GoodArrangement arrangement, RegistryEntry good)
    {
        if (good.Definition is not GoodDef g) return null;
        int id = g.ArrangementGood?.Entry?.OriginalId ?? g.ArrangementGood?.OriginalId ?? -1;
        foreach (var group in arrangement.Groups)
            if (group.GroupId == id) return group;
        return null;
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
                return r.Entry.OriginalId ?? -1;
        return -1;
    }

    static bool IsSite(Building b) => b.Construction.IsUnderConstruction && b.Definition.Size != ShipSiteSize;

    /// <summary>
    /// <c>GoodOrderBucket_SelectByArrangement</c> S 00652b70 (the group's entries all marked used by the caller): every need at
    /// the node releases its building type (the default type for a site); then up to one round per group entry
    /// (<c>ArrangementBase::PickNext</c> S 005c30c0) the oldest need at the node whose building is of the picked type, or a site
    /// when the default type is picked; a round that saw no need at the node ends the search.
    /// </summary>
    NeedGood? SelectByArrangement(int player, NeedBucket<NeedGood> bucket, ArrangementGroup group, Flag node)
    {
        int defaultType = DefaultBuildingType(player);
        foreach (var n in bucket.Needs)
        {
            if (n.Building is not { } b || !AtNode(n, node)) continue;
            int id = IsSite(b) ? defaultType : b.TypeId;
            foreach (var e in group.Entries)
                if (e.BuildingType == id)
                {
                    e.Used = false;
                    break;
                }
        }
        NeedGood? best = null;
        uint bestStamp = 0;
        bool noneAtNode;
        int round = 0;
        do
        {
            if (group.Entries.Count <= round) return null;
            int picked = PickNext(group);
            noneAtNode = true;
            foreach (var n in bucket.Needs)
            {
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

    /// <summary>
    /// <c>NPlayer::ArrangementBase::PickNext</c> S 005c30c0: every accumulator grows by its weight (float32); the first unused
    /// entry with the strictly largest accumulator (from −1.0), else the first entry, has its accumulator set to 0; its
    /// building type.
    /// </summary>
    static int PickNext(ArrangementGroup group)
    {
        foreach (var e in group.Entries) e.Accumulator = e.Weight + e.Accumulator;
        var best = group.Entries[0];
        float bestAccumulator = -1.0f;
        foreach (var e in group.Entries)
            if (!e.Used && bestAccumulator < e.Accumulator)
            {
                bestAccumulator = e.Accumulator;
                best = e;
            }
        best.Accumulator = 0f;
        return best.BuildingType;
    }

    // ── delivery and discard ────────────────────────────────────────────────────────────────────────────────────────

    /// <summary>
    /// <c>NTransport::System::DeliverPackage</c> S 0064cc60: a package that serves a need (<c>NeedSystem::DeliverPackage</c>
    /// S 00651bc0): the carrier unlinked, target and serving package cleared, the need back into the open index (the
    /// building removes it when it takes the good), <c>Depot::CollectGoods</c> on the building, the package destroyed. A free
    /// package with a return building (S 006509a0): one unit into that building's stock, the package destroyed.
    /// </summary>
    public void DeliverPackage(Package p)
    {
        if (servedBy.TryGetValue(p, out var n))
        {
            UnlinkCarrierOf(p);
            var b = n.Building;
            ClearTarget(p);
            n.Serving = null;
            servedBy.Remove(p);
            Open(n);
            if (b is not null) Village.CollectGoods(b, p.Good);
            RemovePackage(p);
            return;
        }
        if (freeOf.TryGetValue(p, out var e) && e.ReturnBuilding is { } rb)
        {
            UnlinkCarrierOf(p);
            UnregisterFree(p);
            Village.AddToStock(rb, p.Good);
            RemovePackage(p);
        }
    }

    /// <summary>
    /// <c>NTransport::System::DiscardPackage</c> S 0064cc90: a serving package unlinks its carrier (or reservation), clears its
    /// target and reopens its need; a free package is unregistered; any other unlinks its carrier; then it is destroyed.
    /// </summary>
    public void DiscardPackage(Package p)
    {
        if (servedBy.TryGetValue(p, out var n))
        {
            UnlinkCarrierOf(p);
            ClearTarget(p);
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
