namespace Sadk.Engine.Mods;

/// <summary>
/// An open registry of entries by name that mods override and give back (docs/remake/mods.md §14): every registration of a
/// name stacks on the ones before it, the latest one still registered is the name's entry, and disposing a registration takes
/// exactly that one away, so the entry it covered is the name's entry again. A mod that replaces a base-game entry and is
/// unloaded thereby leaves the base game's in place, whatever order the registrations are disposed in. Thread-safe.
/// <code><![CDATA[
/// static readonly NamedRegistry<Func<Thing>> makers = new();
/// public static IDisposable Register(string name, Func<Thing> make) => makers.Register(name, make);
/// // a mod's OnLoad: ctx.Own(Things.Register("Settler", () => new MySettler()));
/// ]]></code>
/// </summary>
[ModApi]
public sealed class NamedRegistry<T>
{
    readonly Dictionary<string, List<Registration>> byName;

    sealed class Registration(NamedRegistry<T> owner, string name, T value) : IDisposable
    {
        public readonly string Name = name;
        public readonly T Value = value;

        public void Dispose() => owner.Remove(this);
    }

    /// <param name="comparer">how names compare (ordinal when none is given)</param>
    public NamedRegistry(StringComparer? comparer = null) => byName = new(comparer ?? StringComparer.Ordinal);

    /// <summary>
    /// Registers <paramref name="value"/> under <paramref name="name"/>, over any earlier registration of the name. Dispose the
    /// result to take it away again (more than once does nothing).
    /// </summary>
    public IDisposable Register(string name, T value)
    {
        var r = new Registration(this, name, value);
        lock (byName)
        {
            if (!byName.TryGetValue(name, out var stack)) byName[name] = stack = new List<Registration>();
            stack.Add(r);
        }
        return r;
    }

    void Remove(Registration r)
    {
        lock (byName)
            if (byName.TryGetValue(r.Name, out var stack) && stack.Remove(r) && stack.Count == 0) byName.Remove(r.Name);
    }

    /// <summary>
    /// The entry of a name: its latest registration still registered.
    /// </summary>
    public bool TryGet(string name, out T value)
    {
        lock (byName)
        {
            if (byName.TryGetValue(name, out var stack))
            {
                value = stack[^1].Value;
                return true;
            }
        }
        value = default!;
        return false;
    }

    /// <summary>
    /// Whether a name has an entry.
    /// </summary>
    public bool Contains(string name)
    {
        lock (byName) return byName.ContainsKey(name);
    }

    /// <summary>
    /// The registered names, in ordinal order.
    /// </summary>
    public IReadOnlyList<string> Names
    {
        get
        {
            lock (byName) return byName.Keys.OrderBy(k => k, StringComparer.Ordinal).ToList();
        }
    }

    /// <summary>
    /// Every name's entry, by name in ordinal order.
    /// </summary>
    public IReadOnlyList<(string Name, T Value)> Entries
    {
        get
        {
            lock (byName) return byName.OrderBy(p => p.Key, StringComparer.Ordinal).Select(p => (p.Key, p.Value[^1].Value)).ToList();
        }
    }
}
