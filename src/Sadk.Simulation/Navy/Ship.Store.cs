using Core.Game.Entities;
using Core.Game.Logic;
using Core.Game.Transport;
using Sadk.Engine.Simulation;

namespace Core.Game.Navy;

/// <remarks>
/// <para>
/// The ship's serialisation (navy.md §7), in one place: the map part's record (<see cref="ToMap"/>, <see cref="FromMap"/>) with
/// the remake's own fields for the navy's extension (<see cref="SaveTail"/>), the record of remake saves before the map part
/// held the ships and of the state hash (<see cref="Save"/>, <see cref="Load"/>), the checksum record
/// (<c>Ship::StoreUntagged</c> S 005bb1a0, <see cref="WriteChecksumRecord"/>) and the state hash's part.
/// </para>
/// </remarks>
public sealed partial class Ship
{
    /// <summary>
    /// The ship's record of the state hash and of remake saves before the map part held the ships (the navy's extension v0):
    /// <c>Ship::Store</c> S 005bb060's fields in its order (unique, construction, movement, state, countdown, expedition, ship
    /// number, cargo, condition, military) but not its exact form (the path always, the cargo's package container and the
    /// reference lists without their tags), then what the original does not save (the sinking timer, the heading, the cached
    /// "cargo empty"). The expedition's goods requests are the transport's needs filed under the ship.
    /// [decision: closed — format]
    /// </summary>
    internal void Save(SaveWriter w, TransportSystem? transport) => WriteRecord(w, transport, checksum: false);

    /// <summary>
    /// The record of <see cref="Save"/>, or with <paramref name="checksum"/> the checksum's <c>Ship::StoreUntagged</c> S 005bb1a0:
    /// no construction record; <c>Movement::StoreUntagged</c> S 005b9500 calls the path through the vtable slot whose target writes
    /// nothing (<c>Generic_NoOp</c> S 0064b9c0), so no path; the remake's own fields after the military left out.
    /// [decision: closed — format]
    /// </summary>
    void WriteRecord(SaveWriter w, TransportSystem? transport, bool checksum)
    {
        w.Section("Navy Ship", 2);
        w.Unique(Id);
        if (!checksum)
        {
            w.Section("NavyConstruction", 2);
            w.Single(RemainingMain);
            w.Single(RemainingFrame);
            w.Unique(Constructor);
            w.Cell(BuildCell);
            w.Unique(Shipyard);
        }
        var m = Movement;
        w.Section("Navy Movement", 1);
        if (!checksum)
        {
            w.Section("Navy Path", 0);
            w.Section("Movement Path Base", 1);
            w.Bool(m.PathActive);
            w.Cells(m.Path);
            w.Bool(m.PathValid);
            w.UInt32(m.PathIndex);
            w.Bool(m.PathNew);
        }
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
        if (checksum) return;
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
    /// [decision: closed — format]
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

    /// <summary>
    /// The ship as the map part's record (<c>Ship::Store</c> S 005bb060, written by the map writer): <see cref="FromMap"/>'s
    /// inverse. The expedition's goods requests are the transport's needs filed under the ship (good id, the package serving
    /// it); the cargo's package container is active, as <c>NavyCargo::ctor</c> S 005bca90 sets it and nothing clears it.
    /// [decision: closed — format]
    /// </summary>
    internal Sadk.Formats.Map.MapShip ToMap(TransportSystem? transport)
    {
        var m = Movement;
        var s = new Sadk.Formats.Map.MapShip
        {
            Owner = Owner, Id = MapPartValues.Id(Id),
            RemainingWork1 = RemainingMain, RemainingWork2 = RemainingFrame,
            Constructor = MapPartValues.Id(Constructor), BuildCell = MapPartValues.Cell(BuildCell), Shipyard = MapPartValues.Id(Shipyard),
            PathActive = m.PathActive, PathValid = m.PathValid, PathIndex = m.PathIndex, PathNew = m.PathNew,
            Interrupted = m.Interrupted, MarkedTile = MapPartValues.Cell(m.MarkedTile),
            TargetHarbor = MapPartValues.Id(m.TargetHarbour), Route = MapPartValues.Id(m.Route),
            AnchorSearchCooldown = m.AnchorSearchCooldown, MovementState = m.State,
            Cell = MapPartValues.Cell(m.Cell), Target = MapPartValues.Cell(m.Target), Next = MapPartValues.Cell(m.Next),
            InterpolatorProgress = m.Interpolator.Progress, InterpolatorCarryOver = m.Interpolator.CarryOver,
            InterpolatorStepRate = m.Interpolator.StepRate,
            State = State, StateCountdown = StateCountdown,
            ExpeditionActive = ExpeditionActive, ExpeditionState = ExpeditionState, ShipNumber = ShipNumber,
            PackagesActive = true,
            Condition = Condition,
            MilitaryActive = MilitaryActive, MilitaryFight = MapPartValues.Id(MilitaryFight), MilitaryState = MilitaryState,
        };
        s.Path.AddRange(m.Path.Select(MapPartValues.Cell));
        s.ExpeditionOrders.AddRange(ExpeditionOrders.Select(o => MapPartValues.Id(o.Id)));
        foreach (var n in transport?.NeedsOf(Id) ?? Array.Empty<NeedGood>())
            s.ExpeditionNeeds.Add((n.Good?.Id ?? -1, MapPartValues.Id(n.Serving?.Id ?? EntityId.None)));
        s.ExpeditionUnits.AddRange(ExpeditionUnits.Select(MapPartValues.Id));
        s.Packages.AddRange(Packages.Select(MapPartValues.Id));
        s.Settlers.AddRange(Settlers.Select(MapPartValues.Id));
        s.MilitarySoldiers.AddRange(MilitarySoldiers.Select(MapPartValues.Id));
        return s;
    }

    /// <summary>
    /// What the map part's record leaves out, for the navy's extension section: the sinking timer, the heading, the cached
    /// "cargo empty", and of a path that is not active its cells, valid flag, index and new flag (<c>PathBase::Store</c>
    /// S 00772cc0 writes them only while it is active).
    /// [decision: closed — format]
    /// </summary>
    internal void SaveTail(SaveWriter w)
    {
        w.Int32(SinkTimerId);
        w.Int32(SinkTimerLeft);
        w.Int32(SinkTimerInitial);
        w.Int32(Movement.Heading);
        w.Bool(CargoEmptyCache);
        if (Movement.PathActive) return;
        w.Cells(Movement.Path);
        w.Bool(Movement.PathValid);
        w.UInt32(Movement.PathIndex);
        w.Bool(Movement.PathNew);
    }

    /// <summary>
    /// The load of <see cref="SaveTail"/> into a ship the map loader made (<see cref="FromMap"/>).
    /// </summary>
    internal void LoadTail(SaveReader r)
    {
        SinkTimerId = r.Int32();
        SinkTimerLeft = r.Int32();
        SinkTimerInitial = r.Int32();
        Movement.Heading = r.Int32();
        CargoEmptyCache = r.Bool();
        if (Movement.PathActive) return;
        Movement.Path.Clear();
        Movement.Path.AddRange(r.Cells());
        Movement.PathValid = r.Bool();
        Movement.PathIndex = r.UInt32();
        Movement.PathNew = r.Bool();
    }

    /// <summary>
    /// <c>Ship::StoreUntagged</c> S 005bb1a0 in the navy's checksum record (<see cref="NavySystem.WriteChecksum"/>).
    /// [decision: closed — format]
    /// </summary>
    internal void WriteChecksumRecord(SaveWriter w, TransportSystem? transport) => WriteRecord(w, transport, checksum: true);

    /// <summary>
    /// The ship's part of the state hash beyond its record (the navy writes it per ship after the routes and harbours): the
    /// sinking timer, which the original does not save; the movement's path flag and heading and the empty-cargo flag, which
    /// the save keeps and the checksum's record leaves out; then, for a ship of a mod's type only, the type's number.
    /// </summary>
    internal void WriteState(ChecksumWriter w)
    {
        w.Int32(SinkTimerId);
        w.Int32(SinkTimerLeft);
        w.Int32(SinkTimerInitial);
        w.Bool(Movement.PathActive);
        w.Int32(Movement.Heading);
        w.Bool(CargoEmptyCache);
        if (type is not null) w.Int32(type.Number);
    }
}
