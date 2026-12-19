using System.Text.RegularExpressions;
using System.Xml.Linq;

namespace Sadk.Engine.Mods;

public enum DependencyKind { Requires, Optional, Incompatible }

public sealed record ModDependency(DependencyKind Kind, string Id, VersionRange Range);

/// <summary>
/// A source part of a mod (docs/remake/mods.md §7.5): the <c>.cs</c> files under <see cref="Folder"/> (relative to the mod's
/// folder, with <c>/</c>), compiled at start-up into one assembly named <see cref="Name"/>. A file under a nested folder that
/// another part of the mod declares belongs to that part; files under a <c>bin/</c> or <c>obj/</c> folder are left out.
/// </summary>
public sealed record SourcePart(string Name, string Folder);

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
    /// On unless the player switches it off (tools.assetbrowser, mods.md §11a); other mods are off until switched on. The built-in
    /// base game (<see cref="ModOrigin.BuiltIn"/>) is always on and needs no flag.
    /// </summary>
    public bool EnabledByDefault { get; init; }
    public IReadOnlyList<ModDependency> Dependencies { get; init; } = Array.Empty<ModDependency>();

    /// <summary>
    /// The mods this one is loaded before when they are in the set (<c>&lt;LoadBefore id="…"/&gt;</c> under
    /// <c>&lt;Dependencies&gt;</c>, mods.md §5): an edge of the load order and nothing else, so the other mod's layers, rules and
    /// data stage come after this one's (it wraps this mod's rules, its files shadow this mod's) without either depending on the
    /// other. A mod not in the set is no error.
    /// </summary>
    public IReadOnlyList<string> LoadBefore { get; init; } = Array.Empty<string>();

    /// <summary>
    /// The mod's assemblies, relative to its folder, in load order: simulation ones (no Godot; the headless runner loads
    /// them too) and client ones (presentation; the game only). A mod may have several of each; another mod
    /// uses them through a dependency (mods.md §7.1). A built-in mod names the game's own assemblies by file name
    /// (<c>Sadk.Simulation.dll</c>), which are in the engine's load context, not in its folder.
    /// </summary>
    public IReadOnlyList<string> SimulationAssemblies { get; init; } = Array.Empty<string>();
    public IReadOnlyList<string> ClientAssemblies { get; init; } = Array.Empty<string>();

    /// <summary>
    /// The mod's source parts (mods.md §7.5): <c>&lt;SimulationSources name="Salzfeld"&gt;src/&lt;/SimulationSources&gt;</c> and
    /// <c>&lt;ClientSources&gt;</c> under <c>&lt;Assemblies&gt;</c>, compiled by the game at start-up and then loaded like the
    /// assemblies of the same side, after them. Without a <c>name</c> a simulation part is named after the mod's id, a client
    /// part after the id with <c>.client</c>.
    /// </summary>
    public IReadOnlyList<SourcePart> SimulationSources { get; init; } = Array.Empty<SourcePart>();
    public IReadOnlyList<SourcePart> ClientSources { get; init; } = Array.Empty<SourcePart>();

    /// <summary>
    /// Whether the mod has simulation code: a simulation assembly or a simulation source part.
    /// </summary>
    public bool HasSimulationCode => SimulationAssemblies.Count > 0 || SimulationSources.Count > 0;

    /// <summary>
    /// Whether the mod has client code: a client assembly or a client source part.
    /// </summary>
    public bool HasClientCode => ClientAssemblies.Count > 0 || ClientSources.Count > 0;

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

    [GeneratedRegex("^[A-Za-z0-9_][A-Za-z0-9._-]*$")]
    private static partial Regex AssemblyNamePattern();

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
        var loadBefore = new List<string>();
        foreach (var d in root.Element("Dependencies")?.Elements() ?? Enumerable.Empty<XElement>())
        {
            if (d.Name.LocalName == "LoadBefore")
            {
                var before = (string?)d.Attribute("id") ?? throw new InvalidDataException($"{source}: <LoadBefore> without id");
                if (before == id) throw new InvalidDataException($"{source}: <LoadBefore id=\"{id}\"> names the mod itself");
                if (!loadBefore.Contains(before)) loadBefore.Add(before);
                continue;
            }
            if (!Enum.TryParse<DependencyKind>(d.Name.LocalName, out var kind))
                throw new InvalidDataException($"{source}: unknown dependency <{d.Name.LocalName}>");
            var did = (string?)d.Attribute("id") ?? throw new InvalidDataException($"{source}: <{kind}> without id");
            deps.Add(new ModDependency(kind, did, Range(d, "version")));
        }
        var assemblies = root.Element("Assemblies");
        List<SourcePart> Sources(string element, string defaultName)
        {
            var parts = new List<SourcePart>();
            foreach (var e in assemblies?.Elements(element) ?? Enumerable.Empty<XElement>())
            {
                string folder;
                try { folder = Sadk.Engine.Assets.LogicalPath.Normalize(e.Value).TrimEnd('/'); }
                catch (ArgumentException) { folder = ""; }
                if (folder.Length == 0 || Path.IsPathRooted(e.Value.Trim()))
                    throw new InvalidDataException($"{source}: <{element}> names \"{e.Value.Trim()}\"; it names a folder inside the mod, like src/");
                var name = ((string?)e.Attribute("name"))?.Trim() is { Length: > 0 } n ? n : defaultName;
                if (!AssemblyNamePattern().IsMatch(name))
                    throw new InvalidDataException($"{source}: <{element} name=\"{name}\"> may only use A-Z, a-z, 0-9, '.', '-', '_'");
                parts.Add(new SourcePart(name, folder + "/"));
            }
            return parts;
        }
        var simulationSources = Sources("SimulationSources", id);
        var clientSources = Sources("ClientSources", id + ".client");
        var names = simulationSources.Concat(clientSources).Select(p => p.Name).ToList();
        if (names.Distinct(StringComparer.OrdinalIgnoreCase).Count() != names.Count)
            throw new InvalidDataException($"{source}: two source parts with the same assembly name; give each its own name=\"...\"");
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
            EnabledByDefault = bool.TryParse((string?)root.Element("EnabledByDefault"), out var on) && on,
            Dependencies = deps,
            LoadBefore = loadBefore,
            SimulationAssemblies = assemblies?.Elements("Simulation").Select(e => e.Value.Trim()).ToList() ?? new List<string>(),
            ClientAssemblies = assemblies?.Elements("Client").Select(e => e.Value.Trim()).ToList() ?? new List<string>(),
            SimulationSources = simulationSources,
            ClientSources = clientSources,
            Transfer = (string?)root.Element("Transfer") ?? "allowed",
            SaveCompatibleFrom = SemVer.TryParse(save, out var sv) ? sv : null,
        };
    }

    public override string ToString() => $"{Id} {Version}";
}
