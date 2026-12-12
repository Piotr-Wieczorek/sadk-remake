using System.Buffers.Binary;
using System.Net;
using Sadk.Net.TinCat;

namespace Sadk.Net.Lan;

/// <summary>
/// One LAN game record (<c>ai::network::BCGameInfo</c>, <c>Serialize</c> S 00419330, <c>Deserialize</c> S 004194a0;
/// <c>docs/sim/lan-and-transport.md</c> §2.3, §3.3) [known].
/// </summary>
public sealed record LanGameInfo
{
    /// <summary>Local server id assigned by the client browser (-1 on the wire from host).</summary>
    public int ServerId { get; init; } = -1;

    /// <summary>Session game name (<c>EventGameInformation +0x1d8</c>).</summary>
    public string GameName { get; init; } = "";

    /// <summary>Session map name (<c>EventGameInformation +0x208</c>).</summary>
    public string MapName { get; init; } = "";

    /// <summary>Number of currently connected human players (<c>CountConnectedHumans</c> S 004133c0).</summary>
    public int ConnectedHumans { get; init; }

    /// <summary>Maximum players for the session (<c>GetMaxPlayers</c> S 00412fc0).</summary>
    public int MaxPlayers { get; init; }

    /// <summary>Host IPv4 address (set from the UDP reply's source address on the client).</summary>
    public IPAddress? HostAddress { get; init; }

    /// <summary>TCP <c>gamePort</c> to connect to (default 5479).</summary>
    public int GamePort { get; init; } = TinCatConstants.DefaultGamePort;

    /// <summary>Optional trailing string (empty in the original host; a remake's says what its room needs).</summary>
    public string Trailing { get; init; } = "";

    /// <summary>
    /// Serialises this record as <c>ai::network::BCGameInfo::Serialize</c> (S 00419330) [known]:
    /// <c>serverId, gameName, mapName, connectedHumans, maxPlayers, ip[4], gamePort, trailing</c>
    /// using NComm u16-length strings (no NUL terminator).
    /// </summary>
    public byte[] Serialize()
    {
        var gameBytes = TinCatConstants.WireEncoding.GetBytes(GameName ?? "");
        var mapBytes = TinCatConstants.WireEncoding.GetBytes(MapName ?? "");
        var trailBytes = TinCatConstants.WireEncoding.GetBytes(Trailing ?? "");

        int total = 4 + (2 + gameBytes.Length) + (2 + mapBytes.Length) + 4 + 4 + 16 + 4 + (2 + trailBytes.Length);
        var buf = new byte[total];
        int p = 0;

        BinaryPrimitives.WriteInt32LittleEndian(buf.AsSpan(p, 4), ServerId); p += 4;
        WriteNCommString(buf, ref p, gameBytes);
        WriteNCommString(buf, ref p, mapBytes);
        BinaryPrimitives.WriteInt32LittleEndian(buf.AsSpan(p, 4), ConnectedHumans); p += 4;
        BinaryPrimitives.WriteInt32LittleEndian(buf.AsSpan(p, 4), MaxPlayers); p += 4;

        var octets = HostAddress?.GetAddressBytes();
        for (int i = 0; i < 4; i++)
        {
            int v = octets is { Length: 4 } ? octets[i] : -1;
            BinaryPrimitives.WriteInt32LittleEndian(buf.AsSpan(p, 4), v);
            p += 4;
        }

        BinaryPrimitives.WriteInt32LittleEndian(buf.AsSpan(p, 4), GamePort); p += 4;
        WriteNCommString(buf, ref p, trailBytes);
        return buf;
    }

    /// <summary>
    /// Deserialises a <c>BCGameInfo</c> payload (<c>Deserialize</c> S 004194a0) [known].
    /// </summary>
    public static LanGameInfo Deserialize(ReadOnlySpan<byte> data)
    {
        int p = 0;
        int serverId = ReadInt32(data, ref p);
        string gameName = ReadNCommString(data, ref p);
        string mapName = ReadNCommString(data, ref p);
        int connectedHumans = ReadInt32(data, ref p);
        int maxPlayers = ReadInt32(data, ref p);

        int[] octets = new int[4];
        bool validIp = true;
        for (int i = 0; i < 4; i++)
        {
            octets[i] = ReadInt32(data, ref p);
            if (octets[i] is < 0 or > 255) validIp = false;
        }
        IPAddress? address = validIp
            ? new IPAddress(new[] { (byte)octets[0], (byte)octets[1], (byte)octets[2], (byte)octets[3] })
            : null;

        int gamePort = ReadInt32(data, ref p);
        string trailing = p < data.Length ? ReadNCommString(data, ref p) : "";

        return new LanGameInfo
        {
            ServerId = serverId,
            GameName = gameName,
            MapName = mapName,
            ConnectedHumans = connectedHumans,
            MaxPlayers = maxPlayers,
            HostAddress = address,
            GamePort = gamePort,
            Trailing = trailing,
        };
    }

    static void WriteNCommString(byte[] buf, ref int pos, byte[] encoded)
    {
        if (encoded.Length > short.MaxValue)
            throw new ArgumentException("NComm string exceeds 32767 bytes.");
        BinaryPrimitives.WriteUInt16LittleEndian(buf.AsSpan(pos, 2), (ushort)encoded.Length);
        pos += 2;
        encoded.CopyTo(buf, pos);
        pos += encoded.Length;
    }

    static int ReadInt32(ReadOnlySpan<byte> data, ref int pos)
    {
        if (pos + 4 > data.Length) throw new InvalidDataException("BCGameInfo payload truncated.");
        int v = BinaryPrimitives.ReadInt32LittleEndian(data.Slice(pos, 4));
        pos += 4;
        return v;
    }

    static string ReadNCommString(ReadOnlySpan<byte> data, ref int pos)
    {
        if (pos + 2 > data.Length) return "";
        int len = BinaryPrimitives.ReadInt16LittleEndian(data.Slice(pos, 2));
        pos += 2;
        if (len <= 0) return "";
        if (pos + len > data.Length) throw new InvalidDataException($"BCGameInfo string length {len} overruns payload.");
        string s = TinCatConstants.WireEncoding.GetString(data.Slice(pos, len));
        pos += len;
        return s;
    }
}

/// <summary>
/// Wire encoding for TinCat UDP broadcast datagrams (<c>NET_BCastSend</c> T 10032fd0, <c>NET_BCastReceive</c>
/// T 10033140, <c>TinCatBCast_ClientRequestList</c> T 1000c510, <c>TinCatBCast_ServerPoll</c> T 1000c1c0;
/// <c>docs/sim/lan-and-transport.md</c> §3.3) [known].
/// </summary>
public static class TinCatBroadcastWire
{
    /// <summary>
    /// Wraps <paramref name="payload"/> in the 12-byte TinCat UDP datagram header:
    /// <c>{u16 0xFADE, u16 channel, u32 payloadLen, u32 crc32}</c> where <c>crc32</c> is the <see cref="TinCatCrc32"/>
    /// of the entire datagram with the crc field zeroed (T 10032fd0) [known].
    /// </summary>
    public static byte[] BuildDatagram(ushort channel, ReadOnlySpan<byte> payload)
    {
        var datagram = new byte[TinCatConstants.LanHeaderSize + payload.Length];
        BinaryPrimitives.WriteUInt16LittleEndian(datagram.AsSpan(0, 2), TinCatConstants.LanMagic);
        BinaryPrimitives.WriteUInt16LittleEndian(datagram.AsSpan(2, 2), channel);
        BinaryPrimitives.WriteUInt32LittleEndian(datagram.AsSpan(4, 4), (uint)payload.Length);
        // bytes 8..12 left 0 while computing CRC
        payload.CopyTo(datagram.AsSpan(TinCatConstants.LanHeaderSize));
        uint crc = TinCatCrc32.Compute(datagram);
        BinaryPrimitives.WriteUInt32LittleEndian(datagram.AsSpan(8, 4), crc);
        return datagram;
    }

    /// <summary>
    /// Validates and unwraps a TinCat UDP broadcast datagram (<c>NET_BCastReceive</c> T 10033140) [known].
    /// </summary>
    public static bool TryParseDatagram(ReadOnlySpan<byte> datagram, ushort expectedChannel, out byte[] payload)
    {
        payload = Array.Empty<byte>();
        if (datagram.Length < TinCatConstants.LanHeaderSize) return false;
        ushort magic = BinaryPrimitives.ReadUInt16LittleEndian(datagram[0..2]);
        ushort channel = BinaryPrimitives.ReadUInt16LittleEndian(datagram[2..4]);
        uint payloadLen = BinaryPrimitives.ReadUInt32LittleEndian(datagram[4..8]);
        uint wireCrc = BinaryPrimitives.ReadUInt32LittleEndian(datagram[8..12]);

        if (magic != TinCatConstants.LanMagic || channel != expectedChannel) return false;
        if (payloadLen > TinCatConstants.LanReplyPayloadSize) return false;
        if (datagram.Length != TinCatConstants.LanHeaderSize + (int)payloadLen) return false;

        // Verify CRC over the full datagram with the CRC field zeroed
        var copy = datagram.ToArray();
        copy[8] = copy[9] = copy[10] = copy[11] = 0;
        if (TinCatCrc32.Compute(copy) != wireCrc) return false;

        payload = datagram[TinCatConstants.LanHeaderSize..].ToArray();
        return true;
    }

    /// <summary>
    /// Builds a 32-byte LAN query payload carrying <paramref name="key"/> (NUL-padded, e.g. <c>"S2TNG-BC"</c>).
    /// </summary>
    public static byte[] BuildQueryPayload(string key = TinCatConstants.LanQueryKey)
    {
        if (string.IsNullOrEmpty(key)) throw new ArgumentException("Broadcast query key must be non-empty.", nameof(key));
        var payload = new byte[TinCatConstants.LanKeyFieldSize];
        TinCatHandshake.WriteFixedString(payload, key);
        return payload;
    }

    /// <summary>
    /// Checks whether <paramref name="payload"/> is a valid 32-byte query matching <paramref name="expectedKey"/>.
    /// </summary>
    public static bool IsMatchingQuery(ReadOnlySpan<byte> payload, string expectedKey = TinCatConstants.LanQueryKey)
    {
        if (payload.Length != TinCatConstants.LanKeyFieldSize || string.IsNullOrEmpty(expectedKey)) return false;
        return string.Equals(TinCatHandshake.ReadFixedString(payload), expectedKey, StringComparison.Ordinal);
    }

    /// <summary>
    /// Builds the fixed <c>0x45C</c>-byte LAN reply payload (<c>TinCatBCast_ServerPoll</c> T 1000c1c0,
    /// <c>docs/sim/lan-and-transport.md</c> §3.3) [known].
    /// </summary>
    public static byte[] BuildReplyPayload(string key, string gameName, int gamePort, ReadOnlySpan<byte> gameInfoData)
    {
        if (gameInfoData.Length > TinCatConstants.LanMaxDataSize)
            throw new ArgumentException($"BCGameInfo data ({gameInfoData.Length} bytes) exceeds 0x400-byte limit.", nameof(gameInfoData));

        var payload = new byte[TinCatConstants.LanReplyPayloadSize];
        TinCatHandshake.WriteFixedString(payload.AsSpan(0x00, 32), key);
        TinCatHandshake.WriteFixedString(payload.AsSpan(0x20, 32), gameName);
        BinaryPrimitives.WriteInt32LittleEndian(payload.AsSpan(0x40, 4), gamePort);
        // 0x44..0x54 ip[4] = 0, 0x54..0x58 tick = 0 (replaced by receiver)
        BinaryPrimitives.WriteInt32LittleEndian(payload.AsSpan(0x58, 4), gameInfoData.Length);
        gameInfoData.CopyTo(payload.AsSpan(0x5C));
        return payload;
    }

    /// <summary>
    /// Parses a <c>0x45C</c>-byte LAN reply payload and combines it with the UDP source address
    /// (<c>TinCatBCast::ClientPoll</c> T 1000c250, <c>cb_BCast_ServerAdded</c> S 0041dd70) [known].
    /// </summary>
    public static bool TryParseReplyPayload(
        ReadOnlySpan<byte> payload,
        string expectedKey,
        IPAddress sourceAddress,
        out LanGameInfo info)
    {
        info = null!;
        if (payload.Length != TinCatConstants.LanReplyPayloadSize) return false;
        if (!string.Equals(TinCatHandshake.ReadFixedString(payload[0x00..0x20]), expectedKey, StringComparison.Ordinal))
            return false;

        string fallbackName = TinCatHandshake.ReadFixedString(payload[0x20..0x40]);
        int gamePort = BinaryPrimitives.ReadInt32LittleEndian(payload[0x40..0x44]);
        int dataLen = BinaryPrimitives.ReadInt32LittleEndian(payload[0x58..0x5C]);
        // Hardening (§3.3): reject replies claiming more than 0x400 bytes of data
        if (dataLen < 0 || dataLen > TinCatConstants.LanMaxDataSize) return false;

        LanGameInfo parsed;
        if (dataLen > 0)
        {
            try { parsed = LanGameInfo.Deserialize(payload.Slice(0x5C, dataLen)); }
            catch (InvalidDataException) { return false; }
        }
        else
        {
            parsed = new LanGameInfo { GameName = fallbackName };
        }

        // S 0041dd70: receiver overwrites address with UDP source IP and port with record's value field
        var ipv4 = sourceAddress.IsIPv4MappedToIPv6 ? sourceAddress.MapToIPv4() : sourceAddress;
        info = parsed with
        {
            GameName = string.IsNullOrEmpty(parsed.GameName) ? fallbackName : parsed.GameName,
            HostAddress = ipv4,
            GamePort = gamePort,
        };
        return true;
    }
}
