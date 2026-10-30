using MoonSharp.Interpreter;

namespace Sadk.Engine.Lua;

/// <summary>
/// What a binding does to the game (lua.md §5.1): the class decides where it may be called.
/// </summary>
[ModApi]
public enum BindingClass
{
    /// <summary>
    /// The data stage: defines registry entries (<c>properties.*</c>).
    /// </summary>
    Data,
    /// <summary>
    /// Changes simulation state; inside the tick on every machine.
    /// </summary>
    Sim,
    /// <summary>
    /// Deterministic read.
    /// </summary>
    Query,
    /// <summary>
    /// Read of a cache the simulation refreshes on a phase; the staleness is behaviour.
    /// </summary>
    QueryCached,
    /// <summary>
    /// Draws from the simulation generator.
    /// </summary>
    Rng,
    /// <summary>
    /// Machine-dependent in the original, defined deterministically in the remake.
    /// </summary>
    Local,
    /// <summary>
    /// Posts player messages.
    /// </summary>
    Msg,
    /// <summary>
    /// Presentation only.
    /// </summary>
    Ui,
}

/// <summary>
/// Where a binding of a class may be installed (lua.md §10): checked for every binding when a library is registered for a
/// context and when it is installed into a state, so a library that would break the determinism of a state is a load
/// error, not a desync.
/// </summary>
public static class BindingClasses
{
    /// <summary>
    /// The states a class may be installed into (the states of lua.md §2.2):
    /// <list type="bullet">
    /// <item><see cref="BindingClass.Data"/>: the data stage only (a match state's <c>properties</c> is the vocabulary
    /// replay, which defines nothing);</item>
    /// <item><see cref="BindingClass.Sim"/>, <see cref="BindingClass.Rng"/>, <see cref="BindingClass.Msg"/>: the match
    /// state only, where they run inside the tick on every machine;</item>
    /// <item><see cref="BindingClass.Ui"/>: every state but the data stage (a match state's presentation bindings emit
    /// <c>ScriptUi</c> events, lua.md §6.1; recording states record);</item>
    /// <item><see cref="BindingClass.Query"/>, <see cref="BindingClass.QueryCached"/>, <see cref="BindingClass.Local"/>:
    /// every state (reads, defined deterministically in the remake).</item>
    /// </list>
    /// </summary>
    public static bool AllowedIn(this BindingClass c, LuaContext context) => c switch
    {
        BindingClass.Data => context == LuaContext.DataStage,
        BindingClass.Sim or BindingClass.Rng or BindingClass.Msg => context == LuaContext.Match,
        BindingClass.Ui => context != LuaContext.DataStage,
        _ => true,
    };
}

/// <summary>
/// A class whose <c>[LuaFunction]</c> methods form one global Lua table (lua.md §10).
/// </summary>
[AttributeUsage(AttributeTargets.Class, Inherited = false)]
[ModApi]
public sealed class LuaLibraryAttribute : Attribute
{
    public LuaLibraryAttribute(string table) => Table = table;
    public string Table { get; }
}

/// <summary>
/// A method callable from Lua as <c>&lt;table&gt;.&lt;name&gt;(...)</c>: <c>LuaResult Method(LuaArgs a)</c>.
/// </summary>
[AttributeUsage(AttributeTargets.Method, Inherited = false)]
[ModApi]
public sealed class LuaFunctionAttribute : Attribute
{
    public LuaFunctionAttribute(string name) => Name = name;
    public string Name { get; }
    public BindingClass Class { get; init; } = BindingClass.Query;
}

/// <summary>
/// Base of every binding class. A later library with the same table and function name replaces the function (a mod
/// fixing a binding without Harmony, lua.md §10).
/// </summary>
[ModApi]
public abstract class LuaLibrary
{
    public string TableName =>
        (GetType().GetCustomAttributes(typeof(LuaLibraryAttribute), false).FirstOrDefault() as LuaLibraryAttribute)?.Table
        ?? throw new InvalidOperationException($"{GetType().Name} has no [LuaLibrary]");

    /// <summary>
    /// The state whose script called the running binding: for bindings that call back into Lua
    /// (<c>vi_forEachBuilding</c> calls the global it is given, LR §3.6) or keep data per state. One library instance
    /// serves every state of its context, so this is only valid during a call.
    /// </summary>
    protected static LuaState State =>
        LuaState.Current ?? throw new InvalidOperationException("LuaLibrary.State outside a binding call");
}

/// <summary>
/// A Lua error raised by a binding: aborts the running callback at the failing statement, as the original's
/// errors do (lua.md §2.7), and is logged with the script's file and line.
/// </summary>
[ModApi]
public sealed class LuaBindingException : Exception
{
    public LuaBindingException(string message) : base(message) { }
}

/// <summary>
/// A table passed to a binding, read-only, in the state's iteration order.
/// </summary>
[ModApi]
public interface ILuaTable
{
    IEnumerable<(object Key, object? Value)> Pairs();
    object? Get(object key);
}

/// <summary>
/// The arguments of a binding call, converted to plain values by the host: <c>double</c>, <c>string</c> (Latin-1 decoded,
/// one byte per character), <c>bool</c>, <c>ILuaTable</c>, <c>null</c> for nil. The accessors implement the original's conventions
/// once (lua.md §5.1, lua-runtime.md §2.2): extra arguments are ignored, missing ones are nil.
/// </summary>
[ModApi]
public readonly struct LuaArgs
{
    readonly object?[] values;

    public LuaArgs(object?[] values) => this.values = values;

    public int Count => values.Length;

    public object? Raw(int i) => i < values.Length ? values[i] : null;

    public bool IsNil(int i) => Raw(i) is null;

    /// <summary>
    /// <c>Lua_ToInt</c>: a number truncated toward zero (out of range: <c>int.MinValue</c>, the x86 "integer indefinite"); a
    /// numeric string as its number; nil, booleans, tables and other strings are 0.
    /// </summary>
    public int Int(int i) => Raw(i) switch
    {
        double d => Truncate(d),
        string s when TryNumber(s, out var d) => Truncate(d),
        _ => 0,
    };

    /// <summary>
    /// <c>Lua_ToFloat</c>: the number as single precision; non-numbers 0.
    /// </summary>
    public float Float(int i) => Raw(i) switch
    {
        double d => (float)d,
        string s when TryNumber(s, out var d) => (float)d,
        _ => 0f,
    };

    /// <summary>
    /// <c>Lua_ToBool</c>: only nil and false are false; <b>0 is true</b>.
    /// </summary>
    public bool Bool(int i) => Raw(i) switch
    {
        null => false,
        bool b => b,
        _ => true,
    };

    /// <summary>
    /// A string; a number is formatted with <c>%.14g</c>. [deviation: crash]: nil is a Lua error where the original crashes.
    /// </summary>
    public string String(int i) => Raw(i) switch
    {
        string s => s,
        double d => LuaNumbers.Format(d),
        null => throw new LuaBindingException($"argument {i + 1}: string expected, got nil"),
        var other => throw new LuaBindingException($"argument {i + 1}: string expected, got {LuaTypeName(other)}"),
    };

    public ILuaTable? Table(int i) => Raw(i) as ILuaTable;

    static int Truncate(double d) => double.IsNaN(d) || d >= 2147483648.0 || d < -2147483648.0 ? int.MinValue : (int)Math.Truncate(d);

    /// <summary>
    /// <c>lua_tonumber</c> of a string: Lua 5.0's <c>luaO_str2d</c> over the MSVC <c>strtod</c>, decimal only (no <c>0x</c>).
    /// </summary>
    static bool TryNumber(string s, out double d) => LuaNumberFormat.TryParse(s, out d);

    static string LuaTypeName(object v) => v switch { bool => "boolean", ILuaTable => "table", LuaOpaque o => o.TypeName, _ => "userdata" };
}

/// <summary>
/// What a binding returns: <b>no value</b> on a failed guard (nil in an expression, so <c>x == false</c> is not satisfied),
/// never <c>false</c> or 0 (lua.md §5.1); otherwise one or more values (<c>double</c>, <c>string</c>, <c>bool</c>, <c>null</c>).
/// </summary>
[ModApi]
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

    /// <summary>
    /// Several values: positions as two integers <c>x, y</c>, and the like.
    /// </summary>
    public static LuaResult Many(params object?[] values) =>
        new(values.Select(v => v switch { int i => (object?)(double)i, float f => (double)f, _ => v }).ToArray());
}

/// <summary>
/// The original's number formatting (lua.md §2.5): <c>%.14g</c> of its C runtime, integers without a decimal point,
/// culture-invariant; the same function the Lua runtime uses for <c>tostring</c> and <c>..</c> (<c>Sadk.Lua</c>'s
/// <c>LuaNumberFormat.Format</c>: three exponent digits as MSVC writes them, <c>1e+015</c>).
/// </summary>
public static class LuaNumbers
{
    public static string Format(double d) => LuaNumberFormat.Format(d);
}
