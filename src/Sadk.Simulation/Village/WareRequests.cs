using Sadk.Engine;
using Core.Game.Transport;
using Core.Game.Village.Kernels;
using Sadk.Engine.Registry;
using Sadk.Engine.Simulation;

namespace Core.Game.Village;

/// <summary>
/// One requested unit of a ware (<c>NTransport::NeedGoods</c> element <c>{goodId, packageRef}</c>, streets-transport.md §2.6):
/// its good and the package linked to it (<c>+0x08</c>). The element is not paired with one of the transport's needs: a
/// package is linked to the first empty element of its good (<c>NeedGoods::LinkPackage</c> S 0064e800) and unlinked from the
/// element that holds it (<c>NeedGoods::UnlinkPackage</c> S 0064e880), while the transport removes needs by owner and good
/// (<c>NeedSystem::RemoveUnassignedNeed</c> S 00651a30).
/// </summary>
public sealed class WareRequest
{
    /// <summary>
    /// A request for one unit of the good.
    /// </summary>
    public WareRequest(RegistryEntry good) => Good = good;

    /// <summary>
    /// The good requested.
    /// </summary>
    public RegistryEntry Good { get; }

    /// <summary>
    /// <c>+0x08</c>: the package linked to the element; none while open.
    /// </summary>
    public EntityId Package { get; internal set; } = EntityId.None;

    /// <summary>
    /// A package is linked (the element's package reference is valid).
    /// </summary>
    public bool Assigned => Package.IsValid;
}

/// <summary>
/// A building's ware requests (<c>NTransport::NeedGoods</c>, <c>Depot+0x44</c>; village-buildings.md §2.5): one element per
/// requested unit in filing order. Requests draw no ids (S 0064eb80, S 00652420, S 007756f0). Every element has a need in the
/// transport (<see cref="TransportSystem.AddRequest"/>), which serves it once a street connects a supplier; without a
/// transport system they stay unserved.
/// </summary>
[ModApi]
public sealed class WareRequests : IWareRequests
{
    readonly List<WareRequest> requests = new();
    readonly Building owner;

    internal WareRequests(Building owner) => this.owner = owner;

    internal TransportSystem? Transport { get; set; }

    /// <summary>
    /// The requests in filing order.
    /// </summary>
    public IReadOnlyList<WareRequest> All => requests;

    /// <summary>
    /// The number of requests.
    /// </summary>
    public int Count => requests.Count;

    /// <summary>
    /// <c>NeedGoods::AddRequest</c> S 0064eb80: one element for one unit, and its need (<c>NeedSystem::CreateNeed</c>
    /// S 00652420).
    /// </summary>
    public void AddRequest(RegistryEntry good)
    {
        requests.Add(new WareRequest(good));
        Transport?.AddRequest(owner, good);
    }

    /// <summary>
    /// An element read from a save (<c>NeedGoods::Load</c>): the good and the package reference; the needs are the transport's
    /// own record.
    /// </summary>
    internal void AddLoaded(RegistryEntry good, EntityId package) => requests.Add(new WareRequest(good) { Package = package });

    /// <summary>
    /// <c>NeedGoods::AddRequests(list)</c> S 0064ea00: one request per unit of every entry, in list order.
    /// </summary>
    public void AddRequests(IReadOnlyList<Sadk.Engine.Content.GoodAmount> list)
    {
        foreach (var e in list)
            if (e.Good?.Entry is { } good)
                for (int i = 0; i < e.Amount; i++) AddRequest(good);
    }

    /// <summary>
    /// The open requests (no package linked).
    /// </summary>
    public int CountOpen => requests.Count(r => !r.Assigned);

    /// <summary>
    /// <c>NeedGoods::CountRequested</c> S 0064e210: the requests for the good, assigned or not.
    /// </summary>
    public int CountRequested(RegistryEntry good)
    {
        int n = 0;
        foreach (var r in requests)
            if (ReferenceEquals(r.Good, good)) n++;
        return n;
    }

    /// <summary>
    /// The requests for the good that no package serves yet (the stock keeping's test, village-buildings.md §3.10).
    /// </summary>
    public int CountUnassigned(RegistryEntry good)
    {
        int n = 0;
        foreach (var r in requests)
            if (ReferenceEquals(r.Good, good) && !r.Assigned) n++;
        return n;
    }

    /// <summary>
    /// <c>NeedGoods::LinkPackage(package)</c> S 0064e800 (from <c>TransportLink_LinkPackageToOrder</c> S 0053c8c0): the package
    /// goes to the first element of its good without one; nothing when there is none.
    /// </summary>
    public void LinkPackage(Package p)
    {
        foreach (var r in requests)
            if (ReferenceEquals(r.Good, p.Good) && !r.Assigned)
            {
                r.Package = p.Id;
                return;
            }
    }

    /// <summary>
    /// <c>NeedGoods::UnlinkPackage(package)</c> S 0064e880 (from <c>TransportLink_UnlinkPackageFromOrder</c>): the first element
    /// that holds the package becomes open again; the element stays.
    /// </summary>
    public void UnlinkPackage(EntityId package)
    {
        foreach (var r in requests)
            if (r.Package.IsValid && r.Package == package)
            {
                r.Package = EntityId.None;
                return;
            }
    }

    /// <summary>
    /// <c>NeedGoods::CancelRequest(good)</c> S 0064e3a0: the first element of the good without a package goes with the first
    /// unserved need of the building and the good (<c>NeedSystem::RemoveUnassignedNeed</c> S 00651a30); when every element of
    /// the good has one, the <b>last</b> element of the good goes and its package is let go
    /// (<c>NeedSystem::ReleasePackageAndRemoveNeed</c> S 00651b00: a free package). False when the good is not requested.
    /// </summary>
    public bool CancelRequest(RegistryEntry good)
    {
        int index = requests.FindIndex(r => ReferenceEquals(r.Good, good) && !r.Assigned);
        if (index >= 0)
        {
            Transport?.RemoveUnassignedNeed(owner, good);
            requests.RemoveAt(index);
            return true;
        }
        index = requests.FindLastIndex(r => ReferenceEquals(r.Good, good));
        if (index < 0) return false;
        Transport?.ReleasePackageAndRemoveNeed(owner, requests[index].Package);
        requests.RemoveAt(index);
        return true;
    }

    /// <summary>
    /// <c>NeedGoods::CancelRequest</c> for the first open request of the good only (the stock keeping of a switched-off ware,
    /// S 00563f40: "a request that is not yet assigned"); false when every request of the good is served.
    /// </summary>
    public bool CancelUnassigned(RegistryEntry good)
    {
        int index = -1;                                     // a loop: a predicate capturing the good is an allocation a call
        for (int i = 0; i < requests.Count; i++)
            if (ReferenceEquals(requests[i].Good, good) && !requests[i].Assigned) { index = i; break; }
        if (index < 0) return false;
        Transport?.RemoveUnassignedNeed(owner, good);
        requests.RemoveAt(index);
        return true;
    }

    /// <summary>
    /// <c>NeedGoods::CancelAllRequestsOfGood</c> S 0064e6d0 (the soldier training's resynchronisation): every element of the
    /// good goes, from the first to the last (<see cref="RemoveAt"/>).
    /// </summary>
    public void CancelAll(RegistryEntry good)
    {
        for (int i = 0; i < requests.Count;)
            if (ReferenceEquals(requests[i].Good, good)) RemoveAt(i);
            else i++;
    }

    /// <summary>
    /// <c>NeedGoods::ClearAll</c> S 0064e5d0: every element goes, always the front one (<see cref="RemoveAt"/>).
    /// </summary>
    public void ClearAll()
    {
        while (requests.Count > 0) RemoveAt(0);
    }

    /// <summary>
    /// <c>NeedGoods::dtor</c> S 0064e900 (the depot destroyed): while elements are left, the front one: without a package
    /// <see cref="CancelRequest"/> of its good (which takes that element, the first open one of its good); with one
    /// <c>NeedSystem::ReleaseAssignedPackage</c> S 00651980 (its need open again, the element emptied through the unlink, the
    /// package a free package), so the next round cancels it.
    /// <para>
    /// The fallback for an assigned element whose package no need serves guards an unreachable state: [known] an element's
    /// package and the need's <c>servingPackage</c> are set together (<c>TransportLink_LinkPackageToOrder</c> S 0053c8c0 from
    /// <c>DispatchPackageFromBuilding</c> S 00651770 and <c>NeedSystem::Update</c> at 006522b6) and cleared together (the callers
    /// of <c>TransportLink_UnlinkPackageFromOrder</c> S 0053c8f0 find the need by its serving package first), so
    /// <c>ReleaseAssignedPackage</c> S 00651980 always frees the front element. Not read in full: the bodies of
    /// <c>DeliverPackage</c> and <c>DiscardAssignedPackage</c> beyond their unlink call sites (00651c57, 00651d82).
    /// </para>
    /// </summary>
    public void Destroy()
    {
        while (requests.Count > 0)
        {
            var front = requests[0];
            if (!front.Assigned || Transport is null || !Transport.ReleaseAssignedPackage(front.Package))
            {
                if (front.Assigned) front.Package = EntityId.None;
                CancelRequest(front.Good);
            }
        }
    }

    // one element of ClearAll / CancelAllRequestsOfGood: with a package NeedSystem::ReleasePackageAndRemoveNeed S 00651b00, else
    // NeedSystem::RemoveUnassignedNeed S 00651a30; then the element erased
    // [decision: closed — a step of the list's removals (Remove, RemoveAllOf, ClearAll), which keep the original's order]
    void RemoveAt(int index)
    {
        var r = requests[index];
        if (r.Assigned) Transport?.ReleasePackageAndRemoveNeed(owner, r.Package);
        else Transport?.RemoveUnassignedNeed(owner, r.Good);
        requests.RemoveAt(index);
    }

    /// <summary>
    /// The goods of the requests in filing order.
    /// </summary>
    public IEnumerable<RegistryEntry> Goods => requests.Select(r => r.Good);
}
