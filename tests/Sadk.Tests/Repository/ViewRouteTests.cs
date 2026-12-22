using System.Reflection;
using Sadk.Engine;
using Sadk.Engine.Mods;
using Sadk.Engine.Simulation;
using Sadk.Engine.Simulation.ReadModel;

namespace Sadk.Tests.Repository;

/// <summary>
/// A route per marked view (docs/remake/mod-api.md §5.3; the maintainer's decision of 2026-12-21 on §5.8 q9): every marked view
/// and query interface of the simulation's assemblies (an interface of <c>Sadk.Engine</c>'s simulation namespaces,
/// <c>Sadk.Simulation</c> or <c>Sadk.Session</c> whose name ends in <c>View</c> or <c>Queries</c>) says how the main thread
/// reads it: <see cref="StreamedAttribute"/>, <see cref="AskedAttribute"/> (or both), or <see cref="SimulationOnlyAttribute"/>
/// alone. A view without a route fails, unless <see cref="Exceptions"/> names it with its reason; that list only shrinks. That a
/// simulation-only view has no reader on the main thread is <c>ClientBoundaryTests.NoInterfaceCodeReadsASimulationOnlyView</c>'s.
/// </summary>
public class ViewRouteTests
{
    /// <summary>
    /// The marked views without a route, each with the reason it has none; the list only shrinks (a name that is no unrouted
    /// view any more fails). Empty: every marked view has its route.
    /// </summary>
    internal static readonly (string View, string Reason)[] Exceptions = [];

    static readonly Assembly[] Simulation = [typeof(World).Assembly, typeof(Core.Game.CoreGameMod).Assembly, typeof(Sadk.Session.SimHost).Assembly];

    /// <summary>
    /// The views of <paramref name="assemblies"/> the rule covers: marked interfaces of the simulation's namespaces (the engine's
    /// <c>Sadk.Engine.Simulation</c> and below, every namespace of the other assemblies) named <c>I…View</c> or <c>I…Queries</c>.
    /// </summary>
    internal static List<Type> ViewsOf(IEnumerable<Assembly> assemblies) =>
        assemblies.SelectMany(a => a.GetTypes())
            .Where(t => t.IsInterface && t.IsPublic && ModApiSurface.IsMarked(t) && IsViewName(t))
            .Where(t => t.Assembly != typeof(World).Assembly || (t.Namespace ?? "").StartsWith("Sadk.Engine.Simulation", StringComparison.Ordinal))
            .OrderBy(t => t.FullName, StringComparer.Ordinal).ToList();

    static bool IsViewName(Type t)
    {
        var name = t.IsGenericTypeDefinition ? t.Name[..t.Name.IndexOf('`')] : t.Name;
        return name.Length > 1 && name[0] == 'I' && char.IsUpper(name[1]) && (name.EndsWith("View", StringComparison.Ordinal) || name.EndsWith("Queries", StringComparison.Ordinal));
    }

    static string Name(Type t) => t.IsGenericTypeDefinition ? t.FullName![..t.FullName!.IndexOf('`')] : t.FullName!;

    /// <summary>
    /// What is wrong with the routes of <paramref name="views"/>: a view with none (and not among <paramref name="exceptions"/>),
    /// a simulation-only one that is also streamed or asked, a streamed one that names nothing or a carrier that is no event, motion
    /// sample or grid patch.
    /// </summary>
    internal static List<string> Findings(IReadOnlyList<Type> views, IReadOnlyCollection<string> exceptions)
    {
        var found = new List<string>();
        foreach (var v in views)
        {
            var streamed = v.GetCustomAttribute<StreamedAttribute>(false);
            bool asked = v.IsDefined(typeof(AskedAttribute), false), only = v.IsDefined(typeof(SimulationOnlyAttribute), false);
            if (streamed is null && !asked && !only)
            {
                if (!exceptions.Contains(Name(v))) found.Add($"{Name(v)}: no route ([Streamed], [Asked] or [SimulationOnly])");
                continue;
            }
            if (only && (streamed is not null || asked)) found.Add($"{Name(v)}: simulation-only and {(streamed is not null ? "streamed" : "asked")}");
            if (streamed is null) continue;
            if (streamed.By.Count == 0) found.Add($"{Name(v)}: streamed by nothing");
            foreach (var by in streamed.By)
                if (!typeof(SimEvent).IsAssignableFrom(by) && by != typeof(MotionSample) && by != typeof(GridPatch))
                    found.Add($"{Name(v)}: streamed by {by.FullName}, which is no event, motion sample or grid patch");
                else if (typeof(SimEvent).IsAssignableFrom(by) && !ModApiSurface.IsMarked(by))
                    found.Add($"{Name(v)}: streamed by {by.FullName}, an event that is not marked");
        }
        return found;
    }

    [Fact]
    public void EveryMarkedViewHasItsRoute()
    {
        var views = ViewsOf(Simulation);
        // the views of the day the rule came (mod-api.md §5.3): the rule sees them all
        Assert.True(views.Count >= 43, $"{views.Count} views: {string.Join(", ", views.Select(Name))}");
        foreach (var known in new[] { typeof(IBuildingView), typeof(ISettlerWorkView), typeof(IWorldView), typeof(IComponentStateView<>), typeof(INavyQueries) })
            Assert.Contains(known, views);
        var found = Findings(views, Exceptions.Select(e => e.View).ToList());
        Assert.True(found.Count == 0, "marked views without their route (docs/remake/mod-api.md §5.3):\n" + string.Join("\n", found));
    }

    [Fact]
    public void TheExceptionsNameUnroutedViewsAndSayWhy()
    {
        var views = ViewsOf(Simulation).ToDictionary(Name);
        foreach (var (view, reason) in Exceptions)
        {
            Assert.False(string.IsNullOrWhiteSpace(reason), $"{view}: an exception without its reason");
            Assert.True(views.TryGetValue(view, out var t), $"{view}: no marked view of that name (take it off the list)");
            Assert.False(t!.IsDefined(typeof(ViewRouteAttribute), false), $"{view}: has its route now (take it off the list)");
        }
    }

    /// <summary>
    /// The rule finds an unrouted view: the fixtures below, of this assembly, as the rule selects them.
    /// </summary>
    [Fact]
    public void AnUnroutedViewFails()
    {
        var fixtures = ViewsOf([typeof(ViewRouteTests).Assembly]).Where(t => t.DeclaringType is null && t.Namespace == typeof(IUnroutedFixtureView).Namespace).ToList();
        Assert.Contains(typeof(IUnroutedFixtureView), fixtures);
        Assert.Contains(typeof(IAskedFixtureView), fixtures);
        // an unmarked view is not the rule's
        Assert.DoesNotContain(typeof(IUnmarkedFixtureView), fixtures);
        var found = Findings(fixtures, []);
        Assert.Contains(found, f => f.StartsWith(typeof(IUnroutedFixtureView).FullName + ": no route", StringComparison.Ordinal));
        Assert.Contains(found, f => f.StartsWith(typeof(IBothFixtureView).FullName + ": simulation-only and asked", StringComparison.Ordinal));
        Assert.Contains(found, f => f.StartsWith(typeof(IWrongCarrierFixtureView).FullName + ": streamed by System.String", StringComparison.Ordinal));
        Assert.DoesNotContain(found, f => f.StartsWith(typeof(IAskedFixtureView).FullName + ":", StringComparison.Ordinal));
        Assert.Equal(3, found.Count);
        // an exception takes the unrouted one off the findings
        Assert.Equal(2, Findings(fixtures, [typeof(IUnroutedFixtureView).FullName!]).Count);
    }

    /// <summary>
    /// The reader check of <c>ClientBoundaryTests.NoInterfaceCodeReadsASimulationOnlyView</c> finds a read of a simulation-only
    /// view: a local of its type, a member of it, a cast to it; it lets an asked view's read pass.
    /// </summary>
    [Fact]
    public void AReadOfASimulationOnlyViewIsFound()
    {
        const string source = """
            using Sadk.Engine.Simulation.ReadModel;
            namespace Probe;
            [SimulationOnly] public interface IHiddenView { int Secret { get; } }
            [Asked] public interface IOpenView { int Shown { get; } }
            public static class Reader
            {
                public static int Read(object o, IOpenView open)
                {
                    var hidden = (IHiddenView)o;
                    return hidden.Secret + open.Shown;
                }
            }
            """;
        var references = ((string)AppContext.GetData("TRUSTED_PLATFORM_ASSEMBLIES")!).Split(Path.PathSeparator)
            .Where(p => Path.GetFileName(p).StartsWith("System", StringComparison.Ordinal) || Path.GetFileName(p) is "netstandard.dll" or "mscorlib.dll")
            .Append(typeof(SimulationOnlyAttribute).Assembly.Location).Append(typeof(ModApiAttribute).Assembly.Location)
            .Select(p => (Microsoft.CodeAnalysis.MetadataReference)Microsoft.CodeAnalysis.MetadataReference.CreateFromFile(p));
        var tree = Microsoft.CodeAnalysis.CSharp.CSharpSyntaxTree.ParseText(source);
        var compilation = Microsoft.CodeAnalysis.CSharp.CSharpCompilation.Create("Probe", [tree], references,
            new Microsoft.CodeAnalysis.CSharp.CSharpCompilationOptions(Microsoft.CodeAnalysis.OutputKind.DynamicallyLinkedLibrary));
        Assert.Empty(compilation.GetDiagnostics().Where(d => d.Severity == Microsoft.CodeAnalysis.DiagnosticSeverity.Error));
        var hits = ClientBoundaryTests.SimulationOnlyReads(compilation.GetSemanticModel(tree), tree).Select(h => h.Text).ToList();
        Assert.Contains(hits, h => h.StartsWith("9: [IHiddenView]", StringComparison.Ordinal));
        Assert.Contains(hits, h => h.StartsWith("10: [IHiddenView]", StringComparison.Ordinal));
        Assert.DoesNotContain(hits, h => h.Contains("IOpenView", StringComparison.Ordinal));
    }
}

/// <summary>A view without a route: <see cref="ViewRouteTests.AnUnroutedViewFails"/>'s fixture.</summary>
[ModApi]
public interface IUnroutedFixtureView;

/// <summary>A routed view: the fixture the rule takes.</summary>
[ModApi]
[Asked]
public interface IAskedFixtureView;

/// <summary>Two routes that exclude each other.</summary>
[ModApi]
[Asked]
[SimulationOnly]
public interface IBothFixtureView;

/// <summary>A carrier that carries nothing.</summary>
[ModApi]
[Streamed(typeof(string))]
public interface IWrongCarrierFixtureView;

/// <summary>Not marked: not the rule's.</summary>
public interface IUnmarkedFixtureView;
