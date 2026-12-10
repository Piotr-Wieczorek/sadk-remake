using System.Text.RegularExpressions;
using Microsoft.CodeAnalysis;
using Microsoft.CodeAnalysis.CSharp.Syntax;

namespace Sadk.Audit;

public sealed partial class Audit
{
    /// <summary>
    /// A class name that says it builds UI.
    /// </summary>
    static readonly Regex UiName = new("(Part|Panel|Menu|Widget|Box|Hud|View|Button|Dialog|Window|Bar|List|Presenter|Tooltip|Page|Tab|Screen|Overlay|Selection|Slider|Inventory)$", RegexOptions.Compiled);

    /// <summary>
    /// A method name that says it decides (category 3, rule <c>private-decision</c>).
    /// </summary>
    static readonly Regex DecisionName = new("^(Can|Is|Has|Should|Choose|Find|Select|Pick|Nearest)[A-Z]", RegexOptions.Compiled);

    /// <summary>
    /// The Godot classes whose subclasses are UI.
    /// </summary>
    static readonly HashSet<string> GodotUi = new(StringComparer.Ordinal) { "Control", "CanvasLayer" };

    /// <summary>
    /// The names of the entity roots (category 4): a type is an entity when it is one of them or derives from one.
    /// </summary>
    static readonly HashSet<string> EntityRoots = new(StringComparer.Ordinal)
    {
        "MapEntity", "SettlerCore", "Settler", "Building", "Ship", "Flag", "Street", "Package", "Player", "Fight",
    };

    /// <summary>
    /// Category 3 (sealed classes, private decisions) over the base game's types, and category 4 over the entity types of
    /// the engine and the simulation.
    /// </summary>
    void Declarations()
    {
        foreach (var p in ws.Projects.Where(p => p.Role == ProjectRole.BaseGame))
        {
            foreach (var type in AllTypes(p.Compilation.Assembly.GlobalNamespace).Where(t => t.Locations.Any(l => l.IsInSource)))
            {
                Sealed(p, type);
                foreach (var m in type.GetMembers().OfType<IMethodSymbol>()) Decision(m);
            }
        }
        foreach (var p in ws.Projects.Where(p => p.Name is "Sadk.Engine" or "Sadk.Simulation"))
        {
            foreach (var type in AllTypes(p.Compilation.Assembly.GlobalNamespace).Where(t => t.Locations.Any(l => l.IsInSource) && IsEntity(t)))
            {
                EntityState(type);
            }
        }
    }

    void Sealed(AuditProject p, INamedTypeSymbol type)
    {
        if (type.TypeKind != TypeKind.Class || !type.IsSealed || type.IsStatic || type.IsRecord) return;
        var (file, line, area) = Place(type);
        var name = Name(type);
        bool godot = BaseTypes(type).Any(b => GodotUi.Contains(b.Name) && b.ContainingNamespace?.ToDisplayString() == "Godot");
        if (p.Name is "Sadk.Client" or "Sadk.MainMenu" or "Sadk.MapEditor" or "Sadk.Presentation")
        {
            if (godot || UiName.IsMatch(type.Name))
            {
                findings.Add(new Finding(Category.ExtensionPoint, "sealed-ui", area, file, line, name, name, area,
                    $"sealed {(godot ? $"{type.BaseType?.Name} node" : "class")} that builds UI",
                    $"`{type.Name}` unsealed with virtual parts, or its parts opened (registered parts, a provider)"));
            }
            else if (type.DeclaringSyntaxReferences.Select(r => CitationOf(r.GetSyntax())).FirstOrDefault(c => c is not null) is { } citation)
            {
                findings.Add(new Finding(Category.ExtensionPoint, "sealed-other", area, file, line, name, name, area,
                    $"sealed class with behaviour ported from the original ({citation})", $"`{type.Name}` unsealed or its decisions as named rules"));
            }
        }
        else if (BaseTypes(type).Any(b => b.Name == "SimSystem"))
        {
            findings.Add(new Finding(Category.ExtensionPoint, "sealed-system", area, file, line, name, name, area,
                "sealed simulation system", $"`{type.Name}`'s decisions as named rules or virtual members (a mod cannot derive)"));
        }
    }

    static IEnumerable<INamedTypeSymbol> BaseTypes(INamedTypeSymbol type)
    {
        for (var b = type.BaseType; b is not null; b = b.BaseType) yield return b;
    }

    /// <summary>
    /// Category 3, rules <c>private-decision</c> and <c>fixed-decision</c>: a method named like a decision
    /// (<see cref="DecisionName"/>) that cites the original and that no mod can replace (private; or neither virtual nor
    /// an interface's member), with the members that call it. A decision called only from members a mod can replace
    /// (<see cref="Replaceable"/>: a named rule's or piece's base implementation, a virtual) is open through them.
    /// </summary>
    void Decision(IMethodSymbol m)
    {
        if (m.MethodKind != MethodKind.Ordinary || !DecisionName.IsMatch(m.Name)) return;
        if (m.IsVirtual || m.IsAbstract || m.IsOverride || IsInterfaceImplementation(m)) return;
        var syntax = m.DeclaringSyntaxReferences.FirstOrDefault()?.GetSyntax();
        if (syntax is null || CitationOf(syntax) is not { } citation) return;
        var (file, line, area) = Place(m);
        var name = Name(m);
        var callers = decisionCallers.TryGetValue(m.GetDocumentationCommentId()!, out var c)
            ? c.Distinct().Order(StringComparer.Ordinal).ToList()
            : [];
        // called only from members a mod can replace (a named rule's or piece's base implementation, a virtual): open
        if (callers.Count > 0 && !decisionsCalledClosed.ContainsKey(m.GetDocumentationCommentId()!)) return;
        var calledBy = callers.Count == 0 ? "" : $"; called from {string.Join(", ", callers.Take(8))}{(callers.Count > 8 ? $" (+{callers.Count - 8})" : "")}";
        bool hidden = m.DeclaredAccessibility == Accessibility.Private;
        findings.Add(new Finding(Category.ExtensionPoint, hidden ? "private-decision" : "fixed-decision", area, file, line, name, name, area,
            $"{(hidden ? "private" : $"{Keyword(Effective(m))} non-virtual")} decision ported from the original ({citation}){calledBy}",
            $"`{name}` as a named rule or a virtual member"));
    }

    static bool IsInterfaceImplementation(IMethodSymbol m) =>
        m.ExplicitInterfaceImplementations.Length > 0 ||
        m.ContainingType.AllInterfaces.Any(i => i.GetMembers(m.Name).Any(im => SymbolEqualityComparer.Default.Equals(m.ContainingType.FindImplementationForInterfaceMember(im), m)));

    bool IsEntity(INamedTypeSymbol type) =>
        type.TypeKind == TypeKind.Class && (EntityRoots.Contains(type.Name) || BaseTypes(type).Any(b => EntityRoots.Contains(b.Name) && AreaOf(b) is not null));

    /// <summary>
    /// Category 4 over one entity type: properties with a non-public setter, get-only auto-properties, non-public
    /// properties and fields of shared state, non-public constructors and factories.
    /// </summary>
    void EntityState(INamedTypeSymbol type)
    {
        var typeName = Name(type);
        foreach (var member in type.GetMembers().Where(m => !m.IsImplicitlyDeclared && m.Locations.Any(l => l.IsInSource)))
        {
            var (file, line, area) = Place(member);
            var name = Name(member);
            void Add(string rule, string reason, string need) =>
                findings.Add(new Finding(Category.EntityState, rule, area, file, line, typeName, name, area, reason, need));
            switch (member)
            {
                case IPropertySymbol prop when prop.DeclaredAccessibility is Accessibility.Internal or Accessibility.ProtectedAndInternal:
                    Add("internal-property", $"{Keyword(prop.DeclaredAccessibility)} property", $"`{name}` public (readable; settable through an operation)");
                    break;
                case IPropertySymbol prop when prop.DeclaredAccessibility == Accessibility.Public && prop.SetMethod is { } set && set.DeclaredAccessibility != Accessibility.Public:
                    Add("restricted-setter", $"`{Keyword(set.DeclaredAccessibility)} {(set.IsInitOnly ? "init" : "set")}`",
                        $"`{name}` settable by mods (a [ModApi] setter or an operation that keeps the invariants)");
                    break;
                case IPropertySymbol prop when prop.DeclaredAccessibility == Accessibility.Public && prop.SetMethod is null && IsAutoProperty(prop):
                    Add("get-only", "get-only auto-property (set only by a constructor)", $"`{name}` changeable through an operation, if a mod may change it");
                    break;
                case IFieldSymbol field when field.DeclaredAccessibility is Accessibility.Internal or Accessibility.ProtectedOrInternal or Accessibility.ProtectedAndInternal && !field.IsConst:
                    Add("internal-field", $"{Keyword(field.DeclaredAccessibility)} field{(field.IsReadOnly ? " (readonly)" : "")}",
                        $"`{name}` public through a property or an operation");
                    break;
                case IFieldSymbol { DeclaredAccessibility: Accessibility.Public, IsReadOnly: true, IsStatic: false } field:
                    Add("get-only", "public readonly field", $"`{name}` changeable through an operation, if a mod may change it");
                    break;
                case IMethodSymbol { MethodKind: MethodKind.Constructor, IsStatic: false } ctor when ctor.DeclaredAccessibility != Accessibility.Public && !type.IsAbstract:
                    Add("internal-ctor", $"{Keyword(ctor.DeclaredAccessibility)} constructor", $"a public way to create a `{type.Name}` (a [ModApi] factory)");
                    break;
                case IMethodSymbol { MethodKind: MethodKind.Ordinary, IsStatic: true } factory when factory.DeclaredAccessibility != Accessibility.Public &&
                        factory.ReturnType is INamedTypeSymbol r && IsEntity(r):
                    Add("internal-factory", $"{Keyword(factory.DeclaredAccessibility)} factory", $"`{name}` public as [ModApi]");
                    break;
            }
        }
    }

    static bool IsAutoProperty(IPropertySymbol prop) =>
        prop.DeclaringSyntaxReferences.Select(r => r.GetSyntax()).OfType<PropertyDeclarationSyntax>()
            .Any(p => p.ExpressionBody is null && p.AccessorList is { } list && list.Accessors.All(a => a.Body is null && a.ExpressionBody is null));
}
