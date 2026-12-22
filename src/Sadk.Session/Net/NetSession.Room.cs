using Sadk.Engine.Simulation;

namespace Sadk.Session.Net;

/// <remarks>
/// The pre-game room protocol (<c>docs/sim/match-setup-room.md</c> §3.4–§3.6, <c>docs/sim/network-session.md</c> §3.5–§3.6):
/// host slot/settings mutations, <c>0x30002 EventPlayerInformation</c> with unique-colour swapping, <c>0x30011 NE_PlayerReady</c>,
/// <c>RefreshSlots</c> and <c>SetGamePassword</c> / <c>SetWager</c> / <c>SetGameIdAndBroadcast</c>.
/// </remarks>
public sealed partial class NetSession
{
    /// <summary>
    /// Opens a pre-game room as host without a pre-built <see cref="MatchSetup"/> (<c>ServerList::CreateGameServer</c>
    /// S 0046aaa0, <c>ConnectAndJoin</c> S 0040ad60): slot 0 is the host, slots <c>1..maxPlayers-1</c> are open, and the
    /// remaining slots are cleared. <paramref name="matchSettings"/> are the host's values of the mod set's match settings
    /// (<see cref="World.MatchSettings"/>; the remake's part of the description): every peer's
    /// world takes them (<see cref="MatchSettings"/>); <paramref name="needs"/> is what the room's map and mod set need of a player. None of
    /// them, or an empty list, leaves the description as the original's.
    /// </summary>
    public static NetSession HostRoom(
        INetLink link,
        CommandRegistry commands,
        NetSessionOptions options,
        string mapName,
        NetGuid mapGuid,
        int maxPlayers,
        sbyte startResources = 2,
        sbyte winCondition = 1,
        sbyte fogOfWar = 0,
        byte mapFileType = 0,
        sbyte rankedGame = 0,
        IReadOnlyList<(string Name, string Value)>? matchSettings = null,
        RoomNeeds? needs = null)
    {
        if (!link.IsHost) throw new ArgumentException("the host needs the host's end of the link", nameof(link));
        var session = new NetSession(link, CodecOf(commands, options), options, NetRole.Host);
        session.InitRoomHost(mapName, mapGuid, maxPlayers, startResources, winCondition, fogOfWar, mapFileType, rankedGame, matchSettings, needs);
        return session;
    }

    void InitRoomHost(
        string mapName,
        NetGuid mapGuid,
        int maxPlayers,
        sbyte startResources,
        sbyte winCondition,
        sbyte fogOfWar,
        byte mapFileType,
        sbyte rankedGame,
        IReadOnlyList<(string Name, string Value)>? matchSettings,
        RoomNeeds? needs)
    {
        lock (sync)
        {
            joined = true;
            hostSlot = 0;
            int clampedMax = Math.Clamp(maxPlayers, 1, SessionDescription.MaxSlots);
            var d = new SessionDescription
            {
                GameName = string.IsNullOrEmpty(options.Name) ? "default" : options.Name,
                MapName = mapName,
                MapGuid = mapGuid,
                MaxPlayers = (sbyte)clampedMax,
                StartResources = startResources,
                WinCondition = winCondition,
                FogOfWar = fogOfWar,
                MapFileType = mapFileType,
                RankedGame = rankedGame,
                PasswordMd5 = (byte[])passwordMd5.Clone(),
                MatchSettings = matchSettings is { Count: > 0 } ? matchSettings.ToArray() : null,
                Needs = needs,
                MatchId = NewMatchId(),
            };
            d.EnsureSlots(clampedMax);
            for (int i = 0; i < d.Slots.Length; i++)
            {
                if (i < clampedMax) d.Slots[i].ResetToOpenRoom(i);
                else d.Slots[i].Clear();
            }
            description = d;
            BindLink();
            state = NetSessionState.SessionStarted;
            SendEvent(JoinRequest(), NetIds.Host);
            // Set host slot 0 defaults matching ServerList::CreateGameServer S 0046aaa0
            var s0 = description.Slots[0];
            s0.Tribe = options.Tribe;
            s0.Team = 0;
            s0.Colour = 0;
            s0.PlayerIndex = 0;
            BroadcastGameInfo();
        }
    }

    /// <summary>
    /// Host: <c>NComm_Manager::SetSlotSetup</c> S 0040bcd0 (state <see cref="NetSessionState.SessionStarted"/>,
    /// <paramref name="slot"/> &lt; <see cref="SessionDescription.MaxPlayers"/>). Changing a human slot's kind kicks its
    /// occupant with <c>!SLOT TYPE CHANGED</c>. Runs the unique-colour swap loop (<c>FindSlotByColor</c> S 00413720). A team or a
    /// start position the room does not have is refused (<see cref="SeatValid"/>; the remake's, the original takes any).
    /// </summary>
    public bool SetSlotSetup(int slot, SlotKindNet kind, int tribe, sbyte team, sbyte colour, sbyte playerIndex)
    {
        lock (sync)
        {
            if (!IsHost || state != NetSessionState.SessionStarted) return false;
            if (slot < 0 || slot >= description.MaxPlayers || slot >= description.Slots.Length) return false;
            if (!SeatValid(team, playerIndex)) return false;

            var s = description.Slots[slot];
            if (s.Kind != kind)
            {
                if (s.Kind == SlotKindNet.Human && s.PlayerId != NetIds.None && s.PlayerId != NetIds.Host)
                {
                    SendEvent(new KickUserEvent("!SLOT TYPE CHANGED") { SenderSlot = 0 }, s.PlayerId);
                    link.Disconnect(s.PlayerId);
                }
                s.Clear();
                switch (kind)
                {
                    case SlotKindNet.Open:
                        s.ResetToOpenRoom(slot);
                        break;
                    case SlotKindNet.Ai:
                        s.SetupAi(tribe, 1, description.FindFreeColor(), 0xff, -1);
                        break;
                    case SlotKindNet.Closed:
                        s.SetupClosed();
                        break;
                    case SlotKindNet.Human:
                        break;
                }
            }

            if (colour != -1)
                ApplyUniqueColour(slot, colour);
            else
                s.Colour = -1;

            s.Tribe = tribe;
            s.Team = team;
            s.PlayerIndex = playerIndex < 0 ? (byte)0xff : (byte)playerIndex;

            RefreshSlotsLocked();
            BroadcastGameInfo();
            return true;
        }
    }

    /// <summary>
    /// Host: <c>NComm_Manager::SetSlotAiLevel</c> S 0040bf40 (state <see cref="NetSessionState.SessionStarted"/>). A level the
    /// host's check refuses (<see cref="NetSessionOptions.AcceptAiLevel"/>: one the set-ups do not offer) is refused; the remake's,
    /// the original takes any.
    /// </summary>
    public bool SetSlotAiLevel(int slot, sbyte aiLevel)
    {
        lock (sync)
        {
            if (!IsHost || state != NetSessionState.SessionStarted) return false;
            if (slot < 0 || slot >= description.MaxPlayers || slot >= description.Slots.Length) return false;
            if (options.AcceptAiLevel is { } accepts && !accepts(aiLevel)) return false;
            var s = description.Slots[slot];
            if (s.Kind != SlotKindNet.Ai || s.AiLevel == aiLevel) return false;
            s.AiLevel = aiLevel;
            RefreshSlotsLocked();
            BroadcastGameInfo();
            return true;
        }
    }

    /// <summary>
    /// Host: <c>NComm_Manager::SetGameSettings</c> S 0040bfd0. If any field differs, resets every human slot's
    /// <see cref="SessionSlot.ReadyState"/> to 0, then always calls <c>RefreshSlots</c> and <c>BroadcastGameInfo</c>. With another map
    /// comes what it needs (<paramref name="needs"/>).
    /// </summary>
    public bool SetGameSettings(
        string mapName,
        NetGuid mapGuid,
        sbyte maxPlayers,
        sbyte startResources,
        sbyte winCondition,
        sbyte fogOfWar,
        byte mapFileType = 0,
        bool fetchMapFromHost = false,
        sbyte rankedGame = 0,
        MatchSetup? setup = null,
        RoomNeeds? needs = null)
    {
        lock (sync)
        {
            if (!IsHost || state != NetSessionState.SessionStarted) return false;
            sbyte clampedMax = (sbyte)Math.Clamp((int)maxPlayers, 1, SessionDescription.MaxSlots);
            // a map of more players than the slots: the description grows (the new slots open in the refresh below)
            description.EnsureSlots(clampedMax);
            bool changed =
                description.MapName != mapName ||
                description.MapGuid != mapGuid ||
                description.MaxPlayers != clampedMax ||
                description.StartResources != startResources ||
                description.WinCondition != winCondition ||
                description.FogOfWar != fogOfWar ||
                description.MapFileType != mapFileType ||
                description.FetchMapFromHost != fetchMapFromHost ||
                description.RankedGame != rankedGame;

            if (changed)
            {
                description.MapName = mapName;
                description.MapGuid = mapGuid;
                description.MaxPlayers = clampedMax;
                description.StartResources = startResources;
                description.WinCondition = winCondition;
                description.FogOfWar = fogOfWar;
                description.MapFileType = mapFileType;
                description.FetchMapFromHost = fetchMapFromHost;
                description.RankedGame = rankedGame;
                if (setup is not null) description.Setup = setup;
                if (needs is not null) description.Needs = needs;
                ResetHumanReadyStates();
            }

            RefreshSlotsLocked();
            BroadcastGameInfo();
            return true;
        }
    }

    /// <summary>
    /// Host: <c>NComm_Manager::SetWager</c> S 0040c1b0. Clears all human ready states if the wager changed.
    /// </summary>
    public bool SetWager(uint wager)
    {
        lock (sync)
        {
            if (!IsHost || state != NetSessionState.SessionStarted) return false;
            if (description.Wager != wager)
            {
                description.Wager = wager;
                ResetHumanReadyStates();
            }
            RefreshSlotsLocked();
            BroadcastGameInfo();
            return true;
        }
    }

    /// <summary>
    /// Host: <c>NComm_Manager::SetGamePassword</c> S 0040c220. Computes MD5 (or 16 zero bytes for empty); does not reset
    /// player ready states.
    /// </summary>
    public bool SetGamePassword(string? password)
    {
        lock (sync)
        {
            if (!IsHost || state != NetSessionState.SessionStarted) return false;
            var digest = PasswordHash(password);
            if (!digest.AsSpan().SequenceEqual(description.PasswordMd5) || string.IsNullOrEmpty(password))
            {
                description.PasswordMd5 = digest;
                RefreshSlotsLocked();
                BroadcastGameInfo();
            }
            return true;
        }
    }

    /// <summary>
    /// Host: <c>NComm_Manager::SetGameIdAndBroadcast</c> S 0040c320 (called once the lobby acknowledges <c>168 AddGameServer</c>).
    /// </summary>
    public bool SetGameIdAndBroadcast(uint gameId)
    {
        lock (sync)
        {
            if (!IsHost || state < NetSessionState.SessionStarted) return false;
            description.GameId = gameId;
            BroadcastGameInfo();
            return true;
        }
    }

    /// <summary>
    /// <c>NComm_Manager::SetGameSeedIfState2</c> S 004082e0 (called when referee <c>RegisterGameResult 0xDB8</c> arrives).
    /// </summary>
    public bool SetGameSeedIfState2(uint gameSeed)
    {
        lock (sync)
        {
            if (state != NetSessionState.SessionStarted) return false;
            description.GameSeed = gameSeed;
            if (description.Setup is not null) description.Setup = description.Setup with { GameSeed = gameSeed };
            return true;
        }
    }

    /// <summary>
    /// Client (or host): <c>NComm_Manager::SendEventPlayerInformation</c> S 00408c70 (state <see cref="NetSessionState.SessionStarted"/>):
    /// sends <c>0x30002 EventPlayerInformation</c> to the host.
    /// </summary>
    public bool SendPlayerInformation(int tribe, sbyte team, sbyte colour, sbyte playerIndex)
    {
        lock (sync)
        {
            if (state != NetSessionState.SessionStarted) return false;
            SendEvent(new PlayerInformationEvent(options.Guid, tribe, team, colour, playerIndex), NetIds.Host);
            return true;
        }
    }

    /// <summary>
    /// Client or host: <c>NComm_Manager::SendPlayerReadyEvent</c> S 00408d80 (state <see cref="NetSessionState.SessionStarted"/>):
    /// sends <c>0x30011 NE_PlayerReady</c> to the host.
    /// </summary>
    public bool SendPlayerReady(bool ready)
    {
        lock (sync)
        {
            if (state != NetSessionState.SessionStarted) return false;
            SendEvent(new IntEvent(NetEventIds.PlayerReady, ready ? 1 : 0), NetIds.Host);
            return true;
        }
    }

    /// <summary>
    /// Host handler for <c>0x30002 NE_PlayerInformation</c> (S 0040e560; <c>docs/sim/match-setup-room.md</c> §3.5):
    /// applies the player's tribe, team, colour (via <see cref="ApplyUniqueColour"/>) and start position, resetting
    /// <see cref="SessionSlot.ReadyState"/> to 0 only when tribe, team or colour changed (not on start position change). A team or
    /// a start position the room does not have is refused whole (<see cref="SeatValid"/>; the remake's: the original takes any, and
    /// a start position past the map's players put the player on a seat the map lacks or, past the setup's eight, out of the match).
    /// </summary>
    void HandlePlayerInformation(PlayerInformationEvent e)
    {
        if (state != NetSessionState.SessionStarted) return;
        if (!SeatValid(e.Team, e.PlayerIndex == 0xff ? -1 : e.PlayerIndex)) return;
        if (leftPlayers.Contains(e.Guid)) return;
        int slot = description.FindSlotByGuid(e.Guid, connectedOnly: true);
        if (slot < 0) return;
        var s = description.Slots[slot];
        if (s.PlayerId != e.SenderId) return;
        // a room's save: the seat, tribe, colour and team are the save's player's, only the host swaps seats (§9)
        if (description.Save is not null) return;

        int newTribe = e.Tribe;
        sbyte newTeam = (sbyte)e.Team;
        sbyte newColour = (sbyte)e.Colour;
        byte newPlayerIndex = e.PlayerIndex < 0 ? (byte)0xff : (byte)e.PlayerIndex;

        bool readyReset = s.Tribe != newTribe || s.Team != newTeam || s.Colour != newColour;
        if (newColour != -1)
            ApplyUniqueColour(slot, newColour);
        else
            s.Colour = -1;

        s.Tribe = newTribe;
        s.Team = newTeam;
        s.PlayerIndex = newPlayerIndex;
        if (readyReset) s.ReadyState = 0;

        RefreshSlotsLocked();
        BroadcastGameInfo();
    }

    /// <summary>
    /// Host handler for <c>0x30011 NE_PlayerReady</c> (S 0040e560; <c>docs/sim/network-session.md</c> §3.6):
    /// sets readyState to 1 only when <c>Value != 0</c> and <see cref="SessionDescription.ArePlayerIndicesUnique"/> holds, else 0.
    /// </summary>
    void HandlePlayerReady(IntEvent e)
    {
        if (state != NetSessionState.SessionStarted) return;
        int slot = e.SenderSlot;
        if (slot < 0 || slot >= description.Slots.Length) return;
        var s = description.Slots[slot];
        if (s.Kind != SlotKindNet.Human || s.PlayerId != e.SenderId) return;

        s.ReadyState = (sbyte)(e.Value != 0 && description.ArePlayerIndicesUnique() ? 1 : 0);
        RefreshSlotsLocked();
        BroadcastGameInfo();
    }

    /// <summary>
    /// Host: sets a slot's values (docs/remake/multiplayer.md §2 "The slot's values"; any slot below the player count, a computer
    /// player's too), state <see cref="NetSessionState.SessionStarted"/>, and sends the description. A human slot whose values change
    /// is no longer ready. The values are kept by name (<see cref="SessionSlot.Ordered"/>), at most
    /// <see cref="SessionDescription.MaxSlotValues"/>. A computer seat's values that the host's check refuses
    /// (<see cref="NetSessionOptions.AcceptComputerValue"/>: an AI profile the set-ups do not offer) refuse the whole change.
    /// </summary>
    public bool SetSlotValues(int slot, IEnumerable<(string Name, string Value)> values)
    {
        lock (sync)
        {
            if (!IsHost || state != NetSessionState.SessionStarted) return false;
            if (slot < 0 || slot >= description.MaxPlayers || slot >= description.Slots.Length) return false;
            var ordered = SessionSlot.Ordered(values);
            if (ordered.Count > SessionDescription.MaxSlotValues) return false;
            if (description.Slots[slot].Kind == SlotKindNet.Ai && options.AcceptComputerValue is { } accepts && ordered.Any(v => !accepts(v.Name, v.Value)))
                return false;
            ApplySlotValues(description.Slots[slot], ordered);
            BroadcastGameInfo();
            return true;
        }
    }

    /// <summary>
    /// Client or host: a player's values of its own slot to the host (state <see cref="NetSessionState.SessionStarted"/>), which
    /// takes those <see cref="NetSessionOptions.AcceptSlotValue"/> accepts.
    /// </summary>
    public bool SendSlotValues(IEnumerable<(string Name, string Value)> values)
    {
        lock (sync)
        {
            if (state != NetSessionState.SessionStarted) return false;
            var ordered = SessionSlot.Ordered(values);
            if (ordered.Count > SessionDescription.MaxSlotValues) return false;
            SendEvent(new SlotValuesEvent(ordered), NetIds.Host);
            return true;
        }
    }

    // the host: a player's own values (its slot is the connection's, Admit); the values the host's check refuses are left out
    void HandleSlotValues(SlotValuesEvent e)
    {
        if (state != NetSessionState.SessionStarted || description.Save is not null) return;
        int slot = e.SenderSlot;
        if (slot < 0 || slot >= description.Slots.Length) return;
        var s = description.Slots[slot];
        if (s.Kind != SlotKindNet.Human || s.PlayerId != e.SenderId) return;
        var accepted = SessionSlot.Ordered(e.Values.Where(v => options.AcceptSlotValue?.Invoke(v.Name, v.Value) ?? true));
        ApplySlotValues(s, accepted);
        BroadcastGameInfo();
    }

    static void ApplySlotValues(SessionSlot s, IReadOnlyList<(string Name, string Value)> values)
    {
        if (s.Values.SequenceEqual(values)) return;
        s.Values = values;
        if (s.Kind == SlotKindNet.Human) s.ReadyState = 0;
    }

    /// <summary>
    /// Unique-colour assignment loop (<c>SetSlotSetup</c> S 0040bcd0 &amp; case <c>0x30002</c> S 0040e560;
    /// <c>docs/sim/match-setup-room.md</c> §3.5): advances past human slots and swaps with AI slots.
    /// </summary>
    void ApplyUniqueColour(int slotIndex, sbyte requested)
    {
        var slot = description.Slots[slotIndex];
        sbyte c = (sbyte)(((requested % 8) + 8) % 8);
        for (int tries = 0; tries < 8; tries++)
        {
            int holder = description.FindSlotByColor(c);
            if (holder < 0)
            {
                slot.Colour = c;
                return;
            }
            if (holder == slotIndex)
                return;
            if (description.Slots[holder].Kind == SlotKindNet.Ai)
            {
                description.Slots[holder].Colour = slot.Colour;
                slot.Colour = c;
                return;
            }
            c = (sbyte)((c + 1) % 8);
        }
    }

    /// <summary>
    /// <c>NComm_Manager::RefreshSlots</c> S 0040b5a0 (host): reopens cleared slots below <see cref="SessionDescription.MaxPlayers"/>
    /// and kicks/clears slots at or above <see cref="SessionDescription.MaxPlayers"/>.
    /// </summary>
    void RefreshSlotsLocked()
    {
        int limit = Math.Clamp((int)description.MaxPlayers, 0, description.Slots.Length);
        for (int i = 0; i < description.Slots.Length; i++)
        {
            var s = description.Slots[i];
            if (i < limit)
            {
                if (s.State == SlotState.Cleared) s.ResetToOpenRoom(i);
            }
            else
            {
                if (s.Kind == SlotKindNet.Human && s.PlayerId != NetIds.None && s.PlayerId != NetIds.Host)
                {
                    SendEvent(new KickUserEvent("!GAME FULL") { SenderSlot = 0 }, s.PlayerId);
                    link.Disconnect(s.PlayerId);
                }
                s.Clear();
            }
        }
    }

    /// <summary>
    /// A row's team and start position the room has: a team from -1 (drawn at the loading start,
    /// <c>AssignRandomPlayerIndicesAndTeams</c> S 00413930) to one below the room's seats (a team per player: the team button
    /// reaches one per filled seat, <c>OnCycleTeam</c> S 00453290, and no cap of six; the maintainer, 2026-12-21), a start position
    /// from -1 (drawn) to one below the room's player count (<c>OnCycleStartPosition</c> S 00453460).
    /// </summary>
    bool SeatValid(int team, int playerIndex) =>
        team >= -1 && team < description.MaxPlayers && playerIndex >= -1 && playerIndex < description.MaxPlayers;

    void ResetHumanReadyStates()
    {
        for (int i = 0; i < description.Slots.Length; i++)
            if (description.Slots[i].Kind == SlotKindNet.Human)
                description.Slots[i].ReadyState = 0;
    }
}
