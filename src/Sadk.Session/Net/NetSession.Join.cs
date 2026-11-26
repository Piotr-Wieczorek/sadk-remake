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
    void HostSession(MatchSetup setup, IReadOnlyList<(string Name, string Value)> matchSettings, NetGuid mapGuid)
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
            d.MapGuid = mapGuid;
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
        Tribe = options.Tribe,
        AvatarTribeGenderLevel = 0,
        AvatarColors = 0xffffffff,
        AvatarId = options.AvatarId,
        PasswordMd5 = (byte[])passwordMd5.Clone(),
    };

    /// <summary>
    /// Known original SAdK build checksums (<c>GameData_ComputeBuildChecksum</c> S 005ab800, XOR of header CRCs over
    /// the 171 <c>[data]\scripts\**\*.lua</c> and <c>[data]\settings\**\*.xml</c> files; identical for <c>SADK.exe</c>
    /// and <c>SADK_laa.exe</c> because the executable itself is not hashed):
    /// <list type="bullet">
    /// <item><see cref="OriginalDrmFreeBuildChecksum"/> (<c>0x555bfa51</c>): 2014 DRM-free / reference installation.</item>
    /// <item><see cref="OriginalRetailBuildChecksum"/> (<c>0x4ca0800e</c>): unmodified 2008 retail DVD (<c>de-retail-9212</c>; differs only in visual <c>daytimes.xml</c>).</item>
    /// </list>
    /// </summary>
    public const int OriginalDrmFreeBuildChecksum = 0x555bfa51;
    public const int OriginalRetailBuildChecksum = 0x4ca0800e;

    /// <summary>
    /// Returns the ordered distinct list of compatible original SAdK build checksums for crossplay: the mounted
    /// installation's own checksum first (when non-zero), followed by the known 2014 DRM-free (<c>0x555bfa51</c>) and
    /// retail DVD (<c>0x4ca0800e</c>) checksums (which differ only in visual <c>daytimes.xml</c>).
    /// </summary>
    public static int[] BuildCrossplayChecksums(int installedChecksum)
    {
        var list = new List<int>(3);
        if (installedChecksum != 0) list.Add(installedChecksum);
        if (!list.Contains(OriginalDrmFreeBuildChecksum)) list.Add(OriginalDrmFreeBuildChecksum);
        if (!list.Contains(OriginalRetailBuildChecksum)) list.Add(OriginalRetailBuildChecksum);
        return list.ToArray();
    }

    bool IsAcceptedContentHash(int hash) =>
        hash == options.ContentHash ||
        (options.AcceptedContentHashes is { Count: > 0 } extra && extra.Contains(hash));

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
        if (!IsAcceptedContentHash(join.BuildChecksum)) { Refuse(join, "!CHECKSUM MISMATCH"); return; }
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
            // PlayerInfo::Init S 00415500 & AssignSlotToJoiningUser S 0040bb60: in an open room slot (PlayerIndex == 0xff),
            // assign the joiner's tribe, a free colour and the first free start position; a pre-configured MatchSetup slot
            // keeps the host setup's index, tribe, colour and team.
            if (slot.PlayerIndex == 0xff)
            {
                slot.Tribe = (sbyte)join.Tribe;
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
        BroadcastGameInfo();
        Notice(SessionNoticeKind.Joined, $"{join.Name} <!Player joined game>", index, SessionMessage.PlayerNotice(join.Name, SessionMessage.PlayerJoinedKey));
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
    /// Prepares a copy of <see cref="description"/> for wire broadcast: refreshes <see cref="SessionDescription.SettingsCrc"/>
    /// and, in crossplay mode (<see cref="IsCrossplay"/>), strips the remake-only <see cref="SessionDescription.Setup"/> and
    /// <see cref="SessionDescription.MatchSettings"/> so <see cref="GameInformationEvent"/> uses the original class tag
    /// <c>0x66660101</c>.
    /// </summary>
    SessionDescription PrepareWireDescription()
    {
        var copy = description.Copy();
        copy.UpdateSettingsCrc();
        if (IsCrossplay)
        {
            copy.Setup = null;
            copy.MatchSettings = null;
        }
        return copy;
    }

    /// <summary>
    /// <c>BroadcastGameInfo</c> S 004090e0: the whole description with a fresh settings CRC to every user, applied here too.
    /// </summary>
    void BroadcastGameInfo()
    {
        if (!IsHost || state < NetSessionState.SessionStarted) return;
        var copy = PrepareWireDescription();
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
                for (int i = 0; i < SessionDescription.SlotCount; i++)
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
            }
            return;
        }
        if (info.Type == NetEventIds.StartLoading)
        {
            // 0x30012: the description, the humans whose checksums are expected, the loading flag (+0x3cc)
            if (IsHost && IsCrossplay)
            {
                // Keep the host's own MatchSetup/MatchSettings locally while applying the wire slots/seed/crc.
                var localSetup = description.Setup;
                var localSettings = description.MatchSettings;
                description = d;
                description.Setup = localSetup;
                description.MatchSettings = localSettings;
            }
            else description = d;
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
            if (IsHost && IsCrossplay)
            {
                var localSetup = description.Setup;
                var localSettings = description.MatchSettings;
                description = d;
                description.Setup = localSetup;
                description.MatchSettings = localSettings;
            }
            else description = d;
            descriptionDirty = true;
            connectedHumans = description.CountConnectedHumans();
            BeginGameRunning();
            SendEventUserChecksum(0, startChecksum);
            // the remake's: the state hashes of the worlds as built, the baseline of later reports
            if (!IsCrossplay && StateHashes is { } hashes) ShareHashes(StateHashKind.Build, 0, hashes());
            Notice(SessionNoticeKind.Started, "the match runs");
        }
    }

    /// <summary>
    /// Step 3 of 0x30003 (S 0040e560), on a client at every game information, in a running match too: the map with the
    /// session's GUID among the installed ones (<see cref="NetSessionOptions.FindMap"/>, <c>GameFile_FindMapByGuidAnyType</c>
    /// S 005ac2f0). Found: the session's map name becomes the local one. Not found: with the description's
    /// <c>fetchMapFromHost</c> set and map file type 3 the original asks the host for the map's <c>.s2m</c> and <c>.bmp</c>
    /// (<c>RequestFileFromHost</c> S 004084d0, S2TFTP; no caller sets the flag in the original's build) and sets the map name to
    /// the empty result of the lookup; [TODO] S 004084d0: the remake has no map download and only empties the name. Otherwise
    /// the client kicks itself: a local <c>EventKickUser</c> with <c>!MAP NOT EXISTING</c> (<see cref="HandleKick"/>: the
    /// notice, then outside a match the session ends, in one the player leaves).
    /// </summary>
    void FindSessionMap()
    {
        if (options.FindMap is not { } find) return;
        if (find(description.MapGuid) is { } name)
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
            for (int i = 0; i < description.MaxPlayers; i++)
                if (!description.Slots[i].IsFilled) return false;
            link.CloseSession();
            description.AssignRandomPlayerIndicesAndTeams();
            var copy = PrepareWireDescription();
            description.SettingsCrc = copy.SettingsCrc;
            BroadcastEvent(new GameInformationEvent(NetEventIds.StartLoading, copy));
            return true;
        }
    }

    /// <summary>
    /// The setup of a match whose session carries no remake block (a crossplay room, the original's wire): the original's
    /// <c>SetupGameDialog::SetupSession</c> S 004562d0, which every peer runs on the <c>StartLoading</c> description
    /// (match-setup-room.md §3.6). Map type 0 whatever the map is; start resources, win condition and fog of war from the
    /// session; no random start positions (the setup has none to turn off). Then the six slots in slot order, each written
    /// into the seat of its start position (a slot without one at or above the player count into the seat of its slot
    /// index), so a later slot overwrites an earlier one of the same seat: the colour, the controller (open and closed:
    /// closed, AI: computer, human: local when the slot's GUID is this peer's, else remote), the nation of the tribe
    /// (<see cref="NationForTribe"/>), the team, the AI level, and the name when it is not empty. The network flag is set
    /// (<c>NComm_Manager_IsRole0</c> is false in a session). The map is the peer's own (step 2 of the original looks it up
    /// by GUID and only logs a miss; the caller resolves it). A slot without a start position below the player count
    /// writes nothing [inferred: the original passes seat -1 to the <c>MapInfo</c> setters, outside the player table].
    /// </summary>
    /// <param name="map">the local map of the session's map</param>
    /// <param name="nationForTribe">the nation of a room tribe index (<see cref="NationForTribe"/> over the registry)</param>
    public MatchSetup BuildCrossplaySetup(MapRef map, Func<sbyte, int> nationForTribe)
    {
        lock (sync)
        {
            var slots = MatchSetup.DefaultSlots.ToArray();
            int maxPlayers = description.MaxPlayers;
            for (int i = 0; i < SessionDescription.SlotCount; i++)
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
                    Tribe = nationForTribe(s.Tribe),
                    Team = s.Team,
                    AiLevel = s.AiLevel,
                    Name = string.IsNullOrEmpty(s.Name) ? slots[seat].Name : s.Name,
                };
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
    /// <c>NComm_GetNationIdForTribe</c> S 004538b0: the nation whose name is <c>Bavarian</c>, <c>Scots</c> or
    /// <c>Egyptian</c> (exact) for the room's tribe 0, 1 or 2, -1 for any other tribe or when no nation has the name.
    /// </summary>
    public static int NationForTribe(Sadk.Engine.Registry.Registry registry, sbyte tribe)
    {
        string? name = tribe switch { 0 => "Bavarian", 1 => "Scots", 2 => "Egyptian", _ => null };
        if (name is null) return -1;
        foreach (var entry in registry.Entries(Sadk.Engine.Content.BaseKinds.Tribe))
            if (entry.Definition is Sadk.Engine.Content.TribeDef def && string.Equals(def.Name, name, StringComparison.Ordinal))
                return entry.Id;
        return -1;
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
        var copy = PrepareWireDescription();
        description.SettingsCrc = copy.SettingsCrc;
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
