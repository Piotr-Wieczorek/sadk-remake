using System.Net;
using Sadk.Engine;
using Sadk.Engine.Mods;

namespace Sadk.Session.Net;

/// <summary>
/// What a host's link is opened with (<see cref="NetLinkKind.Listen"/>): the address and port to listen on (port 0: a free one),
/// and who it takes (null: anyone; a LAN game that is not public takes only its own networks).
/// </summary>
[ModApi(Since = "0.4")]
public sealed record NetLinkListen(IPAddress Address, int Port, Func<IPEndPoint, bool>? AcceptRemote = null);

/// <summary>
/// What a joiner's link is opened with (<see cref="NetLinkKind.Connect"/>): the host's address, how it was found
/// (<see cref="LinkPath"/>), and how long a link that connects before it returns may try (null: its own default).
/// </summary>
[ModApi(Since = "0.4")]
public sealed record NetLinkConnect(IPEndPoint Host, LinkPath Path = LinkPath.Unknown, TimeSpan? Wait = null);

/// <summary>
/// A way to carry a network session (docs/remake/multiplayer.md §2 "Links"): how a host listens and how a joiner connects, each
/// returning the session's star (<see cref="INetLink"/>). A link that also is an <see cref="IRejoinLink"/> gives its matches the
/// reconnect and the host change; one that is an <see cref="IListeningLink"/> names the port it listens on.
/// </summary>
/// <param name="Listen">the host's link</param>
/// <param name="Connect">a joiner's link</param>
[ModApi(Since = "0.4")]
public sealed record NetLinkKind(Func<NetLinkListen, INetLink> Listen, Func<NetLinkConnect, INetLink> Connect);

/// <summary>
/// The links a session can run on, by name (docs/remake/multiplayer.md §2 "Links"): the engine's <see cref="Udp"/> (LiteNetLib, the
/// match transport) and <see cref="Tcp"/> (the tests' plain stream), and every link a mod registers in <see cref="Registry"/>. A mod's
/// entry under a built-in name takes its place: the LAN's rooms open <see cref="Udp"/> by name, so a mod that registers or wraps
/// <c>engine.udp</c> carries them; the headless runner opens any name (<c>--transport=&lt;name&gt;</c>).
/// <code><![CDATA[
/// // a mod's link: the LAN rooms run on it
/// ctx.Register(NetLinks.Registry, NetLinks.Udp, new NetLinkKind(
///     l => MyLink.Listen(l.Address, l.Port),
///     c => MyLink.Connect(c.Host)));
/// ]]></code>
/// </summary>
[ModApi(Since = "0.4")]
public static class NetLinks
{
    /// <summary>
    /// The mods' links by name.
    /// </summary>
    public static readonly RegistryKey<NetLinkKind> Registry = new("engine.netLinks");

    /// <summary>
    /// The engine's UDP link (<see cref="UdpLink"/>): the LAN's and the headless runner's default.
    /// </summary>
    public const string Udp = "engine.udp";

    /// <summary>
    /// The engine's TCP link (<see cref="TcpLink"/>): a plain stream, no reconnect.
    /// </summary>
    public const string Tcp = "engine.tcp";

    static readonly Dictionary<string, NetLinkKind> builtIn = new(StringComparer.Ordinal)
    {
        [Udp] = new(l => UdpLink.Listen(l.Address, l.Port, acceptRemote: l.AcceptRemote),
            c => UdpLink.Connect(c.Host, new UdpHello(c.Path))),
        [Tcp] = new(l => TcpLink.Listen(l.Address, l.Port),
            c => TcpLink.Connect(c.Host.Address.ToString(), c.Host.Port, c.Wait ?? TimeSpan.FromSeconds(30))),
    };

    /// <summary>
    /// The engine's own link of a built-in name (<see cref="Udp"/>, <see cref="Tcp"/>), whatever the mods registered: a mod's
    /// wrapper reaches the original through it. Null for any other name.
    /// </summary>
    public static NetLinkKind? BuiltIn(string name) => builtIn.GetValueOrDefault(name);

    /// <summary>
    /// The link of a name: a mod's entry first, then the engine's; null when neither has it.
    /// </summary>
    public static NetLinkKind? For(string name) =>
        Registry.Current.TryGet(name, out var kind) ? kind : builtIn.GetValueOrDefault(name);

    /// <summary>
    /// Every link's name: the engine's and the mods', ordinal.
    /// </summary>
    public static IReadOnlyList<string> Names =>
        builtIn.Keys.Concat(Registry.Current.Names).Distinct(StringComparer.Ordinal).OrderBy(n => n, StringComparer.Ordinal).ToList();
}
