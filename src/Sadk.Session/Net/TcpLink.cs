using System.Buffers.Binary;
using System.Collections.Concurrent;
using System.Diagnostics;
using System.Net;
using System.Net.Sockets;

namespace Sadk.Session.Net;

/// <summary>
/// A link over plain TCP sockets: the host listens, every client holds one connection to it. A frame is a 32-bit length,
/// the channel (0: the link's own control frames), the sender's and the receiver's net ids, and the message; the channels
/// share the connection but each keeps its order. The host relays a client's message to everyone or to another client, as
/// TinCat does. The remake's own framing, for tests and tools (<c>Sadk.Headless host --transport=tcp</c>); the match transport is
/// <see cref="UdpLink"/>.
/// </summary>
public sealed class TcpLink : IListeningLink
{
    const int HeaderBytes = 2 + 4 + 4;
    const int MaxFrame = 16 << 20;
    const byte Hello = 1, PingFrame = 2, PongFrame = 3;

    readonly ConcurrentQueue<NetLinkEvent> inbox = new();
    readonly object sync = new();
    readonly Dictionary<uint, Connection> clients = new();
    readonly ConcurrentDictionary<uint, int> latency = new();
    readonly Stopwatch watch = Stopwatch.StartNew();
    readonly TcpListener? listener;
    readonly Connection? server;
    uint nextId = 1;
    volatile uint localId;
    volatile bool disposed;

    sealed class Connection(TcpClient client, uint id)
    {
        public readonly TcpClient Client = client;
        public readonly NetworkStream Stream = client.GetStream();
        public readonly object Write = new();
        public uint Id = id;
        public volatile bool Closed;
    }

    TcpLink(TcpListener listener)
    {
        IsHost = true;
        localId = NetIds.Host;
        this.listener = listener;
        new Thread(AcceptLoop) { IsBackground = true, Name = "sadk-tcp-accept" }.Start();
    }

    TcpLink(TcpClient client)
    {
        IsHost = false;
        localId = NetIds.None;
        client.NoDelay = true;
        // a peer that stops reading is dropped after a while instead of holding the sender (the simulation at a boundary)
        client.SendTimeout = 10_000;
        server = new Connection(client, NetIds.Host);
        new Thread(() => ReadLoop(server)) { IsBackground = true, Name = "sadk-tcp-read" }.Start();
    }

    /// <summary>
    /// A host listening on <c>address:port</c> (port 0: any free port, see <see cref="Port"/>).
    /// </summary>
    public static TcpLink Listen(IPAddress address, int port)
    {
        var listener = new TcpListener(address, port);
        listener.Start();
        return new TcpLink(listener);
    }

    /// <summary>
    /// A client connected to a host; <see cref="LocalId"/> is set when the host's greeting arrives (reported as
    /// <see cref="NetLinkEventKind.Connected"/>).
    /// </summary>
    public static TcpLink Connect(string host, int port, TimeSpan timeout)
    {
        var client = new TcpClient();
        var deadline = DateTime.UtcNow + timeout;
        while (true)
        {
            try
            {
                client.Connect(host, port);
                break;
            }
            catch (SocketException) when (DateTime.UtcNow < deadline)
            {
                client.Dispose();
                client = new TcpClient();
                Thread.Sleep(200);
            }
        }
        return new TcpLink(client);
    }

    /// <summary>
    /// The port the host listens on.
    /// </summary>
    public int Port => ((IPEndPoint)listener!.LocalEndpoint).Port;

    public bool IsHost { get; }

    public uint LocalId => localId;

    public IReadOnlyCollection<uint> Users
    {
        get
        {
            if (!IsHost) return new[] { localId };
            lock (sync) return clients.Keys.Prepend(NetIds.Host).ToArray();
        }
    }

    public void Send(uint to, NetChannel channel, ReadOnlySpan<byte> data)
    {
        if (disposed || data.IsEmpty || to == localId) return;
        if (!IsHost)
        {
            if (localId != NetIds.None) Write(server!, (ushort)channel, localId, to, data);
            return;
        }
        Route(NetIds.Host, to, (ushort)channel, data);
    }

    void Route(uint from, uint to, ushort channel, ReadOnlySpan<byte> data)
    {
        Connection[] targets;
        lock (sync)
        {
            if (to == NetIds.All) targets = clients.Values.Where(c => c.Id != from).ToArray();
            else if (clients.TryGetValue(to, out var c)) targets = new[] { c };
            else targets = Array.Empty<Connection>();
        }
        foreach (var c in targets) Write(c, channel, from, to, data);
    }

    void Write(Connection c, ushort channel, uint from, uint to, ReadOnlySpan<byte> data)
    {
        var frame = new byte[4 + HeaderBytes + data.Length];
        BinaryPrimitives.WriteInt32LittleEndian(frame, HeaderBytes + data.Length);
        BinaryPrimitives.WriteUInt16LittleEndian(frame.AsSpan(4), channel);
        BinaryPrimitives.WriteUInt32LittleEndian(frame.AsSpan(6), from);
        BinaryPrimitives.WriteUInt32LittleEndian(frame.AsSpan(10), to);
        data.CopyTo(frame.AsSpan(14));
        try
        {
            lock (c.Write) c.Stream.Write(frame);
        }
        catch (Exception ex) when (ex is IOException or ObjectDisposedException or SocketException)
        {
            Lost(c, ex.Message);
        }
    }

    public bool TryReceive(out NetLinkEvent report) => inbox.TryDequeue(out report);

    public void Disconnect(uint user)
    {
        if (!IsHost)
        {
            Dispose();
            return;
        }
        Connection? c;
        lock (sync) clients.TryGetValue(user, out c);
        if (c is not null) Lost(c, "disconnected by the host");
    }

    public void Ping()
    {
        if (!IsHost) return;
        Span<byte> ping = stackalloc byte[9];
        ping[0] = PingFrame;
        BinaryPrimitives.WriteInt64LittleEndian(ping[1..], watch.ElapsedTicks);
        Route(NetIds.Host, NetIds.All, 0, ping);
    }

    public int LatencyMs(uint user) => latency.TryGetValue(user, out var ms) ? ms : 0;

    void AcceptLoop()
    {
        while (!disposed)
        {
            TcpClient client;
            try { client = listener!.AcceptTcpClient(); }
            catch (Exception) { return; }
            client.NoDelay = true;
            // a peer that stops reading is dropped after a while instead of holding the sender (the simulation at a boundary)
            client.SendTimeout = 10_000;
            Connection c;
            lock (sync)
            {
                c = new Connection(client, nextId++);
                clients[c.Id] = c;
            }
            var hello = new byte[5];
            hello[0] = Hello;
            BinaryPrimitives.WriteUInt32LittleEndian(hello.AsSpan(1), c.Id);
            Write(c, 0, NetIds.Host, c.Id, hello);
            inbox.Enqueue(new NetLinkEvent(NetLinkEventKind.Connected, c.Id));
            new Thread(() => ReadLoop(c)) { IsBackground = true, Name = $"sadk-tcp-read-{c.Id}" }.Start();
        }
    }

    void ReadLoop(Connection c)
    {
        var head = new byte[4];
        try
        {
            while (!disposed && !c.Closed)
            {
                if (!ReadExactly(c.Stream, head)) break;
                int length = BinaryPrimitives.ReadInt32LittleEndian(head);
                if (length < HeaderBytes || length > MaxFrame) throw new IOException($"a frame of {length} bytes");
                var body = new byte[length];
                if (!ReadExactly(c.Stream, body)) break;
                ushort channel = BinaryPrimitives.ReadUInt16LittleEndian(body);
                uint to = BinaryPrimitives.ReadUInt32LittleEndian(body.AsSpan(6));
                var data = body.AsSpan(HeaderBytes);
                if (channel == 0) { Control(c, data); continue; }
                // a client's frame carries the client's id: the host takes it from the connection (the sender is bound)
                uint from = IsHost ? c.Id : BinaryPrimitives.ReadUInt32LittleEndian(body.AsSpan(2));
                if (IsHost && to != NetIds.Host)
                {
                    Route(from, to, channel, data);
                    if (to != NetIds.All) continue;
                }
                inbox.Enqueue(new NetLinkEvent(NetLinkEventKind.Received, from, (NetChannel)channel, data.ToArray()));
            }
            Lost(c, "connection closed");
        }
        catch (Exception ex) when (ex is IOException or ObjectDisposedException or SocketException or InvalidOperationException)
        {
            Lost(c, ex.Message);
        }
    }

    void Control(Connection c, ReadOnlySpan<byte> data)
    {
        if (data.IsEmpty) return;
        switch (data[0])
        {
            case Hello when !IsHost && data.Length >= 5:
                localId = BinaryPrimitives.ReadUInt32LittleEndian(data[1..]);
                inbox.Enqueue(new NetLinkEvent(NetLinkEventKind.Connected, NetIds.Host));
                break;
            case PingFrame when !IsHost:
                var pong = data.ToArray();
                pong[0] = PongFrame;
                Write(c, 0, localId, NetIds.Host, pong);
                break;
            case PongFrame when IsHost && data.Length >= 9:
                long sent = BinaryPrimitives.ReadInt64LittleEndian(data[1..]);
                latency[c.Id] = Math.Max(1, (int)((watch.ElapsedTicks - sent) * 1000 / Stopwatch.Frequency));
                break;
        }
    }

    static bool ReadExactly(Stream s, byte[] buffer)
    {
        int read = 0;
        while (read < buffer.Length)
        {
            int n = s.Read(buffer, read, buffer.Length - read);
            if (n == 0) return false;
            read += n;
        }
        return true;
    }

    void Lost(Connection c, string reason)
    {
        lock (sync)
        {
            if (c.Closed) return;
            c.Closed = true;
            if (IsHost) clients.Remove(c.Id);
        }
        try { c.Client.Client.Shutdown(SocketShutdown.Send); } catch (Exception) { }
        c.Client.Close();
        if (!IsHost) localId = NetIds.None;
        if (!disposed) inbox.Enqueue(new NetLinkEvent(NetLinkEventKind.Disconnected, IsHost ? c.Id : NetIds.Host, Reason: reason));
    }

    public void Dispose()
    {
        if (disposed) return;
        disposed = true;
        listener?.Stop();
        Connection[] all;
        lock (sync)
        {
            all = clients.Values.ToArray();
            clients.Clear();
        }
        foreach (var c in all.Append(server).OfType<Connection>())
        {
            c.Closed = true;
            try { c.Client.Client.Shutdown(SocketShutdown.Send); } catch (Exception) { }
            c.Client.Close();
        }
    }
}
