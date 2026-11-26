using System.Reflection;
using Sadk.Engine;

namespace Sadk.Tests.Repository;

/// <summary>
/// The supported surface for mods (<see cref="ModApiAttribute"/>, mods.md §11): the SDK guide's list
/// (<c>src/Sdk/README.md</c>, "The supported surface") names exactly the marked types and members of the engine's and the
/// base game's assemblies, one line per namespace.
/// </summary>
public class ModApiSurfaceTests
{
    static string Repo()
    {
        var dir = AppContext.BaseDirectory;
        while (dir is not null && !File.Exists(Path.Combine(dir, "Sadk.sln"))) dir = Path.GetDirectoryName(dir);
        return dir ?? throw new DirectoryNotFoundException("the repository root");
    }

    /// <summary>
    /// The assemblies whose marks the guide lists: the engine, the presentation, core.game's and core.mainmenu's.
    /// </summary>
    static IEnumerable<Assembly> Assemblies() => new[]
    {
        typeof(ModApiAttribute).Assembly, typeof(Sadk.Presentation.Rendering.WorldLayers).Assembly,
        typeof(Core.Game.CoreGameMod).Assembly, typeof(Core.Game.Rendering.MapLayers).Assembly,
        typeof(Core.MainMenu.MainMenuMod).Assembly,
    };

    static string Name(Type t) =>
        t.IsGenericTypeDefinition ? $"{t.Name[..t.Name.IndexOf('`')]}<{string.Join(", ", t.GetGenericArguments().Select(a => a.Name))}>" : t.Name;

    /// <summary>
    /// The guide's line width.
    /// </summary>
    const int Width = 120;

    /// <summary>
    /// The guide's lines, as they should read: per namespace <c>- `Namespace`: `Type`, `Type.Member`, …</c> in ordinal
    /// order, wrapped at <see cref="Width"/> with lines that start with two spaces.
    /// </summary>
    static List<string> Expected()
    {
        const BindingFlags all = BindingFlags.Public | BindingFlags.Static | BindingFlags.Instance | BindingFlags.DeclaredOnly;
        var byNamespace = new SortedDictionary<string, SortedSet<string>>(StringComparer.Ordinal);
        void Add(Type t, string name) =>
            (byNamespace.TryGetValue(t.Namespace!, out var s) ? s : byNamespace[t.Namespace!] = new SortedSet<string>(StringComparer.Ordinal)).Add(name);
        foreach (var t in Assemblies().SelectMany(a => a.GetTypes()).Where(t => t.IsPublic || t.IsNestedPublic))
        {
            if (t.IsDefined(typeof(ModApiAttribute), false))
            {
                Add(t, t.IsNested ? $"{Name(t.DeclaringType!)}.{Name(t)}" : Name(t));
                continue;
            }
            foreach (var m in t.GetMembers(all).Where(m => m.IsDefined(typeof(ModApiAttribute), false)))
                Add(t, $"{Name(t)}.{(m is ConstructorInfo ? "ctor" : m.Name)}");
        }
        var lines = new List<string>();
        foreach (var (ns, names) in byNamespace)
        {
            var line = $"- `{ns}`:";
            foreach (var (n, i) in names.Select((n, i) => ($"`{n}`{(i < names.Count - 1 ? "," : "")}", i)))
            {
                if (line.Length + 1 + n.Length > Width)
                {
                    lines.Add(line);
                    line = " ";
                }
                line += " " + n;
            }
            lines.Add(line);
        }
        return lines;
    }

    [Fact]
    public void TheGuideListsExactlyTheMarkedSurface()
    {
        var guide = File.ReadAllLines(Path.Combine(Repo(), "src", "Sdk", "README.md"));
        int start = Array.IndexOf(guide, "<!-- ModApi list: kept by ModApiSurfaceTests -->");
        Assert.True(start >= 0, "src/Sdk/README.md has no ModApi list marker");
        var listed = guide.Skip(start + 1).TakeWhile(l => l.StartsWith("- `", StringComparison.Ordinal) || l.StartsWith("  `", StringComparison.Ordinal)).ToList();
        var expected = Expected();
        Assert.True(listed.SequenceEqual(expected), "the guide's list should read:\n" + string.Join("\n", expected));
    }
}
