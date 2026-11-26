using System.Buffers.Binary;
using System.Text.RegularExpressions;
using Sadk.Net.TinCat;

namespace Sadk.Net.CommLayer;

/// <summary>
/// Field wire types defined in <c>bin/msgdefs.ini</c> (<c>Property::GetMaxLength</c> T 10011490,
/// <c>PropertyDataConverter</c> T 100112b0 / T 100110e0; <c>docs/message-catalog.md</c> "Property-bag body") [known][PROVEN].
/// </summary>
public enum NetMsgFieldType : byte
{
    UnByte,
    SiByte,
    UnShort,
    SiShort,
    UnLong,
    SiLong,
    UnInt64,
    SiInt64,
    Double,
    /// <summary>1-byte boolean (<c>LBOOL</c>, T 10013100) [known].</summary>
    LBool,
    /// <summary>u32 LE length including trailing NUL + ISO-8859-15 bytes; null = length 0, "" = length 1 + NUL [known][PROVEN].</summary>
    String,
    /// <summary>u32 LE length + raw bytes; null = length 0 [known][PROVEN].</summary>
    MemBlock,
}

/// <summary>One ordered field of a <see cref="NetMsgDef"/>.</summary>
public sealed record NetMsgField(string Name, NetMsgFieldType Type, int? MaxLength = null);

/// <summary>One message template parsed from <c>msgdefs.ini</c> (<c>[NETMSG_TYPE_n]</c>).</summary>
public sealed class NetMsgDef
{
    public NetMsgDef(ushort typeId, string name, IReadOnlyList<NetMsgField> fields)
    {
        TypeId = typeId;
        Name = name;
        Fields = fields;
        BodyFields = fields.Where(f => !string.Equals(f.Name, "type", StringComparison.Ordinal)).ToArray();
    }

    /// <summary>Numeric NETMSG id (e.g. 42 Result, 153 AddResult, 170 GameServerData, 188 CheckVersion).</summary>
    public ushort TypeId { get; }

    /// <summary>Friendly name from the preceding <c># Name</c> comment in <c>msgdefs.ini</c>.</summary>
    public string Name { get; }

    /// <summary>All fields in template order, including the leading <c>type</c> discriminator.</summary>
    public IReadOnlyList<NetMsgField> Fields { get; }

    /// <summary>Body fields in wire order (all fields except the leading <c>type</c> discriminator).</summary>
    public IReadOnlyList<NetMsgField> BodyFields { get; }
}

/// <summary>
/// Registry of NETMSG schemas parsed from the game's <c>bin/msgdefs.ini</c> (<c>LoadMsgDefs</c> T 1001f6e0,
/// <c>IniFile_Load</c> T 1000f630).
/// </summary>
public sealed class NetMsgSchema
{
    static readonly Regex SectionRegex = new(@"^\[NETMSG_TYPE_(\d+)\]\s*$", RegexOptions.Compiled);
    static readonly Regex FieldRegex = new(@"^\s*([A-Za-z0-9_]+)\s*=\s*""([^""]*)""\s*$", RegexOptions.Compiled);
    static readonly Regex CommentRegex = new(@"^\s*#\s*(.*?)\s*$", RegexOptions.Compiled);

    readonly Dictionary<ushort, NetMsgDef> byId;
    readonly Dictionary<string, NetMsgDef> byName;

    public NetMsgSchema(IEnumerable<NetMsgDef> definitions)
    {
        byId = new Dictionary<ushort, NetMsgDef>();
        byName = new Dictionary<string, NetMsgDef>(StringComparer.OrdinalIgnoreCase);
        foreach (var def in definitions)
        {
            byId[def.TypeId] = def;
            byName[def.Name] = def;
        }
    }

    /// <summary>Number of registered NETMSG templates.</summary>
    public int Count => byId.Count;

    /// <summary>All registered templates by id.</summary>
    public IReadOnlyDictionary<ushort, NetMsgDef> Messages => byId;

    /// <summary>Looks up a template by its numeric NETMSG id.</summary>
    public bool TryGet(ushort typeId, out NetMsgDef def) => byId.TryGetValue(typeId, out def!);

    /// <summary>Looks up a template by its friendly name.</summary>
    public bool TryGetByName(string name, out NetMsgDef def) => byName.TryGetValue(name, out def!);

    /// <summary>Gets a template by id or throws <see cref="KeyNotFoundException"/>.</summary>
    public NetMsgDef Get(ushort typeId) =>
        byId.TryGetValue(typeId, out var def) ? def : throw new KeyNotFoundException($"Unknown NETMSG type {typeId}.");

    /// <summary>Loads a schema from a <c>msgdefs.ini</c> file on disk.</summary>
    public static NetMsgSchema LoadFile(string path) => Parse(File.ReadAllText(path, TinCatConstants.WireEncoding));

    /// <summary>
    /// Built-in schema for the 25 lobby, game-browser, token-auth and referee NETMSG types
    /// (<c>CommLayer_RegisterBuiltinMsgDefs</c> T 10019ad0, matching <c>bin/msgdefs.ini</c> field-for-field) [known][PROVEN].
    /// </summary>
    public static NetMsgSchema CreateBuiltinLobbySchema() => Parse(BuiltinLobbyMsgDefs);

    const string BuiltinLobbyMsgDefs = """
# Result
[NETMSG_TYPE_42]
type="UNSHORT"
errorcode="UNBYTE"
errormsg="STRING 32"
ticket_id="UNLONG"
# SendGameDataBundle
[NETMSG_TYPE_73]
type="UNSHORT"
count="UNLONG"
data="MEMBLOCK 0"
# SendGameData
[NETMSG_TYPE_74]
type="UNSHORT"
msg_type="UNLONG"
data="MEMBLOCK 0"
# AddResult
[NETMSG_TYPE_153]
type="UNSHORT"
errorcode="UNBYTE"
errormsg="STRING 32"
id="UNLONG"
ticket_id="UNLONG"
# PropertyGet
[NETMSG_TYPE_161]
type="UNSHORT"
kategory="SILONG"
index="SILONG"
ticket_id="UNLONG"
# PropertyData
[NETMSG_TYPE_162]
type="UNSHORT"
kategory="SILONG"
index="SILONG"
value="SILONG"
ticket_id="UNLONG"
# RequestServers
[NETMSG_TYPE_166]
type="UNSHORT"
server_id="UNLONG"
room_id="UNLONG"
server_type="UNBYTE"
server_subtype="UNBYTE"
selection="UNLONG"
ticket_id="UNLONG"
# AddGameServer
[NETMSG_TYPE_168]
type="UNSHORT"
name="STRING 128"
description="STRING 128"
ip="STRING 128"
port="UNLONG"
server_type="UNBYTE"
server_subtype="UNBYTE"
cipher="MEMBLOCK 0"
version="STRING 32"
max_players="UNSHORT"
max_spectators="UNSHORT"
ai_players="UNSHORT"
room_id="UNLONG"
level="UNBYTE"
game_mode="UNBYTE"
hardcore="LBOOL"
map="STRING 128"
running="LBOOL"
locked_config="LBOOL"
automatic_join="LBOOL"
data="MEMBLOCK 0"
ticket_id="UNLONG"
# RemoveServer
[NETMSG_TYPE_169]
type="UNSHORT"
server_id="UNLONG"
running="LBOOL"
ticket_id="UNLONG"
# GameServerData
[NETMSG_TYPE_170]
type="UNSHORT"
server_id="UNLONG"
name="STRING 128"
owner_id="UNLONG"
description="STRING 128"
ip="STRING 128"
port="UNLONG"
password_required="LBOOL"
server_type="UNBYTE"
server_subtype="UNBYTE"
version="STRING 32"
max_players="UNSHORT"
cur_players="UNSHORT"
max_spectators="UNSHORT"
cur_spectators="UNSHORT"
ai_players="UNSHORT"
room_id="UNLONG"
level="UNBYTE"
game_mode="UNBYTE"
hardcore="LBOOL"
map="STRING 128"
running="LBOOL"
locked_config="LBOOL"
data="MEMBLOCK 0"
ticket_id="UNLONG"
# RegObserverServerList
[NETMSG_TYPE_171]
type="UNSHORT"
send_all="LBOOL"
server_type="UNBYTE"
room_id="UNLONG"
level="UNBYTE"
game_mode="UNBYTE"
hardcore="UNBYTE"
selection="UNLONG"
ticket_id="UNLONG"
# ChangeGameServer
[NETMSG_TYPE_177]
type="UNSHORT"
name="STRING 128"
description="STRING 128"
cipher="MEMBLOCK 0"
max_players="UNSHORT"
max_spectators="UNSHORT"
ai_players="UNSHORT"
room_id="UNLONG"
level="UNBYTE"
game_mode="UNBYTE"
hardcore="LBOOL"
map="STRING 128"
running="LBOOL"
locked_config="LBOOL"
data="MEMBLOCK 0"
property_mask="UNLONG"
ticket_id="UNLONG"
# CheckVersion
[NETMSG_TYPE_188]
type="UNSHORT"
version="SISHORT"
subversion="SISHORT"
ticket_id="UNLONG"
# AssignServer
[NETMSG_TYPE_189]
type="UNSHORT"
server_type="UNBYTE"
server_subtype="UNBYTE"
ticket_id="UNLONG"
# UsercommServerData
[NETMSG_TYPE_192]
type="UNSHORT"
server_id="UNLONG"
ip="STRING 128"
port="UNLONG"
server_type="UNBYTE"
version="STRING 32"
data="MEMBLOCK 0"
ticket_id="UNLONG"
# StartAuthenticateSession
[NETMSG_TYPE_201]
type="UNSHORT"
key="MEMBLOCK 0"
ticket_id="UNLONG"
# AckAuthenticateSession
[NETMSG_TYPE_202]
type="UNSHORT"
cipher="MEMBLOCK 0"
ticket_id="UNLONG"
# SelfRegistration
[NETMSG_TYPE_203]
type="UNSHORT"
cipher="MEMBLOCK 0"
ticket_id="UNLONG"
# AuthenticateUser
[NETMSG_TYPE_204]
type="UNSHORT"
cipher="MEMBLOCK 0"
ticket_id="UNLONG"
# SessionKey
[NETMSG_TYPE_207]
type="UNSHORT"
perm_id="UNLONG"
cipher="MEMBLOCK 0"
ticket_id="UNLONG"
# StartValidateTokenSession
[NETMSG_TYPE_211]
type="UNSHORT"
ticket_id="UNLONG"
# AckValidateTokenSession
[NETMSG_TYPE_212]
type="UNSHORT"
nonce="MEMBLOCK 0"
ticket_id="UNLONG"
# SendToken
[NETMSG_TYPE_213]
type="UNSHORT"
perm_id="UNLONG"
cipher="MEMBLOCK 0"
ticket_id="UNLONG"
# RequestConnectionData
[NETMSG_TYPE_221]
type="UNSHORT"
perm_id="UNLONG"
server_id="UNLONG"
ticket_id="UNLONG"
# ConnectionData
[NETMSG_TYPE_222]
type="UNSHORT"
perm_id="UNLONG"
server_id="UNLONG"
ip="STRING 128"
port="UNLONG"
nonce="MEMBLOCK 0"
errorcode="UNBYTE"
errormsg="STRING 32"
ticket_id="UNLONG"
""";

    /// <summary>Parses a schema from <c>msgdefs.ini</c> text.</summary>
    public static NetMsgSchema Parse(string iniContent)
    {
        var defs = new List<NetMsgDef>();
        string? pendingName = null;
        ushort? currentId = null;
        string? currentName = null;
        List<NetMsgField>? currentFields = null;

        void Flush()
        {
            if (currentId.HasValue && currentFields is not null)
                defs.Add(new NetMsgDef(currentId.Value, currentName ?? $"Type{currentId.Value}", currentFields.ToArray()));
        }

        using var reader = new StringReader(iniContent);
        string? raw;
        while ((raw = reader.ReadLine()) is not null)
        {
            string line = raw.TrimEnd('\r', '\n');
            var sec = SectionRegex.Match(line);
            if (sec.Success)
            {
                Flush();
                ushort id = ushort.Parse(sec.Groups[1].Value);
                currentId = id;
                currentName = pendingName ?? $"Type{id}";
                currentFields = new List<NetMsgField>();
                pendingName = null;
                continue;
            }

            var fld = FieldRegex.Match(line);
            if (fld.Success && currentFields is not null)
            {
                currentFields.Add(ParseField(fld.Groups[1].Value, fld.Groups[2].Value));
                continue;
            }

            var cm = CommentRegex.Match(line);
            if (cm.Success)
                pendingName = cm.Groups[1].Value;
        }
        Flush();
        return new NetMsgSchema(defs);
    }

    static NetMsgField ParseField(string name, string spec)
    {
        var parts = spec.Split(' ', StringSplitOptions.RemoveEmptyEntries);
        if (parts.Length == 0)
            throw new FormatException($"Empty field specification for '{name}'.");

        var token = parts[0].ToUpperInvariant();
        int? arg = parts.Length > 1 && int.TryParse(parts[1], out int parsed) ? parsed : null;

        var type = token switch
        {
            "UNBYTE" => NetMsgFieldType.UnByte,
            "SIBYTE" => NetMsgFieldType.SiByte,
            "UNSHORT" => NetMsgFieldType.UnShort,
            "SISHORT" => NetMsgFieldType.SiShort,
            "UNLONG" => NetMsgFieldType.UnLong,
            "SILONG" => NetMsgFieldType.SiLong,
            "UNINT64" => NetMsgFieldType.UnInt64,
            "SIINT64" => NetMsgFieldType.SiInt64,
            "DOUBLE" => NetMsgFieldType.Double,
            "LBOOL" => NetMsgFieldType.LBool,
            "STRING" => NetMsgFieldType.String,
            "MEMBLOCK" => NetMsgFieldType.MemBlock,
            _ => throw new FormatException($"Unknown msgdefs field type '{token}' for field '{name}'."),
        };
        return new NetMsgField(name, type, arg);
    }
}

/// <summary>
/// Generic property-bag encoder/decoder driven by <see cref="NetMsgSchema"/> (<c>PropertyDataConverter</c>
/// T 100112b0 / T 100110e0; <c>docs/message-catalog.md</c> "Property-bag body") [known][PROVEN].
/// </summary>
public sealed class NetMsgCodec
{
    public NetMsgCodec(NetMsgSchema schema) => Schema = schema;

    /// <summary>Underlying schema.</summary>
    public NetMsgSchema Schema { get; }

    /// <summary>
    /// Encodes a full <c>CUSTOMDATA</c> payload for module <see cref="TinCatConstants.ModuleCommLayer"/> (<c>0x26B6</c>):
    /// <c>{u16 0x26B6, u16 typeId, u16 typeId, body}</c> (<c>TinCat_BuildModulePayload</c> T 10006a80) [known][PROVEN].
    /// </summary>
    public byte[] EncodeCommLayerPayload(ushort typeId, IReadOnlyDictionary<string, object?>? values = null)
    {
        var body = EncodeBody(typeId, values);
        var full = new byte[6 + body.Length];
        BinaryPrimitives.WriteUInt16LittleEndian(full.AsSpan(0, 2), TinCatConstants.ModuleCommLayer);
        BinaryPrimitives.WriteUInt16LittleEndian(full.AsSpan(2, 2), typeId);
        BinaryPrimitives.WriteUInt16LittleEndian(full.AsSpan(4, 2), typeId);
        body.CopyTo(full, 6);
        return full;
    }

    /// <summary>
    /// Encodes the CommLayer body passed to <see cref="Transport.TinCatPeer.SendData"/> with
    /// <c>moduleId = 0x26B6</c>, <c>messageType = typeId</c>: <c>{u16 typeId, body}</c> (an embedded PropertySet).
    /// </summary>
    public byte[] EncodePropertySet(ushort typeId, IReadOnlyDictionary<string, object?>? values = null)
    {
        var body = EncodeBody(typeId, values);
        var result = new byte[2 + body.Length];
        BinaryPrimitives.WriteUInt16LittleEndian(result.AsSpan(0, 2), typeId);
        body.CopyTo(result, 2);
        return result;
    }

    /// <summary>
    /// Encodes only the template's body fields (excluding the leading <c>type</c> discriminator).
    /// </summary>
    public byte[] EncodeBody(ushort typeId, IReadOnlyDictionary<string, object?>? values = null)
    {
        var def = Schema.Get(typeId);
        using var ms = new MemoryStream();
        using var bw = new BinaryWriter(ms, TinCatConstants.WireEncoding, leaveOpen: true);

        foreach (var field in def.BodyFields)
        {
            object? val = null;
            values?.TryGetValue(field.Name, out val);
            WriteField(bw, field, val);
        }
        return ms.ToArray();
    }

    /// <summary>
    /// Decodes an embedded PropertySet (<c>{u16 typeId, body}</c>) such as the body of a module <c>0x26B6</c> message
    /// or the inner payload of a CellManager template 2/3 relay.
    /// </summary>
    public (ushort TypeId, Dictionary<string, object?> Fields) DecodePropertySet(ReadOnlySpan<byte> propertySet)
    {
        if (propertySet.Length < 2)
            throw new InvalidDataException($"NETMSG PropertySet too short ({propertySet.Length} bytes).");
        ushort typeId = BinaryPrimitives.ReadUInt16LittleEndian(propertySet[0..2]);
        return (typeId, DecodeBody(typeId, propertySet[2..]));
    }

    /// <summary>
    /// Decodes a template's body fields (without the leading <c>type</c> word).
    /// Trailing bytes after the last template field are ignored; a truncated body throws <see cref="InvalidDataException"/>
    /// (<c>docs/message-catalog.md</c> "Property-bag body") [known].
    /// </summary>
    public Dictionary<string, object?> DecodeBody(ushort typeId, ReadOnlySpan<byte> body)
    {
        var def = Schema.Get(typeId);
        var result = new Dictionary<string, object?>(def.BodyFields.Count, StringComparer.Ordinal);
        int pos = 0;

        foreach (var field in def.BodyFields)
            result[field.Name] = ReadField(body, ref pos, field);

        return result;
    }

    static void WriteField(BinaryWriter bw, NetMsgField field, object? value)
    {
        switch (field.Type)
        {
            case NetMsgFieldType.UnByte:
                bw.Write(value is null ? (byte)0 : Convert.ToByte(value));
                break;
            case NetMsgFieldType.SiByte:
                bw.Write(value is null ? (sbyte)0 : Convert.ToSByte(value));
                break;
            case NetMsgFieldType.UnShort:
                bw.Write(value is null ? (ushort)0 : Convert.ToUInt16(value));
                break;
            case NetMsgFieldType.SiShort:
                bw.Write(value is null ? (short)0 : Convert.ToInt16(value));
                break;
            case NetMsgFieldType.UnLong:
                bw.Write(value is null ? 0u : Convert.ToUInt32(value));
                break;
            case NetMsgFieldType.SiLong:
                bw.Write(value is null ? 0 : Convert.ToInt32(value));
                break;
            case NetMsgFieldType.UnInt64:
                bw.Write(value is null ? 0UL : Convert.ToUInt64(value));
                break;
            case NetMsgFieldType.SiInt64:
                bw.Write(value is null ? 0L : Convert.ToInt64(value));
                break;
            case NetMsgFieldType.Double:
                bw.Write(value is null ? 0.0 : Convert.ToDouble(value));
                break;
            case NetMsgFieldType.LBool:
                bw.Write(value is not null && Convert.ToBoolean(value) ? (byte)1 : (byte)0);
                break;
            case NetMsgFieldType.String:
                WritePropertyString(bw, value as string);
                break;
            case NetMsgFieldType.MemBlock:
                WriteMemBlock(bw, value as byte[]);
                break;
        }
    }

    static object? ReadField(ReadOnlySpan<byte> data, ref int pos, NetMsgField field)
    {
        switch (field.Type)
        {
            case NetMsgFieldType.UnByte:
                Ensure(data, pos, 1, field.Name);
                return data[pos++];
            case NetMsgFieldType.SiByte:
                Ensure(data, pos, 1, field.Name);
                return unchecked((sbyte)data[pos++]);
            case NetMsgFieldType.UnShort:
                Ensure(data, pos, 2, field.Name);
                { ushort v = BinaryPrimitives.ReadUInt16LittleEndian(data.Slice(pos, 2)); pos += 2; return v; }
            case NetMsgFieldType.SiShort:
                Ensure(data, pos, 2, field.Name);
                { short v = BinaryPrimitives.ReadInt16LittleEndian(data.Slice(pos, 2)); pos += 2; return v; }
            case NetMsgFieldType.UnLong:
                Ensure(data, pos, 4, field.Name);
                { uint v = BinaryPrimitives.ReadUInt32LittleEndian(data.Slice(pos, 4)); pos += 4; return v; }
            case NetMsgFieldType.SiLong:
                Ensure(data, pos, 4, field.Name);
                { int v = BinaryPrimitives.ReadInt32LittleEndian(data.Slice(pos, 4)); pos += 4; return v; }
            case NetMsgFieldType.UnInt64:
                Ensure(data, pos, 8, field.Name);
                { ulong v = BinaryPrimitives.ReadUInt64LittleEndian(data.Slice(pos, 8)); pos += 8; return v; }
            case NetMsgFieldType.SiInt64:
                Ensure(data, pos, 8, field.Name);
                { long v = BinaryPrimitives.ReadInt64LittleEndian(data.Slice(pos, 8)); pos += 8; return v; }
            case NetMsgFieldType.Double:
                Ensure(data, pos, 8, field.Name);
                { double v = BinaryPrimitives.ReadDoubleLittleEndian(data.Slice(pos, 8)); pos += 8; return v; }
            case NetMsgFieldType.LBool:
                Ensure(data, pos, 1, field.Name);
                return data[pos++] != 0;
            case NetMsgFieldType.String:
                return ReadPropertyString(data, ref pos, field.Name, field.MaxLength);
            case NetMsgFieldType.MemBlock:
                return ReadMemBlock(data, ref pos, field.Name);
            default:
                throw new InvalidOperationException($"Unsupported field type {field.Type}.");
        }
    }

    internal static void WritePropertyString(BinaryWriter bw, string? value)
    {
        if (value is null)
        {
            bw.Write(0);
            return;
        }
        var bytes = TinCatConstants.WireEncoding.GetBytes(value);
        bw.Write(bytes.Length + 1);
        bw.Write(bytes);
        bw.Write((byte)0);
    }

    internal static void WriteMemBlock(BinaryWriter bw, byte[]? value)
    {
        if (value is null)
        {
            bw.Write(0);
            return;
        }
        bw.Write(value.Length);
        bw.Write(value);
    }

    internal static string? ReadPropertyString(ReadOnlySpan<byte> data, ref int pos, string fieldName, int? maxLength = null)
    {
        Ensure(data, pos, 4, fieldName);
        int len = BinaryPrimitives.ReadInt32LittleEndian(data.Slice(pos, 4));
        pos += 4;
        if (len <= 0) return null;
        Ensure(data, pos, len, fieldName);
        var slice = data.Slice(pos, len);
        pos += len;
        // Strip trailing NUL bytes; clamp to template maxLength if present (T 100110e0)
        int end = slice.Length;
        while (end > 0 && slice[end - 1] == 0) end--;
        if (maxLength is > 0 && end > maxLength.Value) end = maxLength.Value;
        return TinCatConstants.WireEncoding.GetString(slice[..end]);
    }

    internal static byte[]? ReadMemBlock(ReadOnlySpan<byte> data, ref int pos, string fieldName)
    {
        Ensure(data, pos, 4, fieldName);
        int len = BinaryPrimitives.ReadInt32LittleEndian(data.Slice(pos, 4));
        pos += 4;
        if (len <= 0) return null;
        Ensure(data, pos, len, fieldName);
        var bytes = data.Slice(pos, len).ToArray();
        pos += len;
        return bytes;
    }

    static void Ensure(ReadOnlySpan<byte> data, int pos, int needed, string fieldName)
    {
        if (needed < 0 || pos < 0 || pos > data.Length || needed > data.Length - pos)
            throw new InvalidDataException($"NETMSG body truncated while reading '{fieldName}' (need {needed} bytes at offset {pos}, length {data.Length}).");
    }
}

/// <summary>
/// Allocates and tracks CommLayer request tickets (<c>TicketTable::AllocTicketId</c> T 1002a1c0,
/// <c>GetRequestType</c> T 1002a240, single-use release T 1002a320; <c>docs/message-catalog.md</c> "Tickets") [known].
/// </summary>
public sealed class TinCatTicketTable
{
    readonly object sync = new();
    readonly Dictionary<uint, ushort> active = new();
    uint nextTicket = 1;

    /// <summary>Sentinel returned for unknown tickets (T 1002a240).</summary>
    public const ushort UnknownRequestType = 0x107;

    /// <summary>Allocates a fresh non-zero ticket id mapped to <paramref name="requestType"/>.</summary>
    public uint Allocate(ushort requestType)
    {
        lock (sync)
        {
            uint id = nextTicket++;
            if (nextTicket == 0) nextTicket = 1;
            active[id] = requestType;
            return id;
        }
    }

    /// <summary>Returns the request type registered for <paramref name="ticketId"/>, or <see cref="UnknownRequestType"/>.</summary>
    public ushort Peek(uint ticketId)
    {
        lock (sync) return active.TryGetValue(ticketId, out ushort req) ? req : UnknownRequestType;
    }

    /// <summary>Consumes and removes <paramref name="ticketId"/>, returning its request type.</summary>
    public bool TryConsume(uint ticketId, out ushort requestType)
    {
        lock (sync) return active.Remove(ticketId, out requestType);
    }
}
