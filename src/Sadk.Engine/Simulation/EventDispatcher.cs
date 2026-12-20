namespace Sadk.Engine.Simulation;

/// <summary>
/// Hands events to their handlers (docs/remake/mods.md §14, design-principles §4.5): the one dispatcher of the world's
/// handlers inside the tick (<see cref="World.On{T}"/>) and of the match's handlers on the main thread (core.game's
/// <c>MatchContext.Events</c>). A remake addition.
/// <para>
/// <b>The delivery rule.</b> A handler of <c>T</c> receives every event whose type is <c>T</c> or derives from it: a handler
/// of <see cref="EntityRemoved"/> also gets a <see cref="BuildingRemoved"/>, and a handler of <see cref="SimEvent"/> gets
/// every event. One event's handlers run in the order they subscribed, whatever type each asked for. A handler that
/// wants one kind of a base event tests the event's fields (<c>e.Kind == EntityKind.Settler</c>).
/// </para>
/// <para>
/// <b>Cost.</b> The handlers of a runtime type are resolved on its first delivery, by one pass over the subscriptions, and
/// kept as an array per type until a subscription is made or ended. A delivery is then one dictionary read and a loop; it
/// allocates nothing, and with no subscription at all it does nothing (<see cref="IsEmpty"/>).
/// </para>
/// <para>
/// A dispatcher belongs to one thread at a time (the world's, or the main thread); it takes no lock. A handler may
/// subscribe, end a subscription and dispatch further events while it runs: a subscription made during a delivery starts
/// with the next event, and one ended during a delivery gets nothing more.
/// </para>
/// </summary>
[ModApi(Since = "0.4")]
public sealed class EventDispatcher
{
    static readonly Subscription[] none = [];

    readonly List<Subscription> subscriptions = new();          // in subscription order
    readonly Dictionary<Type, Subscription[]> resolved = new();  // per runtime type; rebuilt after a change

    /// <summary>
    /// What happens to a handler that throws: null (the default) lets the exception pass to the caller of
    /// <see cref="Dispatch"/>, as the world does (a failing tick fails); otherwise the function is called with the
    /// subscription and the exception, the subscription is ended, and the delivery goes on with the next handler.
    /// </summary>
    public Action<IEventSubscription, Exception>? HandlerFailed { get; init; }

    /// <summary>
    /// No subscription exists: <see cref="Dispatch"/> does nothing.
    /// </summary>
    public bool IsEmpty => subscriptions.Count == 0;

    /// <summary>
    /// The live subscriptions, in the order they were made (for diagnostics and tools).
    /// </summary>
    public IReadOnlyList<IEventSubscription> Subscriptions => subscriptions;

    /// <summary>
    /// A number that changes with every subscription made or ended: an answer of <see cref="HasHandlers"/> kept by a caller
    /// (<see cref="World.Wants{T}"/>) holds while it is the same.
    /// </summary>
    public int Version { get; private set; }

    /// <summary>
    /// <paramref name="handler"/> receives every event of the type <typeparamref name="T"/> and of every type derived from
    /// it (the delivery rule); dispose the result to stop.
    /// </summary>
    /// <param name="handler">the reaction</param>
    /// <param name="owner">who subscribes (a system, a part), for diagnostics; may be null</param>
    public IEventSubscription On<T>(Action<T> handler, object? owner = null) where T : SimEvent
    {
        ArgumentNullException.ThrowIfNull(handler);
        var s = new Subscription<T>(this, handler, owner);
        subscriptions.Add(s);
        resolved.Clear();
        Version++;
        return s;
    }

    /// <summary>
    /// Hands <paramref name="e"/> to every handler of its type and of its base types, in subscription order.
    /// </summary>
    public void Dispatch(SimEvent e)
    {
        if (subscriptions.Count == 0) return;
        var type = e.GetType();
        if (!resolved.TryGetValue(type, out var handlers)) handlers = Resolve(type);
        if (handlers.Length == 0) return;
        if (HandlerFailed is null)
        {
            foreach (var h in handlers)
                if (h.Active) h.Invoke(e);
            return;
        }
        foreach (var h in handlers)
        {
            if (!h.Active) continue;
            try
            {
                h.Invoke(e);
            }
            catch (Exception ex)
            {
                h.Dispose();
                HandlerFailed(h, ex);
            }
        }
    }

    /// <summary>
    /// Whether an event of the runtime type <paramref name="type"/> has a handler (its own type's or a base type's).
    /// </summary>
    public bool HasHandlers(Type type)
    {
        if (subscriptions.Count == 0) return false;
        if (!resolved.TryGetValue(type, out var handlers)) handlers = Resolve(type);
        return handlers.Length != 0;
    }

    Subscription[] Resolve(Type type)
    {
        int n = 0;
        foreach (var s in subscriptions)
            if (s.EventType.IsAssignableFrom(type)) n++;
        var handlers = none;
        if (n != 0)
        {
            handlers = new Subscription[n];
            n = 0;
            foreach (var s in subscriptions)
                if (s.EventType.IsAssignableFrom(type)) handlers[n++] = s;
        }
        resolved[type] = handlers;
        return handlers;
    }

    void End(Subscription s)
    {
        if (!subscriptions.Remove(s)) return;
        resolved.Clear();
        Version++;
    }

    abstract class Subscription(EventDispatcher dispatcher, object? owner) : IEventSubscription
    {
        public bool Active { get; private set; } = true;
        public object? Owner => owner;
        public abstract Type EventType { get; }
        public abstract void Invoke(SimEvent e);

        public void Dispose()
        {
            if (!Active) return;
            Active = false;
            dispatcher.End(this);
        }
    }

    sealed class Subscription<T>(EventDispatcher dispatcher, Action<T> handler, object? owner) : Subscription(dispatcher, owner)
        where T : SimEvent
    {
        public override Type EventType => typeof(T);
        public override void Invoke(SimEvent e) => handler((T)e);
    }
}

/// <summary>
/// One subscription of an <see cref="EventDispatcher"/>: dispose it to stop the handler. Disposing twice does nothing.
/// </summary>
[ModApi(Since = "0.4")]
public interface IEventSubscription : IDisposable
{
    /// <summary>
    /// The type the handler asked for; it also receives the types derived from it.
    /// </summary>
    Type EventType { get; }

    /// <summary>
    /// Who subscribed (a system of the world, a part of the match), or null where none was named.
    /// </summary>
    object? Owner { get; }

    /// <summary>
    /// False once the subscription was disposed (or ended because its handler threw).
    /// </summary>
    bool Active { get; }
}
