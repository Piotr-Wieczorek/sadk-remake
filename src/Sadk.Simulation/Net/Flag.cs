using Core.Game.Entities;
using Sadk.Engine.Simulation;

namespace Core.Game.Net;

/// <summary>
/// A flag of the street net (<c>NNet::Flag</c>, 0x1b8 bytes, streets-transport.md §2.2): its owner and cell, its id and the ids
/// of its two net continents (kind 0 goods, kind 1 walking), the building whose entrance flag it is and the harbour it serves.
/// The street net's other parts (links, package stacks, specialists, orders, waiting settlers, parking) are further parts of
/// this partial class. It is drawn at its cell's sample vertex.
/// </summary>
public sealed partial class Flag : MapEntity, IFlagView
{
    readonly EntityId[] netContinents = { EntityId.None, EntityId.None };

    public override EntityKind Kind => EntityKind.Flag;

    /// <summary>
    /// +0x08: the building whose entrance flag this is, or none.
    /// </summary>
    public EntityId Building { get; internal set; } = EntityId.None;

    /// <summary>
    /// +0x168: the harbour this flag serves (<c>NavyLink_LinkHarborBuilding</c>), or none.
    /// </summary>
    public EntityId Harbour { get; internal set; } = EntityId.None;

    /// <summary>
    /// +0x60: the scratch mark of the flood fill and the path search: 0 from the constructor, −1 not visited, else a distance.
    /// </summary>
    public int SearchMark { get; set; }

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
    public void SetNetContinent(int kind, EntityId id) => netContinents[kind] = id;

    /// <summary>
    /// The street net's further parts of a new flag, made where <c>NNet::Flag::ctor</c> S 0066b010 makes them: after the ids,
    /// before the terrain is flattened (the package stacks with their capacity, <c>FlagPackageStacks::Init</c>).
    /// </summary>
    partial void InitNetParts(StreetNetSystem net);

    internal void Created(StreetNetSystem net) => InitNetParts(net);
}
