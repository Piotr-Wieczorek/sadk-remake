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
    /// The system's state in canonical form (<see cref="ChecksumWriter"/>); nothing by default.
    /// </summary>
    public virtual void WriteChecksum(ChecksumWriter w) { }
}

/// <summary>
/// Declares a system (the binding architecture §7): systems are registered by position, relative to named systems, and
/// ambiguous orders are refused. <c>After</c> and <c>Before</c> name systems that run before and after this one; the order
/// of all systems of a mod set must follow from these constraints alone (exactly one system without a predecessor at
/// every step), else the mod set does not load and the message names the systems whose order is open. A mod inserts a
/// system between two neighbours by naming both: <c>[SimSystem("brewery.yeast", After = "core.game.village", Before =
/// "core.game.streetnet")]</c>. The id is namespaced like a command's.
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
    /// A bool <see cref="Mods.SettingScope.Startup"/> setting (a name without a dot is the mod's own) that switches the system, as
    /// <see cref="RuleAttribute.Setting"/> switches a rule: while it is false the system is not declared, as if the mod had
    /// none (no tick, no state, not in the match's record of systems), so the other systems are placed relative to systems
    /// that are always there.
    /// </summary>
    public string? Setting { get; set; }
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

    internal SimSystem Create()
    {
        var ctor = Type.GetConstructor(Type.EmptyTypes) ?? throw new InvalidOperationException($"{Type.FullName} needs a public constructor without parameters");
        return (SimSystem)ctor.Invoke(null);
    }
}
