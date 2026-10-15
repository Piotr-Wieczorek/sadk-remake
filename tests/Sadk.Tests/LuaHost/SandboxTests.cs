using Sadk.Engine.Lua;

namespace Sadk.Tests.LuaHost;

/// <summary>
/// The profiles and the sandbox of lua.md §2.3 / §2.4.
/// </summary>
public sealed class SandboxTests
{
    [Fact]
    public void OriginalHasLua50sLibrariesOnly()
    {
        using var s = new LuaTestState(LuaProfile.Original);
        foreach (var name in new[] { "io", "os", "debug", "string", "table", "package", "bit32", "dynamic", "json", "_MOONSHARP", "loadsafe" })
            Assert.True(s.State.GetGlobal(name) is null, name);
        foreach (var name in new[] { "ipairs", "pairs", "next", "type", "tostring", "tonumber", "select", "pcall", "xpcall", "error",
                     "assert", "setmetatable", "getmetatable", "rawget", "rawset", "rawequal", "unpack", "loadstring", "load", "gcinfo",
                     "collectgarbage", "getfenv", "setfenv", "dofile", "loadfile", "require", "__pow", "print" })
            Assert.True(s.State.HasFunction(name), name);
        Assert.Equal("Lua 5.0.2", s.State.GetGlobal("_VERSION"));
        Assert.Equal("table", s.Eval("return type(coroutine)"));
        Assert.Equal("function|function|function|function|function", s.Eval(
            "return type(math.mod) .. '|' .. type(math.floor) .. '|' .. type(math.random) .. '|' .. type(math.log10) .. '|' .. type(math.pow)"));
    }

    [Fact]
    public void Remake1HasStringAndTableButNoMathRandom()
    {
        using var s = new LuaTestState(LuaProfile.Remake1);
        foreach (var name in new[] { "io", "os", "debug", "package", "_MOONSHARP", "dofile", "loadfile", "require", "__pow", "gcinfo" })
            Assert.True(s.State.GetGlobal(name) is null, name);
        Assert.Equal("nil nil function function", s.Eval(
            "return tostring(math.random) .. ' ' .. tostring(math.randomseed) .. ' ' .. type(string.format) .. ' ' .. type(table.insert)"));
        Assert.Equal("nil nil", s.Eval("return tostring(string.dump) .. ' ' .. tostring(string.startsWith)"));
        Assert.Equal("3 ab", s.Eval("local t = {} for w in string.gfind('a b', '%a') do t[#t + 1] = w end return table.getn({1, 2, 3}) .. ' ' .. table.concat(t)"));
    }

    [Fact]
    public void FilesCannotBeLoaded()
    {
        using var s = new LuaTestState(LuaProfile.Original);
        var r = s.Run("x = 1\ndofile('[data]\\\\scripts\\\\tools.lua')\nx = 2", "files.lua");
        Assert.False(r.Ok);
        Assert.StartsWith("files.lua:2:", r.Error);
        Assert.Equal(1.0, s.State.GetGlobal("x"));
        Assert.Contains(s.Log, l => l.Contains("dofile([data]\\scripts\\tools.lua) refused") && l.Contains("files.lua:2"));
        Assert.Equal("nil cannot read x.lua", s.Eval("local f, e = loadfile('x.lua') return tostring(f) .. ' ' .. e"));
        Assert.False(s.Run("require('mod')").Ok);
    }

    [Fact]
    public void LoadstringConvertsLua50Source()
    {
        using var s = new LuaTestState(LuaProfile.Original);
        // 5.0's generic for over a table, through the converter
        Assert.Equal(6.0, s.Eval("local f = loadstring('local s = 0 for k, v in t do s = s + v end return s') t = {1, 2, 3} return f()"));
        Assert.Equal("nil", s.Eval("local f, e = loadstring('x = = 1', 'bad') return tostring(f)"));
        Assert.Equal(true, s.Eval("local f, e = loadstring('x = = 1', 'bad') return string == nil and e ~= nil"));
        // bytecode dumps are never loaded
        using var r = new LuaTestState(LuaProfile.Remake1);
        Assert.Equal("nil", r.Eval("local f, e = load('MoonSharp_dump_b64::AAAA') return tostring(f)"));
        Assert.False(r.Run("MoonSharp_dump_b64::AAAA").Ok);
    }

    [Fact]
    public void MemoryFiguresAreConstants()
    {
        using var s = new LuaTestState(LuaProfile.Original);
        Assert.Equal("100 200 0", s.Eval("local a, b = gcinfo() return a .. ' ' .. b .. ' ' .. select('#', collectgarbage())"));
        using var r = new LuaTestState(LuaProfile.Remake1);
        Assert.Equal(100.0, r.Eval("return collectgarbage('count')"));
    }

    [Fact]
    public void PrintGoesToTheLogWithChunkAndLine()
    {
        using var s = new LuaTestState(LuaProfile.Original);
        s.Eval("local t = setmetatable({}, {__tostring = function() return 'T' end})\r\nprint('a', 1.5, nil, true, t)", "maps/C01.lua");
        Assert.Contains("Lua print maps/C01.lua:2: a\t1.5\tnil\ttrue\tT", s.Log);
    }

    [Fact]
    public void TostringNumbersObjectsPerState()
    {
        using var a = new LuaTestState();
        using var b = new LuaTestState();
        const string code = "local t, u = {}, {} local f = function() end return tostring(u) .. ' ' .. tostring(f) .. ' ' .. tostring(t) .. ' ' .. tostring(u) .. ' ' .. tostring(print)";
        // numbered at the first tostring, per state, in the order of the calls; kept for the object's life
        Assert.Equal("table: 00000001 function: 00000002 table: 00000003 table: 00000001 function: 00000004", a.Eval(code));
        Assert.Equal("table: 00000001 function: 00000002 table: 00000003 table: 00000001 function: 00000004", b.Eval(code));
        Assert.Equal("function: 00000004 table: 00000005", a.Eval("return tostring(print) .. ' ' .. tostring({})"));
    }

    [Fact]
    public void SetfenvGivesAFunctionItsOwnGlobals()
    {
        using var s = new LuaTestState(LuaProfile.Original);
        Assert.Equal("10 1", s.Eval("x = 1 local f = loadstring('return x') local g = loadstring('return x') setfenv(f, {x = 10}) return f() .. ' ' .. g()"));
        Assert.Equal(true, s.Eval("local f = function() return y end local e = {y = 5} setfenv(f, e) return getfenv(f) == e and f() == 5 and getfenv(0) == _G"));
        Assert.False(s.Run("setfenv(1, {})").Ok);
    }
}
