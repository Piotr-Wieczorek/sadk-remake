using Core.Game.Logic;
using Sadk.Engine.Content;
using Sadk.Engine.Simulation;

namespace Core.Game.Transport;

/// <remarks>
/// <para>
/// The package's serialisation (streets-transport.md §7), in one place: the save record, the load and the checksum part, in
/// the same field order.
/// </para>
/// </remarks>
public sealed partial class Package
{
    /// <summary>
    /// <c>NTransport::Package::Store</c> S 00651530 (streets-transport.md §7): the tag <c>Transport Package</c> v0; the
    /// <c>Unique</c>; the i32 good id; <c>TransportMovement::Store</c> S 0064f060 (tag <c>Transport Movement</c> v0: the bools
    /// <c>hasTarget</c> and <c>hasNextWaypoint</c>, the carrier and flag references, the next waypoint's cell, the bool
    /// <c>placedOnFlag</c>, the i32 <c>revalidateCount</c>, the cache's hop and cell, its net continent, the ship reference);
    /// <c>TransportTarget::Store</c> S 0064ee00 (tag <c>Transport Target</c> v0: the building and ship references); the i32
    /// ticket and blocked count.
    /// </summary>
    internal void Save(SaveWriter w)
    {
        w.Section("Transport Package", 0);
        w.Unique(Id);
        w.Entry(Good);
        w.Section("Transport Movement", 0);
        w.Bool(HasTarget);
        w.Bool(HasNextWaypoint);
        w.Unique(Carrier);
        w.Unique(Flag);
        w.Cell(NextWaypoint);
        w.Bool(PlacedOnFlag);
        w.Int32(RevalidateCount);
        w.Cell(CachedHop);
        w.Cell(CachedFrom);
        w.Unique(CachedFromNet);
        w.Unique(CargoShip);
        w.Section("Transport Target", 0);
        w.Unique(TargetBuilding?.Id ?? EntityId.None);
        w.Unique(TargetShip);
        w.Int32(Ticket);
        w.Int32(BlockedCount);
    }

    /// <summary>
    /// <c>NTransport::Package::Load</c> S 006515a0 for the owner the package list names: a package with the stored id and
    /// fields; the flag and the target building come back as ids (<see cref="LoadedFlag"/>, <see cref="LoadedTargetBuilding"/>)
    /// for the transport's relink.
    /// </summary>
    internal static Package Load(SaveReader r, TransportSystem transport, int owner)
    {
        r.Section("Transport Package", 0);
        var id = r.Unique();
        var good = r.Entry(BaseKinds.Good) ?? throw r.Fail($"package {id} without a good");
        var p = new Package(transport, owner, good) { Id = id };
        r.Section("Transport Movement", 0);
        p.HasTarget = r.Bool();
        p.HasNextWaypoint = r.Bool();
        p.Carrier = r.Unique();
        p.LoadedFlag = r.Unique();
        p.NextWaypoint = r.Cell();
        p.PlacedOnFlag = r.Bool();
        p.RevalidateCount = r.Int32();
        p.CachedHop = r.Cell();
        p.CachedFrom = r.Cell();
        p.CachedFromNet = r.Unique();
        p.CargoShip = r.Unique();
        r.Section("Transport Target", 0);
        p.LoadedTargetBuilding = r.Unique();
        p.TargetShip = r.Unique();
        p.Ticket = r.Int32();
        p.BlockedCount = r.Int32();
        return p;
    }

    /// <summary>
    /// <c>NTransport::Package::Store</c> S 00651530 in the checksum, after the owner (the section tags left out): id, good, the
    /// movement (S 0064f060: <c>hasTarget</c>, <c>hasNextWaypoint</c>, carrier, flag, next waypoint, <c>placedOnFlag</c>,
    /// <c>revalidateCount</c>, the cache's hop, cell and net continent, ship), the target (S 0064ee00: building, ship), ticket
    /// and blocked count. The fields and order of <see cref="Save"/>; the package holds no state beyond them.
    /// </summary>
    internal void WriteChecksum(ChecksumWriter w)
    {
        w.Int64(Id.Value);
        GoodOrder.WriteId(w, Good);
        w.Bool(HasTarget);
        w.Bool(HasNextWaypoint);
        w.Int64(Carrier.Value);
        w.Int64(Flag.Value);
        w.Int32(NextWaypoint.X);
        w.Int32(NextWaypoint.Y);
        w.Bool(PlacedOnFlag);
        w.Int32(RevalidateCount);
        w.Int32(CachedHop.X);
        w.Int32(CachedHop.Y);
        w.Int32(CachedFrom.X);
        w.Int32(CachedFrom.Y);
        w.Int64(CachedFromNet.Value);
        w.Int64(CargoShip.Value);
        w.Int64(TargetBuilding?.Id.Value ?? EntityId.None.Value);
        w.Int64(TargetShip.Value);
        w.Int32(Ticket);
        w.Int32(BlockedCount);
    }

    /// <summary>
    /// The flag reference read by <see cref="Load"/>, until the relink.
    /// </summary>
    internal EntityId LoadedFlag { get; set; } = EntityId.None;

    /// <summary>
    /// The target building reference read by <see cref="Load"/>, until the relink.
    /// </summary>
    internal EntityId LoadedTargetBuilding { get; set; } = EntityId.None;
}
