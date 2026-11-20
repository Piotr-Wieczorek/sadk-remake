using Sadk.Engine.Simulation;

namespace Sadk.Session.Net;

/// <remarks>
/// The session before the match: joining with its gates (network-session.md §3.5), the replicated description (§2.5,
/// §3.6) and the match start (§3.8).
/// </remarks>
public sealed partial class NetSession
{
    int hostSlot = -1;

    /// <summary>
    /// The host's <c>ConnectAndJoin</c> S 0040ad60: the description from the host's setup, state <c>SessionStarted</c>, the
    /// host joins through its own handler, then the description goes out.
    /// </summary>
    void HostSession(MatchSetup setup, IReadOnlyList<(string Name, string Value)> matchSettings)
    {
        lock (sync)
        {
            joined = true;
            var d = new SessionDescription { GameName = options.Name, PasswordMd5 = (byte[])passwordMd5.Clone() };
            int last = -1;
            for (int i = 0; i < SessionDescription.SlotCount; i++)
            {
                var slot = d.Slots[i];
                var source = i < setup.Slots.Count ? setup.Slots[i] : new MatchSlot();
                slot.PlayerIndex = (byte)i;
                slot.Tribe = (sbyte)source.Tribe;
                slot.Colour = (sbyte)source.Colour;
                slot.Team = (sbyte)source.Team;
                switch (source.Kind)
                {
                    case SlotKind.Computer:
                        // PlayerInfo::SetupAi S 00415300
                        slot.State = SlotState.Occupied;
                        slot.Kind = SlotKindNet.Ai;
                        slot.AiLevel = (sbyte)source.AiLevel;
                        slot.Name = source.Name;
                        last = i;
                        break;
                    case SlotKind.LocalHuman:
                    case SlotKind.RemoteHuman:
                        slot.ResetToOpen();
                        if (source.Kind == SlotKind.LocalHuman && hostSlot < 0) hostSlot = i;
                        last = i;
                        break;
                    default:
                        // PlayerInfo::SetupClosed S 00415370
                        slot.State = SlotState.Closed;
                        slot.Kind = SlotKindNet.Closed;
                        slot.PlayerIndex = 0xff;
                        break;
                }
            }
            if (setup.Slots.Skip(SessionDescription.SlotCount).Any(s => s.Kind != SlotKind.Closed))
                throw new ArgumentException("a session has six slots; the setup has players beyond them", nameof(setup));
            if (hostSlot < 0) throw new ArgumentException("the host's setup has no local human slot", nameof(setup));
            d.MaxPlayers = (sbyte)(last + 1);
            d.StartResources = (sbyte)setup.StartResources;
            d.WinCondition = (sbyte)setup.WinCondition;
            d.FogOfWar = (sbyte)(setup.RevealMap ? 0 : 1);
            d.MapName = setup.Map?.Path ?? "";
            uint seed = setup.GameSeed;
            while (seed == 0) seed = (uint)Random.Shared.Next();
            d.GameSeed = seed;
            d.GameId = (uint)Random.Shared.Next();
            d.Setup = setup with { Network = true, NetTickLength = options.NetTickLength, GameSeed = seed };
            d.MatchSettings = matchSettings.ToArray();
            description = d;
            state = NetSessionState.SessionStarted;
            SendEvent(JoinRequest(), NetIds.Host);
            BroadcastGameInfo();
        }
    }

    /// <summary>
    /// A client's <c>ConnectAndJoin</c> S 0040ad60 once the link stands: joined, an empty description, the join request to
    /// the host, state <c>SessionStarted</c>.
    /// </summary>
    void ConnectAndJoin()
    {
        joined = true;
        description = new SessionDescription();
        state = NetSessionState.SessionStarted;
        SendEvent(JoinRequest(), NetIds.Host);
    }

    UserInformationEvent JoinRequest() => new()
    {
        Name = string.IsNullOrEmpty(options.Name) ? "default" : options.Name,
        Guid = options.Guid,
        BuildVersion = options.ProtocolVersion,
        BuildChecksum = options.ContentHash,
        ConnectionType = options.ConnectionType,
        Tribe = 0,
        AvatarColors = 0xffffffff,
        PasswordMd5 = (byte[])passwordMd5.Clone(),
    };

    /// <summary>
    /// The host's 0x30001 (<c>HandleEvent</c> S 0040e560): the gates in the original's order — protocol version, content
    /// hash, password — then the slot (<c>AssignSlotToJoiningUser</c> S 0040bb60: the slot the GUID owned, else the first
    /// open one; none: <c>!GAME FULL</c>), the description to everyone, the notice. A refusal is a kick with the reason
    /// and the dropped connection.
    /// </summary>
    void HandleJoin(UserInformationEvent join)
    {
        bool local = join.SenderId == NetIds.Host;
        if (join.BuildVersion != options.ProtocolVersion) { Refuse(join, "!VERSION MISMATCH"); return; }
        if (join.BuildChecksum != options.ContentHash) { Refuse(join, "!CHECKSUM MISMATCH"); return; }
        // the host's own join compares its own digest (the original resets the session's to zero before it, §3.5)
        if (!local && !join.PasswordMd5.AsSpan().SequenceEqual(description.PasswordMd5)) { Refuse(join, "!PASSWORD_MISMATCH"); return; }
        int index = -1;
        for (int i = 0; i < SessionDescription.SlotCount && index < 0; i++)
            if (description.Slots[i].Kind != SlotKindNet.Open && description.Slots[i].Kind != SlotKindNet.Closed && description.Slots[i].Owner == join.Guid && join.Guid.IsValid)
                index = i;
        bool reused = index >= 0;
        if (!reused)
        {
            if (local) index = hostSlot;
            else
                for (int i = 0; i < description.MaxPlayers && index < 0; i++)
                    if (description.Slots[i].Kind == SlotKindNet.Open) index = i;
        }
        if (index < 0) { Refuse(join, "!GAME FULL"); return; }
        var slot = description.Slots[index];
        slot.Name = join.Name;
        slot.Kind = SlotKindNet.Human;
        slot.Owner = join.Guid;
        slot.PlayerId = join.SenderId;
        if (!reused)
        {
            // PlayerInfo::Init S 00415500; [TODO] S 0040bb60: the original gives the joiner its tribe, a free colour
            // (FindFreeColor) and the first free player index (S 004137f0); the remake's slot keeps the host setup's
            // index, tribe, colour and team until the pre-game room exists
            slot.State = SlotState.Occupied;
            slot.ReadyState = 0;
            slot.LeftNoticeShown = false;
        }
        slot.AvatarTribeGenderLevel = (ushort)join.AvatarTribeGenderLevel;
        slot.AvatarColors = join.AvatarColors;
        slot.AvatarId = (uint)join.AvatarId;
        leftPlayers.Remove(join.Guid);
        slot.ConnectionType = (sbyte)join.ConnectionType;
        // [TODO] S 0040b5a0 RefreshSlots: the room's slot refresh is not needed while slots come from the setup
        BroadcastGameInfo();
        Notice(SessionNoticeKind.Joined, $"{join.Name} <!Player joined game>", index);
    }

    void Refuse(UserInformationEvent join, string reason)
    {
        Notice(SessionNoticeKind.Refused, $"{join.Name}: {reason}");
        if (join.SenderId == NetIds.Host) return;
        // KickPlayer S 0040b470 (EventKickUser 0x30010 to the joiner), then the transport's Disconnect S 0041a2e0
        var kick = new KickUserEvent(reason) { SenderSlot = 0 };
        SendEvent(kick, join.SenderId);
        link.Disconnect(join.SenderId);
    }

    /// <summary>
    /// <c>BroadcastGameInfo</c> S 004090e0: the whole description with a fresh settings CRC to every user, applied here too.
    /// </summary>
    void BroadcastGameInfo()
    {
        if (!IsHost || state < NetSessionState.SessionStarted) return;
        var copy = description.Copy();
        copy.UpdateSettingsCrc();
        BroadcastEvent(new GameInformationEvent(NetEventIds.GameInformation, copy) { SenderSlot = 0 });
    }

    /// <summary>
    /// 0x30003 (and the description of 0x30005, 0x30012): a client outside a running match notices who joined and left; the
    /// description is replaced (<c>AssignGameData</c> S 00414290). [TODO] S 0040e560: the original then looks the map up by
    /// its GUID and fetches it from the host or kicks itself with <c>!MAP NOT EXISTING</c>; the remake's world build loads
    /// the setup's map by its path and content hash and fails there.
    /// </summary>
    void HandleGameInformation(GameInformationEvent info)
    {
        var d = info.Description;
        if (info.Type == NetEventIds.GameInformation)
        {
            if (!IsHost && !InGame)
            {
                for (int i = 0; i < SessionDescription.SlotCount; i++)
                {
                    var before = description.Slots[i];
                    var after = d.Slots[i];
                    if (before.Owner == after.Owner) continue;
                    if (before.Owner.IsValid) Notice(SessionNoticeKind.Left, $"{before.Name} <!Player left game>", i);
                    if (after.Owner.IsValid) Notice(SessionNoticeKind.Joined, $"{after.Name} <!Player joined game>", i);
                }
            }
            if (!IsHost) description = d;
            return;
        }
        if (info.Type == NetEventIds.StartLoading)
        {
            // 0x30012: the description, the humans whose checksums are expected, the loading flag (+0x3cc)
            description = d;
            connectedHumans = description.CountConnectedHumans();
            loadingRequested = true;
            Notice(SessionNoticeKind.StartLoading, $"loading {d.MapName}");
            return;
        }
        if (info.Type == NetEventIds.StartGame)
        {
            // 0x30005: a second one in a running match changes nothing in the remake ([inferred] the original restarts its
            // outgoing package with net tick 0, §3.8)
            if (state != NetSessionState.GameStarting) return;
            description = d;
            connectedHumans = description.CountConnectedHumans();
            BeginGameRunning();
            SendEventUserChecksum(0, startChecksum);
            // the remake's: the state hashes of the worlds as built, the baseline of later reports
            if (StateHashes is { } hashes) ShareHashes(StateHashKind.Build, 0, hashes());
            Notice(SessionNoticeKind.Started, "the match runs");
        }
    }

    /// <summary>
    /// The host starts the loading (<c>BroadcastStartLoading</c> S 0040fe50, state <c>SessionStarted</c>): every slot below
    /// the player count must be filled. Returns false while one is open.
    /// </summary>
    public bool StartLoading()
    {
        lock (sync)
        {
            if (!IsHost || state != NetSessionState.SessionStarted) return false;
            for (int i = 0; i < description.MaxPlayers; i++)
                if (!description.Slots[i].IsFilled) return false;
            // [TODO] S 0041a520 CloseSession (the original stops taking connections; a later joiner is refused as full);
            // [TODO] S 00413930 AssignRandomPlayerIndicesAndTeams: the indices and teams come from the host's setup
            var copy = description.Copy();
            copy.UpdateSettingsCrc();
            BroadcastEvent(new GameInformationEvent(NetEventIds.StartLoading, copy));
            return true;
        }
    }

    /// <summary>
    /// The setup this peer builds its world from: the host's, with this peer's own human slot local, the other humans remote
    /// and the players' names from the session.
    /// </summary>
    public MatchSetup LocalSetup
    {
        get
        {
            lock (sync)
            {
                var setup = description.Setup ?? throw new InvalidOperationException("the session has no match setup yet");
                var slots = setup.Slots.ToArray();
                for (int i = 0; i < Math.Min(slots.Length, SessionDescription.SlotCount); i++)
                {
                    var s = description.Slots[i];
                    slots[i] = s.Kind switch
                    {
                        SlotKindNet.Human => slots[i] with { Kind = s.Owner == options.Guid ? SlotKind.LocalHuman : SlotKind.RemoteHuman, Name = s.Name },
                        SlotKindNet.Ai => slots[i] with { Kind = SlotKind.Computer },
                        _ => slots[i] with { Kind = SlotKind.Closed },
                    };
                }
                return setup with { Slots = slots };
            }
        }
    }

    /// <summary>
    /// The match settings from the host, for <see cref="WorldInputs.MatchSettings"/>.
    /// </summary>
    public IReadOnlyList<(string Name, string Value)> MatchSettings
    {
        get { lock (sync) return description.MatchSettings ?? Array.Empty<(string, string)>(); }
    }

    /// <summary>
    /// The host's 0x30004: the sender's slot is loaded (2) or not (0); the description goes out. The slot index is checked
    /// (§9 hardening; the original indexes unchecked).
    /// </summary>
    void HandleGameLoaded(IntEvent loaded)
    {
        int slot = loaded.SenderSlot;
        if (slot < 0 || slot >= SessionDescription.SlotCount) return;
        if (description.Slots[slot].PlayerId != loaded.SenderId) return;
        description.Slots[slot].ReadyState = (sbyte)(loaded.Value != 0 ? 2 : 0);
        BroadcastGameInfo();
    }

    /// <summary>
    /// <c>BroadcastStartGame</c> S 0040ff90 (state <c>GameStarting</c>), once every slot is loaded.
    /// </summary>
    void BroadcastStartGame()
    {
        var copy = description.Copy();
        copy.UpdateSettingsCrc();
        BroadcastEvent(new GameInformationEvent(NetEventIds.StartGame, copy));
    }

    /// <summary>
    /// <c>BeginGameStarting</c> S 0040b170 (<c>SessionStarted</c> → <c>GameStarting</c>).
    /// </summary>
    bool BeginGameStarting()
    {
        if (state != NetSessionState.SessionStarted) return false;
        state = NetSessionState.GameStarting;
        return true;
    }

    /// <summary>
    /// <c>BeginGameRunning</c> S 0040b270 (<c>GameStarting</c> → <c>GameRunning</c>; refused while the error latch is set):
    /// net tick, base tick and sub-tick 0, not in sync, the checksum log cleared.
    /// </summary>
    bool BeginGameRunning()
    {
        if (errorLatch || state != NetSessionState.GameStarting) return false;
        netTick = baseTick = 0;
        inSync = false;
        connectedHumans = description.CountConnectedHumans();
        state = NetSessionState.GameRunning;
        checksums.Clear();
        lastPing = clock();
        return true;
    }
}
