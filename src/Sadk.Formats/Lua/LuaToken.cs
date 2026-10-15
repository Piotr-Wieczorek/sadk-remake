namespace Sadk.Formats.Lua;

/// The token classes of Lua 5.0.2's lexer (`llex.c`), plus the two comment forms, which the original skips but the
/// converter keeps as tokens because it must reproduce them (docs/remake/lua.md §3.2).
public enum LuaTokenKind
{
    /// An identifier: an ASCII letter or `_`, then letters, digits, `_` (5.0 classifies with the C locale).
    Name,
    /// One of the 21 reserved words of Lua 5.0 (`goto` is not one of them).
    Keyword,
    /// A numeral as 5.0 reads it: digits, an optional `.` and digits, an optional exponent; no hex.
    Number,
    /// `"..."` or `'...'`.
    String,
    /// `[[...]]`, with 5.0's nesting.
    LongString,
    /// An operator or punctuation: one character, or `..`, `...`, `==`, `>=`, `<=`, `~=`.
    Symbol,
    /// `--` to the end of the line; the line feed is not part of it, a carriage return before it is.
    LineComment,
    /// `--[[...]]`, with 5.0's nesting.
    LongComment,
    /// The end of the chunk.
    Eof,
}

/// A token with its exact source span. The source is the file decoded as Latin-1, so a character offset is a byte
/// offset. Lines count line feeds only, as Lua 5.0 does (a carriage return is white space to it).
public sealed class LuaToken
{
    public required LuaTokenKind Kind { get; init; }

    /// Offset of the first character.
    public required int Start { get; init; }

    /// Offset after the last character.
    public required int End { get; init; }

    /// 1-based line of the first character.
    public required int Line { get; init; }

    /// Line of the last character (differs from `Line` only for long strings, long comments and strings with an
    /// escaped line break).
    public required int EndLine { get; init; }

    /// The source text of the token, exactly.
    public required string Text { get; init; }

    /// The decoded value of a string (escapes resolved with 5.0's rules, a long string without its brackets and
    /// without the line feed 5.0 skips after `[[`); the text of a name, keyword or symbol; null otherwise.
    public string? Value { get; init; }

    public bool IsComment => Kind is LuaTokenKind.LineComment or LuaTokenKind.LongComment;

    public bool IsStringLiteral => Kind is LuaTokenKind.String or LuaTokenKind.LongString;

    /// True for a symbol or keyword with this exact text.
    public bool Is(string text) => Kind is LuaTokenKind.Symbol or LuaTokenKind.Keyword && Text == text;

    public override string ToString() => $"{Kind} '{Text}' @{Line}";
}

/// A compile error with the line Lua 5.0 would report (the lexer's current line, `ls->linenumber`).
public sealed record LuaError(string ChunkName, int Line, string Message)
{
    public override string ToString() => $"{ChunkName}:{Line}: {Message}";
}
