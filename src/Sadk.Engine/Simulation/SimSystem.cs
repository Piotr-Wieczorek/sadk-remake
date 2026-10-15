namespace Sadk.Engine.Simulation;

/// <summary>
/// One step of the logic tick (docs/remake/sim-boundary.md §5.2; logic-core.md §4.2): the world makes one object of each
/// declared system and calls <see cref="Update"/> once per tick, in the fixed order of the declarations
/// (<see cref="SimSystemAttribute"/>). A system holds its own state, writes it into the checksum and offers read-only views
/// by implementing view interfaces (<see cref="World.View{TView}"/>).
/// </summary>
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
    /// After every system of the world exists, in their order, before the first tick.
    /// </summary>
    public virtual void Start(MatchSetup setup) { }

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
[AttributeUsage(AttributeTargets.Class, Inherited = false)]
public sealed class SimSystemAttribute : Attribute
{
    public SimSystemAttribute(string id) => Id = id;
    public string Id { get; }
    public string? After { get; set; }
    public string? Before { get; set; }
}

/// <summary>
/// A declared system: its id, owner, class and constraints.
/// </summary>
public sealed record SystemType(string Id, string Owner, Type Type, string? After, string? Before)
{
    internal SimSystem Create()
    {
        var ctor = Type.GetConstructor(Type.EmptyTypes) ?? throw new InvalidOperationException($"{Type.FullName} needs a public constructor without parameters");
        return (SimSystem)ctor.Invoke(null);
    }
}
