using Core.Game.Village.Kernels;
using Sadk.Engine.Registry;
using Sadk.Engine.Simulation;

namespace Core.Game;

/// <summary>
/// One requested unit of a ware (<c>NTransport::NeedGoods</c> element <c>{goodId, packageRef}</c>, streets-transport.md §2.6):
/// its good and the transport's need behind it, whose serving package is the element's package reference.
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
    /// The transport's need for this unit (<c>NeedSystem::CreateNeed</c> S 00652420); null without a transport.
    /// </summary>
    public NeedGood? Need { get; internal set; }

    /// <summary>
    /// The package serving the request (<c>+0x04</c>, the need's <c>servingPackage</c>); none while open.
    /// </summary>
    public EntityId Package => Need?.Serving?.Id ?? EntityId.None;

    /// <summary>
    /// A package is on its way.
    /// </summary>
    public bool Assigned => Need?.Serving is not null;
}

/// <summary>
/// A building's open ware requests (<c>NTransport::NeedGoods</c>, <c>Depot+0x44</c>; village-buildings.md §2.5): one element per
/// requested unit in filing order. Requests draw no ids (S 0064eb80, S 00652420, S 007756f0). Each element has its need in the
/// transport (<see cref="TransportSystem.AddRequest"/>, <see cref="TransportSystem.RemoveRequest"/>), which serves it once a
/// street connects a supplier; without a transport system they stay unserved.
/// </summary>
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
    /// <c>NeedGoods::AddRequest</c> S 0064eb80: one request for one unit.
    /// </summary>
    public void AddRequest(RegistryEntry good)
    {
        var r = new WareRequest(good);
        requests.Add(r);
        if (Transport is { } t) r.Need = t.AddRequest(owner, good, r);
    }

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
    /// The open requests (no package assigned) in filing order.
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
    /// <c>NeedGoods::CancelRequest(good)</c> S 0064e3a0: the first open request for the good goes; when every one is served,
    /// the <b>last</b> one with a package (its package becomes a free package). False when there is none.
    /// </summary>
    public bool CancelRequest(RegistryEntry good)
    {
        int index = requests.FindIndex(r => ReferenceEquals(r.Good, good) && !r.Assigned);
        if (index < 0) index = requests.FindLastIndex(r => ReferenceEquals(r.Good, good));
        if (index < 0) return false;
        Remove(index);
        return true;
    }

    /// <summary>
    /// <c>NeedGoods::CancelRequest</c> for the first open request of the good only (the stock keeping of a switched-off ware,
    /// S 00563f40: "a request that is not yet assigned"); false when every request of the good is served.
    /// </summary>
    public bool CancelUnassigned(RegistryEntry good)
    {
        int index = requests.FindIndex(r => ReferenceEquals(r.Good, good) && !r.Assigned);
        if (index < 0) return false;
        Remove(index);
        return true;
    }

    /// <summary>
    /// <c>NeedGoods::CancelAllRequestsOfGood</c> S 0064e6d0 (the soldier training's resynchronisation): every request for the
    /// good goes, served or not, from the first to the last (a served one releases its package).
    /// </summary>
    public void CancelAll(RegistryEntry good)
    {
        for (int i = 0; i < requests.Count;)
            if (ReferenceEquals(requests[i].Good, good)) Remove(i);
            else i++;
    }

    /// <summary>
    /// <c>NeedGoods::ClearAll</c>: every request goes, the last first.
    /// </summary>
    public void ClearAll()
    {
        for (int i = requests.Count - 1; i >= 0; i--) Remove(i);
    }

    void Remove(int index)
    {
        var r = requests[index];
        requests.RemoveAt(index);
        if (r.Need is { } n) Transport?.RemoveRequest(n);
    }

    /// <summary>
    /// The goods of the requests in filing order.
    /// </summary>
    public IEnumerable<RegistryEntry> Goods => requests.Select(r => r.Good);
}
