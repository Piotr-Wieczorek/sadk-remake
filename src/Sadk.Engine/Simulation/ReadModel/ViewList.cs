using System.Collections;
using System.Runtime.CompilerServices;

namespace Sadk.Engine.Simulation.ReadModel;

/// <summary>
/// A list a view hands out that is walked without garbage (docs/remake/sim-boundary.md §4.4): by index, by <c>foreach</c> over
/// its struct <see cref="Enumerator"/>, or as a span; walked through <see cref="IEnumerable{T}"/> (LINQ, a member typed
/// <c>IEnumerable</c>) it hands out one kept enumerator while no other walk holds it. Its owner fills it in place (a snapshot's
/// copy, a live view's cache), keeping its array, so a refill allocates only when the list grows; readers never change it.
/// <para>
/// A view member typed <c>ViewList&lt;T&gt;</c> lets a caller walk it without an enumerator object, and lets the read model copy
/// it without one; the read model's snapshots keep every collection member in one.
/// </para>
/// </summary>
[ModApi]
public sealed class ViewList<T> : IReadOnlyList<T>
{
    T[] items = Array.Empty<T>();
    int count;
    // the enumerator IEnumerable<T> hands out, kept while no walk holds it
    Boxed? spare;

    public int Count => count;

    public T this[int index]
    {
        get
        {
            if ((uint)index >= (uint)count) throw new ArgumentOutOfRangeException(nameof(index), index, $"the list holds {count}");
            return items[index];
        }
    }

    /// <summary>
    /// The elements as a span; valid until the owner refills the list.
    /// </summary>
    public ReadOnlySpan<T> AsSpan() => new(items, 0, count);

    public Enumerator GetEnumerator() => new(this);

    IEnumerator<T> IEnumerable<T>.GetEnumerator()
    {
        var kept = spare;
        if (kept is null) return new Boxed(this);
        spare = null;
        kept.Reset();
        return kept;
    }

    IEnumerator IEnumerable.GetEnumerator() => ((IEnumerable<T>)this).GetEnumerator();

    /// <summary>
    /// Empties the list and keeps its array (the owner's).
    /// </summary>
    public void Clear()
    {
        if (RuntimeHelpers.IsReferenceOrContainsReferences<T>()) Array.Clear(items, 0, count);
        count = 0;
    }

    /// <summary>
    /// Adds an element (the owner's).
    /// </summary>
    public void Add(T item)
    {
        if (count == items.Length) Array.Resize(ref items, Math.Max(4, items.Length * 2));
        items[count++] = item;
    }

    /// <summary>
    /// Refills the list with a source's elements in their order (the owner's); null empties it. A <see cref="ViewList{T}"/>, an
    /// array or an <see cref="IReadOnlyList{T}"/> is read by index, anything else walked with its enumerator.
    /// </summary>
    public void CopyFrom(IEnumerable<T>? source)
    {
        Clear();
        switch (source)
        {
            case null:
                return;
            case ViewList<T> list:
                CopyFrom(list.AsSpan());
                return;
            case T[] array:
                CopyFrom(array.AsSpan());
                return;
            case IReadOnlyList<T> list:
                Reserve(list.Count);
                for (int i = 0; i < list.Count; i++) items[count++] = list[i];
                return;
            default:
                foreach (var item in source) Add(item);
                return;
        }
    }

    /// <summary>
    /// Refills the list with a span's elements (the owner's).
    /// </summary>
    public void CopyFrom(ReadOnlySpan<T> source)
    {
        Clear();
        Reserve(source.Length);
        source.CopyTo(items);
        count = source.Length;
    }

    void Reserve(int n)
    {
        if (items.Length < n) items = new T[Math.Max(n, items.Length * 2)];
    }

    /// <summary>
    /// The struct enumerator <c>foreach</c> takes: no garbage.
    /// </summary>
    public struct Enumerator
    {
        readonly ViewList<T> list;
        int index;

        internal Enumerator(ViewList<T> list)
        {
            this.list = list;
            index = -1;
        }

        public readonly T Current => list.items[index];

        public bool MoveNext() => ++index < list.count;
    }

    sealed class Boxed(ViewList<T> list) : IEnumerator<T>
    {
        int index = -1;

        public T Current => list.items[index];
        object? IEnumerator.Current => Current;
        public bool MoveNext() => ++index < list.count;
        public void Reset() => index = -1;

        // a walk that ended gives the enumerator back for the next one
        public void Dispose()
        {
            index = int.MaxValue - 1;
            list.spare = this;
        }
    }
}
