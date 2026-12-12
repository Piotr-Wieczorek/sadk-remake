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
    public void Stage(NetSession session, TinCatRefereeClient? referee = null, Action? onMatchEnded = null)
    {
        lock (sync)
        {
            pending?.Dispose();
            pending = new ActiveNetworkMatch(session, referee, onMatchEnded);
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
    bool disposed;

    public ActiveNetworkMatch(NetSession session, TinCatRefereeClient? referee, Action? onEnded)
    {
        Session = session;
        Referee = referee;
        this.onEnded = onEnded;
    }

    public NetSession Session { get; }
    public TinCatRefereeClient? Referee { get; }

    public void Dispose()
    {
        if (disposed) return;
        disposed = true;
        try { Session.Leave(); } catch { /* ignore */ }
        try { Session.Dispose(); } catch { /* ignore */ }
        try { Referee?.Dispose(); } catch { /* ignore */ }
        onEnded?.Invoke();
    }
}
