using Core.Game.Settlers.Kernels;
using Sadk.Engine.Content;
using Sadk.Engine.Simulation;

namespace Core.Game.Settlers;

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
    /// Appended (the remake's own): the carried good (the original reads it from the package object) and the heading of the
    /// last step (the motion sample's, presentation only).
    /// </para>
    /// </summary>
    protected void SaveBase(SaveWriter w)
    {
        w.Section("Settlers Settler", 1);
        w.Unique(Id);
        Movement.Save(w);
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
        w.Entry(CarriedGood);
        w.Int32(Heading);
    }

    /// <summary>
    /// <c>Settler::Load</c> S 00656ad0 for version 1 (version 0 had no look-at cell).
    /// </summary>
    protected void LoadBase(SaveReader r)
    {
        r.Section("Settlers Settler", 1);
        Id = r.Unique();
        RestoreUniqueId(Id.Value);
        Movement.Load(r);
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
        CarriedGood = r.Entry(BaseKinds.Good);
        Heading = (byte)r.Int32();
    }

    /// <summary>
    /// The announcement of a loaded settler, in list order (save-format.md §3.6 step 5): <see cref="EntityAdded"/>
    /// (<see cref="AddReason.Loaded"/>), its state, its running action timer, the package in its hands and its walk, as the
    /// presentation sees them for a settler that got there in play.
    /// </summary>
    internal virtual void AnnounceLoaded()
    {
        System.Emit(new EntityAdded(Id, EntityKind.Settler, Profession, Player, Cell, FinePos, AddReason.Loaded));
        System.Emit(new EntityStateChanged(Id, State));
        if (Timer.Kind != ActionKinds.None) System.Emit(new ActionTimerStarted(Id, Timer.Kind, Timer.Total));
        if (Package.IsValid) System.Emit(new CarriedPackageChanged(Id, CarriedGood, Package));
        if (Movement.Interpolator.IsMoving) System.Emit(new SettlerPathChanged(Id));
    }
}
