using Godot;
using Sadk.Session.Net;

namespace Core.Game.Rendering.Lobby;

/// <summary>
/// What a host of the LAN and the lobby does to be reachable (docs/remake/multiplayer.md §3): the router forwards its game port (UPnP,
/// <see cref="GodotPortMapper"/>) for as long as its session lives, the match included.
/// </summary>
public static class HostReach
{
    /// <summary>
    /// Has the router forward the session's UDP port without waiting for it; the forwarding ends with the session.
    /// </summary>
    /// <param name="session">the host's session</param>
    /// <param name="port">its UDP port</param>
    /// <param name="log">the log's prefix</param>
    public static void MapPort(NetSession session, int port, string log)
    {
        new GodotPortMapper().MapAsync(port, "SAdK Remake").ContinueWith(t =>
        {
            var mapping = t.IsCompletedSuccessfully ? t.Result : null;
            if (mapping is null)
            {
                GD.Print($"{log}: no router forwards UDP port {port} (UPnP): players from outside reach the game only through a port forwarded by hand"
                         + " (or, in the lobby, by hole punching and the relay)");
                return;
            }
            GD.Print($"{log}: the router forwards UDP port {port}{(mapping.External is { } e ? $" from {e}" : "")} (UPnP) while the game is hosted");
            session.OnShutdown(mapping.Dispose);
        });
    }

    /// <summary>
    /// The ways the host's players came in (<see cref="UdpLink.Peers"/>), for the log.
    /// </summary>
    public static string Paths(UdpLink link) =>
        string.Join(", ", link.Peers.Select(p => $"{p.Id:x}: {p.Path} from {p.Remote}"));
}
