using Sadk.Engine.Content;

namespace Sadk.Engine.Registry;

/// <summary>
/// A field that only presentation reads (a gfx name, a texture, a minimap colour): walked for references, but not
/// part of the registry checksum (mods.md §6.5). On a definition class, the whole definition is presentation (sounds).
/// </summary>
[ModApi]
[AttributeUsage(AttributeTargets.Property | AttributeTargets.Class, Inherited = true)]
public sealed class PresentationAttribute : Attribute { }

/// <summary>
/// A property the registry does not walk at all: no references, no freezing, no checksum (back-pointers, caches).
/// </summary>
[ModApi]
[AttributeUsage(AttributeTargets.Property, Inherited = true)]
public sealed class RegistryIgnoreAttribute : Attribute { }

/// <summary>
/// A field the registry checksum's canonical form leaves out while it is empty (null, an empty string or collection, a
/// zero or false value, or a section whose own fields are all empty): a field the remake adds to a definition of the
/// original (a building's placement rules) thereby leaves every base record's canonical form, and so the registry
/// checksum, as it was (mods.md §6.5). Once the field holds something it is written like any other.
/// </summary>
[ModApi]
[AttributeUsage(AttributeTargets.Property, Inherited = true)]
public sealed class OmitWhenEmptyAttribute : Attribute { }

/// <summary>
/// A field the registry checksum's canonical form leaves out while it holds what a new instance of its definition or section
/// holds: the executable's own defaults, written as the field's initial values (a section of constants the original keeps in
/// its code, <c>MilitaryConfigDef.Limits</c>). The base game's records stay as they were while every value is the
/// executable's; once a mod changes one, the field is written like any other (docs/remake/mod-api.md M1, "defaults as data").
/// </summary>
[ModApi(Since = "0.4")]
[AttributeUsage(AttributeTargets.Property, Inherited = true)]
public sealed class OmitWhenDefaultAttribute : Attribute { }

/// <summary>
/// Writing to a definition after the freeze (mods.md §6.5: read-only for the rest of the process).
/// </summary>
public sealed class RegistryFrozenException : InvalidOperationException
{
    public RegistryFrozenException(string what) : base($"the registry is frozen: {what} cannot change") { }
}

/// <summary>
/// Something of the registry that becomes read-only at the freeze: definitions, their sections and collections. The
/// freeze walks every definition and marks what it reaches; setters go through <c>Set</c>, collections check on every write.
/// </summary>
[ModApi]
public abstract class Freezable
{
    [RegistryIgnore]
    public bool IsFrozen { get; private set; }

    internal void MarkFrozen() => IsFrozen = true;

    protected void ThrowIfFrozen()
    {
        if (IsFrozen) throw new RegistryFrozenException(GetType().Name);
    }

    /// <summary>
    /// The setter of every definition field: refuses writes after the freeze.
    /// </summary>
    protected void Set<T>(ref T field, T value)
    {
        ThrowIfFrozen();
        field = value;
    }
}

/// <summary>
/// A group of fields of a definition (architecture §5: <c>b.Production.WorkTicks</c>), or a section code attaches
/// (<see cref="AttachedSection"/>).
/// </summary>
[ModApi]
public abstract class DefSection : Freezable
{
    /// <summary>
    /// Checks the section once at the freeze; <c>owner</c> is the definition it belongs to. Called for attached sections; a
    /// definition that wants its own sections checked calls this from its <c>Validate</c>.
    /// </summary>
    public virtual void Validate(ValidationContext ctx, Def owner) { }
}

/// <summary>
/// A typed section code attaches to an existing definition (architecture §3, level 2: "add data to existing types"; core.game's
/// <c>GoodRulesDef</c>, the rules the original ties to literal good ids): data only, found by its type
/// (<see cref="Def.TryGet{T}"/>). A component with a state per instance is a named use in <see cref="Def.Components"/>.
/// </summary>
[ModApi]
public abstract class AttachedSection : DefSection { }

/// <summary>
/// The name the registry checksum's canonical form writes a member under, instead of the property's name, and sorts it by
/// (mods.md §6.5): a member renamed in code keeps every record's canonical form, and so the checksum, as it was. Two members
/// under one canonical name are written in the order of their property names.
/// </summary>
[ModApi]
[AttributeUsage(AttributeTargets.Property, Inherited = true)]
public sealed class CanonicalNameAttribute(string name) : Attribute
{
    public string Name { get; } = name;
}

/// <summary>
/// The definition object of a registry entry (architecture §5: type and instance are separate; this is the type).
/// Fields are plain properties or sections; values are never <c>const</c>. The registry walks the public properties by
/// reflection: references are resolved, everything is frozen and checksummed, <c>[Presentation]</c> fields excepted.
/// </summary>
[ModApi]
[Simulation.ReadModel.SharedWithFrames]
public abstract class Def : Freezable
{
    /// <summary>
    /// The entry this definition belongs to; set by <c>Registry.Define</c>.
    /// </summary>
    [RegistryIgnore]
    public RegistryEntry? Entry { get; internal set; }

    /// <summary>
    /// The components of the type by name (mods.md §14.2), in their written order: each a use of a component type
    /// (<c>IComponentType</c>, registered by name; <c>&lt;Components&gt;&lt;Component use="brewery.yeast" limit="6"/&gt;&lt;/Components&gt;</c>)
    /// with its parameters, of which the simulation makes one state per instance. Building types only so far. Empty for every
    /// type of the original, whose canonical form it leaves as it was.
    /// </summary>
    [OmitWhenEmpty]
    [SlotOf(Simulation.ComponentTypes.Registry, What = "component", Unknown = "unknown component type '{name}'", Unique = true)]
    public DefList<SlotUse> Components { get; } = new();

    /// <summary>
    /// The typed sections code attached (<see cref="AttachedSection"/>), in the order they were added. The canonical form
    /// writes them under the name <c>Components</c> (<see cref="CanonicalNameAttribute"/>), which keeps the base records'
    /// canonical form and the base game's registry checksum.
    /// </summary>
    [CanonicalName("Components")]
    public DefList<AttachedSection> Attached { get; } = new();

    public void Add(AttachedSection section) => Attached.Add(section);

    public T Get<T>() where T : AttachedSection =>
        TryGet<T>(out var c) ? c : throw new KeyNotFoundException($"{Entry} has no section {typeof(T).Name}");

    public bool TryGet<T>(out T section) where T : AttachedSection
    {
        foreach (var c in Attached)
            if (c is T t)
            {
                section = t;
                return true;
            }
        section = null!;
        return false;
    }

    /// <summary>
    /// Checks the definition once at the freeze, after every reference is resolved (mods.md §6.5 step 3). The
    /// default validates the attached sections.
    /// </summary>
    public virtual void Validate(ValidationContext ctx)
    {
        foreach (var c in Attached) c.Validate(ctx, this);
    }

    public override string ToString() => Entry?.ToString() ?? GetType().Name;
}

/// <summary>
/// What <c>Validate</c> reports into. Errors stop the freeze; warnings are kept in <c>Registry.Warnings</c>.
/// </summary>
[ModApi]
public sealed class ValidationContext
{
    internal readonly Diagnostics Reported = new();

    internal ValidationContext(Registry registry) => Registry = registry;

    public Registry Registry { get; }

    /// <summary>
    /// The entry being validated.
    /// </summary>
    public RegistryEntry Entry { get; internal set; } = null!;

    public void Error(string message) => Reported.Error(Entry.Owner, message, Entry.ToString());

    public void Warning(string message) => Reported.Warning(Entry.Owner, message, Entry.ToString());
}
