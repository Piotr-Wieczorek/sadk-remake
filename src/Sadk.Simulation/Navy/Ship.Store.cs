using Core.Game.Entities;
using Core.Game.Logic;
using Core.Game.Transport;
using Sadk.Engine.Simulation;

namespace Core.Game.Navy;

/// <remarks>
/// <para>
/// The ship's serialisation (navy.md §7), in one place: the save record of the remake's ship extension in the original's
/// <c>Ship::Store</c> order S 005bb060 (<see cref="Save"/>), its load, the checksum record (<c>Ship::StoreUntagged</c>
/// S 005bb1a0, <see cref="WriteChecksum"/>) and the state hash's part.
/// </para>
/// </remarks>
public sealed partial class Ship
{
    /// <summary>
    /// The ship's record: <c>Ship::Store</c> S 005bb060 (unique, construction, movement, state, countdown, expedition, ship
    /// number, cargo, condition, military), then what the original does not save (the sinking timer, the heading, the cached
    /// "cargo empty"). The expedition's goods requests are the transport's needs filed under the ship.
    /// </summary>
    internal void Save(SaveWriter w, TransportSystem? transport)
    {
        w.Section("Navy Ship", 2);
        w.Unique(Id);
        w.Section("NavyConstruction", 2);
        w.Single(RemainingMain);
        w.Single(RemainingFrame);
        w.Unique(Constructor);
        w.Cell(BuildCell);
        w.Unique(Shipyard);
        var m = Movement;
        w.Section("Navy Movement", 1);
        w.Section("Navy Path", 0);
        w.Section("Movement Path Base", 1);
        w.Bool(m.PathActive);
        w.Cells(m.Path);
        w.Bool(m.PathValid);
        w.UInt32(m.PathIndex);
        w.Bool(m.PathNew);
        w.Bool(m.Interrupted);
        w.Cell(m.MarkedTile);
        w.Unique(m.TargetHarbour);
        w.Unique(m.Route);
        w.Int32(m.AnchorSearchCooldown);
        w.Int32(m.State);
        w.Section("Movement Base", 0);
        w.Cell(m.Cell);
        w.Cell(m.Target);
        w.Cell(m.Next);
        w.Section("Movement Interpolator", 0);
        w.Single(m.Interpolator.Progress);
        w.Single(m.Interpolator.CarryOver);
        w.Single(m.Interpolator.StepRate);
        w.Int32(State);
        w.Int32(StateCountdown);
        // Expedition::Store S 005b7d30: bActive, the orders (an order container), the goods requests (good, package), the units,
        // the state; the requests are the transport's needs filed under the ship, which the transport section restores
        w.Section("Navy Expedition", 0);
        w.Bool(ExpeditionActive);
        w.Section("Order Container", 0);
        w.Count(ExpeditionOrders.Count);
        foreach (var o in ExpeditionOrders) w.Unique(o.Id);
        var requests = transport?.NeedsOf(Id) ?? Array.Empty<NeedGood>();
        w.Section("Transport Need Goods", 0);
        w.Count(requests.Count);
        foreach (var n in requests)
        {
            w.Entry(n.Good);
            w.Unique(n.Serving?.Id ?? EntityId.None);
        }
        NavySystem.Ids(w, ExpeditionUnits);
        w.Int32(ExpeditionState);
        w.UInt32(ShipNumber);
        w.Section("Navy Cargo", 1);
        NavySystem.Ids(w, Packages);
        NavySystem.Ids(w, Settlers);
        w.Section("Navy Condition", 0);
        w.Int32(Condition);
        w.Section("Navy Military", 0);
        w.Bool(MilitaryActive);
        NavySystem.Ids(w, MilitarySoldiers);
        w.Unique(MilitaryFight);
        w.Int32(MilitaryState);
        // the remake's own: the sinking timer, the heading, the cached "cargo empty"
        w.Int32(SinkTimerId);
        w.Int32(SinkTimerLeft);
        w.Int32(SinkTimerInitial);
        w.Int32(m.Heading);
        w.Bool(CargoEmptyCache);
    }

    /// <summary>
    /// The record of <see cref="Save"/> into a ship of the stored owner (<c>ctor_ForLoad</c>); the ids of its expedition's
    /// orders come back in <paramref name="orders"/> for the navy's relink.
    /// </summary>
    internal static Ship Load(SaveReader r, int owner, out List<EntityId> orders)
    {
        r.Section("Navy Ship", 2);
        var s = new Ship { Id = r.Unique(), Owner = owner };
        r.Section("NavyConstruction", 2);
        s.RemainingMain = r.Single();
        s.RemainingFrame = r.Single();
        s.Constructor = r.Unique();
        s.BuildCell = r.Cell();
        s.Shipyard = r.Unique();
        var m = s.Movement;
        r.Section("Navy Movement", 1);
        r.Section("Navy Path", 0);
        r.Section("Movement Path Base", 1);
        m.PathActive = r.Bool();
        m.Path.Clear();
        m.Path.AddRange(r.Cells());
        m.PathValid = r.Bool();
        m.PathIndex = r.UInt32();
        m.PathNew = r.Bool();
        m.Interrupted = r.Bool();
        m.MarkedTile = r.Cell();
        m.TargetHarbour = r.Unique();
        m.Route = r.Unique();
        m.AnchorSearchCooldown = r.Int32();
        m.State = r.Int32();
        r.Section("Movement Base", 0);
        m.Cell = r.Cell();
        m.Target = r.Cell();
        m.Next = r.Cell();
        r.Section("Movement Interpolator", 0);
        float progress = r.Single(), carry = r.Single(), rate = r.Single();
        m.Interpolator.Restore(progress, carry, rate);
        s.State = r.Int32();
        s.StateCountdown = r.Int32();
        r.Section("Navy Expedition", 0);
        s.ExpeditionActive = r.Bool();
        r.Section("Order Container", 0);
        orders = new List<EntityId>();
        NavySystem.Ids(r, orders);
        r.Section("Transport Need Goods", 0);
        for (int n = r.Count(24); n > 0; n--)
        {
            r.EntryId(out _);
            r.Unique();
        }
        NavySystem.Ids(r, s.ExpeditionUnits);
        s.ExpeditionState = r.Int32();
        s.ShipNumber = r.UInt32();
        r.Section("Navy Cargo", 1);
        NavySystem.Ids(r, s.Packages);
        NavySystem.Ids(r, s.Settlers);
        r.Section("Navy Condition", 0);
        s.Condition = r.Int32();
        r.Section("Navy Military", 0);
        s.MilitaryActive = r.Bool();
        NavySystem.Ids(r, s.MilitarySoldiers);
        s.MilitaryFight = r.Unique();
        s.MilitaryState = r.Int32();
        s.SinkTimerId = r.Int32();
        s.SinkTimerLeft = r.Int32();
        s.SinkTimerInitial = r.Int32();
        m.Heading = r.Int32();
        s.CargoEmptyCache = r.Bool();
        s.SyncCell();
        return s;
    }

    /// <summary>
    /// A ship of an original save's map part (<c>ctor_ForLoad</c> for the stored owner, then <c>Ship::Load</c> S 005bb0f0): the
    /// record of <see cref="Load"/> without the remake's tail. The sinking timer is the constructor's (−1, 0, 0) as in the
    /// original (navy.md §7); the heading is not saved and starts at 0 (presentation only); the expedition's goods requests are
    /// the transport's needs, which the logic part restores. The expedition's order ids come back in
    /// <paramref name="orders"/> for the navy's relink.
    /// </summary>
    internal static Ship FromMap(Sadk.Formats.Map.MapShip src, out List<EntityId> orders)
    {
        var s = new Ship
        {
            Id = StoredIds.Of(src.Id), Owner = src.Owner,
            RemainingMain = src.RemainingWork1, RemainingFrame = src.RemainingWork2,
            Constructor = StoredIds.Of(src.Constructor), BuildCell = StoredIds.Of(src.BuildCell), Shipyard = StoredIds.Of(src.Shipyard),
        };
        var m = s.Movement;
        m.PathActive = src.PathActive;
        m.Path.Clear();
        m.Path.AddRange(src.Path.Select(StoredIds.Of));
        m.PathValid = src.PathValid;
        m.PathIndex = src.PathIndex;
        m.PathNew = src.PathNew;
        m.Interrupted = src.Interrupted;
        m.MarkedTile = StoredIds.Of(src.MarkedTile);
        m.TargetHarbour = StoredIds.Of(src.TargetHarbor);
        m.Route = StoredIds.Of(src.Route);
        m.AnchorSearchCooldown = src.AnchorSearchCooldown;
        m.State = src.MovementState;
        m.Cell = StoredIds.Of(src.Cell);
        m.Target = StoredIds.Of(src.Target);
        m.Next = StoredIds.Of(src.Next);
        m.Interpolator.Restore(src.InterpolatorProgress, src.InterpolatorCarryOver, src.InterpolatorStepRate);
        s.State = src.State;
        s.StateCountdown = src.StateCountdown;
        s.ExpeditionActive = src.ExpeditionActive;
        orders = src.ExpeditionOrders.Select(StoredIds.Of).ToList();
        s.ExpeditionUnits.AddRange(src.ExpeditionUnits.Select(StoredIds.Of));
        s.ExpeditionState = src.ExpeditionState;
        s.ShipNumber = src.ShipNumber;
        s.Packages.AddRange(src.Packages.Select(StoredIds.Of));
        s.Settlers.AddRange(src.Settlers.Select(StoredIds.Of));
        s.Condition = src.Condition;
        s.MilitaryActive = src.MilitaryActive;
        s.MilitarySoldiers.AddRange(src.MilitarySoldiers.Select(StoredIds.Of));
        s.MilitaryFight = StoredIds.Of(src.MilitaryFight);
        s.MilitaryState = src.MilitaryState;
        s.SyncCell();
        return s;
    }

    // Ship::StoreUntagged S 005bb1a0 with Movement::StoreUntagged (the Navy Movement record of §7: path, interrupted, anchorage,
    // harbour, route, cooldown, state, then NMovement::Base: cells and interpolator)
    internal void WriteChecksum(ChecksumWriter w, bool full, TransportSystem? transport)
    {
        w.Int64(Id.Value);
        if (full)
        {
            // Construction::Store (tag "NavyConstruction" version 2): remainingWork1, remainingWork2, constructor, buildCell, site
            w.Single(RemainingMain);
            w.Single(RemainingFrame);
            w.Int64(Constructor.Value);
            w.Int32(BuildCell.X); w.Int32(BuildCell.Y);
            w.Int64(Shipyard.Value);
        }
        var m = Movement;
        w.Int32(m.Path.Count);
        foreach (var c in m.Path) { w.Int32(c.X); w.Int32(c.Y); }
        w.UInt32(m.PathIndex);
        w.Bool(m.PathValid);
        w.Bool(m.PathNew);
        w.Bool(m.Interrupted);
        w.Int32(m.MarkedTile.X); w.Int32(m.MarkedTile.Y);
        w.Int64(m.TargetHarbour.Value);
        w.Int64(m.Route.Value);
        w.Int32(m.AnchorSearchCooldown);
        w.Int32(m.State);
        w.Int32(m.Cell.X); w.Int32(m.Cell.Y);
        w.Int32(m.Target.X); w.Int32(m.Target.Y);
        w.Int32(m.Next.X); w.Int32(m.Next.Y);
        w.Single(m.Interpolator.Progress);
        w.Single(m.Interpolator.CarryOver);
        w.Single(m.Interpolator.StepRate);
        w.Int32(State);
        w.Int32(StateCountdown);
        // Expedition::Store S 005b7d30: bActive, the orders, the goods requests (good and package), the units, the state
        w.Bool(ExpeditionActive);
        w.Int32(ExpeditionOrders.Count);
        foreach (var o in ExpeditionOrders) w.Int64(o.Id.Value);
        var requests = transport?.NeedsOf(Id) ?? Array.Empty<NeedGood>();
        w.Int32(requests.Count);
        foreach (var n in requests)
        {
            GoodOrder.WriteId(w, n.Good);
            w.Int64(n.Serving?.Id.Value ?? -1);
        }
        w.Int32(ExpeditionUnits.Count);
        foreach (var u in ExpeditionUnits) w.Int64(u.Value);
        w.Int32(ExpeditionState);
        w.UInt32(ShipNumber);
        w.Int32(Packages.Count);
        foreach (var p in Packages) w.Int64(p.Value);
        w.Int32(Settlers.Count);
        foreach (var p in Settlers) w.Int64(p.Value);
        w.Int32(Condition);
        w.Bool(MilitaryActive);
        w.Int32(MilitarySoldiers.Count);
        foreach (var u in MilitarySoldiers) w.Int64(u.Value);
        w.Int64(MilitaryFight.Value);
        w.Int32(MilitaryState);
    }

    /// <summary>
    /// The ship's part of the state hash beyond its record (the navy writes it per ship after the routes and harbours): the
    /// sinking timer, which the original does not save; the movement's path flag and heading and the empty-cargo flag, which
    /// the save keeps and the checksum's record leaves out.
    /// </summary>
    internal void WriteState(ChecksumWriter w)
    {
        w.Int32(SinkTimerId);
        w.Int32(SinkTimerLeft);
        w.Int32(SinkTimerInitial);
        w.Bool(Movement.PathActive);
        w.Int32(Movement.Heading);
        w.Bool(CargoEmptyCache);
    }
}
