namespace Sadk.Formats.Lua;

/// <summary>
/// The token classes of Lua 5.0.2's lexer (<c>llex.c</c>), plus the two comment forms, which the original skips but the
/// converter keeps as tokens because it must reproduce them (docs/remake/lua.md §3.2).
/// </summary>
public enum LuaTokenKind
{
    /// <summary>
    /// An identifier: an ASCII letter or <c>_</c>, then letters, digits, <c>_</c> (5.0 classifies with the C locale).
    /// </summary>
    Name,
    /// <summary>
    /// One of the 21 reserved words of Lua 5.0 (<c>goto</c> is not one of them).
    /// </summary>
    Keyword,
    /// <summary>
    /// A numeral as 5.0 reads it: digits, an optional <c>.</c> and digits, an optional exponent; no hex.
    /// </summary>
    Number,
    /// <summary>
    /// <c>"..."</c> or <c>'...'</c>.
    /// </summary>
    String,
    /// <summary>
    /// <c>[[...]]</c>, with 5.0's nesting.
    /// </summary>
    LongString,
    /// <summary>
    /// An operator or punctuation: one character, or <c>..</c>, <c>...</c>, <c>==</c>, <c>&gt;=</c>, <c>&lt;=</c>, <c>~=</c>.
    /// </summary>
    Symbol,
    /// <summary>
    /// <c>--</c> to the end of the line; the line feed is not part of it, a carriage return before it is.
    /// </summary>
    LineComment,
    /// <summary>
    /// <c>--[[...]]</c>, with 5.0's nesting.
    /// </summary>
    LongComment,
    /// <summary>
    /// The end of the chunk.
    /// </summary>
    Eof,
}

/// <summary>
/// A token with its exact source span. The source is the file decoded as Latin-1, so a character offset is a byte
/// offset. Lines count line feeds only, as Lua 5.0 does (a carriage return is white space to it).
/// </summary>
public sealed class LuaToken
{
    public required LuaTokenKind Kind { get; init; }

    /// <summary>
    /// Offset of the first character.
    /// </summary>
    public required int Start { get; init; }

    /// <summary>
    /// Offset after the last character.
    /// </summary>
    public required int End { get; init; }

    /// <summary>
    /// 1-based line of the first character.
    /// </summary>
    public required int Line { get; init; }

    /// <summary>
    /// Line of the last character (differs from <c>Line</c> only for long strings, long comments and strings with an
    /// escaped line break).
    /// </summary>
    public required int EndLine { get; init; }

    /// <summary>
    /// The source text of the token, exactly.
    /// </summary>
    public required string Text { get; init; }

    /// <summary>
    /// The decoded value of a string (escapes resolved with 5.0's rules, a long string without its brackets and
    /// without the line feed 5.0 skips after <c>[[</c>); the text of a name, keyword or symbol; null otherwise.
    /// </summary>
    public string? Value { get; init; }

    public bool IsComment => Kind is LuaTokenKind.LineComment or LuaTokenKind.LongComment;

    public bool IsStringLiteral => Kind is LuaTokenKind.String or LuaTokenKind.LongString;

    /// <summary>
    /// True for a symbol or keyword with this exact text.
    /// </summary>
    public bool Is(string text) => Kind is LuaTokenKind.Symbol or LuaTokenKind.Keyword && Text == text;

    public override string ToString() => $"{Kind} '{Text}' @{Line}";
}

/// <summary>
/// A compile error with the line Lua 5.0 would report (the lexer's current line, <c>ls-&gt;linenumber</c>).
/// </summary>
public sealed record LuaError(string ChunkName, int Line, string Message)
{
    public override string ToString() => $"{ChunkName}:{Line}: {Message}";
}
