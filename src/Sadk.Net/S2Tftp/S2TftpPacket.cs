using System.Buffers.Binary;
using Sadk.Net.TinCat;

namespace Sadk.Net.S2Tftp;

/// <summary>
/// S2TFTP packet opcodes (<c>docs/s2tftp.md</c>, <c>S2TftpManager::OnReceive</c> S 00428110) [known].
/// Carried as TinCat module <c>0x27D9</c>, message type <c>1003</c> (<c>0x3EB</c>).
/// </summary>
public enum S2TftpOpcode : ushort
{
    /// <summary>Write request (1): never sent by SAdK; always answered with Error 5 (<c>!TFTP_ERROR_NO_WRQ_ALLOWED</c>).</summary>
    WriteRequest = 1,

    /// <summary>Read request (2): <c>{u16 opcode, NCommString fileName}</c> (<c>SendRequest</c> S 00425f00).</summary>
    ReadRequest = 2,

    /// <summary>Data block (3): <c>{u16 opcode, u16 blockSize, u16 blockNumber (1-based), u16 totalBlocks, payload}</c> (<c>SendData</c> S 00425d10).</summary>
    Data = 3,

    /// <summary>Acknowledgement (4): <c>{u16 opcode, u16 blockNumber}</c> (<c>SendAck</c> S 00425df0).</summary>
    Ack = 4,

    /// <summary>Error (5): <c>{u16 opcode, u16 errorCode, NCommString message}</c>.</summary>
    Error = 5,
}

/// <summary>
/// S2TFTP error codes (<c>docs/s2tftp.md</c>) [known].
/// </summary>
public enum S2TftpErrorCode : ushort
{
    FileNotFound = 0,
    ReadError = 1,
    WriteError = 2,
    NoWriteRequestsAllowed = 5,
    NoConnection = 6,
}

/// <summary>
/// Parsed S2TFTP packet (TinCat module <see cref="TinCatConstants.ModuleMatch"/>, message type
/// <see cref="TinCatConstants.MatchFileTransfer"/> = 1003) [known].
/// </summary>
public abstract record S2TftpPacket
{
    /// <summary>Maximum block payload size supported by SAdK's session buffer (<c>0x1000</c> = 4096 bytes; S 00426ac0) [known].</summary>
    public const int MaxBlockSize = 4096;

    /// <summary>Maximum block count representable by the 16-bit block counter (65535).</summary>
    public const int MaxBlocks = ushort.MaxValue;

    /// <summary>Packet opcode.</summary>
    public abstract S2TftpOpcode Opcode { get; }

    /// <summary>
    /// Chooses the sender block size from <c>cConnectionType</c> (<c>UserProfile +0x94</c>, <c>docs/s2tftp.md</c> "Speed"):
    /// 0/1 (none/modem) = 512, 2 (ISDN) = 1024, 3 (DSL) = 2048, 4 (LAN) = 4096 [known].
    /// </summary>
    public static ushort BlockSizeForConnectionType(int connectionType) => connectionType switch
    {
        <= 1 => 512,
        2 => 1024,
        3 => 2048,
        _ => 4096,
    };

    /// <summary>Default localisation key for a standard <see cref="S2TftpErrorCode"/> [known].</summary>
    public static string ErrorTextKey(S2TftpErrorCode code) => code switch
    {
        S2TftpErrorCode.FileNotFound => "!TFTP_ERROR_FILENOTFOUND",
        S2TftpErrorCode.ReadError => "!TFTP_ERROR_READERROR",
        S2TftpErrorCode.WriteError => "!TFTP_ERROR_WRITEERROR",
        S2TftpErrorCode.NoWriteRequestsAllowed => "!TFTP_ERROR_NO_WRQ_ALLOWED",
        S2TftpErrorCode.NoConnection => "!TFTP_ERROR_NO_CONNECTION",
        _ => $"!TFTP_ERROR_{(ushort)code}",
    };

    /// <summary>Serialises this packet into its wire body bytes.</summary>
    public abstract byte[] Encode();

    /// <summary>Decodes an S2TFTP packet body.</summary>
    public static S2TftpPacket Decode(ReadOnlySpan<byte> data)
    {
        if (data.Length < 2)
            throw new InvalidDataException($"S2TFTP packet truncated: {data.Length} bytes.");
        var opcode = (S2TftpOpcode)BinaryPrimitives.ReadUInt16LittleEndian(data[0..2]);
        return opcode switch
        {
            S2TftpOpcode.WriteRequest => new S2TftpWriteRequest(data.Length > 2 ? ReadNCommString(data[2..]) : ""),
            S2TftpOpcode.ReadRequest => new S2TftpReadRequest(ReadNCommString(data[2..])),
            S2TftpOpcode.Data => DecodeData(data),
            S2TftpOpcode.Ack => DecodeAck(data),
            S2TftpOpcode.Error => DecodeError(data),
            _ => throw new InvalidDataException($"Unknown S2TFTP opcode {(ushort)opcode}."),
        };
    }

    static S2TftpData DecodeData(ReadOnlySpan<byte> data)
    {
        if (data.Length < 8)
            throw new InvalidDataException($"S2TFTP Data packet too short ({data.Length} bytes).");
        ushort blockSize = BinaryPrimitives.ReadUInt16LittleEndian(data[2..4]);
        ushort blockNumber = BinaryPrimitives.ReadUInt16LittleEndian(data[4..6]);
        ushort totalBlocks = BinaryPrimitives.ReadUInt16LittleEndian(data[6..8]);
        var payload = data[8..];
        // Hardening (docs/s2tftp.md "Pitfalls"): enforce MaxBlockSize
        if (payload.Length > MaxBlockSize)
            throw new InvalidDataException($"S2TFTP Data payload ({payload.Length} bytes) exceeds {MaxBlockSize}-byte limit.");
        return new S2TftpData(blockSize, blockNumber, totalBlocks, payload.ToArray());
    }

    static S2TftpAck DecodeAck(ReadOnlySpan<byte> data)
    {
        if (data.Length < 4)
            throw new InvalidDataException($"S2TFTP Ack packet too short ({data.Length} bytes).");
        return new S2TftpAck(BinaryPrimitives.ReadUInt16LittleEndian(data[2..4]));
    }

    static S2TftpError DecodeError(ReadOnlySpan<byte> data)
    {
        if (data.Length < 4)
            throw new InvalidDataException($"S2TFTP Error packet too short ({data.Length} bytes).");
        var code = (S2TftpErrorCode)BinaryPrimitives.ReadUInt16LittleEndian(data[2..4]);
        string message = data.Length > 4 ? ReadNCommString(data[4..]) : "";
        return new S2TftpError(code, message);
    }

    internal static byte[] EncodeWithString(S2TftpOpcode opcode, string text, ushort? secondWord = null)
    {
        var textBytes = TinCatConstants.WireEncoding.GetBytes(text ?? "");
        int header = secondWord.HasValue ? 4 : 2;
        var buf = new byte[header + 2 + textBytes.Length];
        BinaryPrimitives.WriteUInt16LittleEndian(buf.AsSpan(0, 2), (ushort)opcode);
        if (secondWord.HasValue)
            BinaryPrimitives.WriteUInt16LittleEndian(buf.AsSpan(2, 2), secondWord.Value);
        BinaryPrimitives.WriteUInt16LittleEndian(buf.AsSpan(header, 2), (ushort)textBytes.Length);
        textBytes.CopyTo(buf, header + 2);
        return buf;
    }

    static string ReadNCommString(ReadOnlySpan<byte> slice)
    {
        if (slice.Length < 2) return "";
        int len = BinaryPrimitives.ReadInt16LittleEndian(slice[0..2]);
        if (len <= 0) return "";
        if (2 + len > slice.Length)
            throw new InvalidDataException($"S2TFTP string length {len} exceeds packet length {slice.Length - 2}.");
        return TinCatConstants.WireEncoding.GetString(slice.Slice(2, len));
    }
}

/// <summary>Write request (opcode 1; disallowed by SAdK).</summary>
public sealed record S2TftpWriteRequest(string FileName) : S2TftpPacket
{
    public override S2TftpOpcode Opcode => S2TftpOpcode.WriteRequest;
    public override byte[] Encode() => EncodeWithString(Opcode, FileName);
}

/// <summary>Read request (opcode 2; S 00425f00).</summary>
public sealed record S2TftpReadRequest(string FileName) : S2TftpPacket
{
    public override S2TftpOpcode Opcode => S2TftpOpcode.ReadRequest;
    public override byte[] Encode() => EncodeWithString(Opcode, FileName);
}

/// <summary>Data block (opcode 3; S 00425d10).</summary>
public sealed record S2TftpData(ushort BlockSize, ushort BlockNumber, ushort TotalBlocks, byte[] Payload) : S2TftpPacket
{
    public override S2TftpOpcode Opcode => S2TftpOpcode.Data;

    public override byte[] Encode()
    {
        var buf = new byte[8 + Payload.Length];
        BinaryPrimitives.WriteUInt16LittleEndian(buf.AsSpan(0, 2), (ushort)Opcode);
        BinaryPrimitives.WriteUInt16LittleEndian(buf.AsSpan(2, 2), BlockSize);
        BinaryPrimitives.WriteUInt16LittleEndian(buf.AsSpan(4, 2), BlockNumber);
        BinaryPrimitives.WriteUInt16LittleEndian(buf.AsSpan(6, 2), TotalBlocks);
        Payload.CopyTo(buf, 8);
        return buf;
    }
}

/// <summary>Block acknowledgement (opcode 4; S 00425df0).</summary>
public sealed record S2TftpAck(ushort BlockNumber) : S2TftpPacket
{
    public override S2TftpOpcode Opcode => S2TftpOpcode.Ack;

    public override byte[] Encode()
    {
        var buf = new byte[4];
        BinaryPrimitives.WriteUInt16LittleEndian(buf.AsSpan(0, 2), (ushort)Opcode);
        BinaryPrimitives.WriteUInt16LittleEndian(buf.AsSpan(2, 2), BlockNumber);
        return buf;
    }
}

/// <summary>Error packet (opcode 5).</summary>
public sealed record S2TftpError(S2TftpErrorCode Code, string Message) : S2TftpPacket
{
    public override S2TftpOpcode Opcode => S2TftpOpcode.Error;
    public override byte[] Encode() => EncodeWithString(Opcode, Message, (ushort)Code);
}
