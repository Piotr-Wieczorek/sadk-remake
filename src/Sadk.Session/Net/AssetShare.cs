using System.Buffers.Binary;
using System.Collections.Concurrent;
using System.IO.Compression;
using System.Security.Cryptography;
using System.Text;

namespace Sadk.Session.Net;

/// <summary>
/// What a player asks a host for (docs/remake/multiplayer.md §4): a room's map package, found by its GUID and content hash, or a
/// mod of the room's match set as the zip <c>ModPack.Pack</c> makes, found by its id, version and content hash.
/// </summary>
public enum SharedAsset : byte
{
    Map = 1,
    Mod = 2,
}

/// <summary>
/// One asset a player asks for: its kind, its key (a map's GUID in the <c>N</c> form, a mod's id), its version (a mod's; empty
/// for a map) and the first digits of its content hash (<see cref="RoomNeeds"/>), which the host's copy must start with.
/// </summary>
public sealed record AssetRequest(SharedAsset Kind, string Key, string Version, string Hash)
{
    public override string ToString() => Kind == SharedAsset.Map ? $"map {Key} ({Hash})" : $"mod {Key} {Version} ({Hash})";
}

/// <summary>
/// The host's answer to a request: the asset's bytes and its name, or the reason it is not sent (a text key the player is
/// shown, such as a mod whose author forbids passing it on).
/// </summary>
public sealed record AssetReply(byte[]? Bytes, string Name, string? Refusal = null)
{
    public static AssetReply Refuse(string reason) => new(null, "", reason);
}

/// <summary>
/// A way to send and take messages of the file channel (<see cref="NetChannel.File"/>): a host's session
/// (<c>NetSession.Files</c>), or a bare link a player holds to fetch before it joins (<see cref="LinkFiles"/>).
/// </summary>
public interface IFileEndpoint
{
    /// <summary>
    /// Sends one message to a user (a client sends to <see cref="NetIds.Host"/>).
    /// </summary>
    void Send(uint to, ReadOnlySpan<byte> data);

    /// <summary>
    /// The next message that arrived on the file channel.
    /// </summary>
    bool TryTake(out uint from, out byte[] data);

    /// <summary>
    /// Whether the user's connection stands.
    /// </summary>
    bool Reaches(uint user);
}

/// <summary>
/// A bare link as a file endpoint for a player who fetches from a host before it joins: it takes the link's reports itself and
/// says when the connection stands and when it ended.
/// </summary>
public sealed class LinkFiles(INetLink link) : IFileEndpoint, IDisposable
{
    readonly Queue<(uint, byte[])> files = new();
    readonly HashSet<uint> reached = new();

    /// <summary>
    /// A connection stands: a client's to the host, or any of a host's.
    /// </summary>
    public bool Connected => reached.Count > 0;

    /// <summary>
    /// Why a client's connection ended, else null.
    /// </summary>
    public string? Ended { get; private set; }

    public INetLink Link => link;

    /// <summary>
    /// Takes the link's reports; call it once per frame.
    /// </summary>
    public void Pump()
    {
        while (link.TryReceive(out var r))
        {
            if (r.Kind == NetLinkEventKind.Connected) reached.Add(r.From);
            else if (r.Kind == NetLinkEventKind.Disconnected)
            {
                reached.Remove(r.From);
                if (link.LocalId == NetIds.None || r.From == NetIds.Host) Ended ??= r.Reason ?? "the connection ended";
            }
            else if (r.Channel == NetChannel.File && r.Data is { } d) files.Enqueue((r.From, d));
        }
    }

    public void Send(uint to, ReadOnlySpan<byte> data) => link.Send(to, NetChannel.File, data);

    public bool Reaches(uint user) => reached.Contains(user);

    public bool TryTake(out uint from, out byte[] data)
    {
        Pump();
        if (files.TryDequeue(out var f)) { (from, data) = f; return true; }
        from = 0;
        data = Array.Empty<byte>();
        return false;
    }

    public void Dispose() => link.Dispose();
}

/// <summary>
/// The file channel's messages of assetshare (docs/remake/multiplayer.md §4). Each begins with its tag; numbers are little
/// endian, texts UTF-8 with a 16-bit length.
/// <list type="table">
/// <item><term>Request</term><description>request id, kind, key, version, hash, the offset to go on from</description></item>
/// <item><term>Header</term><description>request id, the packed length, the raw length, the raw bytes' SHA-256, the packed
/// bytes' SHA-256, the name</description></item>
/// <item><term>Chunk</term><description>request id, offset into the packed bytes, the bytes</description></item>
/// <item><term>Ack</term><description>request id, the packed bytes received so far (the host sends ahead by a window)</description></item>
/// <item><term>Refused</term><description>request id, the reason</description></item>
/// </list>
/// The packed bytes are the asset compressed once by the host (Brotli); a resumed request names the offset it holds.
/// </summary>
public static class AssetWire
{
    public const byte Request = 0x41, Header = 0x42, Chunk = 0x43, Ack = 0x44, Refused = 0x45;

    /// <summary>
    /// Whether a file channel message is assetshare's (the channel also carries a resync's world, §5).
    /// </summary>
    public static bool IsAssetShare(ReadOnlySpan<byte> data) => !data.IsEmpty && data[0] is >= Request and <= Refused;

    internal sealed class Writer
    {
        readonly List<byte> b = new();
        public Writer(byte tag) => b.Add(tag);
        public Writer U32(uint v) { Span<byte> s = stackalloc byte[4]; BinaryPrimitives.WriteUInt32LittleEndian(s, v); b.AddRange(s.ToArray()); return this; }
        public Writer I64(long v) { Span<byte> s = stackalloc byte[8]; BinaryPrimitives.WriteInt64LittleEndian(s, v); b.AddRange(s.ToArray()); return this; }
        public Writer Byte(byte v) { b.Add(v); return this; }
        public Writer Text(string t)
        {
            var bytes = Encoding.UTF8.GetBytes(t);
            int n = Math.Min(bytes.Length, ushort.MaxValue);
            b.Add((byte)n);
            b.Add((byte)(n >> 8));
            b.AddRange(bytes.AsSpan(0, n).ToArray());
            return this;
        }
        public Writer Bytes(ReadOnlySpan<byte> d) { b.AddRange(d.ToArray()); return this; }
        public byte[] Done() => b.ToArray();
    }

    /// <summary>
    /// Reads a message after its tag; a read past its end throws <see cref="InvalidDataException"/>.
    /// </summary>
    internal ref struct Reader(ReadOnlySpan<byte> data)
    {
        readonly ReadOnlySpan<byte> d = data;
        int at = 1;
        public uint U32() { var v = BinaryPrimitives.ReadUInt32LittleEndian(Take(4)); return v; }
        public long I64() { var v = BinaryPrimitives.ReadInt64LittleEndian(Take(8)); return v; }
        public byte Byte() => Take(1)[0];
        public string Text() { var n = Take(2); return Encoding.UTF8.GetString(Take(n[0] | n[1] << 8)); }
        public ReadOnlySpan<byte> Rest() => d[Math.Min(at, d.Length)..];

        ReadOnlySpan<byte> Take(int n)
        {
            if (at > d.Length - n) throw new InvalidDataException($"an assetshare message of {d.Length} bytes ends before {at + n}");
            var s = d.Slice(at, n);
            at += n;
            return s;
        }
    }

    /// <summary>
    /// The most bytes an asset or a resync's world unpacks to (1 GiB), and the most it may grow over its packed size (Brotli
    /// shrinks the game's maps, saves and mod packs far less): a length a peer writes is checked before it is allocated.
    /// </summary>
    public const long MaxRawBytes = 1L << 30, MaxRatio = 1024;

    /// <summary>
    /// The SHA-256 of bytes as lower-case hex.
    /// </summary>
    public static string Sha256(ReadOnlySpan<byte> bytes) => Convert.ToHexStringLower(SHA256.HashData(bytes));

    internal static byte[] Pack(byte[] raw)
    {
        using var ms = new MemoryStream();
        using (var brotli = new BrotliStream(ms, CompressionLevel.Optimal, leaveOpen: true)) brotli.Write(raw);
        return ms.ToArray();
    }

    /// <summary>
    /// The bytes <paramref name="packed"/> unpacks to, exactly <paramref name="rawLength"/> of them; a length beyond
    /// <see cref="MaxRawBytes"/> or <see cref="MaxRatio"/> times the packed size is refused (<see cref="InvalidDataException"/>)
    /// before anything is allocated.
    /// </summary>
    public static byte[] Unpack(byte[] packed, long rawLength)
    {
        if (rawLength < 0 || rawLength > MaxRawBytes || rawLength > packed.LongLength * MaxRatio)
            throw new InvalidDataException($"{packed.Length} packed bytes said to unpack to {rawLength}");
        using var input = new MemoryStream(packed);
        using var brotli = new BrotliStream(input, CompressionMode.Decompress);
        var raw = new byte[rawLength];
        brotli.ReadExactly(raw);
        return raw;
    }
}

/// <summary>
/// The host's side of assetshare (docs/remake/multiplayer.md §4): answers the requests that arrive on its file channel with what
/// its provider finds (<see cref="RoomAssets"/>), compressed once per asset and sent in chunks of <see cref="ChunkBytes"/> by offset, at most
/// <see cref="Window"/> chunks ahead of what the player acknowledged, so a transfer neither floods the link nor holds the lockstep
/// back. Pump it once per frame on the thread that owns the endpoint.
/// </summary>
public sealed class AssetServer
{
    /// <summary>
    /// Bytes per chunk (the remake's own design value: a dozen datagrams each).
    /// </summary>
    public int ChunkBytes { get; init; } = 16 * 1024;

    /// <summary>
    /// Chunks sent ahead of the player's acknowledgement; the player acknowledges every <see cref="AssetFetcher.AckBytes"/>, which must
    /// be less.
    /// </summary>
    public int Window { get; init; } = 16;

    readonly IFileEndpoint files;
    readonly Func<AssetRequest, AssetReply> provider;
    readonly Dictionary<AssetRequest, (byte[] Packed, long Raw, string RawHash, string PackedHash, string Name)> packed = new();
    readonly List<Transfer> transfers = new();

    sealed class Transfer(uint to, uint id, byte[] data, long acked)
    {
        public readonly uint To = to, Id = id;
        public readonly byte[] Data = data;
        public long Sent = acked, Acked = acked;
    }

    public AssetServer(IFileEndpoint files, Func<AssetRequest, AssetReply> provider)
    {
        this.files = files;
        this.provider = provider;
    }

    /// <summary>
    /// What the server was asked for so far and what it answered: the log of a host.
    /// </summary>
    public List<string> Log { get; } = new();

    /// <summary>
    /// The transfers under way.
    /// </summary>
    public int Active => transfers.Count;

    /// <summary>
    /// Answers what arrived and sends what the windows allow.
    /// </summary>
    public void Pump(IEnumerable<(uint From, byte[] Data)>? arrived = null)
    {
        foreach (var (from, data) in arrived ?? Drain()) Handle(from, data);
        foreach (var t in transfers.ToArray())
        {
            if (!files.Reaches(t.To)) { transfers.Remove(t); continue; }
            while (t.Sent < t.Data.Length && t.Sent - t.Acked < (long)ChunkBytes * Window)
            {
                int n = (int)Math.Min(ChunkBytes, t.Data.Length - t.Sent);
                files.Send(t.To, new AssetWire.Writer(AssetWire.Chunk).U32(t.Id).I64(t.Sent).Bytes(t.Data.AsSpan((int)t.Sent, n)).Done());
                t.Sent += n;
            }
            if (t.Acked >= t.Data.Length) transfers.Remove(t);
        }
    }

    List<(uint, byte[])> Drain()
    {
        var list = new List<(uint, byte[])>();
        while (files.TryTake(out var from, out var data)) list.Add((from, data));
        return list;
    }

    /// <summary>
    /// One message of the file channel; false when it is not assetshare's.
    /// </summary>
    public bool Handle(uint from, byte[] data)
    {
        if (!AssetWire.IsAssetShare(data)) return false;
        try
        {
            var r = new AssetWire.Reader(data);
            switch (data[0])
            {
                case AssetWire.Request:
                {
                    uint id = r.U32();
                    var request = new AssetRequest((SharedAsset)r.Byte(), r.Text(), r.Text(), r.Text());
                    long offset = r.I64();
                    Serve(from, id, request, offset);
                    break;
                }
                case AssetWire.Ack:
                {
                    uint id = r.U32();
                    long got = r.I64();
                    foreach (var t in transfers) if (t.To == from && t.Id == id) t.Acked = Math.Max(t.Acked, got);
                    break;
                }
            }
        }
        catch (InvalidDataException) { Log.Add($"{from:x8}: a message that does not read"); }
        return true;
    }

    void Serve(uint to, uint id, AssetRequest request, long offset)
    {
        if (!packed.TryGetValue(request, out var p))
        {
            AssetReply reply;
            try { reply = provider(request); }
            catch (Exception e) when (e is IOException or InvalidDataException or UnauthorizedAccessException) { reply = AssetReply.Refuse(e.Message); }
            if (reply.Bytes is not { } raw)
            {
                Log.Add($"{to:x8} asked for {request}: refused ({reply.Refusal})");
                files.Send(to, new AssetWire.Writer(AssetWire.Refused).U32(id).Text(reply.Refusal ?? "").Done());
                return;
            }
            var bytes = AssetWire.Pack(raw);
            packed[request] = p = (bytes, raw.Length, AssetWire.Sha256(raw), AssetWire.Sha256(bytes), reply.Name);
        }
        offset = Math.Clamp(offset, 0, p.Packed.Length);
        Log.Add($"{to:x8} asked for {request}: {p.Name}, {p.Raw} bytes ({p.Packed.Length} packed){(offset > 0 ? $", from {offset}" : "")}");
        transfers.RemoveAll(t => t.To == to && t.Id == id);
        files.Send(to, new AssetWire.Writer(AssetWire.Header).U32(id).I64(p.Packed.Length).I64(p.Raw).Text(p.RawHash).Text(p.PackedHash).Text(p.Name).Done());
        transfers.Add(new Transfer(to, id, p.Packed, offset));
    }
}

/// <summary>
/// The player's side of assetshare (docs/remake/multiplayer.md §4): asks the host for each asset in turn on the file channel,
/// keeps what arrived in a part file beside the target (<c>.part</c>, with the packed bytes' hash in <c>.part.hash</c>), so a
/// transfer that broke goes on from there with the next request, and checks the whole against its SHA-256. Pump it once per
/// frame on the thread that owns the endpoint.
/// </summary>
public sealed class AssetFetcher
{
    readonly IFileEndpoint files;
    readonly Queue<(AssetRequest Request, string PartFile)> queue = new();
    readonly List<AssetResult> done = new();
    uint nextId = 1;
    Current? current;

    sealed class Current(uint id, AssetRequest request, string partFile)
    {
        public readonly uint Id = id;
        public readonly AssetRequest Request = request;
        public readonly string PartFile = partFile;
        public long Total = -1, Raw, Asked;
        public string RawHash = "", PackedHash = "", Name = "";
        public FileStream? Part;
        public long LastAck;
    }

    /// <param name="files">the endpoint to the host</param>
    public AssetFetcher(IFileEndpoint files) => this.files = files;

    /// <summary>
    /// The bytes after which the fetcher acknowledges what it has; less than the host's window (<see cref="AssetServer.Window"/>).
    /// </summary>
    public int AckBytes { get; init; } = 64 * 1024;

    /// <summary>
    /// Asks for an asset; <paramref name="partFile"/> is where its bytes gather while they arrive (kept when the transfer breaks).
    /// </summary>
    public void Fetch(AssetRequest request, string partFile) => queue.Enqueue((request, partFile));

    /// <summary>
    /// What came in: each asset's bytes or why not, in the order asked.
    /// </summary>
    public IReadOnlyList<AssetResult> Results => done;

    /// <summary>
    /// Nothing is asked for any more.
    /// </summary>
    public bool Finished => current is null && queue.Count == 0;

    /// <summary>
    /// The asset under way, its name and how far it got (bytes of the packed whole), null between two.
    /// </summary>
    public (string Name, long Got, long Total)? Progress => current is { } c ? (c.Name.Length > 0 ? c.Name : c.Request.ToString(), c.Part?.Length ?? 0, c.Total) : null;

    /// <summary>
    /// Sends the next request, takes what arrived, acknowledges it. Only the host answers: what another peer sends on the file
    /// channel is dropped, and a message that does not read is dropped too.
    /// </summary>
    public void Pump()
    {
        if (current is null && queue.TryDequeue(out var next)) Start(next.Request, next.PartFile);
        while (files.TryTake(out uint from, out var data))
        {
            if (from != NetIds.Host) continue;
            try { Handle(data); }
            catch (InvalidDataException) { }
        }
    }

    void Start(AssetRequest request, string partFile)
    {
        var c = current = new Current(nextId++, request, partFile);
        Directory.CreateDirectory(Path.GetDirectoryName(Path.GetFullPath(partFile))!);
        c.Asked = File.Exists(partFile) && File.Exists(partFile + ".hash") ? new FileInfo(partFile).Length : 0;
        Ask(c, c.Asked);
    }

    void Handle(byte[] data)
    {
        if (!AssetWire.IsAssetShare(data) || current is not { } c) return;
        var r = new AssetWire.Reader(data);
        uint id = r.U32();
        if (id != c.Id) return;
        switch (data[0])
        {
            case AssetWire.Refused:
                Finish(new AssetResult(c.Request, null, c.Name, r.Text()), keepPart: false);
                return;
            case AssetWire.Header:
                c.Total = r.I64();
                c.Raw = r.I64();
                if (c.Total < 0 || c.Total > AssetWire.MaxRawBytes || c.Raw < 0 || c.Raw > AssetWire.MaxRawBytes)
                {
                    Finish(new AssetResult(c.Request, null, c.Name, $"the host announced {c.Total} bytes for {c.Raw}"), keepPart: false);
                    return;
                }
                c.RawHash = r.Text();
                c.PackedHash = r.Text();
                c.Name = r.Text();
                var hashFile = c.PartFile + ".hash";
                // the host goes on from the offset asked: a part of the same packing that long; anything else starts again
                bool resume = c.Asked > 0 && File.Exists(hashFile) && File.ReadAllText(hashFile).Trim() == c.PackedHash
                              && File.Exists(c.PartFile) && new FileInfo(c.PartFile).Length == c.Asked;
                c.Part?.Dispose();
                c.Part = new FileStream(c.PartFile, resume ? FileMode.Open : FileMode.Create, FileAccess.ReadWrite);
                c.Part.Seek(0, SeekOrigin.End);
                File.WriteAllText(hashFile, c.PackedHash);
                c.LastAck = c.Part.Length;
                if (!resume && c.Asked > 0)
                {
                    c.Asked = 0;
                    Ask(c, 0);
                    return;
                }
                CheckDone(c);
                return;
            case AssetWire.Chunk:
                long offset = r.I64();
                var bytes = r.Rest();
                if (c.Part is null || offset != c.Part.Length || offset + bytes.Length > c.Total) return;
                c.Part.Write(bytes);
                if (c.Part.Length - c.LastAck >= AckBytes || c.Part.Length == c.Total)
                {
                    c.LastAck = c.Part.Length;
                    files.Send(NetIds.Host, new AssetWire.Writer(AssetWire.Ack).U32(c.Id).I64(c.Part.Length).Done());
                }
                CheckDone(c);
                return;
        }
    }

    void Ask(Current c, long offset) =>
        files.Send(NetIds.Host, new AssetWire.Writer(AssetWire.Request).U32(c.Id).Byte((byte)c.Request.Kind).Text(c.Request.Key).Text(c.Request.Version)
            .Text(c.Request.Hash).I64(offset).Done());

    void CheckDone(Current c)
    {
        if (c.Part is null || c.Total < 0 || c.Part.Length < c.Total) return;
        c.Part.Flush();
        c.Part.Position = 0;
        var packed = new byte[c.Part.Length];
        c.Part.ReadExactly(packed);
        if (AssetWire.Sha256(packed) != c.PackedHash)
        {
            Finish(new AssetResult(c.Request, null, c.Name, "the transfer arrived damaged"), keepPart: false);
            return;
        }
        byte[] raw;
        try { raw = AssetWire.Unpack(packed, c.Raw); }
        catch (Exception e) when (e is InvalidDataException or IOException or EndOfStreamException)
        {
            Finish(new AssetResult(c.Request, null, c.Name, "the transfer does not unpack: " + e.Message), keepPart: false);
            return;
        }
        Finish(AssetWire.Sha256(raw) == c.RawHash
            ? new AssetResult(c.Request, raw, c.Name, null)
            : new AssetResult(c.Request, null, c.Name, "the transfer arrived damaged"), keepPart: false);
    }

    void Finish(AssetResult result, bool keepPart)
    {
        var c = current!;
        c.Part?.Dispose();
        if (!keepPart)
        {
            File.Delete(c.PartFile);
            File.Delete(c.PartFile + ".hash");
        }
        done.Add(result);
        current = null;
    }

    /// <summary>
    /// The connection ended: the asset under way keeps its part file for the next attempt; it and the ones not asked for yet end
    /// with the reason.
    /// </summary>
    public void Fail(string reason)
    {
        if (current is { } c)
        {
            c.Part?.Dispose();
            done.Add(new AssetResult(c.Request, null, c.Name, reason));
            current = null;
        }
        while (queue.TryDequeue(out var q)) done.Add(new AssetResult(q.Request, null, "", reason));
    }
}

/// <summary>
/// One asset as it came in: its bytes and the host's name for it, or why it did not come (<see cref="Refusal"/>).
/// </summary>
public sealed record AssetResult(AssetRequest Request, byte[]? Bytes, string Name, string? Refusal);
