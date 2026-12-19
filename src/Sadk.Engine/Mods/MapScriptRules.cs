using Microsoft.CodeAnalysis;
using Microsoft.CodeAnalysis.CSharp;
using Microsoft.CodeAnalysis.CSharp.Syntax;

namespace Sadk.Engine.Mods;

/// <summary>
/// What a map's C# script may be (docs/remake/map-editor.md §6.2), looked up in the compiled sources against the mod set's
/// <see cref="MapScriptSurface"/> and said with file and line:
/// <list type="bullet">
/// <item><description>the files have exactly one class that implements <c>IMapScript</c> (derived from a base class of the
/// surface: core.game's <c>MapScript</c>);</description></item>
/// <item><description>what a match fixes before it starts is a mod's and refused (the surface's <see cref="MapScriptSurface.ModsOwn"/>:
/// systems, game commands, rules, named implementations, component types, mod entry points, Lua functions) and so are Harmony
/// patches;</description></item>
/// <item><description>a trigger of a base class takes a method of the script by its name, never a lambda: a save names it;</description></item>
/// <item><description>the cheap mistakes that would part two machines of a match, or a match from its save, are warnings: the
/// machine's clock and random numbers, threads, files, static and unsaved fields, the order of a dictionary.</description></item>
/// </list>
/// </summary>
public static class MapScriptRules
{
    static readonly string Marker = typeof(Simulation.IMapScript).FullName!, Saved = typeof(Simulation.SavedAttribute).FullName!;

    // types whose use parts the machines of a match, and members that do of types that are otherwise fine
    static readonly (string Type, string Why)[] Unsafe =
    [
        ("System.Random", "gives every machine of the match other numbers: use RandomNumber(from, to)"),
        ("System.Diagnostics.Stopwatch", "reads this machine's clock: the match's time is Tick and Seconds, and After(…) and Every(…) wait"),
        ("System.TimeProvider", "reads this machine's clock: the match's time is Tick and Seconds, and After(…) and Every(…) wait"),
        ("System.Threading.Tasks.Task", "runs beside the match, at another moment on every machine: use After(…), Every(…) and When(…)"),
        ("System.Threading.Tasks.Task<TResult>", "runs beside the match, at another moment on every machine: use After(…), Every(…) and When(…)"),
        ("System.Threading.Tasks.Parallel", "runs beside the match, at another moment on every machine: use After(…), Every(…) and When(…)"),
        ("System.Threading.Thread", "runs beside the match, at another moment on every machine: use After(…), Every(…) and When(…)"),
        ("System.Threading.Timer", "runs beside the match, at another moment on every machine: use After(…) and Every(…)"),
        ("System.Timers.Timer", "runs beside the match, at another moment on every machine: use After(…) and Every(…)"),
        ("System.Threading.ThreadPool", "runs beside the match, at another moment on every machine: use After(…), Every(…) and When(…)"),
        ("System.IO.File", "reads this machine's files, which the other machines of the match do not have"),
        ("System.IO.Directory", "reads this machine's files, which the other machines of the match do not have"),
        ("System.Net.Http.HttpClient", "asks the network, which answers every machine of the match otherwise"),
        ("System.Environment", "reads this machine: the other machines of the match differ"),
        ("System.HashCode", "is another number in every run of the game"),
        ("System.Console", "is seen by nobody: use Log(…)"),
    ];

    static readonly (string Type, string Member, string Why)[] UnsafeMembers =
    [
        ("System.DateTime", "Now", "reads this machine's clock: the match's time is Tick and Seconds"),
        ("System.DateTime", "UtcNow", "reads this machine's clock: the match's time is Tick and Seconds"),
        ("System.DateTime", "Today", "reads this machine's clock: the match's time is Tick and Seconds"),
        ("System.DateTimeOffset", "Now", "reads this machine's clock: the match's time is Tick and Seconds"),
        ("System.DateTimeOffset", "UtcNow", "reads this machine's clock: the match's time is Tick and Seconds"),
        ("System.Guid", "NewGuid", "gives every machine of the match another value: use RandomNumber(from, to)"),
        ("string", "GetHashCode", "is another number in every run of the game"),
        ("object", "GetHashCode", "is another number in every run of the game"),
    ];

    // the methods that change a collection
    static readonly HashSet<string> Mutators = new(StringComparer.Ordinal)
    {
        "Add", "AddRange", "Insert", "InsertRange", "Remove", "RemoveAt", "RemoveAll", "RemoveRange", "Clear", "Push", "Pop", "Enqueue", "Dequeue",
        "TryAdd", "TryDequeue", "TryPop", "UnionWith", "ExceptWith", "Sort", "Reverse",
    };

    // the script's methods in which a field need not be saved: what they set is set again after a load
    static readonly HashSet<string> SetsAnew = new(StringComparer.Ordinal) { "OnLoaded" };

    // a map's name comes with the map: of it only what any folder name may have is in the cache's; the surface the script is
    // compiled with is in the rules' name, so a set that registers more compiles again
    internal static SourceRules ForCompiler(string map, MapScriptSurface surface) =>
        new($"map script 2; {surface.Fingerprint}", "map-" + string.Concat(map.Select(ch => char.IsLetterOrDigit(ch) ? ch : '_')), surface.Usings.ToList(),
            c => Check(map, c, surface));

    static List<Diagnostic> Check(string map, Compilation compilation, MapScriptSurface surface)
    {
        var found = new List<Diagnostic>();
        var classes = new List<INamedTypeSymbol>();
        var marker = compilation.GetTypeByMetadataName(Marker);
        foreach (var tree in compilation.SyntaxTrees)
        {
            var model = compilation.GetSemanticModel(tree);
            foreach (var declared in tree.GetRoot().DescendantNodes().OfType<TypeDeclarationSyntax>())
                if (model.GetDeclaredSymbol(declared) is { } type)
                {
                    if (marker is not null && type is { TypeKind: TypeKind.Class, IsAbstract: false } && type.AllInterfaces.Contains(marker, SymbolEqualityComparer.Default)
                        && !classes.Contains(type, SymbolEqualityComparer.Default))
                        classes.Add(type);
                    if (DeclaresForAMod(type, compilation, surface) is { } what)
                        found.Add(Error(map, declared.Identifier, $"{type.Name} is {what}, which is fixed before a match starts: put it into a mod the map carries (map editor: Edit, Mods)"));
                }
            new Walker(map, model, found, surface).Visit(tree.GetRoot());
        }
        if (classes.Count == 0)
            found.Add(new Diagnostic(map, DiagnosticSeverity.Error, null,
                "error: the script has no class that derives from MapScript; the game runs \"public sealed class MyScript : MapScript { }\""));
        foreach (var more in classes.Skip(1))
            found.Add(At(map, DiagnosticSeverity.Error, more.Locations[0], $"error: {more.Name} derives from MapScript, and so does {classes[0].Name}: a map has one script class"));
        return found;
    }

    static string? DeclaresForAMod(INamedTypeSymbol type, Compilation compilation, MapScriptSurface surface)
    {
        foreach (var (name, what) in surface.ModsOwn)
        {
            if (compilation.GetTypeByMetadataName(name) is not { } forbidden) continue;
            if (type.GetAttributes().Any(a => Is(a.AttributeClass, forbidden)) || Is(type, forbidden) || type.AllInterfaces.Contains(forbidden, SymbolEqualityComparer.Default))
                return what;
        }
        return null;
    }

    static bool Is(INamedTypeSymbol? type, INamedTypeSymbol other)
    {
        for (; type is not null; type = type.BaseType)
            if (SymbolEqualityComparer.Default.Equals(type.OriginalDefinition, other)) return true;
        return false;
    }

    static Diagnostic Error(string map, SyntaxToken at, string message) => At(map, DiagnosticSeverity.Error, at.GetLocation(), $"error: {message}");

    static Diagnostic At(string map, DiagnosticSeverity severity, Location at, string message)
    {
        var line = at.GetMappedLineSpan();
        return new Diagnostic(map, severity, $"{line.Path}({line.StartLinePosition.Line + 1},{line.StartLinePosition.Character + 1})", message);
    }

    /// <summary>
    /// One file's statements: each mistake is said where it stands, a field's once.
    /// </summary>
    sealed class Walker(string map, SemanticModel model, List<Diagnostic> found, MapScriptSurface surface) : CSharpSyntaxWalker
    {
        readonly HashSet<ISymbol> unsaved = new(SymbolEqualityComparer.Default);

        void Warn(SyntaxNode at, string message) => found.Add(At(map, DiagnosticSeverity.Warning, at.GetLocation(), $"warning: {message}"));

        public override void VisitIdentifierName(IdentifierNameSyntax node)
        {
            base.VisitIdentifierName(node);
            if (model.GetSymbolInfo(node).Symbol is { } symbol) Look(node, symbol);
        }

        public override void VisitGenericName(GenericNameSyntax node)
        {
            base.VisitGenericName(node);
            if (model.GetSymbolInfo(node).Symbol is { } symbol) Look(node, symbol);
        }

        void Look(SimpleNameSyntax node, ISymbol symbol)
        {
            if (symbol.ContainingNamespace is { } space && InHarmony(space))
            {
                found.Add(At(map, DiagnosticSeverity.Error, node.GetLocation(), "error: a Harmony patch changes the game for every match: put it into a mod the map carries (map editor: Edit, Mods)"));
                return;
            }
            if (symbol is INamedTypeSymbol type)
            {
                string name = type.OriginalDefinition.ToDisplayString();
                foreach (var (forbidden, why) in Unsafe)
                    if (name == forbidden)
                    {
                        Warn(node, $"{type.Name} {why}");
                        return;
                    }
            }
            if (symbol is IMethodSymbol or IPropertySymbol && symbol.ContainingType is { } owner)
            {
                string name = owner.ToDisplayString();
                foreach (var (forbidden, member, why) in UnsafeMembers)
                    if (symbol.Name == member && name == forbidden)
                    {
                        Warn(node, $"{owner.Name}.{member} {why}");
                        return;
                    }
                if (name is "System.Math" or "System.MathF" && symbol.Name is "Sin" or "Cos" or "Tan" or "Asin" or "Acos" or "Atan" or "Atan2" or "Exp" or "Log" or "Pow")
                    Warn(node, $"{owner.Name}.{symbol.Name} may round otherwise on another machine: use whole numbers, or Distance(…) for places");
            }
        }

        static bool InHarmony(INamespaceSymbol space)
        {
            for (; space is { IsGlobalNamespace: false }; space = space.ContainingNamespace)
                if (space.Name == "HarmonyLib" && space.ContainingNamespace.IsGlobalNamespace) return true;
            return false;
        }

        public override void VisitFieldDeclaration(FieldDeclarationSyntax node)
        {
            base.VisitFieldDeclaration(node);
            if (node.Modifiers.Any(SyntaxKind.StaticKeyword) && !node.Modifiers.Any(SyntaxKind.ReadOnlyKeyword))
                foreach (var v in node.Declaration.Variables) WarnStatic(v, v.Identifier.Text);
            if (node.Modifiers.FirstOrDefault(m => m.IsKind(SyntaxKind.ReadOnlyKeyword)) is { RawKind: not 0 } fixedOne
                && model.GetDeclaredSymbol(node.Declaration.Variables[0])?.GetAttributes().Any(a => a.AttributeClass?.ToDisplayString() == Saved) == true)
                found.Add(Error(map, fixedOne, $"a [Saved] member is written by a load: take readonly away from {node.Declaration.Variables[0].Identifier.Text}"));
        }

        public override void VisitPropertyDeclaration(PropertyDeclarationSyntax node)
        {
            base.VisitPropertyDeclaration(node);
            if (node.Modifiers.Any(SyntaxKind.StaticKeyword) && node.AccessorList?.Accessors.Any(a => a.IsKind(SyntaxKind.SetAccessorDeclaration) && a.Body is null && a.ExpressionBody is null) == true)
                WarnStatic(node, node.Identifier.Text);
        }

        void WarnStatic(SyntaxNode at, string name) =>
            Warn(at, $"the static field {name} is not saved with the match and keeps its value into the next one: use a [Saved] field without static");

        public override void VisitMethodDeclaration(MethodDeclarationSyntax node)
        {
            base.VisitMethodDeclaration(node);
            if (node.Modifiers.Any(SyntaxKind.AsyncKeyword))
                Warn(node, $"the async method {node.Identifier.Text} goes on at another moment on every machine: use After(…), Every(…) and When(…)");
        }

        public override void VisitInvocationExpression(InvocationExpressionSyntax node)
        {
            base.VisitInvocationExpression(node);
            string called = node.Expression switch
            {
                SimpleNameSyntax n => n.Identifier.Text,
                MemberAccessExpressionSyntax m => m.Name.Identifier.Text,
                _ => "",
            };
            if (Mutators.Contains(called) && node.Expression is MemberAccessExpressionSyntax on) Changed(on.Expression);
            var info = model.GetSymbolInfo(node);
            // a trigger of a base class, whose methods a save names
            if ((info.Symbol ?? info.CandidateSymbols.FirstOrDefault())?.ContainingType is not { } owner
                || surface.TriggersOf(owner.OriginalDefinition.ToDisplayString()) is not { } triggers || !triggers.Contains(called)) return;
            foreach (var a in node.ArgumentList.Arguments)
                if (a.Expression is AnonymousFunctionExpressionSyntax)
                    found.Add(At(map, DiagnosticSeverity.Error, a.GetLocation(), $"error: {called}(…) takes a method of the script by its name, as in After(60, SendHelp): a save could not name this one"));
        }

        public override void VisitForEachStatement(ForEachStatementSyntax node)
        {
            base.VisitForEachStatement(node);
            GoesThrough(node);
        }

        // foreach (var (key, value) in …)
        public override void VisitForEachVariableStatement(ForEachVariableStatementSyntax node)
        {
            base.VisitForEachVariableStatement(node);
            GoesThrough(node);
        }

        void GoesThrough(CommonForEachStatementSyntax node)
        {
            if (model.GetTypeInfo(node.Expression).Type is INamedTypeSymbol type
                && type.OriginalDefinition.ToDisplayString() is var name && (name.StartsWith("System.Collections.Generic.Dictionary<", StringComparison.Ordinal)
                                                                            || name.StartsWith("System.Collections.Generic.HashSet<", StringComparison.Ordinal)))
                Warn(node.Expression, $"the order of a {type.Name} may differ after a load: go through it with OrderBy(…), or use a List or a SortedDictionary");
        }

        public override void VisitAssignmentExpression(AssignmentExpressionSyntax node)
        {
            base.VisitAssignmentExpression(node);
            Changed(node.Left);
        }

        public override void VisitPostfixUnaryExpression(PostfixUnaryExpressionSyntax node)
        {
            base.VisitPostfixUnaryExpression(node);
            if (node.IsKind(SyntaxKind.PostIncrementExpression) || node.IsKind(SyntaxKind.PostDecrementExpression)) Changed(node.Operand);
        }

        public override void VisitPrefixUnaryExpression(PrefixUnaryExpressionSyntax node)
        {
            base.VisitPrefixUnaryExpression(node);
            if (node.IsKind(SyntaxKind.PreIncrementExpression) || node.IsKind(SyntaxKind.PreDecrementExpression)) Changed(node.Operand);
        }

        // a member of the script's own class that changes in the match and is not [Saved]
        void Changed(ExpressionSyntax target)
        {
            while (target is ElementAccessExpressionSyntax element) target = element.Expression;
            if (model.GetSymbolInfo(target).Symbol is not { IsStatic: false } member || member is not (IFieldSymbol or IPropertySymbol)) return;
            if (member.Locations.FirstOrDefault() is not { IsInSource: true } declared || !DerivesFromBase(member.ContainingType, surface)) return;
            if (member is IPropertySymbol p && !IsAuto(p)) return;
            if (member.GetAttributes().Any(a => a.AttributeClass?.ToDisplayString() == Saved)) return;
            var inside = target.Ancestors().FirstOrDefault(a => a is BaseMethodDeclarationSyntax);
            if (inside is ConstructorDeclarationSyntax || inside is MethodDeclarationSyntax method && SetsAnew.Contains(method.Identifier.Text)) return;
            if (unsaved.Add(member))
                found.Add(At(map, DiagnosticSeverity.Warning, declared, $"warning: {member.Name} changes in the match and is not saved with it, so a loaded match has its first value again: write [Saved] before it"));
        }

        static bool IsAuto(IPropertySymbol p) =>
            p.ContainingType.GetMembers().OfType<IFieldSymbol>().Any(f => SymbolEqualityComparer.Default.Equals(f.AssociatedSymbol, p));

        static bool DerivesFromBase(INamedTypeSymbol? type, MapScriptSurface surface)
        {
            for (; type is not null; type = type.BaseType)
                if (surface.TriggersOf(type.OriginalDefinition.ToDisplayString()) is not null) return true;
            return false;
        }
    }
}
