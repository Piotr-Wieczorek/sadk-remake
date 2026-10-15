using MoonSharp.Interpreter;
using Sadk.Engine.Content.Properties;
using Sadk.Engine.Lua;

namespace Sadk.Tests.Base;

/// <summary>
/// A test-only implementation of base's Lua seam on the MoonSharp 2.0.0 package (the runtime the converted scripts
/// are checked against, lua.md §2.1), standing in for the <c>Sadk.Lua</c> host until that exists. It installs a binding
/// library as the engine will (<c>LuaArgs</c> in, <c>LuaResult</c> out, <c>LuaBindingException</c> as a Lua error), runs every chunk
/// with an empty proxy of the globals whose <c>__newindex</c> sees every assignment, and keeps errors instead of throwing
/// them, as the original's <c>RunFile</c> does.
/// </summary>
public sealed class MoonSharpPropertyHost : IPropertyScriptHost
{
    readonly Script script = new(CoreModules.Preset_SoftSandbox);
    readonly Table env;
    Action<string, object?>? onAssigned;

    public MoonSharpPropertyHost(params LuaLibrary[] libraries)
    {
        foreach (var library in libraries) Install(library.TableName, PropertiesHarness.Functions(library));
        env = new Table(script);
        var meta = new Table(script);
        meta["__index"] = script.Globals;
        meta["__newindex"] = DynValue.NewCallback((_, args) =>
        {
            var key = args[1];
            var value = args[2];
            if (key.Type == DataType.String) Guard(() => onAssigned?.Invoke(key.String, ToObject(value)));
            script.Globals.Set(key, value);
            return DynValue.Nil;
        });
        env.MetaTable = meta;
    }

    /// <summary>
    /// Errors of the chunks run, each "file: message".
    /// </summary>
    public List<string> Errors { get; } = new();

    /// <summary>
    /// The chunks run, in order.
    /// </summary>
    public List<string> Chunks { get; } = new();

    public DynValue Global(string name) => script.Globals.Get(name);

    public void Install(string table, IReadOnlyDictionary<string, Func<LuaArgs, LuaResult>> functions)
    {
        var t = script.Globals.Get(table).Table ?? new Table(script);
        foreach (var (name, fn) in functions)
            t[name] = DynValue.NewCallback((_, args) =>
            {
                var values = new object?[args.Count];
                for (int i = 0; i < args.Count; i++) values[i] = ToObject(args[i]);
                LuaResult r = default;
                Guard(() => r = fn(new LuaArgs(values)));
                return r.Values.Length switch
                {
                    0 => DynValue.Void,
                    1 => ToDyn(r.Values[0]),
                    _ => DynValue.NewTuple(r.Values.Select(ToDyn).ToArray()),
                };
            });
        script.Globals[table] = t;
    }

    static void Guard(Action action)
    {
        try
        {
            action();
        }
        catch (LuaBindingException e)
        {
            throw new ScriptRuntimeException(e.Message);
        }
    }

    public void HookGlobalAssignments(Action<string, object?> hook) => onAssigned = hook;

    public void SetCallScript(Func<LuaArgs, LuaResult> callScript) =>
        Install("Default", new Dictionary<string, Func<LuaArgs, LuaResult>> { ["CallScript"] = callScript });

    public void RunChunk(byte[] code, string chunkName)
    {
        Chunks.Add(chunkName);
        try
        {
            script.DoString(System.Text.Encoding.Latin1.GetString(code), env, chunkName);
        }
        catch (InterpreterException e)
        {
            Errors.Add($"{chunkName}: {e.DecoratedMessage ?? e.Message}");
        }
    }

    static object? ToObject(DynValue v) => v.Type switch
    {
        DataType.Number => v.Number,
        DataType.String => v.String,
        DataType.Boolean => v.Boolean,
        DataType.Nil or DataType.Void => null,
        DataType.Table => new TableView(v.Table),
        _ => v,                                    // functions and the like: not numbers, strings or tables
    };

    static DynValue ToDyn(object? v) => v switch
    {
        null => DynValue.Nil,
        double d => DynValue.NewNumber(d),
        string s => DynValue.NewString(s),
        bool b => DynValue.NewBoolean(b),
        _ => throw new InvalidOperationException($"no Lua value for {v.GetType().Name}"),
    };

    sealed class TableView : ILuaTable
    {
        readonly Table table;

        public TableView(Table table) => this.table = table;

        public IEnumerable<(object Key, object? Value)> Pairs() =>
            table.Pairs.Select(p => (ToObject(p.Key)!, ToObject(p.Value)));

        public object? Get(object key) => ToObject(table.Get(key switch
        {
            double d => DynValue.NewNumber(d),
            string s => DynValue.NewString(s),
            _ => DynValue.Nil,
        }));
    }
}
