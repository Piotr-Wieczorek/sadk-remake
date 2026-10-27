using System.Reflection;
using System.Runtime.CompilerServices;
using MoonSharp.Interpreter;

namespace Sadk.Engine.Lua;

/// <summary>
/// Installs binding classes into a state (lua.md §10): every <c>[LuaFunction]</c> method <c>LuaResult M(LuaArgs a)</c> of a
/// <c>[LuaLibrary("t")]</c> class becomes the function <c>t.name</c>, a CLR callback that converts the arguments to plain
/// values, calls the method and converts the result back.
/// </summary>
static class LuaBinder
{
    /// <summary>
    /// One bindable method of a binding class.
    /// </summary>
    sealed record Binding(string Name, BindingClass Class, MethodInfo Method);

    /// <summary>
    /// Weak in the type: a mod's binding class (core.game's <c>properties</c>) must not outlive the mod's code, and a
    /// dictionary keyed by the type would keep the mod's load context alive after unloading (mods.md §9.3).
    /// </summary>
    static readonly ConditionalWeakTable<Type, Binding[]> BindingsByType = new();

    /// <summary>
    /// The <c>[LuaFunction]</c> methods of a binding class, in declaration order; a method with a wrong signature is an
    /// error of the binding class, reported when it is first installed.
    /// </summary>
    static Binding[] BindingsOf(Type type) => BindingsByType.GetValue(type, t =>
        t.GetMethods(BindingFlags.Instance | BindingFlags.Static | BindingFlags.Public | BindingFlags.NonPublic)
            .Select(m => (Method: m, Attr: m.GetCustomAttribute<LuaFunctionAttribute>()))
            .Where(x => x.Attr is not null)
            .OrderBy(x => x.Method.MetadataToken)
            .Select(x =>
            {
                var p = x.Method.GetParameters();
                if (x.Method.ReturnType != typeof(LuaResult) || p.Length != 1 || p[0].ParameterType != typeof(LuaArgs))
                    throw new InvalidOperationException(
                        $"{t.Name}.{x.Method.Name}: a [LuaFunction] must be `LuaResult {x.Method.Name}(LuaArgs a)`");
                return new Binding(x.Attr!.Name, x.Attr.Class, x.Method);
            })
            .ToArray());

    /// <summary>
    /// Refuses a library with a binding whose class may not be installed into a state of the context
    /// (<see cref="BindingClasses.AllowedIn"/>): an <c>InvalidOperationException</c> naming the library, the binding and its
    /// class.
    /// </summary>
    public static void CheckClasses(LuaLibrary library, LuaContext context)
    {
        foreach (var binding in BindingsOf(library.GetType()))
            if (!binding.Class.AllowedIn(context))
                throw new InvalidOperationException(
                    $"the Lua library {library.GetType().Name} ({library.TableName}) has the {binding.Class} binding {library.TableName}.{binding.Name}, " +
                    $"which a {context} state may not have (lua.md §10)");
    }

    public static void Install(LuaState state, LuaLibrary library, Dictionary<string, string> installedBy)
    {
        CheckClasses(library, state.Context);
        string tableName = library.TableName;
        var globals = state.Script.Globals;
        var existing = globals.RawGet(tableName);
        Table table;
        if (existing is { Type: DataType.Table })
            table = existing.Table;
        else
        {
            if (existing is not null && !existing.IsNil())
                state.Log($"Lua: global {tableName} ({existing.Type.ToLuaTypeString()}) replaced by the library table");
            table = new Table(state.Script);
            globals[tableName] = table;
        }

        string libraryName = library.GetType().Name;
        foreach (var binding in BindingsOf(library.GetType()))
        {
            var fn = (Func<LuaArgs, LuaResult>)(binding.Method.IsStatic
                ? binding.Method.CreateDelegate(typeof(Func<LuaArgs, LuaResult>))
                : binding.Method.CreateDelegate(typeof(Func<LuaArgs, LuaResult>), library));
            string fullName = tableName + "." + binding.Name;
            if (installedBy.TryGetValue(fullName, out var previous))
                state.Log($"Lua binding {fullName} of {previous} replaced by {libraryName}");
            installedBy[fullName] = libraryName;
            table[binding.Name] = DynValue.NewCallback((ctx, args) => Invoke(state, fullName, fn, args), fullName);
        }
    }

    /// <summary>
    /// A binding call: the arguments as plain values, <c>LuaState.Current</c> set for the binding, a
    /// <c>LuaBindingException</c> turned into a Lua error at the calling statement (lua.md §2.7). Any other exception
    /// of the binding is a Lua error too, so that the script's call aborts cleanly instead of the exception leaving
    /// the interpreter half-unwound; it is logged with its stack.
    /// </summary>
    static DynValue Invoke(LuaState state, string fullName, Func<LuaArgs, LuaResult> fn, CallbackArguments args)
    {
        var values = new object?[args.Count];
        for (int i = 0; i < values.Length; i++) values[i] = LuaValues.ToPlain(args.RawGet(i, true), state);

        var previous = LuaState.Current;
        LuaState.Current = state;
        try
        {
            return LuaValues.FromResult(fn(new LuaArgs(values)), state.Script);
        }
        catch (LuaBindingException e)
        {
            throw new ScriptRuntimeException($"{fullName}: {e.Message}");
        }
        catch (InterpreterException)
        {
            throw;
        }
        catch (Exception e)
        {
            state.Log($"Lua binding {fullName} failed: {e}");
            throw new ScriptRuntimeException($"{fullName}: internal error: {e.GetType().Name}: {e.Message}");
        }
        finally
        {
            LuaState.Current = previous;
        }
    }
}
