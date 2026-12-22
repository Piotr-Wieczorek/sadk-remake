using System.Runtime.CompilerServices;
using System.Runtime.InteropServices;

namespace Sadk.Engine.Simulation.ReadModel;

/// <summary>
/// Declares a change stream (docs/remake/mod-api.md §5.3; docs/remake/sim-boundary.md §4.4, "Change streams"): the values the
/// main thread keeps per entity of one kind, as a <c>readonly partial record struct</c>. The read model's generator writes
/// the struct's stream members (<see cref="IStreamValues{TSelf}"/>) and its change event, a sealed record
/// <c>&lt;Struct&gt;Changed(EntityId Entity, &lt;Struct&gt; Values)</c>; the engine's generic types do the rest: the
/// announcer on the simulation's side (<see cref="StreamAnnouncer{T}"/>, fed by the system that implements
/// <see cref="IStreamSource{T}"/>) and the main thread's store (<see cref="StreamStore{T}"/>).
/// <code><![CDATA[
/// [Stream("archery.wounds", Kind = "settler")]          // the values the main thread keeps per settler
/// public readonly partial record struct WoundsShown(int Count, bool Bleeding);
/// ]]></code>
/// The struct holds values only: numbers, enums, strings, value types of them, and types marked
/// <see cref="SharedWithFramesAttribute"/> (definitions, registry entries); the generator refuses a member that would share a
/// live object with the main thread.
/// </summary>
/// <param name="name">the stream's name, unique in the match (<c>archery.wounds</c>)</param>
[ModApi(Since = "0.4")]
[AttributeUsage(AttributeTargets.Struct, Inherited = false)]
public sealed class StreamAttribute(string name) : Attribute
{
    /// <summary>
    /// The stream's name.
    /// </summary>
    public string Name { get; } = name;

    /// <summary>
    /// The entity kind the stream follows (<see cref="EntityKind.Name"/>: <c>settler</c>, <c>building</c>, <c>ship</c>, a
    /// mod's kind): an entity's values are forgotten on both sides when an <see cref="EntityRemoved"/> of the kind names it.
    /// </summary>
    public string Kind { get; set; } = "";

    /// <summary>
    /// The change event's type name; <c>&lt;Struct&gt;Changed</c> when not given.
    /// </summary>
    public string? Event { get; set; }

    /// <summary>
    /// The change event's first parameter, the entity (<c>Entity</c> when not given).
    /// </summary>
    public string Entity { get; set; } = "Entity";

    /// <summary>
    /// The change event's second parameter, the values (<c>Values</c> when not given).
    /// </summary>
    public string Values { get; set; } = "Values";

    /// <summary>
    /// A static property or field of the struct with the values an entity has before its first change, which the store
    /// answers for an entity it holds nothing of (<c>None</c>); <c>default</c> when not given.
    /// </summary>
    public string? Start { get; set; }

    /// <summary>
    /// A new entity's first values are announced even when they equal <see cref="Start"/>: the store holds every entity the
    /// stream follows, and its consumers may wait for the first change (core.game's ships). Off by default: an entity whose
    /// values are the start's costs no event.
    /// </summary>
    public bool AnnouncesNew { get; set; }
}

/// <summary>
/// A stream's values (<see cref="StreamAttribute"/>): the members the read model's generator writes for the struct. Static, so
/// the engine's generic types (<see cref="StreamAnnouncer{T}"/>, <see cref="StreamStore{T}"/>) are compiled for the value
/// type and call them without an interface call.
/// </summary>
/// <typeparam name="TSelf">the struct</typeparam>
[ModApi(Since = "0.4")]
public interface IStreamValues<TSelf> : IEquatable<TSelf> where TSelf : struct, IStreamValues<TSelf>
{
    /// <summary>
    /// The stream's name (<see cref="StreamAttribute.Name"/>).
    /// </summary>
    static abstract string StreamName { get; }

    /// <summary>
    /// The entity kind it follows (<see cref="StreamAttribute.Kind"/>).
    /// </summary>
    static abstract EntityKind StreamKind { get; }

    /// <summary>
    /// The values before an entity's first change (<see cref="StreamAttribute.Start"/>).
    /// </summary>
    static abstract TSelf Start { get; }

    /// <summary>
    /// Whether an entity at <see cref="Start"/> needs no event: false with <see cref="StreamAttribute.AnnouncesNew"/>.
    /// </summary>
    static abstract bool HasStart { get; }

    /// <summary>
    /// The change event for <paramref name="entity"/>'s new <paramref name="values"/>.
    /// </summary>
    static abstract SimEvent Changed(EntityId entity, in TSelf values);

    /// <summary>
    /// Whether <paramref name="e"/> is the stream's change event, and what it says.
    /// </summary>
    static abstract bool TryRead(SimEvent e, out EntityId entity, out TSelf values);
}

/// <summary>
/// The system that computes a stream's values (<see cref="StreamAttribute"/>). It reads only: the values of an entity at the
/// moment the announcer asks (after the tick's systems, at the end of the world's build, after a gap's commands).
/// <code><![CDATA[
/// public sealed class WoundsSystem : SimSystem, IStreamSource<WoundsShown>
/// {
///     public bool TryValuesOf(EntityId settler, out WoundsShown values) => ...;   // false: the stream does not follow it
///     public void ListStreamed(List<EntityId> into) => ...;                      // every entity it follows, in a fixed order
/// }
/// ]]></code>
/// The world finds the source when it is built and drives its announcer: every tick it compares the values of every entity
/// <see cref="ListStreamed"/> lists with what it announced last, or, for a source that marks (<see cref="MarksChanges"/>), only
/// the entities marked since (<see cref="StreamAnnouncer{T}.Mark"/>). A source with a walk of its own announces itself
/// (<see cref="AnnouncesItself"/>: core.game's render inputs) and keeps each entity's <see cref="StreamSlot{T}"/>.
/// </summary>
/// <typeparam name="T">the stream's values</typeparam>
[ModApi(Since = "0.4")]
public interface IStreamSource<T> where T : struct, IStreamValues<T>
{
    /// <summary>
    /// The values of <paramref name="entity"/> now; false when the stream does not follow it (gone, or without what the
    /// values are made of): its start values are announced if it had others, and it is dropped.
    /// </summary>
    bool TryValuesOf(EntityId entity, out T values);

    /// <summary>
    /// Appends every entity the stream follows now, in an order every peer and every run gives alike (an entity list's order,
    /// sorted ids; never a dictionary's).
    /// </summary>
    void ListStreamed(List<EntityId> into);

    /// <summary>
    /// The source marks every entity whose values may have changed (<see cref="StreamAnnouncer{T}.Mark"/>), where it writes
    /// what they are made of; the announcer then compares only those after a tick. False (the default): every listed entity,
    /// every tick.
    /// </summary>
    bool MarksChanges => false;

    /// <summary>
    /// The source announces itself from a walk of its own (<see cref="StreamAnnouncer{T}.Announce"/> with the entity's
    /// <see cref="StreamSlot{T}"/>): the world does not drive it. core.game's settlers, buildings and ships, whose walk
    /// collects their motion with their inputs.
    /// </summary>
    bool AnnouncesItself => false;
}

/// <summary>
/// What a stream last announced for one entity (presentation bookkeeping: neither saved nor in the state hash). A
/// <c>default</c> slot is a new entity's: it holds the stream's start values, announced or not as
/// <see cref="IStreamValues{TSelf}.HasStart"/> says.
/// </summary>
/// <typeparam name="T">the stream's values</typeparam>
[ModApi(Since = "0.4")]
public struct StreamSlot<T> where T : struct, IStreamValues<T>
{
    T last;
    bool announced;

    /// <summary>
    /// Whether the store holds what <see cref="Last"/> says (an announcement, or the start values of a stream with a start).
    /// </summary>
    public readonly bool Known
    {
        [MethodImpl(MethodImplOptions.AggressiveInlining)]
        get => announced || T.HasStart;
    }

    /// <summary>
    /// The values the store holds for the entity.
    /// </summary>
    public readonly T Last
    {
        [MethodImpl(MethodImplOptions.AggressiveInlining)]
        get => announced ? last : T.Start;
    }

    /// <summary>
    /// Whether <paramref name="now"/> needs no announcement.
    /// </summary>
    [MethodImpl(MethodImplOptions.AggressiveInlining)]
    public readonly bool Holds(in T now) => announced ? last.Equals(now) : T.HasStart && T.Start.Equals(now);

    /// <summary>
    /// The values were announced.
    /// </summary>
    [MethodImpl(MethodImplOptions.AggressiveInlining)]
    public void Set(in T now)
    {
        last = now;
        announced = true;
    }
}

/// <summary>
/// One stream's announcer on the simulation's side (docs/remake/mod-api.md §5.3): it compares an entity's values with what it
/// announced last and emits the change event where they differ, which the tick record carries to the main thread (after the
/// tick's systems, not to the in-tick handlers). <see cref="World.Stream{T}"/> gives it.
/// </summary>
[ModApi(Since = "0.4")]
public abstract class StreamAnnouncer
{
    private protected StreamAnnouncer(World world) => World = world;

    /// <summary>
    /// The world it announces into.
    /// </summary>
    public World World { get; }

    /// <summary>
    /// The stream's values type.
    /// </summary>
    public abstract Type Values { get; }

    /// <summary>
    /// The system that computes the values, or null for a stream only a direct caller announces.
    /// </summary>
    public abstract object? Source { get; }

    /// <summary>
    /// The world drives it (a source that does not announce itself).
    /// </summary>
    internal abstract bool Driven { get; }

    internal abstract void Bind(object source);
    internal abstract void AnnounceMarked();
    internal abstract void AnnounceAll();
    internal abstract void CheckMarks();
}

/// <summary>
/// The announcer of the stream <typeparamref name="T"/> (<see cref="StreamAnnouncer"/>). A source the world drives keeps its
/// slots here, by id; a source that announces itself passes each entity's slot (<see cref="Announce"/>), so its walk reads no
/// dictionary.
/// </summary>
/// <typeparam name="T">the stream's values</typeparam>
[ModApi(Since = "0.4")]
public sealed class StreamAnnouncer<T> : StreamAnnouncer where T : struct, IStreamValues<T>
{
    struct Entry
    {
        public StreamSlot<T> Slot;
        public int Pass;
        public bool Marked;
    }

    IStreamSource<T>? source;
    readonly Dictionary<EntityId, Entry> entries = new();
    readonly List<EntityId> marked = new(), listed = new(), gone = new(), left = new();
    int pass;

    internal StreamAnnouncer(World world) : base(world) { }

    /// <inheritdoc/>
    public override Type Values => typeof(T);

    /// <inheritdoc/>
    public override object? Source => source;

    internal override bool Driven => source is { AnnouncesItself: false };

    internal override void Bind(object source)
    {
        if (this.source is not null && !ReferenceEquals(this.source, source))
            throw new InvalidOperationException($"the stream {T.StreamName} has two sources: {this.source.GetType().FullName} and {source.GetType().FullName}");
        this.source = (IStreamSource<T>)source;
        if (Driven && source is SimSystem system) World.On<EntityRemoved>(system, Removed);
    }

    /// <summary>
    /// The direct path: announces <paramref name="now"/> for <paramref name="entity"/> if it differs from what
    /// <paramref name="slot"/> holds, and keeps it there. True when it emitted the change event.
    /// </summary>
    [MethodImpl(MethodImplOptions.AggressiveInlining)]
    public bool Announce(EntityId entity, ref StreamSlot<T> slot, in T now)
    {
        if (slot.Holds(now)) return false;
        slot.Set(now);
        World.Emit(T.Changed(entity, now));
        return true;
    }

    /// <summary>
    /// The values of <paramref name="entity"/> may have changed: compared after the tick (a source that
    /// <see cref="IStreamSource{T}.MarksChanges"/>; for any other source a mark changes nothing).
    /// </summary>
    public void Mark(EntityId entity)
    {
        ref var e = ref CollectionsMarshal.GetValueRefOrAddDefault(entries, entity, out _);
        if (e.Marked) return;
        e.Marked = true;
        marked.Add(entity);
    }

    /// <summary>
    /// The number of entities whose last announcement it keeps (a driven source's).
    /// </summary>
    public int Count => entries.Count;

    // an entity of the stream's kind is gone: its slot is a new one's again (the store forgot it too), and the next pass asks
    // whether an entity of that id is followed (an id made again in the same tick, a settler's new profession)
    void Removed(EntityRemoved e)
    {
        if (e.Kind != T.StreamKind) return;
        ref var entry = ref CollectionsMarshal.GetValueRefOrNullRef(entries, e.Id);
        if (Unsafe.IsNullRef(ref entry)) return;
        entry.Slot = default;
        if (entry.Marked) return;
        entry.Marked = true;
        marked.Add(e.Id);
    }

    void AnnounceOne(EntityId id, ref Entry entry)
    {
        if (source!.TryValuesOf(id, out var now))
        {
            Announce(id, ref entry.Slot, now);
            return;
        }
        // no longer followed: the store's values go back to the start, and the slot goes
        if (entry.Slot.Known && !entry.Slot.Holds(T.Start)) World.Emit(T.Changed(id, T.Start));
        gone.Add(id);
    }

    void Drop()
    {
        foreach (var id in gone) entries.Remove(id);
        gone.Clear();
    }

    internal override void AnnounceMarked()
    {
        if (!source!.MarksChanges)
        {
            AnnounceAll();
            return;
        }
        for (int i = 0; i < marked.Count; i++)
        {
            ref var entry = ref CollectionsMarshal.GetValueRefOrNullRef(entries, marked[i]);
            if (Unsafe.IsNullRef(ref entry) || !entry.Marked) continue;
            entry.Marked = false;
            AnnounceOne(marked[i], ref entry);
        }
        marked.Clear();
        Drop();
    }

    internal override void AnnounceAll()
    {
        pass++;
        listed.Clear();
        source!.ListStreamed(listed);
        foreach (var id in listed)
        {
            ref var entry = ref CollectionsMarshal.GetValueRefOrAddDefault(entries, id, out _);
            entry.Pass = pass;
            entry.Marked = false;
            AnnounceOne(id, ref entry);
        }
        // an entity listed before (or marked) that is no longer listed: asked once more, in id order
        if (entries.Count != listed.Count)
        {
            left.Clear();
            foreach (var (id, entry) in entries)
                if (entry.Pass != pass) left.Add(id);
            left.Sort();
            foreach (var id in left)
            {
                ref var entry = ref CollectionsMarshal.GetValueRefOrNullRef(entries, id);
                entry.Marked = false;
                AnnounceOne(id, ref entry);
            }
        }
        marked.Clear();
        Drop();
    }

    internal override void CheckMarks()
    {
        if (!source!.MarksChanges) return;
        listed.Clear();
        source.ListStreamed(listed);
        foreach (var id in listed)
        {
            if (!source.TryValuesOf(id, out var now)) continue;
            var slot = entries.TryGetValue(id, out var entry) ? entry.Slot : default;
            if (!slot.Holds(now))
                throw new InvalidOperationException($"the stream {T.StreamName}: entity {id.Value} is {now} but was announced as {slot.Last}, and nothing marked it (StreamAnnouncer.Mark where its values are written)");
        }
    }
}

/// <summary>
/// The world's streams (<see cref="World.Streams"/>): an announcer per values type, made on the first ask or for each source
/// the world's systems declare when it is built.
/// </summary>
[ModApi(Since = "0.4")]
public sealed class StreamSet
{
    readonly World world;
    readonly Dictionary<Type, StreamAnnouncer> byType = new();
    readonly List<StreamAnnouncer> all = new(), driven = new();

    internal StreamSet(World world) => this.world = world;

    /// <summary>
    /// Every announcer, in the order they were made (the sources' system order first).
    /// </summary>
    public IReadOnlyList<StreamAnnouncer> All => all;

    /// <summary>
    /// The announcer of <typeparamref name="T"/>.
    /// </summary>
    public StreamAnnouncer<T> Of<T>() where T : struct, IStreamValues<T>
    {
        if (!byType.TryGetValue(typeof(T), out var a)) all.Add(byType[typeof(T)] = a = new StreamAnnouncer<T>(world));
        return (StreamAnnouncer<T>)a;
    }

    StreamAnnouncer Of(Type values)
    {
        if (!byType.TryGetValue(values, out var a))
            all.Add(byType[values] = a = (StreamAnnouncer)Activator.CreateInstance(typeof(StreamAnnouncer<>).MakeGenericType(values),
                System.Reflection.BindingFlags.Instance | System.Reflection.BindingFlags.NonPublic, null, [world], null)!);
        return a;
    }

    // the sources among the systems, in their order: bound to their announcers, and the driven ones kept for the passes
    internal void Start(IReadOnlyList<SimSystem> systems)
    {
        foreach (var s in systems)
            foreach (var i in s.GetType().GetInterfaces())
            {
                if (!i.IsGenericType || i.GetGenericTypeDefinition() != typeof(IStreamSource<>)) continue;
                var a = Of(i.GetGenericArguments()[0]);
                a.Bind(s);
                if (a.Driven && !driven.Contains(a)) driven.Add(a);
            }
    }

    internal bool AnyDriven => driven.Count > 0;

    internal void AnnounceMarked()
    {
        foreach (var a in driven) a.AnnounceMarked();
    }

    internal void AnnounceAll()
    {
        foreach (var a in driven) a.AnnounceAll();
    }

    internal void CheckMarks()
    {
        foreach (var a in driven) a.CheckMarks();
    }
}

/// <summary>
/// What the main thread keeps of a stream's values (docs/remake/mod-api.md §5.3, §5.5): by entity, as the tick records last
/// said them. A <see cref="StreamStore{T}"/> is one; core.game's feeds keep the render inputs of what they draw as the
/// match's services <c>IBuildingInputs</c>, <c>ISettlerInputs</c> and <c>IShipInputs</c>, which are ones too, and a mod's
/// stream installed in a match is offered as <c>IStreamStore&lt;T&gt;</c> (core.game's <c>MatchStreams</c>). It holds values
/// only, never a live object of the simulation.
/// </summary>
/// <typeparam name="T">the stream's values</typeparam>
[ModApi(Since = "0.4")]
public interface IStreamStore<T> where T : struct, IStreamValues<T>
{
    /// <summary>
    /// The entities it holds values of.
    /// </summary>
    int Count { get; }

    /// <summary>
    /// The values it holds of <paramref name="entity"/>; false when it holds none.
    /// </summary>
    bool TryGet(EntityId entity, out T values);

    /// <summary>
    /// The values of <paramref name="entity"/>: what it holds, else the stream's start values.
    /// </summary>
    T Get(EntityId entity) => TryGet(entity, out var v) ? v : T.Start;
}

/// <summary>
/// A stream's values on the main thread (docs/remake/mod-api.md §5.3): by entity, fed from the tick records' events in their
/// order (<see cref="Apply(ReadOnlySpan{SimEvent})"/>), with a callback per change. An entity's values are kept from its first
/// change event until an <see cref="EntityRemoved"/> of the stream's kind names it; a world's build
/// (<see cref="WorldBuildBegin"/>: a new match, a loaded save, a resync) clears the store, and the build's record announces
/// what the new world holds. It holds values only, never a live object of the simulation. In a match core.game installs one
/// as a record consumer and a service (<c>MatchStreams.Install</c>).
/// <code><![CDATA[
/// var wounds = new StreamStore<WoundsShown> { Changed = (settler, w) => ... };
/// c.Events.OnRecord(r => wounds.Apply(r.Events.Span));
/// ]]></code>
/// </summary>
/// <typeparam name="T">the stream's values</typeparam>
[ModApi(Since = "0.4")]
public sealed class StreamStore<T> : IStreamStore<T> where T : struct, IStreamValues<T>
{
    readonly Dictionary<EntityId, T> values = new();

    /// <summary>
    /// Called after an entity's values changed, with the entity and its values.
    /// </summary>
    public Action<EntityId, T>? Changed { get; set; }

    /// <summary>
    /// Called after an entity was forgotten (its <see cref="EntityRemoved"/>).
    /// </summary>
    public Action<EntityId>? Removed { get; set; }

    /// <summary>
    /// Called after the store was cleared by a world's build.
    /// </summary>
    public Action? Cleared { get; set; }

    /// <summary>
    /// The entities it holds values of.
    /// </summary>
    public int Count => values.Count;

    /// <summary>
    /// The entities it holds values of, in id order.
    /// </summary>
    public List<EntityId> Entities()
    {
        var ids = new List<EntityId>(values.Keys);
        ids.Sort();
        return ids;
    }

    /// <summary>
    /// The values the store holds of <paramref name="entity"/>; false when it holds none (no change announced yet).
    /// </summary>
    public bool TryGet(EntityId entity, out T values) => this.values.TryGetValue(entity, out values);

    /// <summary>
    /// The values of <paramref name="entity"/>: what the store holds, else the stream's start values.
    /// </summary>
    public T Get(EntityId entity) => values.TryGetValue(entity, out var v) ? v : T.Start;

    /// <summary>
    /// Applies one event: the stream's change, a removal of its kind, a world's build.
    /// </summary>
    public void Apply(SimEvent e)
    {
        if (T.TryRead(e, out var id, out var v))
        {
            values[id] = v;
            Changed?.Invoke(id, v);
        }
        else if (e is EntityRemoved r)
        {
            if (r.Kind == T.StreamKind && values.Remove(r.Id)) Removed?.Invoke(r.Id);
        }
        else if (e is WorldBuildBegin) Clear();
    }

    /// <summary>
    /// Applies a record's events in their order.
    /// </summary>
    public void Apply(ReadOnlySpan<SimEvent> events)
    {
        foreach (var e in events) Apply(e);
    }

    /// <summary>
    /// Forgets every entity.
    /// </summary>
    public void Clear()
    {
        values.Clear();
        Cleared?.Invoke();
    }
}

/// <summary>
/// The differential check of a stream (docs/remake/mod-api.md §5.3), for tests: the main thread's store against the source's
/// values, entity by entity. A test runs it after every tick of a replay.
/// </summary>
[ModApi(Since = "0.4")]
public static class StreamDifferential
{
    /// <summary>
    /// What differs between <paramref name="store"/> and <paramref name="source"/>: an entity the source follows whose values
    /// the store does not answer, and an entity the store holds that the source does not follow with other values than the
    /// start's. Empty when they agree.
    /// </summary>
    public static List<string> Differences<T>(StreamStore<T> store, IStreamSource<T> source) where T : struct, IStreamValues<T>
    {
        var found = new List<string>();
        var listed = new List<EntityId>();
        source.ListStreamed(listed);
        var followed = new HashSet<EntityId>();
        foreach (var id in listed)
        {
            if (!source.TryValuesOf(id, out var now)) continue;
            followed.Add(id);
            bool held = store.TryGet(id, out var shown);
            if (!held && !T.HasStart) found.Add($"{T.StreamName} {id.Value}: {now}, the store holds nothing");
            else if (!(held ? shown : T.Start).Equals(now)) found.Add($"{T.StreamName} {id.Value}: {now}, the store holds {(held ? shown : T.Start)}");
        }
        foreach (var id in store.Entities())
            if (!followed.Contains(id) && store.TryGet(id, out var kept) && !kept.Equals(T.Start))
                found.Add($"{T.StreamName} {id.Value}: not followed, the store holds {kept}");
        return found;
    }
}
