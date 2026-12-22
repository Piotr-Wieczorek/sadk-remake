using Sadk.Engine.Simulation;

namespace Sadk.Session.Net;

/// <remarks>
/// Leaving, kicks and lost connections (network-session.md §3.10), and the chat (§3.6, 0x30006 and 0x30007).
/// </remarks>
public sealed partial class NetSession
{
    /// <summary>
    /// The local player leaves (<c>NComm_SendEventUserLeave</c> S 00409240): 0x3000a to the host, then
    /// <see cref="LeaveCompleted"/> once the host's 0x3000b for this player has run (or after the leave timeout). The host
    /// ends its session with <see cref="Shutdown"/> ([TODO] S 0040b700: no host migration).
    /// </summary>
    public void Leave()
    {
        lock (sync)
        {
            if (state == NetSessionState.None || leaveRequested) return;
            if (IsHost)
            {
                leaveRequested = leaveCompleted = true;
                return;
            }
            // a reconnect in progress is cancelled (S 00409240)
            reconnectState = ReconnectState.None;
            SendEvent(new UserLeaveEvent(options.Guid), NetIds.Host);
            leaveRequested = true;
            leaveCompleted = false;
            leaveDeadline = clock() + options.LeaveTimeoutSeconds;
        }
    }

    /// <summary>
    /// The host's 0x3000a (S 0040e560): the leaver's index (by its sender slot, else its GUID); in a running match the
    /// leave goes into the lockstep as 0x3000b (sent by the host); before it the slot opens again and the leaver is told.
    /// </summary>
    void HandleLeave(UserLeaveEvent leave)
    {
        int index = description.SlotPlayerIndex(leave.SenderSlot);
        int slot = description.FindSlotByGuid(leave.Guid, connectedOnly: false);
        if (index < 0 && slot >= 0) index = description.SlotPlayerIndex(slot);
        if (InGame)
        {
            // its connection ends soon: a leave, not a drop the match waits for
            leaving.Add(leave.Guid);
            AddOutgoing(new UserLeftEvent(index, leave.SenderId, leave.Guid));
            return;
        }
        if (index < 0 || slot < 0) return;
        var name = description.Slots[slot].Name;
        description.Slots[slot].ResetToOpen();
        BroadcastGameInfo();
        SendEvent(new UserLeftEvent(index, leave.SenderId, leave.Guid), leave.SenderId);
        Notice(SessionNoticeKind.Left, $"{name} <!Player left game>", slot, SessionMessage.PlayerNotice(name, SessionMessage.PlayerLeftKey));
    }

    /// <summary>
    /// 0x3000b (S 0040e560), from a package or the immediate queue: a client removes the leaver
    /// (<see cref="HandlePlayerLeft"/>); the leaver's own leave is complete; the host queues <c>GE_PlayerLeftGame</c>
    /// (0x2002B) with the leaver's index into its outgoing package, so every peer removes the leaver at the same tick.
    /// </summary>
    void HandleLeft(UserLeftEvent left)
    {
        if (!IsHost) HandlePlayerLeft(left.Guid, left.NetId, left.PlayerIndex);
        if (left.Guid == options.Guid && leaveRequested) leaveCompleted = true;
        if (IsHost && state >= NetSessionState.SessionStarted) QueuePlayerLeft(left.PlayerIndex);
    }

    /// <summary>
    /// The host's leaver command (<see cref="PlayerLeftCommand"/>, the original's 0x2002B; sender the host): the registry's
    /// command of that id made with the player index as its one field, written as every command is. What the world does for a
    /// leaver is that command's handler stack (<c>[SlotImplementation("core.game.playerleft")]</c>, the rule slot of a leaver,
    /// docs/remake/multiplayer.md §5 "A player who leaves"). Without a command of that id, or with one whose fields are not the
    /// one player index, nothing is queued.
    /// </summary>
    void QueuePlayerLeft(int playerIndex)
    {
        if (!codec.Commands.TryGetByOriginal(PlayerLeftCommand, out var type)) return;
        if (type.Shape.Fields is not [{ Type: var field }] || field != typeof(int)) return;
        AddOutgoing(new CommandEvent((IGameCommand)type.Shape.Constructor.Invoke([playerIndex])));
    }

    /// <summary>
    /// <c>HandlePlayerLeft</c> S 00410720: in a running match a player who leaves for the first time is no longer expected to
    /// send checksums; the notice once; the host tells everyone (0x3000b, which it applies itself, so it queues 0x2002B) and
    /// marks the slot left (<c>RemovePlayerById</c> S 00409750), then sends the description. A client finds the leaver's slot
    /// whether or not it is connected (the remake's): a player the host removes after its 60 s is dropped in every description, and
    /// a lookup of connected slots alone left the others counting its checks, its last one compared with the match's next as a
    /// desync (<c>RejoinTests.APlayerNotBackInItsTimeLeavesEveryMachinesCount</c>).
    /// </summary>
    void HandlePlayerLeft(NetGuid guid, uint netId, int playerIndex)
    {
        if (!guid.IsValid) return;
        int slot = description.FindSlotByGuid(guid, connectedOnly: IsHost);
        if (slot < 0) return;
        if (joined && state > NetSessionState.GameStarting)
        {
            if (leftPlayers.Add(guid)) connectedHumans--;
            checksums.RemoveByGuid(guid);
        }
        var s = description.Slots[slot];
        if (!s.LeftNoticeShown)
        {
            Notice(SessionNoticeKind.Left, $"{s.Name} <!Player left game>", slot, SessionMessage.PlayerNotice(s.Name, SessionMessage.PlayerLeftKey));
            s.LeftNoticeShown = true;
        }
        if (!IsHost || description.FindSlotByGuid(guid) < 0) return;
        if (playerIndex == -1) playerIndex = description.SlotPlayerIndex(slot);
        BroadcastEvent(new UserLeftEvent(playerIndex, netId, guid) { SenderId = netId, SenderSlot = slot });
        RemovePlayerById(netId);
        BroadcastGameInfo();
    }

    /// <summary>
    /// <c>RemovePlayerById</c> S 00409750: in the loading or the running match the slot is left and without an occupant; before
    /// it the slot opens again.
    /// </summary>
    void RemovePlayerById(uint netId)
    {
        int slot = description.FindSlotByNetId(netId);
        if (slot < 0) return;
        var s = description.Slots[slot];
        if (state >= NetSessionState.GameStarting || loadingRequested)
        {
            s.State = SlotState.Left;
            s.PlayerId = NetIds.None;
        }
        else
        {
            s.ResetToOpen();
            s.Colour = -1;
            s.Team = -1;
        }
    }

    /// <summary>
    /// A connection ended (<c>cb_ConnectionLost</c> S 0041bb20 and its siblings → <c>UIS_Remove</c> S 0041d4c0): on the host a
    /// vanished client leaves as by 0x3000b, in a running match after the wait for its return (the remake's); on a client in a
    /// running match the reconnect begins (<c>BeginReconnect</c> S 00408f60, network-session.md §3.9), else the session ends.
    /// </summary>
    void ConnectionEnded(uint user, string reason)
    {
        if (IsHost)
        {
            int slot = description.FindSlotByNetId(user);
            if (slot >= 0)
            {
                resyncing.Remove(user);
                // a resync with nobody left ends; a load goes on for the host alone (DropForNow)
                if (resyncHold && resyncing.Count == 0 && matchLoad is null) resyncHold = false;
                // the remake's: in a running match the slot waits for the player (docs/remake/multiplayer.md §5)
                if (!DropForNow(slot)) HandlePlayerLeft(description.Slots[slot].Owner, user, -1);
            }
            return;
        }
        if (leaveRequested) { leaveCompleted = true; return; }
        if (state == NetSessionState.None) return;
        if (reconnectState != ReconnectState.None)
        {
            ReconnectLinkEvent(false, reason);
            return;
        }
        if (BeginReconnect(reason)) return;
        Notice(SessionNoticeKind.ConnectionLost, $"the connection to the host ended: {reason}");
        hangReason ??= $"the connection to the host ended: {reason}";
        state = NetSessionState.None;
        errorLatch = true;
    }

    /// <summary>
    /// The host kicks a slot's player (<c>KickPlayer</c> S 0040b470): 0x30010 with the reason; in a running match the player
    /// leaves itself, before it the connection is dropped.
    /// </summary>
    public bool Kick(int slot, string reason)
    {
        lock (sync)
        {
            if (!IsHost || state < NetSessionState.SessionStarted || slot < 0 || slot >= description.Slots.Length) return false;
            uint id = description.Slots[slot].PlayerId;
            if (id == NetIds.None || id == NetIds.Host) return false;
            SendEvent(new KickUserEvent(reason) { SenderSlot = 0 }, id);
            if (!InGame) link.Disconnect(id);
            return true;
        }
    }

    RoomNeeds? refusedNeeds;

    /// <summary>
    /// What the room needs, as its host said it when it refused this player's join over the content hash; null otherwise.
    /// </summary>
    public RoomNeeds? RefusedNeeds { get { lock (sync) return refusedNeeds; } }

    /// <summary>
    /// The host closes its room and says why: every player in it is sent the reason, then the session ends.
    /// </summary>
    public void CloseRoom(string reason)
    {
        for (int i = 0; i < description.Slots.Length; i++) Kick(i, reason);
        Dispose();
    }

    /// <summary>
    /// 0x30010: the notice <c>&lt;!You were kicked!&gt; - reason</c>; in a running match the player leaves, else the session
    /// ends (<c>DisconnectIfActive</c> S 00409090, <c>Shutdown(false)</c>).
    /// </summary>
    void HandleKick(KickUserEvent kick)
    {
        refusedNeeds = kick.Needs;
        Notice(SessionNoticeKind.Kicked, $"<!You were kicked!> - {kick.Reason}", message: SessionMessage.Kicked(kick.Reason));
        if (InGame)
        {
            if (!leaveRequested)
            {
                SendEvent(new UserLeaveEvent(options.Guid), NetIds.Host);
                leaveRequested = true;
                leaveDeadline = clock() + options.LeaveTimeoutSeconds;
            }
            return;
        }
        hangReason = kick.Reason;
        state = NetSessionState.None;
    }

    // ---- chat ----

    /// <summary>
    /// A chat line arrived (the local player's own included); raised on the thread that pumps the session, or on
    /// <see cref="EventThread"/> alone.
    /// </summary>
    public event Action<ChatMessage>? ChatReceived;

    /// <summary>
    /// Sends a chat line: to everyone (<c>SendChatToAll</c> S 00410410, 0x30006, broadcast and applied here), or to each
    /// filled human slot of the sender's team, the sender's own included (<c>SendTeamChat</c> S 00409f60, 0x30007). An empty
    /// line sends nothing.
    /// </summary>
    public void SendChat(ChatScope scope, string text)
    {
        if (string.IsNullOrEmpty(text)) return;
        lock (sync)
        {
            if (state < NetSessionState.SessionStarted) return;
            if (scope == ChatScope.All) BroadcastEvent(new TextEvent(NetEventIds.ChatToAll, text));
            else
            {
                int own = LocalSlotIndex;
                if (own < 0) return;
                int team = description.Slots[own].Team;
                foreach (var s in description.Slots)
                    if (s.Kind == SlotKindNet.Human && s.IsFilled && s.Team == team)
                        SendEvent(new TextEvent(NetEventIds.ChatToAllied, text), s.PlayerId == NetIds.Host && IsHost ? LocalId : s.PlayerId);
            }
        }
        FlushChat();
    }

    /// <summary>
    /// 0x30006 and 0x30007 (S 0040e400): a team line is shown only when the sender and the local player are allied
    /// (<c>ArePlayersAllied</c> S 00413780; [inferred] the same team or the same player).
    /// </summary>
    void HandleChat(TextEvent text)
    {
        int slot = text.SenderSlot;
        int sender = description.SlotPlayerIndex(slot);
        string name = slot >= 0 && slot < description.Slots.Length ? description.Slots[slot].Name : "";
        var scope = text.Type == NetEventIds.ChatToAll ? ChatScope.All : ChatScope.Team;
        if (scope == ChatScope.Team)
        {
            int own = LocalSlotIndex;
            if (own < 0 || slot < 0 || slot >= description.Slots.Length) return;
            bool allied = own == slot || description.Slots[own].Team >= 0 && description.Slots[own].Team == description.Slots[slot].Team;
            if (!allied) return;
        }
        pendingChat.Add(new ChatMessage(sender, name, scope, text.Text));
    }
}

/// <summary>
/// The in-match chat over a network session (the original's <c>EventText</c> 0x30006 and 0x30007).
/// </summary>
public sealed class NetChat : IChatTransport, IDisposable
{
    readonly NetSession session;

    public NetChat(NetSession session)
    {
        this.session = session;
        session.ChatReceived += OnReceived;
    }

    public event Action<ChatMessage>? Received;

    public void Send(ChatScope scope, string text) => session.SendChat(scope, text);

    void OnReceived(ChatMessage line) => Received?.Invoke(line);

    public void Dispose() => session.ChatReceived -= OnReceived;
}
