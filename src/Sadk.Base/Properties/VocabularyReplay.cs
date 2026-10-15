using System.Reflection;
using Sadk.Engine.Lua;

namespace Sadk.Base.Properties;

/// The vocabulary replay (lua.md §2.2): a match state reruns the data stage's scripts, so that the globals map scripts
/// pass (`woodCutter`, `SizeLarge`, the helper functions) exist with the same values. Its `properties` table is in
/// replay mode: every `*_create` returns the id recorded for that call in the data stage, every other function does
/// nothing. A create call that differs from the recording stops the match: the data stage was not deterministic.
///
/// [seam] The host installs a `properties` table whose every function (`FunctionNames`) calls `Call` with its name.
public class VocabularyReplay
{
    readonly IReadOnlyList<CreateCall> recording;
    int next;

    public VocabularyReplay(IReadOnlyList<CreateCall> recording) => this.recording = recording;

    /// The names of the original's `properties` functions (lua-surface.md §3.3).
    public static IReadOnlyList<string> FunctionNames { get; } = typeof(PropertiesLibrary)
        .GetMethods(BindingFlags.Public | BindingFlags.Instance)
        .Select(m => m.GetCustomAttribute<LuaFunctionAttribute>()?.Name)
        .OfType<string>()
        .ToArray();

    /// Every recorded create has been replayed.
    public bool IsComplete => next == recording.Count;

    public LuaResult Call(string function, LuaArgs a)
    {
        if (!function.EndsWith("_create", StringComparison.Ordinal)) return LuaResult.None;
        var argument = a.String(0);
        if (next >= recording.Count)
            throw new LuaBindingException($"vocabulary replay: {function}(\"{argument}\") was not called in the data stage");
        var expected = recording[next];
        if (expected.Function != function || expected.Argument != argument)
            throw new LuaBindingException(
                $"vocabulary replay: call {next + 1} is {function}(\"{argument}\"), the data stage made {expected.Function}(\"{expected.Argument}\")");
        next++;
        return LuaResult.Of(expected.Id);
    }

    /// Ends the replay; fewer creates than recorded also means the data stage was not deterministic.
    public void Finish()
    {
        if (!IsComplete)
            throw new LuaBindingException(
                $"vocabulary replay: {recording.Count - next} create calls of the data stage were not made, the first {recording[next].Function}(\"{recording[next].Argument}\")");
    }
}
