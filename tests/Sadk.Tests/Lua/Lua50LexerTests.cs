using Sadk.Formats.Lua;

namespace Sadk.Tests.Lua;

/// <summary>
/// The Lua 5.0.2 lexer's edge cases (docs/remake/lua.md §3.2).
/// </summary>
public sealed class Lua50LexerTests
{
    static List<LuaToken> Lex(string source)
    {
        var tokens = Lua50Lexer.Tokenize(source, "t", out var error);
        Assert.Null(error);
        return tokens;
    }

    static LuaError LexError(string source)
    {
        Lua50Lexer.Tokenize(source, "t", out var error);
        Assert.NotNull(error);
        return error!;
    }

    static string Kinds(IEnumerable<LuaToken> tokens) => string.Join(" ", tokens.Select(t => $"{t.Kind}:{t.Text}"));

    [Fact]
    public void DashesInsideAStringAreNotAComment()
    {
        var t = Lex("x = \"--SnowFirC straight pos\" -- c\r\ny = '--'");
        Assert.Equal(LuaTokenKind.String, t[2].Kind);
        Assert.Equal("--SnowFirC straight pos", t[2].Value);
        Assert.Equal(LuaTokenKind.LineComment, t[3].Kind);
        Assert.Equal("-- c\r", t[3].Text);
        Assert.Equal("--", t[6].Value);
        Assert.Equal(2, t[6].Line);
    }

    [Fact]
    public void TrailingCommentDirectlyAfterACall()
    {
        var t = Lex("properties.bp_setRestTime(mill,55)--55\r\nf()");
        var close = t.Single(x => x.Is(")") && x.Line == 1);
        var comment = t[t.IndexOf(close) + 1];
        Assert.Equal(LuaTokenKind.LineComment, comment.Kind);
        Assert.Equal(close.End, comment.Start);
        Assert.Equal("--55\r", comment.Text);
        Assert.Equal(2, t.First(x => x.Text == "f").Line);
    }

    [Fact]
    public void OnlyLineFeedsCountAsLines()
    {
        // CRLF: the CR is white space; a lone CR is white space too, and part of a line comment
        var t = Lex("a\r\nb\r\n\r\nc\rd -- x\ry\nz");
        Assert.Equal(new[] { 1, 2, 4, 4, 4, 5 }, t.Where(x => x.Kind != LuaTokenKind.Eof).Select(x => x.Line));
        Assert.Equal("-- x\ry", t[4].Text);
        Assert.Equal(5, t[^1].Line);
    }

    [Fact]
    public void TokensKeepTheirExactSpans()
    {
        const string src = "local a = {1, 2.5e3; 'x'}--c\r\n\tfunction f(...) return a[1] .. [[\r\nq]] end";
        var t = Lex(src);
        foreach (var tok in t) Assert.Equal(src[tok.Start..tok.End], tok.Text);
        for (int i = 1; i < t.Count; i++)
            Assert.True(src[t[i - 1].End..t[i].Start].All(c => c is ' ' or '\t' or '\r' or '\n'));
    }

    [Fact]
    public void NestedLongStringsAndComments()
    {
        var t = Lex("s = [[a [[b]] c]] --[[ x [[ y ]] z ]] w");
        Assert.Equal("Name:s Symbol:= LongString:[[a [[b]] c]] LongComment:--[[ x [[ y ]] z ]] Name:w Eof:", Kinds(t));
        Assert.Equal("a [[b]] c", t[2].Value);
        // the first `]]` at level 0 closes: `[[a]]]` is the string "a" and a `]`
        Assert.Equal("LongString:[[a]] Symbol:] Eof:", Kinds(Lex("[[a]]]")));
    }

    [Fact]
    public void LongStringSkipsOnlyALineFeedAfterTheBracket()
    {
        var lf = Lex("s = [[\nabc]]")[2];
        Assert.Equal("abc", lf.Value);
        Assert.Equal((1, 2), (lf.Line, lf.EndLine));
        Assert.Equal("\r\nabc", Lex("s = [[\r\nabc]]")[2].Value);
        Assert.Equal("a\r\nb", Lex("s = [[a\r\nb]]")[2].Value);
    }

    [Fact]
    public void LevelledBracketsAreNotBracketsIn50()
    {
        Assert.Equal("LineComment:--[=[ x Name:y Symbol:] Symbol:= Symbol:] Eof:", Kinds(Lex("--[=[ x\ny ]=]")));
        Assert.Equal("Symbol:[ Symbol:= Symbol:[ Eof:", Kinds(Lex("[=[")));
    }

    [Theory]
    [InlineData(@"""\s""", "s")]
    [InlineData(@"""\065\0669""", "AB9")]
    [InlineData(@"""\x41""", "x41")]
    [InlineData(@"""\z  a""", "z  a")]
    [InlineData(@"""\?\'\""\\""", "?'\"\\")]
    [InlineData(@"'a\tb\n'", "a\tb\n")]
    [InlineData(@"""\0""", "\0")]
    [InlineData("\"\\\u00e9\"", "\u00e9")]
    public void ShortStringEscapes(string literal, string value) => Assert.Equal(value, Lex(literal)[0].Value);

    [Fact]
    public void BackslashLineFeedContinuesAString()
    {
        var t = Lex("x = \"a\\\nb\" y");
        Assert.Equal("a\nb", t[2].Value);
        Assert.Equal((1, 2), (t[2].Line, t[2].EndLine));
        Assert.Equal(2, t[3].Line);
    }

    [Fact]
    public void BackslashAtTheEndOfACrlfLineLeavesTheStringUnfinished()
    {
        // `\` + CR gives the CR, then the LF ends the line inside the string
        Assert.StartsWith("unfinished string", LexError("x = \"a\\\r\nb\"").Message);
        Assert.Equal(2, LexError("x = 1\r\ny = \"a\r\n\"").Line);
    }

    [Fact]
    public void LexicalErrors()
    {
        Assert.StartsWith("escape sequence too large", LexError("\"\\256\"").Message);
        Assert.StartsWith("unfinished string", LexError("\"abc").Message);
        Assert.StartsWith("unfinished long string", LexError("[[ [[ ]]").Message);
        Assert.StartsWith("unfinished long comment", LexError("--[[ x").Message);
        Assert.StartsWith("malformed number", LexError("x = 1e").Message);
        Assert.StartsWith("malformed number", LexError("x = 1e+").Message);
        Assert.StartsWith("ambiguous syntax", LexError("x = 1..2").Message);
        Assert.StartsWith("invalid control char", LexError("x = \u0001").Message);
        Assert.Equal(3, LexError("a\nb\n\"c").Line);
    }

    [Fact]
    public void Numerals()
    {
        Assert.Equal("Number:0 Name:x10 Eof:", Kinds(Lex("0x10")));
        Assert.Equal("Number:.5 Number:5. Number:3.e2 Number:1E-3 Eof:", Kinds(Lex(".5 5. 3.e2 1E-3")));
        Assert.Equal("Number:1.5 Symbol:.. Name:x Eof:", Kinds(Lex("1.5..x")));
        Assert.Equal("Number:3 Keyword:and Eof:", Kinds(Lex("3and")));
    }

    [Fact]
    public void NamesAndKeywords()
    {
        Assert.Equal("Name:goto Keyword:local Name:_x1 Name:continue Eof:", Kinds(Lex("goto local _x1 continue")));
        // a byte above 0x7F outside strings is no letter in the C locale: a one-character token
        Assert.Equal("Name:gr Symbol:\u00f6 Name:sse Eof:", Kinds(Lex("gr\u00f6sse")));
    }

    [Fact]
    public void Operators()
    {
        Assert.Equal("Symbol:== Symbol:~= Symbol:<= Symbol:>= Symbol:... Symbol:.. Symbol:. Symbol:% Symbol:# Symbol:~ Symbol:- Eof:",
            Kinds(Lex("== ~= <= >= ... .. . % # ~ -")));
    }
}
