using System.Reflection;
using Mono.Cecil;
using Sadk.Engine.Mods;

namespace Sadk.Tests.Repository;

/// <summary>
/// The shipped mods stay on the supported surface (mod-api api-2, mod-surface.md §3.1): the compiled assemblies of
/// <c>src/Mods/**</c> are read with Mono.Cecil (HarmonyX's dependency, here in the tests only), and every reference they make
/// into the engine's or a built-in mod's assemblies (the ones <see cref="ModApiSurfaceTests"/> lists) is to a marked member
/// or type (<see cref="ModApiSurface.IsMarked"/>), or it is on <c>ModReferences.allowed.txt</c> beside this file. The
/// allow-list holds today's unmarked references and only shrinks: a mod that moves to the surface, or a member that is
/// marked, removes its lines, and a line nothing references any more fails the test.
/// </summary>
public class ModReferenceTests
{
    static string Repo()
    {
        var dir = AppContext.BaseDirectory;
        while (dir is not null && !File.Exists(Path.Combine(dir, "Sadk.sln"))) dir = Path.GetDirectoryName(dir);
        return dir ?? throw new DirectoryNotFoundException("the repository root");
    }

    static string AllowListPath => Path.Combine(Repo(), "tests", "Sadk.Tests", "Repository", "ModReferences.allowed.txt");

    /// <summary>
    /// The compiled assembly of each shipped mod project that has code: the build of this test's own configuration
    /// (<c>bin/&lt;OS&gt;/&lt;configuration&gt;/&lt;framework&gt;/</c>), else the newest build of any.
    /// </summary>
    static IEnumerable<(string Project, string? Dll)> ModAssemblies()
    {
        var root = Repo();
        // the test's own output folder below its bin/: <OS>/<configuration>/<framework>
        var own = Path.GetRelativePath(Path.Combine(root, "tests", "Sadk.Tests", "bin"), AppContext.BaseDirectory).TrimEnd(Path.DirectorySeparatorChar);
        foreach (var csproj in Directory.EnumerateFiles(Path.Combine(root, "src", "Mods"), "*.csproj", SearchOption.AllDirectories)
                     .Where(f => !f.Split(Path.DirectorySeparatorChar).Any(p => p is "bin" or "obj")).Order(StringComparer.Ordinal))
        {
            var dir = Path.GetDirectoryName(csproj)!;
            var name = Path.GetFileNameWithoutExtension(csproj);
            if (File.ReadAllText(csproj).Contains("<ModHasCode>false</ModHasCode>", StringComparison.Ordinal)) continue;
            var preferred = Path.Combine(dir, "bin", own, name + ".dll");
            var bin = Path.Combine(dir, "bin");
            var dll = File.Exists(preferred) ? preferred
                : Directory.Exists(bin) ? Directory.EnumerateFiles(bin, name + ".dll", SearchOption.AllDirectories).OrderByDescending(File.GetLastWriteTimeUtc).FirstOrDefault()
                : null;
            yield return (Path.GetRelativePath(root, csproj).Replace('\\', '/'), dll);
        }
    }

    /// <summary>
    /// A member's name as the allow-list writes it: an accessor by its property's or event's name, a constructor as <c>ctor</c>.
    /// </summary>
    static string MemberName(IMemberDefinition member) => member switch
    {
        MethodDefinition { IsConstructor: true } => "ctor",
        MethodDefinition { IsSpecialName: true } m when m.Name.IndexOf('_') is > 0 and var i && m.Name[..i] is "get" or "set" or "add" or "remove" => m.Name[(i + 1)..],
        _ => member.Name,
    };

    static string TypeName(TypeReference t) => t.FullName.Replace('/', '+');

    /// <summary>
    /// The references of one mod assembly into the listed assemblies that are not on the supported surface, as allow-list
    /// lines: <c>&lt;assembly&gt;: &lt;type&gt;</c> for a type none of whose parts is marked, <c>&lt;assembly&gt;: &lt;type&gt;.&lt;member&gt;</c>
    /// for an unmarked member, <c>&lt;assembly&gt;: unresolved …</c> for a reference the current build does not have.
    /// </summary>
    static IEnumerable<string> Unmarked(string dll, IReadOnlyDictionary<string, Assembly> listed)
    {
        using var resolver = new DefaultAssemblyResolver();
        // the listed assemblies resolve to the files this test loaded, so their metadata tokens are the reflection's
        resolver.AddSearchDirectory(AppContext.BaseDirectory);
        resolver.AddSearchDirectory(Path.GetDirectoryName(dll)!);
        using var module = ModuleDefinition.ReadModule(dll, new ReaderParameters { AssemblyResolver = resolver });
        var mod = module.Assembly.Name.Name;
        bool Into(TypeReference t) => (t.Scope as AssemblyNameReference)?.Name is { } n && listed.ContainsKey(n)
                                      || t.DeclaringType is { } outer && Into(outer);
        Assembly Owner(TypeReference t) => t.Scope is AssemblyNameReference a ? listed[a.Name] : Owner(t.DeclaringType);

        foreach (var t in module.GetTypeReferences().Where(Into))
        {
            var def = t.Resolve();
            if (def is null)
            {
                yield return $"{mod}: unresolved {TypeName(t)}";
                continue;
            }
            var type = Owner(t).ManifestModule.ResolveType(def.MetadataToken.ToInt32());
            const BindingFlags all = BindingFlags.Public | BindingFlags.NonPublic | BindingFlags.Instance | BindingFlags.Static | BindingFlags.DeclaredOnly;
            if (!ModApiSurface.IsMarked(type) && !type.GetMembers(all).Any(ModApiSurface.IsMarked)) yield return $"{mod}: {TypeName(def)}";
        }
        foreach (var m in module.GetMemberReferences())
        {
            if (m.DeclaringType is ArrayType) continue;
            var declaring = m.DeclaringType.GetElementType();
            if (!Into(declaring)) continue;
            var def = m.Resolve();
            if (def is null)
            {
                yield return $"{mod}: unresolved {TypeName(declaring)}.{m.Name}";
                continue;
            }
            var member = Owner(declaring).ManifestModule.ResolveMember(def.MetadataToken.ToInt32())!;
            if (!ModApiSurface.IsMarked(member)) yield return $"{mod}: {TypeName(def.DeclaringType)}.{MemberName((IMemberDefinition)def)}";
        }
    }

    static List<string> Expected()
    {
        var listed = ModApiSurfaceTests.Assemblies().ToDictionary(a => a.GetName().Name!, StringComparer.Ordinal);
        var lines = new SortedSet<string>(StringComparer.Ordinal);
        var missing = new List<string>();
        foreach (var (project, dll) in ModAssemblies())
        {
            if (dll is null) missing.Add(project);
            else lines.UnionWith(Unmarked(dll, listed));
        }
        Assert.True(missing.Count == 0, "build the solution first; no compiled assembly for:\n" + string.Join("\n", missing));
        return lines.ToList();
    }

    [Fact]
    public void TheShippedModsReferenceOnlyTheMarkedSurfaceOrTheAllowList()
    {
        var allowed = File.ReadAllLines(AllowListPath).Where(l => l.Length > 0 && !l.StartsWith('#')).ToHashSet(StringComparer.Ordinal);
        var found = Expected();
        var added = found.Where(l => !allowed.Contains(l)).ToList();
        var gone = allowed.Where(l => !found.Contains(l)).Order(StringComparer.Ordinal).ToList();
        Assert.True(added.Count == 0 && gone.Count == 0,
            (added.Count > 0 ? $"references of the shipped mods off the marked surface ({added.Count}): use a marked member, mark the member, or (only to keep an old use) add the line to ModReferences.allowed.txt:\n"
                               + string.Join("\n", added) + "\n" : "")
            + (gone.Count > 0 ? $"lines of ModReferences.allowed.txt that no mod needs any more ({gone.Count}): remove them:\n" + string.Join("\n", gone) : ""));
    }
}
