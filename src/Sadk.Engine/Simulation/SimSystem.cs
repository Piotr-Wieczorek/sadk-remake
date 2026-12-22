namespace Sadk.Engine.Simulation;

/// <summary>
/// One step of the logic tick (docs/remake/sim-boundary.md §5.2; logic-core.md §4.2): the world makes one object of each
/// declared system and calls <see cref="Update"/> once per tick, in the fixed order of the declarations
/// (<see cref="SimSystemAttribute"/>). A system holds its own state, writes it into its state hash and offers read-only views
/// by implementing view interfaces (<see cref="World.View{TView}"/>).
/// </summary>
[ModApi]
public abstract class SimSystem
{
    public World World { get; private set; } = null!;

    /// <summary>
    /// Its declared id (<c>core.game.village</c>).
    /// </summary>
    public string Id { get; private set; } = "";

    internal void Attach(World world, string id)
    {
        World = world;
        Id = id;
    }

    /// <summary>
    /// Subscribes this system to the world's events of type <typeparamref name="T"/> and of the types derived from it
    /// (<see cref="World.On{T}"/>: inside the tick, right after the system that emitted one). Call it in <see cref="Start"/>.
    /// The subscription lives as long as the world; dispose the result to stop earlier.
    /// </summary>
    [ModApi]
    protected IEventSubscription On<T>(Action<T> handler) where T : SimEvent => World.On(this, handler);

    /// <summary>
    /// The set-up (the original's <c>InitSubsystems</c> S 00527f70, called by <c>NLogic::System::SetUp</c> S 005280a0): after
    /// every system of the world exists, in their order, before the map is read and before the first tick.
    /// </summary>
    public virtual void Start(MatchSetup setup) { }

    /// <summary>
    /// One phase of building the world from a map (<see cref="WorldBuildPhase"/>); not called for a world without a map.
    /// </summary>
    public virtual void Build(WorldBuildPhase phase, WorldBuild build) { }

    /// <summary>
    /// The system's whole state in canonical form (<see cref="ChecksumWriter"/>): its part of the lockstep's check
    /// (<see cref="World.ComputeNetTickCheck"/>, the system's turn) and of the state hash (sim-boundary.md §10: "hash the whole
    /// save stream"), with its <c>[Saved]</c> members after it. By default what <see cref="WriteChecksum"/> writes. Only what the
    /// simulation decides goes here, never what one machine alone keeps (a view, a local player's choice): the peers compare it.
    /// </summary>
    public virtual void WriteState(ChecksumWriter w) => WriteChecksum(w);

    /// <summary>
    /// Once per logic tick, after the commands of the tick and the systems before it.
    /// </summary>
    public virtual void Update() { }

    /// <summary>
    /// The world is let go (<see cref="World.Drop"/>, docs/remake/mod-api.md M4): no tick runs on it again, so a system lets go
    /// of what it holds outside the world (a handle, a native buffer, a subscription to something that outlives the match).
    /// Called once per world that was made, also for one whose build failed after the system was made, on the thread that
    /// drops it (the main thread of a match, after the simulation's thread stopped), in the reverse of the tick order. Never
    /// called for a world its owner keeps. Not simulation: it writes nothing the save, the checksum or another system reads.
    /// Nothing by default.
    /// </summary>
    [ModApi(Since = "0.4")]
    public virtual void OnWorldDropped() { }

    /// <summary>
    /// The system's state for its hash (<see cref="WriteState"/>, which writes this by default): a simulation mod's system
    /// registers its state here or in <see cref="WriteState"/>, and through its <c>[Saved]</c> members. Nothing by default. The
    /// lockstep checks each system's whole state in turn (<see cref="World.ComputeNetTickCheck"/>), so a system that overrides
    /// <see cref="WriteState"/> as well writes this as part of it.
    /// </summary>
    public virtual void WriteChecksum(ChecksumWriter w) { }

    /// <summary>
    /// In how many pieces the lockstep checks the system's state (<see cref="World.ComputeNetTickCheck"/>,
    /// docs/remake/multiplayer.md §6): 1, the default, hashes <see cref="WriteState"/> whole at the system's turn. A system whose state
    /// is too large to hash in one net tick (a grid over the whole map per player) gives more, each a part of the check of its own
    /// written by <see cref="WriteStatePiece"/>, so its hash is spread over as many net ticks. Read once, when the world first lists
    /// its check's parts (<see cref="World.CheckParts"/>); the same on every peer and for the whole match.
    /// </summary>
    public virtual int StatePieces => 1;

    /// <summary>
    /// Piece <paramref name="piece"/> of the system's state for the lockstep's check, of the <paramref name="pieces"/> its
    /// <see cref="StatePieces"/> gave when the world listed the parts. Together the pieces hold what <see cref="WriteState"/> holds,
    /// so the check covers it all (the world adds the <c>[Saved]</c> members to piece 0); the whole state hash
    /// (<see cref="World.ComputeStateHash"/>) still writes <see cref="WriteState"/>. By default the whole state.
    /// </summary>
    public virtual void WriteStatePiece(int piece, int pieces, ChecksumWriter w) => WriteState(w);

    /// <summary>
    /// A number of pieces for state that grows with the map's area (<see cref="StatePieces"/>): one per
    /// <paramref name="cellsPerPiece"/> cells of the map, at least one (one without a map).
    /// </summary>
    protected int PiecesByMapArea(int cellsPerPiece)
    {
        if (World.Map is not { } m || cellsPerPiece <= 0) return 1;
        long cells = (long)m.Width * m.Height;
        return (int)Math.Clamp((cells + cellsPerPiece - 1) / cellsPerPiece, 1, int.MaxValue);
    }

    /// <summary>
    /// The indices of <paramref name="count"/> items that piece <paramref name="piece"/> of <paramref name="pieces"/> holds
    /// (<see cref="WriteStatePiece"/>): a share of the count, so the pieces together hold every item once whatever the count is
    /// when each is hashed.
    /// </summary>
    public static Range PieceRange(int count, int piece, int pieces) =>
        new((int)((long)count * piece / pieces), (int)((long)count * (piece + 1) / pieces));
}

/// <summary>
/// Declares a system (the binding architecture §7): systems are registered by position, relative to named systems. The
/// engine's and the base game's systems keep their order; a mod's is slotted in beside its anchor, one is enough:
/// <c>After</c> runs it right after that system (behind the mods' systems that named it before), <c>Before</c> right
/// before that one, both right after the first (which must run before the second), neither at the end of the tick
/// (<c>SimulationCatalog.Order</c>; the same on every peer). <c>[SimSystem("brewery.yeast", After = "core.game.village")]</c>.
/// The anchor is a base system or one of a mod loaded earlier; the SDK guide lists the base systems. The id is namespaced
/// like a command's.
/// </summary>
[ModApi]
[AttributeUsage(AttributeTargets.Class, Inherited = false)]
public sealed class SimSystemAttribute : Attribute
{
    public SimSystemAttribute(string id) => Id = id;
    public string Id { get; }
    public string? After { get; set; }
    public string? Before { get; set; }

    /// <summary>
    /// The id of a system whose slot in the tick this one takes (docs/remake/mods.md §14.4): it runs where that one ran,
    /// and that one's <see cref="SimSystem.Update"/> no longer runs. The replaced system stays in the world with its state,
    /// its operations, its save section and its state hash (the other systems and the replacement call it as before); only
    /// its tick is this one's now. A base system or one of a mod loaded earlier, replaced once (a later mod replaces the
    /// replacement instead); not with <see cref="After"/> or <see cref="Before"/>.
    /// <code><![CDATA[
    /// [SimSystem("mymod.statistics", Replaces = "core.game.statistics")]
    /// public sealed class EveryTickStatistics : SimSystem
    /// {
    ///     public override void Update() => World.System<StatisticsSystem>().Sample(World.Tick);   // its own schedule
    /// }
    /// ]]></code>
    /// </summary>
    public string? Replaces { get; set; }

    /// <summary>
    /// A setting of type bool (a name without a dot is the mod's own) that switches the system, as
    /// <see cref="RuleAttribute.Setting"/> switches a rule.
    /// <para>
    /// A <see cref="Mods.SettingScope.Startup"/> setting decides once, when the mod set's systems are collected: while it is
    /// false the system is not declared, as if the mod had none (no tick, no state, not in the match's record of systems), so
    /// the other systems are placed relative to systems that are always there.
    /// </para>
    /// <para>
    /// A <see cref="Mods.SettingScope.Match"/> setting decides for each match, when its world is made (fixed for the match):
    /// the system is declared and placed in the tick as any other, and a world whose match has it off does not make it (no
    /// tick, no state, no save section, not in the match's record of systems; <see cref="World.TryGetSystem{T}"/> finds none),
    /// while the other systems keep their order. A system it replaces ticks again in such a match. A system switched by a
    /// match setting cannot be replaced (<see cref="Replaces"/>). The ids of the switched systems a match runs enter its
    /// state hash (the world's own part of the lockstep's check), the setting's value does not (a match with every such system off
    /// hashes as one without the mod's systems).
    /// </para>
    /// </summary>
    public string? Setting { get; set; }

    /// <summary>
    /// The system's period in ticks (1, every tick, when left out): its <see cref="SimSystem.Update"/> runs on the ticks whose
    /// number (<see cref="World.Tick"/>, counted from the match's start and saved with it) is a multiple of it, so the phase
    /// follows the match's tick and a loaded match runs it on the same ticks as the uninterrupted one, with no counter of the
    /// system's own. A value below 1 is a load error.
    /// </summary>
    public int Every { get; set; } = 1;
}

/// <summary>
/// A declared system: its id, owner, class and constraints.
/// </summary>
public sealed record SystemType(string Id, string Owner, Type Type, string? After, string? Before)
{
    /// <summary>
    /// Its moves within build phases (<see cref="BuildOrderAttribute"/>).
    /// </summary>
    public IReadOnlyList<BuildOrderAttribute> BuildOrders { get; init; } = Array.Empty<BuildOrderAttribute>();

    /// <summary>
    /// The engine's or the built-in base game's (<see cref="SimulationSource.BuiltIn"/>): the base order the mods' systems
    /// are slotted into.
    /// </summary>
    public bool Base { get; init; }

    /// <summary>
    /// The id of the system whose slot this one takes (<see cref="SimSystemAttribute.Replaces"/>), or null.
    /// </summary>
    public string? Replaces { get; init; }

    /// <summary>
    /// The id of the system that took this one's slot in the tick, or null: this one's <see cref="SimSystem.Update"/> does not
    /// run.
    /// </summary>
    public string? ReplacedBy { get; init; }

    /// <summary>
    /// The bool match setting that switches the system for each match (<see cref="SimSystemAttribute.Setting"/>), or null: a
    /// world whose match has it off does not make the system.
    /// </summary>
    public string? Switch { get; init; }

    /// <summary>
    /// The system's period in ticks (<see cref="SimSystemAttribute.Every"/>).
    /// </summary>
    public int Every { get; init; } = 1;

    /// <summary>
    /// Whether a world with <paramref name="settings"/> makes the system: always without a <see cref="Switch"/>, else while the
    /// switch is on.
    /// </summary>
    public bool RunsWith(MatchSettings settings) => Switch is null || settings.Get<bool>(Switch);

    /// <summary>
    /// The system's setting properties (<see cref="StartupSettingAttribute"/>, <see cref="MatchSettingAttribute"/>), each set
    /// when a world makes the system.
    /// </summary>
    internal IReadOnlyList<RuleParameter> Parameters { get; init; } = Array.Empty<RuleParameter>();

    /// <summary>
    /// The system for a world whose match has <paramref name="settings"/>: its setting properties take their values (a startup
    /// setting's as the set was collected, a match setting's the match's).
    /// </summary>
    internal SimSystem Create(MatchSettings settings)
    {
        var ctor = Type.GetConstructor(Type.EmptyTypes) ?? throw new InvalidOperationException($"{Type.FullName} needs a public constructor without parameters");
        var system = (SimSystem)ctor.Invoke(null);
        foreach (var p in Parameters) p.Property.SetValue(system, p.Value(settings));
        return system;
    }
}

/// <summary>
/// Declares a capability (docs/remake/mods.md §14): an interface that systems implement to offer something to other systems
/// (a new player's set-up, a hook of the street net), which those ask for with <see cref="World.Capabilities{T}"/>, every
/// system that implements it in tick order, instead of looking for the first system of a type.
/// </summary>
[ModApi(Since = "0.3")]
[AttributeUsage(AttributeTargets.Interface, Inherited = false)]
public sealed class CapabilityAttribute : Attribute;

/// <summary>
/// Declares a service (docs/remake/mod-api.md M2): a named side that one system offers the others (the village's sacrifice
/// factors, the placement's animal removal), which they ask for once at the match's start with <see cref="World.Service{T}"/>
/// instead of looking for the first system of a type. The service is the system that implements the interface of the mod
/// loaded last (the base game's first), so a mod's system that implements it <b>replaces</b> core.game's for every system
/// that asks; one that <b>wraps</b> it asks <see cref="World.ServiceBelow{T}(T)"/> for the one it covers and passes on what it
/// does not change. The name says what the side is (<c>area.side</c>, a mod's own <c>&lt;mod id&gt;.…</c>) in
/// <see cref="World.ServiceProviders"/>.
/// <code><![CDATA[
/// [Service("village.sacrifices")]
/// public interface IVillageSacrifices { float ProductionSpeedFactor(int player); … }
///
/// [SimSystem("mymod.boom")]
/// public sealed class Boom : SimSystem, IVillageSacrifices          // over core.game's sacrifices
/// {
///     IVillageSacrifices below = null!;
///     public override void Start(MatchSetup setup) => below = World.ServiceBelow<IVillageSacrifices>(this)!;
///     public float ProductionSpeedFactor(int player) => 2 * below.ProductionSpeedFactor(player);
///     …
/// }
/// ]]></code>
/// </summary>
/// <param name="name">the service's name</param>
[ModApi(Since = "0.4")]
[AttributeUsage(AttributeTargets.Interface, Inherited = false)]
public sealed class ServiceAttribute(string name) : Attribute
{
    /// <summary>
    /// The service's name.
    /// </summary>
    public string Name { get; } = name;
}
