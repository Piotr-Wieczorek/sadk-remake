using Sadk.Engine;
using Core.Game.Entities;
using Core.Game.Net.Kernels;
using Sadk.Engine.Simulation;

namespace Core.Game.Net;

/// <summary>
/// A street (<c>NNet::Street</c>, 0x108 bytes, streets-transport.md §2.3): an edge of a player's street graph, the cell path
/// from its start flag's cell to its end flag's, its carriers, its length and its traffic. A street under construction (the
/// planner's) is a registered street without flag references. Its entity cell is its middle cell.
/// </summary>
[ModApi]
public sealed partial class Street : MapEntity, INetStreet, IStreetView
{
    readonly StreetNetSystem net;
    readonly List<MapPos> path = new();

    internal Street(StreetNetSystem net, int owner, StreetType type)
    {
        this.net = net;
        Owner = owner;
        Traffic.Type = type;
        Cell = MapPos.None;
    }

    public override EntityKind Kind => EntityKind.Street;

    /// <summary>
    /// +0x18: every cell from the start flag's cell to the end flag's, both included.
    /// </summary>
    public IReadOnlyList<MapPos> Path => path;

    internal List<MapPos> PathList => path;

    /// <summary>
    /// +0x28: <c>path[size / 2]</c>, the carrier's working position.
    /// </summary>
    public MapPos Mid => Cell;

    /// <summary>
    /// +0x30: <c>usable[netKind]</c>; kind 0 when a carrier slot is valid or the street is a sea street, kind 1 always. A
    /// cache (P14) of the carrier links (<see cref="StreetNetSystem.LinkCarrier"/>, <see cref="StreetNetSystem.UnlinkCarrier"/>),
    /// read with <see cref="IsUsable"/>; whether a search may use a link is <c>net.routing</c>'s.
    /// </summary>
    internal readonly bool[] Usable = new bool[2];

    /// <summary>
    /// +0x38 / +0x58: the flags at <c>path[0]</c> and at the last cell; null until attached. A link (P14): set with the
    /// flags' links by <see cref="StreetNetSystem.BuildStreet"/>, a split (<see cref="StreetNetSystem.PlaceFlag"/>) and the
    /// removals, which keep both sides; readable.
    /// </summary>
    public Flag? Start { get; internal set; }

    /// <summary>
    /// +0x58: the flag at the last cell (<see cref="Start"/>).
    /// </summary>
    public Flag? End { get; internal set; }

    /// <summary>
    /// +0x78: the first carrier. A link (P14) of <see cref="StreetNetSystem.LinkCarrier"/> (slot 1) and
    /// <see cref="StreetNetSystem.UnlinkCarrier"/>; readable.
    /// </summary>
    public EntityId Carrier { get; internal set; } = EntityId.None;

    /// <summary>
    /// +0x98: the second carrier (pack animal or second helper of an upgraded street). A link (P14) of
    /// <see cref="StreetNetSystem.LinkCarrier"/> (slot 2) and <see cref="StreetNetSystem.UnlinkCarrier"/>; readable.
    /// </summary>
    public EntityId SecondCarrier { get; internal set; } = EntityId.None;

    /// <summary>
    /// +0xb8: the pending settler orders for a carrier of this street (order ids of the village's order system).
    /// </summary>
    public List<EntityId> Orders { get; } = new();

    /// <summary>
    /// +0xd4: the edge weight (<see cref="StreetLength"/>). A cache (P14) of the path and the ground, measured by
    /// <see cref="StreetNetSystem.UpdateLength"/> and saved with the street.
    /// </summary>
    public int Length { get; internal set; }

    /// <summary>
    /// +0xd8..+0xe4: the measuring period and the type (<see cref="StreetTraffic"/>).
    /// </summary>
    public StreetTraffic Traffic { get; } = new();

    public StreetType StreetType => Traffic.Type;

    /// <summary>
    /// The kind of the street's type (<see cref="StreetNetSystem.StreetKinds"/>), whose flags say what the street is.
    /// </summary>
    [ModApi(Since = "0.4")]
    public StreetKind StreetKind => net.StreetKinds.Of(Traffic.Type);

    /// <summary>
    /// +0xe8: the ship route of a sea street. A link (P14) of the navy's sea routes; readable.
    /// </summary>
    public EntityId ShipRoute { get; internal set; } = EntityId.None;

    /// <summary>
    /// Both flag references are valid (S 00665ef0, S 006695a0).
    /// </summary>
    public bool Attached => Start is not null && End is not null;

    public EntityId StartFlag => Start?.Id ?? EntityId.None;
    public EntityId EndFlag => End?.Id ?? EntityId.None;

    /// <summary>
    /// <c>usable[netKind]</c> (+0x30): a carrier serves the street or it needs none (net kind 0, goods), always (kind 1,
    /// walking).
    /// </summary>
    public bool IsUsable(int netKind) => Usable[netKind];

    ulong INetStreet.Id => unchecked((ulong)Id.Value);

    /// <summary>
    /// A carrier slot holds a carrier with free hands (<c>GetLinkCost</c> S 0066b9e0: first slot, then second).
    /// </summary>
    public bool HasCarrierWithFreeHands =>
        (Carrier.IsValid && !net.IsCarryingPackage(Carrier)) || (SecondCarrier.IsValid && !net.IsCarryingPackage(SecondCarrier));

    /// <summary>
    /// The cell is one of the street's path cells (<c>Path.Contains</c>), searched in the path's memory without an
    /// enumerator or a comparer object. The street layer of the map does not answer it alone: it leaves out the end cells,
    /// sea streets and a cell another street wrote.
    /// </summary>
    public bool ContainsCell(MapPos cell) => System.Runtime.InteropServices.CollectionsMarshal.AsSpan(path).Contains(cell);

    /// <summary>
    /// <c>Street::GetLastPathCell</c>.
    /// </summary>
    public MapPos LastCell => path[^1];

    internal void SetMid()
    {
        Cell = path[path.Count / 2];
        FinePos = Cell.SampleVertex;
    }

    /// <summary>
    /// The "street added" event (<see cref="StreetAdded"/>).
    /// </summary>
    public override EntityAdded Added(AddReason reason) =>
        new StreetAdded(Id, Owner, Cell, FinePos, reason, path.ToArray(), StreetType, StartFlag, EndFlag);

    public override string ToString() => $"street {Id} of {Owner}, {StreetType}, {path.Count} cells from {(path.Count > 0 ? path[0] : MapPos.None)}";
}
