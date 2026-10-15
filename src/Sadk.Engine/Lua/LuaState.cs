using MoonSharp.Interpreter;

namespace Sadk.Engine.Lua;

/// <summary>
/// The language level and standard libraries of a state (lua.md §2.3).
/// </summary>
public enum LuaProfile
{
    /// <summary>
    /// Lua 5.0 as converted (§3): base, <c>coroutine</c>, <c>math</c> with the 5.0 names (<c>math.mod</c>, the global <c>__pow</c>) and
    /// 5.0's leftovers (<c>loadstring</c>, <c>gcinfo</c>, <c>unpack</c>, <c>getfenv</c> / <c>setfenv</c>); no <c>string</c>, no <c>table</c>, as in the
    /// original, which opens only the base and math libraries (LR §2.1). The default for converted maps and the
    /// property scripts.
    /// </summary>
    Original,

    /// <summary>
    /// MoonSharp's Lua 5.2 dialect: the base libraries plus <c>string</c>, <c>table</c>; <c>math</c> without <c>random</c> /
    /// <c>randomseed</c> (scripts draw with <c>sadk.random</c>).
    /// </summary>
    Remake1,
}

/// <summary>
/// What a protected call into Lua gave (lua.md §2.7): its results as plain values, or the error, decorated with the
/// chunk name and line (<c>C02.lua:123: attempt to compare nil with number</c>), which is also in the log.
/// </summary>
public readonly record struct LuaCallResult(bool Ok, string? Error, IReadOnlyList<object?> Values)
{
    /// <summary>
    /// The first result, or null (nil) when there is none.
    /// </summary>
    public object? First => Values.Count > 0 ? Values[0] : null;

    internal static LuaCallResult Success(object?[] values) => new(true, null, values);
    internal static LuaCallResult Failure(string error) => new(false, error, Array.Empty<object?>());
}

/// <summary>
/// One Lua state of a context and profile (lua.md §2.2, §2.3) on the MoonSharp fork (<c>Sadk.Lua</c>): the data stage,
/// a match, a short-lived recording state or the UI. Every call into Lua is protected (§2.7): an error aborts the
/// running chunk or function at the failing statement, keeps what it did before, is logged with chunk name and
/// line, and is returned to the caller; the next call starts normally. Not thread-safe: one thread at a time.
/// </summary>
public sealed partial class LuaState : IDisposable
{
    [ThreadStatic] static LuaState? current;

    readonly Action<string> log;
    readonly Dictionary<string, string> installedBy = new(StringComparer.Ordinal);
    bool disposed;

    LuaState(LuaContext context, LuaProfile profile, Action<string> log, int scriptSeed, NumberModel numbers)
    {
        Context = context;
        Profile = profile;
        this.log = log;
        ScriptRandom = new ScriptRandom(scriptSeed);
        Script = new Script(LuaStandardLibraries.ModulesFor(profile));
        var options = Script.Options;
        options.NumberModel = numbers;
        options.UseLuaErrorLocations = true;     // `chunk:line: message`, Lua's own form
        options.ScriptLoader = new RefusingScriptLoader();
        options.DebugPrint = s => log(s);
        options.DebugInput = null;
        options.Stdin = options.Stdout = options.Stderr = null;
        LuaStandardLibraries.Install(this);
    }

    /// <summary>
    /// Creates a state and installs every library <c>libraries</c> lists for the context, in registration order (= load
    /// order; a later library of the same table and function name replaces the function). <c>scriptSeed</c> seeds the
    /// <c>original</c> profile's <c>math.random</c> stream (§2.6: from the game seed in a match). <c>numbers</c> selects the
    /// arithmetic: <c>Single24</c> as the original (§2.5), <c>Double</c> only for comparisons.
    /// </summary>
    public static LuaState Create(LuaContext context, LuaProfile profile, LuaLibraries? libraries, Action<string> log,
        int scriptSeed = 0, NumberModel numbers = NumberModel.Single24)
    {
        var state = new LuaState(context, profile, log, scriptSeed, numbers);
        if (libraries is not null)
            foreach (var library in libraries.For(context))
            {
                try
                {
                    library.Install(state);
                }
                catch (Exception e)
                {
                    log($"Lua library {library.Name} of {library.Owner} could not be installed ({context}): {e.Message}");
                }
            }
        return state;
    }

    public LuaContext Context { get; }

    public LuaProfile Profile { get; }

    /// <summary>
    /// The MoonSharp script behind the state, for engine code that needs more than this class offers. Code that
    /// uses it keeps the protection rules: run Lua only through <c>RunChunk</c> and <c>Call</c>.
    /// </summary>
    public Script Script { get; }

    /// <summary>
    /// The <c>original</c> profile's <c>math.random</c> stream (§2.6); kept apart from the simulation generator.
    /// </summary>
    public ScriptRandom ScriptRandom { get; }

    /// <summary>
    /// Errors raised in this state so far (for the debug overlay, §2.7).
    /// </summary>
    public int ErrorCount { get; private set; }

    /// <summary>
    /// The state whose Lua code called the binding that is running on this thread; null outside a binding call.
    /// Bindings reach it through <c>LuaLibrary.State</c>.
    /// </summary>
    public static LuaState? Current
    {
        get => current;
        internal set => current = value;
    }

    /// <summary>
    /// Runs a chunk given as the bytes of a (converted) script file, one byte per character (Latin-1, lua.md §3.2).
    /// </summary>
    public LuaCallResult RunChunk(ReadOnlySpan<byte> latin1, string chunkName) =>
        RunChunk(System.Text.Encoding.Latin1.GetString(latin1), chunkName);

    /// <summary>
    /// Compiles and runs a chunk; its return values are the results. A compile error runs nothing (§2.7: every
    /// function the chunk would have defined stays undefined).
    /// The environment chunks run in, when not the globals: the data stage's empty proxy of the globals whose
    /// <c>__newindex</c> sees every assignment (base's key naming, lua.md §3.3). Every chunk run through the state uses it.
    /// </summary>
    public Table? ChunkEnvironment { get; set; }

    /// <summary>
    /// The mod whose code runs now (the data stage sets it before each mod's step), for bindings that record who
    /// defined what.
    /// </summary>
    public string? Owner { get; set; }

    public LuaCallResult RunChunk(string text, string chunkName)
    {
        ThrowIfDisposed();
        DynValue function;
        try
        {
            function = LuaStandardLibraries.Load(Script, text, ChunkEnvironment, chunkName);
        }
        catch (InterpreterException e)
        {
            return Fail(chunkName, e.DecoratedMessage ?? e.Message);
        }
        return Protected(chunkName, () => Script.Call(function));
    }

    /// <summary>
    /// Calls the global function <c>name</c> with plain arguments (<c>double</c> / <c>int</c>, <c>string</c>, <c>bool</c>, null, tables and
    /// opaque values from this state), as the original's <c>CallGlobal</c> does (LR §3.4): a missing function is an
    /// error ("attempt to call a nil value"); test with <c>HasFunction</c> first where a callback is optional.
    /// </summary>
    public LuaCallResult Call(string name, params object?[] args)
    {
        ThrowIfDisposed();
        var function = Script.Globals.Get(name);
        if (function.Type != DataType.Function && function.Type != DataType.ClrFunction)
            return Fail(name + "()", $"attempt to call a {function.Type.ToLuaTypeString()} value (global '{name}')");
        DynValue[] dyn;
        try
        {
            dyn = args.Select(a => LuaValues.ToDyn(a, Script)).ToArray();
        }
        catch (ArgumentException e)
        {
            return Fail(name + "()", e.Message);
        }
        if (function.Type == DataType.ClrFunction)
            return Protected(name + "()", () => Script.Call(Trampoline, dyn.Prepend(function).ToArray()));
        return Protected(name + "()", () => Script.Call(function, dyn));
    }

    /// <summary>
    /// Whether the global <c>name</c> is a function.
    /// </summary>
    public bool HasFunction(string name)
    {
        var v = Script.Globals.Get(name);
        return v.Type == DataType.Function || v.Type == DataType.ClrFunction;
    }

    /// <summary>
    /// A global as a plain value (raw: no metamethods).
    /// </summary>
    public object? GetGlobal(string name) => LuaValues.ToPlain(Script.Globals.Get(name), this);

    /// <summary>
    /// Sets a global from a plain value (raw).
    /// </summary>
    public void SetGlobal(string name, object? value) => Script.Globals.Set(name, LuaValues.ToDyn(value, Script));

    /// <summary>
    /// Installs a binding class as the global table it names (lua.md §10): every <c>[LuaFunction]</c> method becomes a
    /// function of that table; a function of the same table and name installed earlier is replaced, with a log line.
    /// </summary>
    public void Install(LuaLibrary library)
    {
        ThrowIfDisposed();
        LuaBinder.Install(this, library, installedBy);
    }

    public void Dispose() => disposed = true;

    internal void Log(string line) => log(line);

    /// <summary>
    /// <c>function(fn, ...) return fn(...) end</c>: calls a CLR function through the VM, which follows its tail calls
    /// and continuations (<c>pcall</c>, <c>tostring</c> with <c>__tostring</c>); MoonSharp's <c>Script.Call</c> would hand them back.
    /// </summary>
    internal DynValue Trampoline { get; set; } = DynValue.Nil;

    LuaCallResult Protected(string what, Func<DynValue> run)
    {
        try
        {
            return LuaCallResult.Success(LuaValues.ToPlainArray(run(), this));
        }
        catch (InterpreterException e)
        {
            return Fail(what, e.DecoratedMessage ?? e.Message);
        }
        catch (Exception e)
        {
            // not a Lua error: a fault of the host or of the interpreter; logged with its stack
            log($"Lua internal error in {what}: {e}");
            ErrorCount++;
            return LuaCallResult.Failure($"{what}: internal error: {e.Message}");
        }
    }

    LuaCallResult Fail(string what, string message)
    {
        ErrorCount++;
        log($"Lua error in {what}: {message}");
        return LuaCallResult.Failure(message);
    }

    void ThrowIfDisposed() => ObjectDisposedException.ThrowIf(disposed, this);
}

/// <summary>
/// The original's script <c>rand()</c> stream for <c>math.random</c> in the <c>original</c> profile (lua.md §2.6): the MSVC C
/// runtime's generator (<c>seed = seed * 214013 + 2531011</c>, result bits 16..30), seeded by the state's creator from
/// the game seed instead of being shared, unseeded, with audio and UI as in the original. Deterministic per state.
/// </summary>
public sealed class ScriptRandom
{
    public ScriptRandom(int seed) => State = unchecked((uint)seed);

    /// <summary>
    /// The generator's state; saved and restored with the script state if a save ever needs it.
    /// </summary>
    public uint State { get; set; }

    /// <summary>
    /// <c>rand()</c>: 0 .. 32767.
    /// </summary>
    public int Next()
    {
        State = unchecked(State * 214013u + 2531011u);
        return (int)((State >> 16) & 0x7FFF);
    }
}

/// <summary>
/// The script loader of every state: no file access (lua.md §2.4). The profiles never reach it (<c>dofile</c>,
/// <c>loadfile</c>, <c>require</c> are replaced); it guards MoonSharp's own file paths.
/// </summary>
sealed class RefusingScriptLoader : MoonSharp.Interpreter.Loaders.IScriptLoader
{
    public object LoadFile(string file, Table globalContext) =>
        throw new ScriptRuntimeException($"cannot read {file}: no file access from Lua");

    [Obsolete("kept by MoonSharp for compatibility")]
    public string ResolveFileName(string filename, Table globalContext) => filename;

    public string? ResolveModuleName(string modname, Table globalContext) => null;
}
