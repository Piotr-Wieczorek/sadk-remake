using System.Text;

namespace Sadk.Formats.Lua;

/// Lua 5.0.2's lexer (`llex.c`, `luaX_lex`, `read_string`, `read_long_string`, `read_numeral`) rebuilt character
/// for character, keeping comments as tokens and every token's exact span (docs/remake/lua.md §3.2: a real lexer,
/// never regular expressions; 41 shipped string literals contain `--`).
///
/// What 5.0 does and 5.2 (MoonSharp) does differently, which is why the converter needs this lexer:
/// - only a line feed ends a line; a carriage return is white space, and a part of a line comment;
/// - an unknown escape drops the backslash (`\s` is `s`, `\x41` is `x41`); `\ddd` is up to three decimal digits,
///   above 255 an error; a backslash before a line feed is a line feed; before a carriage return it gives the
///   carriage return, so `\` at the end of a CRLF line leaves the string unfinished;
/// - `[[` opens a long string and `--[[` a long comment, both nesting: `[[` inside raises the level, `]]` closes one;
///   a line feed right after the opening `[[` is skipped, a carriage return is not (so CRLF files keep it);
///   `[=[` is not a bracket at all, `--[=[` is a line comment;
/// - a numeral is digits, `.`, digits, exponent and nothing else: `0x10` is `0` and the name `x10`;
/// - names are ASCII only (the C locale's `isalpha`); any other byte outside strings and comments is a one-character
///   token the parser rejects; control characters other than white space are an error.
public static class Lua50Lexer
{
    /// The reserved words of Lua 5.0.2 (`token2string`).
    public static readonly IReadOnlySet<string> Keywords = new HashSet<string>(StringComparer.Ordinal)
    {
        "and", "break", "do", "else", "elseif", "end", "false", "for", "function", "if", "in", "local", "nil", "not",
        "or", "repeat", "return", "then", "true", "until", "while",
    };

    /// A script file's bytes as the lexer reads them: one byte, one character.
    public static string DecodeLatin1(ReadOnlySpan<byte> bytes) => Encoding.Latin1.GetString(bytes);

    /// All tokens of a chunk, comments included, ending with an `Eof` token. On the first lexical error (5.0 stops
    /// there too) `error` is set and the list ends with the last complete token.
    public static List<LuaToken> Tokenize(string source, string chunkName, out LuaError? error)
    {
        var lx = new Lexer(source, chunkName);
        var list = new List<LuaToken>();
        try
        {
            for (;;)
            {
                var t = lx.Lex();
                list.Add(t);
                if (t.Kind == LuaTokenKind.Eof) break;
            }
            error = null;
        }
        catch (LexException e)
        {
            error = e.Error;
        }
        return list;
    }

    internal static bool IsSpace(int c) => c is ' ' or '\t' or '\n' or '\v' or '\f' or '\r';
    internal static bool IsDigit(int c) => c is >= '0' and <= '9';
    internal static bool IsAlpha(int c) => c is >= 'a' and <= 'z' or >= 'A' and <= 'Z';
    internal static bool IsNameChar(int c) => IsAlpha(c) || IsDigit(c) || c == '_';
    internal static bool IsCntrl(int c) => c is < 32 or 127;

    sealed class LexException(LuaError error) : Exception(error.ToString())
    {
        public LuaError Error { get; } = error;
    }

    sealed class Lexer(string s, string chunk)
    {
        const int Eoz = -1;
        int i;
        int line = 1;

        int Cur => i < s.Length ? s[i] : Eoz;
        int Peek(int k) => i + k < s.Length ? s[i + k] : Eoz;

        LexException Fail(string message, string near) =>
            new(new LuaError(chunk, line, $"{message} near '{near}'"));

        LuaToken Make(LuaTokenKind kind, int start, int startLine, string? value = null)
        {
            var text = s[start..i];
            return new LuaToken
            {
                Kind = kind, Start = start, End = i, Line = startLine, EndLine = line, Text = text,
                Value = value ?? (kind is LuaTokenKind.Name or LuaTokenKind.Keyword or LuaTokenKind.Symbol or LuaTokenKind.Number ? text : null),
            };
        }

        LuaToken Symbol(int start, int startLine, int length)
        {
            i += length;
            return Make(LuaTokenKind.Symbol, start, startLine);
        }

        public LuaToken Lex()
        {
            for (;;)
            {
                int c = Cur;
                int start = i, startLine = line;
                switch (c)
                {
                    case '\n':
                        i++;
                        line++;
                        continue;
                    case '-':
                        if (Peek(1) != '-') return Symbol(start, startLine, 1);
                        i += 2;
                        if (Cur == '[' && Peek(1) == '[')
                        {
                            i++;
                            return ReadLong(start, startLine, comment: true);
                        }
                        while (Cur != '\n' && Cur != Eoz) i++;
                        return Make(LuaTokenKind.LineComment, start, startLine);
                    case '[':
                        if (Peek(1) != '[') return Symbol(start, startLine, 1);
                        i++;
                        return ReadLong(start, startLine, comment: false);
                    case '=':
                    case '<':
                    case '>':
                    case '~':
                        return Symbol(start, startLine, Peek(1) == '=' ? 2 : 1);
                    case '"':
                    case '\'':
                        return ReadString(start, startLine, (char)c);
                    case '.':
                        if (Peek(1) == '.') return Symbol(start, startLine, Peek(2) == '.' ? 3 : 2);
                        if (!IsDigit(Peek(1))) return Symbol(start, startLine, 1);
                        i++;
                        return ReadNumeral(start, startLine);
                    case Eoz:
                        return new LuaToken
                        {
                            Kind = LuaTokenKind.Eof, Start = i, End = i, Line = line, EndLine = line, Text = "",
                        };
                    default:
                        if (IsSpace(c))
                        {
                            i++;
                            continue;
                        }
                        if (IsDigit(c)) return ReadNumeral(start, startLine);
                        if (IsAlpha(c) || c == '_')
                        {
                            while (IsNameChar(Cur)) i++;
                            return Make(Keywords.Contains(s[start..i]) ? LuaTokenKind.Keyword : LuaTokenKind.Name, start, startLine);
                        }
                        if (IsCntrl(c)) throw Fail("invalid control char", $"char({c})");
                        return Symbol(start, startLine, 1);
                }
            }
        }

        /// `read_long_string`: `i` is on the second `[`. The token spans from `start` (the first `[`, or the `--` of
        /// a comment) to after the closing `]]`.
        LuaToken ReadLong(int start, int startLine, bool comment)
        {
            i++;
            int contentStart = i;
            if (Cur == '\n')
            {
                i++;
                line++;
            }
            int valueStart = i;
            int level = 0;
            for (;;)
            {
                switch (Cur)
                {
                    case Eoz:
                        throw Fail(comment ? "unfinished long comment" : "unfinished long string", "<eof>");
                    case '[':
                        i++;
                        if (Cur == '[')
                        {
                            level++;
                            i++;
                        }
                        continue;
                    case ']':
                        i++;
                        if (Cur == ']')
                        {
                            if (level == 0)
                            {
                                i++;
                                return Make(comment ? LuaTokenKind.LongComment : LuaTokenKind.LongString, start, startLine,
                                    s[valueStart..(i - 2)]);
                            }
                            level--;
                            i++;
                        }
                        continue;
                    case '\n':
                        i++;
                        line++;
                        continue;
                    default:
                        i++;
                        continue;
                }
            }
        }

        /// `read_string`, with 5.0's escapes.
        LuaToken ReadString(int start, int startLine, char del)
        {
            var value = new StringBuilder();
            i++;
            while (Cur != del)
            {
                switch (Cur)
                {
                    case Eoz:
                        throw Fail("unfinished string", "<eof>");
                    case '\n':
                        throw Fail("unfinished string", s[start..i]);
                    case '\\':
                        i++;
                        switch (Cur)
                        {
                            case 'a': value.Append('\a'); i++; break;
                            case 'b': value.Append('\b'); i++; break;
                            case 'f': value.Append('\f'); i++; break;
                            case 'n': value.Append('\n'); i++; break;
                            case 'r': value.Append('\r'); i++; break;
                            case 't': value.Append('\t'); i++; break;
                            case 'v': value.Append('\v'); i++; break;
                            case '\n': value.Append('\n'); i++; line++; break;
                            case Eoz: break;
                            default:
                                if (!IsDigit(Cur))
                                {
                                    value.Append((char)Cur);
                                    i++;
                                }
                                else
                                {
                                    int code = 0, n = 0;
                                    do
                                    {
                                        code = 10 * code + (Cur - '0');
                                        i++;
                                    } while (++n < 3 && IsDigit(Cur));
                                    if (code > 255) throw Fail("escape sequence too large", s[start..i]);
                                    value.Append((char)code);
                                }
                                break;
                        }
                        break;
                    default:
                        value.Append((char)Cur);
                        i++;
                        break;
                }
            }
            i++;
            return Make(LuaTokenKind.String, start, startLine, value.ToString());
        }

        /// `read_numeral`; `i` is on the first digit, or after the leading `.` (then `start` is on it). The text
        /// must then be a whole C `strtod` number, else "malformed number".
        LuaToken ReadNumeral(int start, int startLine)
        {
            while (IsDigit(Cur)) i++;
            if (Cur == '.')
            {
                i++;
                if (Cur == '.')
                {
                    i++;
                    throw Fail("ambiguous syntax (decimal point x string concatenation)", s[start..i]);
                }
            }
            while (IsDigit(Cur)) i++;
            if (Cur is 'e' or 'E')
            {
                i++;
                if (Cur is '+' or '-') i++;
                if (!IsDigit(Cur)) throw Fail("malformed number", s[start..i]);
                while (IsDigit(Cur)) i++;
            }
            return Make(LuaTokenKind.Number, start, startLine);
        }
    }
}
