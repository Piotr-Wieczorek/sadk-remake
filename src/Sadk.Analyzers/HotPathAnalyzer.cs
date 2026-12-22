using System;
using System.Collections.Concurrent;
using System.Collections.Generic;
using System.Collections.Immutable;
using System.Linq;
using System.Threading;
using Microsoft.CodeAnalysis;
using Microsoft.CodeAnalysis.CSharp;
using Microsoft.CodeAnalysis.CSharp.Syntax;
using Microsoft.CodeAnalysis.Diagnostics;
using Microsoft.CodeAnalysis.Operations;
using Microsoft.CodeAnalysis.Text;

namespace Sadk.Analyzers;

/// <summary>
/// What allocates in a hot path (docs/development.md "Code", "Hot paths"): a member marked <c>[HotPath]</c>
/// (<c>Sadk.Engine.HotPathAttribute</c>) and Godot's per-frame overrides (<see cref="RootNames"/>) run every frame or
/// every tick, and what they allocate is garbage the collector pays for later (the allocation bench of 2026-12-21: a
/// statistics panel open made 13 KB a frame, most of it Godot names looked up by string). Each rule is its own warning,
/// <see cref="NameLookupId"/> to <see cref="ReflectionId"/>; the lambdas and local functions inside a hot member are part of
/// it, the methods it calls are not (they carry the mark themselves). A throw path (a <c>throw</c>, a block that ends in one),
/// code under <c>#if DEBUG</c> and the arguments of a <c>[Conditional]</c> call are not checked.
/// <para>
/// A warning that is acceptable where it stands is suppressed with its reason: <c>[SuppressMessage("Sadk.HotPath", "SADK1009",
/// Justification = "…")]</c>, or <c>#pragma warning disable SADK1009 // …</c> with the reason after it on the line. A
/// suppression of one of these rules without a reason is the warning <see cref="UnexplainedSuppressionId"/>.
/// </para>
/// </summary>
[DiagnosticAnalyzer(LanguageNames.CSharp)]
public sealed class HotPathAnalyzer : DiagnosticAnalyzer
{
    /// <summary>
    /// A string made a Godot <c>StringName</c> or <c>NodePath</c> (a new native name, tracked with a finalizer).
    /// </summary>
    public const string NameLookupId = "SADK1004";

    /// <summary>
    /// A LINQ call (<c>System.Linq.Enumerable</c>, a lazy query of <c>System.Xml.Linq</c>).
    /// </summary>
    public const string LinqId = "SADK1005";

    /// <summary>
    /// A lambda or local function that captures (a closure and a delegate), or an instance method made a delegate.
    /// </summary>
    public const string ClosureId = "SADK1006";

    /// <summary>
    /// <c>new</c> of a reference type, an array, a collection expression that allocates.
    /// </summary>
    public const string AllocationId = "SADK1007";

    /// <summary>
    /// A value boxed (to <c>object</c>, an interface, <c>ValueType</c>, <c>Enum</c>).
    /// </summary>
    public const string BoxingId = "SADK1008";

    /// <summary>
    /// A string made: concatenation, interpolation, <c>ToString()</c>, <c>string.Format</c>/<c>Concat</c>/<c>Join</c>, a Godot
    /// name read as a string.
    /// </summary>
    public const string StringId = "SADK1009";

    /// <summary>
    /// <c>foreach</c> whose enumerator is an object (a collection typed as an interface: its enumerator boxed; an iterator).
    /// </summary>
    public const string EnumeratorId = "SADK1010";

    /// <summary>
    /// Reflection (<c>System.Type</c>'s and <c>System.Reflection</c>'s methods, <c>Activator</c>, <c>Enum.GetValues</c>).
    /// </summary>
    public const string ReflectionId = "SADK1011";

    /// <summary>
    /// A suppression of one of the hot-path rules without a reason.
    /// </summary>
    public const string UnexplainedSuppressionId = "SADK1012";

    /// <summary>
    /// The rules' category, as a <c>[SuppressMessage]</c> names it.
    /// </summary>
    public const string Category = "Sadk.HotPath";

    /// <summary>
    /// Godot's overrides that are hot paths without a mark: the per-frame calls (<c>_Process</c>, <c>_PhysicsProcess</c>,
    /// <c>_Draw</c>) and the input handlers, which every event passes through, mouse motion once a frame while the mouse
    /// moves (the bench's zoom segment: the camera's, the build controller's and the match's handlers made a Godot name per
    /// event and action).
    /// </summary>
    public static readonly ImmutableArray<string> RootNames =
        ImmutableArray.Create("_Process", "_PhysicsProcess", "_Draw", "_Input", "_UnhandledInput", "_UnhandledKeyInput", "_ShortcutInput", "_GuiInput");

    /// <summary>
    /// The hot-path rules a suppression must give a reason for.
    /// </summary>
    public static readonly ImmutableArray<string> HotPathIds =
        ImmutableArray.Create(NameLookupId, LinqId, ClosureId, AllocationId, BoxingId, StringId, EnumeratorId, ReflectionId);

    const string Why = "A hot path runs every frame or every tick, and what it allocates is garbage the collector pays for later "
                       + "(docs/development.md \"Code\", \"Hot paths\").";

    static DiagnosticDescriptor Rule(string id, string title, string message) =>
        new(id, title, message, Category, DiagnosticSeverity.Warning, isEnabledByDefault: true, description: Why);

    static readonly DiagnosticDescriptor NameLookup = Rule(NameLookupId, "A Godot name made from a string in a hot path",
        "{0} becomes a {1} in the hot path {2}: keep the node / the handle, do not look it up by name each frame");

    static readonly DiagnosticDescriptor Linq = Rule(LinqId, "LINQ in a hot path",
        "{0} in the hot path {1} allocates its query and delegates per call: loop over the collection");

    static readonly DiagnosticDescriptor Closure = Rule(ClosureId, "A closure or a delegate made in a hot path",
        "{0} in the hot path {1} allocates per call: make it static, or keep the delegate");

    static readonly DiagnosticDescriptor Allocation = Rule(AllocationId, "An allocation in a hot path",
        "{0} in the hot path {1} allocates per call: keep it and reuse it");

    static readonly DiagnosticDescriptor Boxing = Rule(BoxingId, "Boxing in a hot path",
        "{0} is boxed to {1} in the hot path {2}: take it as its own type (a generic or a typed overload)");

    static readonly DiagnosticDescriptor Strings = Rule(StringId, "A string made in a hot path",
        "{0} makes a string in the hot path {1}: make it only when what it shows changes");

    static readonly DiagnosticDescriptor Enumerator = Rule(EnumeratorId, "An enumerator allocated in a hot path",
        "foreach over {0} gets its enumerator as an object ({1}) in the hot path {2}: loop over a type with a struct enumerator, or by index");

    static readonly DiagnosticDescriptor Reflection = Rule(ReflectionId, "Reflection in a hot path",
        "{0} in the hot path {1}: resolve it once, outside the hot path");

    static readonly DiagnosticDescriptor Unexplained = new(UnexplainedSuppressionId, "A hot-path suppression without a reason",
        "The suppression of {0} gives no reason: say why the allocation is acceptable (Justification = \"…\", or a comment after the pragma)",
        Category, DiagnosticSeverity.Warning, isEnabledByDefault: true,
        description: "A hot-path warning is suppressed only with a written reason (docs/development.md \"Code\", \"Hot paths\").");

    /// <inheritdoc/>
    public override ImmutableArray<DiagnosticDescriptor> SupportedDiagnostics { get; } =
        ImmutableArray.Create(NameLookup, Linq, Closure, Allocation, Boxing, Strings, Enumerator, Reflection, Unexplained);

    /// <inheritdoc/>
    public override void Initialize(AnalysisContext context)
    {
        context.EnableConcurrentExecution();
        context.ConfigureGeneratedCodeAnalysis(GeneratedCodeAnalysisFlags.None);
        context.RegisterCompilationStartAction(start =>
        {
            var types = new KnownTypes(start.Compilation);
            var regions = new ConcurrentDictionary<SyntaxTree, ImmutableArray<TextSpan>>();
            start.RegisterSyntaxNodeAction(c => Member(c, types, regions),
                SyntaxKind.MethodDeclaration, SyntaxKind.PropertyDeclaration, SyntaxKind.GetAccessorDeclaration,
                SyntaxKind.SetAccessorDeclaration, SyntaxKind.InitAccessorDeclaration);
            start.RegisterSyntaxNodeAction(SuppressionAttribute, SyntaxKind.Attribute);
            start.RegisterSyntaxTreeAction(SuppressionPragmas);
        });
    }

    // the types the rules know, of the compilation (null where it has none: no Godot, no XML)
    sealed class KnownTypes(Compilation c)
    {
        public readonly INamedTypeSymbol? StringName = c.GetTypeByMetadataName("Godot.StringName");
        public readonly INamedTypeSymbol? NodePath = c.GetTypeByMetadataName("Godot.NodePath");
        public readonly INamedTypeSymbol? Enumerable = c.GetTypeByMetadataName("System.Linq.Enumerable");
        public readonly INamedTypeSymbol? Type = c.GetTypeByMetadataName("System.Type");
        public readonly INamedTypeSymbol? Activator = c.GetTypeByMetadataName("System.Activator");
        public readonly INamedTypeSymbol? Attribute = c.GetTypeByMetadataName("System.Attribute");
        public readonly INamedTypeSymbol? Span = c.GetTypeByMetadataName("System.Span`1");
        public readonly INamedTypeSymbol? ReadOnlySpan = c.GetTypeByMetadataName("System.ReadOnlySpan`1");

        public bool IsName(ITypeSymbol? t) =>
            t is not null && (SymbolEqualityComparer.Default.Equals(t, StringName) || SymbolEqualityComparer.Default.Equals(t, NodePath));

        public bool IsSpan(ITypeSymbol? t) => t is INamedTypeSymbol { IsGenericType: true } n
            && (SymbolEqualityComparer.Default.Equals(n.OriginalDefinition, Span) || SymbolEqualityComparer.Default.Equals(n.OriginalDefinition, ReadOnlySpan));
    }

    // a method, property or accessor: checked when it is a hot path
    static void Member(SyntaxNodeAnalysisContext c, KnownTypes types, ConcurrentDictionary<SyntaxTree, ImmutableArray<TextSpan>> regions)
    {
        var ct = c.CancellationToken;
        switch (c.Node)
        {
            case MethodDeclarationSyntax m:
            {
                bool root = m.Modifiers.Any(SyntaxKind.OverrideKeyword) && RootNames.Contains(m.Identifier.ValueText);
                if (!root && !MaybeMarked(m.AttributeLists)) return;
                if (c.SemanticModel.GetDeclaredSymbol(m, ct) is not { } method || !(Marked(method) || IsGodotRoot(method))) return;
                Check(c, m, method, types, regions);
                return;
            }
            case PropertyDeclarationSyntax p:
            {
                if (!MaybeMarked(p.AttributeLists)) return;
                if (c.SemanticModel.GetDeclaredSymbol(p, ct) is not { } property || !Marked(property)) return;
                if (p.ExpressionBody is { } arrow) Check(c, arrow, property, types, regions);
                foreach (var accessor in p.AccessorList?.Accessors ?? default)
                    if (accessor.Body is not null || accessor.ExpressionBody is not null) Check(c, accessor, property, types, regions);
                return;
            }
            case AccessorDeclarationSyntax a:
            {
                // an accessor of a marked property is checked with the property
                if (!MaybeMarked(a.AttributeLists) || a.Parent?.Parent is PropertyDeclarationSyntax { } owner && MaybeMarked(owner.AttributeLists)) return;
                if (c.SemanticModel.GetDeclaredSymbol(a, ct) is not { } accessor || !Marked(accessor)) return;
                if (a.Body is not null || a.ExpressionBody is not null) Check(c, a, accessor.AssociatedSymbol ?? accessor, types, regions);
                return;
            }
        }
    }

    // whether an attribute list may hold [HotPath] (by its name; the symbol decides)
    static bool MaybeMarked(SyntaxList<AttributeListSyntax> lists)
    {
        foreach (var list in lists)
            foreach (var attribute in list.Attributes)
            {
                var name = attribute.Name switch
                {
                    QualifiedNameSyntax q => q.Right.Identifier.ValueText,
                    AliasQualifiedNameSyntax a => a.Name.Identifier.ValueText,
                    SimpleNameSyntax s => s.Identifier.ValueText,
                    _ => "",
                };
                if (name is "HotPath" or "HotPathAttribute") return true;
            }
        return false;
    }

    static bool Marked(ISymbol symbol) => symbol.GetAttributes().Any(a => a.AttributeClass?.Name == "HotPathAttribute");

    /// <summary>
    /// Whether <paramref name="method"/> overrides one of Godot's per-frame methods (<see cref="RootNames"/>, declared in
    /// GodotSharp's namespace <c>Godot</c>).
    /// </summary>
    static bool IsGodotRoot(IMethodSymbol method)
    {
        if (!method.IsOverride || !RootNames.Contains(method.Name)) return false;
        var first = method;
        while (first.OverriddenMethod is { } overridden) first = overridden;
        return first.ContainingAssembly?.Name == "GodotSharp" && first.ContainingType.ContainingNamespace?.ToDisplayString() == "Godot";
    }

    static void Check(SyntaxNodeAnalysisContext c, SyntaxNode body, ISymbol member, KnownTypes types,
                      ConcurrentDictionary<SyntaxTree, ImmutableArray<TextSpan>> regions)
    {
        if (c.SemanticModel.GetOperation(body, c.CancellationToken) is not { } root) return;
        var debug = regions.GetOrAdd(body.SyntaxTree, t => DebugRegions(t, c.CancellationToken));
        var name = member is IMethodSymbol { AssociatedSymbol: { } owner } ? owner.Name : member.Name;
        new Walker(c, types, $"{member.ContainingType?.Name}.{name}", root, debug).Visit(root);
    }

    // the spans of a file that only a debug build compiles: the branches of #if DEBUG (#elif DEBUG), up to the next directive
    // of the same #if
    static ImmutableArray<TextSpan> DebugRegions(SyntaxTree tree, CancellationToken ct)
    {
        var root = tree.GetRoot(ct);
        if (!root.ContainsDirectives) return ImmutableArray<TextSpan>.Empty;
        var spans = ImmutableArray.CreateBuilder<TextSpan>();
        for (var d = root.GetFirstDirective(); d is not null; d = d.GetNextDirective())
        {
            if (d is not ConditionalDirectiveTriviaSyntax { Condition: { } condition } branch || !(d is IfDirectiveTriviaSyntax or ElifDirectiveTriviaSyntax)) continue;
            if (!condition.DescendantNodesAndSelf().OfType<IdentifierNameSyntax>()
                    .Any(i => i.Identifier.ValueText == "DEBUG" && i.Parent is not PrefixUnaryExpressionSyntax)) continue;
            var related = branch.GetRelatedDirectives();
            int at = related.IndexOf(branch);
            if (at >= 0 && at + 1 < related.Count) spans.Add(TextSpan.FromBounds(branch.Span.End, related[at + 1].SpanStart));
        }
        return spans.ToImmutable();
    }

    /// <summary>
    /// The walk over one hot member's operations: the rules at each, the throw paths, the debug code and the
    /// <c>[Conditional]</c> calls left out.
    /// </summary>
    sealed class Walker(SyntaxNodeAnalysisContext c, KnownTypes types, string hot, IOperation root, ImmutableArray<TextSpan> debug)
    {
        Dictionary<IMethodSymbol, ILocalFunctionOperation>? localFunctions;
        readonly HashSet<IMethodSymbol> asked = new(SymbolEqualityComparer.Default);

        public void Visit(IOperation op)
        {
            if (op is IThrowOperation || op is IBlockOperation block && EndsInThrow(block)) return;
            if (op is IInvocationOperation call && call.TargetMethod.GetAttributes().Any(a => a.AttributeClass?.Name == "ConditionalAttribute")) return;
            if (!debug.IsEmpty && op.Syntax is { } s && debug.Any(span => span.Contains(s.Span))) return;
            Check(op);
            foreach (var child in op.ChildOperations) Visit(child);
        }

        static bool EndsInThrow(IBlockOperation block) =>
            block.Operations.Length > 0 && block.Operations[block.Operations.Length - 1] is IThrowOperation or IExpressionStatementOperation { Operation: IThrowOperation };

        // a rule's message arguments, the hot member's name last
        void Report(DiagnosticDescriptor rule, SyntaxNode at, params object?[] args) => Report(rule, at.GetLocation(), args);

        void Report(DiagnosticDescriptor rule, Location at, params object?[] args)
        {
            var all = new object?[args.Length + 1];
            args.CopyTo(all, 0);
            all[args.Length] = hot;
            c.ReportDiagnostic(Diagnostic.Create(rule, at, all));
        }

        void Check(IOperation op)
        {
            switch (op)
            {
                case IConversionOperation conversion: CheckConversion(conversion); break;
                case IObjectCreationOperation create: CheckCreation(create); break;
                case IArrayCreationOperation array:
                    // an empty params array is Array.Empty
                    if (array.IsImplicit && array.DimensionSizes.All(d => d.ConstantValue is { HasValue: true, Value: 0 })) break;
                    Report(Allocation, array.Syntax, array.IsImplicit ? $"the params array of {Display(array.Type)}" : $"new {Display(array.Type)}");
                    break;
                case ICollectionExpressionOperation collection: CheckCollection(collection); break;
                case IAnonymousObjectCreationOperation anonymous: Report(Allocation, anonymous.Syntax, "an anonymous object"); break;
                case IWithOperation { Type.IsReferenceType: true } with: Report(Allocation, with.Syntax, $"a copy of {Display(with.Type)} (with)"); break;
                case ITypeParameterObjectCreationOperation { Type: ITypeParameterSymbol { HasValueTypeConstraint: false } t } create:
                    Report(Allocation, create.Syntax, $"new {t.Name}()");
                    break;
                case IInvocationOperation invocation: CheckInvocation(invocation); break;
                case IAnonymousFunctionOperation function: CheckLambda(function); break;
                case IDelegateCreationOperation { Target: IMethodReferenceOperation group } created: CheckMethodGroup(created, group); break;
                case IBinaryOperation { OperatorKind: BinaryOperatorKind.Add } binary when IsString(binary.Type) && !binary.ConstantValue.HasValue:
                    // a chain is one concatenation, reported at its outermost +
                    if (binary.Parent is IBinaryOperation { OperatorKind: BinaryOperatorKind.Add } outer && IsString(outer.Type)) break;
                    Report(Strings, binary.Syntax, "A string concatenation");
                    break;
                case ICompoundAssignmentOperation { OperatorKind: BinaryOperatorKind.Add } compound when IsString(compound.Type):
                    Report(Strings, compound.Syntax, "A string concatenation (+=)");
                    break;
                case IInterpolatedStringOperation interpolated
                    when !interpolated.ConstantValue.HasValue && interpolated.Parent is not IInterpolatedStringHandlerCreationOperation:
                    Report(Strings, interpolated.Syntax, "An interpolated string");
                    break;
                case IForEachLoopOperation loop: CheckForEach(loop); break;
            }
        }

        static bool IsString(ITypeSymbol? t) => t?.SpecialType == SpecialType.System_String;

        static string Display(ITypeSymbol? t) => t?.ToDisplayString(SymbolDisplayFormat.MinimallyQualifiedFormat) ?? "?";

        void CheckConversion(IConversionOperation conversion)
        {
            if (conversion.OperatorMethod is { } op && op.Parameters.Length == 1)
            {
                if (IsString(op.Parameters[0].Type) && types.IsName(conversion.Type))
                {
                    Report(NameLookup, conversion.Syntax, Text(conversion.Operand), conversion.Type!.Name);
                    return;
                }
                if (types.IsName(op.Parameters[0].Type) && IsString(conversion.Type))
                {
                    Report(Strings, conversion.Syntax, $"A {op.Parameters[0].Type.Name} read as a string");
                    return;
                }
            }
            if (!conversion.GetConversion().IsBoxing) return;
            // a value in a concatenation or an interpolation is that rule's
            if (conversion.Parent is IBinaryOperation { OperatorKind: BinaryOperatorKind.Add } b && IsString(b.Type)) return;
            if (conversion.Parent is IInterpolationOperation) return;
            Report(Boxing, conversion.Syntax, Display(conversion.Operand.Type), Display(conversion.Type));
        }

        static string Text(IOperation operand) =>
            operand.ConstantValue is { HasValue: true, Value: string s } ? $"\"{s}\"" : "A string";

        void CheckCreation(IObjectCreationOperation create)
        {
            if (types.IsName(create.Type))
            {
                if (create.Arguments.Length == 1 && IsString(create.Arguments[0].Value.Type))
                    Report(NameLookup, create.Syntax, Text(create.Arguments[0].Value), create.Type!.Name);
                else Report(Allocation, create.Syntax, $"new {Display(create.Type)}");
                return;
            }
            if (create.Type?.IsReferenceType == true) Report(Allocation, create.Syntax, $"new {Display(create.Type)}");
        }

        void CheckCollection(ICollectionExpressionOperation collection)
        {
            var type = collection.Type;
            if (type is null || type.IsValueType || types.IsSpan(type)) return;
            // an empty one for an array or an interface is Array.Empty
            if (collection.Elements.IsEmpty && type is IArrayTypeSymbol or { TypeKind: TypeKind.Interface }) return;
            Report(Allocation, collection.Syntax, $"A collection expression of {Display(type)}");
        }

        void CheckInvocation(IInvocationOperation invocation)
        {
            var method = invocation.TargetMethod;
            var owner = method.ContainingType?.OriginalDefinition;
            if (owner is null) return;
            if (SymbolEqualityComparer.Default.Equals(owner, types.Enumerable))
            {
                Report(Linq, invocation.Syntax, $"{method.Name}()");
                return;
            }
            var ns = owner.ContainingNamespace?.ToDisplayString() ?? "";
            if (ns == "System.Xml.Linq" && method.ReturnType is INamedTypeSymbol { TypeKind: TypeKind.Interface, Name: "IEnumerable" })
            {
                Report(Linq, invocation.Syntax, $"{owner.Name}.{method.Name}()");
                return;
            }
            if (method.Name == "ToString" && !IsString(invocation.Instance?.Type))
            {
                Report(Strings, invocation.Syntax, $"{Display(invocation.Instance?.Type ?? owner)}.ToString()");
                return;
            }
            if (owner.SpecialType == SpecialType.System_String && method.IsStatic && method.Name is "Format" or "Concat" or "Join")
            {
                Report(Strings, invocation.Syntax, $"string.{method.Name}");
                return;
            }
            if (IsReflection(owner, method)) Report(Reflection, invocation.Syntax, $"{owner.Name}.{method.Name}()");
        }

        bool IsReflection(INamedTypeSymbol owner, IMethodSymbol method)
        {
            if (method.MethodKind != MethodKind.Ordinary || method.Name is "Equals" or "GetHashCode" or "ToString" or "GetType") return false;
            if (SymbolEqualityComparer.Default.Equals(owner, types.Activator)) return true;
            if (owner.SpecialType == SpecialType.System_Enum) return method.Name is "GetValues" or "GetNames" or "GetName" or "GetValuesAsUnderlyingType" or "Parse";
            if (SymbolEqualityComparer.Default.Equals(owner, types.Attribute)) return method.Name is "GetCustomAttribute" or "GetCustomAttributes" or "IsDefined";
            for (INamedTypeSymbol? t = owner; t is not null; t = t.BaseType)
                if (SymbolEqualityComparer.Default.Equals(t, types.Type)) return true;
            var ns = owner.ContainingNamespace?.ToDisplayString() ?? "";
            return ns == "System.Reflection" || ns.StartsWith("System.Reflection.", StringComparison.Ordinal);
        }

        void CheckLambda(IAnonymousFunctionOperation function)
        {
            if (function.Symbol.IsStatic || Captured(function.Body, function.Symbol) is not { } what) return;
            var at = function.Syntax switch
            {
                LambdaExpressionSyntax l => l.ArrowToken.GetLocation(),
                AnonymousMethodExpressionSyntax a => a.DelegateKeyword.GetLocation(),
                _ => function.Syntax.GetLocation(),
            };
            Report(Closure, at, $"A lambda that captures {what}");
        }

        void CheckMethodGroup(IDelegateCreationOperation created, IMethodReferenceOperation group)
        {
            var method = group.Method;
            if (method.MethodKind == MethodKind.LocalFunction)
            {
                if (!method.IsStatic && LocalFunctionCaptures(method) is { } what)
                    Report(Closure, created.Syntax, $"The local function {method.Name} as a delegate (it captures {what})");
                return;
            }
            // a static method's delegate is cached by the compiler (C# 11)
            if (!method.IsStatic) Report(Closure, created.Syntax, $"The method {method.Name} as a delegate");
        }

        void CheckForEach(IForEachLoopOperation loop)
        {
            if (loop.Syntax is not CommonForEachStatementSyntax syntax || loop.SemanticModel is not { } model) return;
            var collection = model.GetTypeInfo(syntax.Expression, c.CancellationToken).Type;
            if (collection is null or IArrayTypeSymbol || IsString(collection) || types.IsSpan(collection)) return;
            // a query is its own rule's (its iterator is the enumerator)
            if (loop.Collection is IConversionOperation { Operand: IInvocationOperation q } && SymbolEqualityComparer.Default.Equals(q.TargetMethod.ContainingType, types.Enumerable)) return;
            if (loop.Collection is IInvocationOperation q2 && SymbolEqualityComparer.Default.Equals(q2.TargetMethod.ContainingType, types.Enumerable)) return;
            var info = model.GetForEachStatementInfo(syntax);
            if (info.GetEnumeratorMethod?.ReturnType is not { IsValueType: false } enumerator) return;
            Report(Enumerator, syntax.Expression, Display(collection), Display(enumerator));
        }

        // what a function captures from outside it ("this", a local's or a parameter's name), null when nothing
        string? Captured(IOperation? body, IMethodSymbol function)
        {
            if (body is null) return null;
            foreach (var op in body.DescendantsAndSelf())
            {
                switch (op)
                {
                    case IInstanceReferenceOperation { ReferenceKind: InstanceReferenceKind.ContainingTypeInstance }:
                        return "this";
                    case ILocalReferenceOperation { Local: { IsConst: false } local } when !Within(local, function):
                        return local.Name;
                    case IParameterReferenceOperation { Parameter: var parameter } when !Within(parameter, function):
                        return parameter.Name;
                    case IInvocationOperation { TargetMethod: { MethodKind: MethodKind.LocalFunction, IsStatic: false } called }
                        when !Within(called, function) && LocalFunctionCaptures(called) is { } inner:
                        return inner;
                    case IMethodReferenceOperation { Method: { MethodKind: MethodKind.LocalFunction, IsStatic: false } referenced }
                        when !Within(referenced, function) && LocalFunctionCaptures(referenced) is { } inner:
                        return inner;
                }
            }
            return null;
        }

        // whether a symbol is declared in the function or in a function inside it
        static bool Within(ISymbol symbol, IMethodSymbol function)
        {
            for (var s = symbol.ContainingSymbol; s is not null; s = s.ContainingSymbol)
                if (SymbolEqualityComparer.Default.Equals(s, function)) return true;
            return false;
        }

        // what a local function of the hot member captures (null: nothing, or not found)
        string? LocalFunctionCaptures(IMethodSymbol function)
        {
            localFunctions ??= root.DescendantsAndSelf().OfType<ILocalFunctionOperation>()
                .ToDictionary<ILocalFunctionOperation, IMethodSymbol, ILocalFunctionOperation>(f => f.Symbol, f => f, SymbolEqualityComparer.Default);
            if (!localFunctions.TryGetValue(function.OriginalDefinition, out var declaration) || !asked.Add(function.OriginalDefinition)) return null;
            try { return Captured(declaration.Body ?? declaration.IgnoredBody, function.OriginalDefinition); }
            finally { asked.Remove(function.OriginalDefinition); }
        }
    }

    // [SuppressMessage]/[UnconditionalSuppressMessage] of a hot-path rule: it needs its Justification
    static void SuppressionAttribute(SyntaxNodeAnalysisContext c)
    {
        var attribute = (AttributeSyntax)c.Node;
        if (!attribute.Name.ToString().Contains("SuppressMessage") || attribute.ArgumentList is not { } args) return;
        if (c.SemanticModel.GetSymbolInfo(attribute, c.CancellationToken).Symbol is not IMethodSymbol { ContainingType: { } type }
            || type.Name is not ("SuppressMessageAttribute" or "UnconditionalSuppressMessageAttribute")
            || type.ContainingNamespace?.ToDisplayString() != "System.Diagnostics.CodeAnalysis") return;
        var positional = args.Arguments.Where(a => a.NameEquals is null && a.NameColon is null).ToList();
        string? checkId = positional.Count > 1 ? c.SemanticModel.GetConstantValue(positional[1].Expression, c.CancellationToken).Value as string
            : args.Arguments.FirstOrDefault(a => a.NameColon?.Name.Identifier.ValueText == "checkId") is { } named
                ? c.SemanticModel.GetConstantValue(named.Expression, c.CancellationToken).Value as string : null;
        if (checkId is null || HotIdIn(checkId) is not { } id) return;
        var justification = args.Arguments.FirstOrDefault(a => a.NameEquals?.Name.Identifier.ValueText == "Justification");
        if (justification is not null && c.SemanticModel.GetConstantValue(justification.Expression, c.CancellationToken).Value is string reason
            && reason.Trim().Length > 0) return;
        c.ReportDiagnostic(Diagnostic.Create(Unexplained, attribute.GetLocation(), id));
    }

    // #pragma warning disable of a hot-path rule: it needs its reason after it on the line
    static void SuppressionPragmas(SyntaxTreeAnalysisContext c)
    {
        var root = c.Tree.GetRoot(c.CancellationToken);
        if (!root.ContainsDirectives) return;
        for (var d = root.GetFirstDirective(); d is not null; d = d.GetNextDirective())
        {
            if (d is not PragmaWarningDirectiveTriviaSyntax pragma || !pragma.DisableOrRestoreKeyword.IsKind(SyntaxKind.DisableKeyword)) continue;
            var id = pragma.ErrorCodes.Select(e => HotIdIn(e.ToString().Trim())).FirstOrDefault(i => i is not null);
            if (id is null) continue;
            var text = pragma.ToFullString();
            int comment = text.IndexOf("//", StringComparison.Ordinal);
            if (comment >= 0 && text.Substring(comment + 2).Trim().Length > 0) continue;
            c.ReportDiagnostic(Diagnostic.Create(Unexplained, pragma.GetLocation(), id));
        }
    }

    static string? HotIdIn(string checkId)
    {
        foreach (var id in HotPathIds)
            if (checkId.StartsWith(id, StringComparison.Ordinal)) return id;
        return null;
    }
}
