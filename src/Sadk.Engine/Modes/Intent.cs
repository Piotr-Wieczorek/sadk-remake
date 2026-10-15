using System.Globalization;

namespace Sadk.Engine.Modes;

/// A request as plain data (docs/remake/mods.md §11a.2): a key and named parameters, values `string`, `int`,
/// `float` or `bool`. Nothing of a mod travels in it, so an intent may cross a mod-set reload, arrive over the network
/// or be logged.
public sealed class Intent
{
    public string Key { get; }
    public IReadOnlyDictionary<string, object> Params { get; }

    /// The mod (or `engine`) that emitted it.
    public string Emitter { get; }

    public Intent(string key, IReadOnlyDictionary<string, object> parameters, string emitter)
    {
        Key = key;
        Params = parameters;
        Emitter = emitter;
    }

    public string? String(string name) => Params.TryGetValue(name, out var v) ? Convert.ToString(v, CultureInfo.InvariantCulture) : null;
    public int Int(string name, int fallback = 0) => Params.TryGetValue(name, out var v) && v is int i ? i : fallback;
    public float Float(string name, float fallback = 0) => Params.TryGetValue(name, out var v) ? v switch { float f => f, int i => i, _ => fallback } : fallback;
    public bool Bool(string name, bool fallback = false) => Params.TryGetValue(name, out var v) && v is bool b ? b : fallback;

    public override string ToString() =>
        Key + (Params.Count == 0 ? "" : " { " + string.Join(", ", Params.OrderBy(p => p.Key, StringComparer.Ordinal)
            .Select(p => $"{p.Key}: {Convert.ToString(p.Value, CultureInfo.InvariantCulture)}")) + " }");
}

/// An exclusive state of the application (mods.md §11a.2): the main menu, a hosted game's room, a match, the lobby
/// world. Registered in code by a mod under the id its `modes.xml` declares.
public interface IMode
{
    /// `view` is where the mode builds its presentation: the game's root node (a Godot node) in the game; null in a
    /// headless run.
    void Enter(Intent intent, object? view);
    void Exit();
}
