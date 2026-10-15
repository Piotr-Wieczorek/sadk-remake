using System.Reflection;
using Sadk.Engine.Lua;

namespace Sadk.Engine.Content.Properties;

/// <summary>
/// The vocabulary replay (lua.md §2.2): a match state reruns the data stage's scripts, so that the globals map scripts
/// pass (<c>woodCutter</c>, <c>SizeLarge</c>, the helper functions) exist with the same values. Its <c>properties</c> table is in
/// replay mode: every <c>*_create</c> and <c>*_createNamed</c> returns the id recorded for that call in the data stage, every
/// other function does nothing. A create call that differs from the recording stops the match: the data stage was not deterministic.
/// <para>
/// [seam] The host installs a <c>properties</c> table whose every function (<c>FunctionNames</c>) calls <c>Call</c> with its name.
/// </para>
/// </summary>
public class VocabularyReplay
{
    readonly IReadOnlyList<CreateCall> recording;
    int next;

    public VocabularyReplay(IReadOnlyList<CreateCall> recording) => this.recording = recording;

    /// <summary>
    /// The names of the original's <c>properties</c> functions (lua-surface.md §3.3).
    /// </summary>
    public static IReadOnlyList<string> FunctionNames { get; } = typeof(PropertiesLibrary)
        .GetMethods(BindingFlags.Public | BindingFlags.Instance)
        .Select(m => m.GetCustomAttribute<LuaFunctionAttribute>()?.Name)
        .OfType<string>()
        .ToArray();

    /// <summary>
    /// Every recorded create has been replayed.
    /// </summary>
    public bool IsComplete => next == recording.Count;

    public LuaResult Call(string function, LuaArgs a)
    {
        if (!function.EndsWith("_create", StringComparison.Ordinal) && !function.EndsWith("_createNamed", StringComparison.Ordinal))
            return LuaResult.None;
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

    /// <summary>
    /// Ends the replay; fewer creates than recorded also means the data stage was not deterministic.
    /// </summary>
    public void Finish()
    {
        if (!IsComplete)
            throw new LuaBindingException(
                $"vocabulary replay: {recording.Count - next} create calls of the data stage were not made, the first {recording[next].Function}(\"{recording[next].Argument}\")");
    }
}
