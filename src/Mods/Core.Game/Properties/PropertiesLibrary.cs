using Core.Game.Defs;
using Sadk.Engine.Lua;
using Sadk.Engine.Registry;

namespace Core.Game.Properties;

/// The original's `properties` table (`Properties_RegisterLuaLibrary` S 00550e40; lua-surface.md §3.3): all 243
/// bindings, of which the shipped property scripts call 224. Semantics after properties-data.md §3 and lua.md §3.3:
///
/// - `X_create("hex")` parses the id (`HexId`), creates the record with the ctor's defaults and returns the id as a
///   signed number; over an existing id a pointer table's record is replaced, an inline table's kept;
/// - setters and adders return nothing; a record id never created is a Lua error (the original faults or creates a
///   default record);
/// - arguments convert as the original's `Lua_ToInt` / `Lua_ToFloat` / `Lua_ToBool` (`LuaArgs`), except the four
///   setters that read an integer and store `!= 0` (`bp_setSpawn`, `bp_setDepot`, `gp_enableDeposits`,
///   `gp_enableFields`), `bp_setWorkingRadius` and `sf_addEffect`'s threshold (float, then truncated) and the position
///   setters (integers stored as floats) (§3.1 item 4);
/// - references are ids; -1 is "no record" (null) in scalar fields; a reference to an id not created (yet) stays
///   pending until the freeze, which fails on it.
///
/// One instance serves a data-stage state; core.game attaches its `PropertyDatabase` when its data stage starts.
[LuaLibrary("properties")]
public partial class PropertiesLibrary : LuaLibrary
{
    PropertyDatabase? db;

    /// The database the bindings write; null outside a data stage.
    public PropertyDatabase? Database => db;

    public void Attach(PropertyDatabase database) => db = database;

    public void Detach() => db = null;

    PropertyDatabase Db => db ?? throw new LuaBindingException("properties: no data stage is running");

    static LuaResult Nothing => LuaResult.None;

    T Rec<T>(string kind, LuaArgs a, int index = 0) where T : Def => Db.Record<T>(kind, a.Int(index));

    Ref<T> RefArg<T>(string kind, LuaArgs a, int index) where T : Def => Db.RefTo<T>(kind, a.Int(index));

    Ref<T>? OptRefArg<T>(string kind, LuaArgs a, int index) where T : Def => Db.RefOrNone<T>(kind, a.Int(index));

    LuaResult Create<T>(string function, string kind, LuaArgs a, bool replace, Action<T, RegistryEntry>? init = null)
        where T : Def, new() =>
        LuaResult.Of(Db.Create(function, kind, a.String(0), replace, init));

    /// The truncating float-to-integer conversion (`__ftol2_sse`): out of range gives `int.MinValue`.
    static int Truncate(float f) =>
        float.IsNaN(f) || f >= 2147483648f || f < -2147483648f ? int.MinValue : (int)MathF.Truncate(f);

    /// An index the original writes without a bounds check (memory past the array); a Lua error here.
    static int Index(LuaArgs a, int argument, int count, string what)
    {
        int i = a.Int(argument);
        if ((uint)i >= (uint)count) throw new LuaBindingException($"properties: {what} {i} outside 0..{count - 1}");
        return i;
    }
}
