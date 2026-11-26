using System.Text;

namespace Sadk.Net.TinCat;

/// <summary>
/// Wire constants, reserved net ids, module ids and compiled-in timing defaults of <c>tincat3.dll</c> and
/// <c>sadk_noav.exe</c> (<c>docs/sim/lan-and-transport.md</c> §2.2, §3.3, §3.5, §6.1–§6.3;
/// <c>docs/message-catalog.md</c> "Wire encoding").
/// </summary>
public static class TinCatConstants
{
    /// <summary>
    /// Frame and handshake magic (<c>NET_SendPacket</c> T 100325e0, <c>NET_ReceivePacket</c> T 10032670):
    /// <c>0xDABAFBEF</c> (wire bytes <c>EF FB BA DA</c>) [known][PROVEN].
    /// </summary>
    public const uint FrameMagic = 0xDABAFBEF;

    /// <summary>
    /// Size of the TCP frame header in bytes (7 little-endian <see cref="uint"/> fields) [known][PROVEN].
    /// </summary>
    public const int FrameHeaderSize = 28;

    /// <summary>
    /// Size of the <c>LOGMEON</c> / <c>LOGONACCEPTED</c> handshake payload in bytes (<c>0x34</c>) [known][PROVEN].
    /// </summary>
    public const int HandshakePayloadSize = 0x34;

    /// <summary>
    /// Fixed byte length of the handshake username field (<c>NETUSR_SetUserAddr</c> T 10006210) [known].
    /// </summary>
    public const int HandshakeNameSize = 32;

    /// <summary>
    /// Fixed byte length of the handshake password field (<c>NETUSR_SetUserAddr</c> T 10006210) [known].
    /// </summary>
    public const int HandshakePasswordSize = 8;

    /// <summary>
    /// Default chunk size for TCP sends and receives (<c>bufWriteBlock</c>, preset 0 T 1005e210) [known].
    /// </summary>
    public const int DefaultChunkSize = 4096;

    /// <summary>
    /// Default hard cap on an inbound TCP frame payload of a logged-on peer in the remake (4 MiB; a tick package is a few
    /// hundred bytes, an S2TFTP block at most 4096). The original reader (T 10032670) allocates unbounded; the remake caps
    /// frames to guard against malformed or hostile peers, and before the logon to <see cref="HandshakePayloadSize"/>.
    /// </summary>
    public const int DefaultMaxPayloadSize = 4 << 20;

    /// <summary>
    /// The remake's limit on TCP connections a host holds before their <c>LOGMEON</c> (the original's is the user limit).
    /// </summary>
    public const int DefaultMaxPendingLogons = 16;

    /// <summary>
    /// Milliseconds a blocking send may take before the connection counts as dead and is closed (the remake's: a peer that
    /// stops reading must not hold the sending thread, the simulation's at a net tick boundary, for ever).
    /// </summary>
    public const int DefaultSendTimeoutMs = 10_000;

    // ---- Reserved net ids (docs/sim/lan-and-transport.md §2.2) ----

    /// <summary>
    /// The server / match host: source id of everything a server-mode instance sends, and destination "deliver to
    /// server" (T 10009c90, T 10005140) [known][PROVEN].
    /// </summary>
    public const uint ServerId = 0xEFFFFFCC;

    /// <summary>
    /// Every logged-on user (<c>USR_ALL</c>), destination only (T 10003cc0, T 10005140) [known].
    /// </summary>
    public const uint AllUsersId = 0xEFFFFFDD;

    /// <summary>
    /// No id: a client's id before logon or after disconnect, and "no exclusion" in a broadcast
    /// (T 10004660, T 10003bc0) [known].
    /// </summary>
    public const uint NoId = 0xEFFFFFEE;

    /// <summary>
    /// Local loopback destination: delivered directly to the sender's own receive queue without touching a socket
    /// (T 10003b20, T 10003cc0) [known].
    /// </summary>
    public const uint LocalId = 0xEFFFFF88;

    // ---- Application module ids (CUSTOMDATA prefix) ----

    /// <summary>
    /// Match / NComm peer-to-peer module id (<c>NComm::TinCatNetwork::StartUp</c> S 0041e610): <c>0x27D9</c> (10201)
    /// [known]. Also used as the LAN broadcast channel.
    /// </summary>
    public const ushort ModuleMatch = 0x27D9;

    /// <summary>
    /// CommLayer / NETMSG module id for lobby, UC login/channels, village, referee and ranking connections
    /// (<c>docs/message-catalog.md</c> "Module payload") [known][PROVEN].
    /// </summary>
    public const ushort ModuleCommLayer = 0x26B6;

    /// <summary>
    /// TinCat <c>CellManager</c> module id for UC chat cells (<c>CellManager::Init</c> T 1000cde0) [known][PROVEN].
    /// </summary>
    public const ushort ModuleCellManager = 0x0062;

    /// <summary>
    /// <c>TinCatModules::Reconnector</c> module id (97; <c>Reconnector_SendData</c> T 10010550) [known].
    /// </summary>
    public const ushort ModuleReconnector = 0x0061;

    /// <summary>
    /// Reconnector message type (<c>Reconnector_SendData</c> T 10010550) [known].
    /// </summary>
    public const ushort ReconnectorMessageType = 0x5E7B;

    /// <summary>
    /// TinCat built-in application ping module id (99; <c>Send_Ping</c> T 1000a2a0, <c>Received_Ping</c> T 10009070)
    /// [known].
    /// </summary>
    public const ushort ModulePing = 0x0063;

    /// <summary>
    /// TinCat built-in application ping message type and body magic (T 1000a2a0, T 10009070) [known].
    /// </summary>
    public const ushort PingMessageType = 0x5A89;

    // ---- Match NComm message types (module 0x27D9) ----

    /// <summary>NComm immediate event channel (outside lockstep) [known].</summary>
    public const ushort MatchImmediate = 1000;

    /// <summary>NComm client tick package (client to host) [known].</summary>
    public const ushort MatchClientPackage = 1001;

    /// <summary>NComm host merged tick package (host to all clients) [known].</summary>
    public const ushort MatchMergedPackage = 1002;

    /// <summary>S2TFTP file transfer channel (<c>docs/s2tftp.md</c>, <c>0x3EB</c>) [known].</summary>
    public const ushort MatchFileTransfer = 1003;

    // ---- LAN broadcast constants (docs/sim/lan-and-transport.md §3.3) ----

    /// <summary>UDP LAN datagram magic (<c>NET_BCastSend</c> T 10032fd0): <c>0xFADE</c> (bytes <c>DE FA</c>) [known].</summary>
    public const ushort LanMagic = 0xFADE;

    /// <summary>UDP LAN datagram header size in bytes (12 bytes) [known].</summary>
    public const int LanHeaderSize = 12;

    /// <summary>Game broadcast query key string (S 00879a78): <c>"S2TNG-BC"</c> [known].</summary>
    public const string LanQueryKey = "S2TNG-BC";

    /// <summary>Fixed byte size of the broadcast query key field (<c>TinCatBCast::SetQueryKey</c> T 1000c0b0) [known].</summary>
    public const int LanKeyFieldSize = 32;

    /// <summary>Fixed byte size of the broadcast reply payload (<c>TinCatBCast::Open</c> T 1000c570) [known].</summary>
    public const int LanReplyPayloadSize = 0x45C;

    /// <summary>Maximum byte size of the serialised <c>BCGameInfo</c> data inside a LAN reply (<c>0x400</c>) [known].</summary>
    public const int LanMaxDataSize = 0x400;

    // ---- Default ports and compiled-in timers (S 0041ede0, T 1005e210 / T 1005e420) ----

    /// <summary>Default match TCP port (<c>NComm_NetworkConfig_LoadFromIni</c> S 0041ede0 code default &amp; effective install port) [known][PROVEN].</summary>
    public const int DefaultGamePort = 5479;

    /// <summary>Default UDP LAN base port (client binds this, host binds +1; S 0041ede0) [known].</summary>
    public const int DefaultBroadcastPort = 6582;

    /// <summary>Default LAN refresh cycle timeout in milliseconds (S 0041ede0) [known].</summary>
    public const int DefaultBroadcastTimeoutMs = 10_000;

    /// <summary>Client keep-alive period (<c>srvSendAlive</c>, preset 0 T 1005e210): 180,000 ms [known].</summary>
    public const int DefaultKeepAliveMs = 180_000;

    /// <summary>Host dead-connection check period (<c>srvCheckDeadCallTime</c>, preset 0): 60,000 ms [known].</summary>
    public const int DefaultDeadCheckPeriodMs = 60_000;

    /// <summary>Host silence timeout (<c>srvCheckDeadCon</c>, preset 0): 400,000 ms [known].</summary>
    public const int DefaultDeadConnectionMs = 400_000;

    /// <summary>Host logon grace window (<c>usrLogonCheck</c>, preset 0): 10,000 ms [known].</summary>
    public const int DefaultLogonTimeoutMs = 10_000;

    /// <summary>Client logon reply timeout (<c>connectTimeoutMs</c>, preset 0): 30,000 ms [known].</summary>
    public const int DefaultConnectTimeoutMs = 30_000;

    /// <summary>Compiled-in user limit before <c>CloseSession</c> (<c>usrMax</c>, preset 0): 5000 [known].</summary>
    public const int DefaultMaxUsers = 5000;

    /// <summary>Compiled-in logon username sent by <c>KRNL_SendLogonRequest</c> (T 1005e150) [known].</summary>
    public const string DefaultLogonName = "user";

    /// <summary>Compiled-in logon password sent by <c>KRNL_SendLogonRequest</c> (T 1005e158, 7 chars + NUL) [known].</summary>
    public const string DefaultLogonPassword = "passwor";

    /// <summary>Server logon reply password written by <c>KRNL_LogClientOn</c> (T 10005a60) [known][PROVEN].</summary>
    public const string ServerLogonReplyPassword = "-";

    /// <summary>
    /// 8-bit encoding used by TinCat wire strings (ISO-8859-15 / Latin-1 Western European;
    /// <c>docs/message-catalog.md</c>, <c>lobby/sadk_lobby/tincat.py</c>). Latin-1 is always available without
    /// <c>CodePagesEncodingProvider</c>; ISO-8859-15 is used when registered.
    /// </summary>
    public static Encoding WireEncoding { get; } = ResolveWireEncoding();

    static Encoding ResolveWireEncoding()
    {
        try
        {
            Encoding.RegisterProvider(CodePagesEncodingProvider.Instance);
            return Encoding.GetEncoding("iso-8859-15");
        }
        catch
        {
            return Encoding.Latin1;
        }
    }
}
