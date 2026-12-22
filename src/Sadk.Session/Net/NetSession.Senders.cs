using System.Security.Cryptography;
using Sadk.Engine.Simulation;

namespace Sadk.Session.Net;

/// <summary>
/// Who may send a session event or a mod's session message (docs/remake/multiplayer.md §5 "Who may send what"): the sender is
/// taken from the link, never from what a peer writes.
/// </summary>
[Sadk.Engine.ModApi(Since = "0.4")]
public enum EventSender : byte
{
    /// <summary>Only the host: on a client, an event whose link sender is <see cref="NetIds.Host"/>.</summary>
    Host,

    /// <summary>Any connection, with or without a slot (the join request, a returning player's 0x3000e).</summary>
    Connection,

    /// <summary>A connection that holds a slot; the event's sender slot is that slot, whatever the event says.</summary>
    SlotOwner,
}

/// <remarks>
/// The sender of what a peer sends (docs/remake/multiplayer.md §5 "Who may send what"). The original trusts the sender net id and
/// slot written in an event (<c>NComm_Manager::HandleEvent</c> S 0040e560 acts on any event from any peer) and merges a client's
/// package unchecked (<c>AddClientGameEventsToServerGameEvents</c> S 0040e0d0), so a modified peer could act in another player's
/// name, kick or start for the host, or take a returning player's slot by its public GUID: every honest peer applies the forgery
/// alike, so the lockstep never sees it. The remake takes the sender from the link (the host's link knows each connection; a
/// client hears every peer through the host) and refuses what that sender may not send.
/// </remarks>
public sealed partial class NetSession
{
    /// <summary>
    /// The secret this peer proves itself with when it comes back to a slot (<see cref="RejoinEvent.Secret"/>): made per session,
    /// sent to nobody but the host it comes back to; its key (<see cref="RejoinKeysEvent.KeyOf"/>) goes to the host.
    /// </summary>
    readonly byte[] rejoinSecret = RandomNumberGenerator.GetBytes(RejoinEvent.SecretBytes);

    /// <summary>
    /// Every player's rejoin key by GUID: on the host from the players' <see cref="NetEventIds.RejoinKey"/>, on a client from the
    /// host's <see cref="NetEventIds.RejoinKeys"/>, so a client that becomes the host checks a returning player as well.
    /// </summary>
    readonly Dictionary<NetGuid, byte[]> rejoinKeys = new();

    bool rejoinKeySent;

    /// <summary>
    /// The table of who may send a session event (docs/remake/multiplayer.md §5 "Who may send what"); null: no peer sends it
    /// (a command outside a package, an id nobody knows).
    /// </summary>
    public static EventSender? SenderOf(uint type) => type switch
    {
        NetEventIds.UserInformation or NetEventIds.ClientReconnect => EventSender.Connection,
        NetEventIds.PlayerInformation or NetEventIds.GameLoaded or NetEventIds.ChatToAll or NetEventIds.ChatToAllied
            or NetEventIds.SendChecksum or NetEventIds.PlayerLeavesGame or NetEventIds.PlayerReady or NetEventIds.StateHashes
            or NetEventIds.ResyncReady or NetEventIds.ResyncLoaded or NetEventIds.RejoinKey or NetEventIds.SlotValues => EventSender.SlotOwner,
        NetEventIds.GameInformation or NetEventIds.StartGame or NetEventIds.UserInSessionList or NetEventIds.PlayerLeftGame
            or NetEventIds.RemoveLogicData or NetEventIds.ChangeNetTickLength or NetEventIds.HostReconnectRestart
            or NetEventIds.KickUser or NetEventIds.StartLoading or NetEventIds.ResyncHold or NetEventIds.PeerAddresses
            or NetEventIds.RejoinKeys or NetEventIds.HostMoves => EventSender.Host,
        _ => null,
    };

    /// <summary>
    /// The commands only the host's own package carries: the session queues <c>GE_PlayerLeftGame</c> for a leaver
    /// (<see cref="QueuePlayerLeft"/>), whose executor removes the named player's castle (S 00782910) and checks no sender.
    /// </summary>
    static bool HostOnlyCommand(uint wireId) => wireId == PlayerLeftCommand;

    /// <summary>
    /// An event from the immediate channel: its sender net id is the link's peer, its sender slot the slot that peer holds; it is
    /// refused (with a notice) when that sender may not send it (<see cref="SenderOf"/>), or when it names another player's GUID
    /// as its own.
    /// </summary>
    bool Admit(NetEvent e, uint from)
    {
        e.SenderId = from;
        // a mod's message names its sender's slot by the connection whatever its policy, never by what the peer wrote
        if (e is SessionMessageEvent) e.SenderSlot = description.FindSlotByNetId(from);
        string? why = e is CommandEvent ? "a command outside a package" : (e is SessionMessageEvent m ? m.Sender : SenderOf(e.Type)) switch
        {
            EventSender.Host => from == NetIds.Host ? null : "only the host sends it",
            EventSender.Connection => null,
            EventSender.SlotOwner => OwnSlot(e, from),
            _ => "no peer sends it",
        };
        if (why is null) return true;
        Notice(SessionNoticeKind.Error, $"refused {e}: {why}");
        return false;
    }

    // the slot of the sender's connection becomes the event's sender slot; a GUID the event gives as its sender's must be the slot's
    string? OwnSlot(NetEvent e, uint from)
    {
        int slot = description.FindSlotByNetId(from);
        if (slot < 0) return "the sender holds no slot";
        e.SenderSlot = slot;
        NetGuid? claimed = e switch
        {
            UserChecksumEvent sum => sum.Guid,
            UserLeaveEvent leave => leave.Guid,
            PlayerInformationEvent info => info.Guid,
            _ => null,
        };
        return claimed is { } guid && guid != description.Slots[slot].Owner ? "it names another player" : null;
    }

    /// <summary>
    /// A client's package as the host merges it: every event must read and be one a client may put there for its own slot
    /// (a command written with that sender slot and not one of <see cref="HostOnlyCommand"/>, its own checksum). A refused event
    /// is left out and noticed; from an event that does not read on, the rest of the block is left out. An honest block comes
    /// back as it came. [original-bug] S 0040e0d0: the original merges a client's block unchecked, so a peer could run commands
    /// in another player's name (the executors take the sender slot written in the event, <c>NComm_Event_GetSenderPlayerIndex</c>
    /// S 00412490), and one bad event stopped every block after it in the merged package (<c>ExecuteEventPackage</c> S 00410530).
    /// </summary>
    byte[] AdmitBlock(int slot, byte[] data)
    {
        if (!TickPackage.IsPackage(data, out int tick)) return data;
        var kept = new List<(int Start, int End)>();
        var r = new SimBinaryReader(data, TickPackage.HeaderBytes, data.Length - TickPackage.HeaderBytes);
        bool dropped = false;
        while (!r.AtEnd)
        {
            int start = r.Position;
            NetEvent e;
            try { e = codec.Read(r); }
            catch (Exception ex) when (ex is not OutOfMemoryException)
            {
                Notice(SessionNoticeKind.Error, $"refused the rest of slot {slot}'s package of net tick {tick}: an event does not read ({ex.Message})");
                dropped = true;
                break;
            }
            string? why = e switch
            {
                CommandEvent c when c.SenderSlot != slot => $"a command in slot {c.SenderSlot}'s name",
                CommandEvent c when HostOnlyCommand(c.Type) => "a command only the host sends",
                CommandEvent => null,
                UserChecksumEvent sum when sum.SenderSlot != slot || sum.Guid != description.Slots[slot].Owner => "another player's checksum",
                UserChecksumEvent => null,
                _ => "an event only the host puts into a package",
            };
            if (why is null)
            {
                kept.Add((start, r.Position));
                continue;
            }
            Notice(SessionNoticeKind.Error, $"refused {e} in slot {slot}'s package of net tick {tick}: {why}");
            dropped = true;
        }
        if (!dropped) return data;
        var w = new SimBinaryWriter(data.Length);
        w.Bytes(data.AsSpan(0, TickPackage.HeaderBytes));
        foreach (var (start, end) in kept) w.Bytes(data.AsSpan(start, end - start));
        return w.ToArray();
    }

    // ---- the rejoin secret ----

    /// <summary>
    /// A client that holds a slot tells the host the key of its rejoin secret, once per join.
    /// </summary>
    void SendRejoinKey()
    {
        if (IsHost || rejoinKeySent || LocalSlotIndex < 0) return;
        rejoinKeySent = true;
        SendEvent(new RejoinKeysEvent(NetEventIds.RejoinKey, new[] { (options.Guid, rejoinKeys[options.Guid]) }), NetIds.Host);
    }

    /// <summary>
    /// The host tells everyone every player's rejoin key (they give no secret away), so a successor host has them.
    /// </summary>
    void SendRejoinKeys()
    {
        if (!IsHost || state < NetSessionState.SessionStarted) return;
        var list = new List<(NetGuid, byte[])>();
        foreach (var s in description.Slots)
            if (s.Kind == SlotKindNet.Human && s.Owner.IsValid && rejoinKeys.TryGetValue(s.Owner, out var key)) list.Add((s.Owner, key));
        var e = new RejoinKeysEvent(NetEventIds.RejoinKeys, list) { SenderSlot = 0 };
        StampSender(e);
        link.Send(NetIds.All, NetChannel.Immediate, codec.Encode(e));
    }

    void HandleRejoinKeys(RejoinKeysEvent e)
    {
        if (e.Type == NetEventIds.RejoinKey)
        {
            // the sender's own slot (Admit set it from the connection); a player's key is kept for its GUID
            if (!IsHost || e.Keys.Count != 1 || e.SenderSlot < 0 || e.SenderSlot >= description.Slots.Length) return;
            var owner = description.Slots[e.SenderSlot].Owner;
            if (!owner.IsValid || e.Keys[0].Guid != owner) return;
            rejoinKeys[owner] = e.Keys[0].Key;
            SendRejoinKeys();
            return;
        }
        if (IsHost || e.SenderId != NetIds.Host) return;
        foreach (var (guid, key) in e.Keys)
            if (guid != options.Guid) rejoinKeys[guid] = key;
    }

    /// <summary>
    /// A returning player proves its slot with its secret: the key of the secret it sends must be the key the player gave when it
    /// took the slot.
    /// </summary>
    bool RejoinProven(RejoinEvent rejoin) =>
        rejoin.Secret is { Length: RejoinEvent.SecretBytes } secret && rejoinKeys.TryGetValue(rejoin.Guid, out var key)
        && CryptographicOperations.FixedTimeEquals(RejoinKeysEvent.KeyOf(secret), key);
}
