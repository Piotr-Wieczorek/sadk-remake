namespace Sadk.Engine.Registry;

/// A field that only presentation reads (a gfx name, a texture, a minimap colour): walked for references, but not
/// part of the registry checksum (mods.md §6.5). On a definition class, the whole definition is presentation (sounds).
[AttributeUsage(AttributeTargets.Property | AttributeTargets.Class, Inherited = true)]
public sealed class PresentationAttribute : Attribute { }

/// A property the registry does not walk at all: no references, no freezing, no checksum (back-pointers, caches).
[AttributeUsage(AttributeTargets.Property, Inherited = true)]
public sealed class RegistryIgnoreAttribute : Attribute { }

/// Writing to a definition after the freeze (mods.md §6.5: read-only for the rest of the process).
public sealed class RegistryFrozenException : InvalidOperationException
{
    public RegistryFrozenException(string what) : base($"the registry is frozen: {what} cannot change") { }
}

/// Something of the registry that becomes read-only at the freeze: definitions, their sections and collections. The
/// freeze walks every definition and marks what it reaches; setters go through `Set`, collections check on every write.
public abstract class Freezable
{
    [RegistryIgnore]
    public bool IsFrozen { get; private set; }

    internal void MarkFrozen() => IsFrozen = true;

    protected void ThrowIfFrozen()
    {
        if (IsFrozen) throw new RegistryFrozenException(GetType().Name);
    }

    /// The setter of every definition field: refuses writes after the freeze.
    protected void Set<T>(ref T field, T value)
    {
        ThrowIfFrozen();
        field = value;
    }
}

/// A group of fields of a definition (architecture §5: `b.Production.WorkTicks`), or a component a mod adds.
public abstract class DefSection : Freezable
{
    /// Checks the section once at the freeze; `owner` is the definition it belongs to. Called for components; a
    /// definition that wants its own sections checked calls this from its `Validate`.
    public virtual void Validate(ValidationContext ctx, Def owner) { }
}

/// A component definition a mod attaches to an existing type (architecture §3, level 2: "add components to existing
/// types"): the parameters on the type; its per-instance state is created by the simulation.
public abstract class ComponentDef : DefSection { }

/// The definition object of a registry entry (architecture §5: type and instance are separate; this is the type).
/// Fields are plain properties or sections; values are never `const`. The registry walks the public properties by
/// reflection: references are resolved, everything is frozen and checksummed, `[Presentation]` fields excepted.
public abstract class Def : Freezable
{
    /// The entry this definition belongs to; set by `Registry.Define`.
    [RegistryIgnore]
    public RegistryEntry? Entry { get; internal set; }

    /// Components added by mods, in the order they were added.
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

    /// Checks the definition once at the freeze, after every reference is resolved (mods.md §6.5 step 3). The
    /// default validates the components.
    public virtual void Validate(ValidationContext ctx)
    {
        foreach (var c in Components) c.Validate(ctx, this);
    }

    public override string ToString() => Entry?.ToString() ?? GetType().Name;
}

/// What `Validate` reports into. Errors stop the freeze; warnings are kept in `Registry.Warnings`.
public sealed class ValidationContext
{
    internal readonly List<string> Errors = new();
    internal readonly List<string> Warnings = new();

    internal ValidationContext(Registry registry) => Registry = registry;

    public Registry Registry { get; }

    /// The entry being validated.
    public RegistryEntry Entry { get; internal set; } = null!;

    public void Error(string message) => Errors.Add($"{Entry.Owner}: {Entry}: {message}");

    public void Warning(string message) => Warnings.Add($"{Entry.Owner}: {Entry}: {message}");
}
