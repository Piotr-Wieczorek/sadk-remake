using Core.Game.Map;
using Core.Game.Net.Kernels;
using Core.Game.Transport;
using Core.Game.Transport.Kernels;
using Sadk.Engine;
using Sadk.Engine.Simulation;

namespace Core.Game.Net;

/// <summary>
/// The street net's part of a flag (streets-transport.md §2.2): its links in attach order, the search scratch, the six
/// package stacks, the waiting settlers and their spots, the pending orders and specialists, the harbour link.
/// </summary>
public sealed partial class Flag : INetFlag<Flag, Street>
{
    readonly List<FlagLink<Flag, Street>> links = new();

    /// <summary>
    /// +0x64: one link per attached street, in attach order (parallel links allowed).
    /// </summary>
    public IReadOnlyList<FlagLink<Flag, Street>> Links => links;

    /// <summary>
    /// +0x74: the six package stacks (§2.4) with the flag's admission ticket (+0x164, <see cref="LastServedTicket"/>); the
    /// transport puts its packages on them.
    /// </summary>
    public FlagStacks<Package> Stacks { get; private set; } = new(0);

    /// <summary>
    /// +0x138: settlers attached by a settler order of the specialist kind.
    /// </summary>
    public List<EntityId> Specialists { get; } = new();

    /// <summary>
    /// +0x150: the pending settler orders targeting the flag (order ids).
    /// </summary>
    public List<EntityId> Orders { get; } = new();

    /// <summary>
    /// +0x188: settlers queued at the flag (§3.13).
    /// </summary>
    public List<EntityId> WaitingSettlers { get; } = new();

    /// <summary>
    /// +0x19c: the occupied waiting spots (<c>FlagParking</c>).
    /// </summary>
    public List<FinePos> Parking { get; } = new();

    ulong INetFlag<Flag, Street>.Id => unchecked((ulong)Id.Value);

    ulong INetFlag<Flag, Street>.NetContinent(int netKind) => unchecked((ulong)NetContinent(netKind).Value);

    // FlagPackageStacks::Init S 0066b640, called by the flag constructor S 0066b010: every capacity from cfg_setFlagPackageLimit
    /// <summary>
    /// The street net's further parts of a new flag, made where <c>NNet::Flag::ctor</c> S 0066b010 makes them: after the ids,
    /// before the terrain is flattened (the package stacks with their capacity, <c>FlagPackageStacks::Init</c>; the overflow
    /// place the match's <see cref="IFlagOverflowRule"/> gives the owner's flags, a remake addition).
    /// [decision: closed — a step of the flag's construction]
    /// </summary>
    void InitNetParts(StreetNetSystem net) =>
        Stacks = new FlagStacks<Package>(net.FlagPackageLimit) { OverflowCapacity = net.FlagOverflow.Capacity(new FlagOverflowQuery(Owner)) };

    /// <summary>
    /// <c>NNet::Flag::AddLink</c> S 0066b400: appended.
    /// [decision: closed — one side of the street-flag link that BuildStreet and RemoveStreet set whole]
    /// </summary>
    internal void AddLink(Street street, Flag other) => links.Add(new FlagLink<Flag, Street>(other, street));

    /// <summary>
    /// <c>NNet::Flag::RemoveLink</c> S 0066abb0: the link of the street to the other flag goes (stable).
    /// [decision: closed — one side of the street-flag link that BuildStreet and RemoveStreet set whole]
    /// </summary>
    internal void RemoveLink(Street street, Flag other)
    {
        int i = links.FindIndex(l => ReferenceEquals(l.Street, street) && ReferenceEquals(l.Other, other));
        if (i >= 0) links.RemoveAt(i);
    }

    /// <summary>
    /// <c>NNet::Flag::FindLinkToFlag</c> S 0066a170: the first link to the other flag, whatever its street's usability.
    /// </summary>
    public Street? FindLinkToFlag(Flag other)
    {
        foreach (var l in links)
            if (ReferenceEquals(l.Other, other)) return l.Street;
        return null;
    }

    /// <summary>
    /// <c>NNet::Flag::FindShortestLinkToFlag</c> S 0066a1f0: of the links to the other flag (parallel streets), the street
    /// with the smallest length, the first of equals; null when none.
    /// </summary>
    public Street? FindShortestLinkToFlag(Flag other)
    {
        Street? best = null;
        int bestLength = int.MaxValue;
        foreach (var l in links)
            if (ReferenceEquals(l.Other, other) && l.Street.Length < bestLength)
            {
                best = l.Street;
                bestLength = l.Street.Length;
            }
        return best;
    }

    /// <summary>
    /// <c>NNet_Flag_HasOtherNonState3Link</c> S 00670bd0: the flag has more links than its sea-street links plus (one if the
    /// street is linked here).
    /// </summary>
    [ModApi(Since = "0.4")]
    public bool HasOtherNonSeaLink(Street street)
    {
        if (links.Count == 0) return false;
        int sea = 0;
        bool linked = false;
        foreach (var l in links)
        {
            if (l.Street.StreetKind.IsRoute) sea++;
            if (ReferenceEquals(l.Street, street)) linked = true;
        }
        return sea + (linked ? 1 : 0) < links.Count;
    }

    /// <summary>
    /// <c>Flag::GetWaterStreetBlockReason</c> S 0066a020: 1 harbour-linked, 2 the cell has no shore bit 0x8, else 0.
    /// </summary>
    public int WaterStreetBlockReason(MapSystem map) =>
        Harbour.IsValid ? 1 : map.HasBits(Cell, GridBits.Shore) ? 0 : 2;
}
