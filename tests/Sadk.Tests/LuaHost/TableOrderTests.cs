namespace Sadk.Tests.LuaHost;

/// <summary>
/// <c>pairs</c> and <c>next</c> walk a table in insertion order (lua.md §2.1: one linked list behind all keys in <c>Table.cs</c>),
/// whatever the key types and the process's string hashing.
/// </summary>
public sealed class TableOrderTests
{
    const string Keys = "local s = '' for k, v in pairs(t) do s = s .. tostring(k) .. '=' .. tostring(v) .. ' ' end return s";

    [Fact]
    public void PairsIsInsertionOrdered()
    {
        using var s = new LuaTestState();
        Assert.Equal("z=1 3=2 a=3 1=4 true=5 2.5=6 x=7 ", s.Eval(
            "t = {} t.z = 1 t[3] = 2 t.a = 3 t[1] = 4 t[true] = 5 t[2.5] = 6 t['x'] = 7 " + Keys));
        // a constructor: positional fields and named ones in their order
        Assert.Equal("1=10 2=20 c=1 a=2 3=30 b=3 ", s.Eval("t = {10, 20, c = 1, a = 2, 30, b = 3} " + Keys));
        // reassigning keeps the position; `next` walks the same list
        Assert.Equal("z=9 3=2 a=3 1=4 true=5 2.5=6 x=7 ", s.Eval(
            "t = {} t.z = 1 t[3] = 2 t.a = 3 t[1] = 4 t[true] = 5 t[2.5] = 6 t['x'] = 7 t.z = 9 " + Keys));
        Assert.Equal("z 3 a ", s.Eval(
            "t = {} t.z = 1 t[3] = 2 t.a = 3 local s, k = '', next(t) while k ~= nil do s = s .. tostring(k) .. ' ' k = next(t, k) end return s"));
    }

    [Fact]
    public void RemovedKeysComeBackAtTheEnd()
    {
        using var s = new LuaTestState();
        // removed keys are dropped at the next insertion of a new key; re-adding one appends it
        Assert.Equal("a=1 d=4 e=5 b=6 c=7 ", s.Eval(
            "t = {} t.a = 1 t.b = 2 t.c = 3 t.d = 4 t.b = nil t.c = nil t.e = 5 t.b = 6 t.c = 7 " + Keys));
        // removal while iterating is allowed and does not disturb the walk
        Assert.Equal("a b c d ", s.Eval(
            "t = {a = 1, b = 2, c = 3, d = 4} local s = '' for k in pairs(t) do s = s .. k .. ' ' t[k] = nil end return s"));
        Assert.Equal("", s.Eval(Keys));
    }

    [Fact]
    public void OrderIsTheSameInEveryState()
    {
        const string build = "t = {} for i = 1, 200 do t['k' .. (i * 7919 % 1000)] = i end " + Keys;
        using var a = new LuaTestState();
        using var b = new LuaTestState();
        var first = (string)a.Eval(build)!;
        Assert.StartsWith("k919=1 k838=2 k757=3 ", first);
        Assert.Equal(first, b.Eval(build));
    }
}
