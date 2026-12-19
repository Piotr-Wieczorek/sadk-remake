using Core.Game.Map;
using Core.Game.Settlers.Kernels;
using Sadk.Engine;
using Sadk.Engine.Content;
using Sadk.Engine.Registry;
using Sadk.Engine.Simulation;

namespace Core.Game.Settlers;

/// <summary>
/// What a settler class makes a settler with (<see cref="ISettlerClass.Create"/>): the system, the new settler's id (none for
/// one made for a load, which reads its id from the save), its owner, its profession and its cell. Only the settler system
/// makes one, so every settler is in its lists.
/// </summary>
[ModApi]
public readonly struct SettlerInit
{
    internal SettlerInit(SettlerSystem system, EntityId id, int player, RegistryEntry profession, MapPos cell)
    {
        System = system;
        Id = id;
        Player = player;
        Profession = profession;
        Cell = cell;
    }

    /// <summary>
    /// The system that holds the settler.
    /// </summary>
    public SettlerSystem System { get; }

    /// <summary>
    /// The new settler's unique id; none for a settler made for a load (<see cref="ForLoad"/>).
    /// </summary>
    public EntityId Id { get; }

    /// <summary>
    /// The owner's player index.
    /// </summary>
    public int Player { get; }

    /// <summary>
    /// The profession, a good of type settler.
    /// </summary>
    public RegistryEntry Profession { get; }

    /// <summary>
    /// The cell the settler starts on ((0, 0) for a load).
    /// </summary>
    public MapPos Cell { get; }

    /// <summary>
    /// The settler is made for a load: its record follows (the original's <c>ctor_ForLoad</c>), nothing of it is announced.
    /// </summary>
    public bool ForLoad => !Id.IsValid;
}

/// <summary>
/// A settler class (docs/remake/mods.md §14.4): makes the settlers of the professions whose good names it
/// (<see cref="GoodDef.SettlerClass"/>, else the base class of the good's settler type, <see cref="SettlerClassNames.Of(GoodDef)"/>),
/// registered by name with <see cref="SettlerClassAttribute"/>. The settler system asks it whenever a settler of such a
/// profession is created (<see cref="SettlerSystem.CreateSettler"/>) and whenever one is read from a save, so the class
/// is the profession's state machine and saved state (derive the settler from <see cref="NamedSettler"/>). core.game registers
/// the original's six classes under <see cref="SettlerClassNames"/>' names.
/// <para>
/// One object serves every match of the mod set; it keeps no state of a match. A class under a name another mod or the base
/// game registers wraps it (a constructor that takes <see cref="ISettlerClass"/>) or replaces it (see "Named pieces stack").
/// </para>
/// <code><![CDATA[
/// [SlotImplementation("heralds.herald")]                      // <Good key="heralds.herald" SettlerType="Npc" SettlerClass="heralds.herald"/>
/// public sealed class HeraldClass : ISettlerClass
/// {
///     public Settler Create(in SettlerInit init) => new Herald(init);
/// }
/// ]]></code>
/// </summary>
[ModApi]
[Slot(SettlerClassNames.Registry, Pieces = true)]
public interface ISettlerClass
{
    /// <summary>
    /// A new settler of the class; it is put in the list of its <see cref="Settler.SettlerType"/>, which must be the
    /// profession's settler type.
    /// </summary>
    Settler Create(in SettlerInit init);

    /// <summary>
    /// Whether a settler of the class that a map script or a building sends out walks out of the building first
    /// (<c>se_createSettler</c> S 005ae160 and the village's spawn of an order: every class but the carrier and the soldier,
    /// who stand at the door). True by default.
    /// </summary>
    bool LeavesBuilding => true;

    /// <summary>
    /// Whether a new settler of the class always walks out of the building it is made in, whatever its creator asks (the
    /// constructor's and the specialist's constructors pass <c>leaveBuilding</c> themselves, S 00656500). False by default.
    /// </summary>
    bool AlwaysLeavesBuilding => false;
}

/// <summary>
/// Registers a settler class (<see cref="ISettlerClass"/>) under its name.
/// </summary>
[ModApi]
[AttributeUsage(AttributeTargets.Class, Inherited = false)]
[Obsolete(Sadk.Engine.Mods.DeprecatedNames.DerivedImplementation, DiagnosticId = Sadk.Engine.Mods.DeprecatedNames.DiagnosticId)]
public sealed class SettlerClassAttribute(string name) : NamedAttribute(name);

/// <summary>
/// <c>NSettlers::Worker</c>'s creator (S 006560d0's worker branch of S 00656500).
/// </summary>
[SlotImplementation(SettlerClassNames.Worker)]
public sealed class WorkerClass : ISettlerClass
{
    /// <inheritdoc/>
    public Settler Create(in SettlerInit i) => new Worker(i.System, i.Id, i.Player, i.Profession, i.Cell);
}

/// <summary>
/// <c>NSettlers::Constructor</c>'s creator (S 00656500).
/// </summary>
[SlotImplementation(SettlerClassNames.Constructor)]
public sealed class ConstructorClass : ISettlerClass
{
    /// <inheritdoc/>
    public Settler Create(in SettlerInit i) => new Constructor(i.System, i.Id, i.Player, i.Profession, i.Cell);

    /// <inheritdoc/>
    public bool AlwaysLeavesBuilding => true;
}

/// <summary>
/// <c>NSettlers::Carrier</c>'s creator (S 00656500).
/// </summary>
[SlotImplementation(SettlerClassNames.Carrier)]
public sealed class CarrierClass : ISettlerClass
{
    /// <inheritdoc/>
    public Settler Create(in SettlerInit i) => new Carrier(i.System, i.Id, i.Player, i.Profession, i.Cell);

    /// <inheritdoc/>
    public bool LeavesBuilding => false;
}

/// <summary>
/// <c>NSettlers::Soldier</c>'s creator (S 00656500).
/// </summary>
[SlotImplementation(SettlerClassNames.Soldier)]
public sealed class SoldierClass : ISettlerClass
{
    /// <inheritdoc/>
    public Settler Create(in SettlerInit i) => new Soldier(i.System, i.Id, i.Player, i.Profession, i.Cell);

    /// <inheritdoc/>
    public bool LeavesBuilding => false;
}

/// <summary>
/// <c>NSettlers::Specialist</c>'s creator (S 00656500).
/// </summary>
[SlotImplementation(SettlerClassNames.Specialist)]
public sealed class SpecialistClass : ISettlerClass
{
    /// <inheritdoc/>
    public Settler Create(in SettlerInit i) => new Specialist(i.System, i.Id, i.Player, i.Profession, i.Cell);

    /// <inheritdoc/>
    public bool AlwaysLeavesBuilding => true;
}

/// <summary>
/// <c>NSettlers::NPC</c>'s creator (S 00656500, the last branch: any other type).
/// </summary>
[SlotImplementation(SettlerClassNames.Npc)]
public sealed class NpcClass : ISettlerClass
{
    /// <inheritdoc/>
    public Settler Create(in SettlerInit i) => new Npc(i.System, i.Id, i.Player, i.Profession, i.Cell);
}

/// <summary>
/// The base of a mod's settler class (<see cref="ISettlerClass"/>): a walking figure with the settler's whole base
/// (<see cref="Settler"/>: the owner, the profession, the movement, the action timer, the carried package, leaving the
/// building it was made in, going home and dying, the original's base update S 00656ec0) and a state machine of its own.
/// <list type="bullet">
/// <item>Its list is the profession's settler type (<see cref="GoodDef.SettlerType"/>); <c>Npc</c> for a figure of its own
/// (the village orders workers, constructors, carriers and soldiers of a tribe's jobs as their base classes).</item>
/// <item><see cref="UpdateState"/> runs every tick the settler is active (not leaving a building, going home, dying or
/// dead), after the base update; it gets the state number. A new settler is in <see cref="SettlerStates.Ready"/> (1) once it
/// has left its building; number your own states from <see cref="FirstModState"/>.</item>
/// <item>Its steps: <see cref="WalkTo"/> (a walk over the map to a cell, <see cref="IsWalking"/> while it lasts),
/// <see cref="Act"/> (the action timer, <see cref="IsActing"/> while it runs), <see cref="GoHome"/> (to the nearest depot,
/// where it enters and is gone), <see cref="Settler.Kill"/>.</item>
/// <item>Its state: <see cref="SavedAttribute"/> members are saved with the settler, loaded and in the lockstep checksum
/// and the state hash (<see cref="SavedFields"/>); <see cref="SaveOwn"/>, <see cref="LoadOwn"/> and
/// <see cref="WriteOwnChecksum"/> add bytes of your own (a movie's steps).</item>
/// </list>
/// <code><![CDATA[
/// public sealed class Herald(SettlerInit init) : NamedSettler(init)
/// {
///     const int Walking = FirstModState, Calling = FirstModState + 1;
///     [Saved] public int Calls;
///
///     protected override void UpdateState(int state)
///     {
///         if (state == Walking && !IsWalking) Act(ActionKinds.Work, 40, Calling);
///         else if (state == Calling && !IsActing) { Calls++; WalkTo(NextSquare(), Walking); }
///         else if (state == SettlerStates.Ready && !WalkTo(NextSquare(), Walking)) GoHome();
///     }
/// }
/// ]]></code>
/// </summary>
[ModApi]
public abstract class NamedSettler : Settler
{
    /// <summary>
    /// The first state number of a mod's own (the original's settler states end at 0x35).
    /// </summary>
    public const int FirstModState = 0x100;

    readonly MoveToPosition walk;

    /// <summary>
    /// The settler, made by its class (<see cref="ISettlerClass.Create"/>) with what the system passes.
    /// </summary>
    protected NamedSettler(SettlerInit init) : base(init.System, init.Id, init.Player, init.Profession, init.Cell)
    {
        walk = new MoveToPosition(this);
    }

    /// <summary>
    /// The list the settler is in: its profession's settler type.
    /// </summary>
    public override SettlerType SettlerType => (Profession.Definition as GoodDef)?.SettlerType is { } t and not SettlerType.None ? t : SettlerType.Npc;

    /// <summary>
    /// Slot 9, "has not arrived yet": while it leaves its building, has not started (state 1) or goes home, as the NPC's
    /// (S 0065dc40). Override it when your settler arrives somewhere.
    /// </summary>
    public override bool HasNotArrived => State is SettlerStates.LeavingBuilding or SettlerStates.Ready or SettlerStates.GoingHome;

    /// <summary>
    /// The class part of the tick: nothing while the settler is not active (<see cref="SettlerStates.IsActive"/>, as every
    /// class of the original but the soldier), else <see cref="UpdateState"/>.
    /// </summary>
    protected sealed override void UpdateClass()
    {
        if (!SettlerStates.IsActive(State)) return;
        UpdateState(State);
    }

    /// <summary>
    /// The settler's state machine, every tick it is active, with its state number.
    /// </summary>
    protected abstract void UpdateState(int state);

    /// <summary>
    /// Starts a walk over the map to <paramref name="cell"/> (<c>NMovie::MoveToPosition</c>, the NPC's walk) and sets
    /// <paramref name="state"/>; false when the walk cannot start (no path there), the state set all the same, as the original's
    /// <c>SetStateAndStartMovie</c> S 00656670 does.
    /// </summary>
    protected bool WalkTo(MapPos cell, int state) => SetStateAndStartMovie(walk, MapGrid.Of(cell), state);

    /// <summary>
    /// The settler walks (its movement is busy).
    /// </summary>
    protected bool IsWalking => Movement.IsBusy;

    /// <summary>
    /// Sets <paramref name="state"/> and starts the action timer: <paramref name="ticks"/> ticks of the clip
    /// <paramref name="kind"/> (<see cref="ActionKinds"/>) where the settler stands.
    /// </summary>
    protected void Act(int kind, int ticks, int state)
    {
        State = state;
        Timer.Start(kind, ticks);
    }

    /// <summary>
    /// The action timer runs.
    /// </summary>
    protected bool IsActing => !Timer.RanOut;

    /// <summary>
    /// The job is over: the links released, home to the owner's nearest depot (<c>Settler::StopAndSetState3</c> S 00656740).
    /// </summary>
    protected void GoHome() => StopAndSetState3();

    /// <summary>
    /// The settler is being destroyed (it entered a depot, died or was removed), before its package, home and workplace are
    /// released and it is announced as removed: release what your systems hold of it here.
    /// </summary>
    protected virtual void Destroyed() { }

    internal sealed override void DestroyClass() => Destroyed();

    /// <summary>
    /// Bytes of your own after the <see cref="SavedAttribute"/> members (a movie's steps); read them in <see cref="LoadOwn"/>.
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

    /// <summary>
    /// The record: the tag <c>Settlers Named</c> v0, a block with the saved members and <see cref="SaveOwn"/>, then the base
    /// record (<c>Settler::Store</c> S 00656a20).
    /// </summary>
    internal sealed override void SaveRecord(SaveWriter w)
    {
        w.Section("Settlers Named", 0);
        w.Block(b =>
        {
            SavedFields.Save(this, b);
            SaveOwn(b);
        });
        SaveBase(w);
    }

    internal sealed override void LoadRecord(SaveReader r, SaveLoad load)
    {
        r.Section("Settlers Named", 0);
        var block = r.Block();
        SavedFields.Load(this, block, load);
        LoadOwn(block, load);
        block.ExpectEnd($"the settler record of {GetType().FullName}");
        LoadBase(r);
    }

    /// <summary>
    /// The checksum record: the saved members, <see cref="WriteOwnChecksum"/>, then the base's
    /// (<c>Settler::StoreUntagged</c> S 00656b90).
    /// </summary>
    public sealed override void WriteUntagged(ChecksumWriter w)
    {
        SavedFields.WriteChecksum(this, w);
        WriteOwnChecksum(w);
        WriteBaseUntagged(w);
    }
}
