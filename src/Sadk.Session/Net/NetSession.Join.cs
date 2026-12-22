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
    void HostSession(MatchSetup setup, IReadOnlyList<(string Name, string Value)> matchSettings, NetGuid mapGuid, RoomNeeds? needs)
    {
        lock (sync)
        {
            joined = true;
            var d = new SessionDescription { GameName = options.Name, PasswordMd5 = (byte[])passwordMd5.Clone() };
            // the setup's slots up to its last player, at least the original's six
            int used = 0;
            for (int i = 0; i < setup.Slots.Count; i++)
                if (setup.Slots[i].Kind != SlotKind.Closed) used = i + 1;
            if (used > SessionDescription.MaxSlots) throw new ArgumentException($"the setup has players beyond the session's {SessionDescription.MaxSlots} slots", nameof(setup));
            d.EnsureSlots(used);
            int last = -1;
            for (int i = 0; i < d.Slots.Length; i++)
            {
                var slot = d.Slots[i];
                var source = i < setup.Slots.Count ? setup.Slots[i] : new MatchSlot();
                slot.PlayerIndex = (byte)i;
                slot.Tribe = source.Tribe;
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
            if (hostSlot < 0) throw new ArgumentException("the host's setup has no local human slot", nameof(setup));
            d.MaxPlayers = (sbyte)(last + 1);
            d.StartResources = (sbyte)setup.StartResources;
            d.WinCondition = (sbyte)setup.WinCondition;
            d.FogOfWar = (sbyte)(setup.RevealMap ? 0 : 1);
            d.MapName = setup.Map?.Path ?? "";
            d.MapGuid = mapGuid;
            uint seed = setup.GameSeed;
            while (seed == 0) seed = (uint)Random.Shared.Next();
            d.GameSeed = seed;
            d.GameId = (uint)Random.Shared.Next();
            d.Setup = setup with { Network = true, NetTickLength = options.NetTickLength, GameSeed = seed };
            d.MatchSettings = matchSettings.ToArray();
            d.Needs = needs;
            d.MatchId = NewMatchId();
            description = d;
            BindLink();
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
        rejoinKeySent = false;
        SendEvent(JoinRequest(), NetIds.Host);
    }

    UserInformationEvent JoinRequest() => new()
    {
        Name = string.IsNullOrEmpty(options.Name) ? "default" : options.Name,
        Guid = options.Guid,
        BuildVersion = options.ProtocolVersion,
        BuildChecksum = options.ContentHash,
        ConnectionType = options.ConnectionType,
        Tribe = options.Tribe,
        AvatarTribeGenderLevel = 0,
        AvatarColors = 0xffffffff,
        AvatarId = options.AvatarId,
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
        if (join.BuildChecksum != options.ContentHash) { Refuse(join, ChecksumMismatch); return; }
        // the host's own join compares its own digest (the original resets the session's to zero before it, §3.5)
        if (!local && !join.PasswordMd5.AsSpan().SequenceEqual(description.PasswordMd5)) { Refuse(join, "!PASSWORD_MISMATCH"); return; }
        int index = -1;
        for (int i = 0; i < description.Slots.Length && index < 0; i++)
            if (description.Slots[i].Kind != SlotKindNet.Open && description.Slots[i].Kind != SlotKindNet.Closed && description.Slots[i].Owner == join.Guid && join.Guid.IsValid)
                index = i;
        bool reused = index >= 0;
        // [original-bug] S 0040bb60: the original gives a joiner the slot its GUID owned, and every game information carries the
        // GUIDs, so anyone could take a player's slot by its GUID. The remake gives it only while nobody holds the slot, and before
        // the match loads; a player who lost its connection in the match comes back with its secret (0x3000e, HandleRejoin)
        if (!local && (state >= NetSessionState.GameStarting
                       || reused && description.Slots[index].PlayerId != NetIds.None && description.Slots[index].PlayerId != join.SenderId))
        {
            Refuse(join, "!GAME FULL");
            return;
        }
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
            // PlayerInfo::Init S 00415500 & AssignSlotToJoiningUser S 0040bb60: in an open room slot (PlayerIndex == 0xff),
            // assign the joiner's tribe, a free colour and the first free start position; a pre-configured MatchSetup slot
            // keeps the host setup's index, tribe, colour and team.
            if (slot.PlayerIndex == 0xff)
            {
                slot.Tribe = join.Tribe;
                slot.Colour = description.FindFreeColor();
                var free = description.GetFreePlayerIndices();
                slot.PlayerIndex = free.Count > 0 ? free[0] : (byte)0xff;
                slot.Team = slot.PlayerIndex == 0xff ? (sbyte)-1 : (sbyte)slot.PlayerIndex;
            }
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
        // the remake's: how each player came in, so every row of the room can say it (WayInOf); before the room's description, whose
        // arrival redraws the rows
        SendPeerAddresses();
        BroadcastGameInfo();
        Notice(SessionNoticeKind.Joined, $"{join.Name} <!Player joined game>", index, SessionMessage.PlayerNotice(join.Name, SessionMessage.PlayerJoinedKey));
    }

    void Refuse(UserInformationEvent join, string reason)
    {
        Notice(SessionNoticeKind.Refused, $"{join.Name}: {reason}");
        if (join.SenderId == NetIds.Host) return;
        // KickPlayer S 0040b470 (EventKickUser 0x30010 to the joiner), then the transport's Disconnect S 0041a2e0
        // with the remake's word on what the room needs, so the joiner is told what differs and not only that something does
        var kick = new KickUserEvent(reason) { SenderSlot = 0, Needs = reason == ChecksumMismatch ? description.Needs : null };
        SendEvent(kick, join.SenderId);
        link.Disconnect(join.SenderId);
    }

    /// <summary>
    /// The copy of <see cref="description"/> a game information carries: with a fresh <see cref="SessionDescription.SettingsCrc"/>.
    /// </summary>
    SessionDescription WireDescription()
    {
        KeepApplyingValues();
        var copy = description.Copy();
        copy.UpdateSettingsCrc();
        return copy;
    }

    // the host's description before it goes out: each slot only with the values its kind takes (NetSessionOptions.SlotSetting),
    // whichever way its kind changed (the host's type combo, a join, a leave, a save's seats); no player's change, so a ready
    // player stays ready
    void KeepApplyingValues()
    {
        if (options.SlotSetting is null) return;
        foreach (var s in description.Slots)
            if (s.Values.Count > 0)
            {
                var kind = KindOf(s.Kind);
                if (s.Values.Any(v => options.SlotSetting(v.Name) is { } d && !d.AppliesTo(kind)))
                    s.Values = s.Values.Where(v => options.SlotSetting(v.Name) is not { } d || d.AppliesTo(kind)).ToArray();
            }
    }

    // the kind a slot of the room plays in the match (the seat's kind of BuildRoomSetup, a human as any human)
    static SlotKind KindOf(SlotKindNet kind) => kind switch
    {
        SlotKindNet.Ai => SlotKind.Computer,
        SlotKindNet.Human => SlotKind.RemoteHuman,
        _ => SlotKind.Closed,
    };

    /// <summary>
    /// <c>BroadcastGameInfo</c> S 004090e0: the whole description with a fresh settings CRC to every user, applied here too.
    /// </summary>
    void BroadcastGameInfo()
    {
        if (!IsHost || state < NetSessionState.SessionStarted) return;
        if (state == NetSessionState.SessionStarted) AssignSaveSeats();
        var copy = WireDescription();
        description.SettingsCrc = copy.SettingsCrc;
        descriptionDirty = true;
        BroadcastEvent(new GameInformationEvent(NetEventIds.GameInformation, copy) { SenderSlot = 0 });
    }

    /// <summary>
    /// 0x30003 (and the description of 0x30005, 0x30012), case 0x30003 of <c>HandleEvent</c> S 0040e560 (network-session.md
    /// §3.6): a client outside a running match notices who joined and left; the description is replaced
    /// (<c>AssignGameData</c> S 00414290); then a client looks the session's map up by its GUID (<see cref="FindSessionMap"/>).
    /// </summary>
    void HandleGameInformation(GameInformationEvent info)
    {
        var d = info.Description;
        if (info.Type == NetEventIds.GameInformation)
        {
            if (!IsHost && !InGame)
            {
                for (int i = 0; i < description.Slots.Length; i++)
                {
                    var before = description.Slots[i];
                    var after = d.Slots[i];
                    if (before.Owner == after.Owner) continue;
                    if (before.Owner.IsValid && !after.Owner.IsValid) Notice(SessionNoticeKind.Left, $"{before.Name} <!Player left game>", i, SessionMessage.PlayerNotice(before.Name, SessionMessage.PlayerLeftKey));
                    else if (!before.Owner.IsValid && after.Owner.IsValid) Notice(SessionNoticeKind.Joined, $"{after.Name} <!Player joined game>", i, SessionMessage.PlayerNotice(after.Name, SessionMessage.PlayerJoinedKey));
                }
            }
            if (!IsHost)
            {
                description = d;
                descriptionDirty = true;
                FindSessionMap();
                SendRejoinKey();
            }
            return;
        }
        if (info.Type == NetEventIds.HostReconnectRestart)
        {
            // 0x3000f: the new host goes on (network-session.md §3.9)
            if (InGame) HandleHostRestart(d);
            return;
        }
        if (info.Type == NetEventIds.StartLoading)
        {
            // 0x30012: the description, the humans whose checksums are expected, the loading flag (+0x3cc)
            description = d;
            descriptionDirty = true;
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
            descriptionDirty = true;
            connectedHumans = description.CountConnectedHumans();
            BeginGameRunning();
            SendEventUserChecksum(0, startChecksum);
            // the remake's: the state hashes of the worlds as built, the baseline of later reports
            if (StateHashes is { } hashes) ShareHashes(StateHashKind.Build, 0, hashes());
            Notice(SessionNoticeKind.Started, "the match runs");
        }
    }

    /// <summary>
    /// Step 3 of 0x30003 (S 0040e560), on a client at every game information, in a running match too: the map with the
    /// session's GUID among the installed ones (<see cref="NetSessionOptions.FindMap"/>, <c>GameFile_FindMapByGuidAnyType</c>
    /// S 005ac2f0). Found: the session's map name becomes the local one. Not found: with the description's
    /// <c>fetchMapFromHost</c> set and map file type 3 the original asks the host for the map's <c>.s2m</c> and <c>.bmp</c>
    /// (<c>RequestFileFromHost</c> S 004084d0, S2TFTP; no caller sets the flag in the original's build) and sets the map name to
    /// the empty result of the lookup; the remake keeps that rule and fetches no file here. Otherwise the client kicks itself: a
    /// local <c>EventKickUser</c> with <c>!MAP NOT EXISTING</c> (<see cref="HandleKick"/>: the notice, then outside a match the
    /// session ends, in one the player leaves). The remake's player then fetches the map from the host before it joins again
    /// (assetshare, <see cref="RoomFetch"/>, docs/remake/multiplayer.md §4): the join hash covers the map's mods, so the map has to
    /// be there before the join, not after it as with the original's S2TFTP.
    /// </summary>
    void FindSessionMap()
    {
        if (options.FindMap is not { } find) return;
        if (find(description.MapGuid, description.Needs?.MapHash ?? "") is { } name)
        {
            description.MapName = name;
            return;
        }
        if (description.FetchMapFromHost && description.MapFileType == 3)
        {
            description.MapName = "";
            return;
        }
        HandleKick(new KickUserEvent(MapNotExisting) { SenderId = LocalId, SenderSlot = LocalSlotIndex });
    }

    /// <summary>
    /// The reason a joiner with another content hash is refused with (S 0040e560, case 0x30001).
    /// </summary>
    public const string ChecksumMismatch = "!CHECKSUM MISMATCH";

    /// <summary>
    /// The reason a client kicks itself with when it has no map of the session's GUID (S 0040e560, case 0x30003).
    /// </summary>
    public const string MapNotExisting = "!MAP NOT EXISTING";

    /// <summary>
    /// The host starts the loading (<c>BroadcastStartLoading</c> S 0040fe50, state <c>SessionStarted</c>): every slot below
    /// the player count must be filled. Stops accepting new connections (<c>CloseSession</c> S 0041a520) and resolves any
    /// unset start positions/teams (<c>AssignRandomPlayerIndicesAndTeams</c> S 00413930). Returns false while a slot is open.
    /// </summary>
    public bool StartLoading()
    {
        lock (sync)
        {
            if (!IsHost || state != NetSessionState.SessionStarted) return false;
            bool fromSave = description.Save is not null;
            for (int i = 0; i < description.MaxPlayers; i++)
                if (!description.Slots[i].IsFilled && !(fromSave && description.Slots[i].Kind == SlotKindNet.Open)) return false;
            if (fromSave && startSave is null) return false;
            link.CloseSession();
            // a room's save: its humans nobody took become computer players, the seats stand as assigned (§9)
            if (fromSave) CloseOpenSaveSlots();
            else description.AssignRandomPlayerIndicesAndTeams();
            var copy = WireDescription();
            description.SettingsCrc = copy.SettingsCrc;
            BroadcastEvent(new GameInformationEvent(NetEventIds.StartLoading, copy));
            if (fromSave) SendStartSave();
            return true;
        }
    }

    /// <summary>
    /// The setup of a match whose session carries no match setup (<see cref="SessionDescription.Setup"/> null: a room opened
    /// with <see cref="HostRoom"/>, the online lobby's and the LAN's): the original's <c>SetupGameDialog::SetupSession</c>
    /// S 004562d0, which every peer runs on the <c>StartLoading</c> description (match-setup-room.md §3.6). Map type 0 whatever the map is; start resources, win condition and fog of war from the
    /// session; no random start positions (the setup has none to turn off). Then the six slots in slot order, each written
    /// into the seat of its start position (a slot without one at or above the player count into the seat of its slot
    /// index), so a later slot overwrites an earlier one of the same seat: the colour, the controller (open and closed:
    /// closed, AI: computer, human: local when the slot's GUID is this peer's, else remote), the nation (the slot's
    /// <see cref="SessionSlot.Tribe"/>, a nation's id where the original keeps its room tribe 0..2 and looks the nation up by
    /// <c>NComm_GetNationIdForTribe</c> S 004538b0), the team, the AI level, and the name when it is not empty. The network flag is set
    /// (<c>NComm_Manager_IsRole0</c> is false in a session). The map is the peer's own (step 2 of the original looks it up
    /// by GUID and only logs a miss; the caller resolves it). A slot without a start position below the player count
    /// writes nothing [inferred: the original passes seat -1 to the <c>MapInfo</c> setters, outside the player table]. The
    /// slot's values (<see cref="SessionSlot.Values"/>, docs/remake/multiplayer.md §2) go into the seat's
    /// <see cref="MatchSlot.Values"/>, those whose setting applies to the seat's kind (<see cref="NetSessionOptions.SlotSetting"/>).
    /// </summary>
    /// <param name="map">the local map of the session's map</param>
    public MatchSetup BuildRoomSetup(MapRef map)
    {
        lock (sync)
        {
            var slots = MatchSetup.DefaultSlots.ToArray();
            int maxPlayers = description.MaxPlayers;
            for (int i = 0; i < description.Slots.Length; i++)
            {
                var s = description.Slots[i];
                int seat = s.PlayerIndex == 0xff ? -1 : s.PlayerIndex;
                if (seat == -1 && maxPlayers <= i) seat = i;
                if (seat < 0 || seat >= slots.Length) continue;
                var kind = s.Kind switch
                {
                    SlotKindNet.Ai => SlotKind.Computer,
                    SlotKindNet.Human => s.Owner == options.Guid ? SlotKind.LocalHuman : SlotKind.RemoteHuman,
                    _ => SlotKind.Closed,
                };
                slots[seat] = slots[seat] with
                {
                    Colour = s.Colour,
                    Kind = kind,
                    Tribe = s.Tribe,
                    Team = s.Team,
                    AiLevel = s.AiLevel,
                    Name = string.IsNullOrEmpty(s.Name) ? slots[seat].Name : s.Name,
                };
                foreach (var (name, value) in s.Values) slots[seat] = slots[seat].WithValue(name, value);
                slots[seat] = slots[seat].Applicable(options.SlotSetting);
            }
            return new MatchSetup
            {
                Map = map,
                MapType = MapTypes.FreeGame,
                StartResources = description.StartResources,
                WinCondition = description.WinCondition,
                RevealMap = description.FogOfWar != 0,
                Slots = slots,
                Network = true,
                NetTickLength = options.NetTickLength,
                GameSeed = description.GameSeed,
            };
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
                for (int i = 0; i < Math.Min(slots.Length, description.Slots.Length); i++)
                {
                    var s = description.Slots[i];
                    slots[i] = s.Kind switch
                    {
                        SlotKindNet.Human => slots[i] with { Kind = s.Owner == options.Guid ? SlotKind.LocalHuman : SlotKind.RemoteHuman, Name = s.Name },
                        SlotKindNet.Ai => slots[i] with { Kind = SlotKind.Computer },
                        _ => slots[i] with { Kind = SlotKind.Closed },
                    };
                    slots[i] = slots[i].Applicable(options.SlotSetting);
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
        if (slot < 0 || slot >= description.Slots.Length) return;
        if (description.Slots[slot].PlayerId != loaded.SenderId) return;
        description.Slots[slot].ReadyState = (sbyte)(loaded.Value != 0 ? 2 : 0);
        BroadcastGameInfo();
    }

    /// <summary>
    /// <c>BroadcastStartGame</c> S 0040ff90 (state <c>GameStarting</c>), once every slot is loaded.
    /// </summary>
    void BroadcastStartGame()
    {
        var copy = WireDescription();
        description.SettingsCrc = copy.SettingsCrc;
        BroadcastEvent(new GameInformationEvent(NetEventIds.StartGame, copy));
        // the remake's: where the players can be reached and their rejoin keys, for a host change (§3.9)
        SendPeerAddresses();
        SendRejoinKeys();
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
    /// net tick, base tick and sub-tick 0, not in sync, the checksum log cleared; the remake's order of a host change taken
    /// (<see cref="TakeSuccession"/>).
    /// </summary>
    bool BeginGameRunning()
    {
        if (errorLatch || state != NetSessionState.GameStarting) return false;
        netTick = baseTick = 0;
        inSync = false;
        connectedHumans = description.CountConnectedHumans();
        state = NetSessionState.GameRunning;
        checksums.Clear();
        parted.Clear();
        lastPing = clock();
        TakeSuccession();
        return true;
    }
}
