using Sadk.Engine.Lua;

namespace Sadk.Tests.LuaHost;

/// <summary>
/// The error model of lua.md §2.7: protected calls, abort at the failing statement, effects before it stay, the next
/// call starts normally; errors logged with chunk name and line.
/// </summary>
public sealed class ErrorTests
{
    [Fact]
    public void RuntimeErrorAbortsAtTheFailingStatement()
    {
        using var s = new LuaTestState();
        var r = s.Run("a = 1\r\nb = nil + 1\r\nc = 3\r\n", "maps/campaignMaps/C05.lua");
        Assert.False(r.Ok);
        Assert.StartsWith("maps/campaignMaps/C05.lua:2: ", r.Error);
        Assert.Equal(1.0, s.State.GetGlobal("a"));
        Assert.Null(s.State.GetGlobal("c"));
        Assert.Contains(s.Log, l => l.StartsWith("Lua error in maps/campaignMaps/C05.lua: maps/campaignMaps/C05.lua:2: "));
        Assert.Equal(1, s.State.ErrorCount);
        // the state goes on
        Assert.Equal(2.0, s.Eval("return a + 1"));
    }

    [Fact]
    public void CallbackErrorsAreReportedWithTheLineAndTheNextCallRunsNormally()
    {
        using var s = new LuaTestState();
        s.Eval("count = 0\r\n\r\nfunction onLogicTick(tick)\r\n\tcount = count + 1\r\n\tif getState() >= 1 then\r\n\t\tcount = 100\r\n\tend\r\nend\r\n", "C05.lua");
        // C05's `pl_getSacrificeState(...) >= 1` with no value: comparing nil with a number
        s.State.SetGlobal("getState", null);
        var r = s.State.Call("onLogicTick", 1);
        Assert.False(r.Ok);
        Assert.StartsWith("C05.lua:5: ", r.Error);
        Assert.Contains(s.Log, l => l.StartsWith("Lua error in onLogicTick(): C05.lua:5: "));
        Assert.Equal(1.0, s.State.GetGlobal("count"));
        s.Eval("function getState() end");
        Assert.False(s.State.Call("onLogicTick", 2).Ok);
        Assert.Equal(2.0, s.State.GetGlobal("count"));
        s.Eval("function getState() return 1 end");
        Assert.True(s.State.Call("onLogicTick", 3).Ok);
        Assert.Equal(100.0, s.State.GetGlobal("count"));
    }

    [Fact]
    public void CompileErrorsNameTheLineAndRunNothing()
    {
        using var s = new LuaTestState();
        var r = s.Run("function onStarted()\r\nend\r\n\r\nx = = 1\r\n", "broken.lua");
        Assert.False(r.Ok);
        Assert.StartsWith("broken.lua:4:", r.Error);
        Assert.False(s.State.HasFunction("onStarted"));
        // a missing callback is an error of its own ("attempt to call a nil value"), as in the original
        var c = s.State.Call("onStarted");
        Assert.False(c.Ok);
        Assert.Contains("nil", c.Error);
    }

    [Fact]
    public void LinesStayRightAfterConvertedStrings()
    {
        // the converter turns a long string holding a CR into a short one with `\` + line feed per line break:
        // the following lines keep their numbers
        using var s = new LuaTestState();
        var r = s.Run("x = \"a\\\nb\\\nc\"\r\ny = 1\r\nz = nil .. 'q'\r\n", "long.lua");
        Assert.StartsWith("long.lua:5:", r.Error);
        Assert.Equal("a\nb\nc", s.State.GetGlobal("x"));
    }

    [Fact]
    public void PcallAndErrorWorkInsideTheScript()
    {
        using var s = new LuaTestState();
        Assert.Equal("false t.lua:1: boom", s.Eval("local ok, e = pcall(function() error('boom') end) return tostring(ok) .. ' ' .. e", "t.lua"));
    }

    [Fact]
    public void ResultsArePlainValues()
    {
        using var s = new LuaTestState();
        var r = s.Run("return 1, 'two', true, nil, {5, 6}, print");
        Assert.True(r.Ok);
        Assert.Equal(6, r.Values.Count);
        Assert.Equal(1.0, r.Values[0]);
        Assert.Equal("two", r.Values[1]);
        Assert.Equal(true, r.Values[2]);
        Assert.Null(r.Values[3]);
        var t = Assert.IsAssignableFrom<ILuaTable>(r.Values[4]);
        Assert.Equal(new object?[] { 5.0, 6.0 }, t.Pairs().Select(p => p.Value).ToArray());
        Assert.Equal("function", Assert.IsType<LuaOpaque>(r.Values[5]).TypeName);
        // and back: a table, a function and numbers of any C# type as arguments
        s.Eval("function f(t, g, n) return t[2] + n, g end");
        var back = s.State.Call("f", t, r.Values[5], 10);
        Assert.Equal(16.0, back.Values[0]);
        Assert.Equal("function", Assert.IsType<LuaOpaque>(back.Values[1]).TypeName);
        Assert.True(s.State.Call("print", "via a CLR global").Ok);
    }
}
