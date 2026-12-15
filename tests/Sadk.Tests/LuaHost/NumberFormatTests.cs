using System.Globalization;
using MoonSharp.Interpreter;
using Sadk.Engine.Lua;

namespace Sadk.Tests.LuaHost;

/// <summary>
/// Number ↔ string as the original's Lua on the MSVC runtime (lua.md §2.5): <c>%.14g</c>, Lua 5.0's <c>str2d</c>, no culture.
/// </summary>
public sealed class NumberFormatTests
{
    [Theory]
    [InlineData(3.0, "3")]
    [InlineData(-12.0, "-12")]
    [InlineData(20.4, "20.4")]
    [InlineData(1.0 / 3.0, "0.33333333333333")]
    [InlineData(99999999999999.0, "99999999999999")]
    [InlineData(1e14, "1e+014")]
    [InlineData(1e15, "1e+015")]
    [InlineData(123456789012345678.0, "1.2345678901235e+017")]
    [InlineData(0.0001, "0.0001")]
    [InlineData(0.00001, "1e-005")]
    [InlineData(1.5e-7, "1.5e-007")]
    [InlineData(1e-300, "1e-300")]
    [InlineData(0.0, "0")]
    [InlineData(-0.0, "-0")]
    [InlineData(double.PositiveInfinity, "1.#INF")]
    [InlineData(double.NegativeInfinity, "-1.#INF")]
    public void FormatsAsPercent14g(double value, string expected)
    {
        Assert.Equal(expected, LuaNumberFormat.Format(value));
        Assert.Equal(expected, LuaNumbers.Format(value));
    }

    [Fact]
    public void NaNsAreSpelledAsTheMsvcRuntime()
    {
        double zero = 0;
        Assert.Equal("-1.#IND", LuaNumberFormat.Format(zero / zero));       // the x86 default NaN has the sign set
        Assert.Equal("1.#QNAN", LuaNumberFormat.Format(BitConverter.Int64BitsToDouble(0x7FF8000000000000)));
    }

    [Theory]
    [InlineData("12", 12.0)]
    [InlineData("  12  ", 12.0)]
    [InlineData("\t-1.5e3\n", -1500.0)]
    [InlineData(".5", 0.5)]
    [InlineData("5.", 5.0)]
    [InlineData("+7", 7.0)]
    [InlineData("1E2", 100.0)]
    public void ParsesAsLua50(string text, double expected)
    {
        Assert.True(LuaNumberFormat.TryParse(text, out var d));
        Assert.Equal(expected, d);
    }

    [Theory]
    [InlineData("")]
    [InlineData(" ")]
    [InlineData(".")]
    [InlineData("1,5")]
    [InlineData("1,000")]
    [InlineData("0x10")]
    [InlineData("1e")]
    [InlineData("1e+")]
    [InlineData("inf")]
    [InlineData("NaN")]
    [InlineData("Infinity")]
    [InlineData("(5)")]
    [InlineData("12abc")]
    public void RejectsWhatLua50Rejects(string text) => Assert.False(LuaNumberFormat.TryParse(text, out _));

    /// <summary>
    /// tostring, <c>..</c> (MoonSharp's CastToString, culture-dependent upstream), coercions and string order under a
    /// German culture, which writes a decimal comma and sorts letters case-insensitively.
    /// </summary>
    [Fact]
    public void NoConversionDependsOnTheCulture()
    {
        var culture = CultureInfo.CurrentCulture;
        try
        {
            CultureInfo.CurrentCulture = CultureInfo.CurrentUICulture = new CultureInfo("de-DE");
            Assert.Equal("20,4", 20.4.ToString(CultureInfo.CurrentCulture));     // the trap

            using var s = new LuaTestState(numbers: NumberModel.Double);
            Assert.Equal("20.4|2.5|1e+015|11|nil|2.5", s.Eval(
                "return tostring(20.4) .. '|' .. 2.5 .. '|' .. 1e15 .. '|' .. ('10' + 1) .. '|' .. tostring(tonumber('2,5')) .. '|' .. tonumber('2.5')"));
            // strings compare by bytes ('B' < 'a'), not by the culture's collation
            Assert.Equal(true, s.Eval("return 'B' < 'a'"));
            using var r = new LuaTestState(LuaProfile.Remake1);
            Assert.Equal("I-i", r.Eval("return string.upper('i') .. '-' .. string.lower('I')"));
            Assert.Equal("1.50", r.Eval("return string.format('%.2f', 1.5)"));
            // the unsigned formats print a negative number as its 64-bit two's complement, not 0
            Assert.Equal("ff|ffffffffffffffff|FFFFFFFFFFFFFFFE|1777777777777777777777|18446744073709551615", r.Eval(
                "return string.format('%x|%x|%X|%o|%u', 255, -1, -2, -1, -1)"));
            Assert.Equal("B,a,b", r.Eval("local t = {'b', 'a', 'B'} table.sort(t) return table.concat(t, ',')"));
        }
        finally
        {
            CultureInfo.CurrentCulture = CultureInfo.CurrentUICulture = culture;
        }
    }
}
