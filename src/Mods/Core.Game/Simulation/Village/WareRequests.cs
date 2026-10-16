using Core.Game.Village.Kernels;
using Sadk.Engine.Registry;
using Sadk.Engine.Simulation;

namespace Core.Game;

/// <summary>
/// One requested unit of a ware (<c>NTransport::NeedGoods</c> element <c>{goodId, packageRef}</c>, streets-transport.md §2.6):
/// its good and the package on its way to serve it, none while it is open. The transport sets <see cref="Package"/>.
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
    /// The package serving the request (<c>+0x04</c>, mirrored by the need's <c>servingPackage</c>); none while open.
    /// </summary>
    public EntityId Package { get; set; } = EntityId.None;

    /// <summary>
    /// A package is on its way.
    /// </summary>
    public bool Assigned => Package.IsValid;
}

/// <summary>
/// A building's open ware requests (<c>NTransport::NeedGoods</c>, <c>Depot+0x44</c>; village-buildings.md §2.5): one element per
/// requested unit in filing order. Requests draw no ids (S 0064eb80, S 00652420, S 007756f0). The transport makes and removes
/// the needs behind them (<see cref="IVillageTransport"/>); without a transport they stay, as the original's requests stay
/// unserved while no street reaches the building.
/// </summary>
public sealed class WareRequests : IWareRequests
{
    readonly List<WareRequest> requests = new();
    readonly Building owner;

    internal WareRequests(Building owner) => this.owner = owner;

    internal IVillageTransport? Transport { get; set; }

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
        Transport?.RequestAdded(owner, r);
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
        Transport?.RequestRemoved(owner, r);
    }

    /// <summary>
    /// The goods of the requests in filing order.
    /// </summary>
    public IEnumerable<RegistryEntry> Goods => requests.Select(r => r.Good);
}
