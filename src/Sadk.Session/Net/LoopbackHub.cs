using System.Collections.Concurrent;

namespace Sadk.Session.Net;

/// <summary>
/// An in-process network for tests and tools: one host and any number of clients in the same process, each with a
/// <see cref="LoopbackLink"/>. A message is copied into the receiver's queue at once and delivered by its
/// <see cref="INetLink.TryReceive"/>, in order per sender. A test can hold back what one user sends (a peer that is still
/// connected but silent), cut a connection (a lost peer) and set the latency samples the host's ping reports.
/// </summary>
public sealed class LoopbackHub
{
    readonly object sync = new();
    readonly Dictionary<uint, LoopbackLink> links = new();
    readonly HashSet<uint> held = new();
    readonly List<(uint From, uint To, NetChannel Channel, byte[] Data)> heldMessages = new();
    readonly Dictionary<uint, int> latency = new();
    uint nextId = 1;

    /// <summary>
    /// The host's end; one per hub.
    /// </summary>
    public LoopbackLink Host()
    {
        lock (sync)
        {
            if (links.ContainsKey(NetIds.Host)) throw new InvalidOperationException("the hub has a host already");
            var link = new LoopbackLink(this, NetIds.Host, true);
            links[NetIds.Host] = link;
            return link;
        }
    }

    /// <summary>
    /// A client's end, connected at once: the host reports the new user, the client its id.
    /// </summary>
    public LoopbackLink Join()
    {
        lock (sync)
        {
            if (!links.TryGetValue(NetIds.Host, out var host)) throw new InvalidOperationException("the hub has no host");
            var link = new LoopbackLink(this, nextId++, false);
            links[link.LocalId] = link;
            link.Post(new NetLinkEvent(NetLinkEventKind.Connected, NetIds.Host));
            host.Post(new NetLinkEvent(NetLinkEventKind.Connected, link.LocalId));
            return link;
        }
    }

    /// <summary>
    /// Holds back (<c>true</c>) or releases (<c>false</c>, in the original order) what a user sends: the user stays connected.
    /// </summary>
    public void Hold(uint user, bool hold)
    {
        List<(uint, uint, NetChannel, byte[])> release;
        lock (sync)
        {
            if (hold) { held.Add(user); return; }
            held.Remove(user);
            release = heldMessages.Where(m => m.From == user).ToList();
            heldMessages.RemoveAll(m => m.From == user);
        }
        foreach (var (from, to, channel, data) in release) Deliver(from, to, channel, data);
    }

    /// <summary>
    /// Ends a client's connection: both ends report it, nothing more passes.
    /// </summary>
    public void Cut(uint user, string reason = "connection lost")
    {
        lock (sync)
        {
            if (user == NetIds.Host || !links.Remove(user, out var link)) return;
            link.Closed = true;
            link.Post(new NetLinkEvent(NetLinkEventKind.Disconnected, NetIds.Host, Reason: reason));
            if (links.TryGetValue(NetIds.Host, out var host)) host.Post(new NetLinkEvent(NetLinkEventKind.Disconnected, user, Reason: reason));
        }
    }

    /// <summary>
    /// The round trip the host's ping reports for a user from now on (0: no sample).
    /// </summary>
    public void SetLatency(uint user, int milliseconds)
    {
        lock (sync) latency[user] = milliseconds;
    }

    internal int Latency(uint user)
    {
        lock (sync) return latency.TryGetValue(user, out var ms) ? ms : 0;
    }

    internal IReadOnlyCollection<uint> Users
    {
        get { lock (sync) return links.Keys.ToArray(); }
    }

    internal void Deliver(uint from, uint to, NetChannel channel, byte[] data)
    {
        lock (sync)
        {
            if (!links.ContainsKey(from)) return;
            if (held.Contains(from)) { heldMessages.Add((from, to, channel, data)); return; }
            if (to == NetIds.All)
            {
                foreach (var (id, link) in links)
                    if (id != from) link.Post(new NetLinkEvent(NetLinkEventKind.Received, from, channel, data));
            }
            else if (to != from && links.TryGetValue(to, out var target))
                target.Post(new NetLinkEvent(NetLinkEventKind.Received, from, channel, data));
        }
    }

    internal void Close(LoopbackLink link)
    {
        if (link.IsHost)
        {
            lock (sync)
            {
                links.Remove(NetIds.Host);
                foreach (var client in links.Values)
                {
                    client.Closed = true;
                    client.Post(new NetLinkEvent(NetLinkEventKind.Disconnected, NetIds.Host, Reason: "the host closed the session"));
                }
                links.Clear();
            }
        }
        else Cut(link.LocalId, "closed");
    }
}

/// <summary>
/// One end of a <see cref="LoopbackHub"/>.
/// </summary>
public sealed class LoopbackLink : INetLink
{
    readonly LoopbackHub hub;
    readonly ConcurrentQueue<NetLinkEvent> inbox = new();
    readonly uint id;

    internal LoopbackLink(LoopbackHub hub, uint id, bool isHost)
    {
        this.hub = hub;
        this.id = id;
        IsHost = isHost;
    }

    internal volatile bool Closed;

    public bool IsHost { get; }

    public uint LocalId => Closed ? NetIds.None : id;

    public IReadOnlyCollection<uint> Users => IsHost ? hub.Users : new[] { id };

    internal void Post(NetLinkEvent report) => inbox.Enqueue(report);

    public void Send(uint to, NetChannel channel, ReadOnlySpan<byte> data)
    {
        if (Closed || data.IsEmpty || to == id) return;
        hub.Deliver(id, to, channel, data.ToArray());
    }

    public bool TryReceive(out NetLinkEvent report) => inbox.TryDequeue(out report);

    public void Disconnect(uint user)
    {
        if (IsHost) hub.Cut(user, "disconnected by the host");
        else hub.Close(this);
    }

    public void Ping() { }

    public int LatencyMs(uint user) => hub.Latency(user);

    public void Dispose()
    {
        if (!Closed) hub.Close(this);
        Closed = true;
    }
}
