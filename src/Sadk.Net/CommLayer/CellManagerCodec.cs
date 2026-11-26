using System.Buffers.Binary;
using Sadk.Net.TinCat;

namespace Sadk.Net.CommLayer;

/// <summary>
/// TinCat <c>CellManager</c> template ids (module <see cref="TinCatConstants.ModuleCellManager"/> = <c>0x0062</c>,
/// <c>msgType = 0</c>; <c>CellManager::Init</c> T 1000cde0, <c>Received_Data</c> T 1000ef30,
/// <c>docs/message-catalog.md</c> "Chat (UC connection)", <c>lobby/sadk_lobby/chat.py</c>) [known][PROVEN].
/// </summary>
public enum CellTemplateId : ushort
{
    /// <summary>Template 0 (S→C): publish a chat channel/cell (<c>{MEMBLOCK channelData, u32 cellId, u32 ticketId}</c>).</summary>
    ChannelInfo = 0,

    /// <summary>Template 2 (C→S): send a message inside a cell (<c>{u16 moduleId, u16 messageId, u32 exceptId, MEMBLOCK data, u32 cellId, u8 self, u8 isPropertySet}</c>).</summary>
    CellMessage = 2,

    /// <summary>Template 3 (S→C): relay a message in a cell (<c>{u16 messageId, MEMBLOCK data, u32 cellId, u32 fromId, u8 isPropertySet}</c>).</summary>
    CellReply = 3,

    /// <summary>Template 7 (C→S): request creating a new cell (<c>{MEMBLOCK channelData, u32 ticketId}</c>).</summary>
    CreateChannel = 7,

    /// <summary>Template 9 (S→C): joined cell notification (<c>{u32 cellId, u32 ticketId, u16 option}</c>).</summary>
    ChannelJoined = 9,

    /// <summary>Template 10 (S→C): left cell notification (<c>{u32 cellId, u32 ticketId, u16 option}</c>).</summary>
    ChannelLeft = 10,

    /// <summary>Template 11 (bidirectional): status acknowledgement (<c>{u32 cellId, u32 ticketId, u32 resultId}</c>).</summary>
    StatusReply = 11,
}

/// <summary>
/// Channel descriptor blob embedded inside <see cref="CellTemplateId.ChannelInfo"/> (template 0) and
/// <see cref="CellTemplateId.CreateChannel"/> (template 7) [PROVEN].
/// </summary>
public sealed record CellChannelInfo(
    string PublishTag,
    string Name,
    string Subject,
    string Creator,
    string? Password,
    bool Protected,
    bool Persistent,
    bool AutoDelete,
    bool Hidden,
    uint CreatorPermId)
{
    /// <summary>Encodes this descriptor into a PropertySet-style binary blob.</summary>
    public byte[] Encode()
    {
        using var ms = new MemoryStream();
        using var bw = new BinaryWriter(ms, TinCatConstants.WireEncoding, leaveOpen: true);
        NetMsgCodec.WritePropertyString(bw, PublishTag);
        NetMsgCodec.WritePropertyString(bw, Name);
        NetMsgCodec.WritePropertyString(bw, Subject);
        NetMsgCodec.WritePropertyString(bw, Creator);
        NetMsgCodec.WritePropertyString(bw, Password);
        bw.Write(Protected ? (byte)1 : (byte)0);
        bw.Write(Persistent ? (byte)1 : (byte)0);
        bw.Write(AutoDelete ? (byte)1 : (byte)0);
        bw.Write(Hidden ? (byte)1 : (byte)0);
        bw.Write(CreatorPermId);
        return ms.ToArray();
    }

    /// <summary>Decodes a channel descriptor blob.</summary>
    public static CellChannelInfo Decode(ReadOnlySpan<byte> data)
    {
        int pos = 0;
        string publish = NetMsgCodec.ReadPropertyString(data, ref pos, "publish") ?? "";
        string name = NetMsgCodec.ReadPropertyString(data, ref pos, "name") ?? "";
        string subject = NetMsgCodec.ReadPropertyString(data, ref pos, "subject") ?? "";
        string creator = NetMsgCodec.ReadPropertyString(data, ref pos, "creator") ?? "";
        string? password = NetMsgCodec.ReadPropertyString(data, ref pos, "password");
        if (pos + 8 > data.Length)
            throw new InvalidDataException("ChannelDataBlob truncated.");
        bool isProtected = data[pos++] != 0;
        bool persistent = data[pos++] != 0;
        bool autoDelete = data[pos++] != 0;
        bool hidden = data[pos++] != 0;
        uint creatorPermId = BinaryPrimitives.ReadUInt32LittleEndian(data.Slice(pos, 4));
        return new CellChannelInfo(publish, name, subject, creator, password, isProtected, persistent, autoDelete, hidden, creatorPermId);
    }
}

/// <summary>
/// Codec for TinCat <c>CellManager</c> messages on the UC/chat connection (module <c>0x0062</c>, <c>msgType = 0</c>,
/// <c>CellManager::Received_Data</c> T 1000ef30) [known][PROVEN].
/// <para>
/// Note: The bytes passed to/from <see cref="Transport.TinCatPeer.SendData"/> with
/// <c>moduleId = 0x0062, messageType = 0</c> begin with the <c>u16</c> <see cref="CellTemplateId"/>.
/// </para>
/// </summary>
public static class CellManagerCodec
{
    /// <summary>Wraps a template body with its leading <c>u16</c> template id (ready for <c>SendData(..., 0x0062, 0, body)</c>).</summary>
    public static byte[] WrapTemplate(CellTemplateId templateId, ReadOnlySpan<byte> body)
    {
        var buf = new byte[2 + body.Length];
        BinaryPrimitives.WriteUInt16LittleEndian(buf.AsSpan(0, 2), (ushort)templateId);
        body.CopyTo(buf.AsSpan(2));
        return buf;
    }

    /// <summary>Extracts the template id and template body from a module <c>0x0062</c> message body.</summary>
    public static bool TryUnwrapTemplate(ReadOnlySpan<byte> data, out CellTemplateId templateId, out ReadOnlySpan<byte> body)
    {
        if (data.Length < 2)
        {
            templateId = default;
            body = default;
            return false;
        }
        templateId = (CellTemplateId)BinaryPrimitives.ReadUInt16LittleEndian(data[0..2]);
        body = data[2..];
        return true;
    }

    /// <summary>Encodes template 0 (<c>ChannelInfo</c> / <c>PublishCell</c>, S→C).</summary>
    public static byte[] EncodeChannelInfo(uint cellId, CellChannelInfo channel, uint ticketId = 0)
    {
        var blob = channel.Encode();
        using var ms = new MemoryStream();
        using var bw = new BinaryWriter(ms, TinCatConstants.WireEncoding, leaveOpen: true);
        bw.Write((ushort)CellTemplateId.ChannelInfo);
        NetMsgCodec.WriteMemBlock(bw, blob);
        bw.Write(cellId);
        bw.Write(ticketId);
        return ms.ToArray();
    }

    /// <summary>Decodes template 0 body (after the 2-byte template id).</summary>
    public static (uint CellId, CellChannelInfo Channel, uint TicketId) DecodeChannelInfoBody(ReadOnlySpan<byte> body)
    {
        int pos = 0;
        var blob = NetMsgCodec.ReadMemBlock(body, ref pos, "channelData") ?? Array.Empty<byte>();
        if (pos + 8 > body.Length) throw new InvalidDataException("CellManager ChannelInfo body truncated.");
        uint cellId = BinaryPrimitives.ReadUInt32LittleEndian(body.Slice(pos, 4)); pos += 4;
        uint ticketId = BinaryPrimitives.ReadUInt32LittleEndian(body.Slice(pos, 4));
        return (cellId, CellChannelInfo.Decode(blob), ticketId);
    }

    /// <summary>
    /// Encodes template 2 (<c>CellMessage</c>, C→S; message-catalog.md "CellManager template 2"): module id, message id,
    /// except, the embedded data, the cell id, then <c>self</c> (LBOOL, 1) and <c>ispropset</c> (LBOOL), one byte each.
    /// </summary>
    public static byte[] EncodeCellMessage(ushort innerModuleId, ushort innerMessageId, uint exceptId, byte[] innerData, uint cellId,
        bool self = true, bool isPropertySet = true)
    {
        using var ms = new MemoryStream();
        using var bw = new BinaryWriter(ms, TinCatConstants.WireEncoding, leaveOpen: true);
        bw.Write((ushort)CellTemplateId.CellMessage);
        bw.Write(innerModuleId);
        bw.Write(innerMessageId);
        bw.Write(exceptId);
        NetMsgCodec.WriteMemBlock(bw, innerData);
        bw.Write(cellId);
        bw.Write((byte)(self ? 1 : 0));
        bw.Write((byte)(isPropertySet ? 1 : 0));
        return ms.ToArray();
    }

    /// <summary>Decodes template 2 body (after the 2-byte template id).</summary>
    public static (ushort InnerModuleId, ushort InnerMessageId, uint ExceptId, byte[] Data, uint CellId) DecodeCellMessageBody(ReadOnlySpan<byte> body)
    {
        if (body.Length < 12) throw new InvalidDataException("CellManager CellMessage body truncated.");
        ushort modId = BinaryPrimitives.ReadUInt16LittleEndian(body[0..2]);
        ushort msgId = BinaryPrimitives.ReadUInt16LittleEndian(body[2..4]);
        uint exceptId = BinaryPrimitives.ReadUInt32LittleEndian(body[4..8]);
        int pos = 8;
        var data = NetMsgCodec.ReadMemBlock(body, ref pos, "data") ?? Array.Empty<byte>();
        if (pos + 4 > body.Length) throw new InvalidDataException("CellManager CellMessage missing cellId.");
        uint cellId = BinaryPrimitives.ReadUInt32LittleEndian(body.Slice(pos, 4));
        return (modId, msgId, exceptId, data, cellId);
    }

    /// <summary>Encodes template 3 (<c>CellReply</c>, S→C).</summary>
    public static byte[] EncodeCellReply(ushort innerMessageId, byte[] innerData, uint cellId, uint fromId, bool isPropertySet = true)
    {
        using var ms = new MemoryStream();
        using var bw = new BinaryWriter(ms, TinCatConstants.WireEncoding, leaveOpen: true);
        bw.Write((ushort)CellTemplateId.CellReply);
        bw.Write(innerMessageId);
        NetMsgCodec.WriteMemBlock(bw, innerData);
        bw.Write(cellId);
        bw.Write(fromId);
        bw.Write(isPropertySet ? (byte)1 : (byte)0);
        return ms.ToArray();
    }

    /// <summary>Decodes template 3 body (after the 2-byte template id).</summary>
    public static (ushort InnerMessageId, byte[] Data, uint CellId, uint FromId, bool IsPropertySet) DecodeCellReplyBody(ReadOnlySpan<byte> body)
    {
        if (body.Length < 2) throw new InvalidDataException("CellManager CellReply body truncated.");
        ushort msgId = BinaryPrimitives.ReadUInt16LittleEndian(body[0..2]);
        int pos = 2;
        var data = NetMsgCodec.ReadMemBlock(body, ref pos, "data") ?? Array.Empty<byte>();
        if (pos + 9 > body.Length) throw new InvalidDataException("CellManager CellReply trailer truncated.");
        uint cellId = BinaryPrimitives.ReadUInt32LittleEndian(body.Slice(pos, 4)); pos += 4;
        uint fromId = BinaryPrimitives.ReadUInt32LittleEndian(body.Slice(pos, 4)); pos += 4;
        bool isPropSet = body[pos] != 0;
        return (msgId, data, cellId, fromId, isPropSet);
    }

    /// <summary>Encodes template 9 (<c>ChannelJoined</c>) or template 10 (<c>ChannelLeft</c>).</summary>
    public static byte[] EncodeChannelMembership(CellTemplateId templateId, uint cellId, uint ticketId, ushort option = 0)
    {
        var buf = new byte[12];
        BinaryPrimitives.WriteUInt16LittleEndian(buf.AsSpan(0, 2), (ushort)templateId);
        BinaryPrimitives.WriteUInt32LittleEndian(buf.AsSpan(2, 4), cellId);
        BinaryPrimitives.WriteUInt32LittleEndian(buf.AsSpan(6, 4), ticketId);
        BinaryPrimitives.WriteUInt16LittleEndian(buf.AsSpan(10, 2), option);
        return buf;
    }

    /// <summary>Decodes template 9 or 10 body (after the 2-byte template id).</summary>
    public static (uint CellId, uint TicketId, ushort Option) DecodeChannelMembershipBody(ReadOnlySpan<byte> body)
    {
        if (body.Length < 10) throw new InvalidDataException("CellManager membership body truncated.");
        return (
            BinaryPrimitives.ReadUInt32LittleEndian(body[0..4]),
            BinaryPrimitives.ReadUInt32LittleEndian(body[4..8]),
            BinaryPrimitives.ReadUInt16LittleEndian(body[8..10]));
    }

    /// <summary>Encodes template 11 (<c>StatusReply</c>, bidirectional: <c>{u32 cellId, u32 ticketId, u32 resultId}</c>; T 1000ef30 case 11) [known][PROVEN].</summary>
    public static byte[] EncodeStatusReply(uint cellId, uint ticketId, uint resultId = 0)
    {
        var buf = new byte[14];
        BinaryPrimitives.WriteUInt16LittleEndian(buf.AsSpan(0, 2), (ushort)CellTemplateId.StatusReply);
        BinaryPrimitives.WriteUInt32LittleEndian(buf.AsSpan(2, 4), cellId);
        BinaryPrimitives.WriteUInt32LittleEndian(buf.AsSpan(6, 4), ticketId);
        BinaryPrimitives.WriteUInt32LittleEndian(buf.AsSpan(10, 4), resultId);
        return buf;
    }

    /// <summary>Decodes template 11 body (after the 2-byte template id).</summary>
    public static (uint CellId, uint TicketId, uint ResultId) DecodeStatusReplyBody(ReadOnlySpan<byte> body)
    {
        if (body.Length < 12) throw new InvalidDataException("CellManager StatusReply body truncated.");
        return (
            BinaryPrimitives.ReadUInt32LittleEndian(body[0..4]),
            BinaryPrimitives.ReadUInt32LittleEndian(body[4..8]),
            BinaryPrimitives.ReadUInt32LittleEndian(body[8..12]));
    }
}
