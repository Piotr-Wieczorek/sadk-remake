using Sadk.Engine;
using Core.Game.Entities;
using Sadk.Engine.Simulation;
using Core.Game.Net.Kernels;

namespace Core.Game.Net;

/// <summary>
/// A flag of the street net (<c>NNet::Flag</c>, 0x1b8 bytes, streets-transport.md §2.2): its owner and cell, its id and the ids
/// of its two net continents (kind 0 goods, kind 1 walking), the building whose entrance flag it is and the harbour it serves.
/// The street net's other parts (links, package stacks, specialists, orders, waiting settlers, parking) are further parts of
/// this partial class. It is drawn at its cell's sample vertex.
/// </summary>
[ModApi]
public sealed partial class Flag : MapEntity, IFlagView
{
    readonly EntityId[] netContinents = { EntityId.None, EntityId.None };

    public override EntityKind Kind => EntityKind.Flag;

    /// <summary>
    /// +0x08: the building whose entrance flag this is, or none. A link (mod-surface.md P14): set by the building's
    /// placement and cleared by its removal and the flag's (<c>VillageSystem</c>, <see cref="StreetNetSystem.RemoveFlag"/>),
    /// which keep both sides; readable.
    /// </summary>
    public EntityId Building { get; internal set; } = EntityId.None;

    /// <summary>
    /// +0x168: the harbour this flag serves (<c>NavyLink_LinkHarborBuilding</c>), or none. A link (P14) of the navy's harbour
    /// operations; readable.
    /// </summary>
    public EntityId Harbour { get; internal set; } = EntityId.None;

    int searchMark;
    long searchStamp;
    FlagSearchStamps? stamps;

    /// <summary>
    /// +0x60: the scratch mark of the flood fill and the path search: 0 from the constructor, −1 not visited, else a distance.
    /// Kept with its owner's stamp (<see cref="FlagSearchStamps"/>): after a reset of the owner's marks it reads −1 until it is
    /// written again; a flag outside a net keeps the plain value.
    /// <para>
    /// Neither saved (as in the original) nor in the state hash: every reader resets the marks of the owner before it reads
    /// (<c>StreetPathFinder::Search</c> S 0066cd20 and the shared search of many targets, the continent flood fill of
    /// <c>RecomputeFlagContinent</c> S 00667a30, the computer players' finder), the route, the path cost and the next hop are
    /// read right after their own search, a search reads only flags of the start's owner (a link joins two flags of the
    /// street's owner, S 006662f0, and a flag never changes its owner), and no finder is saved. So no result depends on
    /// what an earlier search left.
    /// </para>
    /// </summary>
    public int SearchMark
    {
        get => stamps is null || searchStamp == stamps.Of(Owner) ? searchMark : -1;
        set
        {
            searchMark = value;
            if (stamps is null) return;
            searchStamp = stamps.Of(Owner);
            stamps.Changed();
        }
    }

    /// <summary>
    /// +0x164: the admission ticket of the hand-over protocol last served, −1 none (streets-transport.md §3.9); kept by the
    /// package stacks (<see cref="Transport.Kernels.FlagStacks{TPackage}.LastServedTicket"/>), whose attach and detach reset it.
    /// </summary>
    public int LastServedTicket
    {
        get => Stacks.LastServedTicket;
        set => Stacks.LastServedTicket = value;
    }

    /// <summary>
    /// +0x40: the id of the connected component of the net kind (0 goods, 1 walking) the flag belongs to; two flags are
    /// connected for a kind iff these are equal (streets-transport.md §3.5).
    /// </summary>
    public EntityId NetContinent(int kind) => netContinents[kind];

    /// <summary>
    /// Sets a net continent id (<c>RecomputeFlagContinent</c> S 00667a30).
    /// </summary>
    public void SetNetContinent(int kind, EntityId id)
    {
        netContinents[kind] = id;
        stamps?.Changed();
    }

    internal void Created(StreetNetSystem net)
    {
        InitNetParts(net);
        // the mark the flag has (the constructor's 0) counts under its owner's current stamp
        stamps = net.SearchStamps;
        searchStamp = stamps.Of(Owner);
    }
}
