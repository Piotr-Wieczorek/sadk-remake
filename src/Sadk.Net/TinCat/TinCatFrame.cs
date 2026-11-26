using System.Buffers.Binary;

namespace Sadk.Net.TinCat;

/// <summary>
/// TinCat TCP kernel frame types (<c>PROGFLOW_NET::ProcessMessages</c> T 100012f0,
/// <c>docs/sim/lan-and-transport.md</c> §3.9, <c>docs/message-catalog.md</c> "TinCat frame") [known][PROVEN].
/// </summary>
public enum TinCatFrameType : uint
{
    /// <summary>Time sync (1): logged only, no handler [known].</summary>
    TimeSync = 1,

    /// <summary>Application data (2): payload starts with <c>u16 moduleId, u16 msgType</c> [known][PROVEN].</summary>
    CustomData = 2,

    /// <summary>Client-to-server logon handshake (3): 0x34-byte <see cref="TinCatHandshake"/> payload [known][PROVEN].</summary>
    LogMeOn = 3,

    /// <summary>Client-to-server logoff request (4) [known].</summary>
    LogMeOff = 4,

    /// <summary>Server-to-client logon acceptance (5): 0x34-byte <see cref="TinCatHandshake"/> carrying assigned net id [known][PROVEN].</summary>
    LogonAccepted = 5,

    /// <summary>Server-to-client logoff acknowledgement (6) [known].</summary>
    LogoffAccepted = 6,

    /// <summary>Client-to-server keep-alive (0xB): 2 meaningless bytes, needs no reply [known][PROVEN].</summary>
    StayingAlive = 0xB,

    /// <summary>TinCat native file frame (0xC): unused by SAdK [known].</summary>
    File = 0xC,

    /// <summary>Group data frame (0xE): stubbed in <c>tincat3.dll</c>, unused by SAdK [known].</summary>
    GroupData = 0xE,
}

/// <summary>
/// A 28-byte TinCat TCP frame header (<c>NET_SendPacket</c> T 100325e0, <c>NET_ReceivePacket</c> T 10032670) [known][PROVEN].
/// </summary>
/// <param name="Magic">Must be <see cref="TinCatConstants.FrameMagic"/> (<c>0xDABAFBEF</c>).</param>
/// <param name="From">Sender net id (<see cref="TinCatConstants.ServerId"/> on server, assigned id on client).</param>
/// <param name="To">Destination net id (recipient id, <see cref="TinCatConstants.ServerId"/>, <see cref="TinCatConstants.AllUsersId"/>, or <see cref="TinCatConstants.LocalId"/>).</param>
/// <param name="Type">Kernel frame type.</param>
/// <param name="Reserved">Unused 5th header dword (remake always sends 0 and ignores on receipt).</param>
/// <param name="PayloadSize">Byte length of the payload that follows the 28-byte header.</param>
/// <param name="Checksum"><see cref="TinCatCrc32"/> of the payload bytes.</param>
public readonly record struct TinCatFrameHeader(
    uint Magic,
    uint From,
    uint To,
    TinCatFrameType Type,
    uint Reserved,
    uint PayloadSize,
    uint Checksum)
{
    /// <summary>
    /// Writes this 28-byte header in little-endian wire order.
    /// </summary>
    public void WriteTo(Span<byte> destination)
    {
        if (destination.Length < TinCatConstants.FrameHeaderSize)
            throw new ArgumentException($"Header buffer must be at least {TinCatConstants.FrameHeaderSize} bytes.", nameof(destination));
        BinaryPrimitives.WriteUInt32LittleEndian(destination[0..4], Magic);
        BinaryPrimitives.WriteUInt32LittleEndian(destination[4..8], From);
        BinaryPrimitives.WriteUInt32LittleEndian(destination[8..12], To);
        BinaryPrimitives.WriteUInt32LittleEndian(destination[12..16], (uint)Type);
        BinaryPrimitives.WriteUInt32LittleEndian(destination[16..20], Reserved);
        BinaryPrimitives.WriteUInt32LittleEndian(destination[20..24], PayloadSize);
        BinaryPrimitives.WriteUInt32LittleEndian(destination[24..28], Checksum);
    }

    /// <summary>
    /// Parses a 28-byte little-endian header.
    /// </summary>
    public static TinCatFrameHeader ReadFrom(ReadOnlySpan<byte> source)
    {
        if (source.Length < TinCatConstants.FrameHeaderSize)
            throw new ArgumentException($"Header span must be at least {TinCatConstants.FrameHeaderSize} bytes.", nameof(source));
        return new TinCatFrameHeader(
            Magic: BinaryPrimitives.ReadUInt32LittleEndian(source[0..4]),
            From: BinaryPrimitives.ReadUInt32LittleEndian(source[4..8]),
            To: BinaryPrimitives.ReadUInt32LittleEndian(source[8..12]),
            Type: (TinCatFrameType)BinaryPrimitives.ReadUInt32LittleEndian(source[12..16]),
            Reserved: BinaryPrimitives.ReadUInt32LittleEndian(source[16..20]),
            PayloadSize: BinaryPrimitives.ReadUInt32LittleEndian(source[20..24]),
            Checksum: BinaryPrimitives.ReadUInt32LittleEndian(source[24..28]));
    }
}

/// <summary>
/// A complete TinCat TCP frame (28-byte header + payload).
/// </summary>
public readonly record struct TinCatFrame(TinCatFrameHeader Header, byte[] Payload)
{
    /// <summary>
    /// Builds a frame with <see cref="TinCatConstants.FrameMagic"/> and the computed <see cref="TinCatCrc32"/>.
    /// </summary>
    public static TinCatFrame Create(uint from, uint to, TinCatFrameType type, byte[] payload, uint reserved = 0)
    {
        var header = new TinCatFrameHeader(
            TinCatConstants.FrameMagic,
            from,
            to,
            type,
            reserved,
            (uint)payload.Length,
            TinCatCrc32.Compute(payload));
        return new TinCatFrame(header, payload);
    }

    /// <summary>
    /// Serialises header + payload into one contiguous byte array.
    /// </summary>
    public byte[] ToBytes()
    {
        var buffer = new byte[TinCatConstants.FrameHeaderSize + Payload.Length];
        Header.WriteTo(buffer);
        Payload.CopyTo(buffer, TinCatConstants.FrameHeaderSize);
        return buffer;
    }

    /// <summary>
    /// Parses and validates a single frame from a complete buffer (magic, length, CRC-32).
    /// </summary>
    public static TinCatFrame Parse(ReadOnlySpan<byte> data, int maxPayloadSize = TinCatConstants.DefaultMaxPayloadSize)
    {
        if (data.Length < TinCatConstants.FrameHeaderSize)
            throw new InvalidDataException($"TinCat frame truncated: {data.Length} bytes (need {TinCatConstants.FrameHeaderSize}).");
        var header = TinCatFrameHeader.ReadFrom(data);
        ValidateHeader(header, maxPayloadSize);
        int expectedTotal = TinCatConstants.FrameHeaderSize + (int)header.PayloadSize;
        if (data.Length < expectedTotal)
            throw new InvalidDataException($"TinCat payload truncated: have {data.Length - TinCatConstants.FrameHeaderSize}, header announces {header.PayloadSize}.");
        var payload = data.Slice(TinCatConstants.FrameHeaderSize, (int)header.PayloadSize).ToArray();
        ValidateCrc(header, payload);
        return new TinCatFrame(header, payload);
    }

    /// <summary>
    /// Writes a frame to <paramref name="stream"/> in <see cref="TinCatConstants.DefaultChunkSize"/>-byte chunks
    /// (<c>NET_SendPacket</c> T 100325e0).
    /// </summary>
    public static void WriteToStream(Stream stream, uint from, uint to, TinCatFrameType type, ReadOnlySpan<byte> payload, uint reserved = 0)
    {
        var header = new TinCatFrameHeader(
            TinCatConstants.FrameMagic,
            from,
            to,
            type,
            reserved,
            (uint)payload.Length,
            TinCatCrc32.Compute(payload));
        var headerBytes = new byte[TinCatConstants.FrameHeaderSize];
        header.WriteTo(headerBytes);
        stream.Write(headerBytes, 0, headerBytes.Length);

        int offset = 0;
        while (offset < payload.Length)
        {
            int chunk = Math.Min(TinCatConstants.DefaultChunkSize, payload.Length - offset);
            stream.Write(payload.Slice(offset, chunk));
            offset += chunk;
        }
    }

    /// <summary>
    /// Reads one frame from <paramref name="stream"/>, verifying magic, size cap and <see cref="TinCatCrc32"/>.
    /// Returns <see langword="null"/> on a clean end-of-stream before the first header byte.
    /// </summary>
    public static TinCatFrame? ReadFromStream(Stream stream, int maxPayloadSize = TinCatConstants.DefaultMaxPayloadSize)
    {
        var headerBuf = new byte[TinCatConstants.FrameHeaderSize];
        int first = stream.Read(headerBuf, 0, headerBuf.Length);
        if (first == 0) return null;
        if (!ReadRemainder(stream, headerBuf, first))
            throw new EndOfStreamException("Connection closed mid-TinCat frame header.");

        var header = TinCatFrameHeader.ReadFrom(headerBuf);
        ValidateHeader(header, maxPayloadSize);

        // the buffer grows with the data that arrives, so a header announcing a large payload allocates nothing up front
        int size = (int)header.PayloadSize;
        var payload = size == 0 ? Array.Empty<byte>() : new byte[Math.Min(size, TinCatConstants.DefaultChunkSize * 16)];
        int offset = 0;
        while (offset < size)
        {
            if (offset == payload.Length) Array.Resize(ref payload, (int)Math.Min(size, 2L * payload.Length));
            int chunk = Math.Min(TinCatConstants.DefaultChunkSize, payload.Length - offset);
            int n = stream.Read(payload, offset, chunk);
            if (n == 0) throw new EndOfStreamException($"Connection closed mid-TinCat payload ({offset}/{size} bytes).");
            offset += n;
        }
        ValidateCrc(header, payload);
        return new TinCatFrame(header, payload);
    }

    static bool ReadRemainder(Stream stream, byte[] buffer, int alreadyRead)
    {
        int read = alreadyRead;
        while (read < buffer.Length)
        {
            int n = stream.Read(buffer, read, buffer.Length - read);
            if (n == 0) return false;
            read += n;
        }
        return true;
    }

    static void ValidateHeader(TinCatFrameHeader header, int maxPayloadSize)
    {
        if (header.Magic != TinCatConstants.FrameMagic)
            throw new InvalidDataException($"Invalid TinCat frame magic 0x{header.Magic:X8} (expected 0x{TinCatConstants.FrameMagic:X8}).");
        if (header.PayloadSize > (uint)maxPayloadSize)
            throw new InvalidDataException($"TinCat payload size {header.PayloadSize} exceeds limit {maxPayloadSize}.");
    }

    static void ValidateCrc(TinCatFrameHeader header, ReadOnlySpan<byte> payload)
    {
        uint computed = TinCatCrc32.Compute(payload);
        if (computed != header.Checksum)
            throw new InvalidDataException($"TinCat CRC mismatch: header 0x{header.Checksum:X8}, computed 0x{computed:X8}.");
    }
}

/// <summary>
/// The 52-byte (<c>0x34</c>) payload of <see cref="TinCatFrameType.LogMeOn"/> (3) and
/// <see cref="TinCatFrameType.LogonAccepted"/> (5) (<c>KRNL_SendLogonRequest</c> T 10004660,
/// <c>KRNL_LogClientOn</c> T 10005a60, <c>KRNL_OnLogonAccepted</c> T 10004d90,
/// <c>NETUSR_SetUserAddr</c> T 10006210) [known][PROVEN].
/// </summary>
/// <param name="Magic"><c>0xDABAFBEF</c>.</param>
/// <param name="UserId"><c>0xEFFFFFEE</c> in <c>LOGMEON</c>; the server-assigned net id in <c>LOGONACCEPTED</c>.</param>
/// <param name="Name">Up to 31 characters (32-byte NUL-padded field; client default <c>"user"</c>).</param>
/// <param name="Password">Up to 7 characters (8-byte NUL-padded field; client sends <c>"passwor"</c>, server replies <c>"-"</c>).</param>
/// <param name="Flags">Flags dword (client sets bit 0 = 1).</param>
public readonly record struct TinCatHandshake(
    uint Magic,
    uint UserId,
    string Name,
    string Password,
    uint Flags)
{
    /// <summary>
    /// Creates a standard client <c>LOGMEON</c> payload matching <c>KRNL_SendLogonRequest</c> (T 10004660).
    /// </summary>
    public static TinCatHandshake ClientRequest(
        string name = TinCatConstants.DefaultLogonName,
        string password = TinCatConstants.DefaultLogonPassword,
        uint flags = 1) =>
        new(TinCatConstants.FrameMagic, TinCatConstants.NoId, name, password, flags);

    /// <summary>
    /// Creates a standard server <c>LOGONACCEPTED</c> payload matching <c>KRNL_LogClientOn</c> (T 10005a60).
    /// </summary>
    public static TinCatHandshake ServerAccept(uint assignedUserId, string name, uint flags = 1) =>
        new(TinCatConstants.FrameMagic, assignedUserId, name, TinCatConstants.ServerLogonReplyPassword, flags);

    /// <summary>
    /// Encodes the 52-byte handshake payload.
    /// </summary>
    public byte[] ToBytes()
    {
        var buf = new byte[TinCatConstants.HandshakePayloadSize];
        BinaryPrimitives.WriteUInt32LittleEndian(buf.AsSpan(0, 4), Magic);
        BinaryPrimitives.WriteUInt32LittleEndian(buf.AsSpan(4, 4), UserId);
        WriteFixedString(buf.AsSpan(8, TinCatConstants.HandshakeNameSize), Name);
        WriteFixedString(buf.AsSpan(40, TinCatConstants.HandshakePasswordSize), Password);
        BinaryPrimitives.WriteUInt32LittleEndian(buf.AsSpan(48, 4), Flags);
        return buf;
    }

    /// <summary>
    /// Decodes a 52-byte handshake payload.
    /// </summary>
    public static TinCatHandshake Parse(ReadOnlySpan<byte> payload)
    {
        if (payload.Length < TinCatConstants.HandshakePayloadSize)
            throw new InvalidDataException($"TinCat handshake payload too short: {payload.Length} bytes (need {TinCatConstants.HandshakePayloadSize}).");
        uint magic = BinaryPrimitives.ReadUInt32LittleEndian(payload[0..4]);
        uint userId = BinaryPrimitives.ReadUInt32LittleEndian(payload[4..8]);
        string name = ReadFixedString(payload.Slice(8, TinCatConstants.HandshakeNameSize));
        string password = ReadFixedString(payload.Slice(40, TinCatConstants.HandshakePasswordSize));
        uint flags = BinaryPrimitives.ReadUInt32LittleEndian(payload[48..52]);
        return new TinCatHandshake(magic, userId, name, password, flags);
    }

    internal static void WriteFixedString(Span<byte> field, string? value)
    {
        field.Clear();
        if (string.IsNullOrEmpty(value)) return;
        var bytes = TinCatConstants.WireEncoding.GetBytes(value);
        int count = Math.Min(bytes.Length, field.Length - 1);
        bytes.AsSpan(0, count).CopyTo(field);
    }

    internal static string ReadFixedString(ReadOnlySpan<byte> field)
    {
        int nul = field.IndexOf((byte)0);
        var slice = nul >= 0 ? field[..nul] : field;
        return TinCatConstants.WireEncoding.GetString(slice);
    }
}

/// <summary>
/// Application payload prefix inside a <see cref="TinCatFrameType.CustomData"/> frame
/// (<c>TinCat_BuildModulePayload</c> T 10006a80, <c>TinCat_CTRL::Received_Data</c> T 1000aa80):
/// <c>u16 moduleId</c>, <c>u16 msgType</c>, followed by the message body [known][PROVEN].
/// </summary>
public static class TinCatModulePayload
{
    /// <summary>Size of the module header (<c>u16 moduleId + u16 msgType</c>).</summary>
    public const int PrefixSize = 4;

    /// <summary>
    /// Wraps <paramref name="body"/> with the 4-byte <c>{moduleId, msgType}</c> prefix.
    /// </summary>
    public static byte[] Wrap(ushort moduleId, ushort messageType, ReadOnlySpan<byte> body)
    {
        var result = new byte[PrefixSize + body.Length];
        BinaryPrimitives.WriteUInt16LittleEndian(result.AsSpan(0, 2), moduleId);
        BinaryPrimitives.WriteUInt16LittleEndian(result.AsSpan(2, 2), messageType);
        body.CopyTo(result.AsSpan(PrefixSize));
        return result;
    }

    /// <summary>
    /// Unwraps the 4-byte prefix from a <see cref="TinCatFrameType.CustomData"/> payload.
    /// </summary>
    public static bool TryUnwrap(ReadOnlySpan<byte> payload, out ushort moduleId, out ushort messageType, out ReadOnlySpan<byte> body)
    {
        if (payload.Length < PrefixSize)
        {
            moduleId = 0;
            messageType = 0;
            body = default;
            return false;
        }
        moduleId = BinaryPrimitives.ReadUInt16LittleEndian(payload[0..2]);
        messageType = BinaryPrimitives.ReadUInt16LittleEndian(payload[2..4]);
        body = payload[PrefixSize..];
        return true;
    }
}
