using System.Reflection;
using Sadk.Engine;

namespace Sadk.Tests.Repository;

/// <summary>
/// The supported surface for mods (<see cref="ModApiAttribute"/>, mods.md §11): the SDK guide's list
/// (<c>src/Sdk/README.md</c>, "The supported surface") names exactly the marked types and members of the engine's and the
/// base game's assemblies, one line per namespace, with the version of a mark that names one (<see cref="ModApiAttribute.Since"/>);
/// such a version and every deprecation of the marked surface are well-formed (mod-surface.md §3.1 P5); every type a marked
/// signature names is marked or a written exception (the signature closure, mod-api api-1).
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
    /// The assemblies whose marks the guide lists: the engine's (<c>Sadk.Formats</c>, which declares
    /// <see cref="ModApiAttribute"/>, <c>Sadk.Engine</c>, <c>Sadk.Session</c>, <c>Sadk.Convert</c>), the presentation, core.game's,
    /// core.mainmenu's and core.mapeditor's. <c>Sadk.Lua</c> (the MoonSharp fork) and <c>Sadk.Net</c> reference none of them and carry no marks.
    /// </summary>
    internal static IReadOnlyList<Assembly> Assemblies() => new[]
    {
        typeof(ModApiAttribute).Assembly, typeof(Sadk.Engine.Mods.ModApiSurface).Assembly, typeof(Sadk.Session.SimHost).Assembly,
        typeof(Sadk.Convert.ConversionRegistry).Assembly, typeof(Sadk.Presentation.Rendering.WorldLayers).Assembly,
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
    /// A mark's version (<see cref="ModApiAttribute.Since"/>) is a <c>major.minor</c> no later than the minor after the
    /// game's version (the version in work: its marks are written before <c>SadkVersion</c> is raised to it); a mark without
    /// one dates from 0.2, so none names an earlier one.
    /// </summary>
    [Fact]
    public void EveryMarksVersionIsAReleasedOne()
    {
        var current = Sadk.Engine.Mods.EngineInfo.Version;
        var wrong = Marks().Select(m => (m.Marked, Since: m.Marked.GetCustomAttribute<ModApiAttribute>(false)!.Since))
            .Where(m => m.Since is { } v && !(System.Text.RegularExpressions.Regex.IsMatch(v, @"^\d+\.\d+$")
                && Sadk.Engine.Mods.SemVer.Parse(v) is var since && since >= new Sadk.Engine.Mods.SemVer(0, 2, 0)
                && since <= new Sadk.Engine.Mods.SemVer(current.Major, current.Minor + 1, 0)))
            .Select(m => $"{m.Marked.DeclaringType?.Name}.{m.Marked.Name}: Since = \"{m.Since}\"").ToList();
        Assert.True(wrong.Count == 0, "a mark's Since is a major.minor from 0.2 to this version or the next minor:\n" + string.Join("\n", wrong));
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

    /// <summary>
    /// The written exceptions of the signature closure: <c>ModApiClosureExceptions.txt</c> beside this file, a <c>#</c> line
    /// giving the reason for the type names below it, one full name (<see cref="Type.FullName"/>) per line.
    /// </summary>
    static Dictionary<string, string> ClosureExceptions()
    {
        var file = Path.Combine(Repo(), "tests", "Sadk.Tests", "Repository", "ModApiClosureExceptions.txt");
        var exceptions = new Dictionary<string, string>(StringComparer.Ordinal);
        string? reason = null;
        foreach (var raw in File.ReadLines(file))
        {
            var line = raw.Trim();
            if (line.Length == 0) continue;
            if (line.StartsWith('#'))
            {
                reason = line.TrimStart('#').Trim();
                continue;
            }
            Assert.False(reason is null or "", $"ModApiClosureExceptions.txt: {line} has no reason above it");
            Assert.True(exceptions.TryAdd(line, reason!), $"ModApiClosureExceptions.txt: {line} is listed twice");
        }
        return exceptions;
    }

    /// <summary>
    /// The types of the listed assemblies that <paramref name="type"/> names: itself, or for an array, a reference, a pointer
    /// or a constructed generic its element type, its generic definition and its arguments. A generic parameter names none.
    /// </summary>
    static IEnumerable<Type> Named(Type type, HashSet<Assembly> ours)
    {
        if (type.IsGenericParameter) yield break;
        if (type.HasElementType)
        {
            foreach (var t in Named(type.GetElementType()!, ours)) yield return t;
            yield break;
        }
        if (type.IsConstructedGenericType)
        {
            foreach (var t in Named(type.GetGenericTypeDefinition(), ours)) yield return t;
            foreach (var t in type.GetGenericArguments().SelectMany(a => Named(a, ours))) yield return t;
            yield break;
        }
        if (ours.Contains(type.Assembly)) yield return type;
    }

    /// <summary>
    /// The types a member's signature names: a method's return and parameter types, a property's type and index parameters, a
    /// field's type, an event's handler type; for a type its base type and its interfaces.
    /// </summary>
    static IEnumerable<Type> Signature(MemberInfo member) => member switch
    {
        MethodInfo m => m.GetParameters().Select(p => p.ParameterType).Prepend(m.ReturnType),
        ConstructorInfo c => c.GetParameters().Select(p => p.ParameterType),
        PropertyInfo p => p.GetIndexParameters().Select(i => i.ParameterType).Prepend(p.PropertyType),
        FieldInfo f => [f.FieldType],
        EventInfo e => e.EventHandlerType is { } h ? [h] : [],
        Type t => t.GetInterfaces().Prepend(t.BaseType).OfType<Type>(),
        _ => [],
    };

    /// <summary>
    /// Every marked member of the listed assemblies that a mod can see (<see cref="Sadk.Engine.Mods.ApiSurfaceKind.Marked"/>):
    /// a marked type itself and every member it declares (a type's mark covers them, its nested types included), and the
    /// marked members of unmarked types. A member on its way out (<see cref="ObsoleteAttribute"/>) is left out.
    /// </summary>
    static IEnumerable<MemberInfo> MarkedMembers()
    {
        const BindingFlags declared = All | BindingFlags.NonPublic;
        foreach (var t in Assemblies().SelectMany(a => a.GetTypes()))
        {
            if (Sadk.Engine.Mods.ModApiSurface.Classify(t) == Sadk.Engine.Mods.ApiSurfaceKind.Marked) yield return t;
            foreach (var m in t.GetMembers(declared))
            {
                if (m is Type || (m is MethodInfo { IsSpecialName: true } && !m.Name.StartsWith("op_", StringComparison.Ordinal))) continue;
                if (m.IsDefined(typeof(ObsoleteAttribute), false)) continue;
                if (Sadk.Engine.Mods.ModApiSurface.Classify(m) == Sadk.Engine.Mods.ApiSurfaceKind.Marked) yield return m;
            }
        }
    }

    /// <summary>
    /// The signature closure (mod-api api-1): every type of the listed assemblies that a marked member names in its
    /// signature is marked itself, or on the written list of exceptions with its reason, so a mod that relies on a marked
    /// member never has to rely on an unmarked type to call it. An exception that is marked now, or that no marked member
    /// names any more, is a failure too: the list only shrinks.
    /// </summary>
    [Fact]
    public void EveryTypeAMarkedSignatureNamesIsMarkedOrAWrittenException()
    {
        var ours = Assemblies().ToHashSet();
        var exceptions = ClosureExceptions();
        var namedBy = new SortedDictionary<string, string>(StringComparer.Ordinal);
        foreach (var member in MarkedMembers())
            foreach (var t in Signature(member).SelectMany(s => Named(s, ours)))
                if (Sadk.Engine.Mods.ModApiSurface.Classify(t) != Sadk.Engine.Mods.ApiSurfaceKind.Marked && t.FullName is { } name)
                    namedBy.TryAdd(name, member is Type owner ? $"the base or an interface of {owner.FullName}" : $"{member.DeclaringType?.FullName}.{member.Name}");
        var missing = namedBy.Where(kv => !exceptions.ContainsKey(kv.Key)).Select(kv => $"{kv.Key}  (named by {kv.Value})").ToList();
        var stale = exceptions.Keys.Where(k => !namedBy.ContainsKey(k)).Order(StringComparer.Ordinal).ToList();
        Assert.True(missing.Count == 0 && stale.Count == 0,
            (missing.Count > 0 ? $"unmarked types named by marked members ({missing.Count}): mark each, or add it with a reason to ModApiClosureExceptions.txt:\n"
                                 + string.Join("\n", missing) + "\n" : "")
            + (stale.Count > 0 ? $"exceptions that are marked now or named by no marked member ({stale.Count}): remove them:\n" + string.Join("\n", stale) : ""));
    }
}
