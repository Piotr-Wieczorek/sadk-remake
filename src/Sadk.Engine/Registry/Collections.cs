using System.Collections;

namespace Sadk.Engine.Registry;

/// <summary>
/// A list in a definition: the original's vectors, in script order (properties-data.md §8: list order is script
/// order and breaks ties). Read-only after the freeze.
/// </summary>
[ModApi]
public class DefList<T> : Freezable, IList<T>, IReadOnlyList<T>
{
    readonly List<T> items = new();

    public DefList() { }

    public DefList(IEnumerable<T> items) => this.items.AddRange(items);

    public int Count => items.Count;

    public bool IsReadOnly => IsFrozen;

    public T this[int index]
    {
        get => items[index];
        set
        {
            ThrowIfFrozen();
            items[index] = value;
        }
    }

    public void Add(T item)
    {
        ThrowIfFrozen();
        items.Add(item);
    }

    public void Insert(int index, T item)
    {
        ThrowIfFrozen();
        items.Insert(index, item);
    }

    public bool Remove(T item)
    {
        ThrowIfFrozen();
        return items.Remove(item);
    }

    public void RemoveAt(int index)
    {
        ThrowIfFrozen();
        items.RemoveAt(index);
    }

    public void Clear()
    {
        ThrowIfFrozen();
        items.Clear();
    }

    public bool Contains(T item) => items.Contains(item);

    public int IndexOf(T item) => items.IndexOf(item);

    public void CopyTo(T[] array, int arrayIndex) => items.CopyTo(array, arrayIndex);

    public List<T>.Enumerator GetEnumerator() => items.GetEnumerator();

    IEnumerator<T> IEnumerable<T>.GetEnumerator() => items.GetEnumerator();

    IEnumerator IEnumerable.GetEnumerator() => items.GetEnumerator();
}

/// <summary>
/// A map keyed by a registry entry: the original's per-tribe maps (<c>transportPriority</c>, the position lists, ship
/// speed). Keys compare with <c>Ref.SameTarget</c>, entries keep insertion order (the original only looks these maps up by
/// key, properties-data.md §8; no hash order anywhere, architecture §7). Read-only after the freeze.
/// </summary>
[ModApi]
public class RefMap<TKey, TValue> : Freezable, IEnumerable<KeyValuePair<Ref<TKey>, TValue>> where TKey : Def
{
    readonly List<KeyValuePair<Ref<TKey>, TValue>> items = new();

    public int Count => items.Count;

    public IEnumerable<Ref<TKey>> Keys => items.Select(i => i.Key);

    public IEnumerable<TValue> Values => items.Select(i => i.Value);

    int IndexOf(Ref<TKey> key)
    {
        for (int i = 0; i < items.Count; i++)
            if (items[i].Key.SameTarget(key)) return i;
        return -1;
    }

    int IndexOf(TKey key)
    {
        for (int i = 0; i < items.Count; i++)
            if (ReferenceEquals(items[i].Key.Entry?.Definition, key)) return i;
        return -1;
    }

    /// <summary>
    /// The value for a key; a missing key throws (the original's lookups require it, properties-data.md §2.4).
    /// </summary>
    public TValue this[Ref<TKey> key]
    {
        get => IndexOf(key) is var i and >= 0 ? items[i].Value : throw new KeyNotFoundException($"no entry for {key}");
        set
        {
            ThrowIfFrozen();
            int i = IndexOf(key);
            if (i >= 0) items[i] = new(items[i].Key, value);
            else items.Add(new(key, value));
        }
    }

    /// <summary>
    /// The value for a resolved key's definition (simulation code after the freeze).
    /// </summary>
    public TValue this[TKey key] =>
        IndexOf(key) is var i and >= 0 ? items[i].Value : throw new KeyNotFoundException($"no entry for {key}");

    public bool ContainsKey(Ref<TKey> key) => IndexOf(key) >= 0;

    public bool TryGetValue(Ref<TKey> key, out TValue value)
    {
        int i = IndexOf(key);
        value = i >= 0 ? items[i].Value : default!;
        return i >= 0;
    }

    public bool TryGetValue(TKey key, out TValue value)
    {
        int i = IndexOf(key);
        value = i >= 0 ? items[i].Value : default!;
        return i >= 0;
    }

    /// <summary>
    /// The value for a key, created with <c>create</c> and stored when missing.
    /// </summary>
    public TValue GetOrAdd(Ref<TKey> key, Func<TValue> create)
    {
        int i = IndexOf(key);
        if (i >= 0) return items[i].Value;
        ThrowIfFrozen();
        var v = create();
        items.Add(new(key, v));
        return v;
    }

    public bool Remove(Ref<TKey> key)
    {
        ThrowIfFrozen();
        int i = IndexOf(key);
        if (i < 0) return false;
        items.RemoveAt(i);
        return true;
    }

    public void Clear()
    {
        ThrowIfFrozen();
        items.Clear();
    }

    public IEnumerator<KeyValuePair<Ref<TKey>, TValue>> GetEnumerator() => items.GetEnumerator();

    IEnumerator IEnumerable.GetEnumerator() => items.GetEnumerator();
}
