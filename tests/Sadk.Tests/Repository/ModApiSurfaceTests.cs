using System.Reflection;
using Sadk.Engine;

namespace Sadk.Tests.Repository;

/// <summary>
/// The supported surface for mods (<see cref="ModApiAttribute"/>, mods.md §11): the SDK guide's list
/// (<c>src/Sdk/README.md</c>, "The supported surface") names exactly the marked types and members of the engine's and the
/// base game's assemblies, one line per namespace, with the version of a mark that names one (<see cref="ModApiAttribute.Since"/>);
/// such a version and every deprecation of the marked surface are well-formed (mod-surface.md §3.1 P5).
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
    /// The assemblies whose marks the guide lists: the engine, the presentation, core.game's, core.mainmenu's and core.mapeditor's.
    /// </summary>
    static IEnumerable<Assembly> Assemblies() => new[]
    {
        typeof(ModApiAttribute).Assembly, typeof(Sadk.Presentation.Rendering.WorldLayers).Assembly,
        typeof(Core.Game.CoreGameMod).Assembly, typeof(Core.Game.Rendering.MapLayers).Assembly,
        typeof(Core.MainMenu.MainMenuMod).Assembly, typeof(Core.MapEditor.MapEditorMod).Assembly,
    };

    static string Name(Type t) =>
        t.IsGenericTypeDefinition ? $"{t.Name[..t.Name.IndexOf('`')]}<{string.Join(", ", t.GetGenericArguments().Select(a => a.Name))}>" : t.Name;

    /// <summary>
    /// The guide's line width.
    /// </summary>
    const int Width = 120;

    const BindingFlags All = BindingFlags.Public | BindingFlags.Static | BindingFlags.Instance | BindingFlags.DeclaredOnly;

    /// <summary>
    /// Every mark of the listed assemblies: the marked type, or the member of an unmarked type, with the type it is listed under.
    /// </summary>
    static IEnumerable<(Type Type, MemberInfo Marked)> Marks()
    {
        foreach (var t in Assemblies().SelectMany(a => a.GetTypes()).Where(t => t.IsPublic || t.IsNestedPublic))
        {
            if (t.IsDefined(typeof(ModApiAttribute), false))
            {
                yield return (t, t);
                continue;
            }
            foreach (var m in t.GetMembers(All).Where(m => m.IsDefined(typeof(ModApiAttribute), false)))
                yield return (t, m);
        }
    }

    /// <summary>
    /// The guide's lines, as they should read: per namespace <c>- `Namespace`: `Type`, `Type.Member`, …</c> in ordinal
    /// order, a mark that names its version followed by <c>(since 0.3)</c>, wrapped at <see cref="Width"/> with lines that
    /// start with two spaces.
    /// </summary>
    static List<string> Expected()
    {
        var byNamespace = new SortedDictionary<string, SortedDictionary<string, string?>>(StringComparer.Ordinal);
        foreach (var (t, marked) in Marks())
        {
            var name = marked is Type ? t.IsNested ? $"{Name(t.DeclaringType!)}.{Name(t)}" : Name(t)
                : $"{Name(t)}.{(marked is ConstructorInfo ? "ctor" : marked.Name)}";
            var names = byNamespace.TryGetValue(t.Namespace!, out var n) ? n : byNamespace[t.Namespace!] = new(StringComparer.Ordinal);
            names[name] = names.GetValueOrDefault(name) ?? marked.GetCustomAttribute<ModApiAttribute>(false)!.Since;
        }
        var lines = new List<string>();
        foreach (var (ns, names) in byNamespace)
        {
            var line = $"- `{ns}`:";
            foreach (var (n, i) in names.Select((kv, i) => ($"`{kv.Key}`{(kv.Value is { } v ? $" (since {v})" : "")}{(i < names.Count - 1 ? "," : "")}", i)))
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

    /// <summary>
    /// A mark's version (<see cref="ModApiAttribute.Since"/>) is a <c>major.minor</c> no later than the game's version; a mark
    /// without one dates from 0.2, so none names an earlier one.
    /// </summary>
    [Fact]
    public void EveryMarksVersionIsAReleasedOne()
    {
        var current = Sadk.Engine.Mods.EngineInfo.Version;
        var wrong = Marks().Select(m => (m.Marked, Since: m.Marked.GetCustomAttribute<ModApiAttribute>(false)!.Since))
            .Where(m => m.Since is { } v && !(System.Text.RegularExpressions.Regex.IsMatch(v, @"^\d+\.\d+$")
                && Sadk.Engine.Mods.SemVer.Parse(v) is var since && since >= new Sadk.Engine.Mods.SemVer(0, 2, 0)
                && since <= new Sadk.Engine.Mods.SemVer(current.Major, current.Minor, 0)))
            .Select(m => $"{m.Marked.DeclaringType?.Name}.{m.Marked.Name}: Since = \"{m.Since}\"").ToList();
        Assert.True(wrong.Count == 0, "a mark's Since is a major.minor from 0.2 to this version:\n" + string.Join("\n", wrong));
    }

    /// <summary>
    /// A marked member on its way out (decision 8: one released version with <c>[Obsolete]</c> before it goes) says so with a
    /// diagnostic id of the game's own, <c>SADK</c> and four digits, which a mod may suppress, and a message that names what to
    /// use instead.
    /// </summary>
    [Fact]
    public void EveryDeprecationOfTheMarkedSurfaceHasAnSadkId()
    {
        var wrong = new List<string>();
        foreach (var (t, marked) in Marks())
        {
            var members = marked is Type type ? type.GetMembers(All).Append(type) : new[] { marked };
            // the compiler's own [Obsolete] on a constructor of a type with required members goes with [CompilerFeatureRequired]
            foreach (var m in members.Where(m => !m.IsDefined(typeof(System.Runtime.CompilerServices.CompilerFeatureRequiredAttribute), false)))
                if (m.GetCustomAttribute<ObsoleteAttribute>(false) is { } obsolete
                    && (obsolete.DiagnosticId is not { } id || !System.Text.RegularExpressions.Regex.IsMatch(id, @"^SADK\d{4}$")
                        || string.IsNullOrWhiteSpace(obsolete.Message)))
                    wrong.Add($"{t.FullName}.{m.Name}");
        }
        Assert.True(wrong.Count == 0, "[Obsolete(\"use …; removed in …\", DiagnosticId = \"SADKnnnn\")] on:\n" + string.Join("\n", wrong));
    }
}
