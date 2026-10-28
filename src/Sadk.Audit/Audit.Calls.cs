using System.Collections.Concurrent;
using Microsoft.CodeAnalysis;
using Microsoft.CodeAnalysis.CSharp;
using Microsoft.CodeAnalysis.CSharp.Syntax;

namespace Sadk.Audit;

public sealed partial class Audit
{
    /// <summary>
    /// A use of a static class's member from another area (category 3, rule <c>static-rule</c>): collected per use,
    /// reported per class.
    /// </summary>
    sealed record StaticUse(INamedTypeSymbol Class, string Member, string CallerArea);

    readonly ConcurrentBag<StaticUse> staticUses = [];

    /// <summary>
    /// The callers of the base game's methods named like decisions (<see cref="DecisionName"/>), by the method's
    /// documentation id.
    /// </summary>
    readonly ConcurrentDictionary<string, ConcurrentBag<string>> decisionCallers = new(StringComparer.Ordinal);

    /// <summary>
    /// The decisions (by documentation id) with a caller a mod cannot replace; a decision whose callers are all replaceable
    /// (<see cref="Replaceable"/>) is open through them.
    /// </summary>
    readonly ConcurrentDictionary<string, byte> decisionsCalledClosed = new(StringComparer.Ordinal);

    /// <summary>
    /// The references a walker resolves: names, constructions and constructor initializers.
    /// </summary>
    IEnumerable<(SyntaxNode Node, ISymbol Symbol)> References(TreeContext t)
    {
        foreach (var node in t.Tree.GetRoot().DescendantNodes())
        {
            ISymbol? symbol = null;
            switch (node)
            {
                case SimpleNameSyntax name when !InNameof(name) && name.Parent is not (UsingDirectiveSyntax or QualifiedNameSyntax { Parent: UsingDirectiveSyntax }):
                    symbol = t.Model.GetSymbolInfo(name).Symbol;
                    break;
                case BaseObjectCreationExpressionSyntax or ConstructorInitializerSyntax or PrimaryConstructorBaseTypeSyntax:
                    symbol = t.Model.GetSymbolInfo(node).Symbol;
                    break;
            }
            if (symbol is null) continue;
            symbol = Normalize(symbol);
            if (symbol is IMethodSymbol { MethodKind: MethodKind.LocalFunction or MethodKind.AnonymousFunction }) continue;
            if (symbol is not (IMethodSymbol or IPropertySymbol or IFieldSymbol or IEventSymbol or INamedTypeSymbol)) continue;
            // a constructor call's name resolves to its type, which the construction reports apart
            if (symbol is INamedTypeSymbol && node.Parent is BaseObjectCreationExpressionSyntax) continue;
            yield return (node, symbol);
        }
    }

    /// <summary>
    /// The member a call sits in can be replaced by a mod: it belongs to a named implementation (a class with a
    /// <c>[Named]</c>-derived attribute such as <c>[Rule]</c>, <c>[Ferry]</c>, <c>[ReturnDepot]</c>, or one implementing a
    /// <c>[GameRule]</c> or <c>[NamedContract]</c> interface), which a mod's own registered under the name replaces whole.
    /// A virtual member of any other class is not enough: nothing lets a mod put its subclass there.
    /// </summary>
    static bool Replaceable(ISymbol? caller)
    {
        for (var type = caller?.ContainingType; type is not null; type = type.ContainingType)
        {
            if (type.GetAttributes().Any(a => IsNamedAttribute(a.AttributeClass))) return true;
            if (type.AllInterfaces.Any(i => i.GetAttributes().Any(a => a.AttributeClass?.Name is "GameRuleAttribute" or "NamedContractAttribute"))) return true;
        }
        return false;
    }

    static bool IsNamedAttribute(INamedTypeSymbol? attribute)
    {
        for (var a = attribute; a is not null; a = a.BaseType)
            if (a.Name is "NamedAttribute" or "RuleAttribute") return true;
        return false;
    }

    static bool InNameof(SyntaxNode node) =>
        node.Ancestors().OfType<InvocationExpressionSyntax>().Any(i => i.Expression is IdentifierNameSyntax { Identifier.Text: "nameof" });

    /// <summary>
    /// Category 1 (and the uses of static classes for category 3) over one file of the base game.
    /// </summary>
    void CrossSystemCalls(TreeContext t)
    {
        foreach (var (node, symbol) in References(t))
        {
            var calleeArea = AreaOf(symbol);
            var calleeProject = ProjectOf(symbol);
            if (symbol is IMethodSymbol { MethodKind: MethodKind.Ordinary } decision && calleeProject?.Role == ProjectRole.BaseGame && DecisionName.IsMatch(decision.Name))
            {
                decisionCallers.GetOrAdd(decision.GetDocumentationCommentId()!, _ => []).Add(t.Container(node));
                if (!Replaceable(t.Model.GetEnclosingSymbol(node.SpanStart))) decisionsCalledClosed.TryAdd(decision.GetDocumentationCommentId()!, 0);
            }
            if (calleeArea is null || calleeProject is null || calleeArea == t.Area) continue;
            if (calleeProject.Role == ProjectRole.Mod) continue;
            if (symbol is not INamedTypeSymbol && symbol.ContainingType is { IsStatic: true } holder && calleeProject.Role == ProjectRole.BaseGame)
            {
                staticUses.Add(new StaticUse(holder, symbol.Name, t.Area));
            }
            var access = Effective(symbol);
            if (access is Accessibility.Public or Accessibility.Protected) continue;
            var subject = Name(symbol);
            string rule, need;
            if (symbol is INamedTypeSymbol type)
            {
                rule = "type";
                need = $"the type `{subject}` public (and [ModApi] where mods are meant to use it)";
                if (type.IsStatic) need = $"the rules of `{subject}` public, or as named rules";
            }
            else
            {
                rule = symbol is IMethodSymbol ? "call" : "access";
                need = symbol switch
                {
                    IMethodSymbol { MethodKind: MethodKind.Constructor } => $"a public way to create a `{symbol.ContainingType.Name}` (a [ModApi] factory or constructor)",
                    IMethodSymbol => $"the operation `{subject}` opened as [ModApi]",
                    IPropertySymbol or IFieldSymbol => $"`{subject}` readable (and settable where other systems set it) as [ModApi]",
                    _ => $"`{subject}` public as [ModApi]",
                };
            }
            t.Add(Category.CrossSystemCall, rule, node, subject, calleeArea,
                  $"{Keyword(access)} {Kind(symbol)} of {calleeArea}", need);
        }
    }

    static string Kind(ISymbol symbol) => symbol switch
    {
        IMethodSymbol { MethodKind: MethodKind.Constructor } => "constructor",
        IMethodSymbol => "method",
        IPropertySymbol => "property",
        IFieldSymbol { IsConst: true } => "constant",
        IFieldSymbol => "field",
        IEventSymbol => "event",
        INamedTypeSymbol t => t.TypeKind.ToString().ToLowerInvariant(),
        _ => symbol.Kind.ToString().ToLowerInvariant(),
    };

    /// <summary>
    /// Category 6 over one file of a mod: the engine's and the base game's public members and types it uses without a
    /// <c>[ModApi]</c> mark (on the member, on a declaring type, or on a member it overrides).
    /// </summary>
    void UnmarkedSurface(TreeContext t)
    {
        foreach (var (node, symbol) in References(t)) CheckMarked(t, node, symbol, symbol is INamedTypeSymbol ? "type" : "member");
        foreach (var decl in t.Tree.GetRoot().DescendantNodes().OfType<BaseTypeDeclarationSyntax>())
        {
            if (t.Model.GetDeclaredSymbol(decl) is not INamedTypeSymbol type) continue;
            if (type.BaseType is { } b && decl.BaseList is not null) CheckMarked(t, decl.BaseList, b.OriginalDefinition, "base");
            foreach (var i in type.Interfaces) if (decl.BaseList is not null) CheckMarked(t, decl.BaseList, i.OriginalDefinition, "base");
        }
        foreach (var decl in t.Tree.GetRoot().DescendantNodes().OfType<MemberDeclarationSyntax>())
        {
            var overridden = t.Model.GetDeclaredSymbol(decl) switch
            {
                IMethodSymbol { OverriddenMethod: { } m } => (ISymbol)m,
                IPropertySymbol { OverriddenProperty: { } p } => p,
                IEventSymbol { OverriddenEvent: { } e } => e,
                _ => null,
            };
            if (overridden is not null) CheckMarked(t, decl, overridden.OriginalDefinition, "override");
        }
    }

    void CheckMarked(TreeContext t, SyntaxNode node, ISymbol symbol, string rule)
    {
        var project = ProjectOf(symbol);
        if (project is null || project.Role == ProjectRole.Mod) return;
        if (Effective(symbol) is not (Accessibility.Public or Accessibility.Protected or Accessibility.ProtectedOrInternal)) return;
        if (IsMarked(symbol)) return;
        var subject = Name(symbol);
        t.Add(Category.UnmarkedSurface, rule, node, subject, AreaOf(symbol)!, $"public {Kind(symbol)} without [ModApi]",
              $"`{subject}` marked [ModApi] (or a marked replacement)");
    }

    /// <summary>
    /// Whether <paramref name="symbol"/> is part of the supported surface: marked itself, through a declaring type, or
    /// overriding a marked member.
    /// </summary>
    static bool IsMarked(ISymbol symbol)
    {
        for (var s = symbol; s is not null and not INamespaceSymbol; s = s.ContainingSymbol)
        {
            if (HasMark(s)) return true;
            if (s is IMethodSymbol { AssociatedSymbol: { } a } && HasMark(a)) return true;
        }
        var over = symbol switch
        {
            IMethodSymbol m => (ISymbol?)m.OverriddenMethod,
            IPropertySymbol p => p.OverriddenProperty,
            IEventSymbol e => e.OverriddenEvent,
            _ => null,
        };
        if (over is not null && IsMarked(over.OriginalDefinition)) return true;
        // an interface member's implementation: marked when the interface member is
        if (symbol.ContainingType is { } type && symbol is IMethodSymbol or IPropertySymbol or IEventSymbol)
        {
            foreach (var i in type.AllInterfaces)
            {
                foreach (var member in i.GetMembers())
                {
                    if (SymbolEqualityComparer.Default.Equals(type.FindImplementationForInterfaceMember(member), symbol) && IsMarked(member.OriginalDefinition)) return true;
                }
            }
        }
        return false;
    }

    static bool HasMark(ISymbol s) => s.GetAttributes().Any(a => a.AttributeClass is { Name: "ModApiAttribute" });

    /// <summary>
    /// Category 3, rule <c>static-rule</c>: the static classes of the base game other areas call, one finding per class.
    /// Also the static classes named like rules (<c>…Rules</c>, <c>…Policy</c>) that only their own area calls, rule
    /// <c>static-rules-named</c>.
    /// </summary>
    void FinishStaticRules()
    {
        var byClass = staticUses.GroupBy(u => u.Class.GetDocumentationCommentId()!, StringComparer.Ordinal)
                                .ToDictionary(g => g.Key, g => (Type: g.First().Class, Uses: g.ToList()), StringComparer.Ordinal);
        foreach (var (type, uses) in byClass.Values)
        {
            var (file, line, area) = Place(type);
            if (IsTechnicalStatic(type) || HasMark(type)) continue;
            var members = uses.Select(u => u.Member).Distinct().Order(StringComparer.Ordinal).ToList();
            var callers = uses.Select(u => u.CallerArea).Distinct().Order(StringComparer.Ordinal).ToList();
            var others = StaticMethods(type).Except(members).ToList();
            findings.Add(new Finding(Category.ExtensionPoint, "static-rule", area, file, line, Name(type), Name(type), area,
                $"static class called from {string.Join(", ", callers)}: {List(members)}{(others.Count > 0 ? $"; its other methods: {List(others)}" : "")}",
                $"the decisions of `{type.Name}` as named rules (overridable by name) or an instance service"));
        }
        foreach (var p in ws.Projects.Where(p => p.Role == ProjectRole.BaseGame))
        {
            foreach (var type in AllTypes(p.Compilation.Assembly.GlobalNamespace))
            {
                if (!type.IsStatic || byClass.ContainsKey(type.GetDocumentationCommentId()!) || !type.Locations.Any(l => l.IsInSource)) continue;
                if (!System.Text.RegularExpressions.Regex.IsMatch(type.Name, "(Rules?|Policy|Policies|Formulas?)$")) continue;
                if (HasMark(type)) continue;
                var (file, line, area) = Place(type);
                findings.Add(new Finding(Category.ExtensionPoint, "static-rules-named", area, file, line, Name(type), Name(type), area,
                    $"static rule class (called only in its own area): {List(StaticMethods(type))}", $"the decisions of `{type.Name}` as named rules"));
            }
        }
    }

    static IEnumerable<string> StaticMethods(INamedTypeSymbol type) =>
        type.GetMembers().OfType<IMethodSymbol>().Where(m => m.MethodKind == MethodKind.Ordinary && m.DeclaredAccessibility != Accessibility.Private)
            .Select(m => m.Name).Distinct().Order(StringComparer.Ordinal);

    static string List(IEnumerable<string> names)
    {
        var list = names.ToList();
        return string.Join(", ", list.Take(12)) + (list.Count > 12 ? $" (+{list.Count - 12})" : "");
    }

    /// <summary>
    /// Static classes that hold no game decision: extension helpers over technical types, store and save helpers, logs.
    /// </summary>
    static bool IsTechnicalStatic(INamedTypeSymbol type) =>
        type.Name.EndsWith("Extensions", StringComparison.Ordinal) || type.Name.EndsWith("Store", StringComparison.Ordinal) ||
        type.Name is "Log" or "Hash" or "Checksum";

    static IEnumerable<INamedTypeSymbol> AllTypes(INamespaceSymbol ns)
    {
        foreach (var t in ns.GetTypeMembers())
        {
            yield return t;
            foreach (var n in Nested(t)) yield return n;
        }
        foreach (var child in ns.GetNamespaceMembers())
        {
            foreach (var t in AllTypes(child)) yield return t;
        }
    }

    static IEnumerable<INamedTypeSymbol> Nested(INamedTypeSymbol type)
    {
        foreach (var n in type.GetTypeMembers())
        {
            yield return n;
            foreach (var m in Nested(n)) yield return m;
        }
    }
}
