using System.Buffers.Binary;
using System.Globalization;
using Sadk.Net.CommLayer;
using Sadk.Net.TinCat;
using Sadk.Net.Transport;

namespace Sadk.Net.Lobby;

/// <summary>Connection state of <see cref="TinCatRefereeClient"/>.</summary>
public enum RefereeClientState : byte
{
    Disconnected = 0,
    Connecting = 1,
    CheckingVersion = 2,
    RequestingChallenge = 3,
    SendingToken = 4,
    AwaitingLoginSuccess = 5,
    Ready = 6,
    Failed = 7,
}

/// <summary>
/// TinCat referee client (<c>LobbyComm::RefereeServerConnection</c>, category 3 LobbyMessages over <c>74 SendGameData</c>;
/// <c>docs/MATCH_START.md</c>, <c>lobby/sadk_lobby/referee.py</c>, <c>lobby/sadk_lobby/wagers.py</c>) [known; run against the
/// lobby stub's referee on 127.0.0.1]:
/// performs base token login (<c>188</c> → <c>42</c> → <c>211</c> → <c>212</c> → <c>213</c> → <c>153</c>), waits for the
/// server-pushed <c>0xDCA LoginSuccess</c> (validating <c>PermID</c>, S 0047ac20), and supports <c>0xDB6 RegisterGame</c> →
/// <c>0xDB7</c>/<c>0xDB8</c> (<c>GameSeed</c>), <c>0xDD4 GiveUpGame</c>, <c>0xDC0 FinishGame</c> and <c>0xDAC ClaimChest</c>.
/// </summary>
public sealed class TinCatRefereeClient : IDisposable
{
    public const byte RefereeCategory = 3;
    public const ushort MsgClaimChest = 0xDAC;
    public const ushort MsgClaimChestAck = 0xDAD;
    public const ushort MsgClaimChestResult = 0xDAE;
    public const ushort MsgRegisterGame = 0xDB6;
    public const ushort MsgRegisterGameAck = 0xDB7;
    public const ushort MsgRegisterGameResult = 0xDB8;
    public const ushort MsgFinishGame = 0xDC0;
    public const ushort MsgFinishGameAck = 0xDC1;
    public const ushort MsgFinishGameResult = 0xDC2;
    public const ushort MsgLoginSuccess = 0xDCA;
    public const ushort MsgLoginFailed = 0xDCB;
    public const ushort MsgGiveUpGame = 0xDD4;
    public const ushort MsgGiveUpGameAck = 0xDD5;

    const ushort TicketCheckVersion = 0x201;
    const ushort TicketTokenStart = 0x202;
    const ushort TicketSendToken = 0x203;

    readonly NetMsgCodec codec;
    readonly TinCatTicketTable tickets = new();
    TinCatPeer? peer;
    uint localPermId;
    string localUsername = "";
    byte[] localSessionKey = Array.Empty<byte>();
    byte[] localCdKeyHash = Array.Empty<byte>();
    bool disposed;

    public TinCatRefereeClient(NetMsgSchema? schema = null)
    {
        codec = new NetMsgCodec(schema ?? NetMsgSchema.CreateBuiltinLobbySchema());
    }

    public RefereeClientState State { get; private set; } = RefereeClientState.Disconnected;
    public string? LastError { get; private set; }

    public event Action? LoginSucceeded;
    public event Action<string>? LoginFailed;
    public event Action<uint, uint>? RegisterGameAcknowledged;
    public event Action<uint, uint>? RegisterGameSucceeded;
    public event Action<uint, uint, string>? RegisterGameFailed;
    public event Action<uint, uint>? GiveUpAcknowledged;
    public event Action<uint, uint>? FinishGameResult;
    public event Action<uint, uint, string>? ClaimChestResult;

    /// <summary>
    /// Connects to the referee endpoint returned by <c>222 ConnectionData</c> and runs the token login handshake.
    /// </summary>
    public void Connect(
        string host,
        int port,
        uint permId,
        string username,
        byte[] sessionKey,
        string? cdKey = null,
        TimeSpan? timeout = null)
    {
        Disconnect();
        localPermId = permId;
        localUsername = username;
        localSessionKey = (byte[])sessionKey.Clone();
        localCdKeyHash = string.IsNullOrEmpty(cdKey) ? Array.Empty<byte>() : LobbyAuthCrypto.HashCdKey(cdKey);
        LastError = null;
        State = RefereeClientState.Connecting;
        try
        {
            peer = TinCatPeer.ConnectInBackground(host, port, timeout ?? TimeSpan.FromSeconds(10));
        }
        catch (Exception ex)
        {
            Fail(ex.Message);
        }
    }

    /// <summary>Drains transport events and advances the referee handshake/protocol.</summary>
    public void Pump()
    {
        var current = peer;
        if (current is null) return;

        while (current.TryReceive(out var ev))
        {
            switch (ev.Kind)
            {
                case TinCatEventKind.LoggedIn:
                    State = RefereeClientState.CheckingVersion;
                    uint ticket = tickets.Allocate(TicketCheckVersion);
                    SendComm(188, new Dictionary<string, object?>
                    {
                        ["version"] = TinCatLobbyClient.ProtocolVersionMajor,
                        ["subversion"] = TinCatLobbyClient.ProtocolVersionMinor,
                        ["ticket_id"] = ticket,
                    });
                    break;

                case TinCatEventKind.ConnectionNotEstablished:
                case TinCatEventKind.ConnectionLost:
                case TinCatEventKind.ConnectionClosed:
                case TinCatEventKind.LoggedOut:
                    Fail(ev.Reason ?? "Referee connection closed.");
                    return;

                case TinCatEventKind.DataReceived:
                    if (ev.ModuleId == TinCatConstants.ModuleCommLayer && ev.Body is not null)
                        HandleCommMessage(ev.Body);
                    break;
            }
        }
    }

    /// <summary>
    /// Sends <c>0xDB6 RegisterGame</c> (<c>RefereeServerConnection::RegisterGame</c> S 00479840,
    /// <c>wagers.py:parse_register_game</c>): MSB-first bit stream carrying
    /// <c>GameID(32), MapGUID(128), MapName(u8+bytes), MapSettings(u8+bytes), RankedGame(1 bit), Wager(32), AIPlayer(8), AvatarID[6](6×32)</c>.
    /// </summary>
    public bool RegisterGame(
        uint gameId,
        ReadOnlySpan<byte> mapGuid16,
        string mapName,
        string mapSettings,
        bool rankedGame,
        uint wager,
        byte aiCount,
        ReadOnlySpan<uint> avatarIds6)
    {
        if (State != RefereeClientState.Ready) return false;
        if (mapGuid16.Length != 16) throw new ArgumentException("MapGUID must be 16 bytes.", nameof(mapGuid16));
        if (avatarIds6.Length != 6) throw new ArgumentException("RegisterGame requires 6 avatar IDs.", nameof(avatarIds6));

        var w = new LobbyBitWriter();
        w.WriteBits(gameId, 32);
        w.WriteBytes(mapGuid16);
        w.WriteString(mapName);
        w.WriteString(mapSettings);
        w.WriteBool(rankedGame);
        w.WriteBits(wager, 32);
        w.WriteBits(aiCount, 8);
        for (int i = 0; i < 6; i++) w.WriteBits(avatarIds6[i], 32);

        SendRefereeMessage(MsgRegisterGame, w.ToArray());
        return true;
    }

    /// <summary>Sends <c>0xDD4 GiveUpGame</c>: <c>GameID(32), MapGUID(128)</c>.</summary>
    public bool SendGiveUpGame(uint gameId, ReadOnlySpan<byte> mapGuid16)
    {
        if (State != RefereeClientState.Ready) return false;
        var w = new LobbyBitWriter();
        w.WriteBits(gameId, 32);
        w.WriteBytes(mapGuid16);
        SendRefereeMessage(MsgGiveUpGame, w.ToArray());
        return true;
    }

    /// <summary>Sends <c>0xDC0 FinishGame</c>: <c>GameID(32), MapGUID(128), MapSettings(u8+bytes), Winner(32)</c>.</summary>
    public bool SendFinishGame(uint gameId, ReadOnlySpan<byte> mapGuid16, string mapSettings, uint winnerAvatarId)
    {
        if (State != RefereeClientState.Ready) return false;
        var w = new LobbyBitWriter();
        w.WriteBits(gameId, 32);
        w.WriteBytes(mapGuid16);
        w.WriteString(mapSettings);
        w.WriteBits(winnerAvatarId, 32);
        SendRefereeMessage(MsgFinishGame, w.ToArray());
        return true;
    }

    /// <summary>Sends <c>0xDAC ClaimChest</c>: <c>GameID(32), MapGUID(128), ActorID(32), ChestID(32)</c>.</summary>
    public bool SendClaimChest(uint gameId, ReadOnlySpan<byte> mapGuid16, uint actorAvatarId, uint chestId)
    {
        if (State != RefereeClientState.Ready) return false;
        var w = new LobbyBitWriter();
        w.WriteBits(gameId, 32);
        w.WriteBytes(mapGuid16);
        w.WriteBits(actorAvatarId, 32);
        w.WriteBits(chestId, 32);
        SendRefereeMessage(MsgClaimChest, w.ToArray());
        return true;
    }

    public void Disconnect()
    {
        if (peer is not null)
        {
            try { peer.Dispose(); } catch { /* ignore */ }
            peer = null;
        }
        State = RefereeClientState.Disconnected;
    }

    public void Dispose()
    {
        if (disposed) return;
        disposed = true;
        Disconnect();
    }

    void HandleCommMessage(byte[] body)
    {
        ushort msgType;
        Dictionary<string, object?> fields;
        try { (msgType, fields) = codec.DecodePropertySet(body); }
        catch { return; }

        uint ticket = GetUInt32(fields, "ticket_id");

        switch (msgType)
        {
            case 42: // Result (CheckVersion)
                if (!tickets.TryConsume(ticket, out ushort req) || req != TicketCheckVersion) return;
                if (GetByte(fields, "errorcode") != 0) { Fail("Referee CheckVersion failed."); return; }
                State = RefereeClientState.RequestingChallenge;
                SendComm(211, new Dictionary<string, object?> { ["ticket_id"] = tickets.Allocate(TicketTokenStart) });
                break;

            case 212: // AckValidateTokenSession
                if (!tickets.TryConsume(ticket, out ushort req2) || req2 != TicketTokenStart) return;
                var nonce = fields.TryGetValue("nonce", out var n) && n is byte[] nb ? nb : Array.Empty<byte>();
                State = RefereeClientState.SendingToken;
                // the token goes encrypted with the lobby's session key, never in plain text
                if (localSessionKey.Length < 16)
                {
                    Fail("No session key for the referee token.");
                    return;
                }
                var tokenPlain = LobbyAuthCrypto.BuildTokenPlaintext(localPermId, localUsername, nonce, localCdKeyHash);
                var tokenCipher = LobbyAuthCrypto.EncryptWithRandomIv(localSessionKey, tokenPlain);
                SendComm(213, new Dictionary<string, object?>
                {
                    ["perm_id"] = localPermId,
                    ["cipher"] = tokenCipher,
                    ["ticket_id"] = tickets.Allocate(TicketSendToken),
                });
                break;

            case 153: // AddResult (SendToken ACK)
                if (!tickets.TryConsume(ticket, out ushort req3) || req3 != TicketSendToken) return;
                if (GetByte(fields, "errorcode") != 0) { Fail("Referee token authentication refused."); return; }
                State = RefereeClientState.AwaitingLoginSuccess;
                break;

            case 74: // SendGameData (referee LobbyMessage)
                HandleRefereeFrame(fields);
                break;
        }
    }

    void HandleRefereeFrame(Dictionary<string, object?> fields)
    {
        uint typeWord = GetUInt32(fields, "msg_type");
        byte category = (byte)((typeWord >> 12) & 0x7);
        ushort msgId = (ushort)(typeWord & 0xFFF);
        if (category != RefereeCategory) return;

        var data = fields.TryGetValue("data", out var d) && d is byte[] bytes ? bytes : Array.Empty<byte>();
        var r = new LobbyBitReader(data);

        switch (msgId)
        {
            case MsgLoginSuccess:
                if (data.Length < 4) return;
                uint permId = r.ReadUInt32();
                // S 0047ac20: PermID must match our own local perm id
                if (permId != localPermId) return;
                State = RefereeClientState.Ready;
                LoginSucceeded?.Invoke();
                break;

            case MsgLoginFailed:
                Fail("Referee rejected login (0xDCB).");
                break;

            case MsgRegisterGameAck:
                if (data.Length < 8) return;
                RegisterGameAcknowledged?.Invoke(r.ReadUInt32(), r.ReadUInt32());
                break;

            case MsgRegisterGameResult:
                if (data.Length < 8) return;
                uint gameId = r.ReadUInt32();
                uint result = r.ReadUInt32();
                if (result == 0)
                {
                    uint seed = data.Length >= 12 ? r.ReadUInt32() : 0u;
                    RegisterGameSucceeded?.Invoke(gameId, seed);
                }
                else
                {
                    string reason = r.RemainingBits >= 8 ? ReadStringOrEmpty(r) : "";
                    RegisterGameFailed?.Invoke(gameId, result, reason);
                }
                break;

            case MsgGiveUpGameAck:
                if (data.Length < 8) return;
                GiveUpAcknowledged?.Invoke(r.ReadUInt32(), r.ReadUInt32());
                break;

            case MsgFinishGameResult:
                if (data.Length < 8) return;
                FinishGameResult?.Invoke(r.ReadUInt32(), r.ReadUInt32());
                break;

            case MsgClaimChestResult:
                if (data.Length < 9) return;
                uint avatarId = r.ReadUInt32();
                uint chestId = r.ReadUInt32();
                string text = ReadStringOrEmpty(r);
                ClaimChestResult?.Invoke(avatarId, chestId, text);
                break;
        }
    }

    /// <summary>
    /// A string field of a referee frame; empty when the frame ends inside it (a short or malformed frame from the server
    /// must not throw out of <see cref="Pump"/>).
    /// </summary>
    static string ReadStringOrEmpty(LobbyBitReader r)
    {
        try { return r.ReadString(); }
        catch (Exception e) when (e is InvalidDataException or EndOfStreamException or ArgumentException or IndexOutOfRangeException)
        {
            return "";
        }
    }

    void SendRefereeMessage(ushort msgId, byte[] fields)
    {
        uint typeWord = ((uint)RefereeCategory << 12) | (msgId & 0xFFFu);
        SendComm(74, new Dictionary<string, object?>
        {
            ["msg_type"] = typeWord,
            ["data"] = fields,
        });
    }

    void SendComm(ushort typeId, IReadOnlyDictionary<string, object?> values)
    {
        var body = codec.EncodePropertySet(typeId, values);
        peer?.SendData(TinCatConstants.ServerId, TinCatConstants.ModuleCommLayer, typeId, body);
    }

    void Fail(string message)
    {
        Disconnect();
        State = RefereeClientState.Failed;
        LastError = message;
        LoginFailed?.Invoke(message);
    }

    static uint GetUInt32(IReadOnlyDictionary<string, object?> f, string k) =>
        f.TryGetValue(k, out var v) && v is not null ? Convert.ToUInt32(v, CultureInfo.InvariantCulture) : 0u;
    static byte GetByte(IReadOnlyDictionary<string, object?> f, string k) =>
        f.TryGetValue(k, out var v) && v is not null ? Convert.ToByte(v, CultureInfo.InvariantCulture) : (byte)0;
}
