using System.Globalization;

namespace Sadk.Engine.Intents;

/// <summary>
/// A request as plain data (docs/remake/mods.md §11a): a key and named parameters with values of <c>string</c>, <c>int</c>,
/// <c>float</c> or <c>bool</c>. Nothing of a mod travels in it, so an intent may cross a mod-set reload, arrive over the network
/// or be logged. Parameter names are compared without regard to case.
/// </summary>
[ModApi]
public sealed class Intent
{
    public string Key { get; }
    public IReadOnlyDictionary<string, object> Params { get; }

    /// <summary>
    /// The mod (or <c>engine</c>) that emitted it; the bus fills it in.
    /// </summary>
    public string Emitter { get; }

    public Intent(string key, IReadOnlyDictionary<string, object>? parameters = null, string emitter = "")
    {
        Key = key;
        Params = parameters is null ? Empty
            : parameters is Dictionary<string, object> d && d.Comparer == StringComparer.OrdinalIgnoreCase ? d
            : new Dictionary<string, object>(parameters, StringComparer.OrdinalIgnoreCase);
        Emitter = emitter;
    }

    static readonly Dictionary<string, object> Empty = new(StringComparer.OrdinalIgnoreCase);

    /// <summary>
    /// <c>Intent.Of("core.lobby.world", ("frommatch", true))</c>.
    /// </summary>
    public static Intent Of(string key, params (string Name, object Value)[] parameters) =>
        new(key, parameters.ToDictionary(p => p.Name, p => p.Value, StringComparer.OrdinalIgnoreCase));

    internal Intent WithEmitter(string emitter) => emitter == Emitter ? this : new Intent(Key, Params, emitter);

    public string? String(string name) => Params.TryGetValue(name, out var v) ? Text(v) : null;
    public int Int(string name, int fallback = 0) => Params.TryGetValue(name, out var v) && v is int i ? i : fallback;
    public float Float(string name, float fallback = 0) => Params.TryGetValue(name, out var v) ? v switch { float f => f, int i => i, _ => fallback } : fallback;
    public bool Bool(string name, bool fallback = false) => Params.TryGetValue(name, out var v) && v is bool b ? b : fallback;

    internal static string Text(object? v) => v switch
    {
        null => "",
        bool b => b ? "true" : "false",
        _ => Convert.ToString(v, CultureInfo.InvariantCulture) ?? "",
    };

    /// <summary>
    /// <c>key</c> or <c>key?name=value&amp;name=value</c> (the game's <c>--emit=</c> argument); values stay text until the declaration
    /// converts them.
    /// </summary>
    public static Intent Parse(string text, string emitter = "")
    {
        var q = text.IndexOf('?');
        if (q < 0) return new Intent(text.Trim(), null, emitter);
        var ps = new Dictionary<string, object>(StringComparer.OrdinalIgnoreCase);
        foreach (var part in text[(q + 1)..].Split('&', StringSplitOptions.RemoveEmptyEntries))
        {
            var kv = part.Split('=', 2);
            ps[Uri.UnescapeDataString(kv[0])] = kv.Length > 1 ? Uri.UnescapeDataString(kv[1]) : "true";
        }
        return new Intent(text[..q].Trim(), ps, emitter);
    }

    public override string ToString() =>
        Key + (Params.Count == 0 ? "" : " { " + string.Join(", ", Params.OrderBy(p => p.Key, StringComparer.Ordinal)
            .Select(p => $"{p.Key}: {Text(p.Value)}")) + " }");
}
