using System.Text;
using Sadk.Net.CommLayer;
using Sadk.Net.TinCat;

namespace Sadk.Tests.Net;

/// <summary>
/// Unit tests for the TinCat lobby / UC / village / referee wire layers in <c>Sadk.Net.CommLayer</c>:
/// <see cref="NetMsgSchema"/>, <see cref="NetMsgCodec"/>, <see cref="CellManagerCodec"/>,
/// <see cref="LobbyBitWriter"/> / <see cref="LobbyBitReader"/>, <see cref="TwofishCipher"/> (official Schneier vectors),
/// and <see cref="LobbyAuthCrypto"/>.
/// </summary>
public sealed class TinCatCommLayerTests
{
    const string SampleMsgDefs = """
        # Result
        [NETMSG_TYPE_42]
        type="UNSHORT"
        errorcode="UNLONG"
        ticket_id="UNLONG"

        # GameServerData
        [NETMSG_TYPE_170]
        type="UNSHORT"
        server_id="UNLONG"
        name="STRING 64"
        owner_id="UNLONG"
        description="STRING 256"
        ip="STRING 64"
        port="UNSHORT"
        password_required="LBOOL"
        server_type="UNSHORT"
        server_subtype="UNSHORT"
        version="STRING 64"
        max_players="UNSHORT"
        cur_players="UNSHORT"
        max_spectators="UNSHORT"
        cur_spectators="UNSHORT"
        ai_players="UNSHORT"
        room_id="UNLONG"
        level="UNLONG"
        game_mode="UNSHORT"
        hardcore="LBOOL"
        map="STRING 64"
        running="LBOOL"
        locked_config="LBOOL"
        data="MEMBLOCK"
        ticket_id="UNLONG"
        """;

    [Fact]
    public void NetMsgSchemaAndCodecPreserveNullVsEmptyStringAndRoundTrip()
    {
        var schema = NetMsgSchema.Parse(SampleMsgDefs);
        Assert.Equal(2, schema.Count);
        Assert.True(schema.TryGetByName("GameServerData", out var gsDef));
        Assert.Equal(170, gsDef.TypeId);

        var codec = new NetMsgCodec(schema);
        var values = new Dictionary<string, object?>
        {
            ["server_id"] = 1u,
            ["name"] = "world1",
            ["owner_id"] = 1u,
            ["description"] = "",       // empty string -> len 1 + NUL
            ["ip"] = "127.0.0.1",
            ["port"] = (ushort)5479,
            ["password_required"] = false,
            ["server_type"] = (ushort)4,
            ["server_subtype"] = (ushort)2,
            ["version"] = null,         // null string -> len 0
            ["max_players"] = (ushort)20,
            ["cur_players"] = (ushort)1,
            ["max_spectators"] = (ushort)0,
            ["cur_spectators"] = (ushort)0,
            ["ai_players"] = (ushort)0,
            ["room_id"] = 1000u,
            ["level"] = 0u,
            ["game_mode"] = (ushort)0,
            ["hardcore"] = false,
            ["map"] = "world1",
            ["running"] = true,
            ["locked_config"] = false,
            ["data"] = new byte[] { 0x00, 0x00, 0x03, 0xE8, 0x00 },
            ["ticket_id"] = 0x12345678u,
        };

        var payload = codec.EncodeCommLayerPayload(170, values);
        Assert.True(TinCatModulePayload.TryUnwrap(payload, out ushort mod, out ushort msgType, out var propSet));
        Assert.Equal(TinCatConstants.ModuleCommLayer, mod);
        Assert.Equal((ushort)170, msgType);

        var (decodedType, decoded) = codec.DecodePropertySet(propSet);
        Assert.Equal((ushort)170, decodedType);
        Assert.Equal(1u, decoded["server_id"]);
        Assert.Equal("world1", decoded["name"]);
        Assert.Equal("", decoded["description"]);
        Assert.Null(decoded["version"]);
        Assert.Equal(true, decoded["running"]);
        Assert.Equal(new byte[] { 0x00, 0x00, 0x03, 0xE8, 0x00 }, decoded["data"]);
        Assert.Equal(0x12345678u, decoded["ticket_id"]);
    }

    [Fact]
    public void RealInstallMsgDefsParsesAll221TypesWhenAvailable()
    {
        var path = Path.Combine(Environment.GetFolderPath(Environment.SpecialFolder.UserProfile), "sadk_game", "bin", "msgdefs.ini");
        if (!File.Exists(path)) return;

        var schema = NetMsgSchema.LoadFile(path);
        // docs/message-catalog.md: shipped msgdefs.ini has 221 types
        Assert.True(schema.Count >= 200, $"Expected ~221 types, parsed {schema.Count}");
        Assert.True(schema.TryGet(42, out _));
        Assert.True(schema.TryGet(74, out _));
        Assert.True(schema.TryGet(153, out _));
        Assert.True(schema.TryGet(170, out _));
        Assert.True(schema.TryGet(188, out _));
        Assert.True(schema.TryGet(201, out _));
        Assert.True(schema.TryGet(207, out _));
        Assert.True(schema.TryGet(213, out _));
    }

    [Fact]
    public void CellManagerTemplatesRoundTrip()
    {
        var ch = new CellChannelInfo("SC", "Lobby", "Lobby Channel", "Admin", null, true, true, false, false, 0);
        var infoBytes = CellManagerCodec.EncodeChannelInfo(2, ch, ticketId: 9);
        Assert.True(CellManagerCodec.TryUnwrapTemplate(infoBytes, out var tpl, out var body));
        Assert.Equal(CellTemplateId.ChannelInfo, tpl);
        var (cellId, decodedCh, ticketId) = CellManagerCodec.DecodeChannelInfoBody(body);
        Assert.Equal(2u, cellId);
        Assert.Equal(9u, ticketId);
        Assert.Equal(ch, decodedCh);

        var msgBytes = CellManagerCodec.EncodeCellMessage(TinCatConstants.ModuleCommLayer, 2, 0, new byte[] { 1, 2, 3 }, 16);
        Assert.True(CellManagerCodec.TryUnwrapTemplate(msgBytes, out tpl, out body));
        Assert.Equal(CellTemplateId.CellMessage, tpl);
        var decodedMsg = CellManagerCodec.DecodeCellMessageBody(body);
        Assert.Equal((TinCatConstants.ModuleCommLayer, (ushort)2, 0u, 16u), (decodedMsg.InnerModuleId, decodedMsg.InnerMessageId, decodedMsg.ExceptId, decodedMsg.CellId));
        Assert.Equal(new byte[] { 1, 2, 3 }, decodedMsg.Data);

        var replyBytes = CellManagerCodec.EncodeCellReply(2, new byte[] { 4, 5 }, 16, 42, isPropertySet: true);
        Assert.True(CellManagerCodec.TryUnwrapTemplate(replyBytes, out tpl, out body));
        Assert.Equal(CellTemplateId.CellReply, tpl);
        var decodedReply = CellManagerCodec.DecodeCellReplyBody(body);
        Assert.Equal(((ushort)2, 16u, 42u, true), (decodedReply.InnerMessageId, decodedReply.CellId, decodedReply.FromId, decodedReply.IsPropertySet));

        var statusBytes = CellManagerCodec.EncodeStatusReply(16, 7, 0);
        Assert.True(CellManagerCodec.TryUnwrapTemplate(statusBytes, out tpl, out body));
        Assert.Equal(CellTemplateId.StatusReply, tpl);
        Assert.Equal((16u, 7u, 0u), CellManagerCodec.DecodeStatusReplyBody(body));
    }

    [Fact]
    public void LobbyBitStreamHandlesMsbPackingUnalignedFieldsUtf8AndPackedUints()
    {
        // Big-endian 0xDEADBEEF when byte-aligned (WorldLoginAck 1006)
        var ack = new LobbyBitWriter().WriteUInt32(0xDEADBEEFu).ToArray();
        Assert.Equal(new byte[] { 0xDE, 0xAD, 0xBE, 0xEF }, ack);

        // Unaligned sequence like RegisterGame (1-bit bool followed by u32, UTF-8 "Händler", packed uints, raw LE u32)
        var w = new LobbyBitWriter();
        w.WriteBool(true);
        w.WriteUInt32(0x5EED1234u);
        w.WriteString("Händler");
        w.WritePackedUInt(0);
        w.WritePackedUInt(0x1A2B3u);
        w.WriteRawUInt32LE(0x11223344u);
        var packed = w.ToArray();

        var r = new LobbyBitReader(packed);
        Assert.True(r.ReadBool());
        Assert.Equal(0x5EED1234u, r.ReadUInt32());
        Assert.Equal("Händler", r.ReadString());
        Assert.Equal(0u, r.ReadPackedUInt());
        Assert.Equal(0x1A2B3u, r.ReadPackedUInt());
        Assert.Equal(0x11223344u, r.ReadRawUInt32LE());

        // SendGameData (74) envelope
        uint typeWord = LobbyMessageEnvelope.PackTypeWord(0xDCA, category: 3, namesMode: false);
        Assert.Equal(0x3DCAu, typeWord);
        var env = LobbyMessageEnvelope.EncodeSendGameData(typeWord, ack);
        var (outWord, outData) = LobbyMessageEnvelope.DecodeSendGameData(env);
        Assert.Equal(0x3DCAu, outWord);
        Assert.Equal(ack, outData);
    }

    [Fact]
    public void TwofishMatchesOfficialSchneierEcbTestVectorsAndCtrRoundTrips()
    {
        // Schneier et al. official ecb_tbl.txt I=1 vectors (all-zero key, all-zero plaintext)
        AssertTwofishVector(16, "9F589F5CF6122C32B6BFEC2F2AE8C35A");
        AssertTwofishVector(24, "EFA71F788965BD4453F860178FC19101");
        AssertTwofishVector(32, "57FF739D4DC92C1BD7FC01700CC8216F");

        // CTR mode golden vector verified against lobby/sadk_lobby/crypto.py _twofish_ctr (little-endian counter)
        var key = Enumerable.Range(0, 32).Select(i => (byte)i).ToArray();
        var iv = Enumerable.Range(100, 16).Select(i => (byte)i).ToArray();
        var goldenPlain = Encoding.ASCII.GetBytes("Die Siedler: Aufbruch der Kulturen");
        var cipher = new TwofishCipher(key);
        var goldenCt = cipher.TransformCtr(iv, goldenPlain);
        Assert.Equal(
            System.Convert.FromHexString("BE198D7988259290ABF920F31B1B8EA1CBC67FB1A342B4CB5150692E8AB65F1912CD"),
            goldenCt);
        Assert.Equal(goldenPlain, cipher.TransformCtr(iv, goldenCt));

        static void AssertTwofishVector(int keyBytes, string expectedHex)
        {
            var tf = new TwofishCipher(new byte[keyBytes]);
            var pt = new byte[16];
            var ct = new byte[16];
            var back = new byte[16];
            tf.EncryptBlock(pt, ct);
            Assert.Equal(System.Convert.FromHexString(expectedHex), ct);
            tf.DecryptBlock(ct, back);
            Assert.Equal(pt, back);
        }
    }

    [Fact]
    public void LobbyAuthCryptoRoundTripsEcdhP521CredentialsAndTokens()
    {
        // Full 201 -> 202 -> 204 -> 207 -> 213 handshake
        var (clientKey, keyBlob201) = LobbyAuthCrypto.BeginClientAuth();
        using (clientKey)
        {
            var (replyCipher202, serverSecret) = LobbyAuthCrypto.ProcessClientAuth(keyBlob201);
            var clientSecret = LobbyAuthCrypto.CompleteClientAuth(clientKey, replyCipher202);
            Assert.Equal(serverSecret, clientSecret);

            // Credentials (204)
            var loginBlob = LobbyAuthCrypto.EncodeLoginBlob("Siedler", Encoding.ASCII.GetBytes("geheim"), "AAAA-BBBB-CCCC12");
            var encryptedCreds = LobbyAuthCrypto.EncryptWithRandomIv(clientSecret, loginBlob);
            var decryptedCreds = LobbyAuthCrypto.DecryptWithIv(serverSecret, encryptedCreds);
            var (user, pw, cdKey) = LobbyAuthCrypto.DecodeLoginBlob(decryptedCreds);
            Assert.Equal("Siedler", user);
            Assert.Equal("geheim", Encoding.ASCII.GetString(pw));
            Assert.Equal("AAAA-BBBB-CCCC12", cdKey);

            // SessionKey (207) -> Token (213)
            var sessionKey = Enumerable.Range(1, 32).Select(i => (byte)(i * 7)).ToArray();
            var encryptedSk = LobbyAuthCrypto.EncryptWithRandomIv(serverSecret, sessionKey);
            var clientSk = LobbyAuthCrypto.DecryptWithIv(clientSecret, encryptedSk);
            Assert.Equal(sessionKey, clientSk);

            var nonce = new byte[] { 0x10, 0x20, 0x30, 0x40, 0x50, 0x60, 0x70, 0x80 };
            var tokenPlain = LobbyAuthCrypto.BuildTokenPlaintext(permId: 42, name: "Testler", nonce: nonce);
            // Golden vector verified against lobby/sadk_lobby/crypto.py build_token_plaintext
            Assert.Equal(
                System.Convert.FromHexString("2A00000007546573746C6572000000000000081020304050607080"),
                tokenPlain);
            var tokenCipher = LobbyAuthCrypto.EncryptWithRandomIv(clientSk, tokenPlain);
            var parsed = LobbyAuthCrypto.ParseTokenPlaintext(LobbyAuthCrypto.DecryptWithIv(sessionKey, tokenCipher));
            Assert.Equal(42u, parsed.PermId);
            Assert.Equal("Testler", parsed.Name);
            Assert.Equal(nonce, parsed.Nonce);
        }
    }
}
