using System.Reflection;

namespace Sadk.Engine.Registry;

/// <summary>
/// A kind of registry entry (<c>building</c>, <c>good</c>, <c>tribe</c>, …; mods.md §6.4). The set is open: <c>base</c> registers its
/// kinds, mods may add their own. The engine itself knows none (architecture §3).
/// </summary>
[ModApi]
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

    /// <summary>
    /// Every definition of the kind is an instance of this type (or a subclass a mod defines).
    /// </summary>
    public Type DefinitionType { get; }

    /// <summary>
    /// The mod that registered the kind.
    /// </summary>
    public string Owner { get; }

    /// <summary>
    /// The original iterates this table in signed id order (every <c>std::map&lt;int, T&gt;</c> of <c>PropertiesDb</c>,
    /// properties-data.md §2.1, §8); the freeze then keeps that order as a second list (mods.md §6.5 step 2).
    /// </summary>
    public bool OrderedByOriginalId { get; }

    /// <summary>
    /// Only presentation reads the kind (the definition type is <c>[Presentation]</c>): left out of the checksum.
    /// </summary>
    public bool IsPresentation { get; }

    /// <summary>
    /// The entries in definition order (for <c>base</c>, the original's create order).
    /// </summary>
    public IReadOnlyList<RegistryEntry> Entries => entries;

    public override string ToString() => Name;
}

/// <summary>
/// One entry of the registry: a kind, a key unique within the kind, its id (the original's where there is one), the
/// mod that defined it, and its definition (mods.md §6.4).
/// </summary>
[ModApi]
[Simulation.ReadModel.SharedWithFrames]
public sealed class RegistryEntry
{
    internal RegistryEntry(RegistryKind kind, string key, int? originalId, string owner, Def definition)
    {
        Kind = kind;
        Key = key;
        OriginalId = originalId;
        id = originalId;
        Owner = owner;
        Definition = definition;
    }

    public RegistryKind Kind { get; }

    /// <summary>
    /// <c>base</c>: the global the property scripts assign the id to (<c>brauhaus</c>), else <c>&lt;kind&gt;_&lt;hex id&gt;</c>; mods:
    /// <c>&lt;mod id&gt;.&lt;name&gt;</c> by convention.
    /// </summary>
    public string Key { get; internal set; }

    int? id;

    /// <summary>
    /// The original's id (signed 32 bit, properties-data.md §2.2). None for entries a mod defines without one; those get
    /// their <see cref="Id"/> at the freeze.
    /// </summary>
    public int? OriginalId { get; }

    /// <summary>
    /// The entry's id (signed 32 bit): what maps, saves, commands and every rule that keys on an id use. The original's
    /// id where there is one; for an entry a mod defines without one, assigned at the freeze from its key with the
    /// scheme of a mod command's wire id (<see cref="Sadk.Engine.Simulation.CommandType.HashWireId"/>), the same on every
    /// peer with the same mod set (mods.md §6.4). Before the freeze such an entry has none and reading it throws.
    /// </summary>
    public int Id
    {
        get => id ?? throw new InvalidOperationException($"{this} gets its id at the registry freeze");
        internal set => id = value;
    }

    /// <summary>
    /// <see cref="Id"/>, or none before the freeze gave an entry without an original id its own.
    /// </summary>
    internal int? IdIfAssigned => id;

    /// <summary>
    /// The mod that defined the entry.
    /// </summary>
    public string Owner { get; }

    public Def Definition { get; internal set; }

    /// <summary>
    /// Dense runtime index in definition order within the kind; -1 before the freeze.
    /// </summary>
    public int Index { get; internal set; } = -1;

    /// <summary>
    /// Position in the kind's signed <see cref="Id"/> order; -1 before the freeze or for kinds not ordered by id.
    /// </summary>
    public int IdIndex { get; internal set; } = -1;

    /// <summary>
    /// SHA-256 of the entry's canonical serialisation (hex); empty before the freeze and for presentation kinds.
    /// Peers compare these to name the first differing entry (mods.md §6.5 step 4).
    /// </summary>
    public string Checksum { get; internal set; } = "";

    public T As<T>() where T : Def =>
        Definition as T ?? throw new InvalidCastException($"{this} is a {Definition.GetType().Name}, not a {typeof(T).Name}");

    public override string ToString() => $"{Kind.Name} '{Key}'";
}

/// <summary>
/// Errors of the data stage or the freeze; <c>Errors</c> holds one diagnostic per problem, each naming the mod (its owner)
/// and the entry (its source).
/// </summary>
[ModApi]
public sealed class RegistryException : Exception
{
    public RegistryException(string message) : this(new[] { new Diagnostic("", DiagnosticSeverity.Error, null, message) }) { }

    public RegistryException(IReadOnlyList<Diagnostic> errors)
        : base(errors.Count == 1 ? errors[0].ToString() : $"{errors.Count} registry errors:\n  " + string.Join("\n  ", errors.Take(50)))
        => Errors = errors;

    public IReadOnlyList<Diagnostic> Errors { get; }
}
