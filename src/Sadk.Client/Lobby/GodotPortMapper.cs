using System.Net;
using Godot;
using Sadk.Session.Net;

namespace Core.Game.Rendering.Lobby;

/// <summary>
/// The router's port forwarding by Godot's UPnP (<see cref="Upnp"/>, docs/remake/multiplayer.md §3): the first rung of the connection
/// ladder for a lobby game and a LAN game open to the public. The search for the router blocks for up to two seconds, so it runs on a
/// worker; the mapping lasts two hours unless the host removes it first, so a game that crashed leaves no port open for long.
/// </summary>
public sealed class GodotPortMapper : IPortMapper
{
    /// <summary>
    /// The lease of a mapping in seconds.
    /// </summary>
    public const int LeaseSeconds = 2 * 60 * 60;

    public Task<PortMapping?> MapAsync(int port, string description, CancellationToken cancel = default) => Task.Run(() =>
    {
        var upnp = new Upnp();
        if (upnp.Discover(2000, 2, "InternetGatewayDevice") != (int)Upnp.UpnpResult.Success || cancel.IsCancellationRequested) return null;
        if (upnp.GetGateway() is not { } gateway || !gateway.IsValidGateway()) return null;
        int result = upnp.AddPortMapping(port, port, description, "UDP", LeaseSeconds);
        if (result != (int)Upnp.UpnpResult.Success)
        {
            GD.Print($"core.game: the router did not forward UDP port {port}: {(Upnp.UpnpResult)result}");
            return null;
        }
        var external = IPAddress.TryParse(upnp.QueryExternalAddress(), out var address) ? address : null;
        return (PortMapping?)new PortMapping(port, external, () =>
        {
            int removed = upnp.DeletePortMapping(port, "UDP");
            GD.Print($"core.game: the router's forwarding of UDP port {port} removed ({(Upnp.UpnpResult)removed})");
        });
    }, cancel);
}
