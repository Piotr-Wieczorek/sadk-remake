using System.Reflection;
using Sadk.Base;
using Sadk.Base.Properties;
using Sadk.Engine.Lua;
using Sadk.Engine.Registry;

namespace Sadk.Tests.Base;

/// Calls the `properties` bindings the way a Lua host would, without Lua: by their Lua names, with Lua values
/// (numbers as doubles), and with the global-assignment hook fed for `x = properties.X_create(...)`.
public sealed class PropertiesHarness
{
    readonly Dictionary<string, Func<LuaArgs, LuaResult>> functions;
    readonly Dictionary<string, object?> globals = new(StringComparer.Ordinal);

    public PropertiesHarness()
    {
        BaseKinds.Register(Registry, "base");
        Db = new PropertyDatabase(Registry, "base");
        Library.Attach(Db);
        functions = Functions(Library);
    }

    public Sadk.Engine.Registry.Registry Registry { get; } = new();
    public PropertiesLibrary Library { get; } = new();
    public PropertyDatabase Db { get; }

    public static Dictionary<string, Func<LuaArgs, LuaResult>> Functions(LuaLibrary library) =>
        library.GetType().GetMethods(BindingFlags.Public | BindingFlags.Instance)
            .Where(m => m.GetCustomAttribute<LuaFunctionAttribute>() is not null)
            .ToDictionary(m => m.GetCustomAttribute<LuaFunctionAttribute>()!.Name,
                m => (Func<LuaArgs, LuaResult>)Delegate.CreateDelegate(typeof(Func<LuaArgs, LuaResult>), library, m));

    /// A Lua value: ints and floats become doubles, `Global` names are looked up.
    object? Lua(object? v) => v switch
    {
        int i => (double)i,
        float f => (double)f,
        Global g => globals.TryGetValue(g.Name, out var x) ? x : null,
        _ => v,
    };

    public sealed record Global(string Name);

    public static Global G(string name) => new(name);

    public object?[] Call(string function, params object?[] args) =>
        functions[function](new LuaArgs(args.Select(Lua).ToArray())).Values;

    /// `name = value` in the script.
    public void Assign(string name, object? value)
    {
        value = Lua(value);
        globals[name] = value;
        Db.OnGlobalAssigned(name, value);
    }

    /// `name = properties.<function>("<hex>")`; returns the id.
    public int Create(string name, string function, string hex)
    {
        var r = Call(function, hex);
        Assign(name, r[0]);
        return (int)(double)r[0]!;
    }

    public T Get<T>(string kind, string key) where T : Def => Registry.Get<T>(kind, key);
}
