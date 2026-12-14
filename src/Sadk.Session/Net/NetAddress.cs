using System.Net;
using System.Net.Sockets;

namespace Sadk.Session.Net;

/// <summary>
/// Addresses of the remake's network (IPv4 only).
/// </summary>
public static class NetAddress
{
    /// <summary>
    /// <paramref name="host"/> as an IPv4 address: a dotted address as it is, a host name looked up (its first IPv4 address).
    /// Throws <see cref="SocketException"/> when a name has none.
    /// </summary>
    public static IPAddress Resolve(string host)
    {
        if (IPAddress.TryParse(host, out var address)) return address.IsIPv4MappedToIPv6 ? address.MapToIPv4() : address;
        return Dns.GetHostAddresses(host).FirstOrDefault(a => a.AddressFamily == AddressFamily.InterNetwork)
            ?? throw new SocketException((int)SocketError.HostNotFound);
    }
}
