using System.Text.RegularExpressions;
using System.Xml.Linq;

namespace Sadk.Engine.Mods;

public enum DependencyKind { Requires, Optional, Incompatible }

public sealed record ModDependency(DependencyKind Kind, string Id, VersionRange Range);

/// <summary>
/// <c>mod.xml</c> (docs/remake/mods.md §3): who a mod is, what it needs, what it brings.
/// </summary>
public sealed partial class ModManifest
{
    public required string Id { get; init; }
    public required SemVer Version { get; init; }
    public string Title { get; init; } = "";
    public string Description { get; init; } = "";
    public IReadOnlyList<string> Authors { get; init; } = Array.Empty<string>();
    public VersionRange Engine { get; init; } = VersionRange.Any;

    /// <summary>
    /// The [binding] flag "changes the simulation".
    /// </summary>
    public bool Simulation { get; init; }

    /// <summary>
    /// On unless the player switches it off (the core mods, mods.md §11a); other mods are off until switched on.
    /// </summary>
    public bool EnabledByDefault { get; init; }
    public IReadOnlyList<ModDependency> Dependencies { get; init; } = Array.Empty<ModDependency>();

    /// <summary>
    /// The mod's assemblies, relative to its folder, in load order: simulation ones (no Godot; the headless runner loads
    /// them too) and client ones (presentation; the game only). A mod may have several of each, core.game its
    /// <c>Core.Game.Simulation</c> and <c>Core.Game.Renderer</c>; another mod uses them through a dependency (mods.md §7.1).
    /// </summary>
    public IReadOnlyList<string> SimulationAssemblies { get; init; } = Array.Empty<string>();
    public IReadOnlyList<string> ClientAssemblies { get; init; } = Array.Empty<string>();

    /// <summary>
    /// <c>allowed</c>, <c>forbidden</c> or <c>manual</c> (mods.md §3).
    /// </summary>
    public string Transfer { get; init; } = "allowed";

    /// <summary>
    /// The oldest version whose saves this version loads.
    /// </summary>
    public SemVer? SaveCompatibleFrom { get; init; }

    [GeneratedRegex("^[a-z0-9][a-z0-9._-]*$")]
    private static partial Regex IdPattern();

    public static bool IsValidId(string id) => IdPattern().IsMatch(id);

    public static ModManifest Parse(string xml, string source)
    {
        XElement root;
        try { root = XDocument.Parse(xml).Root ?? throw new InvalidDataException("empty"); }
        catch (System.Xml.XmlException e) { throw new InvalidDataException($"{source}: {e.Message}", e); }
        if (root.Name.LocalName != "Mod") throw new InvalidDataException($"{source}: the root element must be <Mod>");
        string id = (string?)root.Attribute("id") ?? throw new InvalidDataException($"{source}: <Mod> without id");
        if (!IsValidId(id)) throw new InvalidDataException($"{source}: id \"{id}\" may only use a-z, 0-9, '.', '-', '_'");
        if (!SemVer.TryParse((string?)root.Attribute("version"), out var version))
            throw new InvalidDataException($"{source}: <Mod> needs a version like 1.0.0");
        VersionRange Range(XElement e, string attr)
        {
            var t = (string?)e.Attribute(attr);
            try { return t is null ? VersionRange.Any : VersionRange.Parse(t); }
            catch (FormatException ex) { throw new InvalidDataException($"{source}: {ex.Message}", ex); }
        }
        var deps = new List<ModDependency>();
        foreach (var d in root.Element("Dependencies")?.Elements() ?? Enumerable.Empty<XElement>())
        {
            if (!Enum.TryParse<DependencyKind>(d.Name.LocalName, out var kind))
                throw new InvalidDataException($"{source}: unknown dependency <{d.Name.LocalName}>");
            var did = (string?)d.Attribute("id") ?? throw new InvalidDataException($"{source}: <{kind}> without id");
            deps.Add(new ModDependency(kind, did, Range(d, "version")));
        }
        var engine = root.Element("Engine");
        string? save = (string?)root.Element("SaveCompatible")?.Attribute("from");
        return new ModManifest
        {
            Id = id,
            Version = version,
            Title = (string?)root.Element("Title") ?? id,
            Description = (string?)root.Element("Description") ?? "",
            Authors = root.Element("Authors")?.Elements("Author").Select(a => a.Value).ToList() ?? new List<string>(),
            Engine = engine is null ? VersionRange.Any
                : VersionRange.Parse(string.Join(' ', new[] { (string?)engine.Attribute("min") is { } min ? ">=" + min : null,
                                                             (string?)engine.Attribute("max") is { } max ? (max.Contains('*') || max.Contains('x') ? max : "<=" + max) : null }
                                                    .OfType<string>().DefaultIfEmpty("*"))),
            Simulation = bool.TryParse((string?)root.Element("Simulation"), out var sim) && sim,
            EnabledByDefault = bool.TryParse((string?)root.Element("EnabledByDefault"), out var on) && on,
            Dependencies = deps,
            SimulationAssemblies = root.Element("Assemblies")?.Elements("Simulation").Select(e => e.Value.Trim()).ToList() ?? new List<string>(),
            ClientAssemblies = root.Element("Assemblies")?.Elements("Client").Select(e => e.Value.Trim()).ToList() ?? new List<string>(),
            Transfer = (string?)root.Element("Transfer") ?? "allowed",
            SaveCompatibleFrom = SemVer.TryParse(save, out var sv) ? sv : null,
        };
    }

    public override string ToString() => $"{Id} {Version}";
}
