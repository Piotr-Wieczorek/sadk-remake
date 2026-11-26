using System.Net;
using System.Security.Cryptography;
using Sadk.Net.CommLayer;
using Sadk.Net.Lobby;
using Sadk.Net.TinCat;
using Sadk.Net.Transport;
using Xunit;

namespace Sadk.Tests.Net;

/// <summary>
/// Tests for <see cref="NetMsgSchema.CreateBuiltinLobbySchema"/>, <see cref="LobbyServerConfig"/>,
/// <see cref="LobbyGameInfo"/>, <see cref="TinCatLobbyClient"/> and <see cref="TinCatRefereeClient"/>
/// against an in-process mock TinCat lobby &amp; referee server.
/// </summary>
public sealed class TinCatLobbyClientTests
{
    [Fact]
    public void BuiltinLobbySchema_HasAll25Templates_AndMatchesRealMsgDefsIfPresent()
    {
        var builtin = NetMsgSchema.CreateBuiltinLobbySchema();
        ushort[] expectedIds = { 42, 73, 74, 153, 161, 162, 166, 168, 169, 170, 171, 177, 188, 189, 192, 201, 202, 203, 204, 207, 211, 212, 213, 221, 222 };
        Assert.Equal(expectedIds.Length, builtin.Count);
        foreach (ushort id in expectedIds)
            Assert.True(builtin.TryGet(id, out _), $"Missing NETMSG {id}");

        // Validate against original installation msgdefs.ini if available on the machine
        string? home = Environment.GetEnvironmentVariable("HOME");
        string? candidate = home is not null ? Path.Combine(home, "sadk_game", "bin", "msgdefs.ini") : null;
        if (candidate is not null && File.Exists(candidate))
        {
            var real = NetMsgSchema.LoadFile(candidate);
            foreach (ushort id in expectedIds)
            {
                var bDef = builtin.Get(id);
                var rDef = real.Get(id);
                Assert.Equal(rDef.BodyFields.Count, bDef.BodyFields.Count);
                for (int i = 0; i < rDef.BodyFields.Count; i++)
                {
                    Assert.Equal(rDef.BodyFields[i].Name, bDef.BodyFields[i].Name);
                    Assert.Equal(rDef.BodyFields[i].Type, bDef.BodyFields[i].Type);
                }
            }
        }
    }

    [Fact]
    public void LobbyServerConfig_ParsesIniSection()
    {
        const string ini = """
            [LobbyServer]
            Host = 127.0.0.1
            Port = 3456

            [LobbyClient]
            Host = ignored
            Port = 9999
            """;
        var cfg = LobbyServerConfig.Parse(ini);
        Assert.Equal("127.0.0.1", cfg.Host);
        Assert.Equal(3456, cfg.Port);
        Assert.Equal("127.0.0.1:3456", cfg.FormatEndpoint());
        Assert.Equal(7070, LobbyServerConfig.DefaultPort);

        Assert.True(LobbyServerConfig.TryParseEndpoint("127.0.0.1:7070", out var h1, out var p1));
        Assert.Equal(("127.0.0.1", 7070), (h1, p1));
        Assert.True(LobbyServerConfig.TryParseEndpoint("lobby.example", out var h2, out var p2));
        Assert.Equal(("lobby.example", 7070), (h2, p2));
        Assert.True(LobbyServerConfig.TryParseEndpoint("[::1]:7075", out var h3, out var p3));
        Assert.Equal(("::1", 7075), (h3, p3));
        Assert.True(LobbyServerConfig.TryParseEndpoint("\"lobby.example\":7070", out var h4, out var p4));
        Assert.Equal(("lobby.example", 7070), (h4, p4));
        Assert.Equal("127.0.0.1", LobbyServerConfig.Parse("[LobbyServer]\nHost = \"127.0.0.1\"\nPort = 7070\n").Host);
        Assert.False(LobbyServerConfig.TryParseEndpoint("127.0.0.1:99999", out _, out _));
        Assert.False(LobbyServerConfig.TryParseEndpoint("", out _, out _));
    }

    [Fact]
    public void LobbyGameInfo_DescriptionRoundTrip_AndAtolParsing()
    {
        string desc = LobbyGameInfo.BuildDescription(34688, startResources: 2, winCondition: 1, fogOfWar: 0, wager: 250, new[] { "Alice", "Bob" });
        Assert.Equal("34688|2|1|0|250|Alice|Bob", desc);

        var info = new LobbyGameInfo();
        Assert.True(info.TryParseDescription(desc));
        Assert.Equal(34688, info.BuildVersion);
        Assert.Equal(2, info.StartResources);
        Assert.Equal(1, info.WinCondition);
        Assert.Equal(0, info.FogOfWar);
        Assert.Equal(250, info.Wager);
        Assert.Equal(new[] { "Alice", "Bob" }, info.PlayerNames);

        // Fewer than 6 tokens returns false (S 0048d810)
        Assert.False(info.TryParseDescription("34688|2|1|0|250"));
    }

    [Fact]
    public void AuthPlaintext_Encode204And203_MatchesOriginalLayout()
    {
        Assert.Equal("ABCD1234EFGH5678", LobbyAuthCrypto.NormalizeCdKey("abcd-1234-efgh-5678"));
        var hash = LobbyAuthCrypto.HashCdKey("abcd-1234");
        Assert.Equal(64, hash.Length);

        var auth = LobbyAuthCrypto.EncodeAuthUserPlaintext("alice", "pw123", "abcd-1234");
        Assert.Equal(5, auth[0]); // len("alice")
        Assert.Equal(5, auth[6]); // len("pw123")
        Assert.Equal(64, auth[12]); // SHA-512 len
        Assert.Equal(1 + 5 + 1 + 5 + 1 + 64 + 128, auth.Length);

        var reg = LobbyAuthCrypto.EncodeCreateUserPlaintext("alice", "pw123", "abcd-1234");
        var decoded = LobbyAuthCrypto.DecodeLoginBlob(reg);
        Assert.Equal("alice", decoded.Username);
        Assert.Equal("pw123", System.Text.Encoding.ASCII.GetString(decoded.PasswordRaw));
        Assert.Equal("ABCD1234", decoded.CdKey);
    }

    [Fact]
    public void LobbyClient_Login_ServerBrowser_CreateUpdateRemove_AndRefereeEndToEnd()
    {
        var schema = NetMsgSchema.CreateBuiltinLobbySchema();
        var codec = new NetMsgCodec(schema);

        using var mockLobby = TinCatPeer.Listen(IPAddress.Loopback, 0);
        using var mockReferee = TinCatPeer.Listen(IPAddress.Loopback, 0);

        byte[]? serverShared = null;
        byte[] serverSessionKey = RandomNumberGenerator.GetBytes(32);
        const uint permId = 42u;
        const uint refServerId = 77u;
        uint hostedSid = 500u;
        byte[]? refNonce = null;

        void PumpMockLobby()
        {
            while (mockLobby.TryReceive(out var ev))
            {
                if (ev.Kind != TinCatEventKind.DataReceived || ev.ModuleId != TinCatConstants.ModuleCommLayer || ev.Body is null) continue;
                var (msgType, fields) = codec.DecodePropertySet(ev.Body);
                uint ticket = fields.TryGetValue("ticket_id", out var t) && t is not null ? System.Convert.ToUInt32(t) : 0u;
                void Send(ushort id, Dictionary<string, object?> f) =>
                    mockLobby.SendData(ev.From, TinCatConstants.ModuleCommLayer, id, codec.EncodePropertySet(id, f));

                switch (msgType)
                {
                    case 188: // CheckVersion
                        Send(42, new() { ["errorcode"] = (byte)0, ["errormsg"] = null, ["ticket_id"] = ticket });
                        break;
                    case 201: // StartAuthenticateSession
                        var (reply202, shared) = LobbyAuthCrypto.ProcessClientAuth((byte[])fields["key"]!);
                        serverShared = shared;
                        Send(202, new() { ["cipher"] = reply202, ["ticket_id"] = ticket });
                        break;
                    case 204: // AuthenticateUser
                        var blob = LobbyAuthCrypto.DecryptWithIv(serverShared!, (byte[])fields["cipher"]!);
                        var (user, pw, _) = LobbyAuthCrypto.DecodeLoginBlob(blob);
                        if (System.Text.Encoding.ASCII.GetString(pw) != "correct")
                        {
                            Send(42, new() { ["errorcode"] = (byte)1, ["errormsg"] = "Wrong password", ["ticket_id"] = ticket });
                            break;
                        }
                        Assert.Equal("player1", user);
                        var skCipher = LobbyAuthCrypto.EncryptWithRandomIv(serverShared!, serverSessionKey);
                        Send(207, new() { ["perm_id"] = permId, ["cipher"] = skCipher, ["ticket_id"] = ticket });
                        break;
                    case 161: // PropertyGet
                        Send(162, new() { ["kategory"] = 1, ["index"] = 1, ["value"] = 0, ["ticket_id"] = ticket });
                        Send(42, new() { ["errorcode"] = (byte)0, ["errormsg"] = null, ["ticket_id"] = ticket });
                        break;
                    case 171: // RegObserverServerList (type 5) -> push existing game + Result
                        Send(170, new()
                        {
                            ["server_id"] = 101u, ["name"] = "Existing Game", ["owner_id"] = 9u,
                            ["description"] = "34688|2|1|0|0|HostOne", ["ip"] = "127.0.0.1", ["port"] = 5479u,
                            ["password_required"] = true, ["server_type"] = (byte)5, ["server_subtype"] = (byte)1,
                            ["version"] = "1.0", ["max_players"] = (ushort)4, ["cur_players"] = (ushort)1,
                            ["max_spectators"] = (ushort)1, ["cur_spectators"] = (ushort)0, ["ai_players"] = (ushort)1,
                            ["room_id"] = 0u, ["level"] = (byte)0, ["game_mode"] = (byte)1, ["hardcore"] = true,
                            ["map"] = "MP_4P_icicles", ["running"] = false, ["locked_config"] = false,
                            ["data"] = null, ["ticket_id"] = ticket,
                        });
                        Send(42, new() { ["errorcode"] = (byte)0, ["errormsg"] = null, ["ticket_id"] = ticket });
                        break;
                    case 189: // AssignServer (4/4 referee)
                        Send(170, new()
                        {
                            ["server_id"] = refServerId, ["name"] = "Referee", ["owner_id"] = 0u,
                            ["description"] = "", ["ip"] = "127.0.0.1", ["port"] = (uint)mockReferee.Port,
                            ["password_required"] = false, ["server_type"] = (byte)4, ["server_subtype"] = (byte)4,
                            ["version"] = "1.0", ["max_players"] = (ushort)0, ["cur_players"] = (ushort)0,
                            ["max_spectators"] = (ushort)0, ["cur_spectators"] = (ushort)0, ["ai_players"] = (ushort)0,
                            ["room_id"] = 0u, ["level"] = (byte)0, ["game_mode"] = (byte)0, ["hardcore"] = false,
                            ["map"] = "", ["running"] = false, ["locked_config"] = false,
                            ["data"] = null, ["ticket_id"] = ticket,
                        });
                        break;
                    case 168: // AddGameServer
                        Send(153, new() { ["errorcode"] = (byte)0, ["errormsg"] = null, ["id"] = hostedSid, ["ticket_id"] = ticket });
                        Send(170, new()
                        {
                            ["server_id"] = hostedSid, ["name"] = fields["name"], ["owner_id"] = permId,
                            ["description"] = fields["description"], ["ip"] = "127.0.0.1", ["port"] = fields["port"],
                            ["password_required"] = false, ["server_type"] = (byte)5, ["server_subtype"] = (byte)1,
                            ["version"] = "1.0", ["max_players"] = fields["max_players"], ["cur_players"] = (ushort)1,
                            ["max_spectators"] = fields["max_spectators"], ["cur_spectators"] = (ushort)0,
                            ["ai_players"] = fields["ai_players"], ["room_id"] = 0u, ["level"] = (byte)0,
                            ["game_mode"] = fields["game_mode"], ["hardcore"] = fields["hardcore"],
                            ["map"] = fields["map"], ["running"] = false, ["locked_config"] = false,
                            ["data"] = null, ["ticket_id"] = 0u,
                        });
                        break;
                    case 177: // ChangeGameServer
                        Send(42, new() { ["errorcode"] = (byte)0, ["errormsg"] = null, ["ticket_id"] = ticket });
                        break;
                    case 169: // RemoveServer
                        uint remId = System.Convert.ToUInt32(fields["server_id"]);
                        Send(42, new() { ["errorcode"] = (byte)0, ["errormsg"] = null, ["ticket_id"] = ticket });
                        Send(169, new() { ["server_id"] = remId, ["running"] = false, ["ticket_id"] = 0u });
                        break;
                    case 221: // RequestConnectionData
                        Send(222, new()
                        {
                            ["perm_id"] = permId, ["server_id"] = fields["server_id"],
                            ["ip"] = "127.0.0.1", ["port"] = (uint)mockReferee.Port,
                            ["nonce"] = new byte[16], ["errorcode"] = (byte)0, ["errormsg"] = null,
                            ["ticket_id"] = ticket,
                        });
                        break;
                }
            }
        }

        void PumpMockReferee()
        {
            while (mockReferee.TryReceive(out var ev))
            {
                if (ev.Kind != TinCatEventKind.DataReceived || ev.ModuleId != TinCatConstants.ModuleCommLayer || ev.Body is null) continue;
                var (msgType, fields) = codec.DecodePropertySet(ev.Body);
                uint ticket = fields.TryGetValue("ticket_id", out var t) && t is not null ? System.Convert.ToUInt32(t) : 0u;
                void Send(ushort id, Dictionary<string, object?> f) =>
                    mockReferee.SendData(ev.From, TinCatConstants.ModuleCommLayer, id, codec.EncodePropertySet(id, f));
                void SendRef(ushort refMsg, byte[] data) =>
                    Send(74, new() { ["msg_type"] = LobbyMessageEnvelope.PackTypeWord(refMsg, 3), ["data"] = data });

                switch (msgType)
                {
                    case 188:
                        Send(42, new() { ["errorcode"] = (byte)0, ["errormsg"] = null, ["ticket_id"] = ticket });
                        break;
                    case 211:
                        refNonce = RandomNumberGenerator.GetBytes(32);
                        Send(212, new() { ["nonce"] = refNonce, ["ticket_id"] = ticket });
                        break;
                    case 213:
                        var plain = LobbyAuthCrypto.DecryptWithIv(serverSessionKey, (byte[])fields["cipher"]!);
                        var parsed = LobbyAuthCrypto.ParseTokenPlaintext(plain);
                        Assert.Equal(permId, parsed.PermId);
                        Assert.Equal(refNonce, parsed.Nonce);
                        Send(153, new() { ["errorcode"] = (byte)0, ["errormsg"] = null, ["id"] = permId, ["ticket_id"] = ticket });
                        // Push LoginSuccess (0xDCA) with matching PermID
                        var ok = new LobbyBitWriter();
                        ok.WriteUInt32(permId);
                        SendRef(TinCatRefereeClient.MsgLoginSuccess, ok.ToArray());
                        break;
                    case 74:
                        uint tw = System.Convert.ToUInt32(fields["msg_type"]);
                        var (refId, cat, _) = LobbyMessageEnvelope.UnpackTypeWord(tw);
                        Assert.Equal(3, cat);
                        var r = new LobbyBitReader((byte[])fields["data"]!);
                        uint gid = r.ReadUInt32();
                        if (refId == TinCatRefereeClient.MsgRegisterGame)
                        {
                            _ = r.ReadBytes(16); // MapGUID
                            Assert.Equal("MP_4P_icicles", r.ReadString());
                            Assert.Equal("120", r.ReadString());
                            Assert.False(r.ReadBool());
                            Assert.Equal(0u, r.ReadUInt32());
                            Assert.Equal(1, r.ReadByte());
                            Assert.Equal(permId, r.ReadUInt32());

                            var ack = new LobbyBitWriter();
                            ack.WriteUInt32(gid).WriteUInt32(0);
                            SendRef(TinCatRefereeClient.MsgRegisterGameAck, ack.ToArray());

                            var res = new LobbyBitWriter();
                            res.WriteUInt32(gid).WriteUInt32(0).WriteUInt32(0xCAFEBABEu);
                            SendRef(TinCatRefereeClient.MsgRegisterGameResult, res.ToArray());
                        }
                        else if (refId == TinCatRefereeClient.MsgGiveUpGame)
                        {
                            var ack = new LobbyBitWriter();
                            ack.WriteUInt32(gid).WriteUInt32(0);
                            SendRef(TinCatRefereeClient.MsgGiveUpGameAck, ack.ToArray());
                        }
                        break;
                }
            }
        }

        // 1. Wrong password is rejected cleanly
        using (var badClient = new TinCatLobbyClient(schema))
        {
            string? failedMsg = null;
            badClient.LoginFailed += m => failedMsg = m;
            badClient.ConnectAndLogin("127.0.0.1", mockLobby.Port, "player1", "wrong");
            var deadline = DateTime.UtcNow + TimeSpan.FromSeconds(5);
            while (failedMsg is null && DateTime.UtcNow < deadline) { PumpMockLobby(); badClient.Pump(); Thread.Sleep(5); }
            Assert.NotNull(failedMsg);
            Assert.Equal(LobbyClientState.Failed, badClient.State);
        }

        // 2. Successful login skips character/village, receives server browser list + referee id
        using var client = new TinCatLobbyClient(schema);
        bool loggedIn = false;
        uint createdId = 0;
        LobbyConnectionData? connData = null;
        client.LoggedIn += () => loggedIn = true;
        client.GameCreated += id => createdId = id;
        client.ConnectionDataReceived += cd => connData = cd;

        client.ConnectAndLogin("127.0.0.1", mockLobby.Port, "player1", "correct", "ABCD-1234-EFGH-5678");
        var d1 = DateTime.UtcNow + TimeSpan.FromSeconds(5);
        while ((!loggedIn || client.Games.Count == 0 || client.RefereeServerId == 0) && DateTime.UtcNow < d1)
        {
            PumpMockLobby();
            client.Pump();
            Thread.Sleep(5);
        }

        Assert.True(loggedIn);
        Assert.Equal(permId, client.PermId);
        Assert.Equal(serverSessionKey, client.SessionKey);
        Assert.Equal(refServerId, client.RefereeServerId);
        Assert.Single(client.Games);
        Assert.Equal("Existing Game", client.Games[0].Name);
        Assert.Equal(2, client.Games[0].Occupied); // max_spectators(1) + ai_players(1)
        Assert.True(client.Games[0].PasswordRequired);
        Assert.True(client.Games[0].Hardcore);
        Assert.Equal(new[] { "HostOne" }, client.Games[0].PlayerNames);

        // 3. Create, update and remove a hosted game
        Assert.True(client.CreateGameServer("player1 Game", "34688|2|1|0|0|player1", "MP_4P_icicles", 5479, 4));
        var d2 = DateTime.UtcNow + TimeSpan.FromSeconds(5);
        while ((createdId == 0 || client.Games.Count < 2) && DateTime.UtcNow < d2) { PumpMockLobby(); client.Pump(); Thread.Sleep(5); }
        Assert.Equal(hostedSid, createdId);
        Assert.Equal(hostedSid, client.HostedGameId);
        Assert.Equal(2, client.Games.Count);

        Assert.True(client.UpdateGameServer("player1 Game", "34688|2|1|0|0|player1", "MP_4P_icicles", 4, 1, 1, 1, false, false));
        Assert.True(client.RemoveGameServer());
        var d3 = DateTime.UtcNow + TimeSpan.FromSeconds(5);
        while ((client.HostedGameId != TinCatLobbyClient.NoHostedGameId || client.Games.Count != 1) && DateTime.UtcNow < d3)
        {
            PumpMockLobby();
            client.Pump();
            Thread.Sleep(5);
        }
        Assert.Equal(TinCatLobbyClient.NoHostedGameId, client.HostedGameId);
        Assert.Single(client.Games);

        // 4. RequestConnectionData for referee -> connect TinCatRefereeClient -> RegisterGame -> GameSeed
        Assert.True(client.RequestConnectionData(client.RefereeServerId));
        var d4 = DateTime.UtcNow + TimeSpan.FromSeconds(5);
        while (connData is null && DateTime.UtcNow < d4) { PumpMockLobby(); client.Pump(); Thread.Sleep(5); }
        Assert.NotNull(connData);
        Assert.Equal((uint)mockReferee.Port, connData!.Port);

        using var referee = new TinCatRefereeClient(schema);
        bool refReady = false;
        uint gotSeed = 0;
        bool gaveUp = false;
        referee.LoginSucceeded += () => refReady = true;
        referee.RegisterGameSucceeded += (_, seed) => gotSeed = seed;
        referee.GiveUpAcknowledged += (_, res) => gaveUp = res == 0;

        referee.Connect(connData.Ip, (int)connData.Port, client.PermId, client.Username, client.SessionKey!, client.CdKey);
        var d5 = DateTime.UtcNow + TimeSpan.FromSeconds(5);
        while (!refReady && DateTime.UtcNow < d5) { PumpMockReferee(); referee.Pump(); Thread.Sleep(5); }
        Assert.True(refReady);

        var guid = new byte[16];
        var avatars = new uint[] { permId, 0, 0, 0, 0, 0 };
        Assert.True(referee.RegisterGame(hostedSid, guid, "MP_4P_icicles", "120", rankedGame: false, wager: 0, aiCount: 1, avatars));
        var d6 = DateTime.UtcNow + TimeSpan.FromSeconds(5);
        while (gotSeed == 0 && DateTime.UtcNow < d6) { PumpMockReferee(); referee.Pump(); Thread.Sleep(5); }
        Assert.Equal(0xCAFEBABEu, gotSeed);

        Assert.True(referee.SendGiveUpGame(hostedSid, guid));
        var d7 = DateTime.UtcNow + TimeSpan.FromSeconds(5);
        while (!gaveUp && DateTime.UtcNow < d7) { PumpMockReferee(); referee.Pump(); Thread.Sleep(5); }
        Assert.True(gaveUp);
    }
}
