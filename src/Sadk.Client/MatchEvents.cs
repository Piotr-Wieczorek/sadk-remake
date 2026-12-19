using Godot;
using Sadk.Engine;
using Sadk.Engine.Simulation;
using Sadk.Session;

namespace Core.Game.Rendering;

/// <summary>
/// The match's events on the main thread (docs/remake/mods.md §14, sim-boundary.md §4.3, §5): every event of the published
/// tick records, in their order, after the ticks ran, while the world is the main thread's. A handler may read the world's
/// views and change Godot nodes, the interface and sounds. It is the presentation's twin of <see cref="World.On{T}"/>,
/// which runs inside the tick on the simulation thread and may change the world but touch no Godot object. A mod that
/// reacts in the tick and shows something emits an event of its own there and shows it here:
/// <code><![CDATA[
/// // in the simulation (a system of the mod):   On<BuildingCompleted>(e => World.Emit(new GuildHallBlessed(e.Id)));
/// // in the match (a part, MatchParts.Register): return c.Events.On<GuildHallBlessed>(e => ShowBlessing(c, e.Building));
/// ]]></code>
/// An event arrives one frame after its tick at the latest (the ticks run while the frame before is drawn). A handler that
/// throws is reported and removed; the match goes on.
/// <para>
/// The handlers are kept by the engine's <see cref="EventDispatcher"/>, the same as the world's: a handler of a type also
/// receives the types derived from it, in subscription order, and a publication allocates nothing.
/// </para>
/// </summary>
[ModApi]
public sealed class MatchEvents
{
    readonly EventDispatcher handlers = new() { HandlerFailed = static (_, ex) => Report(ex) };
    Action<TickRecord>[] recordHandlers = [];   // replaced whole on a change, so a publication walks a fixed array

    /// <summary>
    /// The tick of the record being handed out (-1 for the events of the world's build and of a gap before the first tick).
    /// </summary>
    public int Tick { get; private set; } = -1;

    /// <summary>
    /// <paramref name="handler"/> receives every event of the type <typeparamref name="T"/> and of every type derived from it
    /// (as <see cref="World.On{T}"/> matches them: a handler of <see cref="EntityAdded"/> also gets a
    /// <see cref="BuildingAdded"/>), in the records' order; one event's handlers in the order they subscribed. Dispose the
    /// result to stop.
    /// </summary>
    public IDisposable On<T>(Action<T> handler) where T : SimEvent => handlers.On(handler);

    /// <summary>
    /// <paramref name="handler"/> receives every published tick record whole (its events, motion samples, checksum), before
    /// the record's events go to the handlers of <see cref="On{T}"/>; dispose the result to stop. Its motion samples
    /// (<see cref="TickRecord.Motion"/>) are the host's reused arrays: read them in this call, and copy what you keep for a
    /// later frame.
    /// </summary>
    public IDisposable OnRecord(Action<TickRecord> handler)
    {
        ArgumentNullException.ThrowIfNull(handler);
        recordHandlers = [.. recordHandlers, handler];
        return new RecordSubscription(this, handler);
    }

    /// <summary>
    /// A published record (the match's driver hands each one over after the client's own consumers).
    /// </summary>
    public void Publish(TickRecord record)
    {
        Tick = record.Tick;
        foreach (var h in recordHandlers)
        {
            try
            {
                h(record);
            }
            catch (Exception ex)
            {
                RemoveRecordHandler(h);
                Report(ex);
            }
        }
        if (handlers.IsEmpty) return;
        foreach (var e in record.Events.Span) handlers.Dispatch(e);
    }

    void RemoveRecordHandler(Action<TickRecord> handler)
    {
        int at = Array.IndexOf(recordHandlers, handler);
        if (at >= 0) recordHandlers = [.. recordHandlers[..at], .. recordHandlers[(at + 1)..]];
    }

    static void Report(Exception ex) =>
        GD.PrintErr($"core.game.match: a match event handler failed and was removed: {ex.GetType().Name}: {ex.Message}");

    sealed class RecordSubscription(MatchEvents events, Action<TickRecord> handler) : IDisposable
    {
        bool done;

        public void Dispose()
        {
            if (done) return;
            done = true;
            events.RemoveRecordHandler(handler);
        }
    }
}
