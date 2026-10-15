using MoonSharp.Interpreter;

namespace Sadk.Engine.Lua;

/// <summary>
/// A Lua value without a plain C# form: a function, a coroutine or a userdata. Bindings receive it in <c>LuaArgs</c> and
/// may hand it back (<c>LuaResult</c>, <c>LuaState.SetGlobal</c>); it is only valid in the state it came from.
/// </summary>
public sealed class LuaOpaque
{
    internal LuaOpaque(DynValue value) => Value = value;

    internal DynValue Value { get; }

    /// <summary>
    /// Lua's type name: <c>function</c>, <c>thread</c> or <c>userdata</c>.
    /// </summary>
    public string TypeName => Value.Type.ToLuaTypeString();

    public override string ToString() => Value.ToPrintString();
}

/// <summary>
/// A Lua table seen from C#: raw reads (no metamethods), iteration in the table's insertion order (lua.md §2.1).
/// </summary>
sealed class LuaTableView : ILuaTable
{
    readonly LuaState state;

    public LuaTableView(Table table, LuaState state)
    {
        Table = table;
        this.state = state;
    }

    public Table Table { get; }

    public IEnumerable<(object Key, object? Value)> Pairs()
    {
        foreach (var pair in Table.Pairs)
        {
            if (pair.Value.IsNil()) continue;     // a removed key whose entry is not collected yet
            yield return (LuaValues.ToPlain(pair.Key, state)!, LuaValues.ToPlain(pair.Value, state));
        }
    }

    public object? Get(object key) => LuaValues.ToPlain(Table.Get(LuaValues.ToDyn(key, state.Script)), state);

    public override bool Equals(object? obj) => obj is LuaTableView v && ReferenceEquals(v.Table, Table);
    public override int GetHashCode() => Table.GetHashCode();
}

/// <summary>
/// The conversions between MoonSharp's values and the plain values of the binding surface (<c>LuaArgs</c>, <c>LuaResult</c>;
/// lua.md §10): <c>double</c>, <c>string</c>, <c>bool</c>, <c>ILuaTable</c>, <c>LuaOpaque</c>, <c>null</c> for nil.
/// Conversions between MoonSharp values and the plain values bindings see (<c>LuaArgs</c>, <c>LuaResult</c>); public for
/// adapters that build Lua tables by hand.
/// </summary>
public static class LuaValues
{
    public static object? ToPlain(DynValue? v, LuaState state)
    {
        if (v is null) return null;
        switch (v.Type)
        {
            case DataType.Nil:
            case DataType.Void:
                return null;
            case DataType.Boolean:
                return v.Boolean;
            case DataType.Number:
                return v.Number;
            case DataType.String:
                return v.String;
            case DataType.Table:
                return new LuaTableView(v.Table, state);
            case DataType.Tuple:
                return v.Tuple.Length > 0 ? ToPlain(v.Tuple[0], state) : null;
            default:
                return new LuaOpaque(v);
        }
    }

    public static object?[] ToPlainArray(DynValue v, LuaState state)
    {
        if (v.Type == DataType.Void) return Array.Empty<object?>();
        if (v.Type != DataType.Tuple) return new[] { ToPlain(v, state) };
        var values = new object?[v.Tuple.Length];
        for (int i = 0; i < values.Length; i++) values[i] = ToPlain(v.Tuple[i], state);
        return values;
    }

    /// <summary>
    /// Plain → Lua. Numbers of any C# numeric type become Lua numbers (doubles); a list becomes an array table
    /// <c>{[1] = ..., [2] = ...}</c>.
    /// </summary>
    public static DynValue ToDyn(object? o, Script script)
    {
        switch (o)
        {
            case null:
                return DynValue.Nil;
            case bool b:
                return DynValue.NewBoolean(b);
            case double d:
                return DynValue.NewNumber(d);
            case int i:
                return DynValue.NewNumber(i);
            case float f:
                return DynValue.NewNumber(f);
            case long l:
                return DynValue.NewNumber(l);
            case uint u:
                return DynValue.NewNumber(u);
            case short s:
                return DynValue.NewNumber(s);
            case byte by:
                return DynValue.NewNumber(by);
            case string str:
                return DynValue.NewString(str);
            case LuaTableView view:
                if (!ReferenceEquals(view.Table.OwnerScript, script))
                    throw new ArgumentException("a table of another Lua state");
                return DynValue.NewTable(view.Table);
            case LuaOpaque opaque:
                return opaque.Value;
            case DynValue dyn:
                return dyn;
            case System.Collections.IList list:
                var table = new Table(script);
                for (int k = 0; k < list.Count; k++) table.Set(k + 1, ToDyn(list[k], script));
                return DynValue.NewTable(table);
            default:
                throw new ArgumentException($"no Lua value for {o.GetType().Name}");
        }
    }

    /// <summary>
    /// A binding's result: no value (<c>LuaResult.None</c>) is Lua's "nothing", which an expression reads as nil and a
    /// call's argument list does not count (lua.md §5.1).
    /// </summary>
    public static DynValue FromResult(LuaResult result, Script script)
    {
        var values = result.Values ?? Array.Empty<object?>();
        switch (values.Length)
        {
            case 0:
                return DynValue.Void;
            case 1:
                return ToDyn(values[0], script);
            default:
                var dyn = new DynValue[values.Length];
                for (int i = 0; i < dyn.Length; i++) dyn[i] = ToDyn(values[i], script);
                return DynValue.NewTuple(dyn);
        }
    }
}
