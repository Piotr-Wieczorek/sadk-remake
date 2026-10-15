using System.Text;

namespace Sadk.Formats.Lua;

/// <summary>
/// Re-emits string literals and comments of Lua 5.0 source so that MoonSharp's Lua 5.2 lexer reads the same value
/// and the same number of line feeds (docs/remake/lua.md §2.1 point 3, §3.2). Each method returns the token's own
/// text when nothing has to change, so most of a file stays byte-identical.
/// <para>
/// Rules for a short string (<c>"..."</c>, <c>'...'</c>), piece by piece:
/// </para>
/// <list type="bullet">
/// <item><description>printable ASCII and tab are kept; any other byte (control characters, bytes above 0x7E) becomes <c>\ddd</c> with
/// three digits, so a converted string is plain ASCII whatever encoding a reader assumes;</description></item>
/// <item><description>escapes both dialects read alike are kept: <c>\a \b \f \n \r \t \v \\ \" \'</c>, <c>\ddd</c>, and a backslash before a
/// line feed (that keeps the line break);</description></item>
/// <item><description>any other escape is 5.0's "drop the backslash": <c>\s</c> → <c>s</c>, <c>\x41</c> → <c>x41</c>, <c>\z</c> → <c>z</c>, <c>\</c> + carriage
/// return → <c>\013</c> (MoonSharp rejects unknown escapes and gives <c>\x</c>, <c>\z</c>, <c>\u</c> meanings).</description></item>
/// </list>
/// <para>
/// A long string <c>[[...]]</c> stays a long bracket when its content is printable ASCII, tab and line feeds, with as
/// many <c>=</c> as needed so that no <c>]]</c> from 5.0's nesting closes it early (MoonSharp does not nest). Otherwise (a
/// carriage return, which MoonSharp would fold into the line feed, or other bytes) it becomes a short string in
/// which every line feed is written as <c>\</c> + line feed, so the token keeps its lines.
/// </para>
/// </summary>
internal static class Lua50Literals
{
    /// <summary>
    /// A raw character both dialects keep as is inside a string.
    /// </summary>
    static bool IsPlain(char c) => c is >= ' ' and <= '~' or '\t';

    static void AppendValue(StringBuilder sb, char c, char delimiter)
    {
        if (c == '\\' || c == delimiter) sb.Append('\\').Append(c);
        else if (IsPlain(c)) sb.Append(c);
        else AppendDecimal(sb, c);
    }

    static void AppendDecimal(StringBuilder sb, char c) => sb.Append('\\').Append(((int)c).ToString("D3"));

    public static string ShortString(LuaToken t)
    {
        var s = t.Text;
        char del = s[0];
        var sb = new StringBuilder(s.Length + 8);
        sb.Append(del);
        int j = 1, end = s.Length - 1;
        while (j < end)
        {
            char c = s[j];
            if (c != '\\')
            {
                if (IsPlain(c)) sb.Append(c);
                else AppendDecimal(sb, c);
                j++;
                continue;
            }
            char n = s[j + 1];
            if (n is 'a' or 'b' or 'f' or 'n' or 'r' or 't' or 'v' or '\\' or '"' or '\'' or '\n')
            {
                sb.Append(s, j, 2);
                j += 2;
            }
            else if (Lua50Lexer.IsDigit(n))
            {
                int k = j + 1;
                while (k < end && k < j + 4 && Lua50Lexer.IsDigit(s[k])) k++;
                sb.Append(s, j, k - j);
                j = k;
            }
            else
            {
                AppendValue(sb, n, del);
                j += 2;
            }
        }
        sb.Append(del);
        return sb.ToString();
    }

    public static string LongString(LuaToken t)
    {
        var content = t.Text[2..^2];
        if (content.All(c => IsPlain(c) || c == '\n'))
        {
            int level = BracketLevel(content);
            return level == 0 ? t.Text : Bracket("[", content, level);
        }
        // 5.0 skips a line feed right after `[[`: `\z` + line feed skips it in MoonSharp; a white-space character
        // after it would be skipped too, so that one is written as `\ddd`.
        var sb = new StringBuilder(content.Length + 16);
        sb.Append('"');
        int j = 0;
        bool afterZ = false;
        if (content.StartsWith('\n'))
        {
            sb.Append("\\z\n");
            j = 1;
            afterZ = true;
        }
        for (; j < content.Length; j++)
        {
            char c = content[j];
            if (c == '\n') sb.Append("\\\n");
            else if (afterZ && Lua50Lexer.IsSpace(c)) AppendDecimal(sb, c);
            else AppendValue(sb, c, '"');
            afterZ = false;
        }
        sb.Append('"');
        return sb.ToString();
    }

    /// <summary>
    /// A long comment keeps its text; only its brackets get <c>=</c> when 5.0's nesting put a <c>]]</c> inside.
    /// </summary>
    public static string LongComment(LuaToken t)
    {
        var content = t.Text[4..^2];
        int level = BracketLevel(content);
        return level == 0 ? t.Text : "--" + Bracket("[", content, level);
    }

    /// <summary>
    /// <c>--[=[</c> and <c>--[==[</c>... are line comments in 5.0 but open a long comment in 5.2: a space after <c>--</c> keeps
    /// them line comments.
    /// </summary>
    public static string LineComment(LuaToken t)
    {
        var s = t.Text;
        if (s.Length < 4 || s[2] != '[') return s;
        int k = 3;
        while (k < s.Length && s[k] == '=') k++;
        return k > 3 && k < s.Length && s[k] == '[' ? "-- " + s[2..] : s;
    }

    /// <summary>
    /// The fewest <c>=</c> for which <c>]</c> <c>=</c>×n <c>]</c> first occurs at the very end of <c>content</c> + that closer.
    /// </summary>
    internal static int BracketLevel(string content)
    {
        for (int n = 0; ; n++)
        {
            var close = "]" + new string('=', n) + "]";
            if ((content + close).IndexOf(close, StringComparison.Ordinal) == content.Length) return n;
        }
    }

    static string Bracket(string open, string content, int level)
    {
        var eq = new string('=', level);
        return open + eq + "[" + content + "]" + eq + "]";
    }
}
