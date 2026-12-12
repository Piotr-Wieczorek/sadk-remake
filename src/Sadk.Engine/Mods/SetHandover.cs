namespace Sadk.Engine.Mods;

/// <summary>
/// What goes from one mod set to the next when the game switches it on the way into a map (docs/remake/map-editor.md §6.3;
/// <see cref="MapGate.Handover"/>): a connection that must not end with the set, such as the online lobby's login. The one that closes
/// with the old set puts it in, the one that opens with the new set takes it out; what nobody takes is disposed.
/// <para>
/// Only objects of the engine's and the base game's own types go in, with their event handlers taken off: an object of a mod, or a
/// handler of its, would keep the old set's code loaded (mods.md §9.3).
/// </para>
/// </summary>
[ModApi(Since = "0.3")]
public sealed class SetHandover
{
    readonly Dictionary<string, object> kept = new(StringComparer.Ordinal);

    /// <summary>
    /// Keeps something for the next set under a key; what the key held before is disposed.
    /// </summary>
    public void Put(string key, object what)
    {
        if (kept.Remove(key, out var old) && !ReferenceEquals(old, what)) (old as IDisposable)?.Dispose();
        kept[key] = what;
    }

    /// <summary>
    /// Takes what the key holds, which is the caller's from now on; null when there is nothing of the type.
    /// </summary>
    public T? Take<T>(string key) where T : class
    {
        if (!kept.TryGetValue(key, out var what) || what is not T found) return null;
        kept.Remove(key);
        return found;
    }

    /// <summary>
    /// Disposes what nobody took: the host calls it once the new set has started.
    /// </summary>
    public void Clear()
    {
        if (kept.Count == 0) return;
        var left = kept.Values.ToList();
        kept.Clear();
        foreach (var what in left) (what as IDisposable)?.Dispose();
    }
}
