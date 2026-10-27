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
/// A group of fields of a definition (architecture §5: <c>b.Production.WorkTicks</c>), or a component a mod adds.
/// </summary>
[ModApi]
public abstract class DefSection : Freezable
{
    /// <summary>
    /// Checks the section once at the freeze; <c>owner</c> is the definition it belongs to. Called for components; a
    /// definition that wants its own sections checked calls this from its <c>Validate</c>.
    /// </summary>
    public virtual void Validate(ValidationContext ctx, Def owner) { }
}

/// <summary>
/// A component definition a mod attaches to an existing type (architecture §3, level 2: "add components to existing
/// types"): the parameters on the type; its per-instance state is created by the simulation.
/// </summary>
[ModApi]
public abstract class ComponentDef : DefSection { }

/// <summary>
/// The definition object of a registry entry (architecture §5: type and instance are separate; this is the type).
/// Fields are plain properties or sections; values are never <c>const</c>. The registry walks the public properties by
/// reflection: references are resolved, everything is frozen and checksummed, <c>[Presentation]</c> fields excepted.
/// </summary>
[ModApi]
public abstract class Def : Freezable
{
    /// <summary>
    /// The entry this definition belongs to; set by <c>Registry.Define</c>.
    /// </summary>
    [RegistryIgnore]
    public RegistryEntry? Entry { get; internal set; }

    /// <summary>
    /// Components added by mods, in the order they were added.
    /// </summary>
    public DefList<ComponentDef> Components { get; } = new();

    public void Add(ComponentDef component) => Components.Add(component);

    public T Get<T>() where T : ComponentDef =>
        TryGet<T>(out var c) ? c : throw new KeyNotFoundException($"{Entry} has no component {typeof(T).Name}");

    public bool TryGet<T>(out T component) where T : ComponentDef
    {
        foreach (var c in Components)
            if (c is T t)
            {
                component = t;
                return true;
            }
        component = null!;
        return false;
    }

    /// <summary>
    /// Checks the definition once at the freeze, after every reference is resolved (mods.md §6.5 step 3). The
    /// default validates the components.
    /// </summary>
    public virtual void Validate(ValidationContext ctx)
    {
        foreach (var c in Components) c.Validate(ctx, this);
    }

    public override string ToString() => Entry?.ToString() ?? GetType().Name;
}

/// <summary>
/// What <c>Validate</c> reports into. Errors stop the freeze; warnings are kept in <c>Registry.Warnings</c>.
/// </summary>
[ModApi]
public sealed class ValidationContext
{
    internal readonly List<string> Errors = new();
    internal readonly List<string> Warnings = new();

    internal ValidationContext(Registry registry) => Registry = registry;

    public Registry Registry { get; }

    /// <summary>
    /// The entry being validated.
    /// </summary>
    public RegistryEntry Entry { get; internal set; } = null!;

    public void Error(string message) => Errors.Add($"{Entry.Owner}: {Entry}: {message}");

    public void Warning(string message) => Warnings.Add($"{Entry.Owner}: {Entry}: {message}");
}
