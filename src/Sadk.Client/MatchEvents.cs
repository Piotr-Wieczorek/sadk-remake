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
/// </summary>
[ModApi]
public sealed class MatchEvents
{
    readonly Dictionary<Type, List<Action<SimEvent>>> handlers = new();
    readonly List<Action<TickRecord>> recordHandlers = new();

    /// <summary>
    /// The tick of the record being handed out (-1 for the events of the world's build and of a gap before the first tick).
    /// </summary>
    public int Tick { get; private set; } = -1;

    /// <summary>
    /// <paramref name="handler"/> receives every event of exactly the type <typeparamref name="T"/> (as <see cref="World.On{T}"/>
    /// matches them), in the records' order; dispose the result to stop.
    /// </summary>
    public IDisposable On<T>(Action<T> handler) where T : SimEvent
    {
        void wrapper(SimEvent e) => handler((T)e);
        if (!handlers.TryGetValue(typeof(T), out var list)) handlers[typeof(T)] = list = new();
        list.Add(wrapper);
        return new Undo(() => list.Remove(wrapper));
    }

    /// <summary>
    /// <paramref name="handler"/> receives every published tick record whole (its events, motion samples, checksum), before
    /// the record's events go to the handlers of <see cref="On{T}"/>; dispose the result to stop. Its motion samples
    /// (<see cref="TickRecord.Motion"/>) are the host's reused arrays: read them in this call, and copy what you keep for a
    /// later frame.
    /// </summary>
    public IDisposable OnRecord(Action<TickRecord> handler)
    {
        recordHandlers.Add(handler);
        return new Undo(() => recordHandlers.Remove(handler));
    }

    /// <summary>
    /// A published record (the match's driver hands each one over after the client's own consumers).
    /// </summary>
    public void Publish(TickRecord record)
    {
        Tick = record.Tick;
        foreach (var h in recordHandlers.ToArray())
            if (!Guard(() => h(record))) recordHandlers.Remove(h);
        if (handlers.Count == 0) return;
        foreach (var e in record.Events.Span)
        {
            if (!handlers.TryGetValue(e.GetType(), out var list)) continue;
            foreach (var h in list.ToArray())
                if (!Guard(() => h(e))) list.Remove(h);
        }
    }

    static bool Guard(Action call)
    {
        try
        {
            call();
            return true;
        }
        catch (Exception ex)
        {
            GD.PrintErr($"core.game.match: a match event handler failed and was removed: {ex.GetType().Name}: {ex.Message}");
            return false;
        }
    }

    sealed class Undo(Action undo) : IDisposable
    {
        bool done;

        public void Dispose()
        {
            if (done) return;
            done = true;
            undo();
        }
    }
}
