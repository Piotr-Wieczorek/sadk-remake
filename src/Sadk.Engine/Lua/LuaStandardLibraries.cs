using System.Text;
using MoonSharp.Interpreter;
using MoonSharp.Interpreter.CoreLib;
using Sadk.Formats.Lua;

namespace Sadk.Engine.Lua;

/// <summary>
/// The standard libraries of a state per profile, and the sandbox (lua.md §2.3, §2.4, §2.6).
/// </summary>
static class LuaStandardLibraries
{
    /// <summary>
    /// The KB figures <c>gcinfo</c> and <c>collectgarbage("count")</c> report: constants, since memory use differs per machine
    /// and a script could branch on it (§2.4).
    /// </summary>
    const double GcCountKb = 100, GcThresholdKb = 200;

    /// <summary>
    /// MoonSharp's modules per profile. Never <c>io</c>, <c>os</c>, <c>debug</c>, <c>bit32</c>, <c>dynamic</c>, <c>json</c>, nor MoonSharp's load
    /// methods (replaced below).
    /// </summary>
    public static CoreModules ModulesFor(LuaProfile profile)
    {
        var modules = CoreModules.Basic | CoreModules.GlobalConsts | CoreModules.TableIterators | CoreModules.Metatables
            | CoreModules.ErrorHandling | CoreModules.Math | CoreModules.Coroutine;
        if (profile == LuaProfile.Remake1) modules |= CoreModules.String | CoreModules.Table;
        return modules;
    }

    /// <summary>
    /// Compiles a chunk of source text. MoonSharp would also take its own bytecode dumps (<c>string.dump</c> output); the
    /// remake loads source only.
    /// </summary>
    public static DynValue Load(Script script, string text, Table? env, string chunkName)
    {
        if (text.StartsWith(StringModule.BASE64_DUMP_HEADER, StringComparison.Ordinal))
            throw new ScriptRuntimeException($"{chunkName}: binary chunks are not loaded");
        return script.LoadString(text, env, chunkName);
    }

    public static void Install(LuaState state)
    {
        var script = state.Script;
        var g = script.Globals;
        var math = g.Get("math").Table;

        // `_MOONSHARP` holds machine-dependent figures (platform, runtime); scripts must not see them. `package` is
        // MoonSharp's registry of its modules for `require`, which no state has
        g.Remove("_MOONSHARP");
        g.Remove("package");
        // a Lua function that calls a function with the VM's full call protocol (tail calls, continuations), for
        // host code calling CLR functions such as `tostring`
        state.Trampoline = script.DoString("return function(fn, ...) return fn(...) end", null, "=(host)");

        g["print"] = Callback("print", (ctx, args) => Print(state, ctx, args));
        math.Remove("random");
        math.Remove("randomseed");

        if (state.Profile == LuaProfile.Original)
            InstallOriginal(state, g, math);
        else
            InstallRemake1(state, g);
    }

    /// <summary>
    /// Lua 5.0.2 as the original opens it (LR §2.1, lua.md §2.3): base and math, with the 5.0 names MoonSharp lacks.
    /// </summary>
    static void InstallOriginal(LuaState state, Table g, Table math)
    {
        var script = state.Script;
        g["_VERSION"] = "Lua 5.0.2";

        // `^` in 5.0 calls the global `__pow`, which mathlib sets to `math.pow` (the converter's target, §3.2)
        var pow = Callback("pow", (ctx, args) =>
            DynValue.NewNumber(LuaArithmetic.Pow(CheckNumber(args, 0, "pow"), CheckNumber(args, 1, "pow"), script.Options.NumberModel)));
        math["pow"] = pow;
        g["__pow"] = pow;
        // `math.mod` = C's fmod, exact (5.2 renamed it fmod); `math.log10` is gone from MoonSharp's 5.2 math
        math["mod"] = Callback("mod", (ctx, args) => DynValue.NewNumber(CheckNumber(args, 0, "mod") % CheckNumber(args, 1, "mod")));
        math["log10"] = Callback("log10", (ctx, args) => DynValue.NewNumber(Math.Log10(CheckNumber(args, 0, "log10"))));
        math["random"] = Callback("random", (ctx, args) => Random(state, args));
        math["randomseed"] = Callback("randomseed", (ctx, args) =>
        {
            state.ScriptRandom.State = unchecked((uint)ToInt(CheckNumber(args, 0, "randomseed")));
            return DynValue.Void;
        });

        g["gcinfo"] = Callback("gcinfo", (ctx, args) =>
            DynValue.NewTuple(DynValue.NewNumber(GcCountKb), DynValue.NewNumber(GcThresholdKb)));
        // 5.0's collectgarbage([limit]) sets the threshold and returns nothing
        g["collectgarbage"] = Callback("collectgarbage", (ctx, args) => DynValue.Void);
        g["unpack"] = Callback("unpack", (ctx, args) =>
        {
            var t = CheckTable(args, 0, "unpack");
            int n = GetN(t);
            var values = new DynValue[n];
            for (int i = 0; i < n; i++) values[i] = t.Get(i + 1);
            return DynValue.NewTuple(values);
        });

        // loading source at run time: 5.0 text, so it goes through the converter first (§3.2)
        g["loadstring"] = Callback("loadstring", (ctx, args) =>
        {
            string text = CheckString(args, 0, "loadstring");
            var name = args[1];
            return LoadLua50(state, text, name.Type == DataType.String ? name.String : text);
        });
        g["load"] = Callback("load", (ctx, args) =>
        {
            var name = args[1];
            return LoadLua50(state, ReadChunk(state, args, "load"), name.Type == DataType.String ? name.String : "=(load)");
        });

        // 5.0 has them, but on C's fopen, which never reaches the game's files (LS §2.1): they log and fail
        g["dofile"] = Callback("dofile", (ctx, args) =>
            throw new ScriptRuntimeException(NoFiles(state, ctx, "dofile", args)));
        g["loadfile"] = Callback("loadfile", (ctx, args) =>
            DynValue.NewTuple(DynValue.Nil, DynValue.NewString(NoFiles(state, ctx, "loadfile", args))));
        g["require"] = Callback("require", (ctx, args) =>
            throw new ScriptRuntimeException(NoFiles(state, ctx, "require", args)));

        g["getfenv"] = Callback("getfenv", (ctx, args) => GetFenv(script, args[0]));
        g["setfenv"] = Callback("setfenv", (ctx, args) => SetFenv(args));
    }

    /// <summary>
    /// MoonSharp's 5.2 dialect without its own extensions and without bytecode; <c>table.getn</c> and <c>string.gfind</c>
    /// stay available under their 5.0 names.
    /// </summary>
    static void InstallRemake1(LuaState state, Table g)
    {
        var script = state.Script;
        var str = g.Get("string").Table;
        foreach (var name in new[] { "dump", "unicode", "startsWith", "endsWith", "contains" }) str.Remove(name);
        str["gfind"] = str.Get("gmatch");
        g.Get("table").Table["getn"] = Callback("getn", (ctx, args) => DynValue.NewNumber(GetN(CheckTable(args, 0, "getn"))));

        g["collectgarbage"] = Callback("collectgarbage", (ctx, args) =>
            DynValue.NewNumber(args[0].Type == DataType.String && args[0].String == "count" ? GcCountKb : 0));
        g["load"] = Callback("load", (ctx, args) =>
        {
            var name = args[1];
            var env = args[3];
            try
            {
                return Load(script, ReadChunk(state, args, "load"), env.Type == DataType.Table ? env.Table : null,
                    name.Type == DataType.String ? name.String : "=(load)");
            }
            catch (InterpreterException e)
            {
                return DynValue.NewTuple(DynValue.Nil, DynValue.NewString(e.DecoratedMessage ?? e.Message));
            }
        });
    }

    /// <summary>
    /// <c>print</c>: each argument through the global <c>tostring</c>, as 5.0's <c>luaB_print</c> does, tab-separated, into the
    /// log with the calling chunk and line (§2.4).
    /// </summary>
    static DynValue Print(LuaState state, ScriptExecutionContext ctx, CallbackArguments args)
    {
        var script = state.Script;
        var tostring = script.Globals.Get("tostring");
        var text = new StringBuilder();
        for (int i = 0; i < args.Count; i++)
        {
            var s = script.Call(state.Trampoline, tostring, args[i]).ToScalar();
            if (s.Type != DataType.String) throw new ScriptRuntimeException("`tostring' must return a string to `print'");
            if (i > 0) text.Append('\t');
            text.Append(s.String);
        }
        state.Log($"Lua print {Where(script, ctx)}: {text}");
        return DynValue.Void;
    }

    /// <summary>
    /// <c>math.random</c> of Lua 5.0.2 on the script stream (§2.6): <c>r = (rand() % RAND_MAX) / RAND_MAX</c>; no argument → r,
    /// <c>(u)</c> → <c>floor(r*u) + 1</c>, <c>(l, u)</c> → <c>floor(r*(u-l+1)) + l</c>; the divisions and products under the state's
    /// number model, as the original computed them at 24-bit precision.
    /// </summary>
    static DynValue Random(LuaState state, CallbackArguments args)
    {
        var model = state.Script.Options.NumberModel;
        double r = LuaArithmetic.Div(state.ScriptRandom.Next() % 32767, 32767, model);
        switch (args.Count)
        {
            case 0:
                return DynValue.NewNumber(r);
            case 1:
            {
                int u = ToInt(CheckNumber(args, 0, "random"));
                if (u < 1) throw new ScriptRuntimeException("bad argument #1 to `random' (interval is empty)");
                return DynValue.NewNumber(ToInt(Math.Floor(LuaArithmetic.Mul(r, u, model))) + 1);
            }
            case 2:
            {
                int l = ToInt(CheckNumber(args, 0, "random"));
                int u = ToInt(CheckNumber(args, 1, "random"));
                if (l > u) throw new ScriptRuntimeException("bad argument #2 to `random' (interval is empty)");
                return DynValue.NewNumber(ToInt(Math.Floor(LuaArithmetic.Mul(r, unchecked(u - l + 1), model))) + l);
            }
            default:
                throw new ScriptRuntimeException("wrong number of arguments");
        }
    }

    /// <summary>
    /// Converts and loads 5.0 source (<c>loadstring</c>, <c>load</c>): nil and the message on a conversion or compile error.
    /// </summary>
    static DynValue LoadLua50(LuaState state, string text, string chunkName)
    {
        LuaConversionResult converted;
        try
        {
            converted = Lua50Converter.Convert(text, chunkName);
        }
        catch (ArgumentException e)
        {
            return DynValue.NewTuple(DynValue.Nil, DynValue.NewString(e.Message));
        }
        if (!converted.Success)
            return DynValue.NewTuple(DynValue.Nil, DynValue.NewString(converted.Errors[0].ToString()));
        try
        {
            return Load(state.Script, Encoding.Latin1.GetString(converted.Output!), null, chunkName);
        }
        catch (InterpreterException e)
        {
            return DynValue.NewTuple(DynValue.Nil, DynValue.NewString(e.DecoratedMessage ?? e.Message));
        }
    }

    /// <summary>
    /// The chunk text of <c>load(ld, ...)</c>: a string, or the pieces a reader function returns until nil or "".
    /// </summary>
    static string ReadChunk(LuaState state, CallbackArguments args, string fn)
    {
        var ld = args[0];
        if (ld.Type == DataType.String) return ld.String;
        if (ld.Type != DataType.Function && ld.Type != DataType.ClrFunction)
            throw new ScriptRuntimeException($"bad argument #1 to `{fn}' (function expected, got {TypeName(ld)})");
        var text = new StringBuilder();
        while (true)
        {
            var piece = state.Script.Call(ld).ToScalar();
            if (piece.Type == DataType.String && piece.String.Length > 0) text.Append(piece.String);
            else if (piece.IsNil() || piece.Type == DataType.String) break;
            else throw new ScriptRuntimeException("reader function must return a string");
        }
        return text.ToString();
    }

    static string NoFiles(LuaState state, ScriptExecutionContext ctx, string fn, CallbackArguments args)
    {
        string what = args[0].Type == DataType.String ? args[0].String : TypeName(args[0]);
        state.Log($"Lua {Where(state.Script, ctx)}: {fn}({what}) refused: scripts cannot load files (lua.md §2.4)");
        return fn == "require" ? $"could not load package `{what}'" : $"cannot read {what}";
    }

    /// <summary>
    /// <c>getfenv(f)</c>: the environment of a Lua function (its <c>_ENV</c>); for a level or a CLR function the globals (5.0
    /// gives the running function's environment for a level, which is the globals unless <c>setfenv</c> changed it).
    /// </summary>
    static DynValue GetFenv(Script script, DynValue f)
    {
        if (f.Type == DataType.Function)
        {
            var closure = f.Function;
            for (int i = 0; i < closure.GetUpvaluesCount(); i++)
                if (closure.GetUpvalueName(i) == WellKnownSymbols.ENV)
                    return closure.GetUpvalue(i);
        }
        return DynValue.NewTable(script.Globals);
    }

    /// <summary>
    /// <c>setfenv(f, t)</c> on a Lua function: gives it (and the functions it creates afterwards) <c>t</c> as its globals, as
    /// 5.0 does, through its own <c>_ENV</c> cell. A stack level (5.0's <c>setfenv(1, t)</c>) is not supported: the CLR side
    /// cannot reach the calling function in MoonSharp.
    /// </summary>
    static DynValue SetFenv(CallbackArguments args)
    {
        var f = args[0];
        var t = args[1];
        if (t.Type != DataType.Table)
            throw new ScriptRuntimeException($"bad argument #2 to `setfenv' (table expected, got {TypeName(t)})");
        if (f.Type == DataType.Number)
            throw new ScriptRuntimeException("`setfenv' with a stack level is not supported");
        if (f.Type != DataType.Function)
            throw new ScriptRuntimeException("`setfenv' cannot change environment of given object");
        var closure = f.Function;
        for (int i = 0; i < closure.GetUpvaluesCount(); i++)
            if (closure.GetUpvalueName(i) == WellKnownSymbols.ENV)
                closure.DetachUpvalue(i, t);
        return f;
    }

    /// <summary>
    /// 5.0's <c>luaL_getn</c>: the field <c>n</c> when it is a number, else the count of non-nil values from index 1 on.
    /// </summary>
    static int GetN(Table t)
    {
        var n = t.Get("n").CastToNumber();
        if (n is { } d && d >= 0) return ToInt(d);
        int count = 0;
        while (!t.Get(count + 1).IsNil()) count++;
        return count;
    }

    static string Where(Script script, ScriptExecutionContext ctx)
    {
        var at = ctx.CallingLocation;
        if (at is null || at.IsClrLocation) return "[clr]";
        return $"{script.GetSourceCode(at.SourceIdx).Name}:{at.FromLine}";
    }

    static DynValue Callback(string name, Func<ScriptExecutionContext, CallbackArguments, DynValue> fn) =>
        DynValue.NewCallback(fn, name);

    /// <summary>
    /// <c>luaL_checknumber</c>: a number or a numeric string.
    /// </summary>
    static double CheckNumber(CallbackArguments args, int i, string fn) =>
        args[i].CastToNumber() ?? throw new ScriptRuntimeException($"bad argument #{i + 1} to `{fn}' (number expected, got {TypeName(args[i])})");

    static string CheckString(CallbackArguments args, int i, string fn) =>
        args[i].CastToString() ?? throw new ScriptRuntimeException($"bad argument #{i + 1} to `{fn}' (string expected, got {TypeName(args[i])})");

    static Table CheckTable(CallbackArguments args, int i, string fn) =>
        args[i].Type == DataType.Table ? args[i].Table
            : throw new ScriptRuntimeException($"bad argument #{i + 1} to `{fn}' (table expected, got {TypeName(args[i])})");

    static string TypeName(DynValue v) => v.Type == DataType.Void ? "no value" : v.Type.ToLuaTypeString();

    /// <summary>
    /// C's <c>(int)</c> of a double: truncation; out of range the x86 "integer indefinite" (LR §2.2).
    /// </summary>
    static int ToInt(double d) =>
        double.IsNaN(d) || d >= 2147483648.0 || d < -2147483648.0 ? int.MinValue : (int)Math.Truncate(d);
}
