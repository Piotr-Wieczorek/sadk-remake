namespace Sadk.Engine.Simulation;

/// <summary>
/// The event types something outside the world's own handlers wants made (docs/remake/mod-api.md M5, "Moments made while
/// wanted"): the main thread's handlers (core.game's <c>MatchContext.Events</c> declares the type of every handler it keeps),
/// a record consumer, a tool or a test that reads a tick's events whole. A remake addition.
/// <para>
/// Some moments happen thousands of times a second late in a match (a good delivered, a need served): the simulation makes
/// their events only while one is wanted (<see cref="World.Wants{T}"/>: a handler of the world, <see cref="World.On{T}"/>, or an
/// interest declared here), so a base match pays nothing for them. A type is wanted with every type derived from it, as the
/// dispatcher delivers them (<see cref="EventDispatcher"/>): wanting <see cref="SimEvent"/> wants every moment. Each such
/// moment's event names this in its doc comment ("made while wanted").
/// </para>
/// <para>
/// Any thread may declare or end an interest; the simulation thread sees it from its next question on, so a part of the
/// interface that subscribes while the match runs gets the moments of the ticks after that. An interest changes no state of
/// the world: what is made only while wanted reaches no handler of the world that is not there, and events enter neither the
/// checksum nor the save.
/// </para>
/// </summary>
[ModApi(Since = "0.4")]
public sealed class EventInterest
{
    readonly object gate = new();
    // the declared types and their counts, replaced whole on every change (the simulation thread reads without a lock)
    Entry[] entries = [];
    int version;

    readonly record struct Entry(Type Type, int Count);

    /// <summary>
    /// No interest is declared.
    /// </summary>
    public bool IsEmpty => Volatile.Read(ref entries).Length == 0;

    /// <summary>
    /// A number that changes with every interest declared or ended (a reader that keeps answers keeps them while it holds).
    /// </summary>
    public int Version => Volatile.Read(ref version);

    /// <summary>
    /// The types wanted now, each once, in the order of their first declaration.
    /// </summary>
    public IReadOnlyList<Type> Types => Array.ConvertAll(Volatile.Read(ref entries), e => e.Type);

    /// <summary>
    /// Declares that the events of <typeparamref name="T"/> and of its derived types are wanted until the result is disposed.
    /// </summary>
    public IDisposable Want<T>() where T : SimEvent => Want(typeof(T));

    /// <summary>
    /// Declares that the events of <paramref name="eventType"/> (a <see cref="SimEvent"/> type) and of its derived types are
    /// wanted until the result is disposed. Declarations of one type add up; disposing twice does nothing.
    /// </summary>
    public IDisposable Want(Type eventType)
    {
        ArgumentNullException.ThrowIfNull(eventType);
        if (!typeof(SimEvent).IsAssignableFrom(eventType)) throw new ArgumentException($"{eventType} is no SimEvent", nameof(eventType));
        Change(eventType, +1);
        return new Declaration(this, eventType);
    }

    /// <summary>
    /// Whether an event of the runtime type <paramref name="type"/> is wanted: its own type or a base type of it is declared.
    /// </summary>
    public bool Wants(Type type)
    {
        foreach (var e in Volatile.Read(ref entries))
            if (e.Type.IsAssignableFrom(type)) return true;
        return false;
    }

    void Change(Type type, int delta)
    {
        lock (gate)
        {
            var old = entries;
            int i = Array.FindIndex(old, e => e.Type == type);
            Entry[] next;
            if (i < 0)
            {
                if (delta < 0) return;
                next = new Entry[old.Length + 1];
                old.CopyTo(next, 0);
                next[^1] = new Entry(type, delta);
            }
            else if (old[i].Count + delta <= 0)
            {
                next = new Entry[old.Length - 1];
                Array.Copy(old, 0, next, 0, i);
                Array.Copy(old, i + 1, next, i, old.Length - i - 1);
            }
            else
            {
                next = (Entry[])old.Clone();
                next[i] = old[i] with { Count = old[i].Count + delta };
            }
            Volatile.Write(ref entries, next);
            Interlocked.Increment(ref version);
        }
    }

    sealed class Declaration(EventInterest interest, Type type) : IDisposable
    {
        int disposed;

        public void Dispose()
        {
            if (Interlocked.Exchange(ref disposed, 1) == 0) interest.Change(type, -1);
        }
    }
}
