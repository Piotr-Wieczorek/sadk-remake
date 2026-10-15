using MoonSharp.Interpreter;
using Sadk.Engine.Lua;

namespace Sadk.Tests.LuaHost;

/// <summary>
/// A state with its log captured, for the host tests.
/// </summary>
sealed class LuaTestState : IDisposable
{
    public readonly List<string> Log = new();
    public readonly LuaState State;

    public LuaTestState(LuaProfile profile = LuaProfile.Original, NumberModel numbers = NumberModel.Single24,
        LuaContext context = LuaContext.Match, LuaLibraries? libraries = null, int seed = 0)
    {
        State = LuaState.Create(context, profile, libraries, Log.Add, seed, numbers);
    }

    /// <summary>
    /// Runs a chunk that must succeed and returns its first result.
    /// </summary>
    public object? Eval(string code, string chunk = "test.lua")
    {
        var r = State.RunChunk(code, chunk);
        Assert.True(r.Ok, r.Error);
        return r.First;
    }

    public LuaCallResult Run(string code, string chunk = "test.lua") => State.RunChunk(code, chunk);

    public void Dispose() => State.Dispose();
}
