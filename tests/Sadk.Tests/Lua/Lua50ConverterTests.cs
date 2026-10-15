using MoonSharp.Interpreter;
using Sadk.Formats.Lua;

namespace Sadk.Tests.Lua;

/// <summary>
/// Each rewrite of docs/remake/lua.md §3.2, checked as text and, where it changes behaviour, by running the converted
/// chunk on MoonSharp against what Lua 5.0 gives.
/// </summary>
public sealed class Lua50ConverterTests
{
    static LuaConversionResult Convert(string source)
    {
        var r = Lua50Converter.Convert(source, "t");
        Assert.True(r.Success, string.Join("\n", r.Errors));
        return r;
    }

    static string Converted(string source) => Lua50Lexer.DecodeLatin1(Convert(source).Output!);

    static LuaError Error(string source)
    {
        var r = Lua50Converter.Convert(source, "t");
        Assert.False(r.Success);
        Assert.Null(r.Output);
        return r.Errors[0];
    }

    /// <summary>
    /// Runs converted code on MoonSharp with the global <c>__pow</c> that the <c>original</c> profile provides (lua.md §2.3).
    /// </summary>
    static DynValue Run(string source)
    {
        var script = new Script(CoreModules.Preset_Complete);
        script.Globals["__pow"] = (Func<double, double, double>)Math.Pow;
        return script.DoString(Converted(source), null, "t");
    }

    static LuaRewriteKind[] Kinds(LuaConversionResult r) => r.Rewrites.Select(x => x.Kind).ToArray();

    [Fact]
    public void UntouchedChunkStaysByteIdentical()
    {
        const string src = "-- tools\r\nfunction f(t)\r\n\tfor i, v in ipairs(t) do print(\"a--b\\n\\\\\") end -- x\r\nend\r\n";
        var r = Convert(src);
        Assert.Empty(r.Rewrites);
        Assert.Equal(System.Text.Encoding.Latin1.GetBytes(src), r.Output);
    }

    [Fact]
    public void GenericForOverATable()
    {
        var r = Convert("for i, _ in t do\r\nend");
        var w = Assert.Single(r.Rewrites);
        Assert.Equal((LuaRewriteKind.ForInTable, 1, "for i, _ in t do", "for i, _ in next, t do"), (w.Kind, w.Line, w.Before, w.After));
        Assert.Equal("for k in next, self.items do end", Converted("for k in self.items do end"));
        Assert.Equal("for k in next, (f()) do end", Converted("for k in (f()) do end"));
        // a call keeps its results, and so does a list
        Assert.Empty(Convert("for k, v in pairs(t) do end").Rewrites);
        Assert.Empty(Convert("for k, v in obj:iter() do end").Rewrites);
        Assert.Empty(Convert("for k, v in next, t do end").Rewrites);
        Assert.Equal(6.0, Run("local t = {a = 1, b = 2, c = 3} local s = 0 for k, v in t do s = s + v end return s").Number);
    }

    [Fact]
    public void StringsAreReEmittedWithTheSameValue()
    {
        Assert.Equal("x = \"\\167\\167Desert\"", Converted("x = \"\u00a7\u00a7Desert\""));
        Assert.Equal("x = \"s\" .. 'x41' .. \"?\"", Converted("x = \"\\s\" .. '\\x41' .. \"\\?\""));
        Assert.Equal("x = \"a\\013\"", Converted("x = \"a\r\""));
        // kept: escapes both dialects read alike, a raw tab
        Assert.Empty(Convert("x = \"\\\\ \\n \\\" \\065\\0669 \\'\\a\\b\\f\\r\\t\\v\" .. '\t'").Rewrites);

        foreach (var literal in new[]
                 {
                     "\"\\s\\x41\\z \\u{41}\"", "'\\\u00e9'", "\"\\0\\1\\255\"", "\"tab\there\"", "'\\\"'", "\"\u00ff\u0080\u007f\"",
                     "[[a [[b]] c]]", "[[\n[[x]]]]", "[[\nx]]", "[[\r\nx\r\ny]]", "[[\n\r\n  x]]", "[[\n  \u00e9]]", "[[a]=]b]]",
                 })
        {
            var token = Lua50Lexer.Tokenize(literal, "t", out _)[0];
            Assert.Equal(token.Value, Run("return " + literal).String);
        }
    }

    [Fact]
    public void LongStringsKeepTheirLines()
    {
        Assert.Equal("s = [=[a [[b]] c]=]", Converted("s = [[a [[b]] c]]"));
        // a CR inside: MoonSharp would fold CR LF into LF, so it becomes a short string, line breaks as `\` LF
        var r = Convert("s = [[a\r\nb]]\r\nerror('x')");
        Assert.Equal("s = \"a\\013\\\nb\"\r\nerror('x')", Lua50Lexer.DecodeLatin1(r.Output!));
        var e = Assert.Throws<ScriptRuntimeException>(() => Run("s = [[\r\na\r\n]]\r\nerror('x')"));
        Assert.Contains("t:(4,", e.DecoratedMessage);
        e = Assert.Throws<ScriptRuntimeException>(() => Run("s = [[\n\r\na\r\n]]\r\nerror('x')"));
        Assert.Contains("t:(5,", e.DecoratedMessage);
    }

    [Theory]
    [InlineData("x = a ^ b", "x = __pow(a , b)", 1)]
    [InlineData("x = -a ^ b", "x = -__pow(a , b)", 1)]
    [InlineData("x = a ^ b ^ c", "x = __pow(a , __pow(b , c))", 2)]
    [InlineData("x = a * b ^ -c + 1", "x = a * __pow(b , -c) + 1", 1)]
    [InlineData("x = f(x).y[2]^2", "x = __pow(f(x).y[2],2)", 1)]
    [InlineData("x = (a + b) ^ 2 .. \"\\s\"", "x = __pow((a + b) , 2) .. \"s\"", 2)]
    [InlineData("for k in t^2 do end", "for k in next, __pow(t,2) do end", 2)]
    public void PowerBecomesACallOfTheGlobal(string source, string expected, int rewrites)
    {
        var r = Convert(source);
        Assert.Equal(expected, Lua50Lexer.DecodeLatin1(r.Output!));
        Assert.Equal(rewrites, r.Rewrites.Count);
    }

    [Fact]
    public void PowerKeepsLua50Precedence()
    {
        Assert.Equal(-4.0, Run("return -2 ^ 2").Number);
        Assert.Equal(512.0, Run("return 2 ^ 3 ^ 2").Number);
        Assert.Equal(0.5, Run("return 2 ^ -1").Number);
        Assert.Equal(19.0, Run("return 1 + 2 * 3 ^ 2").Number);
        Assert.Equal("8x", Run("return 2^3 .. 'x'").String);
        var w = Convert("x = 2 ^\r\n 3").Rewrites.Single();
        Assert.Equal((1, "2 ^\r\n 3", "__pow(2 ,\r\n 3)"), (w.Line, w.Before, w.After));
    }

    [Fact]
    public void ModuloLengthAndVarargExpressionsAreErrors()
    {
        var r = Lua50Converter.Convert("x = 7 % 3\r\ny = #t\r\nfunction f(...) return ... end", "t");
        Assert.Equal(new[] { 1, 2, 3 }, r.Errors.Select(e => e.Line));
        Assert.Contains("'%'", r.Errors[0].Message);
        Assert.Contains("'#'", r.Errors[1].Message);
        Assert.Contains("'...'", r.Errors[2].Message);
        Assert.Equal("t", r.Errors[0].ChunkName);
    }

    [Fact]
    public void GotoIsRenamedEverywhere()
    {
        const string src = "local goto = 1\r\nt = {goto = goto}\r\nfunction t.go(self) return self.goto end\r\n" +
                           "u = {}\r\nfunction u:goto() return 2 end\r\nreturn t:go() + u:goto()";
        var r = Convert(src);
        Assert.Equal(6, r.Rewrites.Count(x => x.Kind == LuaRewriteKind.KeywordName));
        Assert.DoesNotContain(" goto", Lua50Lexer.DecodeLatin1(r.Output!).Replace("_lua50_goto", ""));
        Assert.Equal(3.0, Run(src).Number);
    }

    [Fact]
    public void VarargFunctionsThatReadArgGetIt()
    {
        var r = Convert("function f(a, ...)\r\n  return arg.n, arg[2]\r\nend");
        var w = r.Rewrites.Single();
        Assert.Equal((LuaRewriteKind.VarargArg, 1, "function f(a, ...)"), (w.Kind, w.Line, w.Before));
        Assert.Equal("function f(a, ...)" + Lua50Converter.ArgPrologue + "\r\n  return arg.n, arg[2]\r\nend",
            Lua50Lexer.DecodeLatin1(r.Output!));
        var v = Run("function f(a, ...) return arg.n, arg[2] end return f(0, 1, nil, 3)");
        Assert.Equal(3.0, v.Tuple[0].Number);
        Assert.True(v.Tuple[1].IsNil());
        // a nested function sees the enclosing vararg's arg (an upvalue in 5.0); a nested vararg function has its own
        Assert.Equal(new[] { 1 }, Convert("local f = function(...) return function() return arg[1] end end").Rewrites.Select(x => x.Line));
        Assert.Equal("local f = function(...) local g = function(...)" + Lua50Converter.ArgPrologue + " return arg end end",
            Converted("local f = function(...) local g = function(...) return arg end end"));
        Assert.Equal(7.0, Run("local f = function(...) return function() return arg[1] end end return f(7)()").Number);
        // no use, no prologue; `arg` outside any vararg function is a global; a field named arg is no use
        Assert.Empty(Convert("function f(...) end x = arg function g(...) return t.arg end").Rewrites);
    }

    [Fact]
    public void ConstructorSemicolonFromLua50()
    {
        Assert.Equal("t = { 1, 2}", Converted("t = {;1, 2}"));
        Assert.Equal(2.0, Run("local t = {1,;2;;} return t[2]").Number);
        Assert.Equal("table", Run("local t = {;} return type(t)").String);
    }

    [Fact]
    public void NumeralFollowedByAName()
    {
        // 5.0 reads `0x` as `0` and `x`: two statements; MoonSharp would read hex
        var r = Convert("a=0x=1");
        Assert.Equal(LuaRewriteKind.NumberNameSplit, r.Rewrites.Single().Kind);
        Assert.Equal("a=0 x=1", Lua50Lexer.DecodeLatin1(r.Output!));
        Assert.Equal(1.0, Run("a=0x=1 return a + x").Number);
    }

    [Fact]
    public void CommentsWhoseBracketsMeanSomethingElseIn52()
    {
        // a nested long comment: MoonSharp would end it at the inner `]]`
        Assert.Equal("--[=[ a [[ b ]] c ]=] x = 1", Converted("--[[ a [[ b ]] c ]] x = 1"));
        Assert.Equal(1.0, Run("--[[ a [[ b ]] c ]] x = 1 return x").Number);
        // `--[=[` is a line comment in 5.0, a long comment in 5.2
        Assert.Equal("-- [=[ c\nx = 1 --]=]", Converted("--[=[ c\nx = 1 --]=]"));
        Assert.Equal(1.0, Run("--[=[ c\nx = 1 --]=]\nreturn x").Number);
        Assert.Empty(Convert("--[= x\n--[ y\n-- [[ z").Rewrites);
    }

    [Theory]
    [InlineData("while true do break x = 1 end", "'end' expected")]
    [InlineData("return 1 x = 2", "'<eof>' expected")]
    [InlineData("break", "no loop to break")]
    [InlineData("while 1 do local f = function() break end end", "no loop to break")]
    [InlineData("f()\n(g)()", "ambiguous syntax")]
    [InlineData("x = \u00e9", "unexpected symbol")]
    [InlineData("x = 1 +", "unexpected symbol")]
    [InlineData("a, f() = 1", "syntax error")]
    [InlineData("f() = 1", "unexpected symbol")]
    [InlineData("(a) = 1", "syntax error")]
    [InlineData("x = {,}", "unexpected symbol")]
    [InlineData("::a::", "unexpected symbol")]
    [InlineData("x = 1 != 2", "unexpected symbol")]
    [InlineData("\u001bLua", "precompiled chunk")]
    public void Lua50SyntaxErrors(string source, string message) => Assert.Contains(message, Error(source).Message);

    [Fact]
    public void NestingIsLimitedAs50Does()
    {
        Assert.True(Lua50Converter.Convert("x = " + new string('(', 190) + "1" + new string(')', 190), "t").Success);
        Assert.Contains("too many syntax levels", Error("x = " + new string('(', 100000) + "1" + new string(')', 100000)).Message);
        Assert.Contains("too many syntax levels", Error(string.Concat(Enumerable.Repeat("do ", 250)) + string.Concat(Enumerable.Repeat("end ", 250))).Message);
    }

    [Fact]
    public void TextInputMustBeLatin1() =>
        Assert.Throws<ArgumentException>(() => Lua50Converter.Convert("x = '\u20ac'", "t"));

    [Fact]
    public void ErrorsCarryTheLineLua50Reports()
    {
        // 5.0 names the line where the lexer stands: the end of the file
        var e = Error("x = 1\r\n\r\nif x then\r\n");
        Assert.Equal(4, e.Line);
        Assert.Contains("'end' expected (to close 'if' at line 3) near '<eof>'", e.Message);
        e = Error("function f()\r\n  x = 1\r\n\r\n");
        Assert.Equal(4, e.Line);
        Assert.Contains("'end' expected (to close 'function' at line 1)", e.Message);
    }

    [Fact]
    public void ACallOnTheNextLineInsideAConstructorIsAccepted()
    {
        // 5.0's lookahead for `name =` has already read the `(`, so `lastline` is that line: no ambiguity error
        Assert.True(Lua50Converter.Convert("t = { f\n(1) }", "t").Success);
    }

    [Fact]
    public void EveryTokenKeepsItsLine()
    {
        const string src =
            "--[[ a [[ ]] ]]\r\nfor k, v in t do\r\n  x = \"\\s\u00e9\" .. [[a\r\nb]]\r\n  y = 2 ^\r\n 3 ^ -1\r\n" +
            "  local goto = {;}\r\nend\r\nfunction f(...)\r\n  return arg\r\nend\r\nz = 0x\r\n= 1\r\nerror('line 14')";
        var r = Convert(src);
        Assert.Equal(new[] { 1, 2, 3, 3, 5, 6, 7, 7, 9, 12 }, r.Rewrites.Select(x => x.Line));
        var output = Lua50Lexer.DecodeLatin1(r.Output!);
        Assert.Equal(src.Count(c => c == '\n'), output.Count(c => c == '\n'));
        var e = Assert.Throws<ScriptRuntimeException>(() => Run(src.Replace("for k, v in t do", "for k, v in {} do")));
        Assert.Contains("t:(14,", e.DecoratedMessage);
        var srcLines = src.Split('\n');
        var outLines = output.Split('\n');
        Assert.Equal(srcLines.Length, outLines.Length);
        Assert.Equal("error('line 14')", outLines[13]);
        Assert.StartsWith("for k, v in next, t do", outLines[1]);
    }
}
