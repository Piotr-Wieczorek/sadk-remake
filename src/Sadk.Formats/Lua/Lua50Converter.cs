using System.Text;

namespace Sadk.Formats.Lua;

/// <summary>
/// What the converter changed (docs/remake/lua.md §3.2).
/// </summary>
public enum LuaRewriteKind
{
    /// <summary>
    /// <c>for k, v in t do</c> → <c>for k, v in next, t do</c> (a single expression that is not a call is taken as a table).
    /// </summary>
    ForInTable,
    /// <summary>
    /// A string literal re-emitted so that MoonSharp reads the same bytes (escapes, bytes above 0x7E, long strings).
    /// </summary>
    StringLiteral,
    /// <summary>
    /// <c>a ^ b</c> → <c>__pow(a, b)</c>.
    /// </summary>
    Power,
    /// <summary>
    /// A name that is a keyword in 5.2 (<c>goto</c>) → the same name with <c>Lua50Converter.RenamePrefix</c>.
    /// </summary>
    KeywordName,
    /// <summary>
    /// <c>local arg = {...}; arg.n = select("#", ...);</c> after the parameters of a vararg function that reads <c>arg</c>.
    /// </summary>
    VarargArg,
    /// <summary>
    /// The <c>;</c> 5.0 tolerates before a table field (<c>{;}</c>) → a space.
    /// </summary>
    ConstructorSemicolon,
    /// <summary>
    /// A space between a numeral and a name that follows it directly (<c>0x1</c> is <c>0</c> and <c>x1</c> in 5.0, hex in 5.2).
    /// </summary>
    NumberNameSplit,
    /// <summary>
    /// A long comment whose 5.0 nesting holds a <c>]]</c>: brackets with <c>=</c> so that MoonSharp does not end it early.
    /// </summary>
    LongComment,
    /// <summary>
    /// A line comment starting <c>--[=[</c> (a long comment in 5.2) → <c>-- [=[</c>.
    /// </summary>
    CommentBracket,
}

/// <summary>
/// One rewrite: its kind, the 1-based line where it starts, the source text and what replaced it.
/// </summary>
public sealed record LuaRewrite(LuaRewriteKind Kind, int Line, string Before, string After)
{
    /// <summary>
    /// One line for reports: line breaks inside the texts shown as <c>↵</c>.
    /// </summary>
    public override string ToString() => $"{Line}: {Kind}: {Flat(Before)} → {Flat(After)}";

    static string Flat(string s) => s.Replace("\r\n", "↵").Replace('\n', '↵').Replace("\r", "\\r");
}

/// <summary>
/// The result of converting one chunk.
/// </summary>
public sealed class LuaConversionResult
{
    public required string ChunkName { get; init; }

    /// <summary>
    /// The converted chunk as Latin-1 bytes, the same number of lines as the source with every token on its line;
    /// null when the chunk does not compile as Lua 5.0 (then the original would not have run it either).
    /// </summary>
    public byte[]? Output { get; init; }

    public required IReadOnlyList<LuaRewrite> Rewrites { get; init; }

    /// <summary>
    /// Compile errors as Lua 5.0 reports them (the first fatal one, plus constructs reported earlier that 5.0
    /// rejects but the parser could step over: <c>%</c>, <c>#</c>, <c>...</c>, an ambiguous call).
    /// </summary>
    public required IReadOnlyList<LuaError> Errors { get; init; }

    public bool Success => Errors.Count == 0;
}

/// <summary>
/// Converts a Lua 5.0.2 chunk of the original (or a third-party script written for it) into MoonSharp's Lua 5.2
/// dialect, once, at the first start or when a map is first loaded (docs/remake/lua.md §3). Token-level and
/// line-preserving: the converted text has the same lines, every token stays on its line, comments and white space
/// are kept, so an error in the converted script names the line of the original.
/// <para>
/// Used by the converter's Lua job, the map packager and the engine (third-party maps at match load). Thread-safe:
/// no state between calls.
/// </para>
/// <para>
/// The rewrites, in the order of lua.md §3.2's table (shipped counts there; <c>LuaRewriteKind</c> lists them all):
/// </para>
/// <list type="bullet">
/// <item><description>generic <c>for</c> over one non-call expression → <c>next, </c> in front of it (<c>Lua50Parser.ForStat</c>); required, not
/// cosmetic: MoonSharp 2.0.0 calls the table ("attempt to call a table value");</description></item>
/// <item><description>every string literal decoded with 5.0's rules and re-emitted for 5.2 (<c>Lua50Literals</c>);</description></item>
/// <item><description><c>a ^ b</c> → <c>__pow(a, b)</c>: in 5.0 <c>^</c> calls that global, which the <c>original</c> profile provides (§2.3);</description></item>
/// <item><description><c>%</c> → an error (no such operator in 5.0);</description></item>
/// <item><description><c>goto</c> (a keyword only in 5.2) → <c>_lua50_goto</c> wherever it appears, as variable, field or method name; a
/// string key <c>"goto"</c> is not renamed;</description></item>
/// <item><description>a vararg function that reads <c>arg</c> gets 5.0's <c>arg</c> table built after its parameters;</description></item>
/// <item><description>and three cases lua.md does not list, all absent from the shipped data: the constructor's leading <c>;</c>, a
/// numeral followed directly by a name, comments whose brackets mean something else in 5.2.</description></item>
/// </list>
/// </summary>
public static class Lua50Converter
{
    /// <summary>
    /// Prepended to names that are keywords in 5.2 but not in 5.0.
    /// </summary>
    public const string RenamePrefix = "_lua50_";

    /// <summary>
    /// Inserted after the <c>)</c> of a vararg function that reads <c>arg</c>: 5.0 gives every vararg function a local <c>arg</c>
    /// holding the extra arguments and their count in <c>n</c> (<c>code_params</c> → <c>create_local(ls, "arg")</c>, filled by
    /// <c>adjust_varargs</c>); 5.2 has <c>...</c> instead. <c>select</c> is 5.1+, so a 5.0 script cannot have relied on it, but one
    /// that defines a global <c>select</c> of its own would break this line (none of the shipped scripts reads <c>arg</c>).
    /// </summary>
    public const string ArgPrologue = " local arg = {...}; arg.n = select(\"#\", ...);";

    /// <summary>
    /// Names 5.0 allows that MoonSharp reserves: 5.2's <c>goto</c> (MoonSharp 2.0.0 reserves no other; <c>continue</c> and
    /// <c>lambda</c> compile as names).
    /// </summary>
    public static readonly IReadOnlySet<string> ReservedIn52 = new HashSet<string>(StringComparer.Ordinal) { "goto" };

    /// <summary>
    /// Converts a chunk given as file bytes (decoded as Latin-1, one byte one character).
    /// </summary>
    public static LuaConversionResult Convert(byte[] source, string chunkName) =>
        Convert(Lua50Lexer.DecodeLatin1(source), chunkName);

    /// <summary>
    /// Converts a chunk given as text whose characters are all at most U+00FF.
    /// </summary>
    public static LuaConversionResult Convert(string source, string chunkName)
    {
        if (source.Any(c => c > '\u00ff')) throw new ArgumentException("not Latin-1 text", nameof(source));
        if (source.Length > 0 && source[0] == '\x1b')
            return Failed(chunkName, new LuaError(chunkName, 1, "precompiled chunk (Lua 5.0 bytecode) cannot be converted"));
        var tokens = Lua50Lexer.Tokenize(source, chunkName, out var lexError);
        if (lexError is not null) return Failed(chunkName, lexError);

        var edits = new SourceEdits(source);
        for (int i = 0; i < tokens.Count; i++)
        {
            var tok = tokens[i];
            switch (tok.Kind)
            {
                case LuaTokenKind.String:
                    Replace(edits, tok, Lua50Literals.ShortString(tok), LuaRewriteKind.StringLiteral);
                    break;
                case LuaTokenKind.LongString:
                    Replace(edits, tok, Lua50Literals.LongString(tok), LuaRewriteKind.StringLiteral);
                    break;
                case LuaTokenKind.LongComment:
                    Replace(edits, tok, Lua50Literals.LongComment(tok), LuaRewriteKind.LongComment);
                    break;
                case LuaTokenKind.LineComment:
                    Replace(edits, tok, Lua50Literals.LineComment(tok), LuaRewriteKind.CommentBracket);
                    break;
                case LuaTokenKind.Name when ReservedIn52.Contains(tok.Text):
                    Replace(edits, tok, RenamePrefix + tok.Text, LuaRewriteKind.KeywordName);
                    break;
                case LuaTokenKind.Number when tokens[i + 1] is { Kind: LuaTokenKind.Name or LuaTokenKind.Keyword } next
                                              && next.Start == tok.End:
                    edits.Begin(LuaRewriteKind.NumberNameSplit, tok.Line, tok.Start, next.End).InsertAfter(tok.End, " ");
                    break;
            }
        }

        var errors = new Lua50Parser(tokens.Where(x => !x.IsComment).ToList(), chunkName, edits).Parse();
        if (errors.Count > 0) return Failed(chunkName, errors.ToArray());

        var output = edits.Apply(out var rewrites);
        return new LuaConversionResult
        {
            ChunkName = chunkName, Output = Encoding.Latin1.GetBytes(output), Rewrites = rewrites, Errors = Array.Empty<LuaError>(),
        };
    }

    static void Replace(SourceEdits edits, LuaToken tok, string text, LuaRewriteKind kind)
    {
        if (text != tok.Text) edits.Begin(kind, tok.Line, tok.Start, tok.End).Replace(tok, text);
    }

    static LuaConversionResult Failed(string chunkName, params LuaError[] errors) => new()
    {
        ChunkName = chunkName, Output = null, Rewrites = Array.Empty<LuaRewrite>(), Errors = errors,
    };
}
