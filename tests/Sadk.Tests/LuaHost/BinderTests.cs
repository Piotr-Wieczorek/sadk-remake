using Sadk.Engine.Lua;

namespace Sadk.Tests.LuaHost;

/// <summary>
/// The binder (lua.md §10) and the argument / result conventions of §5.1 as a binding sees them.
/// </summary>
public sealed class BinderTests
{
    [LuaLibrary("t")]
    sealed class TestLibrary : LuaLibrary
    {
        public readonly List<string> Visits = new();
        public LuaState? SeenState;

        [LuaFunction("int")] public LuaResult Int(LuaArgs a) => LuaResult.Of(a.Int(0));
        [LuaFunction("float")] public LuaResult Float(LuaArgs a) => LuaResult.Of(a.Float(0));
        [LuaFunction("bool")] public LuaResult Bool(LuaArgs a) => LuaResult.Of(a.Bool(0));
        [LuaFunction("str")] public LuaResult Str(LuaArgs a) => LuaResult.Of(a.String(0));
        [LuaFunction("none")] public LuaResult None(LuaArgs a) => LuaResult.None;
        [LuaFunction("pos")] public LuaResult Pos(LuaArgs a) => LuaResult.Many(3, 4);
        [LuaFunction("count")] public LuaResult Count(LuaArgs a) => LuaResult.Of(a.Count);
        [LuaFunction("nil2")] public LuaResult Nil2(LuaArgs a) => LuaResult.Of(a.IsNil(1));

        [LuaFunction("player", Class = BindingClass.Sim)]
        public LuaResult Player(LuaArgs a) => (uint)a.Int(0) < 8 ? LuaResult.Of(true) : throw new LuaBindingException($"no player {a.Int(0)}");

        [LuaFunction("sum")]
        public LuaResult Sum(LuaArgs a) => LuaResult.Of(a.Table(0)!.Pairs().Sum(p => (double)p.Value!));

        /// <summary>
        /// <c>vi_forEachBuilding</c>-like: calls the global it is given for three cells; an error in one call ends that
        /// call only (§2.7).
        /// </summary>
        [LuaFunction("forEach")]
        public LuaResult ForEach(LuaArgs a)
        {
            SeenState = State;
            for (int i = 1; i <= 3; i++)
                Visits.Add(State.Call(a.String(0), i, 10 * i).Ok ? $"ok{i}" : $"err{i}");
            return LuaResult.None;
        }

        [LuaFunction("crash")]
        public LuaResult Crash(LuaArgs a) => throw new InvalidOperationException("bug");
    }

    [LuaLibrary("t")]
    sealed class FixLibrary : LuaLibrary
    {
        [LuaFunction("int")] public LuaResult Int(LuaArgs a) => LuaResult.Of(99);
    }

    static (LuaTestState S, TestLibrary Lib) Make()
    {
        var lib = new TestLibrary();
        var libraries = new LuaLibraries();
        libraries.Add(LuaContext.Match, new LuaLibraryEntry("t", "engine", st => st.Install(lib)));
        return (new LuaTestState(libraries: libraries), lib);
    }

    [Fact]
    public void ArgumentsFollowTheOriginalsConventions()
    {
        var (s, _) = Make();
        using var _s = s;
        // Lua_ToInt: truncation toward zero, numeric strings, everything else 0, out of range int.MinValue
        Assert.Equal("2 -2 7 0 0 0 -2147483648", s.Eval(
            "return t.int(2.9) .. ' ' .. t.int(-2.9) .. ' ' .. t.int('7') .. ' ' .. t.int(nil) .. ' ' .. t.int(true) .. ' ' .. t.int('x') .. ' ' .. t.int(3e9)"));
        // Lua_ToBool: 0 is true
        Assert.Equal("true false false true", s.Eval("return tostring(t.bool(0)) .. ' ' .. tostring(t.bool(nil)) .. ' ' .. tostring(t.bool(false)) .. ' ' .. tostring(t.bool(''))"));
        Assert.Equal((double)0.1f, s.Eval("return t.float(0.1)"));
        // strings: numbers through %.14g; nil is a Lua error at the calling line
        Assert.Equal("20.4 1e+015", s.Eval("return t.str(20.4) .. ' ' .. t.str(1e15)"));
        var r = s.Run("x = 1\nx = t.str(nil)", "args.lua");
        Assert.StartsWith("args.lua:2: t.str: argument 1: string expected, got nil", r.Error);
        Assert.StartsWith("args.lua:1: t.str: argument 1: string expected, got function", s.Run("t.str(print)", "args.lua").Error);
        // extra arguments are seen but ignored by the accessors; missing ones are nil
        Assert.Equal("3 true", s.Eval("return t.count(1, 2, 3) .. ' ' .. tostring(t.nil2(1))"));
        Assert.Equal(6.0, s.Eval("return t.sum({1, 2, 3})"));
    }

    [Fact]
    public void ResultsFollowTheOriginalsConventions()
    {
        var (s, _) = Make();
        using var _s = s;
        // no value on a failed guard: nil in an expression, not counted as an argument, not equal to false
        Assert.Equal("0 true false", s.Eval("return select('#', t.none()) .. ' ' .. tostring(t.none() == nil) .. ' ' .. tostring(t.none() == false)"));
        Assert.Equal("3 4", s.Eval("local x, y = t.pos() return x .. ' ' .. y"));
        Assert.False(s.Run("if t.none() >= 1 then end").Ok);
    }

    [Fact]
    public void BindingErrorsAreLuaErrorsAtTheCallersLine()
    {
        var (s, _) = Make();
        using var _s = s;
        var r = s.Run("a = t.player(1)\r\nb = t.player(9)\r\nc = 1", "maps/x.lua");
        Assert.Equal("maps/x.lua:2: t.player: no player 9", r.Error);
        Assert.Equal(true, s.State.GetGlobal("a"));
        Assert.Null(s.State.GetGlobal("c"));
        // pcall catches it like any Lua error
        Assert.Equal(false, s.Eval("return (pcall(t.player, 9))"));
        // an exception of the binding itself is a Lua error too, logged with its stack; the state goes on
        Assert.StartsWith("crash.lua:1: t.crash: internal error: InvalidOperationException: bug", s.Run("t.crash()", "crash.lua").Error);
        Assert.Contains(s.Log, l => l.StartsWith("Lua binding t.crash failed: System.InvalidOperationException: bug"));
        Assert.Equal(1.0, s.Eval("return t.int(1)"));
    }

    [Fact]
    public void BindingsReachTheirStateAndCallBackIntoLua()
    {
        var (s, lib) = Make();
        using var _s = s;
        Assert.Null(LuaState.Current);
        s.Eval("seen = '' function visit(x, y) if x == 2 then error('no') end seen = seen .. x .. ':' .. y .. ' ' end\r\nt.forEach('visit')\r\ndone = true");
        Assert.Same(s.State, lib.SeenState);
        Assert.Null(LuaState.Current);
        Assert.Equal(new[] { "ok1", "err2", "ok3" }, lib.Visits);
        Assert.Equal("1:10 3:30 ", s.State.GetGlobal("seen"));
        Assert.Equal(true, s.State.GetGlobal("done"));
    }

    [Fact]
    public void ALaterLibraryReplacesAFunction()
    {
        var lib = new TestLibrary();
        var libraries = new LuaLibraries();
        libraries.Add(LuaContext.Match, new LuaLibraryEntry("t", "engine", st => st.Install(lib)));
        libraries.Add(LuaContext.Match, new LuaLibraryEntry("t-fix", "somemod", st => st.Install(new FixLibrary())));
        using var s = new LuaTestState(libraries: libraries);
        Assert.Equal("99 true", s.Eval("return t.int(1) .. ' ' .. tostring(t.bool(0))"));
        Assert.Contains("Lua binding t.int of TestLibrary replaced by FixLibrary", s.Log);
        // only the libraries of the state's context
        using var other = new LuaTestState(context: LuaContext.DataStage, libraries: libraries);
        Assert.Null(other.State.GetGlobal("t"));
    }
}
