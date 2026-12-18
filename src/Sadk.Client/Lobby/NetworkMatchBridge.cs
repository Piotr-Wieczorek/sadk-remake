using Sadk.Net.Lobby;
using Sadk.Session.Net;

namespace Core.Game.Rendering.Lobby;

/// <summary>
/// Holds a live multiplayer <see cref="NetSession"/> (and optional <see cref="TinCatRefereeClient"/>) staged by
/// <see cref="LobbyOverlay"/> while transitioning into <c>core.game.match</c>. <see cref="MatchView"/> takes ownership of
/// it once per match and disposes it when the match closes.
/// </summary>
public sealed class NetworkMatchBridge
{
    readonly object sync = new();
    ActiveNetworkMatch? pending;

    /// <summary>Stages a live session ready to enter <c>core.game.match</c>.</summary>
    public void Stage(NetSession session, TinCatRefereeClient? referee = null, Action? onMatchEnded = null) =>
        Stage(new ActiveNetworkMatch(session, referee, onMatchEnded));

    /// <summary>
    /// Stages a running match's session for the next view of it (a resync, <see cref="ActiveNetworkMatch.Carry"/>).
    /// </summary>
    public void Stage(ActiveNetworkMatch match)
    {
        lock (sync)
        {
            pending?.Dispose();
            pending = match;
        }
    }

    /// <summary>
    /// The staged match's map, null when none waits.
    /// </summary>
    public string? Map
    {
        get { lock (sync) return pending?.Session.Description.MapName; }
    }

    /// <summary>Takes ownership of the staged network match if one is waiting.</summary>
    public bool TryTake(out ActiveNetworkMatch? active)
    {
        lock (sync)
        {
            active = pending;
            pending = null;
            return active is not null;
        }
    }

    /// <summary>Cancels and disposes any staged match that was not consumed.</summary>
    public void Clear()
    {
        lock (sync)
        {
            pending?.Dispose();
            pending = null;
        }
    }
}

/// <summary>Owned network session and optional referee client for a running multiplayer match.</summary>
public sealed class ActiveNetworkMatch : IDisposable
{
    readonly Action? onEnded;
    bool disposed, carried;

    public ActiveNetworkMatch(NetSession session, TinCatRefereeClient? referee, Action? onEnded, ResyncLoad? resync = null, bool loadsIntoMatch = false,
                              IReadOnlyList<Sadk.Engine.Simulation.SavedMessage>? messages = null)
    {
        Session = session;
        Referee = referee;
        this.onEnded = onEnded;
        Resync = resync;
        LoadsIntoMatch = loadsIntoMatch;
        Messages = messages;
    }

    public NetSession Session { get; }
    public TinCatRefereeClient? Referee { get; }

    /// <summary>
    /// The host's world this view of the match loads (a resync, docs/remake/multiplayer.md §5), null for a match's first view.
    /// </summary>
    public ResyncLoad? Resync { get; }

    /// <summary>
    /// The host's own load of a save into the running match (docs/remake/multiplayer.md §9, <see cref="NetSession.LoadIntoMatch"/>):
    /// <see cref="Resync"/> is the save and the net tick boundary the match holds at; the view drives the loaded world from there and
    /// hands it to <see cref="NetSession.ProvideMatchLoad"/> for the players.
    /// </summary>
    public bool LoadsIntoMatch { get; }

    /// <summary>
    /// The local player's message list of the view before (its letters included), which the next view keeps: the host's world brings
    /// only the host's list (a save keeps the saving machine's), so a resynced player would lose its own. A save the host loads into the
    /// match brings the host's own list for the host, which replaces this one there.
    /// </summary>
    public IReadOnlyList<Sadk.Engine.Simulation.SavedMessage>? Messages { get; }

    /// <summary>
    /// The session goes on in the next view of the match, which loads the host's world <paramref name="load"/> (or, with
    /// <paramref name="loadsIntoMatch"/>, the save the host loads into the match): this one's end leaves nothing and ends nothing.
    /// </summary>
    /// <param name="load">the world the next view loads</param>
    /// <param name="loadsIntoMatch">the host's load of a save into the match</param>
    /// <param name="messages">the local player's message list, kept by the next view (<see cref="Messages"/>)</param>
    public ActiveNetworkMatch Carry(ResyncLoad load, bool loadsIntoMatch = false, IReadOnlyList<Sadk.Engine.Simulation.SavedMessage>? messages = null)
    {
        carried = true;
        return new ActiveNetworkMatch(Session, Referee, onEnded, load, loadsIntoMatch, messages);
    }

    public void Dispose()
    {
        if (disposed) return;
        disposed = true;
        if (carried) return;
        try { Session.Leave(); } catch { /* ignore */ }
        try { Session.Dispose(); } catch { /* ignore */ }
        try { Referee?.Dispose(); } catch { /* ignore */ }
        onEnded?.Invoke();
    }
}
