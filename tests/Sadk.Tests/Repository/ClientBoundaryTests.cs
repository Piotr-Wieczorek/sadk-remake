using System.Collections.Concurrent;
using Microsoft.CodeAnalysis;
using Microsoft.CodeAnalysis.CSharp;
using Microsoft.CodeAnalysis.CSharp.Syntax;
using Sadk.Audit;

namespace Sadk.Tests.Repository;

/// <summary>
/// The presentation reads the simulation only through the world's read-only views between two advances and changes it only
/// by commands (<c>docs/remake/sim-boundary.md</c> §4): the client never looks a system up, never holds the
/// concrete <c>World</c> and never casts a view back to it. Once the simulation runs on its own thread (§4.3), every such
/// read would be a race. The check is semantic (Roslyn, over <see cref="AuditWorkspace"/>): every type syntax that binds to
/// <c>Sadk.Engine.Simulation.World</c> and every expression whose type or converted type is it is a finding, however it is
/// written (a <c>var</c> local, a cast or call split across lines, a world reached through a property such as
/// <c>host.World</c>, a system lookup on it). Loading the workspace takes about 18 s, hence <c>[Heavy]</c>.
/// </summary>
[Heavy]
public class ClientBoundaryTests : IClassFixture<ClientBoundaryTests.Reading>
{
    /// <summary>
    /// The repository's projects and their files' semantic models, for as long as the class runs: every test walks the same
    /// files, and a model keeps what it has bound, which is nearly all the time a walk takes.
    /// </summary>
    public sealed class Reading : IDisposable
    {
        internal static Lazy<AuditWorkspace> Workspace { get; private set; } = Load();
        internal static readonly ConcurrentDictionary<SyntaxTree, SemanticModel> Models = new();

        static Lazy<AuditWorkspace> Load() => new(() =>
        {
            var dir = AppContext.BaseDirectory;
            while (dir is not null && !File.Exists(Path.Combine(dir, "Sadk.sln"))) dir = Path.GetDirectoryName(dir);
            return AuditWorkspace.Load(dir ?? throw new DirectoryNotFoundException("the repository root"));
        });

        public void Dispose()
        {
            Models.Clear();
            Workspace = Load();
        }
    }

    static Lazy<AuditWorkspace> Workspace => Reading.Workspace;

    static SemanticModel Model(AuditProject project, SyntaxTree tree) =>
        Reading.Models.GetOrAdd(tree, t => project.Compilation.GetSemanticModel(t));

    /// <summary>
    /// The presentation's projects. The map editor (<c>Sadk.MapEditor</c>) is not among them: its world stands still
    /// (<c>docs/remake/map-editor.md</c> §1), no tick driver runs it, and it is read and changed on the main thread through
    /// <c>Core.Game.Editing</c>, so the race this rule prevents cannot happen there; its test play is a match like any other,
    /// shown by <c>Sadk.Client</c>.
    /// </summary>
    static readonly string[] Presentation = ["Sadk.Client", "Sadk.MainMenu"];

    /// <summary>
    /// Where the concrete world is allowed, by containing type and member (lambdas and local functions inside included): the
    /// members that build it (from a map or a save), summarise the build and hand it to its host before the driver runs, the
    /// close that drops a world built after the load was left, and the match's driver service, which names its saves' file
    /// extension by the world's catalog once, as it is made.
    /// </summary>
    static readonly (string Type, string Member)[] Allowed =
    [
        ("MatchView", "Summarise"),
        ("MatchView", "PrepareWorld"),
        ("MatchView", "TakeWorld"),
        ("MatchView", "LoadSave"),
        // the build phase of the match: the world is taken from its build and handed to its host
        ("MatchView", "Load"),
        // a world whose build ended after the load was left: nobody took it, and the close drops it
        ("MatchView", "Close"),
        // the debug match builds its world and hands it to its host
        ("SimDebugOverlay", "Open"),
        // the save's file extension, by the world's catalog and patches, read once as the service is made (before the thread)
        ("SessionDriver", ".ctor"),
    ];

    static bool IsWorld(ITypeSymbol? type) =>
        type is INamedTypeSymbol { Name: "World" } named && named.ContainingNamespace.ToDisplayString() == "Sadk.Engine.Simulation";

    static bool InAllowedMember(SyntaxNode node, SemanticModel model)
    {
        foreach (var ancestor in node.Ancestors())
        {
            if (ancestor is not BaseMethodDeclarationSyntax method) continue;
            if (model.GetDeclaredSymbol(method) is { } symbol &&
                Allowed.Any(a => a.Type == symbol.ContainingType.Name && a.Member == symbol.Name)) return true;
        }
        return false;
    }

    static bool IsGenerated(SyntaxTree tree)
    {
        var path = tree.FilePath.Replace('\\', '/');
        if (path.Contains("/obj/") || path.Contains("/bin/") || path.EndsWith(".g.cs") || path.EndsWith(".designer.cs")) return true;
        return tree.GetRoot().GetLeadingTrivia().ToString().Contains("<auto-generated", StringComparison.OrdinalIgnoreCase);
    }

    [Fact]
    public void ThePresentationReadsTheSimulationOnlyThroughViews()
    {
        var found = Findings(Presentation.Concat(["Sadk.Presentation"]), simulationTypes: false,
            (node, model) => node switch
            {
                ExpressionSyntax e => model.GetTypeInfo(e) is var t && (IsWorld(t.Type) || IsWorld(t.ConvertedType)),
                SingleVariableDesignationSyntax d => model.GetDeclaredSymbol(d) is ILocalSymbol l && IsWorld(l.Type),
                _ => false,
            } && !InAllowedMember(node, model));
        Assert.True(found.Count == 0, "the presentation reaches into the simulation:\n" + string.Join("\n", found));
    }

    /// <summary>
    /// The shipped mods' and the test mods' interface code (their projects on Godot's side) holds no concrete world outside the
    /// types of the simulation's side (<see cref="IsSimulationType"/>: a system's <c>World</c> is its own), as the presentation
    /// holds none (<see cref="ThePresentationReadsTheSimulationOnlyThroughViews"/>): a mod's match part reads the shown world.
    /// The map editor's still world (<c>MapEditing.World</c>, which no tick driver runs: docs/remake/map-editor.md §1) is the
    /// editor's parts' to change, as <c>Sadk.MapEditor</c> is left out of the presentation's rule.
    /// </summary>
    [Fact]
    public void TheModsInterfaceCodeHoldsNoConcreteWorld()
    {
        var interfaceCode = ModProjects().Where(p => p.Compilation.ReferencedAssemblyNames.Any(a => a.Name == "GodotSharp")).ToList();
        Assert.Contains(interfaceCode, p => p.RelativeDirectory.TrimEnd('/') == "src/Mods/FirstPerson/Client");
        var found = Findings(interfaceCode.Select(p => p.Name), simulationTypes: true,
            (node, model) => node switch
            {
                ExpressionSyntax e => model.GetTypeInfo(e) is var t && (IsWorld(t.Type) || IsWorld(t.ConvertedType)),
                SingleVariableDesignationSyntax d => model.GetDeclaredSymbol(d) is ILocalSymbol l && IsWorld(l.Type),
                _ => false,
            } && !OfTheEditorsWorld(node, model));
        Assert.True(found.Count == 0, "a mod's interface code holds the concrete world (read the context's World):\n" + string.Join("\n", found));
    }

    // the map editor's still world: MapEditing's World, the access or its name
    static bool OfTheEditorsWorld(SyntaxNode node, SemanticModel model)
    {
        var access = node as MemberAccessExpressionSyntax ?? (node.Parent is MemberAccessExpressionSyntax parent && parent.Name == node ? parent : null);
        return access is not null && model.GetTypeInfo(access.Expression).Type is { Name: "MapEditing" } editing
               && editing.ContainingNamespace.ToDisplayString() == "Core.Game.Editing";
    }

    /// <summary>
    /// The driver's own code (docs/remake/mod-api.md §5.2): the types that make, own and advance the match's tick driver (the
    /// match's view, its session and the session's driver service, the debug world's overlay, the driver's node), and the
    /// members that hand it to the session part.
    /// </summary>
    static readonly string[] DriverTypes = ["MatchView", "MatchSession", "SessionDriver", "SimDebugOverlay", "SimDriver"];

    static readonly (string Type, string Member)[] DriverMembers =
    [
        // the session part makes the match's session over the driver
        ("BaseMatchParts", "InstallSession"),
        // the context carries the driver to that part, internal to core.game's client
        ("MatchContext", "Driver"),
    ];

    static bool IsDriver(ITypeSymbol? type) =>
        type is INamedTypeSymbol { Name: "SimHost" or "ISimHost" } named && named.ContainingNamespace.ToDisplayString() == "Sadk.Session";

    static bool InDriverCode(SyntaxNode node, SemanticModel model)
    {
        foreach (var ancestor in node.Ancestors())
        {
            switch (ancestor)
            {
                case BaseTypeDeclarationSyntax type when model.GetDeclaredSymbol(type) is INamedTypeSymbol declared && DriverTypes.Contains(declared.Name):
                    return true;
                case BaseMethodDeclarationSyntax or BasePropertyDeclarationSyntax when model.GetDeclaredSymbol(ancestor) is { } member
                                                                                        && DriverMembers.Any(d => d.Type == member.ContainingType?.Name && d.Member == member.Name):
                    return true;
            }
        }
        return false;
    }

    /// <summary>
    /// No presentation or mod code names the tick driver (docs/remake/mod-api.md §5.2): outside the driver's own code
    /// (<see cref="DriverTypes"/>, <see cref="DriverMembers"/>) no expression, type or local is a <c>SimHost</c> or an
    /// <c>ISimHost</c>, and nothing reads <c>SimDriver.Host</c>. A match part has the context's <c>IMatchHost</c> and the match's
    /// <c>IMatchDriver</c>; advancing, pausing and holding the ticks stay the driver's.
    /// </summary>
    [Fact]
    public void NoPresentationOrModCodeNamesTheDriver()
    {
        var found = Findings(Interface.Concat(ModProjects().Select(p => p.Name)), simulationTypes: false,
            (node, model) => node switch
            {
                ExpressionSyntax e when model.GetSymbolInfo(e).Symbol is IPropertySymbol { Name: "Host", ContainingType.Name: "SimDriver" } => true,
                ExpressionSyntax e => model.GetTypeInfo(e) is var t && (IsDriver(t.Type) || IsDriver(t.ConvertedType)),
                SingleVariableDesignationSyntax d => model.GetDeclaredSymbol(d) is ILocalSymbol l && IsDriver(l.Type),
                _ => false,
            } && !InDriverCode(node, model));
        Assert.True(found.Count == 0, "presentation or mod code names the tick driver (take the context's Host, IMatchHost, or the match's IMatchDriver):\n" + string.Join("\n", found));
    }

    // the shipped mods' and the test mods' projects of the workspace (the folders the mods' tests must find among them)
    static List<AuditProject> ModProjects()
    {
        var mods = Workspace.Value.Projects.Where(p => p.RelativeDirectory.StartsWith("src/Mods/", StringComparison.Ordinal)
                                                       || p.RelativeDirectory.StartsWith("tests/TestMods/", StringComparison.Ordinal)).ToList();
        foreach (var folder in new[] { "src/Mods/Fleet/Client", "src/Mods/FirstPerson/Client", "tests/TestMods/SelectionMod" })
            Assert.Contains(mods, p => p.RelativeDirectory.TrimEnd('/') == folder);
        return mods;
    }

    // every node of the projects' own code that hit takes, as "file:line: the line"; with simulationTypes the code of a type of
    // the simulation's side is left out (IsSimulationType)
    static SortedSet<string> Findings(IEnumerable<string> projects, bool simulationTypes, Func<SyntaxNode, SemanticModel, bool> hit)
    {
        var ws = Workspace.Value;
        var found = new SortedSet<string>(StringComparer.Ordinal);
        foreach (var name in projects)
        {
            var project = ws.Find(name) ?? throw new InvalidOperationException($"project {name} is not in the workspace");
            foreach (var tree in project.Compilation.SyntaxTrees.Where(t => !IsGenerated(t)))
            {
                var model = Model(project, tree);
                var lines = tree.GetText().Lines;
                var rel = Path.GetRelativePath(ws.Root, tree.FilePath).Replace('\\', '/');
                foreach (var node in tree.GetRoot().DescendantNodes())
                {
                    if (!hit(node, model)) continue;
                    if (simulationTypes && InSimulationType(node, model)) continue;
                    var line = lines.GetLineFromPosition(node.SpanStart);
                    found.Add($"{rel}:{line.LineNumber + 1}: {line.ToString().Trim()}");
                }
            }
        }
        return found;
    }

    /// <summary>
    /// Static members of core.game's systems the presentation may use: values fixed for the match or pure functions of their
    /// arguments, no world state.
    /// </summary>
    static readonly (string Type, string Member)[] AllowedStatics =
    [
        ("PlayerTable", "IsSlot"),
        ("PlayerTable", "SlotCount"),
        // the ticks a depleted deposit stays (the original's constant)
        ("ResourceSystem", "RemovalTicks"),
    ];

    /// <summary>
    /// A concrete class of the simulation's state: a system (<c>SimSystem</c>) or an entity (a class that implements
    /// <c>IEntityView</c>) of core.game or the engine. The presentation reads them through their views, which a published frame
    /// answers (docs/remake/sim-boundary.md §4.4).
    /// </summary>
    static bool IsSimulationClass(ITypeSymbol? type)
    {
        if (type is not INamedTypeSymbol { TypeKind: TypeKind.Class } named) return false;
        string assembly = named.ContainingAssembly?.Name ?? "";
        if (assembly is not ("Sadk.Simulation" or "Sadk.Engine")) return false;
        for (var t = named; t is not null; t = t.BaseType)
            if (t.Name == "SimSystem" && t.ContainingNamespace.ToDisplayString() == "Sadk.Engine.Simulation") return true;
        return named.AllInterfaces.Any(i => i.Name == "IEntityView");
    }

    [Fact]
    public void ThePresentationReadsNoConcreteSimulationClass()
    {
        var ws = Workspace.Value;
        var found = new SortedSet<string>(StringComparer.Ordinal);
        foreach (var name in Presentation)
        {
            var project = ws.Find(name) ?? throw new InvalidOperationException($"project {name} is not in the workspace");
            foreach (var tree in project.Compilation.SyntaxTrees.Where(t => !IsGenerated(t)))
            {
                var model = Model(project, tree);
                var lines = tree.GetText().Lines;
                var rel = Path.GetRelativePath(ws.Root, tree.FilePath).Replace('\\', '/');
                foreach (var node in tree.GetRoot().DescendantNodes())
                {
                    if (node.Parent is MemberAccessExpressionSyntax access && access.Expression == node
                        && model.GetSymbolInfo(access).Symbol is { IsStatic: true } member
                        && AllowedStatics.Any(a => a.Type == member.ContainingType?.Name && a.Member == member.Name)) continue;
                    if (node is TypeSyntax && node.Parent is not (MemberAccessExpressionSyntax or QualifiedNameSyntax) && node.Ancestors().Any(a => a is DocumentationCommentTriviaSyntax)) continue;
                    bool hit = node switch
                    {
                        ExpressionSyntax e => model.GetTypeInfo(e) is var t && (IsSimulationClass(t.Type) || IsSimulationClass(t.ConvertedType)),
                        SingleVariableDesignationSyntax d => model.GetDeclaredSymbol(d) is ILocalSymbol l && IsSimulationClass(l.Type),
                        _ => false,
                    };
                    if (!hit || InAllowedMember(node, model)) continue;
                    var line = lines.GetLineFromPosition(node.SpanStart);
                    found.Add($"{rel}:{line.LineNumber + 1}: {line.ToString().Trim()}");
                }
            }
        }
        Assert.True(found.Count == 0, "the presentation reads a concrete simulation class (read its view):\n" + string.Join("\n", found));
    }

    /// <summary>
    /// The types the characters' drawing is handed besides those of its own files (docs/remake/sim-boundary.md §4.4, "The
    /// settlers from the change stream"); with the files of <c>src/Sadk.Client/Characters/</c> (the settlers', the ships' and
    /// the layer's) and every lambda the client assigns to a member of a type declared there (the delegates the feeds wire into
    /// the drawing), they are what the test keeps off the world.
    /// </summary>
    static readonly string[] DrawingTypes = ["DepositWorkObjects"];

    /// <summary>
    /// What the settlers' drawing may not touch: the world (<c>World</c>, <c>ShownWorld</c>, a frame) and every view interface
    /// of the simulation's assemblies (an interface whose name ends in <c>View</c>, <c>IWorldView</c> among them) but the grid
    /// mirror's <c>IMapView</c>, which the records' patches keep.
    /// </summary>
    static bool IsWorldRead(ITypeSymbol? type)
    {
        if (type is not INamedTypeSymbol named) return false;
        string assembly = named.ContainingAssembly?.Name ?? "";
        if (assembly is not ("Sadk.Engine" or "Sadk.Simulation" or "Sadk.Session")) return false;
        if (named.Name is "World" or "ShownWorld" or "WorldFrame" or "IWorldFrame") return true;
        return named.TypeKind == TypeKind.Interface && named.Name.EndsWith("View", StringComparison.Ordinal) && named.Name != "IMapView";
    }

    static bool InCharacters(string rel) => rel.StartsWith("src/Sadk.Client/Characters/", StringComparison.Ordinal);

    // the node lies in a drawing type, or in a lambda assigned to a member of one
    static bool InDrawing(SyntaxNode node, SemanticModel model, ISet<INamedTypeSymbol> drawing)
    {
        foreach (var ancestor in node.Ancestors())
        {
            if (ancestor is BaseTypeDeclarationSyntax type && model.GetDeclaredSymbol(type) is INamedTypeSymbol declared
                && (drawing.Contains(declared) || DrawingTypes.Contains(declared.Name))) return true;
            if (ancestor is LambdaExpressionSyntax lambda && lambda.Parent is AssignmentExpressionSyntax assignment && assignment.Right == lambda
                && model.GetSymbolInfo(assignment.Left).Symbol is { ContainingType: { } owner } && drawing.Contains(owner)) return true;
        }
        return false;
    }

    /// <summary>
    /// The settlers' figures and the ships are drawn only from the tick records (pattern 3, docs/remake/sim-boundary.md §4.4):
    /// the drawing reads no view and no world member but <c>Map</c>, the grid mirror. A read of the live world per frame would
    /// come back as a finding here.
    /// </summary>
    [Fact]
    public void TheSettlersDrawingReadsOnlyTheRecords()
    {
        var found = WorldReads(InCharacters, ["SettlerFeed", "CharacterEvasion", "ShipFeed"]);
        Assert.True(found.Count == 0, "the characters' drawing reads the world (take it from the tick records):\n" + string.Join("\n", found));
    }

    /// <summary>
    /// The files of the world's drawing besides the characters', which come from the tick records alone
    /// (docs/remake/sim-boundary.md §4.4, pattern 3), each a folder (ending in <c>/</c>) or a file: the goods, the buildings,
    /// the streets and door paths, the animals and deposits, the map objects with the buoys' fires, the scene's effects, and
    /// the feeds' wiring itself. A group is added when its drawing is moved to the change stream, and none is taken away.
    /// </summary>
    static readonly string[] StreamedDrawing =
    [
        "src/Sadk.Client/Goods/",
        "src/Sadk.Client/Buildings/",
        "src/Sadk.Client/Streets/",
        "src/Sadk.Client/LivingMap/",
        "src/Sadk.Client/Objects/",
        "src/Sadk.Client/Particles/",
        "src/Sadk.Client/WorldFeeds.cs",
        "src/Sadk.Client/BaseFeeds.cs",
    ];

    static bool InStreamedDrawing(string rel) =>
        StreamedDrawing.Any(part => part.EndsWith('/') ? rel.StartsWith(part, StringComparison.Ordinal) : rel == part);

    /// <summary>
    /// The groups of the world's drawing that are fed by the tick records (<see cref="StreamedDrawing"/>) read no view and no
    /// world member but <c>Map</c>, the grid mirror; nor does a lambda the client assigns to a member of a type declared there.
    /// </summary>
    [Fact]
    public void TheWorldsDrawingReadsOnlyTheRecords()
    {
        var found = WorldReads(InStreamedDrawing,
            ["GoodsFeed", "SimulationBuildings", "SimulationStreets", "AnimalFeed", "DepositGrowth", "RouteBuoyFires", "SimulationObjects",
                "SceneEffects", "WorldFeeds"]);
        Assert.True(found.Count == 0, "the world's drawing reads the world (take it from the tick records):\n" + string.Join("\n", found));
    }

    /// <summary>
    /// The projects whose code runs on the main thread of a match: the base game's client and main menu and the presentation
    /// library they build on.
    /// </summary>
    static readonly string[] Interface = ["Sadk.Client", "Sadk.MainMenu", "Sadk.Presentation"];

    /// <summary>
    /// Where the interface may read the live world outside a query, by containing type and member: the match's set-up, before
    /// its simulation thread starts, and its teardown after the thread stopped (docs/remake/sim-boundary.md §10).
    /// </summary>
    static readonly (string Type, string Member)[] SetUp =
    [
        ("MatchView", "Load"),
    ];

    // a view of the live world besides the facade: an interface of the simulation's assemblies named ...View or ...Queries.
    // The grid mirror's IMapView is what the main thread reads the grids through; IWorldView is the facade itself.
    static bool IsLiveView(ITypeSymbol? type)
    {
        if (type is not INamedTypeSymbol { TypeKind: TypeKind.Interface } named) return false;
        string assembly = named.ContainingAssembly?.Name ?? "";
        if (assembly is not ("Sadk.Engine" or "Sadk.Simulation" or "Sadk.Session")) return false;
        if (named.Name is "IMapView" or "IWorldView") return false;
        return named.Name.EndsWith("View", StringComparison.Ordinal) || named.Name.EndsWith("Queries", StringComparison.Ordinal);
    }

    // the world as a whole: the facade's interface and class, the concrete world, a published frame
    static bool IsWorldAsAWhole(ITypeSymbol? type) =>
        type is INamedTypeSymbol named && named.Name is "IWorldView" or "ShownWorld" or "World" or "IWorldFrame" or "WorldFrame"
        && (type.ContainingAssembly?.Name ?? "") is "Sadk.Engine";

    static bool IsMarkedReadsWorld(ISymbol symbol) => symbol.GetAttributes().Any(a => a.AttributeClass?.Name == "ReadsWorldAttribute");

    // the symbol is marked [ReadsWorld], lies in marked code, or overrides or implements a marked member (a content class's
    // Read, a box's Actions): the thread that holds the world calls it
    static bool HasReadsWorld(ISymbol? symbol)
    {
        for (var s = symbol; s is not null; s = s.ContainingSymbol)
        {
            if (IsMarkedReadsWorld(s)) return true;
            switch (s)
            {
                case IMethodSymbol method:
                    for (var o = method.OverriddenMethod; o is not null; o = o.OverriddenMethod)
                        if (IsMarkedReadsWorld(o)) return true;
                    if (ImplementsMarked(method)) return true;
                    break;
                case IPropertySymbol property:
                    for (var o = property.OverriddenProperty; o is not null; o = o.OverriddenProperty)
                        if (IsMarkedReadsWorld(o)) return true;
                    if (ImplementsMarked(property)) return true;
                    break;
            }
        }
        return false;
    }

    static bool ImplementsMarked(ISymbol member)
    {
        if (member.ContainingType is not { } type) return false;
        foreach (var iface in type.AllInterfaces)
            foreach (var declared in iface.GetMembers(member.Name))
                if (IsMarkedReadsWorld(declared) && SymbolEqualityComparer.Default.Equals(type.FindImplementationForInterfaceMember(declared), member))
                    return true;
        return false;
    }

    // the function written at the node is given to marked code: assigned to a marked member, or passed for a marked parameter
    // (through a conditional, a cast or parentheses)
    static bool GivenToMarked(SyntaxNode function, SemanticModel model)
    {
        var node = function;
        while (node.Parent is ParenthesizedExpressionSyntax or ConditionalExpressionSyntax or CastExpressionSyntax
               || node.Parent is BinaryExpressionSyntax { RawKind: (int)SyntaxKind.CoalesceExpression })
            node = node.Parent!;
        switch (node.Parent)
        {
            case AssignmentExpressionSyntax assignment when assignment.Right == node:
                return model.GetSymbolInfo(assignment.Left).Symbol is { } target && IsMarkedReadsWorld(target);
            case ArgumentSyntax argument:
                return model.GetOperation(argument) is Microsoft.CodeAnalysis.Operations.IArgumentOperation { Parameter: { } parameter }
                       && IsMarkedReadsWorld(parameter);
            case EqualsValueClauseSyntax { Parent: { } declaration }:
                return model.GetDeclaredSymbol(declaration) is { } declared && IsMarkedReadsWorld(declared);
        }
        return false;
    }

    static bool IsQueryType(INamedTypeSymbol? type) =>
        type is not null && (type.Name == "IWorldQuery" || type.AllInterfaces.Any(i => i.Name == "IWorldQuery"));

    static bool TakesTheWorld(IMethodSymbol method) =>
        method.Parameters.Any(p => IsWorldAsAWhole(p.Type) || IsLiveView(p.Type))
        || method.ReducedFrom is { } unreduced && unreduced.Parameters.Any(p => IsWorldAsAWhole(p.Type) || IsLiveView(p.Type));

    // the code at the node may read the live world: it lies in a query, in marked code, in a function that is handed the
    // world as its parameter (a question written as a lambda), or in the match's set-up
    static bool MayReadTheWorld(SyntaxNode node, SemanticModel model)
    {
        foreach (var ancestor in node.AncestorsAndSelf())
        {
            switch (ancestor)
            {
                case AnonymousFunctionExpressionSyntax lambda:
                    if (model.GetSymbolInfo(lambda).Symbol is IMethodSymbol asked && asked.Parameters.Any(p => IsWorldAsAWhole(p.Type) || IsLiveView(p.Type)))
                        return true;
                    if (GivenToMarked(lambda, model)) return true;
                    break;
                case BaseTypeDeclarationSyntax type:
                    if (model.GetDeclaredSymbol(type) is INamedTypeSymbol declared && (IsQueryType(declared) || HasReadsWorld(declared))) return true;
                    break;
                case MemberDeclarationSyntax member when member is BaseMethodDeclarationSyntax or BasePropertyDeclarationSyntax:
                    if (model.GetDeclaredSymbol(member) is { } symbol)
                    {
                        if (HasReadsWorld(symbol)) return true;
                        if (SetUp.Any(a => a.Type == symbol.ContainingType?.Name && a.Member == symbol.Name)) return true;
                    }
                    break;
                case LocalFunctionStatementSyntax local:
                    if (model.GetDeclaredSymbol(local) is { } function && HasReadsWorld(function)) return true;
                    break;
            }
        }
        return false;
    }

    // what the node reads of the live world, null when nothing
    static string? LiveRead(SyntaxNode node, SemanticModel model)
    {
        switch (node)
        {
            // a parameter that only passes the world or a view along is no read; what reads it is found where it is read
            case TypeSyntax t when t.Parent is ParameterSyntax:
                return null;
            case InvocationExpressionSyntax call when model.GetSymbolInfo(call).Symbol is IMethodSymbol method:
                if (method.MethodKind == MethodKind.DelegateInvoke && TakesTheWorld(method)) return "a question is asked on the main thread";
                if (HasReadsWorld(method)) return $"{method.ContainingType?.Name}.{method.Name} reads the world";
                if (method.Name == "Answer" && IsQueryType(method.ContainingType) && TakesTheWorld(method)) return "a query is answered on the main thread";
                if (method.Name is "View" or "TryGet" or "Query" && IsWorldAsAWhole(method.ContainingType)) return $"the world's {method.Name}";
                if (TakesTheWorld(method) && (method.ContainingAssembly?.Name ?? "") == "Sadk.Simulation" && !IsQueryType(method.ContainingType))
                    return $"{method.ContainingType?.Name}.{method.Name} reads the world";
                break;
            case ObjectCreationExpressionSyntax or ImplicitObjectCreationExpressionSyntax when model.GetSymbolInfo(node).Symbol is IMethodSymbol made:
                if (HasReadsWorld(made)) return $"{made.ContainingType?.Name} reads the world";
                break;
            case MemberAccessExpressionSyntax access when model.GetSymbolInfo(access).Symbol is IPropertySymbol or IFieldSymbol:
                // a constant of marked code is no read
                if (model.GetSymbolInfo(access).Symbol is IFieldSymbol { IsConst: true } or IFieldSymbol { IsStatic: true, IsReadOnly: true }) break;
                if (HasReadsWorld(model.GetSymbolInfo(access).Symbol)) return $"{access.Name.Identifier.Text} reads the world";
                break;
        }
        bool view = node switch
        {
            ExpressionSyntax e => model.GetTypeInfo(e) is var t && (IsLiveView(t.Type) || IsLiveView(t.ConvertedType)),
            SingleVariableDesignationSyntax d => model.GetDeclaredSymbol(d) is ILocalSymbol l && IsLiveView(l.Type),
            _ => false,
        };
        return view ? "a view of the live world" : null;
    }

    /// <summary>
    /// The interface reads nothing of the live world (pattern 3, docs/remake/sim-boundary.md §4.4 "The interface's reads"): on
    /// the main thread of a match it has the tick records, the grid mirror, the match's fixed values and the answers of its
    /// queries. In the base game's presentation a view interface of the simulation is named, a query answered, the world's
    /// <c>View</c>, <c>TryGet</c> or <c>Query</c> called, a function asked that takes the world, and code marked
    /// <c>[ReadsWorld]</c> used only where the thread that holds the world runs it: in a type that implements
    /// <c>IWorldQuery</c>, in marked code (and what overrides or implements a marked member), in a lambda that takes the world
    /// or is given to a marked member or parameter, and in the match's set-up (<see cref="SetUp"/>).
    /// </summary>
    [Fact]
    public void TheInterfaceReadsNoLiveWorld()
    {
        var found = LiveReads(Interface, simulationTypes: false);
        Assert.True(found.Count == 0, "the interface reads the live world (ask a query, sim-boundary.md §4.4):\n" + string.Join("\n", found));
    }

    // the reads of the live world in the projects' code that lie outside every place that may read it (MayReadTheWorld), as
    // "file:line: [what] the line". With simulationTypes the code of a type of the simulation's side may read too
    // (IsSimulationType).
    static SortedSet<string> LiveReads(IEnumerable<string> projects, bool simulationTypes)
    {
        var ws = Workspace.Value;
        var found = new SortedSet<string>(StringComparer.Ordinal);
        foreach (var name in projects)
        {
            var project = ws.Find(name) ?? throw new InvalidOperationException($"project {name} is not in the workspace");
            foreach (var tree in project.Compilation.SyntaxTrees.Where(t => !IsGenerated(t)))
            {
                var model = Model(project, tree);
                var lines = tree.GetText().Lines;
                var rel = Path.GetRelativePath(ws.Root, tree.FilePath).Replace('\\', '/');
                foreach (var node in tree.GetRoot().DescendantNodes())
                {
                    if (LiveRead(node, model) is not { } what || MayReadTheWorld(node, model)) continue;
                    if (simulationTypes && InSimulationType(node, model)) continue;
                    var line = lines.GetLineFromPosition(node.SpanStart);
                    found.Add($"{rel}:{line.LineNumber + 1}: [{what}] {line.ToString().Trim()}");
                }
            }
        }
        return found;
    }

    // a type of the simulation's side: it derives from a class, or implements an interface, of the simulation, that is of the assembly
    // Sadk.Simulation, or the engine's namespace Sadk.Engine.Simulation outside its read model: a system, a rule's layer, a
    // piece, a command, a component's state, a victory condition; or it is marked a slot's implementation, [SlotImplementation]
    // (or its deprecated name [Rule]). Its code runs on the thread that holds the world.
    static bool IsSimulationType(INamedTypeSymbol type)
    {
        static bool OfTheSimulation(INamedTypeSymbol t)
        {
            string assembly = t.ContainingAssembly?.Name ?? "", ns = t.ContainingNamespace?.ToDisplayString() ?? "";
            return assembly == "Sadk.Simulation"
                   || assembly == "Sadk.Engine" && ns.StartsWith("Sadk.Engine.Simulation", StringComparison.Ordinal)
                                                && !ns.StartsWith("Sadk.Engine.Simulation.ReadModel", StringComparison.Ordinal);
        }
        // a rule's layer by its mark: the layers' base classes are generated, and the audit's compilations hold no generated code
        if (type.GetAttributes().Any(a => a.AttributeClass is { Name: "SlotImplementationAttribute" or "RuleAttribute" } mark && OfTheSimulation(mark))) return true;
        for (var b = type.BaseType; b is not null; b = b.BaseType)
            if (OfTheSimulation(b)) return true;
        return type.AllInterfaces.Any(OfTheSimulation);
    }

    static bool InSimulationType(SyntaxNode node, SemanticModel model) =>
        node.AncestorsAndSelf().OfType<BaseTypeDeclarationSyntax>().Any(t => model.GetDeclaredSymbol(t) is INamedTypeSymbol declared && IsSimulationType(declared));

    /// <summary>
    /// The shipped mods and the test mods keep the rule of <see cref="TheInterfaceReadsNoLiveWorld"/> in their interface code:
    /// outside the types of the simulation's side (systems, rule layers, pieces, commands, component states: they run on the
    /// thread that holds the world) a mod reads the live world only in a question, in marked code or in a function that is
    /// handed the world.
    /// </summary>
    [Fact]
    public void TheModsInterfaceCodeReadsNoLiveWorld()
    {
        var found = LiveReads(ModProjects().Select(p => p.Name), simulationTypes: true);
        Assert.True(found.Count == 0, "a mod's interface code reads the live world (ask a query, sim-boundary.md §4.4):\n" + string.Join("\n", found));
    }

    static bool IsSimulationOnly(ITypeSymbol? type) =>
        type is INamedTypeSymbol { TypeKind: TypeKind.Interface } named
        && named.OriginalDefinition.GetAttributes().Any(a => a.AttributeClass is { Name: "SimulationOnlyAttribute" } mark
                                                             && mark.ContainingNamespace.ToDisplayString() == "Sadk.Engine.Simulation.ReadModel");

    /// <summary>
    /// The nodes of <paramref name="tree"/> that read a view marked simulation-only (<c>[SimulationOnly]</c>,
    /// docs/remake/mod-api.md §5.3): an expression or a local of the view's type, or a member of it, as "line: what". The
    /// interface's code may not name such a view anywhere, a question's answer and <c>[ReadsWorld]</c> code included: a view the
    /// interface reads is asked or streamed.
    /// </summary>
    internal static IEnumerable<(SyntaxNode Node, string Text)> SimulationOnlyReads(SemanticModel model, SyntaxTree tree)
    {
        var lines = tree.GetText().Lines;
        foreach (var node in tree.GetRoot().DescendantNodes())
        {
            string? view = node switch
            {
                ExpressionSyntax e when model.GetTypeInfo(e) is var t && (IsSimulationOnly(t.Type) || IsSimulationOnly(t.ConvertedType)) =>
                    (IsSimulationOnly(t.Type) ? t.Type : t.ConvertedType)!.Name,
                ExpressionSyntax e when model.GetSymbolInfo(e).Symbol is { ContainingType: { } owner } && IsSimulationOnly(owner) => owner.Name,
                SingleVariableDesignationSyntax d when model.GetDeclaredSymbol(d) is ILocalSymbol l && IsSimulationOnly(l.Type) => l.Type.Name,
                _ => null,
            };
            if (view is null) continue;
            var line = lines.GetLineFromPosition(node.SpanStart);
            yield return (node, $"{line.LineNumber + 1}: [{view}] {line.ToString().Trim()}");
        }
    }

    /// <summary>
    /// No view marked simulation-only has a reader on the main thread (docs/remake/mod-api.md §5.3): the interface's projects, the
    /// questions core.game answers for it (<c>src/Sadk.Simulation/ReadModel/</c>) and the mods' interface code (outside their
    /// types of the simulation's side) name none. A view marked so to get around a reader comes back here.
    /// </summary>
    [Fact]
    public void NoInterfaceCodeReadsASimulationOnlyView()
    {
        var ws = Workspace.Value;
        var found = new SortedSet<string>(StringComparer.Ordinal);
        var interfaceCode = ModProjects().Where(p => p.Compilation.ReferencedAssemblyNames.Any(a => a.Name == "GodotSharp")).Select(p => p.Name);
        foreach (var name in Interface.Concat(interfaceCode).Append("Sadk.Simulation"))
        {
            var project = ws.Find(name) ?? throw new InvalidOperationException($"project {name} is not in the workspace");
            foreach (var tree in project.Compilation.SyntaxTrees.Where(t => !IsGenerated(t)))
            {
                var rel = Path.GetRelativePath(ws.Root, tree.FilePath).Replace('\\', '/');
                if (name == "Sadk.Simulation" && !rel.StartsWith("src/Sadk.Simulation/ReadModel/", StringComparison.Ordinal)) continue;
                var model = Model(project, tree);
                bool mod = !Interface.Contains(name) && name != "Sadk.Simulation";
                foreach (var (node, text) in SimulationOnlyReads(model, tree))
                    if (!mod || !InSimulationType(node, model)) found.Add($"{rel}:{text}");
            }
        }
        Assert.True(found.Count == 0, "the main thread reads a view marked simulation-only (mark it [Asked] or [Streamed]):\n" + string.Join("\n", found));
    }

    // every read of the world (IsWorldRead, but its Map) in the client's files that inFiles takes, in the types they declare,
    // in the handed types (DrawingTypes) and in the lambdas assigned to a member of a type declared there; expected names the
    // types that must be among the declared ones (the test looks at the files it means to)
    static SortedSet<string> WorldReads(Func<string, bool> inFiles, string[] expected)
    {
        var ws = Workspace.Value;
        var project = ws.Find("Sadk.Client") ?? throw new InvalidOperationException("project Sadk.Client is not in the workspace");
        var trees = project.Compilation.SyntaxTrees.Where(t => !IsGenerated(t)).ToList();
        // the types declared in the drawing's files
        var drawing = new HashSet<INamedTypeSymbol>(SymbolEqualityComparer.Default);
        foreach (var tree in trees)
        {
            if (!inFiles(Path.GetRelativePath(ws.Root, tree.FilePath).Replace('\\', '/'))) continue;
            var model = Model(project, tree);
            foreach (var type in tree.GetRoot().DescendantNodes().OfType<BaseTypeDeclarationSyntax>())
                if (model.GetDeclaredSymbol(type) is INamedTypeSymbol symbol) drawing.Add(symbol);
        }
        foreach (var name in expected) Assert.Contains(drawing, t => t.Name == name);
        var found = new SortedSet<string>(StringComparer.Ordinal);
        foreach (var tree in trees)
        {
            var model = Model(project, tree);
            var lines = tree.GetText().Lines;
            var rel = Path.GetRelativePath(ws.Root, tree.FilePath).Replace('\\', '/');
            foreach (var node in tree.GetRoot().DescendantNodes())
            {
                bool hit = node switch
                {
                    ExpressionSyntax e => model.GetTypeInfo(e) is var t && (IsWorldRead(t.Type) || IsWorldRead(t.ConvertedType)),
                    SingleVariableDesignationSyntax d => model.GetDeclaredSymbol(d) is ILocalSymbol l && IsWorldRead(l.Type),
                    _ => false,
                };
                if (!hit) continue;
                // the grid mirror: the world's Map
                if (node.Parent is MemberAccessExpressionSyntax { Name.Identifier.Text: "Map" } map && map.Expression == node) continue;
                if (!inFiles(rel) && !InDrawing(node, model, drawing)) continue;
                var line = lines.GetLineFromPosition(node.SpanStart);
                found.Add($"{rel}:{line.LineNumber + 1}: {line.ToString().Trim()}");
            }
        }
        return found;
    }
}
