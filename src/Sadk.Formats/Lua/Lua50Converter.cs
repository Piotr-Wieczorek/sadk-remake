using System.Text;

namespace Sadk.Formats.Lua;

/// What the converter changed (docs/remake/lua.md §3.2).
public enum LuaRewriteKind
{
    /// `for k, v in t do` → `for k, v in next, t do` (a single expression that is not a call is taken as a table).
    ForInTable,
    /// A string literal re-emitted so that MoonSharp reads the same bytes (escapes, bytes above 0x7E, long strings).
    StringLiteral,
    /// `a ^ b` → `__pow(a, b)`.
    Power,
    /// A name that is a keyword in 5.2 (`goto`) → the same name with `Lua50Converter.RenamePrefix`.
    KeywordName,
    /// `local arg = {...}; arg.n = select("#", ...);` after the parameters of a vararg function that reads `arg`.
    VarargArg,
    /// The `;` 5.0 tolerates before a table field (`{;}`) → a space.
    ConstructorSemicolon,
    /// A space between a numeral and a name that follows it directly (`0x1` is `0` and `x1` in 5.0, hex in 5.2).
    NumberNameSplit,
    /// A long comment whose 5.0 nesting holds a `]]`: brackets with `=` so that MoonSharp does not end it early.
    LongComment,
    /// A line comment starting `--[=[` (a long comment in 5.2) → `-- [=[`.
    CommentBracket,
}

/// One rewrite: its kind, the 1-based line where it starts, the source text and what replaced it.
public sealed record LuaRewrite(LuaRewriteKind Kind, int Line, string Before, string After)
{
    /// One line for reports: line breaks inside the texts shown as `↵`.
    public override string ToString() => $"{Line}: {Kind}: {Flat(Before)} → {Flat(After)}";

    static string Flat(string s) => s.Replace("\r\n", "↵").Replace('\n', '↵').Replace("\r", "\\r");
}

/// The result of converting one chunk.
public sealed class LuaConversionResult
{
    public required string ChunkName { get; init; }

    /// The converted chunk as Latin-1 bytes, the same number of lines as the source with every token on its line;
    /// null when the chunk does not compile as Lua 5.0 (then the original would not have run it either).
    public byte[]? Output { get; init; }

    public required IReadOnlyList<LuaRewrite> Rewrites { get; init; }

    /// Compile errors as Lua 5.0 reports them (the first fatal one, plus constructs reported earlier that 5.0
    /// rejects but the parser could step over: `%`, `#`, `...`, an ambiguous call).
    public required IReadOnlyList<LuaError> Errors { get; init; }

    public bool Success => Errors.Count == 0;
}

/// Converts a Lua 5.0.2 chunk of the original (or a third-party script written for it) into MoonSharp's Lua 5.2
/// dialect, once, at the first start or when a map is first loaded (docs/remake/lua.md §3). Token-level and
/// line-preserving: the converted text has the same lines, every token stays on its line, comments and white space
/// are kept, so an error in the converted script names the line of the original.
///
/// Used by the converter's Lua job, the map packager and the engine (third-party maps at match load). Thread-safe:
/// no state between calls.
///
/// The rewrites, in the order of lua.md §3.2's table (shipped counts there; `LuaRewriteKind` lists them all):
/// - generic `for` over one non-call expression → `next, ` in front of it (`Lua50Parser.ForStat`); required, not
///   cosmetic: MoonSharp 2.0.0 calls the table ("attempt to call a table value");
/// - every string literal decoded with 5.0's rules and re-emitted for 5.2 (`Lua50Literals`);
/// - `a ^ b` → `__pow(a, b)`: in 5.0 `^` calls that global, which the `original` profile provides (§2.3);
/// - `%` → an error (no such operator in 5.0);
/// - `goto` (a keyword only in 5.2) → `_lua50_goto` wherever it appears, as variable, field or method name; a
///   string key `"goto"` is not renamed;
/// - a vararg function that reads `arg` gets 5.0's `arg` table built after its parameters;
/// - and three cases lua.md does not list, all absent from the shipped data: the constructor's leading `;`, a
///   numeral followed directly by a name, comments whose brackets mean something else in 5.2.
public static class Lua50Converter
{
    /// Prepended to names that are keywords in 5.2 but not in 5.0.
    public const string RenamePrefix = "_lua50_";

    /// Inserted after the `)` of a vararg function that reads `arg`: 5.0 gives every vararg function a local `arg`
    /// holding the extra arguments and their count in `n` (`code_params` → `create_local(ls, "arg")`, filled by
    /// `adjust_varargs`); 5.2 has `...` instead. `select` is 5.1+, so a 5.0 script cannot have relied on it, but one
    /// that defines a global `select` of its own would break this line (none of the shipped scripts reads `arg`).
    public const string ArgPrologue = " local arg = {...}; arg.n = select(\"#\", ...);";

    /// Names 5.0 allows that MoonSharp reserves: 5.2's `goto` (MoonSharp 2.0.0 reserves no other; `continue` and
    /// `lambda` compile as names).
    public static readonly IReadOnlySet<string> ReservedIn52 = new HashSet<string>(StringComparer.Ordinal) { "goto" };

    /// Converts a chunk given as file bytes (decoded as Latin-1, one byte one character).
    public static LuaConversionResult Convert(byte[] source, string chunkName) =>
        Convert(Lua50Lexer.DecodeLatin1(source), chunkName);

    /// Converts a chunk given as text whose characters are all at most U+00FF.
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
