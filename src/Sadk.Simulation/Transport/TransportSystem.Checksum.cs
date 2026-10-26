using Core.Game.Logic;
using Core.Game.Transport.Kernels;
using Sadk.Engine.Simulation;

namespace Core.Game.Transport;

/// <summary>
/// The transport's part of the checksum (streets-transport.md §7, §8): <c>NTransport::System::Store</c> S 0064cdd0 without the
/// section tags, which add nothing to the checksum stream.
/// </summary>
public sealed partial class TransportSystem
{
    static void Cell(ChecksumWriter w, MapPos c)
    {
        w.Int32(c.X);
        w.Int32(c.Y);
    }

    /// <summary>
    /// The byte <c>initialised</c>, then the three parts in member order: <c>PackageSystem::Store</c> S 0064f640 (its byte, the
    /// count, per package in creation order the owner and <c>Package::Store</c> S 00651530: id, good, the movement S 0064f060 —
    /// <c>hasTarget</c>, <c>hasNextWaypoint</c>, carrier, flag, next waypoint, <c>placedOnFlag</c>, <c>revalidateCount</c>, the
    /// cache's hop, cell and net continent, ship — the target S 0064ee00 — building, ship — ticket and blocked count);
    /// <c>PackageNeedSystem::Store</c> S 00650080 (its byte, the count, per free package the package and the return building);
    /// <c>NeedSystem::Store</c> S 00651840 (its byte, the count, per need in creation order the serving package and
    /// <c>NLogic::Need::Store</c> S 00775740: building, ship, good, stamp).
    /// </summary>
    public override void WriteChecksum(ChecksumWriter w)
    {
        w.Bool(Initialised);
        w.Bool(Initialised);
        w.UInt32((uint)packages.Count);
        foreach (var p in packages)
        {
            w.Int32(p.Owner);
            w.Int64(p.Id.Value);
            GoodOrder.WriteId(w, p.Good);
            w.Bool(p.HasTarget);
            w.Bool(p.HasNextWaypoint);
            w.Int64(p.Carrier.Value);
            w.Int64(p.Flag.Value);
            Cell(w, p.NextWaypoint);
            w.Bool(p.PlacedOnFlag);
            w.Int32(p.RevalidateCount);
            Cell(w, p.CachedHop);
            Cell(w, p.CachedFrom);
            w.Int64(p.CachedFromNet.Value);
            w.Int64(p.CargoShip.Value);
            w.Int64(p.TargetBuilding?.Id.Value ?? EntityId.None.Value);
            w.Int64(p.TargetShip.Value);
            w.Int32(p.Ticket);
            w.Int32(p.BlockedCount);
        }
        w.Bool(Initialised);
        w.UInt32((uint)free.Count);
        foreach (var e in free)
        {
            w.Int64(e.Package.Id.Value);
            w.Int64(e.ReturnBuilding?.Id.Value ?? EntityId.None.Value);
        }
        w.Bool(Initialised);
        w.UInt32((uint)needs.Count);
        foreach (var n in needs)
        {
            w.Int64(n.Serving?.Id.Value ?? EntityId.None.Value);
            w.Int64(n.Building?.Id.Value ?? EntityId.None.Value);
            w.Int64(n.Ship.Value);
            GoodOrder.WriteId(w, n.Good);
            w.UInt32(unchecked((uint)n.Stamp));
        }
    }

    /// <summary>
    /// The checksum data, then what it leaves out: the open-need index (per player and category the entries in creation
    /// order with their good and need count, and the visiting order).
    /// </summary>
    public override void WriteState(ChecksumWriter w)
    {
        WriteChecksum(w);
        for (int p = 0; p < PlayerTable.SlotCount; p++)
            for (int c = 0; c < 3; c++)
            {
                var entries = openNeeds.Entries(p, c);
                w.Int32(entries.Count);
                foreach (var e in entries)
                {
                    GoodOrder.WriteId(w, e.Good);
                    w.Int32(e.Needs.Count);
                }
                foreach (var e in openNeeds.VisitOrder(p, c)) GoodOrder.WriteId(w, e.Good);
            }
    }
}
