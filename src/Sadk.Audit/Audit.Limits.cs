using Microsoft.CodeAnalysis;
using Microsoft.CodeAnalysis.CSharp;
using Microsoft.CodeAnalysis.CSharp.Syntax;

namespace Sadk.Audit;

public sealed partial class Audit
{
    /// <summary>
    /// Category 5 over one file of the base game. In the simulation (game logic) every numeric literal but 0, 1 and -1
    /// outside named constants, attributes, enum values, case labels, indexes, bit operations and hexadecimal masks; rule
    /// <c>limit</c> when it bounds something (a comparison, an array size, <c>Math.Min/Max/Clamp</c>), <c>value</c>
    /// otherwise (an equality test with a number is a state or an id, not a bound), each with a <c>-cited</c> suffix when its line or statement cites the original. Named constants without a
    /// citation (on the constant or on its type): rule <c>unsourced-constant</c>. Everywhere in the base game: arrays of a fixed size, rule
    /// <c>fixed-array</c>. Save layouts (<c>*.Store.cs</c>) and the debug tools are left out.
    /// </summary>
    void FixedLimits(TreeContext t)
    {
        bool logic = t.Project.Name == "Sadk.Simulation" && t.Area != "Simulation/Debug" && !t.File.EndsWith(".Store.cs", StringComparison.Ordinal);
        foreach (var node in t.Tree.GetRoot().DescendantNodes())
        {
            switch (node)
            {
                case ArrayCreationExpressionSyntax array:
                    foreach (var size in array.Type.RankSpecifiers.SelectMany(r => r.Sizes))
                    {
                        if (t.Model.GetConstantValue(size) is { HasValue: true, Value: int n } && n >= 2)
                        {
                            t.Add(Category.FixedLimit, "fixed-array", array, $"{array.Type.ElementType}[{n}]", "",
                                  $"`{Short(array)}`{(CitationNear(array) is { } c ? $" ({c})" : "")}",
                                  "the size from data or the content it holds (a list that grows)");
                        }
                    }
                    break;
                case LiteralExpressionSyntax lit when logic && lit.IsKind(SyntaxKind.NumericLiteralExpression):
                    Literal(t, lit);
                    break;
                case VariableDeclaratorSyntax { Initializer.Value: { } value } v when logic && IsNamedConstant(v):
                    if (value is LiteralExpressionSyntax or PrefixUnaryExpressionSyntax { Operand: LiteralExpressionSyntax } &&
                        !value.ToString().TrimStart('-').StartsWith("0x", StringComparison.OrdinalIgnoreCase) &&
                        (v.Parent!.Parent!.Parent is not TypeDeclarationSyntax holder || Citation.Match(holder.GetLeadingTrivia().ToFullString()) is not { Success: true }) &&
                        t.Model.GetConstantValue(value) is { HasValue: true, Value: not null } cv && IsNumber(cv.Value) && !Trivial(cv.Value) &&
                        CitationOf(v.Parent!.Parent!) is null)
                    {
                        t.Add(Category.FixedLimit, "unsourced-constant", v, v.Identifier.Text, "", $"`{Short(v)}` without a citation of the original",
                              "the value from data (a game rule, a definition field) or its citation");
                    }
                    break;
            }
        }
    }

    static bool IsNamedConstant(VariableDeclaratorSyntax v) => v.Parent?.Parent switch
    {
        FieldDeclarationSyntax f => f.Modifiers.Any(SyntaxKind.ConstKeyword) || (f.Modifiers.Any(SyntaxKind.StaticKeyword) && f.Modifiers.Any(SyntaxKind.ReadOnlyKeyword)),
        LocalDeclarationStatementSyntax l => l.IsConst,
        _ => false,
    };

    static bool IsNumber(object v) => v is int or uint or long or ulong or short or ushort or byte or sbyte or float or double or decimal;

    static bool Trivial(object v) => Convert.ToDouble(v) is 0 or 1 or -1;

    void Literal(TreeContext t, LiteralExpressionSyntax lit)
    {
        if (lit.Token.Text.StartsWith("0x", StringComparison.OrdinalIgnoreCase)) return;
        // the value with its sign
        SyntaxNode outer = lit;
        if (lit.Parent is PrefixUnaryExpressionSyntax neg && neg.IsKind(SyntaxKind.UnaryMinusExpression)) outer = neg;
        var value = t.Model.GetConstantValue(outer);
        if (!value.HasValue || value.Value is null || !IsNumber(value.Value) || Trivial(value.Value)) return;
        foreach (var a in outer.Ancestors())
        {
            switch (a)
            {
                case AttributeSyntax or EnumMemberDeclarationSyntax or CaseSwitchLabelSyntax or ConstantPatternSyntax or BracketedArgumentListSyntax or ArrayRankSpecifierSyntax:
                    return;
                case VariableDeclaratorSyntax v when IsNamedConstant(v):
                    return;
                case StatementSyntax or MemberDeclarationSyntax:
                    goto checkedAncestors;
            }
        }
        checkedAncestors:
        // the operand of a bit operation or a shift
        var parent = outer.Parent;
        while (parent is ParenthesizedExpressionSyntax or CastExpressionSyntax) parent = parent.Parent;
        if (parent is BinaryExpressionSyntax bit && (bit.IsKind(SyntaxKind.BitwiseAndExpression) || bit.IsKind(SyntaxKind.BitwiseOrExpression) ||
            bit.IsKind(SyntaxKind.ExclusiveOrExpression) || bit.IsKind(SyntaxKind.LeftShiftExpression) || bit.IsKind(SyntaxKind.RightShiftExpression) ||
            bit.IsKind(SyntaxKind.UnsignedRightShiftExpression)))
        {
            return;
        }
        if (parent is AssignmentExpressionSyntax asg && (asg.IsKind(SyntaxKind.LeftShiftAssignmentExpression) || asg.IsKind(SyntaxKind.RightShiftAssignmentExpression) ||
            asg.IsKind(SyntaxKind.AndAssignmentExpression) || asg.IsKind(SyntaxKind.OrAssignmentExpression)))
        {
            return;
        }
        bool limit = parent switch
        {
            BinaryExpressionSyntax b => b.IsKind(SyntaxKind.LessThanExpression) || b.IsKind(SyntaxKind.LessThanOrEqualExpression) ||
                                        b.IsKind(SyntaxKind.GreaterThanExpression) || b.IsKind(SyntaxKind.GreaterThanOrEqualExpression),
            RelationalPatternSyntax => true,
            ArgumentSyntax { Parent.Parent: InvocationExpressionSyntax inv } => LastName(inv.Expression) is "Min" or "Max" or "Clamp",
            _ => false,
        };
        var cited = CitationNear(outer);
        var context = parent is null ? Short(outer) : Short(parent, 70);
        t.Add(Category.FixedLimit, (limit ? "limit" : "value") + (cited is null ? "" : "-cited"), outer, Convert.ToString(value.Value, System.Globalization.CultureInfo.InvariantCulture)!, "",
              $"`{context}`{(cited is null ? "" : $" ({cited})")}",
              limit ? "the bound from data (a game rule or a definition field)" : "the value from data, or a named constant with its citation");
    }
}
