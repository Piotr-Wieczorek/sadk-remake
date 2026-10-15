using System.Reflection;

namespace Sadk.Engine.Registry;

/// A kind of registry entry (`building`, `good`, `tribe`, …; mods.md §6.4). The set is open: `base` registers its
/// kinds, mods may add their own. The engine itself knows none (architecture §3).
public sealed class RegistryKind
{
    internal readonly List<RegistryEntry> entries = new();
    internal readonly Dictionary<string, RegistryEntry> byKey = new(StringComparer.Ordinal);
    internal readonly Dictionary<int, RegistryEntry> byId = new();
    internal RegistryEntry[]? byIdOrder;

    internal RegistryKind(string name, Type definitionType, string owner, bool orderedByOriginalId)
    {
        Name = name;
        DefinitionType = definitionType;
        Owner = owner;
        OrderedByOriginalId = orderedByOriginalId;
        IsPresentation = definitionType.GetCustomAttribute<PresentationAttribute>() is not null;
    }

    public string Name { get; }

    /// Every definition of the kind is an instance of this type (or a subclass a mod defines).
    public Type DefinitionType { get; }

    /// The mod that registered the kind.
    public string Owner { get; }

    /// The original iterates this table in signed id order (every `std::map<int, T>` of `PropertiesDb`,
    /// properties-data.md §2.1, §8); the freeze then keeps that order as a second list (mods.md §6.5 step 2).
    public bool OrderedByOriginalId { get; }

    /// Only presentation reads the kind (the definition type is `[Presentation]`): left out of the checksum.
    public bool IsPresentation { get; }

    /// The entries in definition order (for `base`, the original's create order).
    public IReadOnlyList<RegistryEntry> Entries => entries;

    public override string ToString() => Name;
}

/// One entry of the registry: a kind, a key unique within the kind, the original's id where there is one, the mod
/// that defined it, and its definition (mods.md §6.4).
public sealed class RegistryEntry
{
    internal RegistryEntry(RegistryKind kind, string key, int? originalId, string owner, Def definition)
    {
        Kind = kind;
        Key = key;
        OriginalId = originalId;
        Owner = owner;
        Definition = definition;
    }

    public RegistryKind Kind { get; }

    /// `base`: the global the property scripts assign the id to (`brauhaus`), else `<kind>_<hex id>`; mods:
    /// `<mod id>.<name>` by convention.
    public string Key { get; internal set; }

    /// The original's id (signed 32 bit): stored in maps and saves (properties-data.md §2.2). None for entries a mod
    /// defines without one.
    public int? OriginalId { get; }

    /// The mod that defined the entry.
    public string Owner { get; }

    public Def Definition { get; internal set; }

    /// Dense runtime index in definition order within the kind; -1 before the freeze.
    public int Index { get; internal set; } = -1;

    /// Position in the kind's signed-original-id order (entries without an id after all others, in definition
    /// order); -1 before the freeze or for kinds not ordered by id.
    public int OriginalIdIndex { get; internal set; } = -1;

    /// SHA-256 of the entry's canonical serialisation (hex); empty before the freeze and for presentation kinds.
    /// Peers compare these to name the first differing entry (mods.md §6.5 step 4).
    public string Checksum { get; internal set; } = "";

    public T As<T>() where T : Def =>
        Definition as T ?? throw new InvalidCastException($"{this} is a {Definition.GetType().Name}, not a {typeof(T).Name}");

    public override string ToString() => $"{Kind.Name} '{Key}'";
}

/// Errors of the data stage or the freeze; `Errors` holds one line per problem, each naming the mod and the entry.
public sealed class RegistryException : Exception
{
    public RegistryException(string message) : this(new[] { message }) { }

    public RegistryException(IReadOnlyList<string> errors)
        : base(errors.Count == 1 ? errors[0] : $"{errors.Count} registry errors:\n  " + string.Join("\n  ", errors.Take(50)))
        => Errors = errors;

    public IReadOnlyList<string> Errors { get; }
}
