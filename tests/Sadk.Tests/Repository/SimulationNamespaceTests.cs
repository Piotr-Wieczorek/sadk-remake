using System.Text.RegularExpressions;

namespace Sadk.Tests.Repository;

/// <summary>
/// The base game's simulation (<c>src/Sadk.Simulation</c>) has one namespace per folder (sadk-resurrected
/// <c>docs/remake/mods.md</c> §11 "The supported surface"): a type lives in <c>Core.Game.&lt;Folder&gt;[.&lt;Sub&gt;]</c> of the
/// folder of its main declaration, the files at the project's root in <c>Core.Game</c>. A partial class whose files lie
/// in several folders is one namespace, its home's: those types are listed with their folders in <see cref="CrossFolderPartials"/>.
/// </summary>
public partial class SimulationNamespaceTests
{
    /// <summary>
    /// The partial classes with files outside their home folder, by type name: the folder of the main declaration and the other
    /// folders that hold a part of it (<c>""</c> the project's root). Every file of such a type declares the home's namespace
    /// (they are candidates for a split into their own types).
    /// </summary>
    public static readonly IReadOnlyDictionary<string, (string Home, string[] Elsewhere)> CrossFolderPartials =
        new Dictionary<string, (string, string[])>(StringComparer.Ordinal)
    {
        ["AiCell"] = ("AI", new[] { "AI/Expansion" }),
        ["AiPlayer"] = ("AI", new[] { "AI/Economy", "AI/Expansion" }),
        ["CellSystem"] = ("AI", new[] { "AI/Economy", "AI/Expansion" }),
        ["ComputerPlayerSystem"] = ("AI", new[] { "AI/Expansion", "AI/Military", "AI/Streets" }),
        ["ConstructionSystem"] = ("AI/Construction", new[] { "AI/Economy", "AI/Streets" }),
        ["NeedsArrangement"] = ("AI/Needs", new[] { "AI/Expansion" }),
        ["NeedsConstruction"] = ("AI/Needs", new[] { "AI/Expansion" }),
        ["Building"] = ("Village", new[] { "Military", "Military/Barracks" }),
        ["VillageSystem"] = ("Village", new[] { "AI/Economy", "MapScript", "Military/Barracks", "Village/Orders" }),
        ["Soldier"] = ("Settlers", new[] { "Military" }),
    };

    static string Project()
    {
        var dir = AppContext.BaseDirectory;
        while (dir is not null && !File.Exists(Path.Combine(dir, "Sadk.sln"))) dir = Path.GetDirectoryName(dir);
        return Path.Combine(dir ?? throw new DirectoryNotFoundException("the repository root"), "src", "Sadk.Simulation");
    }

    static string Namespace(string folder) => folder.Length == 0 ? "Core.Game" : "Core.Game." + folder.Replace('/', '.');

    [GeneratedRegex(@"^namespace\s+([\w.]+)\s*[;{]", RegexOptions.Multiline)]
    private static partial Regex NamespaceLine();

    // a top-level declaration starts at the line's start (file-scoped namespaces)
    [GeneratedRegex(@"^(?:(?:public|internal|file|sealed|static|abstract|readonly|ref|unsafe|partial)\s+)*(?:class|struct|interface|enum|record(?:\s+struct|\s+class)?)\s+(\w+)", RegexOptions.Multiline)]
    private static partial Regex TopLevelType();

    /// <summary>
    /// Every source file: (path relative to the project with '/', its folder, the namespaces it declares, its top-level type names).
    /// </summary>
    static List<(string File, string Folder, List<string> Namespaces, List<string> Types)> Files()
    {
        var project = Project();
        var files = new List<(string, string, List<string>, List<string>)>();
        foreach (var path in Directory.EnumerateFiles(project, "*.cs", SearchOption.AllDirectories))
        {
            var file = Path.GetRelativePath(project, path).Replace('\\', '/');
            if (file.StartsWith("bin/", StringComparison.Ordinal) || file.StartsWith("obj/", StringComparison.Ordinal)) continue;
            var text = File.ReadAllText(path);
            var folder = file.Contains('/') ? file[..file.LastIndexOf('/')] : "";
            files.Add((file, folder, NamespaceLine().Matches(text).Select(m => m.Groups[1].Value).ToList(),
                       TopLevelType().Matches(text).Select(m => m.Groups[1].Value).ToList()));
        }
        return files;
    }

    [Fact]
    public void EveryFileDeclaresTheNamespaceOfItsTypesHome()
    {
        var problems = new List<string>();
        foreach (var (file, folder, namespaces, types) in Files())
        {
            if (namespaces.Count != 1)
            {
                problems.Add($"{file}: {namespaces.Count} namespace declarations");
                continue;
            }
            var expected = types.Select(t => Namespace(CrossFolderPartials.TryGetValue(t, out var p) ? p.Home : folder)).Distinct().ToList();
            if (expected.Count == 0) expected.Add(Namespace(folder));
            if (expected.Count > 1) problems.Add($"{file}: declares types of the namespaces {string.Join(" and ", expected)}; give one a file of its own");
            else if (namespaces[0] != expected[0]) problems.Add($"{file}: namespace {namespaces[0]}, its folder says {expected[0]}");
        }
        Assert.True(problems.Count == 0, string.Join("\n", problems));
    }

    [Fact]
    public void TheCrossFolderPartialsAreExactlyTheTypesSpreadOverFolders()
    {
        var folders = Files().SelectMany(f => f.Types.Select(t => (Type: t, f.Folder)))
                             .GroupBy(x => x.Type).ToDictionary(g => g.Key, g => g.Select(x => x.Folder).ToHashSet());
        var spread = folders.Where(kv => kv.Value.Count > 1).Select(kv => kv.Key).Order(StringComparer.Ordinal).ToList();
        Assert.Equal(spread, CrossFolderPartials.Keys.Order(StringComparer.Ordinal).ToList());
        foreach (var (type, (home, elsewhere)) in CrossFolderPartials)
        {
            Assert.True(folders[type].Contains(home), $"{type}: no declaration in its home folder {home}");
            Assert.Equal(elsewhere.Order(StringComparer.Ordinal), folders[type].Where(f => f != home).Order(StringComparer.Ordinal));
        }
    }

    [Fact]
    public void EveryTypeOfTheAssemblyLivesInAFolderOfItsNamespace()
    {
        var project = Project();
        var problems = new List<string>();
        foreach (var t in typeof(Core.Game.CoreGameMod).Assembly.GetTypes())
        {
            if (t.DeclaringType is not null || t.Namespace is not { } ns || !(ns == "Core.Game" || ns.StartsWith("Core.Game.", StringComparison.Ordinal))) continue;
            var folder = ns == "Core.Game" ? "" : ns["Core.Game.".Length..].Replace('.', '/');
            if (!Directory.Exists(Path.Combine(project, folder))) problems.Add($"{t.FullName}: no folder {folder}");
            if (CrossFolderPartials.TryGetValue(t.Name, out var partial) && Namespace(partial.Home) != ns)
                problems.Add($"{t.FullName}: its home folder is {partial.Home}");
        }
        Assert.True(problems.Count == 0, string.Join("\n", problems));
    }
}
