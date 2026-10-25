namespace Core.Game.Rendering.Objects;

/// <summary>
/// What removing a key from <see cref="DenseSlots{TKey}"/> did: <c>Slot</c> was freed, and when <c>MovedFrom</c> is not -1 the
/// key of that (formerly last) slot now lives in <c>Slot</c>, so its data must be copied there.
/// </summary>
public readonly record struct SlotRemoval(int Slot, int MovedFrom);

/// <summary>
/// Dense slot allocation of a batch (docs/remake/renderer.md §4.2): every key holds one slot, slots 0 .. Count - 1 are
/// all in use, so a batch draws exactly its first <c>Count</c> instances. Removing a key moves the last key into the freed
/// slot (swap-remove); adding and removing are O(1).
/// </summary>
public sealed class DenseSlots<TKey> where TKey : notnull
{
    readonly List<TKey> keys = new();
    readonly Dictionary<TKey, int> slotOf = new();

    /// <summary>
    /// The slots in use.
    /// </summary>
    public int Count => keys.Count;

    /// <summary>
    /// The key in a slot.
    /// </summary>
    public TKey this[int slot] => keys[slot];

    /// <summary>
    /// Gives the key the next slot (the current <c>Count</c>).
    /// </summary>
    public int Add(TKey key)
    {
        if (slotOf.ContainsKey(key)) throw new ArgumentException($"{key} already holds a slot");
        slotOf[key] = keys.Count;
        keys.Add(key);
        return keys.Count - 1;
    }

    public bool TryGetSlot(TKey key, out int slot) => slotOf.TryGetValue(key, out slot);

    public bool Contains(TKey key) => slotOf.ContainsKey(key);

    /// <summary>
    /// Frees the key's slot; the last key moves into it unless the removed key was the last.
    /// </summary>
    public SlotRemoval Remove(TKey key)
    {
        if (!slotOf.Remove(key, out int slot)) throw new KeyNotFoundException($"{key} holds no slot");
        int last = keys.Count - 1;
        if (slot == last)
        {
            keys.RemoveAt(last);
            return new SlotRemoval(slot, -1);
        }
        var moved = keys[last];
        keys[slot] = moved;
        slotOf[moved] = slot;
        keys.RemoveAt(last);
        return new SlotRemoval(slot, last);
    }

    public void Clear()
    {
        keys.Clear();
        slotOf.Clear();
    }
}
