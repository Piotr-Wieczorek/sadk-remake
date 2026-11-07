using System.Text.RegularExpressions;
using Microsoft.CodeAnalysis;
using Microsoft.CodeAnalysis.CSharp;
using Microsoft.CodeAnalysis.CSharp.Syntax;

namespace Sadk.Audit;

public sealed partial class Audit
{
    /// <summary>
    /// The repository's enums that encode no game content (states of a machine, phases, directions, technical modes), so a
    /// switch over them is no closed dispatch. Every other enum of the repository counts as content. Kept by hand: an enum
    /// that is missing here shows up in the report.
    /// </summary>
    internal static readonly HashSet<string> TechnicalEnums = new(StringComparer.Ordinal)
    {
        // states, phases and outcomes of a machine
        "AStarState", "FightPhase", "WorldBuildPhase", "WorkObjectState", "SacrificeStateKind", "SacrificeSlotState", "AdmissionKind",
        "ConstructStepKind", "StepBehaviour.Outcome", "StreetOrder", "MovieFxState", "MovieFxStep", "TerrainCacheStage",
        "MinimapOverview.Stage", "LoadSaveQuestion", "UiMessageBoxResult", "UiMessageBoxMode",
        // movement and search modes
        "PathMode", "HomeSearch",
        // match setup and settings
        "SlotKind", "SettingScope", "SoundType", "ChatScope",
        // the client's selection, camera, input and view state
        "GameSelection", "ViewChange", "CameraRules.CameraMode", "MatchCameraStyle", "MatchCameraZoom", "StreetClick", "BuildingExit",
        "EntrancePasses.Logic", "ObjectPass", "MapObjectList", "PauseBar", "OverlayBar", "MinimapView.SymbolLayer.Kind",
        "InfoOverlayPanel.OverlayKind", "UiTipAlign", "LabelTint", "CountColour", "GaramondRole", "InterfaceFont",
        // render and graphics settings
        "PfxRenderer", "GroundOcclusionLevel", "ReflectionMode", "BuildingLodMode", "CharacterLodMode", "TerrainLodMode", "WindowMode",
        "FogMode", "FogCurve", "SkyStyle", "SurfaceMode", "DecalClipMode", "StreetCrossingMode", "ParticleDetail", "TerrainDetail", "DdsFormat", "ShadowSplits",
        "ShadowFilter", "MsaaLevel", "ScreenSpaceAA", "Upscaler", "VSync",
    };

    /// <summary>
    /// A name that holds a data identity (an id, a type, a kind, a key), for comparisons with numbers and strings.
    /// </summary>
    static readonly Regex IdLike = new(@"(?i)(id|type|kind|key|code|class|tribe|good|job|name)$", RegexOptions.Compiled);

    /// <summary>
    /// One test of a dispatch: what is tested, against what, and how it counts.
    /// </summary>
    /// <param name="Discriminant">the tested expression's text</param>
    /// <param name="Rule">the rule (<c>enum</c>, <c>string</c>, <c>id</c>, <c>type</c>)</param>
    /// <param name="Subject">the enum's name, the tested expression, or the type tested</param>
    /// <param name="Arm">the value or type tested against</param>
    /// <param name="Node">the test</param>
    /// <param name="Symbol">the enum or the type tested, when it is one</param>
    sealed record Test(string Discriminant, string Rule, string Subject, string Arm, SyntaxNode Node, ISymbol? Symbol = null);

    /// <summary>
    /// Category 2 over one file of the base game: switches, if/else-if chains, then the single comparisons left.
    /// </summary>
    void ClosedDispatch(TreeContext t)
    {
        var root = t.Tree.GetRoot();
        foreach (var node in root.DescendantNodes())
        {
            switch (node)
            {
                case SwitchStatementSyntax s:
                    Switch(t, s, s.Expression, s.Sections.SelectMany(sec => sec.Labels).Select(l => l switch
                    {
                        CasePatternSwitchLabelSyntax p => (SyntaxNode?)p.Pattern,
                        CaseSwitchLabelSyntax c => c.Value,
                        _ => null,
                    }).OfType<SyntaxNode>().ToList());
                    break;
                case SwitchExpressionSyntax e:
                    Switch(t, e, e.GoverningExpression, e.Arms.Select(a => (SyntaxNode)a.Pattern).ToList());
                    break;
                case IfStatementSyntax i when i.Parent is not ElseClauseSyntax:
                    IfChain(t, i);
                    break;
            }
        }
        foreach (var node in root.DescendantNodes())
        {
            if (t.Consumed.Contains(node)) continue;
            if (node is BinaryExpressionSyntax or IsPatternExpressionSyntax)
            {
                foreach (var test in Tests(t, node, nested: false))
                {
                    t.Add(Category.ClosedDispatch, test.Rule == "type" ? "type-test" : $"{test.Rule}-compare", test.Node, test.Subject, SubjectAreaOf(test),
                          $"`{Short(test.Node)}`", Need(test.Rule, test.Subject));
                }
            }
        }
    }

    string SubjectAreaOf(Test test) => test.Symbol is { } s ? AreaOf(s) ?? "" : "";

    static string Need(string rule, string subject) => rule switch
    {
        "enum" => $"the kinds of `{subject}` as an open registry or a named slot per kind (a mod's kind falls through)",
        "string" => $"the keys tested on `{subject}` as data (a field or a registry entry), not names in code",
        "id" => $"the ids tested on `{subject}` as data fields or named slots",
        "type" => $"the behaviour picked by the type `{subject}` as a virtual member, a component or a named slot",
        _ => "",
    };

    void Switch(TreeContext t, SyntaxNode at, ExpressionSyntax discriminant, List<SyntaxNode> patterns)
    {
        var tests = new List<Test>();
        foreach (var pattern in patterns) tests.AddRange(PatternTests(t, discriminant, pattern));
        if (Classify(t, discriminant) is { } kind && !tests.Any(x => x.Rule == kind.Rule))
        {
            tests.Insert(0, new Test(Short(discriminant), kind.Rule, kind.Subject, "", discriminant, kind.Symbol));
        }
        var main = tests.FirstOrDefault(x => x.Rule == "type") ?? tests.FirstOrDefault();
        if (main is null) return;
        if (main.Rule == "type") main = main with { Subject = t.Model.GetTypeInfo(discriminant).Type?.ToDisplayString(NameFormat) ?? main.Subject };
        t.Consumed.Add(at);
        foreach (var n in at.DescendantNodes()) if (n is BinaryExpressionSyntax or IsPatternExpressionSyntax) t.Consumed.Add(n);
        var arms = string.Join(", ", patterns.Select(p => Short(p, 40)).Take(12)) + (patterns.Count > 12 ? $", … ({patterns.Count} arms)" : "");
        t.Add(Category.ClosedDispatch, $"{main.Rule}-switch", at, main.Subject,
              main.Rule == "type" ? "" : SubjectAreaOf(main), $"switch on `{Short(discriminant, 50)}`: {arms}", Need(main.Rule, main.Subject));
    }

    /// <summary>
    /// An if/else-if chain that tests one discriminant against two or more content values in its arms.
    /// </summary>
    void IfChain(TreeContext t, IfStatementSyntax head)
    {
        var arms = new List<(IfStatementSyntax If, List<Test> Tests)>();
        for (IfStatementSyntax? i = head; i is not null; i = i.Else?.Statement as IfStatementSyntax)
        {
            arms.Add((i, Tests(t, i.Condition, nested: true).ToList()));
        }
        if (arms.Count < 2) return;
        var byDiscriminant = arms.SelectMany((a, index) => a.Tests.Select(x => (index, x)))
                                 .GroupBy(p => (p.x.Discriminant, p.x.Rule))
                                 .Where(g => g.Select(p => p.index).Distinct().Count() >= 2)
                                 .OrderByDescending(g => g.Select(p => p.index).Distinct().Count())
                                 .FirstOrDefault();
        if (byDiscriminant is null) return;
        var tests = byDiscriminant.Select(p => p.x).ToList();
        foreach (var x in tests)
        {
            t.Consumed.Add(x.Node);
            foreach (var n in x.Node.DescendantNodes()) t.Consumed.Add(n);
        }
        var first = tests[0];
        var subject = first.Rule == "type" ? t.Model.GetTypeInfo(TestedExpression(first.Node) ?? first.Node).Type?.ToDisplayString(NameFormat) ?? first.Subject : first.Subject;
        var armText = string.Join(", ", tests.Select(x => x.Arm).Distinct().Take(12));
        t.Add(Category.ClosedDispatch, $"{first.Rule}-chain", head, subject, first.Rule == "type" ? "" : SubjectAreaOf(first),
              $"if/else-if chain on `{first.Discriminant}` ({arms.Count} arms): {armText}", Need(first.Rule, subject));
    }

    static ExpressionSyntax? TestedExpression(SyntaxNode node) => node switch
    {
        IsPatternExpressionSyntax p => p.Expression,
        BinaryExpressionSyntax b => b.Left,
        _ => null,
    };

    /// <summary>
    /// The content tests in a condition: comparisons with content enum members, strings and ids, type tests over the
    /// repository's types; through <c>&amp;&amp;</c>, <c>||</c>, <c>!</c> and parentheses when <paramref name="nested"/>.
    /// </summary>
    IEnumerable<Test> Tests(TreeContext t, SyntaxNode node, bool nested)
    {
        switch (node)
        {
            case ParenthesizedExpressionSyntax p when nested:
                return Tests(t, p.Expression, true);
            case PrefixUnaryExpressionSyntax { RawKind: (int)SyntaxKind.LogicalNotExpression } n when nested:
                return Tests(t, n.Operand, true);
            case BinaryExpressionSyntax b when b.IsKind(SyntaxKind.LogicalAndExpression) || b.IsKind(SyntaxKind.LogicalOrExpression):
                return nested ? Tests(t, b.Left, true).Concat(Tests(t, b.Right, true)) : [];
            case BinaryExpressionSyntax b when b.IsKind(SyntaxKind.EqualsExpression) || b.IsKind(SyntaxKind.NotEqualsExpression):
                return Comparison(t, b, b.Left, b.Right) is { } c ? [c] : Comparison(t, b, b.Right, b.Left) is { } d ? [d] : [];
            case BinaryExpressionSyntax b when b.IsKind(SyntaxKind.AsExpression):
                return TypeTest(t, b, b.Left, t.Model.GetTypeInfo(b.Right).Type) is { } x ? [x] : [];
            case IsPatternExpressionSyntax p:
                return PatternTests(t, p.Expression, p.Pattern).Select(x => x with { Node = p });
            case BinaryExpressionSyntax b when b.IsKind(SyntaxKind.IsExpression):
                return TypeTest(t, b, b.Left, t.Model.GetTypeInfo(b.Right).Type) is { } y ? [y] : [];
            default:
                return [];
        }
    }

    /// <summary>
    /// <paramref name="value"/> compared with <paramref name="tested"/>: a content enum member, a string, an id.
    /// </summary>
    Test? Comparison(TreeContext t, SyntaxNode at, ExpressionSyntax tested, ExpressionSyntax value)
    {
        if (t.Model.GetSymbolInfo(value).Symbol is IFieldSymbol { ContainingType.TypeKind: TypeKind.Enum } member)
        {
            return IsContentEnum(member.ContainingType)
                ? new Test(Short(tested), "enum", member.ContainingType.ToDisplayString(NameFormat), member.Name, at, member.ContainingType)
                : null;
        }
        if (t.Model.GetTypeInfo(value).Type is { TypeKind: TypeKind.Enum }) return null;
        var constant = t.Model.GetConstantValue(value);
        if (!constant.HasValue || t.Model.GetConstantValue(tested).HasValue) return null;
        if (constant.Value is string s) return new Test(Short(tested), "string", Short(tested), $"\"{s}\"", at);
        if (IsIdNumber(constant.Value) && IdLike.IsMatch(LastName(tested))) return new Test(Short(tested), "id", Short(tested), Short(value), at);
        return null;
    }

    static bool IsIdNumber(object? v) => v is int or uint or long or ulong or short or ushort or byte or sbyte &&
                                        Convert.ToInt64(v) is not (0 or 1 or -1);

    static string LastName(ExpressionSyntax e) => e switch
    {
        MemberAccessExpressionSyntax m => m.Name.Identifier.Text,
        SimpleNameSyntax i => i.Identifier.Text,
        InvocationExpressionSyntax inv => LastName(inv.Expression),
        ConditionalAccessExpressionSyntax c => c.WhenNotNull is MemberBindingExpressionSyntax mb ? mb.Name.Identifier.Text : "",
        CastExpressionSyntax c => LastName(c.Expression),
        ParenthesizedExpressionSyntax p => LastName(p.Expression),
        _ => "",
    };

    /// <summary>
    /// The content tests a pattern makes on <paramref name="tested"/>.
    /// </summary>
    IEnumerable<Test> PatternTests(TreeContext t, ExpressionSyntax tested, SyntaxNode pattern)
    {
        switch (pattern)
        {
            case BinaryPatternSyntax b:
                foreach (var x in PatternTests(t, tested, b.Left)) yield return x;
                foreach (var x in PatternTests(t, tested, b.Right)) yield return x;
                break;
            case ParenthesizedPatternSyntax p:
                foreach (var x in PatternTests(t, tested, p.Pattern)) yield return x;
                break;
            case UnaryPatternSyntax u:
                foreach (var x in PatternTests(t, tested, u.Pattern)) yield return x;
                break;
            case ConstantPatternSyntax c:
                if (t.Model.GetTypeInfo(c.Expression).Type is INamedTypeSymbol type && t.Model.GetSymbolInfo(c.Expression).Symbol is INamedTypeSymbol)
                {
                    if (TypeTest(t, c, tested, type) is { } tt) yield return tt;
                }
                else if (Comparison(t, c, tested, c.Expression) is { } cmp)
                {
                    yield return cmp;
                }
                break;
            case ExpressionSyntax e:
                // a case label's value (switch statements): a constant or a type
                if (t.Model.GetSymbolInfo(e).Symbol is INamedTypeSymbol caseType)
                {
                    if (TypeTest(t, e, tested, caseType) is { } tt) yield return tt;
                }
                else if (Comparison(t, e, tested, e) is { } cmp)
                {
                    yield return cmp;
                }
                break;
            case DeclarationPatternSyntax d:
                if (TypeTest(t, d, tested, t.Model.GetTypeInfo(d.Type).Type) is { } dt) yield return dt;
                break;
            case TypePatternSyntax tp:
                if (TypeTest(t, tp, tested, t.Model.GetTypeInfo(tp.Type).Type) is { } tpt) yield return tpt;
                break;
            case RecursivePatternSyntax r:
                if (r.Type is not null && TypeTest(t, r, tested, t.Model.GetTypeInfo(r.Type).Type) is { } rt) yield return rt;
                break;
        }
    }

    /// <summary>
    /// A type test of <paramref name="tested"/> against one of the repository's types: a dispatch when the type is a proper
    /// subtype (or an implementation) of the tested expression's static type.
    /// </summary>
    Test? TypeTest(TreeContext t, SyntaxNode at, ExpressionSyntax tested, ITypeSymbol? type)
    {
        if (type is not INamedTypeSymbol named || AreaOf(named) is null || !IsContentType(named)) return null;
        var staticType = t.Model.GetTypeInfo(tested).Type;
        if (staticType is null || SymbolEqualityComparer.Default.Equals(staticType.OriginalDefinition, named.OriginalDefinition)) return null;
        return new Test(Short(tested), "type", named.ToDisplayString(NameFormat), named.Name, at, named);
    }

    /// <summary>
    /// Whether a type stands for game content or game objects: not one of the engine's UI and asset types
    /// (Sadk.Presentation, Godot nodes) and no exception. A type test over a UI node is a layout lookup, not a dispatch.
    /// </summary>
    static bool IsContentType(INamedTypeSymbol type)
    {
        if (type.ContainingNamespace?.ToDisplayString().StartsWith("Sadk.Presentation", StringComparison.Ordinal) == true) return false;
        foreach (var b in BaseTypes(type))
        {
            var ns = b.ContainingNamespace?.ToDisplayString();
            if (ns == "Godot" || (b.Name == "Exception" && ns == "System")) return false;
        }
        return true;
    }

    /// <summary>
    /// The kind of a switch's discriminant on its own: a content enum, a string, an id.
    /// </summary>
    (string Rule, string Subject, ISymbol? Symbol)? Classify(TreeContext t, ExpressionSyntax discriminant)
    {
        if (discriminant is TupleExpressionSyntax tuple)
        {
            foreach (var a in tuple.Arguments) if (Classify(t, a.Expression) is { } k) return k;
            return null;
        }
        var type = t.Model.GetTypeInfo(discriminant).Type;
        if (type is INamedTypeSymbol { OriginalDefinition.SpecialType: SpecialType.System_Nullable_T } n) type = n.TypeArguments[0];
        if (type is INamedTypeSymbol { TypeKind: TypeKind.Enum } e) return IsContentEnum(e) ? ("enum", e.ToDisplayString(NameFormat), e) : null;
        if (type?.SpecialType == SpecialType.System_String) return ("string", Short(discriminant), null);
        if (type?.SpecialType is SpecialType.System_Int32 or SpecialType.System_UInt32 or SpecialType.System_Int16 or SpecialType.System_UInt16
            or SpecialType.System_Byte or SpecialType.System_SByte or SpecialType.System_Int64 or SpecialType.System_UInt64
            && IdLike.IsMatch(LastName(discriminant)))
        {
            return ("id", Short(discriminant), null);
        }
        return null;
    }

    /// <summary>
    /// Whether an enum encodes content: one of the repository's enums and not in <see cref="TechnicalEnums"/>.
    /// </summary>
    bool IsContentEnum(INamedTypeSymbol e) => AreaOf(e) is not null && !TechnicalEnums.Contains(e.ToDisplayString(NameFormat));
}
