using System.Reflection;
using Sadk.Engine.Simulation;

namespace Sadk.Engine.Mods;

/// <summary>
/// A loaded mod whose code uses deprecated attribute names (<see cref="DeprecatedNames"/>): its id and title, and the names as
/// code writes them (<c>Rule</c>, <c>WorkBehaviour</c>), sorted.
/// </summary>
[ModApi(Since = "0.4")]
public sealed record DeprecatedMod(string Id, string Title, IReadOnlyList<string> Names);

/// <summary>
/// The deprecated attribute names of the slots (docs/remake/mods.md §14): <c>[GameRule]</c> and <c>[NamedContract]</c> on a
/// contract interface are <c>[Slot]</c>'s old names, <c>[Rule]</c>, <c>[Named]</c> and the attributes derived from it
/// (<c>[WorkBehaviour]</c>, <c>[PlacementRule]</c>, …) are <c>[SlotImplementation]</c>'s. A mod that uses them loads and runs
/// in this version. The mod set records which of its mods do (<see cref="ModSet.Deprecations"/>): the load logs each (a
/// headless run prints it), and the game's start names them in its message box about mods (<see cref="TextKey"/>, after the
/// mods left out, <see cref="LeftOutMod"/>), which says they will not work in a future version.
/// </summary>
[ModApi(Since = "0.4")]
public sealed class DeprecatedNames
{
    /// <summary>
    /// The compiler diagnostic of the deprecated names (<c>docs/development.md</c> "Versions").
    /// </summary>
    public const string DiagnosticId = "SADK0005";

    internal const string RuleContract = "renamed [Slot(\"area.decision\")] (Sadk.Engine.Simulation.SlotAttribute); the old name stops working in a future version";
    internal const string RuleImplementation = "renamed [SlotImplementation] (Sadk.Engine.Simulation.SlotImplementationAttribute); the old name stops working in a future version";
    internal const string PieceContract = "renamed [Slot(\"registry\", Pieces = true)] (Sadk.Engine.Simulation.SlotAttribute); the old name stops working in a future version";
    internal const string PieceImplementation = "renamed [SlotImplementation(\"name\")] (Sadk.Engine.Simulation.SlotImplementationAttribute); the old name stops working in a future version";

    /// <summary>
    /// The message of a contract's own deprecated attribute (core.game's <c>[WorkBehaviour]</c>).
    /// </summary>
    public const string DerivedImplementation = "use [SlotImplementation(\"name\")] (Sadk.Engine.Simulation.SlotImplementationAttribute); the old name stops working in a future version";

    /// <summary>
    /// The text key of the start's message (the engine's texts), in which <c>{0}</c> stands for <see cref="Titles"/>.
    /// </summary>
    public const string TextKey = "!engine.modsdeprecated";

    /// <summary>
    /// Nothing deprecated in use.
    /// </summary>
    public static DeprecatedNames None { get; } = new(Array.Empty<DeprecatedMod>());

    public DeprecatedNames(IReadOnlyList<DeprecatedMod> mods) => Mods = mods;

    /// <summary>
    /// The mods of the set that use deprecated names, in load order; the built-in mods are never among them.
    /// </summary>
    public IReadOnlyList<DeprecatedMod> Mods { get; }

    /// <summary>
    /// The mods' titles, one per line, as the start's message lists them.
    /// </summary>
    public string Titles => string.Join("\n", Mods.Select(m => m.Title));

    /// <summary>
    /// One line per mod, as the load logs it and a headless run prints it.
    /// </summary>
    public IEnumerable<string> LogLines() => Mods.Select(m =>
        $"{m.Id} uses deprecated attribute names ({string.Join(", ", m.Names.Select(n => $"[{n}]"))}): it runs in this version and will not work in a future one ([Slot] and [SlotImplementation] replace them)");

    /// <summary>
    /// The deprecated attribute names the types of <paramref name="assemblies"/> carry, as code writes them, sorted; empty
    /// when there are none. Attributes are read as data: nothing of the mod runs.
    /// </summary>
#pragma warning disable SADK0005 // the deprecated names are what is looked for
    public static IReadOnlyList<string> UsedBy(IEnumerable<Assembly> assemblies)
    {
        var names = new SortedSet<string>(StringComparer.Ordinal);
        foreach (var asm in assemblies)
            foreach (var t in AssemblyTypes.LoadableTypes(asm))
            {
                IList<CustomAttributeData> data;
                try { data = t.GetCustomAttributesData(); }
                catch (Exception e) when (e is TypeLoadException or FileNotFoundException or CustomAttributeFormatException) { continue; }
                foreach (var a in data)
                {
                    Type type;
                    try { type = a.AttributeType; }
                    catch (Exception e) when (e is TypeLoadException or FileNotFoundException) { continue; }
                    if (type == typeof(GameRuleAttribute) || type == typeof(RuleAttribute) || type == typeof(NamedContractAttribute)
                        || typeof(NamedAttribute).IsAssignableFrom(type))
                        names.Add(type.Name.EndsWith("Attribute", StringComparison.Ordinal) ? type.Name[..^9] : type.Name);
                }
            }
        return names.ToList();
    }
#pragma warning restore SADK0005
}
