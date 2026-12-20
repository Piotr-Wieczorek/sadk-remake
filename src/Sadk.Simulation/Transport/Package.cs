using Sadk.Engine;
using Core.Game.Entities;
using Core.Game.Navy;
using Core.Game.Net;
using Core.Game.Transport.Kernels;
using Core.Game.Village;
using Sadk.Engine.Registry;
using Sadk.Engine.Simulation;

namespace Core.Game.Transport;

/// <summary>
/// A package (<c>NTransport::Package</c>, 0x108 bytes, streets-transport.md §2.5): one unit of a good outside a building's
/// stock, lying on a flag, in a settler's hands or in cargo. It holds its movement (<c>TransportMovement</c>, +0x20: the
/// flag it is registered on, the settler that carries or has claimed it, the next waypoint and the next-hop cache) and its
/// target (<c>TransportTarget</c>, +0xb8: the building or the ship it goes to), and the two counters of a full flag.
/// <para>
/// Its state by role (mod-surface.md P14): a mod reads every member and sets them through the transport's operations, which
/// set both sides of a link and raise the original's events.
/// </para>
/// <list type="table">
/// <listheader><term>Member</term><description>Role, the operation that sets it</description></listheader>
/// <item><term><see cref="Good"/></term><description>identity</description></item>
/// <item><term><see cref="FlagRef"/>, <see cref="PlacedOnFlag"/></term><description>link to a flag: <see cref="TransportSystem.AttachToFlag"/>, <see cref="TransportSystem.DetachFromFlag"/>, <see cref="TransportSystem.OnPlacedOnFlag"/></description></item>
/// <item><term><see cref="Carrier"/></term><description>link to a settler: <see cref="TransportSystem.LinkCarried"/>, <see cref="TransportSystem.UnlinkCarried"/>, <see cref="TransportSystem.LinkReserved"/>, <see cref="TransportSystem.UnlinkReserved"/></description></item>
/// <item><term><see cref="CargoShip"/></term><description>link to a ship's cargo: the navy's <see cref="ShipCargo"/></description></item>
/// <item><term><see cref="HasTarget"/>, <see cref="TargetBuilding"/>, <see cref="TargetShip"/></term><description>link to a need or a return building: <see cref="TransportSystem.AssignToNeed"/>, <see cref="TransportSystem.ReleaseAssignedPackage"/>, the free packages' return search</description></item>
/// <item><term><see cref="NextWaypoint"/>, <see cref="HasNextWaypoint"/></term><description>transition of the route: <see cref="TransportSystem.SetNextWaypoint"/>, <see cref="TransportSystem.SetNextHop"/></description></item>
/// <item><term><see cref="CachedHop"/>, <see cref="CachedFrom"/>, <see cref="CachedFromNet"/></term><description>the original's next-hop cache, saved and hashed: <see cref="TransportSystem.ComputeNextHop"/></description></item>
/// <item><term><see cref="RevalidateCount"/></term><description>counter of the 3-tick revalidation (the route searched again at <see cref="TransportSystem.RevalidationLimit"/>)</description></item>
/// <item><term><see cref="Ticket"/>, <see cref="BlockedCount"/></term><description>free state of a full flag's admission: public setters (<c>transport.flagAdmission</c>)</description></item>
/// </list>
/// </summary>
[ModApi]
public sealed partial class Package : MapEntity, IFlagPackage, IPackageView, IPackageCargoView
{
    readonly TransportSystem transport;

    internal Package(TransportSystem transport, int owner, RegistryEntry good)
    {
        this.transport = transport;
        Owner = owner;
        Good = good;
        Type = good;
        TypeId = good.Id;
    }

    public override EntityKind Kind => EntityKind.Package;

    /// <summary>
    /// +0x18: the good.
    /// </summary>
    public RegistryEntry Good { get; }

    // ── TransportMovement (+0x20) ──────────────────────────────────────────────────────────────────────────────────

    /// <summary>
    /// +0x24: a delivery target is set.
    /// </summary>
    public bool HasTarget { get; internal set; }

    /// <summary>
    /// +0x25: <see cref="NextWaypoint"/> is a valid next-hop flag cell.
    /// </summary>
    public bool HasNextWaypoint { get; internal set; }

    /// <summary>
    /// +0x28: the settler that carries the package or has claimed it on a flag (also an exchange reservation). A source of the
    /// holder the presentation draws: a change marks the package (<see cref="TransportSystem.MarkRenderInputs"/>).
    /// </summary>
    public EntityId Carrier
    {
        get => carrier;
        internal set
        {
            if (carrier == value) return;
            carrier = value;
            transport.MarkRenderInputs(this);
        }
    }

    EntityId carrier = EntityId.None;

    /// <summary>
    /// +0x48: the flag the package is registered on; its id stays after the flag is gone (a stack-less package, §3.9).
    /// </summary>
    public Flag? FlagRef { get; internal set; }

    /// <summary>
    /// +0x48 as an id: the flag reference's id, none when unset.
    /// </summary>
    public EntityId Flag => FlagRef?.Id ?? EntityId.None;

    /// <summary>
    /// +0x68: the cell of the next flag on the route, (−1, −1) for none.
    /// </summary>
    public MapPos NextWaypoint { get; internal set; } = MapPos.None;

    /// <summary>
    /// +0x70: lying on a flag; false in a hand or in cargo. A change marks the package as <see cref="Carrier"/> does.
    /// </summary>
    public bool PlacedOnFlag
    {
        get => placedOnFlag;
        internal set
        {
            if (placedOnFlag == value) return;
            placedOnFlag = value;
            transport.MarkRenderInputs(this);
        }
    }

    bool placedOnFlag;

    /// <summary>
    /// +0x74: successful revalidations in a row (§3.6); the route is searched again at 200.
    /// </summary>
    public int RevalidateCount { get; internal set; }

    /// <summary>
    /// +0x78..+0x94: the one-entry next-hop cache (<c>ComputeNextHop</c> S 0064f3a0): the hop, the cell it was asked from and
    /// the kind-0 net continent of the flag there.
    /// </summary>
    public MapPos CachedHop { get; internal set; } = MapPos.None;

    /// <inheritdoc cref="CachedHop"/>
    public MapPos CachedFrom { get; internal set; } = MapPos.None;

    /// <inheritdoc cref="CachedHop"/>
    public EntityId CachedFromNet { get; internal set; } = EntityId.None;

    /// <summary>
    /// +0x98: the ship whose cargo holds the package (<see cref="ShipCargo"/>); none otherwise. A change marks the package as
    /// <see cref="Carrier"/> does.
    /// </summary>
    public EntityId CargoShip
    {
        get => cargoShip;
        internal set
        {
            if (cargoShip == value) return;
            cargoShip = value;
            transport.MarkRenderInputs(this);
        }
    }

    EntityId cargoShip = EntityId.None;

    // ── TransportTarget (+0xb8) ────────────────────────────────────────────────────────────────────────────────────

    /// <summary>
    /// +0xc0: the building the package goes to (a need's or a return building).
    /// </summary>
    public Building? TargetBuilding { get; internal set; }

    /// <summary>
    /// +0xe0: the ship the package goes to (a ship's need).
    /// </summary>
    public EntityId TargetShip { get; internal set; } = EntityId.None;

    /// <summary>
    /// <c>ai::transport::TransportTarget::HasTarget</c> S 005b7b40: the building or the ship reference is valid.
    /// </summary>
    public bool HasTargetReference => TargetBuilding is not null || TargetShip.IsValid;

    /// <summary>
    /// +0x100: the waiting priority at a full flag.
    /// </summary>
    public int Ticket { get; set; }

    /// <summary>
    /// +0x104: failed put-down attempts.
    /// </summary>
    public int BlockedCount { get; set; }

    EntityId IPackageView.TargetBuilding => TargetBuilding?.Id ?? EntityId.None;

    /// <summary>
    /// The holder announced last (<see cref="TransportSystem.AnnounceRenderInputs"/>), to announce only what changed:
    /// presentation bookkeeping, neither saved nor hashed, so a loaded package announces its own again.
    /// </summary>
    internal PackageHolder AnnouncedHolder { get; set; } = PackageHolder.None;

    /// <summary>
    /// The package waits in the transport's marked list for the next announcement (<see cref="TransportSystem.MarkRenderInputs"/>):
    /// bookkeeping as <see cref="AnnouncedHolder"/>.
    /// </summary>
    internal bool RenderMarked { get; set; }

    public override EntityAdded Added(AddReason reason)
    {
        // the presentation makes the package's item again with its added event: its holder is announced anew
        AnnouncedHolder = PackageHolder.None;
        transport.MarkRenderInputs(this);
        return base.Added(reason);
    }

    /// <summary>
    /// The package's cell for the views: its flag's, else its carrier's.
    /// </summary>
    internal void RefreshCell()
    {
        if (FlagRef is { } f)
        {
            Cell = f.Cell;
            FinePos = f.FinePos;
        }
        else if (transport.SettlerOf(Carrier) is { } s)
        {
            Cell = s.Cell;
            FinePos = s.FinePos;
        }
    }

    public override string ToString() => $"package {Id} ({Good.Key}) of {Owner}{(FlagRef is { } f ? $" on {f.Cell}" : "")}{(Carrier.IsValid ? $" by {Carrier}" : "")}";
}

/// <summary>
/// One requested unit (<c>NTransport::NeedGood</c>, 0x70 bytes, streets-transport.md §2.6): the building or ship that asked,
/// the good, the stamp (the tick of creation, later of the last selection) and the package on its way (none while open). The
/// category is kept as it was when the need entered the open index (<see cref="NeedIndex{TNeed}"/>). A view for mods
/// (<see cref="IGoodsOrders"/>): the transport changes it.
/// </summary>
[ModApi(Since = "0.4")]
public sealed class NeedGood
{
    internal NeedGood(Building? building, EntityId ship, RegistryEntry good, int stamp)
    {
        Building = building;
        Ship = ship;
        Good = good;
        Stamp = stamp;
    }

    /// <summary>
    /// +0x08: the building that needs the good; null for a ship's need.
    /// </summary>
    public Building? Building { get; internal set; }

    /// <summary>
    /// +0x28: the ship that needs the good (the navy's), none for a building's.
    /// </summary>
    public EntityId Ship { get; }

    /// <summary>
    /// +0x48: the good.
    /// </summary>
    public RegistryEntry Good { get; }

    /// <summary>
    /// +0x4c: the tick of creation, then of the last selection by the dispatcher.
    /// </summary>
    public int Stamp { get; internal set; }

    /// <summary>
    /// +0x50: the package on its way, null while the need is open.
    /// </summary>
    public Package? Serving { get; internal set; }

    /// <summary>
    /// The category the need was entered into the open index with; −1 while it is not in the index.
    /// </summary>
    public int IndexedCategory { get; internal set; } = -1;

    public override string ToString() => $"need of {Building?.Id.ToString() ?? Ship.ToString()} for {Good.Key}, stamp {Stamp}{(Serving is { } p ? $", served by {p.Id}" : "")}";
}

/// <summary>
/// A free package (<c>PackageNeedTarget</c>, 0x48 bytes): the package and the building it is being returned to (none until
/// assigned).
/// </summary>
public sealed class FreePackage
{
    internal FreePackage(Package package) => Package = package;

    /// <summary>
    /// +0x08: the package.
    /// </summary>
    public Package Package { get; }

    /// <summary>
    /// +0x28: the storehouse the package is being returned to, null until assigned.
    /// </summary>
    public Building? ReturnBuilding { get; internal set; }
}
