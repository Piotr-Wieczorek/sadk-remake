using System.Globalization;
using System.Security.Cryptography;
using Sadk.Net.CommLayer;
using Sadk.Net.TinCat;
using Sadk.Net.Transport;

namespace Sadk.Net.Lobby;

/// <summary>Connection and authentication state of <see cref="TinCatLobbyClient"/>.</summary>
public enum LobbyClientState : byte
{
    Disconnected = 0,
    Connecting = 1,
    CheckingVersion = 2,
    AuthenticatingKey = 3,
    AuthenticatingUser = 4,
    CheckingProperty = 5,
    LoggedIn = 6,
    Failed = 7,
}

/// <summary>Result of a <c>222 ConnectionData</c> lookup (<see cref="TinCatLobbyClient.RequestConnectionData"/>).</summary>
public sealed record LobbyConnectionData(uint ServerId, string Ip, uint Port, byte ErrorCode, string ErrorMessage);

/// <summary>
/// Full TinCat lobby server client over module <c>0x26B6</c> (<c>docs/protocol-overview.md</c>,
/// <c>docs/message-catalog.md</c>, <c>docs/sim/match-setup-room.md</c> §2.4–§3.3) [known; run against the lobby stub
/// <c>lobby/sadk_lobby</c> on 127.0.0.1, not against the original's service]:
/// <list type="number">
/// <item>TCP connect + TinCat <c>LOGMEON</c>/<c>LOGONACCEPTED</c></item>
/// <item><c>188 CheckVersion</c> (27.0) → <c>42 Result</c></item>
/// <item><c>201 StartAuthenticateSession</c> (ECDH NIST P-521) → <c>202 AckAuthenticateSession</c></item>
/// <item><c>204 AuthenticateUser</c> (or <c>203 SelfRegistration</c>) → <c>207 SessionKey</c> (or <c>42 Result</c> refusal)</item>
/// <item><c>161 PropertyGet</c> (1, 1) → <c>162 PropertyData</c> (&lt;= 1000) + <c>42 Result</c></item>
/// <item>Subscribes directly to the hosted games list (<c>171 RegObserverServerList</c> type 5) and requests referee assignment
/// (<c>189 AssignServer</c> type 4 / subtype 4), skipping character selection and village entry.</item>
/// </list>
/// </summary>
public sealed class TinCatLobbyClient : IDisposable
{
    /// <summary>Protocol major version sent in <c>188 CheckVersion</c> (27, <c>docs/message-catalog.md</c>) [PROVEN].</summary>
    public const short ProtocolVersionMajor = 27;
    /// <summary>Protocol minor version sent in <c>188 CheckVersion</c> (0) [PROVEN].</summary>
    public const short ProtocolVersionMinor = 0;

    /// <summary><c>LobbyComm::ServerList.hostedGameId</c> sentinel: not hosting (<c>S 007db520</c>).</summary>
    public const uint NoHostedGameId = 0xFFFFFFFF;
    /// <summary><c>LobbyComm::ServerList.hostedGameId</c> sentinel: <c>168 AddGameServer</c> sent, waiting for <c>153</c> (<c>S 007db524</c>).</summary>
    public const uint PendingHostedGameId = 0xFFFFFFFE;

    /// <summary>Server type for hosted multiplayer matches (<c>docs/message-catalog.md</c>).</summary>
    public const byte ServerTypeGame = 5;
    /// <summary>Server subtype for multiplayer matches (<c>S 0046a440</c>).</summary>
    public const byte ServerSubtypeMultiplayer = 1;
    /// <summary>Server type/subtype for referee assignment (<c>189 AssignServer</c>, <c>docs/MATCH_START.md</c>).</summary>
    public const byte ServerTypeReferee = 4;
    public const byte ServerSubtypeReferee = 4;

    const ushort TicketCheckVersion = 0x001;
    const ushort TicketAuthStart = 0x002;
    const ushort TicketAuthUser = 0x003;
    const ushort TicketPropertyGet = 0x004;
    const ushort TicketRegObserver = 0x005;
    const ushort TicketAssignReferee = 0x108;
    const ushort TicketAddGameServer = 0x109;
    const ushort TicketChangeGameServer = 0x10A;
    const ushort TicketRemoveGameServer = 0x10B;
    const ushort TicketRequestConnData = 0x10C;
    const ushort TicketRequestServers = 0x10D;

    readonly NetMsgCodec codec;
    readonly TinCatTicketTable tickets = new();
    readonly List<LobbyGameInfo> games = new();
    readonly Dictionary<uint, LobbyGameInfo> gamesById = new();

    TinCatPeer? peer;
    ECDiffieHellman? authKey;
    byte[]? sharedSecret;
    string pendingUsername = "";
    string pendingPassword = "";
    string pendingCdKey = "";
    bool pendingCreateAccount;
    bool propertyOk;
    bool disposed;

    public TinCatLobbyClient(NetMsgSchema? schema = null)
    {
        codec = new NetMsgCodec(schema ?? NetMsgSchema.CreateBuiltinLobbySchema());
    }

    public LobbyClientState State { get; private set; } = LobbyClientState.Disconnected;
    public string Username { get; private set; } = "";
    public string CdKey { get; private set; } = "";
    public uint PermId { get; private set; }
    public byte[]? SessionKey { get; private set; }
    public uint RefereeServerId { get; private set; }
    public uint HostedGameId { get; private set; } = NoHostedGameId;
    public string? LastError { get; private set; }

    /// <summary>Currently known hosted multiplayer games in arrival order (<c>docs/sim/match-setup-room.md</c> §3.2).</summary>
    public IReadOnlyList<LobbyGameInfo> Games => games;

    public event Action? LoggedIn;
    public event Action<string>? LoginFailed;
    public event Action<LobbyGameInfo>? GameAddedOrUpdated;
    public event Action<uint>? GameRemoved;
    public event Action<uint>? GameCreated;
    public event Action<byte, string>? GameCreateFailed;
    public event Action<uint>? RefereeAssigned;
    public event Action<LobbyConnectionData>? ConnectionDataReceived;
    public event Action<string>? Disconnected;

    /// <summary>
    /// Starts connecting to the TinCat lobby server and authenticating with the supplied credentials.
    /// Call <see cref="Pump"/> each frame to advance the handshake and dispatch events.
    /// </summary>
    public void ConnectAndLogin(
        string host,
        int port,
        string username,
        string password,
        string cdKey = "",
        bool createAccount = false,
        TimeSpan? timeout = null)
    {
        Disconnect();

        if (string.IsNullOrWhiteSpace(host) || port <= 0)
        {
            FailLogin("Missing lobby server host or port.");
            return;
        }
        if (string.IsNullOrWhiteSpace(username))
        {
            FailLogin("Username is required.");
            return;
        }

        pendingUsername = username.Trim();
        pendingPassword = password ?? "";
        pendingCdKey = cdKey ?? "";
        pendingCreateAccount = createAccount;
        Username = pendingUsername;
        CdKey = pendingCdKey;
        PermId = 0;
        SessionKey = null;
        RefereeServerId = 0;
        HostedGameId = NoHostedGameId;
        LastError = null;
        propertyOk = false;
        games.Clear();
        gamesById.Clear();

        State = LobbyClientState.Connecting;
        try
        {
            peer = TinCatPeer.ConnectInBackground(host, port, timeout ?? TimeSpan.FromSeconds(10));
        }
        catch (Exception ex)
        {
            FailLogin(ex.Message);
        }
    }

    /// <summary>
    /// Drains pending TinCat transport events and drives the lobby state machine. Call once per frame on the main thread.
    /// </summary>
    public void Pump()
    {
        var current = peer;
        if (current is null) return;

        while (current.TryReceive(out var ev))
        {
            switch (ev.Kind)
            {
                case TinCatEventKind.LoggedIn:
                    OnTransportLoggedIn();
                    break;

                case TinCatEventKind.ConnectionNotEstablished:
                    FailLogin(ev.Reason ?? "Could not connect to lobby server.");
                    return;

                case TinCatEventKind.ConnectionLost:
                case TinCatEventKind.ConnectionClosed:
                case TinCatEventKind.LoggedOut:
                    OnTransportClosed(ev.Reason ?? "Disconnected from lobby server.");
                    return;

                case TinCatEventKind.DataReceived:
                    if (ev.ModuleId == TinCatConstants.ModuleCommLayer && ev.Body is not null)
                        HandleCommMessage(ev.MessageType, ev.Body);
                    break;
            }
        }
    }

    /// <summary>
    /// Registers a hosted multiplayer game with the lobby (<c>168 AddGameServer</c>; <c>ServerList::CreateGameServer</c> S 0046aaa0).
    /// Returns false if not logged in or already hosting.
    /// </summary>
    public bool CreateGameServer(
        string name,
        string description,
        string mapName,
        uint gamePort,
        ushort maxPlayers,
        ushort humanPlayers = 1,
        ushort aiPlayers = 0,
        byte gameMode = 1,
        bool hardcore = false,
        string? passwordMarker = null,
        string advertisedIp = "")
    {
        if (State != LobbyClientState.LoggedIn || HostedGameId != NoHostedGameId) return false;
        HostedGameId = PendingHostedGameId;
        uint ticket = tickets.Allocate(TicketAddGameServer);
        byte[]? cipher = string.IsNullOrEmpty(passwordMarker) ? null : TinCatConstants.WireEncoding.GetBytes(passwordMarker);
        SendComm(168, new Dictionary<string, object?>
        {
            ["name"] = name,
            ["description"] = description,
            ["ip"] = advertisedIp,
            ["port"] = gamePort,
            ["server_type"] = ServerTypeGame,
            ["server_subtype"] = ServerSubtypeMultiplayer,
            ["cipher"] = cipher,
            ["version"] = "1.0",
            ["max_players"] = maxPlayers,
            ["max_spectators"] = humanPlayers,
            ["ai_players"] = aiPlayers,
            ["room_id"] = 0u,
            ["level"] = (byte)0,
            ["game_mode"] = gameMode,
            ["hardcore"] = hardcore,
            ["map"] = mapName,
            ["running"] = false,
            ["locked_config"] = false,
            ["automatic_join"] = false,
            ["data"] = null,
            ["ticket_id"] = ticket,
        });
        return true;
    }

    /// <summary>
    /// Updates the currently hosted game entry (<c>177 ChangeGameServer</c>; <c>ServerList::UpdateGameServer</c> S 0046aff0).
    /// </summary>
    public bool UpdateGameServer(
        string name,
        string description,
        string mapName,
        ushort maxPlayers,
        ushort humanPlayers,
        ushort aiPlayers,
        byte gameMode,
        bool hardcore,
        bool passwordProtected,
        bool running = false)
    {
        if (State != LobbyClientState.LoggedIn || HostedGameId is NoHostedGameId or PendingHostedGameId) return false;
        uint ticket = tickets.Allocate(TicketChangeGameServer);
        // S 0046aff0: literal "PASSWORD" when a password digest is set; empty otherwise (real password never leaves host)
        byte[]? cipher = passwordProtected ? TinCatConstants.WireEncoding.GetBytes("PASSWORD") : null;
        SendComm(177, new Dictionary<string, object?>
        {
            ["name"] = name,
            ["description"] = description,
            ["cipher"] = cipher,
            ["max_players"] = maxPlayers,
            ["max_spectators"] = humanPlayers,
            ["ai_players"] = aiPlayers,
            ["room_id"] = 0u,
            ["level"] = (byte)0,
            ["game_mode"] = gameMode,
            ["hardcore"] = hardcore,
            ["map"] = mapName,
            ["running"] = running,
            ["locked_config"] = false,
            ["data"] = null,
            ["property_mask"] = 0u,
            ["ticket_id"] = ticket,
        });
        return true;
    }

    /// <summary>
    /// Removes the currently hosted game entry (<c>169 RemoveServer</c>).
    /// </summary>
    public bool RemoveGameServer(bool running = false)
    {
        if (State != LobbyClientState.LoggedIn || HostedGameId is NoHostedGameId or PendingHostedGameId) return false;
        uint ticket = tickets.Allocate(TicketRemoveGameServer);
        SendComm(169, new Dictionary<string, object?>
        {
            ["server_id"] = HostedGameId,
            ["running"] = running,
            ["ticket_id"] = ticket,
        });
        return true;
    }

    /// <summary>
    /// Requests the current list of hosted games (<c>166 RequestServers</c>).
    /// </summary>
    public bool RefreshGameList()
    {
        if (State != LobbyClientState.LoggedIn) return false;
        uint ticket = tickets.Allocate(TicketRequestServers);
        SendComm(166, new Dictionary<string, object?>
        {
            ["server_id"] = 0u,
            ["room_id"] = 0u,
            ["server_type"] = ServerTypeGame,
            ["server_subtype"] = ServerSubtypeMultiplayer,
            ["selection"] = 0u,
            ["ticket_id"] = ticket,
        });
        return true;
    }

    /// <summary>
    /// Requests connection data (<c>221 RequestConnectionData</c> → <c>222 ConnectionData</c>) for a game or referee server id.
    /// </summary>
    public bool RequestConnectionData(uint serverId)
    {
        if (State != LobbyClientState.LoggedIn || serverId == 0) return false;
        uint ticket = tickets.Allocate(TicketRequestConnData);
        SendComm(221, new Dictionary<string, object?>
        {
            ["perm_id"] = PermId,
            ["server_id"] = serverId,
            ["ticket_id"] = ticket,
        });
        return true;
    }

    /// <summary>
    /// Requests referee server assignment (<c>189 AssignServer</c> type 4 / subtype 4; <c>docs/MATCH_START.md</c> Phase 1).
    /// </summary>
    public bool RequestRefereeServer()
    {
        if (State != LobbyClientState.LoggedIn) return false;
        uint ticket = tickets.Allocate(TicketAssignReferee);
        SendComm(189, new Dictionary<string, object?>
        {
            ["server_type"] = ServerTypeReferee,
            ["server_subtype"] = ServerSubtypeReferee,
            ["ticket_id"] = ticket,
        });
        return true;
    }

    /// <summary>Looks up a known hosted game by server id.</summary>
    public LobbyGameInfo? FindGame(uint serverId) => gamesById.TryGetValue(serverId, out var g) ? g : null;

    /// <summary>Disconnects from the lobby server and clears session state.</summary>
    public void Disconnect()
    {
        authKey?.Dispose();
        authKey = null;
        sharedSecret = null;
        if (peer is not null)
        {
            try { peer.Dispose(); } catch { /* ignore */ }
            peer = null;
        }
        State = LobbyClientState.Disconnected;
        HostedGameId = NoHostedGameId;
    }

    public void Dispose()
    {
        if (disposed) return;
        disposed = true;
        Disconnect();
    }

    // ---- Handshake & dispatch ----

    void OnTransportLoggedIn()
    {
        State = LobbyClientState.CheckingVersion;
        uint ticket = tickets.Allocate(TicketCheckVersion);
        SendComm(188, new Dictionary<string, object?>
        {
            ["version"] = ProtocolVersionMajor,
            ["subversion"] = ProtocolVersionMinor,
            ["ticket_id"] = ticket,
        });
    }

    void OnTransportClosed(string reason)
    {
        bool wasLoggedIn = State == LobbyClientState.LoggedIn;
        Disconnect();
        if (wasLoggedIn)
        {
            LastError = reason;
            Disconnected?.Invoke(reason);
        }
        else if (State != LobbyClientState.Failed)
        {
            FailLogin(reason);
        }
    }

    void HandleCommMessage(ushort outerType, byte[] body)
    {
        Dictionary<string, object?> fields;
        ushort msgType;
        try
        {
            (msgType, fields) = codec.DecodePropertySet(body);
        }
        catch (KeyNotFoundException)
        {
            return; // ignore unsolicited message types outside the lobby/browser schema
        }
        catch (Exception e) when (e is InvalidDataException or ArgumentException or IndexOutOfRangeException or OverflowException
                                      or FormatException or EndOfStreamException or InvalidCastException)
        {
            return; // a body that does not read is dropped, it never stops the frame that pumps the lobby
        }

        uint ticket = GetUInt32(fields, "ticket_id");

        switch (msgType)
        {
            case 42: // Result
                HandleResult(fields, ticket);
                break;

            case 202: // AckAuthenticateSession
                HandleAckAuthSession(fields, ticket);
                break;

            case 207: // SessionKey
                HandleSessionKey(fields, ticket);
                break;

            case 162: // PropertyData
                HandlePropertyData(fields, ticket);
                break;

            case 170: // GameServerData
                HandleGameServerData(fields, ticket);
                break;

            case 169: // RemoveServer (pushed with ticket 0)
                HandleRemoveServerPush(fields);
                break;

            case 153: // AddResult
                HandleAddResult(fields, ticket);
                break;

            case 222: // ConnectionData
                HandleConnectionData(fields, ticket);
                break;
        }
    }

    void HandleResult(Dictionary<string, object?> fields, uint ticket)
    {
        byte err = GetByte(fields, "errorcode");
        string msg = GetString(fields, "errormsg");
        if (!tickets.TryConsume(ticket, out ushort req)) return;

        switch (req)
        {
            case TicketCheckVersion:
                if (err != 0) { FailLogin(FormatError("Version check failed", err, msg)); return; }
                State = LobbyClientState.AuthenticatingKey;
                var (key, pubDer) = LobbyAuthCrypto.BeginClientAuth();
                authKey?.Dispose();
                authKey = key;
                uint authTicket = tickets.Allocate(TicketAuthStart);
                SendComm(201, new Dictionary<string, object?>
                {
                    ["key"] = pubDer,
                    ["ticket_id"] = authTicket,
                });
                break;

            case TicketAuthStart:
            case TicketAuthUser:
                FailLogin(FormatError("Authentication failed", err, msg));
                break;

            case TicketPropertyGet:
                if (err != 0 || !propertyOk)
                {
                    FailLogin(FormatError("Lobby version gate rejected client", err, msg));
                    return;
                }
                CompleteLogin();
                break;

            case TicketRemoveGameServer:
                if (err == 0 && HostedGameId is not (NoHostedGameId or PendingHostedGameId))
                    HostedGameId = NoHostedGameId;
                break;
        }
    }

    void HandleAckAuthSession(Dictionary<string, object?> fields, uint ticket)
    {
        if (!tickets.TryConsume(ticket, out ushort req) || req != TicketAuthStart) return;
        if (authKey is null) { FailLogin("Unexpected AckAuthenticateSession."); return; }

        if (fields.TryGetValue("cipher", out var raw) && raw is byte[] replyCipher)
        {
            try
            {
                sharedSecret = LobbyAuthCrypto.CompleteClientAuth(authKey, replyCipher);
            }
            catch (Exception ex)
            {
                FailLogin($"ECDH handshake failed: {ex.Message}");
                return;
            }
            finally
            {
                authKey.Dispose();
                authKey = null;
            }

            State = LobbyClientState.AuthenticatingUser;
            byte[] plaintext = pendingCreateAccount
                ? LobbyAuthCrypto.EncodeCreateUserPlaintext(pendingUsername, pendingPassword, pendingCdKey)
                : LobbyAuthCrypto.EncodeAuthUserPlaintext(pendingUsername, pendingPassword, pendingCdKey);
            byte[] cipher = LobbyAuthCrypto.EncryptWithRandomIv(sharedSecret, plaintext);
            uint userTicket = tickets.Allocate(TicketAuthUser);
            SendComm(pendingCreateAccount ? (ushort)203 : (ushort)204, new Dictionary<string, object?>
            {
                ["cipher"] = cipher,
                ["ticket_id"] = userTicket,
            });
        }
        else
        {
            FailLogin("Server returned empty ECDH reply.");
        }
    }

    void HandleSessionKey(Dictionary<string, object?> fields, uint ticket)
    {
        if (!tickets.TryConsume(ticket, out ushort req) || req != TicketAuthUser) return;
        PermId = GetUInt32(fields, "perm_id");
        // message-catalog.md (207): a missing or short cipher fails the decryption, and the original fails the login with
        // OnError 0xCB and disconnects; so does the remake (no session key: the referee token could not be encrypted)
        if (!(fields.TryGetValue("cipher", out var raw) && raw is byte[] cipher && cipher.Length >= TwofishCipher.BlockSize && sharedSecret is not null))
        {
            FailLogin("The server sent no session key (0xCB).");
            return;
        }
        try { SessionKey = LobbyAuthCrypto.DecryptWithIv(sharedSecret, cipher); }
        catch (Exception ex) { FailLogin($"Failed to decrypt SessionKey: {ex.Message}"); return; }
        pendingPassword = "";

        State = LobbyClientState.CheckingProperty;
        uint propTicket = tickets.Allocate(TicketPropertyGet);
        SendComm(161, new Dictionary<string, object?>
        {
            ["kategory"] = 1,
            ["index"] = 1,
            ["ticket_id"] = propTicket,
        });
    }

    void HandlePropertyData(Dictionary<string, object?> fields, uint ticket)
    {
        if (tickets.Peek(ticket) != TicketPropertyGet) return;
        int val = GetInt32(fields, "value");
        propertyOk = val <= 1000;
    }

    void CompleteLogin()
    {
        State = LobbyClientState.LoggedIn;
        // Skip character selection and village entry: immediately subscribe to hosted multiplayer games (type 5)
        // and request referee server assignment (type 4 / subtype 4).
        uint obsTicket = tickets.Allocate(TicketRegObserver);
        SendComm(171, new Dictionary<string, object?>
        {
            ["send_all"] = true,
            ["server_type"] = ServerTypeGame,
            ["room_id"] = 0u,
            ["level"] = (byte)0,
            ["game_mode"] = (byte)0,
            ["hardcore"] = (byte)0,
            ["selection"] = 0u,
            ["ticket_id"] = obsTicket,
        });
        RequestRefereeServer();
        LoggedIn?.Invoke();
    }

    void HandleGameServerData(Dictionary<string, object?> fields, uint ticket)
    {
        byte st = GetByte(fields, "server_type");
        byte sub = GetByte(fields, "server_subtype");

        if (ticket != 0 && tickets.Peek(ticket) == TicketAssignReferee)
        {
            tickets.TryConsume(ticket, out _);
            if (st == ServerTypeReferee && sub == ServerSubtypeReferee)
            {
                RefereeServerId = GetUInt32(fields, "server_id");
                RefereeAssigned?.Invoke(RefereeServerId);
            }
            return;
        }

        if (st != ServerTypeGame || sub != ServerSubtypeMultiplayer) return;

        uint sid = GetUInt32(fields, "server_id");
        if (gamesById.TryGetValue(sid, out var existing))
        {
            existing.UpdateFromGameServerData(fields);
            GameAddedOrUpdated?.Invoke(existing);
        }
        else
        {
            var info = LobbyGameInfo.FromGameServerData(fields);
            games.Add(info);
            gamesById[sid] = info;
            GameAddedOrUpdated?.Invoke(info);
        }
    }

    void HandleRemoveServerPush(Dictionary<string, object?> fields)
    {
        uint sid = GetUInt32(fields, "server_id");
        if (!gamesById.Remove(sid, out var existing)) return;
        games.Remove(existing);
        GameRemoved?.Invoke(sid);
    }

    void HandleAddResult(Dictionary<string, object?> fields, uint ticket)
    {
        if (!tickets.TryConsume(ticket, out ushort req) || req != TicketAddGameServer) return;
        byte err = GetByte(fields, "errorcode");
        string msg = GetString(fields, "errormsg");
        uint id = GetUInt32(fields, "id");
        if (err == 0)
        {
            HostedGameId = id;
            GameCreated?.Invoke(id);
        }
        else
        {
            HostedGameId = NoHostedGameId;
            GameCreateFailed?.Invoke(err, msg);
        }
    }

    void HandleConnectionData(Dictionary<string, object?> fields, uint ticket)
    {
        tickets.TryConsume(ticket, out _);
        var data = new LobbyConnectionData(
            ServerId: GetUInt32(fields, "server_id"),
            Ip: GetString(fields, "ip"),
            Port: GetUInt32(fields, "port"),
            ErrorCode: GetByte(fields, "errorcode"),
            ErrorMessage: GetString(fields, "errormsg"));
        ConnectionDataReceived?.Invoke(data);
    }

    void SendComm(ushort typeId, IReadOnlyDictionary<string, object?> values)
    {
        var body = codec.EncodePropertySet(typeId, values);
        peer?.SendData(TinCatConstants.ServerId, TinCatConstants.ModuleCommLayer, typeId, body);
    }

    void FailLogin(string message)
    {
        Disconnect();
        State = LobbyClientState.Failed;
        LastError = message;
        LoginFailed?.Invoke(message);
    }

    static string FormatError(string prefix, byte err, string msg) =>
        string.IsNullOrEmpty(msg) ? $"{prefix} (error {err})." : $"{prefix}: {msg} (error {err}).";

    static uint GetUInt32(IReadOnlyDictionary<string, object?> f, string k) =>
        f.TryGetValue(k, out var v) && v is not null ? Convert.ToUInt32(v, CultureInfo.InvariantCulture) : 0u;
    static int GetInt32(IReadOnlyDictionary<string, object?> f, string k) =>
        f.TryGetValue(k, out var v) && v is not null ? Convert.ToInt32(v, CultureInfo.InvariantCulture) : 0;
    static byte GetByte(IReadOnlyDictionary<string, object?> f, string k) =>
        f.TryGetValue(k, out var v) && v is not null ? Convert.ToByte(v, CultureInfo.InvariantCulture) : (byte)0;
    static string GetString(IReadOnlyDictionary<string, object?> f, string k) =>
        f.TryGetValue(k, out var v) && v is string s ? s : "";
}
