using Sadk.Engine.Lua;
using Sadk.Engine.Registry;

namespace Sadk.Engine.Content.Properties;

/// <summary>
/// The original's <c>properties</c> table (<c>Properties_RegisterLuaLibrary</c> S 00550e40; lua-surface.md §3.3): all 243
/// bindings, of which the shipped property scripts call 224. Semantics after properties-data.md §3 and lua.md §3.3:
/// <list type="bullet">
/// <item><description><c>X_create("hex")</c> parses the id (<c>HexId</c>), creates the record with the ctor's defaults and returns the id as a
/// signed number; over an existing id a pointer table's record is replaced, an inline table's kept;</description></item>
/// <item><description>setters and adders return nothing; a record id never created is a Lua error ([deviation: crash]: the original
/// faults or creates a default record);</description></item>
/// <item><description>arguments convert as the original's <c>Lua_ToInt</c> / <c>Lua_ToFloat</c> / <c>Lua_ToBool</c> (<c>LuaArgs</c>), except the four
/// setters that read an integer and store <c>!= 0</c> (<c>bp_setSpawn</c>, <c>bp_setDepot</c>, <c>gp_enableDeposits</c>,
/// <c>gp_enableFields</c>), <c>bp_setWorkingRadius</c> and <c>sf_addEffect</c>'s threshold (float, then truncated) and the position
/// setters (integers stored as floats) (§3.1 item 4);</description></item>
/// <item><description>references are ids; -1 is "no record" (null) in scalar fields; a reference to an id not created (yet) stays
/// pending until the freeze, which fails on it.</description></item>
/// </list>
/// <para>
/// One instance serves a data-stage state: the engine installs it, attached to the mod set's <c>PropertyDatabase</c>, in
/// the data-stage state of every mod set (<c>ModSet.Properties</c>), so every mod's <c>data*.lua</c> has it.
/// </para>
/// </summary>
[LuaLibrary("properties")]
public partial class PropertiesLibrary : LuaLibrary
{
    PropertyDatabase? db;

    /// <summary>
    /// The database the bindings write; null outside a data stage.
    /// </summary>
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

    /// <summary>
    /// <c>X_createNamed(name)</c> beside every <c>X_create</c>: the same record, its id derived from the name
    /// (<see cref="PropertyDatabase.CreateNamed{T}"/>).
    /// </summary>
    LuaResult CreateNamed<T>(string function, string kind, LuaArgs a, bool replace, Action<T, RegistryEntry>? init = null)
        where T : Def, new() =>
        LuaResult.Of(Db.CreateNamed(function, kind, a.String(0), replace, init));

    /// <summary>
    /// The truncating float-to-integer conversion (<c>__ftol2_sse</c>): out of range gives <c>int.MinValue</c>.
    /// </summary>
    static int Truncate(float f) =>
        float.IsNaN(f) || f >= 2147483648f || f < -2147483648f ? int.MinValue : (int)MathF.Truncate(f);

    /// <summary>
    /// An index the original writes without a bounds check (memory past the array); a Lua error here ([deviation: crash], each
    /// caller cites its setter).
    /// </summary>
    static int Index(LuaArgs a, int argument, int count, string what)
    {
        int i = a.Int(argument);
        if ((uint)i >= (uint)count) throw new LuaBindingException($"properties: {what} {i} outside 0..{count - 1}");
        return i;
    }
}
