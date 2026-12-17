namespace Sadk.Engine.Simulation;

/// <summary>
/// One step of the logic tick (docs/remake/sim-boundary.md §5.2; logic-core.md §4.2): the world makes one object of each
/// declared system and calls <see cref="Update"/> once per tick, in the fixed order of the declarations
/// (<see cref="SimSystemAttribute"/>). A system holds its own state, writes it into the checksum and offers read-only views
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
    /// Subscribes this system to the world's events of type <typeparamref name="T"/> (<see cref="World.On{T}"/>: inside the
    /// tick, right after the system that emitted one). Call it in <see cref="Start"/>.
    /// </summary>
    [ModApi]
    protected void On<T>(Action<T> handler) where T : SimEvent => World.On(this, handler);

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
    /// The system's whole state in canonical form, for the state fence and the tests (sim-boundary.md §10: "hash the whole
    /// save stream"); by default what <see cref="WriteChecksum"/> writes. A system whose state the net tick checksum leaves
    /// out, as the original's leaves out the map, resources and doodads (logic-core.md §3.6), writes it here.
    /// </summary>
    public virtual void WriteState(ChecksumWriter w) => WriteChecksum(w);

    /// <summary>
    /// Once per logic tick, after the commands of the tick and the systems before it.
    /// </summary>
    public virtual void Update() { }

    /// <summary>
    /// The system's part of the transmitted lockstep checksum (<see cref="World.ComputeChecksum"/>) in canonical form
    /// (<see cref="ChecksumWriter"/>); nothing by default. A simulation mod registers its state here (and through its
    /// <c>[Saved]</c> members): the checksum is pluggable, the original's part first, the mods' after it. core.game writes here
    /// only what the original's checksum hashes, so a match without simulation mods transmits the original's checksum; its own
    /// bookkeeping goes to <see cref="WriteState"/>.
    /// </summary>
    public virtual void WriteChecksum(ChecksumWriter w) { }

    /// <summary>
    /// The system's place in the lockstep checksum (<see cref="World.ComputeChecksum"/>): a system of the original's checksum
    /// takes its item's number in <c>nGame::System::ComputeChecksum</c> S 00784080 (logic-core.md §3.6: 2 the player table,
    /// 3 the village, 4 the settlers, 5 the transport, 6 the military, 7 the navy, 8 the street net, 9 the computer players);
    /// every other system (<see cref="int.MaxValue"/>, the default) writes its part after the original's, in tick order. The
    /// place is fixed: the world reads it once, at its first checksum.
    /// </summary>
    public virtual int ChecksumOrder => int.MaxValue;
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
    /// its operations, its save section and its checksum (the other systems and the replacement call it as before); only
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
    /// checksum, the setting's value does not (a match with every such system off checksums as one without the mod's systems).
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

    internal SimSystem Create()
    {
        var ctor = Type.GetConstructor(Type.EmptyTypes) ?? throw new InvalidOperationException($"{Type.FullName} needs a public constructor without parameters");
        return (SimSystem)ctor.Invoke(null);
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
