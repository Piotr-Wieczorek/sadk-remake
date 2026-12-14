using System.Net;

namespace Sadk.Session.Net;

/// <summary>
/// A port the router forwards to this machine (<see cref="IPortMapper"/>); disposing it removes the forwarding.
/// </summary>
public sealed class PortMapping : IDisposable
{
    Action? remove;

    /// <param name="port">the UDP port, the same outside and inside</param>
    /// <param name="external">the router's outside address, when it said it</param>
    /// <param name="remove">removes the forwarding</param>
    public PortMapping(int port, IPAddress? external, Action remove)
    {
        Port = port;
        External = external;
        this.remove = remove;
    }

    public int Port { get; }

    public IPAddress? External { get; }

    public void Dispose() => Interlocked.Exchange(ref remove, null)?.Invoke();
}

/// <summary>
/// The first rung of the connection ladder (docs/remake/multiplayer.md §3): a host has the router forward its game port to it, so a
/// joiner reaches it directly. The game gives Godot's UPnP (<c>GodotPortMapper</c> in core.game's client), a run without a router
/// (headless, tests) none. A host maps its port for a lobby game and for a LAN game open to the public, and removes the mapping when its
/// session ends (<see cref="NetSession.OnShutdown"/>).
/// </summary>
public interface IPortMapper
{
    /// <summary>
    /// Has the router forward the UDP port; null when no router on the network does (no UPnP, or it refused). Takes seconds: a host
    /// does not wait for it before opening its room.
    /// </summary>
    Task<PortMapping?> MapAsync(int port, string description, CancellationToken cancel = default);
}
