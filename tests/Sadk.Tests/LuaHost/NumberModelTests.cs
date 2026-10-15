using MoonSharp.Interpreter;
using Sadk.Engine.Lua;

namespace Sadk.Tests.LuaHost;

/// <summary>
/// The number model of lua.md §2.5 / §11: every arithmetic result rounded once to a 24-bit significand, as the
/// original's x87 at 24-bit precision does; <c>Double</c> for comparison.
/// </summary>
public sealed class NumberModelTests
{
    static double Pow2(int e) => Math.ScaleB(1.0, e);

    static object? Eval(string code, NumberModel numbers, params (string Name, double Value)[] globals)
    {
        using var s = new LuaTestState(numbers: numbers);
        foreach (var (name, value) in globals) s.State.SetGlobal(name, value);
        return s.Eval(code);
    }

    [Fact]
    public void QuestAmountOfC02PrintsAsTheOriginal()
    {
        // C02.lua: weissBeerAmount * 0.34 with weissBeerAmount = 60; the progress text is built with `..`
        Assert.Equal("0/20.39999961853", Eval("local amount = 60 * 0.34 return 0 .. '/' .. amount", NumberModel.Single24));
        Assert.Equal("0/20.4", Eval("local amount = 60 * 0.34 return 0 .. '/' .. amount", NumberModel.Double));
        Assert.Equal((double)(float)20.4, Eval("return 60 * 0.34", NumberModel.Single24));
        // the other four hidden amounts of lua.md §2.5: the integer thresholds stay
        Assert.Equal("40.200000762939", Eval("return tostring(60 * 0.67)", NumberModel.Single24));
    }

    [Fact]
    public void ResultsAreFloatValuesStoredAsDoubles()
    {
        Assert.Equal((double)(1f / 3f), Eval("return 1 / 3", NumberModel.Single24));
        Assert.Equal(1.0 / 3.0, Eval("return 1 / 3", NumberModel.Double));
        Assert.Equal("0.33333334326744", Eval("return tostring(1 / 3)", NumberModel.Single24));
        Assert.Equal("0.33333333333333", Eval("return tostring(1 / 3)", NumberModel.Double));
        // integers are exact up to 2^24 only
        Assert.Equal(16777216.0, Eval("return 16777216 + 1", NumberModel.Single24));
        Assert.Equal(16777217.0, Eval("return 16777216 + 1", NumberModel.Double));
        // ... but the exponent is the double's: no float overflow, 1e300 only loses its low significand bits
        Assert.Equal(LuaArithmetic.Round24(1e300, 0), Eval("return 1e300 * 1", NumberModel.Single24));
        Assert.Equal("9.9999998003712e+299", Eval("return tostring(1e300 * 1)", NumberModel.Single24));
    }

    [Fact]
    public void LiteralsAndUnaryMinusAreNotRounded()
    {
        Assert.Equal(0.1, Eval("return 0.1", NumberModel.Single24));
        Assert.Equal(-0.1, Eval("return -a", NumberModel.Single24, ("a", 0.1)));
        Assert.Equal((double)0.1f, Eval("return a * 1", NumberModel.Single24, ("a", 0.1)));
    }

    /// <summary>
    /// Round24 on hand-made midpoints: the error sign decides, a true tie goes to even.
    /// </summary>
    [Fact]
    public void Round24BreaksTiesWithTheErrorSign()
    {
        double mid = 1 + Pow2(-24);           // between 1 (even) and 1 + 2^-23 (odd)
        Assert.Equal(1.0, LuaArithmetic.Round24(mid, 0));
        Assert.Equal(1 + Pow2(-23), LuaArithmetic.Round24(mid, +1));
        Assert.Equal(1.0, LuaArithmetic.Round24(mid, -1));
        double mid2 = 1 + 3 * Pow2(-24);      // between 1 + 2^-23 (odd) and 1 + 2^-22 (even)
        Assert.Equal(1 + Pow2(-22), LuaArithmetic.Round24(mid2, 0));
        Assert.Equal(1 + Pow2(-23), LuaArithmetic.Round24(mid2, -1));
        // negative: the error is relative to the value; −1 here lies beyond the midpoint in magnitude
        Assert.Equal(-(1 + Pow2(-23)), LuaArithmetic.Round24(-mid, -1));
        Assert.Equal(-1.0, LuaArithmetic.Round24(-mid, +1));
        // not on a midpoint: plain nearest; the carry crosses into the next binade
        Assert.Equal(2.0, LuaArithmetic.Round24(2 - Pow2(-30), 0));
        Assert.Equal(double.PositiveInfinity, LuaArithmetic.Round24(double.MaxValue, 0));
        // zero, subnormals, infinities and NaN pass
        Assert.Equal(double.Epsilon, LuaArithmetic.Round24(double.Epsilon, 1));
        Assert.True(double.IsNaN(LuaArithmetic.Round24(double.NaN, 0)));
    }

    /// <summary>
    /// Operations whose double result lies exactly on a float midpoint while the exact result does not: rounding
    /// the double to float (C#'s <c>(float)(a op b)</c>) is wrong there, the x87 at 24 bits is not.
    /// </summary>
    [Fact]
    public void EachOperationRoundsTheExactResultOnce()
    {
        // + : 1 + 2^-24 + 2^-60 is just above the midpoint → up
        double a = 1 + Pow2(-24), b = Pow2(-60);
        Assert.Equal(1 + Pow2(-24), a + b);                              // the double result is the midpoint
        Assert.Equal(1.0, (double)(float)(a + b));                       // double rounding: down to even
        Assert.Equal(1 + Pow2(-23), Eval("return a + b", NumberModel.Single24, ("a", a), ("b", b)));

        // − : 1 + 3·2^-24 − 2^-60 is just below the midpoint → down, where to-even would go up
        double c = 1 + 3 * Pow2(-24);
        Assert.Equal(1 + Pow2(-22), (double)(float)(c - b));
        Assert.Equal(1 + Pow2(-23), Eval("return c - b", NumberModel.Single24, ("c", c), ("b", b)));

        // * : (1 + 2^-24 − 2^-30)(1 + 2^-30) = 1 + 2^-24 + 2^-54 − 2^-60 → up
        double m1 = 1 + Pow2(-24) - Pow2(-30), m2 = 1 + Pow2(-30);
        Assert.Equal(1 + Pow2(-24), m1 * m2);
        Assert.Equal(1.0, (double)(float)(m1 * m2));
        Assert.Equal(1 + Pow2(-23), Eval("return x * y", NumberModel.Single24, ("x", m1), ("y", m2)));
        Assert.Equal(m1 * m2, Eval("return x * y", NumberModel.Double, ("x", m1), ("y", m2)));

        // / : (1 + 3·2^-24 + 2^-32) / (1 + 2^-32) = 1 + 3·2^-24 − 3·2^-56 / (1 + 2^-32) → down
        double n = 1 + 3 * Pow2(-24) + Pow2(-32), d = 1 + Pow2(-32);
        Assert.Equal(1 + 3 * Pow2(-24), n / d);
        Assert.Equal(1 + Pow2(-22), (double)(float)(n / d));
        Assert.Equal(1 + Pow2(-23), Eval("return n / d", NumberModel.Single24, ("n", n), ("d", d)));
    }

    [Fact]
    public void ModuloAndPower()
    {
        using var s = new LuaTestState(LuaProfile.Remake1);
        // the floored modulo, exact (upstream MoonSharp gave -4 for 5 % -3)
        Assert.Equal(-1.0, s.Eval("return 5 % -3"));
        Assert.Equal(1.0, s.Eval("return -5 % 3"));
        Assert.Equal(1.5, s.Eval("return 5.5 % 2"));
        Assert.Equal(-0.5, s.Eval("return 5.5 % -2"));
        Assert.Equal((double)0.1f, s.Eval("return 0.1 % 1"));
        Assert.Equal(1024.0, s.Eval("return 2 ^ 10"));
        Assert.Equal((double)MathF.Sqrt(2), s.Eval("return 2 ^ 0.5"));

        using var o = new LuaTestState(LuaProfile.Original);
        // the converter's target for `^`, and 5.0's math.mod (fmod, exact, sign of the dividend)
        Assert.Equal(1024.0, o.Eval("return __pow(2, 10)"));
        Assert.Equal((double)MathF.Sqrt(2), o.Eval("return math.pow(2, 0.5)"));
        Assert.Equal(2.0, o.Eval("return math.mod(5, -3)"));
        Assert.Equal(-2.0, o.Eval("return math.mod(-5, 3)"));
    }

    /// <summary>
    /// Lua's numeric <c>for</c> subtracts the step from the start and adds it again (5.0 and 5.2 FORPREP / FORLOOP), each
    /// under the model, and evaluates start, limit, step in this order.
    /// </summary>
    [Fact]
    public void NumericForFollowsLuaUnderTheModel()
    {
        const string loop = "local s = '' for x = 0.1, 0.35, 0.1 do s = s .. x .. ' ' end return s";
        Assert.Equal("0.10000000149012 0.20000000298023 0.30000001192093 ", Eval(loop, NumberModel.Single24));
        Assert.Equal("0.1 0.2 0.3 ", Eval(loop, NumberModel.Double));
        Assert.Equal("1 2 3 ", Eval("local s = '' for i = 1, 3 do s = s .. i .. ' ' end return s", NumberModel.Single24));
        Assert.Equal("3 2 1 ", Eval("local s = '' for i = 3, 1, -1 do s = s .. i .. ' ' end return s", NumberModel.Single24));
        Assert.Equal("", Eval("local s = '' for i = 1, 0 do s = s .. i end return s", NumberModel.Single24));
        Assert.Equal("start limit step ", Eval(
            "local s = '' local function f(n, v) s = s .. n .. ' ' return v end for i = f('start', 1), f('limit', 2), f('step', 1) do end return s",
            NumberModel.Single24));
    }

    [Fact]
    public void ScriptRandomIsTheMsvcGeneratorAndDeterministic()
    {
        var r = new ScriptRandom(1);
        Assert.Equal(new[] { 41, 18467, 6334, 26500, 19169 }, Enumerable.Range(0, 5).Select(_ => r.Next()).ToArray());

        string Draws(int seed)
        {
            using var s = new LuaTestState(seed: seed);
            return (string)s.Eval("local t = '' for i = 1, 20 do t = t .. math.random(6) .. ',' end return t .. math.random(10, 12) .. ',' .. math.random()")!;
        }
        Assert.Equal(Draws(7), Draws(7));
        Assert.NotEqual(Draws(7), Draws(8));
        // seed 1: rand() = 41 → r = 41/32767 → floor(r*6) + 1 = 1
        using var one = new LuaTestState(seed: 1);
        Assert.Equal(1.0, one.Eval("return math.random(6)"));
        Assert.Equal(LuaArithmetic.Div(18467, 32767, NumberModel.Single24), one.Eval("return math.random()"));
        Assert.False(one.Run("return math.random(0)").Ok);
        // randomseed restarts the stream
        Assert.Equal(true, one.Eval("math.randomseed(5) local a = math.random() math.randomseed(5) return a == math.random()"));
    }
}
