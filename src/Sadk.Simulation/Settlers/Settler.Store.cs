using Core.Game.Settlers.Kernels;
using Sadk.Engine.Content;
using Sadk.Engine.Simulation;

namespace Core.Game.Settlers;

/// <remarks>
/// <para>
/// The settler's serialisation (settlers-jobs.md §7), all four forms in one place: the save record (<see
/// cref="SaveRecord"/>, the base <see cref="SaveBase"/>), the load, the checksum record (<see cref="WriteUntagged"/>,
/// <c>StoreUntagged</c>) and the state hash (<see cref="WriteState"/>). Each class adds its part in its own Store file.
/// </para>
/// </remarks>
public abstract partial class Settler
{
    /// <summary>
    /// The settler's store (virtual slot 3): the class section and its fields, then the base record
    /// (<see cref="SaveBase"/>), then what the remake keeps beyond the original's record (the class's tail).
    /// </summary>
    internal abstract void SaveRecord(SaveWriter w);

    /// <summary>
    /// The settler's load (slot 4) into a settler made for the load (no new id, state 1, cell (0, 0), as the original's
    /// <c>ctor_ForLoad</c>): reads what <see cref="SaveRecord"/> wrote, emits nothing.
    /// </summary>
    internal abstract void LoadRecord(SaveReader r, SaveLoad load);

    /// <summary>
    /// The relink of the references to other systems' objects (the soldier's projectiles, fight, groups and order).
    /// </summary>
    internal virtual void Relink(SaveLoad load) { }

    /// <summary>
    /// What the post-load sets again that is not stored (the dig reservation of <c>Worker::PostLoad</c> S 0065cac0).
    /// </summary>
    internal virtual void PostLoad(SaveLoad load) { }

    /// <summary>
    /// <c>Settler::Store</c> S 00656a20: the tag <c>Settlers Settler</c> v1, the unique id, the movement
    /// (<c>SettlerMovement::Store</c> S 006576d0), the action timer (<c>Animation::Store</c> S 0065f0c0), the package
    /// reference, int state, <c>LeaveMap</c>, <c>LeaveBuilding</c>, <c>MoveToShip</c> (the tag <c>Movie MoveToShip</c> v0,
    /// S 00776900: <c>MoveToStreetPosition</c>, which stores nothing, and the step), the home and ship references, the
    /// look-at cell.
    /// <para>
    /// The remake's own, in the settler's tail (<see cref="TailKind"/>, <see cref="SaveWriter.Tail"/>): the carried good (the
    /// original reads it from the package object) and the heading of the last step (the motion sample's, presentation only).
    /// </para>
    /// </summary>
    protected void SaveBase(SaveWriter w)
    {
        var tail = w.Tail(TailKind, Id.Value);
        w.Section("Settlers Settler", 1);
        w.Unique(Id);
        Movement.Save(w, tail);
        w.SaveTimer(Timer);
        w.Unique(Package);
        w.Int32(State);
        LeaveMap.Save(w);
        LeaveBuilding.Save(w);
        w.Section("Movie MoveToShip", 0);
        w.Int32(MoveToShipStep);
        w.Unique(Home);
        w.Unique(Ship);
        w.Cell(LookAt);
        tail.Entry(CarriedGood);
        tail.Int32(Heading);
        // the look (a remake addition), a tail of its own written only when set, so a settler without one writes what it wrote
        // before; a writer without tails (the state hash's records) leaves it out: the state hash takes it in WriteState
        if (Look is { } look && w.Tails is not null) w.Tail(LookTailKind, Id.Value).Entry(look);
    }

    /// <summary>
    /// The kind of the tail that holds a settler's look (<see cref="Look"/>), keyed by its unique id; a settler without a look
    /// has none.
    /// </summary>
    public const string LookTailKind = "settler.look";

    /// <summary>
    /// The kind of a settler's record tail (<see cref="RecordTails"/>), keyed by its unique id: the class's own fields (a
    /// soldier's fight state without a fight, its last cell), the movement's (<see cref="SettlerMovement.Save"/>) and the base's.
    /// </summary>
    public const string TailKind = "settler";

    /// <summary>
    /// <c>Settler::Load</c> S 00656ad0 for version 1 (version 0 had no look-at cell); the remake's own fields from the settler's
    /// tail (<see cref="SaveReader.Tail"/>), which one of the original's saves has not.
    /// </summary>
    protected void LoadBase(SaveReader r)
    {
        r.Section("Settlers Settler", 1);
        Id = r.Unique();
        RestoreUniqueId(Id.Value);
        var tail = r.Tail(TailKind, Id.Value);
        Movement.Load(r, tail);
        r.LoadTimer(Timer);
        Package = r.Unique();
        state = r.Int32();
        LeaveMap.Load(r);
        LeaveBuilding.Load(r);
        r.Section("Movie MoveToShip", 0);
        MoveToShipStep = r.Int32();
        Home = r.Unique();
        Ship = r.Unique();
        LookAt = r.Cell();
        if (tail is null) return;
        CarriedGood = tail.Entry(BaseKinds.Good);
        Heading = (byte)tail.Int32();
        // the look's own tail, only in a save with tails (one from before v5 keeps no look)
        if (r.Tails is not null && r.Tail(LookTailKind, Id.Value) is { } lookTail) Look = lookTail.Entry(BaseKinds.Good);
    }

    /// <summary>
    /// The announcement of a loaded settler, in list order (save-format.md §3.6 step 5): <see cref="EntityAdded"/>
    /// (<see cref="AddReason.Loaded"/>), its state, its running action timer, the package in its hands and its walk, as the
    /// presentation sees them for a settler that got there in play.
    /// </summary>
    internal virtual void AnnounceLoaded()
    {
        System.Emit(new EntityAdded(Id, EntityKind.Settler, Profession, Player, Cell, FinePos, AddReason.Loaded));
        if (Look is { } look) System.Emit(new SettlerLookChanged(Id, Player, look));
        System.Emit(new EntityStateChanged(Id, State));
        if (Timer.Kind != ActionKinds.None) System.Emit(new ActionTimerStarted(Id, Timer.Kind, Timer.Total));
        if (Package.IsValid) System.Emit(new CarriedPackageChanged(Id, CarriedGood, Package));
        if (Movement.Interpolator.IsMoving) System.Emit(SettlerSystem.PathChangedOf(this));
    }

    // ── checksum and state ──────────────────────────────────────────────────────────────────────────────────────────

    /// <summary>
    /// Bytes of your own after the <see cref="SavedAttribute"/> members (a movie's steps); read them in <see cref="LoadOwn"/>.
    /// A <see cref="NamedSettler"/> writes them in its record's block; a class derived from one of the base game's
    /// (<see cref="Worker"/>, <see cref="Carrier"/>, <see cref="Constructor"/>, <see cref="Specialist"/>, <see cref="Npc"/>,
    /// <see cref="Soldier"/>) in a block after that class's record, which the base game's classes leave out.
    /// </summary>
    protected virtual void SaveOwn(SaveWriter w) { }

    /// <summary>
    /// Reads what <see cref="SaveOwn"/> wrote.
    /// </summary>
    protected virtual void LoadOwn(SaveReader r, SaveLoad load) { }

    /// <summary>
    /// Bytes of your own in the checksum, after the <see cref="SavedAttribute"/> members.
    /// </summary>
    protected virtual void WriteOwnChecksum(ChecksumWriter w) { }

    // a class derived from a base game's class (own: that class): its saved members and own bytes in a block after the class's
    // record; the base game's classes write none, so their records stay the original's
    private protected void SaveDerived(SaveWriter w, Type own)
    {
        if (GetType() == own) return;
        w.Block(b =>
        {
            SavedFields.Save(this, b);
            SaveOwn(b);
        });
    }

    private protected void LoadDerived(SaveReader r, SaveLoad load, Type own)
    {
        if (GetType() == own) return;
        var block = r.Block();
        SavedFields.Load(this, block, load);
        LoadOwn(block, load);
        block.ExpectEnd($"the settler record of {GetType().FullName}");
    }

    private protected void WriteDerivedChecksum(ChecksumWriter w, Type own)
    {
        if (GetType() == own) return;
        SavedFields.WriteChecksum(this, w);
        WriteOwnChecksum(w);
    }

    /// <summary>
    /// The settler's virtual slot 6 (<c>StoreUntagged</c>), the data the checksum compares: the class part (the class's
    /// <c>Store</c> fields without the section tag), then <see cref="WriteBaseUntagged"/>.
    /// </summary>
    public virtual void WriteUntagged(ChecksumWriter w) => WriteBaseUntagged(w);

    /// <summary>
    /// <c>Settler::StoreUntagged</c> S 00656b90: unique id; package reference; the movement tail
    /// (<c>SettlerMovement::StoreUntagged</c> S 006579e0: wait flag and ship references, <c>WaitForShip</c> (its step; its
    /// sub-movies store nothing), <c>ReturnToLogicGrid</c> (nothing), parking cell, parking spot, flag wait state and ticks,
    /// street stop distance); profession id; state; home reference; ship reference; look-at cell. The action timer and the
    /// base movement are not in it.
    /// </summary>
    protected void WriteBaseUntagged(ChecksumWriter w)
    {
        var m = Movement;
        w.Int64(Id.Value);
        w.Int64(Package.Value);
        w.Int64(m.WaitFlag);
        w.Int64(m.Ship);
        w.Int32(m.WaitForShipStep);
        w.Int32(m.ParkingCell.X); w.Int32(m.ParkingCell.Y);
        w.Int32(m.ParkingSpot.X); w.Int32(m.ParkingSpot.Y);
        w.Int32(m.FlagWaitState);
        w.Int32(m.FlagWaitTicks);
        w.UInt32((uint)m.StreetStopDistance);
        w.Int32(ProfessionId);
        w.Int32(State);
        w.Int64(Home.Value);
        w.Int64(Ship.Value);
        w.Int32(LookAt.X); w.Int32(LookAt.Y);
    }

    /// <summary>
    /// The whole state for the state hash: the checksum data, then what the checksum leaves out (the action timer, the
    /// movement with its interpolator, movers and paths, the base movies' steps and the parts their records keep), then the
    /// rest of what the save keeps of the movement (<see cref="WriteMovementState"/>).
    /// </summary>
    public virtual void WriteState(ChecksumWriter w)
    {
        WriteUntagged(w);
        w.Int32(Timer.Kind); w.Single(Timer.Remaining); w.Single(Timer.Total);
        var m = Movement;
        w.Single(m.Interpolator.Progress); w.Single(m.Interpolator.CarryOver); w.Single(m.Interpolator.StepRate);
        w.Int32(m.Cell.X); w.Int32(m.Cell.Y); w.Int32(m.FinePos.X); w.Int32(m.FinePos.Y);
        w.Int32(m.StopDistance); w.Bool(m.HoldStep); w.Bool(m.Fine.Moving);
        w.Int32(m.Rough.CurrentCell.X); w.Int32(m.Rough.CurrentCell.Y);
        w.Int32(m.Rough.RequestedCell.X); w.Int32(m.Rough.RequestedCell.Y);
        w.Int32((int)m.Rough.Path.Mode); w.Bool(m.Rough.Path.Free.AstarMode);
        w.Int32(m.Rough.Path.Free.Index);
        // by index: the path's cells are an interface, whose enumerator would be an object a settler a state hash
        var free = m.Rough.Path.Free.Cells;
        for (int i = 0; i < free.Count; i++) { w.Int32(free[i].X); w.Int32(free[i].Y); }
        w.Int32(m.Fine.CurrentPos.X); w.Int32(m.Fine.CurrentPos.Y);
        w.Int32(m.Fine.RequestedPos.X); w.Int32(m.Fine.RequestedPos.Y);
        w.Int32(m.Fine.Path.Index);
        w.Int32(m.RouteTarget.X); w.Int32(m.RouteTarget.Y); w.Int32(m.StreetMode); w.Bool(m.RouteEndRequested);
        w.Int32(LeaveMap.CurrentStep); w.Int32(LeaveMap.StrayRetries); w.Int32(LeaveBuilding.CurrentStep); w.Int32(MoveToShipStep);
        LeaveMap.WriteParts(w);
        w.Int32(LeaveBuilding.IdleStep);
        WriteMovementState(w);
        // the look, only when set: a settler without one hashes what it hashed before
        if (Look is { } look) { w.Int32(LookStateTag); w.Int32(look.Id); }
    }

    // marks the look in the state hash ("LOOK")
    const int LookStateTag = 0x4c4f4f4b;

    /// <summary>
    /// What the movement's save (<c>Kernels/Movement.Store.cs</c>) keeps beyond the fields above: the rough mover's step flag, step
    /// cell and final target; the fine mover's step position, final target and path (active, cells, valid); the rough path's
    /// target, the free path's valid and new-path flags; the street path (active, route valid, finished, index, target, cells,
    /// current street, replan pending, no replan at flags); the route's next flag and waypoint and the wait flag's cell.
    /// </summary>
    void WriteMovementState(ChecksumWriter w)
    {
        var m = Movement;
        w.Bool(m.Rough.Moving); w.Int32(m.Rough.StepCell.X); w.Int32(m.Rough.StepCell.Y);
        w.Int32(m.Rough.FinalTarget.X); w.Int32(m.Rough.FinalTarget.Y);
        w.Int32(m.Fine.StepPos.X); w.Int32(m.Fine.StepPos.Y);
        w.Int32(m.Fine.FinalTarget.X); w.Int32(m.Fine.FinalTarget.Y);
        var fine = m.Fine.Path;
        w.Bool(fine.Active); w.Bool(fine.Valid);
        w.Int32(fine.Cells.Count);
        for (int i = 0; i < fine.Cells.Count; i++) { w.Int32(fine.Cells[i].X); w.Int32(fine.Cells[i].Y); }
        var path = m.Rough.Path;
        w.Int32(path.Target.X); w.Int32(path.Target.Y);
        w.Bool(path.Free.Active); w.Bool(path.Free.Valid); w.Bool(path.Free.NewPath);
        var street = path.Street;
        w.Bool(street.Active); w.Bool(street.RouteValid); w.Bool(street.Finished); w.Int32(street.Index);
        w.Int32(street.Target.X); w.Int32(street.Target.Y);
        w.Int32(street.Cells.Count);
        for (int i = 0; i < street.Cells.Count; i++) { w.Int32(street.Cells[i].X); w.Int32(street.Cells[i].Y); }
        w.Int64(street.CurrentStreet); w.Bool(street.ReplanPending); w.Bool(street.NoReplanAtFlags);
        w.Int32(m.NextFlag.X); w.Int32(m.NextFlag.Y);
        w.Int32(m.NextWaypoint.X); w.Int32(m.NextWaypoint.Y);
        w.Int32(m.WaitFlagCell.X); w.Int32(m.WaitFlagCell.Y);
    }
}
