using Sadk.Engine;
using Sadk.Engine.Mods;

namespace Sadk.Convert;

/// <summary>
/// A kind of conversion job (docs/remake/assets.md §4.2): its name (the job kind, <see cref="ConversionJob.Kind"/>), the
/// version of its output and the factory that hands it its source files. Raising the version converts every job of the kind
/// again at the next start, and nothing else. A mod's kind is named <c>&lt;mod id&gt;.…</c>.
/// <code><![CDATA[
/// ctx.Register(ConversionKinds.Registry, "mymod.presets", new ConversionKind("mymod.presets", 1, new PresetFactory()));
/// ]]></code>
/// </summary>
/// <param name="Name">the job kind, as the record names it</param>
/// <param name="Version">the version of the kind's output, recorded with every job of it</param>
/// <param name="Factory">what claims the kind's source files and makes its jobs</param>
[ModApi(Since = "0.4")]
public sealed record ConversionKind(string Name, int Version, IJobFactory Factory);

/// <summary>
/// Files taken out of the conversion on purpose, with the reason (docs/remake/assets.md §6.1, last row): <c>*</c> matches
/// within one folder, except as the last segment of a folder pattern (<c>uninstall/*</c>), which takes everything below; a
/// pattern without <c>/</c> matches the file name; case is ignored.
/// </summary>
/// <param name="Pattern">the files the rule takes, by logical path</param>
/// <param name="Reason">why, for the report</param>
[ModApi(Since = "0.4")]
public sealed record IgnoreRule(string Pattern, string Reason)
{
    /// <summary>
    /// Whether the rule takes the file at a logical path (as the installation spells it).
    /// </summary>
    public bool Matches(string path)
    {
        if (!Pattern.Contains('/')) return Glob(Pattern, path[(path.LastIndexOf('/') + 1)..]);
        var ps = Pattern.Split('/');
        var xs = path.Split('/');
        if (ps[^1] == "*" && ps.Length - 1 < xs.Length)
            return ps[..^1].Select((p, i) => Glob(p, xs[i])).All(b => b);
        return ps.Length == xs.Length && ps.Select((p, i) => Glob(p, xs[i])).All(b => b);
    }

    static bool Glob(string pattern, string text)
    {
        if (pattern == "*") return true;
        int star = pattern.IndexOf('*');
        if (star < 0) return pattern.Equals(text, StringComparison.OrdinalIgnoreCase);
        var head = pattern[..star];
        var tail = pattern[(star + 1)..];
        return text.Length >= head.Length + tail.Length
               && text.StartsWith(head, StringComparison.OrdinalIgnoreCase)
               && text.EndsWith(tail, StringComparison.OrdinalIgnoreCase);
    }
}

/// <summary>
/// The conversion's open registries (docs/remake/mods.md §14.5) and the engine's own kinds and ignore rules. A mod adds a
/// kind of job or an ignore rule through its context; the conversion of a mod set reads them with
/// <see cref="ConversionRegistry.Of"/>.
/// <code><![CDATA[
/// ctx.Register(ConversionKinds.Registry, "mymod.presets", new ConversionKind("mymod.presets", 1, new PresetFactory()));
/// ctx.Register(ConversionKinds.Ignored, "mymod.backups", new IgnoreRule("*.bak", "backup copies of my tool"));
/// ]]></code>
/// </summary>
[ModApi(Since = "0.4")]
public static class ConversionKinds
{
    /// <summary>
    /// The kinds of conversion jobs mods add, by name, in the order registered (the order they claim files in); one under
    /// the name of a kind of the engine is ignored (the engine's kinds are fixed).
    /// </summary>
    public static readonly RegistryKey<ConversionKind> Registry = new("engine.conversionKinds", RegistryTie.Registration);

    /// <summary>
    /// The ignore rules mods add, by name: they take files out of what the mods' kinds are offered.
    /// </summary>
    public static readonly RegistryKey<IgnoreRule> Ignored = new("engine.conversionIgnored", RegistryTie.Registration);

    /// <summary>
    /// The engine's kinds in claim order: groups first (a map takes its companions), then fonts with their pages, then one
    /// kind per format, the checks last.
    /// </summary>
    public static IReadOnlyList<ConversionKind> Base => BuiltInJobs.Kinds;

    /// <summary>
    /// The engine's ignore rules: files the base game does not convert on purpose (formats-inventory.md §3.14).
    /// </summary>
    public static IReadOnlyList<IgnoreRule> BaseIgnored => BuiltInJobs.Ignored;
}

/// <summary>
/// A kind of conversion job in a <see cref="ConversionRegistry"/>, with the mod that registered it (<see cref="EngineIds.Owner"/>
/// for the engine's).
/// </summary>
[ModApi(Since = "0.4")]
public sealed record RegisteredConversionKind(ConversionKind Kind, string Owner);

/// <summary>
/// An ignore rule in a <see cref="ConversionRegistry"/>, with the mod that registered it.
/// </summary>
[ModApi(Since = "0.4")]
public sealed record RegisteredIgnoreRule(IgnoreRule Rule, string Owner);

/// <summary>
/// What one conversion runs (docs/remake/assets.md §4.2): the engine's kinds and ignore rules, then the kinds and rules a mod
/// set registered, each with its owner. Planning goes in two rounds, so the base game's jobs are the same with and without
/// mods:
/// <list type="number">
/// <item><description>the engine's ignore rules take their files out, and the engine's kinds claim from the rest, in order;</description></item>
/// <item><description>the mods' kinds claim, in their order, from what is left and from what the engine's rules took out (a
/// mod may convert a file the base game ignores), less what the mods' own ignore rules take.</description></item>
/// </list>
/// The record (<c>conversion.json</c>) names each job's owner; a run and the start check see only the jobs of the owners
/// they know (<see cref="Owners"/>): a mod's jobs are left as they are by a run without it (the game's run before the mods
/// load), and its outputs are kept in its own folder (<see cref="OwnerFolder"/>), never in <c>data/</c>.
/// </summary>
[ModApi(Since = "0.4")]
public sealed class ConversionRegistry
{
    /// <summary>
    /// The kinds in claim order: the engine's, then the mods'.
    /// </summary>
    public IReadOnlyList<RegisteredConversionKind> Kinds { get; }

    /// <summary>
    /// The ignore rules: the engine's, then the mods'.
    /// </summary>
    public IReadOnlyList<RegisteredIgnoreRule> Ignored { get; }

    /// <summary>
    /// The owners whose jobs this registry plans: the engine, every owner of a kind, and the mods named when it was made.
    /// </summary>
    public IReadOnlySet<string> Owners { get; }

    /// <summary>
    /// Problems found while it was made (a mod's kind under the name of an engine's kind), for the log.
    /// </summary>
    public IReadOnlyList<string> Problems { get; }

    readonly Dictionary<string, RegisteredConversionKind> byName;

    ConversionRegistry(IReadOnlyList<RegisteredConversionKind> kinds, IReadOnlyList<RegisteredIgnoreRule> ignored,
                       IEnumerable<string> owners, IReadOnlyList<string> problems)
    {
        Kinds = kinds;
        Ignored = ignored;
        Problems = problems;
        byName = kinds.ToDictionary(k => k.Kind.Name, StringComparer.Ordinal);
        var all = new HashSet<string>(StringComparer.Ordinal) { EngineIds.Owner };
        foreach (var k in kinds) all.Add(k.Owner);
        foreach (var o in owners) all.Add(o);
        Owners = all;
    }

    /// <summary>
    /// The engine's kinds and rules alone: the conversion before any mod is loaded.
    /// </summary>
    public static ConversionRegistry Base { get; } = Of(null);

    /// <summary>
    /// The engine's kinds and rules, then those registered in a scope (a mod set's registries); <paramref name="mods"/> names
    /// owners whose recorded jobs the run may remove though they register no kind any more (the loaded mods).
    /// </summary>
    public static ConversionRegistry Of(RegistrySet? scope, IEnumerable<string>? mods = null)
    {
        var kinds = ConversionKinds.Base.Select(k => new RegisteredConversionKind(k, EngineIds.Owner)).ToList();
        var ignored = ConversionKinds.BaseIgnored.Select(r => new RegisteredIgnoreRule(r, EngineIds.Owner)).ToList();
        var problems = new List<string>();
        if (scope is not null)
        {
            foreach (var e in scope.Get(ConversionKinds.Registry).Entries)
            {
                if (e.Value.Name != e.Name)
                    problems.Add($"conversion kind {e.Name} of {e.Owner}: its kind is named {e.Value.Name}; registered under its own name");
                if (kinds.Exists(k => k.Kind.Name == e.Value.Name))
                {
                    problems.Add($"conversion kind {e.Value.Name} of {e.Owner}: a kind of that name exists; ignored");
                    continue;
                }
                kinds.Add(new RegisteredConversionKind(e.Value, e.Owner));
            }
            foreach (var e in scope.Get(ConversionKinds.Ignored).Entries) ignored.Add(new RegisteredIgnoreRule(e.Value, e.Owner));
        }
        return new ConversionRegistry(kinds, ignored, mods ?? Array.Empty<string>(), problems);
    }

    /// <summary>
    /// The kind of a name, or null.
    /// </summary>
    public RegisteredConversionKind? Find(string kind) => byName.GetValueOrDefault(kind);

    /// <summary>
    /// The version of a kind; 0 for a kind the registry does not have.
    /// </summary>
    public int Version(string kind) => byName.TryGetValue(kind, out var k) ? k.Kind.Version : 0;

    /// <summary>
    /// The versions of the kinds, in claim order (the record's <c>kindVersions</c>).
    /// </summary>
    public IReadOnlyList<KeyValuePair<string, int>> Versions => Kinds.Select(k => KeyValuePair.Create(k.Kind.Name, k.Kind.Version)).ToList();

    /// <summary>
    /// Whether this registry plans the jobs of an owner (the record's jobs of other owners are left alone).
    /// </summary>
    public bool Plans(string owner) => Owners.Contains(owner);

    /// <summary>
    /// The folder of a conversion that holds an owner's outputs: <c>data/</c> for the engine's (the virtual file system's
    /// converted installation), <c>mods/&lt;owner&gt;/</c> for a mod's, laid over the installation with the mod.
    /// </summary>
    public static string OwnerFolder(string outputRoot, string owner) =>
        owner == EngineIds.Owner ? Path.Combine(outputRoot, "data") : Path.Combine(outputRoot, "mods", owner);

    /// <summary>
    /// The record's path prefix of an owner's outputs (<c>data/</c>, <c>mods/&lt;owner&gt;/</c>).
    /// </summary>
    public static string OwnerPrefix(string owner) => owner == EngineIds.Owner ? "data/" : $"mods/{owner}/";
}
