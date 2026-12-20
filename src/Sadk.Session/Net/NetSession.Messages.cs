using Sadk.Engine.Simulation;

namespace Sadk.Session.Net;

/// <remarks>
/// The session messages of the mods (docs/remake/multiplayer.md §5 "Session messages", <see cref="SessionMessages"/>): typed records
/// on the immediate channel, each checked against its type's sender policy as the session's own events are, and handed to the
/// handlers on the session's event thread.
/// </remarks>
public sealed partial class NetSession : ISessionMessages
{
    static NetCodec CodecOf(CommandRegistry commands, NetSessionOptions options)
    {
        var table = new SessionMessageTable(options.Messages ?? SessionMessages.Registry.Current.Entries);
        return new NetCodec(commands, table);
    }

    readonly List<SessionMessageReceived> pendingMessages = new();
    readonly List<Action<SessionMessageReceived>> messageHandlers = new();

    /// <summary>
    /// The session's messages as a mod reaches them (<see cref="ISessionMessages"/>).
    /// </summary>
    public ISessionMessages Messages => this;

    /// <summary>
    /// The message types this session knows, and the registry entries it refused (<see cref="SessionMessageTable.Problems"/>).
    /// </summary>
    public SessionMessageTable MessageTypes => codec.Messages;

    /// <inheritdoc/>
    public bool Send(object message) => SendMessage(message, -1);

    /// <inheritdoc/>
    public bool Send(object message, int slot) => slot >= 0 && SendMessage(message, slot);

    bool SendMessage(object message, int slot)
    {
        ArgumentNullException.ThrowIfNull(message);
        if (!codec.Messages.TryGet(message.GetType(), out var name, out uint wire) || !codec.Messages.TryGet(wire, out _, out var type, out _)) return false;
        lock (sync)
        {
            if (state < NetSessionState.SessionStarted) return false;
            var e = new SessionMessageEvent(name, message) { Sender = type.Sender };
            if (slot < 0) BroadcastEvent(e);
            else
            {
                if (slot >= description.Slots.Length) return false;
                uint to = description.Slots[slot].PlayerId;
                if (slot == LocalSlotIndex) to = LocalId;
                if (to == NetIds.None) return false;
                SendEvent(e, to);
            }
        }
        FlushMessages();
        return true;
    }

    /// <inheritdoc/>
    public IDisposable OnAny(Action<SessionMessageReceived> handler)
    {
        ArgumentNullException.ThrowIfNull(handler);
        lock (messageHandlers) messageHandlers.Add(handler);
        return new Unsubscribe(() => { lock (messageHandlers) messageHandlers.Remove(handler); });
    }

    /// <inheritdoc/>
    public IDisposable On<T>(Action<T, int> handler) where T : notnull
    {
        ArgumentNullException.ThrowIfNull(handler);
        return OnAny(m =>
        {
            if (m.Message is T typed) handler(typed, m.SenderSlot);
        });
    }

    sealed class Unsubscribe(Action undo) : IDisposable
    {
        Action? undo = undo;
        public void Dispose() => Interlocked.Exchange(ref undo, null)?.Invoke();
    }

    // under the lock: a message admitted (or this peer's own) waits for the event thread
    void HandleMessage(SessionMessageEvent m)
    {
        int slot = m.SenderSlot;
        pendingMessages.Add(new SessionMessageReceived(m.Name, m.Message, slot, description.SlotPlayerIndex(slot)));
    }

    /// <summary>
    /// Hands the messages that arrived to the handlers, outside the lock, on the event thread; a handler that throws is noticed and
    /// the others still run.
    /// </summary>
    void FlushMessages()
    {
        if (!OnEventThread) return;
        SessionMessageReceived[] arrived;
        lock (sync)
        {
            if (pendingMessages.Count == 0) return;
            arrived = pendingMessages.ToArray();
            pendingMessages.Clear();
        }
        Action<SessionMessageReceived>[] handlers;
        lock (messageHandlers) handlers = messageHandlers.ToArray();
        foreach (var m in arrived)
            foreach (var handler in handlers)
            {
                try { handler(m); }
                catch (Exception e) when (e is not OutOfMemoryException)
                {
                    Notice(SessionNoticeKind.Error, $"a handler of the session message {m.Name} failed: {e.Message}");
                }
            }
    }
}
