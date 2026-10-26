namespace Sadk.Engine.Data;

/// <summary>
/// A log that prefixes every line with the mod id (mods.md §11). Lines go to the engine's sink.
/// </summary>
[ModApi]
public sealed class ModLog
{
    public string ModId { get; }
    readonly Action<string> sink;

    public ModLog(string modId, Action<string> sink)
    {
        ModId = modId;
        this.sink = sink;
    }

    public void Info(string message) => sink($"[{ModId}] {message}");
    public void Warning(string message) => sink($"[{ModId}] warning: {message}");
    public void Error(string message) => sink($"[{ModId}] error: {message}");
}
