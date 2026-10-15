using System.Globalization;

namespace Sadk.Engine.Lua;

/// What a binding does to the game (lua.md §5.1): the class decides where it may be called.
public enum BindingClass
{
    /// The data stage: defines registry entries (`properties.*`).
    Data,
    /// Changes simulation state; inside the tick on every machine.
    Sim,
    /// Deterministic read.
    Query,
    /// Read of a cache the simulation refreshes on a phase; the staleness is behaviour.
    QueryCached,
    /// Draws from the simulation generator.
    Rng,
    /// Machine-dependent in the original, defined deterministically in the remake.
    Local,
    /// Posts player messages.
    Msg,
    /// Presentation only.
    Ui,
}

/// A class whose `[LuaFunction]` methods form one global Lua table (lua.md §10).
[AttributeUsage(AttributeTargets.Class, Inherited = false)]
public sealed class LuaLibraryAttribute : Attribute
{
    public LuaLibraryAttribute(string table) => Table = table;
    public string Table { get; }
}

/// A method callable from Lua as `<table>.<name>(...)`: `LuaResult Method(LuaArgs a)`.
[AttributeUsage(AttributeTargets.Method, Inherited = false)]
public sealed class LuaFunctionAttribute : Attribute
{
    public LuaFunctionAttribute(string name) => Name = name;
    public string Name { get; }
    public BindingClass Class { get; init; } = BindingClass.Query;
}

/// Base of every binding class. A later library with the same table and function name replaces the function (a mod
/// fixing a binding without Harmony, lua.md §10).
public abstract class LuaLibrary
{
    public string TableName =>
        (GetType().GetCustomAttributes(typeof(LuaLibraryAttribute), false).FirstOrDefault() as LuaLibraryAttribute)?.Table
        ?? throw new InvalidOperationException($"{GetType().Name} has no [LuaLibrary]");
}

/// A Lua error raised by a binding: aborts the running callback at the failing statement, as the original's
/// errors do (lua.md §2.7), and is logged with the script's file and line.
public sealed class LuaBindingException : Exception
{
    public LuaBindingException(string message) : base(message) { }
}

/// A table passed to a binding, read-only, in the state's iteration order.
public interface ILuaTable
{
    IEnumerable<(object Key, object? Value)> Pairs();
    object? Get(object key);
}

/// The arguments of a binding call, converted to plain values by the host: `double`, `string` (Latin-1 decoded,
/// one byte per character), `bool`, `ILuaTable`, `null` for nil. The accessors implement the original's conventions
/// once (lua.md §5.1, lua-runtime.md §2.2): extra arguments are ignored, missing ones are nil.
public readonly struct LuaArgs
{
    readonly object?[] values;

    public LuaArgs(object?[] values) => this.values = values;

    public int Count => values.Length;

    public object? Raw(int i) => i < values.Length ? values[i] : null;

    public bool IsNil(int i) => Raw(i) is null;

    /// `Lua_ToInt`: a number truncated toward zero (out of range: `int.MinValue`, the x86 "integer indefinite"); a
    /// numeric string as its number; nil, booleans, tables and other strings are 0.
    public int Int(int i) => Raw(i) switch
    {
        double d => Truncate(d),
        string s when TryNumber(s, out var d) => Truncate(d),
        _ => 0,
    };

    /// `Lua_ToFloat`: the number as single precision; non-numbers 0.
    public float Float(int i) => Raw(i) switch
    {
        double d => (float)d,
        string s when TryNumber(s, out var d) => (float)d,
        _ => 0f,
    };

    /// `Lua_ToBool`: only nil and false are false; **0 is true**.
    public bool Bool(int i) => Raw(i) switch
    {
        null => false,
        bool b => b,
        _ => true,
    };

    /// A string; a number is formatted with `%.14g`. Nil is a Lua error where the original crashes.
    public string String(int i) => Raw(i) switch
    {
        string s => s,
        double d => LuaNumbers.Format(d),
        null => throw new LuaBindingException($"argument {i + 1}: string expected, got nil"),
        var other => throw new LuaBindingException($"argument {i + 1}: string expected, got {LuaTypeName(other)}"),
    };

    public ILuaTable? Table(int i) => Raw(i) as ILuaTable;

    static int Truncate(double d) => double.IsNaN(d) || d >= 2147483648.0 || d < -2147483648.0 ? int.MinValue : (int)Math.Truncate(d);

    static bool TryNumber(string s, out double d)
    {
        var t = s.Trim();
        if (t.StartsWith("0x", StringComparison.OrdinalIgnoreCase))
        {
            bool ok = long.TryParse(t[2..], NumberStyles.HexNumber, CultureInfo.InvariantCulture, out long l);
            d = l;
            return ok;
        }
        return double.TryParse(t, NumberStyles.Float, CultureInfo.InvariantCulture, out d);
    }

    static string LuaTypeName(object v) => v switch { bool => "boolean", ILuaTable => "table", _ => "userdata" };
}

/// What a binding returns: **no value** on a failed guard (nil in an expression, so `x == false` is not satisfied),
/// never `false` or 0 (lua.md §5.1); otherwise one or more values (`double`, `string`, `bool`, `null`).
public readonly struct LuaResult
{
    public object?[] Values { get; }

    LuaResult(object?[] values) => Values = values;

    public static LuaResult None { get; } = new(Array.Empty<object?>());

    public static LuaResult Of(int v) => new(new object?[] { (double)v });
    public static LuaResult Of(float v) => new(new object?[] { (double)v });
    public static LuaResult Of(double v) => new(new object?[] { v });
    public static LuaResult Of(bool v) => new(new object?[] { v });
    public static LuaResult Of(string? v) => new(new object?[] { v });

    /// Several values: positions as two integers `x, y`, and the like.
    public static LuaResult Many(params object?[] values) =>
        new(values.Select(v => v switch { int i => (object?)(double)i, float f => (double)f, _ => v }).ToArray());
}

/// The original's number formatting (lua.md §2.5): `%.14g` of the C runtime, integers without a decimal point,
/// culture-invariant (MoonSharp's `CastToString` uses the current culture: a German Windows would print `20,4`).
public static class LuaNumbers
{
    public static string Format(double d)
    {
        if (double.IsNaN(d)) return d < 0 ? "-nan" : "nan";      // the C runtime's spelling; no shipped script reaches it
        if (double.IsInfinity(d)) return d > 0 ? "inf" : "-inf";
        if (d == Math.Floor(d) && Math.Abs(d) < 1e15) return ((long)d).ToString(CultureInfo.InvariantCulture);
        var s = d.ToString("G14", CultureInfo.InvariantCulture);
        int e = s.IndexOf('E');
        if (e < 0) return s;
        // C's exponent form: at least two digits, explicit sign ("1e+15", "1.5e-07")
        var mantissa = s[..e];
        var exp = int.Parse(s[(e + 1)..], CultureInfo.InvariantCulture);
        return $"{mantissa}e{(exp < 0 ? '-' : '+')}{Math.Abs(exp):00}";
    }
}
