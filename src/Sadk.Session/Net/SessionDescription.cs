using Sadk.Engine.Simulation;

namespace Sadk.Session.Net;

/// <summary>
/// A session slot's state (<c>PlayerInfo +0x04</c>, network-session.md §2.4).
/// </summary>
public enum SlotState : byte
{
    Open = 0,
    Occupied = 1,
    /// <summary>The player dropped and may rejoin (<c>ResetToState(false)</c> S 00414d10).</summary>
    Dropped = 2,
    /// <summary>The player left the running match (<c>ResetToState(true)</c>, <c>HasLeftGame</c> S 00414f40).</summary>
    Left = 3,
    Closed = 4,
    /// <summary>Cleared, waiting for <c>RefreshSlots</c> (<c>Clear</c> S 004152a0).</summary>
    Cleared = 5,
}

/// <summary>
/// Who plays a session slot (<c>PlayerInfo +0x3b</c>).
/// </summary>
public enum SlotKindNet : sbyte
{
    Open = 0,
    Human = 1,
    Ai = 2,
    Closed = 3,
}

/// <summary>
/// One of the session's six slots: the original's <c>PlayerInfo</c> (0x4c bytes, vftable S 007d4ee0, network-session.md
/// §2.4), serialised by <c>PlayerInfo::Serialize</c> S 00415060 / read by S 00415130.
/// </summary>
public sealed class SessionSlot
{
    public SlotState State;
    /// <summary>The occupant's net id; <see cref="NetIds.None"/> for nobody (an AI slot too).</summary>
    public uint PlayerId = NetIds.None;
    public NetGuid Owner = NetGuid.Empty;
    public sbyte ConnectionType;
    public string Name = "";
    /// <summary>The player index (0xff: none).</summary>
    public byte PlayerIndex = 0xff;
    public SlotKindNet Kind;
    public sbyte AiLevel;

    /// <summary>
    /// The slot's nation: the id of a tribe entry of the registry (<c>RegistryEntry.Id</c>, the original's id or a mod tribe's
    /// hash), -1 none. The original's room keeps an index 0..2 into its table of three (<c>NComm_GetNationIdForTribe</c>
    /// S 004538b0); the remake keeps the nation itself, so a mod's tribe plays in a room and the setup takes it as it is.
    /// </summary>
    public int Tribe = -1;
    public sbyte Colour;
    public sbyte Team = -1;
    /// <summary>0 not ready, 1 ready, 2 loaded.</summary>
    public sbyte ReadyState;
    public ushort AvatarTribeGenderLevel = 0xffff;
    public uint AvatarColors = 0xffffffff;
    public uint AvatarId;
    /// <summary>The left notice was shown (+0x4b; not serialised).</summary>
    public bool LeftNoticeShown;

    /// <summary>
    /// The remake's: the slot's values by name (docs/remake/multiplayer.md §2 "The slot's values"; the per-slot settings of a match,
    /// mod-surface.md P18), ordered by name. The host sets any slot's (<see cref="NetSession.SetSlotValues"/>), a player its own
    /// (<see cref="NetSession.SendSlotValues"/>); they travel in the description's remake part, written only when a slot has one.
    /// A new list replaces the old one; the list itself is never changed.
    /// </summary>
    public IReadOnlyList<(string Name, string Value)> Values = Array.Empty<(string, string)>();

    /// <summary>
    /// <c>PlayerInfo::IsFilled</c> S 00414ed0 without the reconnect test: an AI or closed slot always, an open one never, a
    /// human one with a valid owner, occupied and with a net id.
    /// </summary>
    public bool IsFilled => Kind switch
    {
        SlotKindNet.Ai or SlotKindNet.Closed => true,
        SlotKindNet.Human => Owner.IsValid && State == SlotState.Occupied && PlayerId != NetIds.None,
        _ => false,
    };

    /// <summary>
    /// A human slot with a connected occupant (the slots <c>CanAdvanceTick</c> S 004088b0 waits for).
    /// </summary>
    public bool Connected => PlayerId != NetIds.None;

    /// <summary>
    /// <c>PlayerInfo::IsReady</c> S 00414f50: a human needs readyState 1 or 2 (and occupied, or dropped when
    /// <paramref name="allowDropped"/> is true), an AI or closed slot is always ready, an open slot never.
    /// </summary>
    public bool IsReady(bool allowDropped = false) => Kind switch
    {
        SlotKindNet.Ai or SlotKindNet.Closed => true,
        SlotKindNet.Human => Owner.IsValid
            && (State == SlotState.Occupied || (allowDropped && State == SlotState.Dropped))
            && PlayerId != NetIds.None
            && ReadyState is 1 or 2,
        _ => false,
    };

    /// <summary>
    /// <c>PlayerInfo::ResetToOpen</c> S 004153d0: open, nobody in it; the player index stays (the remake's slot keeps the
    /// index the host's setup gave it).
    /// </summary>
    public void ResetToOpen()
    {
        State = SlotState.Open;
        Kind = SlotKindNet.Open;
        PlayerId = NetIds.None;
        Owner = NetGuid.Empty;
        Name = "";
        ReadyState = 0;
        LeftNoticeShown = false;
    }

    /// <summary>
    /// <c>PlayerInfo::ResetToOpen(slot)</c> S 004153d0 for the pre-game room: open, name <c>!OPEN</c>, colour and team set
    /// to <paramref name="slotIndex"/>, start position unset (<c>0xff</c>).
    /// </summary>
    public void ResetToOpenRoom(int slotIndex)
    {
        ResetToOpen();
        Name = "!OPEN";
        Colour = (sbyte)slotIndex;
        Team = (sbyte)slotIndex;
        Tribe = -1;
        AiLevel = 0;
        PlayerIndex = 0xff;
        Values = Array.Empty<(string, string)>();
    }

    /// <summary>
    /// <c>PlayerInfo::SetupAi</c> S 00415300: occupied AI slot, readyState 2, name <c>!AI</c>.
    /// </summary>
    public void SetupAi(int tribe, sbyte aiLevel, sbyte colour, byte playerIndex = 0xff, sbyte team = -1)
    {
        State = SlotState.Occupied;
        Kind = SlotKindNet.Ai;
        PlayerId = NetIds.None;
        Owner = NetGuid.Empty;
        Name = "!AI";
        Tribe = tribe;
        AiLevel = aiLevel;
        Colour = colour;
        Team = team;
        PlayerIndex = playerIndex;
        ReadyState = 2;
        LeftNoticeShown = false;
    }

    /// <summary>
    /// <c>PlayerInfo::SetupClosed</c> S 00415370: closed slot, readyState 2, name <c>!CLOSED</c>.
    /// </summary>
    public void SetupClosed()
    {
        State = SlotState.Closed;
        Kind = SlotKindNet.Closed;
        PlayerId = NetIds.None;
        Owner = NetGuid.Empty;
        Name = "!CLOSED";
        Tribe = -1;
        AiLevel = 0;
        Colour = -1;
        Team = -1;
        PlayerIndex = 0xff;
        ReadyState = 2;
        LeftNoticeShown = false;
        Values = Array.Empty<(string, string)>();
    }

    /// <summary>
    /// <c>PlayerInfo::Clear</c> S 004152a0: state <see cref="SlotState.Cleared"/> (5), kind closed, not part of the map.
    /// </summary>
    public void Clear()
    {
        State = SlotState.Cleared;
        Kind = SlotKindNet.Closed;
        PlayerId = NetIds.None;
        Owner = NetGuid.Empty;
        Name = "";
        Tribe = -1;
        AiLevel = 0;
        Colour = -1;
        Team = -1;
        PlayerIndex = 0xff;
        ReadyState = 0;
        LeftNoticeShown = false;
        Values = Array.Empty<(string, string)>();
    }

    /// <summary>
    /// Values in the order the wire and the description keep them: by name (ordinal), a name once (its last value), empty
    /// names left out.
    /// </summary>
    public static IReadOnlyList<(string Name, string Value)> Ordered(IEnumerable<(string Name, string Value)> values)
    {
        var byName = new SortedDictionary<string, string>(StringComparer.Ordinal);
        foreach (var (name, value) in values)
            if (!string.IsNullOrEmpty(name)) byName[name] = value ?? "";
        return byName.Select(p => (p.Key, p.Value)).ToArray();
    }

    public SessionSlot Copy() => (SessionSlot)MemberwiseClone();

    internal void Write(SimBinaryWriter w)
    {
        w.Byte((byte)State);
        w.UInt32(PlayerId);
        NetWire.Guid(w, Owner);
        w.SByte(ConnectionType);
        NetWire.String(w, Name);
        w.Byte(PlayerIndex);
        w.SByte((sbyte)Kind);
        w.SByte(AiLevel);
        w.Int32(Tribe);
        w.SByte(Colour);
        w.SByte(Team);
        w.SByte(ReadyState);
        w.UInt16(AvatarTribeGenderLevel);
        w.UInt32(AvatarColors);
        w.UInt32(AvatarId);
    }

    internal static SessionSlot Read(SimBinaryReader r) => new()
    {
        State = (SlotState)r.Byte(),
        PlayerId = r.UInt32(),
        Owner = NetWire.Guid(r),
        ConnectionType = r.SByte(),
        Name = NetWire.String(r),
        PlayerIndex = r.Byte(),
        Kind = (SlotKindNet)r.SByte(),
        AiLevel = r.SByte(),
        Tribe = r.Int32(),
        Colour = r.SByte(),
        Team = r.SByte(),
        ReadyState = r.SByte(),
        AvatarTribeGenderLevel = r.UInt16(),
        AvatarColors = r.UInt32(),
        AvatarId = r.UInt32(),
    };
}

/// <summary>
/// The session description the host owns and replicates whole on every change (the original's
/// <c>EventGameInformation</c>, 0x24f bytes, network-session.md §2.5; <c>Serialize</c> S 00413ae0, reader S 00413e00,
/// <c>AssignGameData</c> S 00414290): the six slots and the match settings. The remake adds what its matches need beside
/// the original's fields (<see cref="Setup"/>, <see cref="MatchSettings"/>): the host's match setup (the map with its
/// content hash, the player slots, the seeds) and the match settings, both fixed for the match and taken from the host.
/// </summary>
public sealed class SessionDescription
{
    /// <summary>
    /// The original's six session slots: what a description has unless its setup or its room needs more.
    /// </summary>
    public const int DefaultSlotCount = 6;

    /// <summary>
    /// The most slots a description has: a setup's player slots (<see cref="MatchSetup.SlotCount"/>). The original's session has six;
    /// the remake's takes its count from the setup or the room's player count, so a map of seven or eight players plays online.
    /// </summary>
    public static int MaxSlots => MatchSetup.SlotCount;

    /// <summary>
    /// The slots (<see cref="DefaultSlotCount"/> or more, at most <see cref="MaxSlots"/>): their count travels with the description.
    /// </summary>
    public SessionSlot[] Slots = NewSlots(0, DefaultSlotCount);

    static SessionSlot[] NewSlots(int from, int count) =>
        Enumerable.Range(from, count).Select(i => new SessionSlot { Colour = (sbyte)i, Team = (sbyte)i }).ToArray();

    /// <summary>
    /// Grows the slots to <paramref name="count"/> (at most <see cref="MaxSlots"/>): the new ones cleared, waiting for the room's
    /// refresh (<see cref="SessionSlot.Clear"/>). Never shrinks.
    /// </summary>
    public void EnsureSlots(int count)
    {
        count = Math.Min(count, MaxSlots);
        if (count <= Slots.Length) return;
        var added = NewSlots(Slots.Length, count - Slots.Length);
        foreach (var s in added) s.Clear();
        Slots = [.. Slots, .. added];
    }
    public string GameName = "";
    public NetGuid MapGuid = NetGuid.Empty;
    public string MapName = "";
    public sbyte MaxPlayers = 1;
    public sbyte WinCondition;
    public sbyte StartResources;
    public sbyte FogOfWar;
    public bool FetchMapFromHost;
    public byte MapFileType;
    public uint GameId;
    public sbyte RankedGame;
    /// <summary>Seeds the chests of a network match (<c>SetGameSeedIfState2</c> S 004082e0); the setup's <see cref="MatchSetup.GameSeed"/>.</summary>
    public uint GameSeed;
    public uint Wager;
    public uint SettingsCrc;
    /// <summary>The password's MD5 (+0x23b): not serialised, the host's own (§3.5).</summary>
    public byte[] PasswordMd5 = new byte[16];

    /// <summary>
    /// The remake's part: the host's match setup (slot kinds as the host sees them).
    /// </summary>
    public MatchSetup? Setup;

    /// <summary>
    /// The remake's part: the match settings' values from the host (<see cref="World.MatchSettings"/>).
    /// </summary>
    public IReadOnlyList<(string Name, string Value)>? MatchSettings;

    /// <summary>
    /// The remake's part: what the room needs of a player, its map and its mods (docs/remake/map-editor.md §6.3); null when the host does
    /// not say (a headless host without a room, an earlier build).
    /// </summary>
    public RoomNeeds? Needs;

    /// <summary>
    /// The remake's part: the save the room starts from instead of a map (docs/remake/multiplayer.md §9), null for a map.
    /// </summary>
    public RoomSave? Save;

    /// <summary>
    /// The remake's part: the network match's autosave interval in seconds of game time from the host's setting, 0 for none
    /// (docs/remake/multiplayer.md §9).
    /// </summary>
    public int AutosaveSeconds;

    /// <summary>
    /// The remake's part: the identity of this network match (docs/remake/multiplayer.md §5 "The way back"), drawn by the host that
    /// opens the session (<see cref="NetSession.Host"/>, <see cref="NetSession.HostRoom"/>) and kept by every peer for the session's
    /// life: a host change, a resync and a save loaded into the running match keep it, a room opened anew (one that starts from a
    /// save included) draws its own. A player's way back to a host and a new host's tries name it (<see cref="IRejoinLink.Match"/>,
    /// <see cref="IHostLink.Match"/>), so only a host of this match answers them. The referee's seed cannot be it: a LAN match has
    /// none (0), and the lobby's is drawn again for a match continued from a save. Empty before the host's description came.
    /// </summary>
    public NetGuid MatchId = NetGuid.Empty;

    /// <summary>
    /// <c>EventGameInformation::GetSlotPlayerIndex</c> S 00413290: the slot's player index when <c>slot</c> is below
    /// <see cref="MaxPlayers"/> and not -1, else -1. The original indexes before its array for other negative values; the
    /// remake answers -1 (§9 hardening).
    /// </summary>
    public int SlotPlayerIndex(int slot)
    {
        if (slot < 0 || slot >= MaxPlayers || slot >= Slots.Length) return -1;
        var index = Slots[slot].PlayerIndex;
        return index == 0xff ? -1 : index;
    }

    /// <summary>
    /// <c>FindSlotByGuid(guid, true)</c> S 00413300: the slot owned by the GUID among those with a net id, else -1.
    /// </summary>
    public int FindSlotByGuid(NetGuid guid, bool connectedOnly = true)
    {
        for (int i = 0; i < Slots.Length; i++)
            if (Slots[i].Owner == guid && guid.IsValid && (!connectedOnly || Slots[i].PlayerId != NetIds.None)) return i;
        return -1;
    }

    /// <summary>
    /// The slot whose occupant has the net id, else -1.
    /// </summary>
    public int FindSlotByNetId(uint netId)
    {
        if (netId == NetIds.None) return -1;
        for (int i = 0; i < Slots.Length; i++)
            if (Slots[i].PlayerId == netId) return i;
        return -1;
    }

    /// <summary>
    /// <c>CountConnectedHumans</c> S 004133c0: human slots with an occupant (the checksums expected per net tick).
    /// </summary>
    public int CountConnectedHumans() => Slots.Count(s => s.Kind == SlotKindNet.Human && s.State == SlotState.Occupied && s.Connected);

    /// <summary>
    /// <c>AreAllSlotsLoaded</c> S 00413500: every human slot loaded (ready state 2), AI and closed slots pass, an open slot
    /// blocks.
    /// </summary>
    public bool AreAllSlotsLoaded()
    {
        for (int i = 0; i < Slots.Length; i++)
        {
            var s = Slots[i];
            if (s.Kind == SlotKindNet.Open && i < MaxPlayers) return false;
            if (s.Kind == SlotKindNet.Human && s.State == SlotState.Occupied && s.ReadyState != 2) return false;
        }
        return true;
    }

    /// <summary>
    /// <c>AreAllSlotsReady</c> S 00413400: every slot below <see cref="MaxPlayers"/> is <see cref="SessionSlot.IsReady"/>
    /// and at least one of them is human.
    /// </summary>
    public bool AreAllSlotsReady()
    {
        bool anyHuman = false;
        int limit = Math.Clamp((int)MaxPlayers, 0, Slots.Length);
        for (int i = 0; i < limit; i++)
        {
            var s = Slots[i];
            // a room's save: an open human slot is a human of the save who becomes a computer player (docs/remake/multiplayer.md §9)
            if (Save is not null && s.Kind == SlotKindNet.Open) continue;
            if (!s.IsReady(allowDropped: false)) return false;
            if (s.Kind == SlotKindNet.Human) anyHuman = true;
        }
        return anyHuman;
    }

    /// <summary>
    /// <c>ArePlayerIndicesUnique</c> S 00413540: no two human/AI slots share an assigned start position (<c>!= 0xff</c>).
    /// </summary>
    public bool ArePlayerIndicesUnique()
    {
        var seen = new HashSet<byte>();
        for (int i = 0; i < Slots.Length; i++)
        {
            var s = Slots[i];
            if (s.Kind is not (SlotKindNet.Human or SlotKindNet.Ai)) continue;
            if (s.PlayerIndex == 0xff) continue;
            if (!seen.Add(s.PlayerIndex)) return false;
        }
        return true;
    }

    /// <summary>
    /// <c>AreColorsUnique</c> S 004135c0: no two human/AI slots share a colour (<c>!= -1</c>).
    /// </summary>
    public bool AreColorsUnique()
    {
        var seen = new HashSet<sbyte>();
        for (int i = 0; i < Slots.Length; i++)
        {
            var s = Slots[i];
            if (s.Kind is not (SlotKindNet.Human or SlotKindNet.Ai)) continue;
            if (s.Colour < 0) continue;
            if (!seen.Add(s.Colour)) return false;
        }
        return true;
    }

    /// <summary>
    /// <c>FindFreeColor</c> S 00413670: lowest colour in <c>0..7</c> that none of the six slots stores, or <c>0</c>.
    /// </summary>
    public sbyte FindFreeColor()
    {
        for (sbyte c = 0; c < 8; c++)
        {
            bool used = false;
            for (int i = 0; i < Slots.Length; i++)
                if (Slots[i].Colour == c) { used = true; break; }
            if (!used) return c;
        }
        return 0;
    }

    /// <summary>
    /// <c>FindSlotByColor</c> S 00413720: first human or AI slot holding <paramref name="colour"/>, else <c>-1</c>.
    /// </summary>
    public int FindSlotByColor(sbyte colour)
    {
        for (int i = 0; i < Slots.Length; i++)
            if (Slots[i].Kind is SlotKindNet.Human or SlotKindNet.Ai && Slots[i].Colour == colour)
                return i;
        return -1;
    }

    /// <summary>
    /// <c>GetFreePlayerIndices</c> S 004137f0: start positions in <c>0..MaxPlayers-1</c> not held by any human or AI slot.
    /// </summary>
    public List<byte> GetFreePlayerIndices()
    {
        int limit = Math.Clamp((int)MaxPlayers, 0, Slots.Length);
        var used = new HashSet<byte>();
        for (int i = 0; i < Slots.Length; i++)
            if (Slots[i].Kind is SlotKindNet.Human or SlotKindNet.Ai && Slots[i].PlayerIndex != 0xff)
                used.Add(Slots[i].PlayerIndex);
        var free = new List<byte>(limit);
        for (byte idx = 0; idx < limit; idx++)
            if (!used.Contains(idx)) free.Add(idx);
        return free;
    }

    /// <summary>
    /// <c>CountParties</c> S 00414b50: over the six slots in state <see cref="SlotState.Occupied"/> (humans and AIs),
    /// the number of distinct team values, with every <c>Team == -1</c> slot counting as its own party.
    /// </summary>
    public int CountParties()
    {
        var teams = new HashSet<sbyte>();
        int parties = 0;
        for (int i = 0; i < Slots.Length; i++)
        {
            var s = Slots[i];
            if (s.State != SlotState.Occupied || s.Kind is not (SlotKindNet.Human or SlotKindNet.Ai)) continue;
            if (s.Team < 0) parties++;
            else if (teams.Add(s.Team)) parties++;
        }
        return parties;
    }

    /// <summary>
    /// <c>AssignRandomPlayerIndicesAndTeams</c> S 00413930: called on the host before broadcasting <c>StartLoading</c>. Walks
    /// the slots below the player count in slot order, whatever their kind: a slot without a start position (<c>0xff</c>)
    /// takes a random one of the free positions as <see cref="GetFreePlayerIndices"/> gives them at that slot (only humans
    /// and AIs hold a position, so an open or closed slot may take one that another slot takes as well), then a slot with
    /// team -1 takes a random team in <c>0..MaxPlayers-1</c>. No free position left: false, the remaining slots stay as they
    /// are. The original draws from the C runtime generator seeded with the time (<c>srand(time(0))</c>); the remake from
    /// <paramref name="rng"/> (any generator: the host draws once and the session carries the result).
    /// </summary>
    public bool AssignRandomPlayerIndicesAndTeams(Random? rng = null)
    {
        rng ??= Random.Shared;
        for (int i = 0; i < MaxPlayers && i < Slots.Length; i++)
        {
            var s = Slots[i];
            if (s.PlayerIndex == 0xff)
            {
                var free = GetFreePlayerIndices();
                if (free.Count < 1) return false;
                s.PlayerIndex = free[rng.Next(free.Count)];
            }
            if (s.Team == -1) s.Team = (sbyte)rng.Next(MaxPlayers);
        }
        return true;
    }

    /// <summary>
    /// <c>UpdateSettingsCrc</c> S 00414720: a CRC-32 over the name, the map name and the settings, each value sign-extended to
    /// 32 bits; slots and password do not enter. No receiver checks it (§2.5). [TODO] S 00414720: the original's
    /// <c>CRCStream</c> section name and its string rule (the first four bytes of the string object, S 0057d3d0) are not
    /// reproduced, so the value is the remake's own.
    /// </summary>
    public void UpdateSettingsCrc()
    {
        var w = new ChecksumWriter();
        w.String(GameName);
        w.String(MapName);
        foreach (int v in new int[] { MaxPlayers, WinCondition, StartResources, FogOfWar, FetchMapFromHost ? 1 : 0, MapFileType, (int)GameId, RankedGame, (int)GameSeed, (int)Wager })
            w.Int32(v);
        SettingsCrc = w.Value;
    }

    /// <summary>
    /// A deep copy (<c>AssignGameData</c> S 00414290 copies everything but the event header, the password digest included).
    /// </summary>
    public SessionDescription Copy()
    {
        var c = (SessionDescription)MemberwiseClone();
        c.Slots = Slots.Select(s => s.Copy()).ToArray();
        c.PasswordMd5 = (byte[])PasswordMd5.Clone();
        return c;
    }

    /// <summary>
    /// The original's payload (S 00413ae0): the slots (the remake's: their count first, the original has six), the name, the map
    /// GUID and name, the byte settings, the game id, the ranked flag, the seed, the wager, the settings CRC.
    /// </summary>
    internal void WriteOriginal(SimBinaryWriter w)
    {
        w.Byte((byte)Slots.Length);
        foreach (var s in Slots) s.Write(w);
        NetWire.String(w, GameName);
        NetWire.Guid(w, MapGuid);
        NetWire.String(w, MapName);
        w.SByte(MaxPlayers);
        w.SByte(WinCondition);
        w.SByte(StartResources);
        w.SByte(FogOfWar);
        w.Bool(FetchMapFromHost);
        w.Byte(MapFileType);
        w.UInt32(GameId);
        w.SByte(RankedGame);
        w.UInt32(GameSeed);
        w.UInt32(Wager);
        w.UInt32(SettingsCrc);
    }

    internal static SessionDescription ReadOriginal(SimBinaryReader r)
    {
        var d = new SessionDescription();
        int count = r.Byte();
        if (count < 1 || count > MaxSlots) throw r.Fail($"a description of {count} slots (at most {MaxSlots})");
        d.Slots = new SessionSlot[count];
        for (int i = 0; i < count; i++) d.Slots[i] = SessionSlot.Read(r);
        d.GameName = NetWire.String(r);
        d.MapGuid = NetWire.Guid(r);
        d.MapName = NetWire.String(r);
        d.MaxPlayers = r.SByte();
        d.WinCondition = r.SByte();
        d.StartResources = r.SByte();
        d.FogOfWar = r.SByte();
        d.FetchMapFromHost = r.Byte() != 0;
        d.MapFileType = r.Byte();
        d.GameId = r.UInt32();
        d.RankedGame = r.SByte();
        d.GameSeed = r.UInt32();
        d.Wager = r.UInt32();
        d.SettingsCrc = r.UInt32();
        return d;
    }

    /// <summary>
    /// The remake's part as one block: the setup in its format version, the match settings, what the room needs, the room's save,
    /// the autosave interval, the match's identity (<see cref="MatchId"/>), then the slots' values when a slot has one.
    /// </summary>
    internal void WriteRemake(SimBinaryWriter w)
    {
        var block = new SimBinaryWriter();
        block.Bool(Setup is not null);
        if (Setup is not null)
        {
            block.Int32(Setup.Form);
            Setup.Write(block);
        }
        var settings = MatchSettings ?? Array.Empty<(string, string)>();
        block.VarUInt((ulong)settings.Count);
        foreach (var (name, value) in settings)
        {
            block.String(name);
            block.String(value);
        }
        block.String(Needs?.ToText() ?? "");
        block.Bool(Save is not null);
        Save?.Write(block);
        block.VarInt(AutosaveSeconds);
        NetWire.Guid(block, MatchId);
        if (HasSlotValues)
        {
            block.VarUInt((ulong)Slots.Length);
            foreach (var slot in Slots)
            {
                block.VarUInt((ulong)slot.Values.Count);
                foreach (var (name, value) in slot.Values)
                {
                    block.String(name);
                    block.String(value);
                }
            }
        }
        w.Block(block.Written);
    }

    /// <summary>
    /// A slot has values (<see cref="SessionSlot.Values"/>): the description travels with the remake's part.
    /// </summary>
    public bool HasSlotValues => Slots.Any(s => s.Values.Count > 0);

    /// <summary>
    /// The most values one slot carries on the wire.
    /// </summary>
    public const int MaxSlotValues = 64;

    internal void ReadRemake(SimBinaryReader r)
    {
        var block = r.Block();
        if (block.Bool())
        {
            int version = block.Int32();
            Setup = MatchSetup.Read(block, version);
        }
        int count = block.Count(2);
        var settings = new List<(string, string)>(count);
        for (int i = 0; i < count; i++) settings.Add((block.String() ?? "", block.String() ?? ""));
        MatchSettings = settings;
        Needs = RoomNeeds.Parse(block.String(), MapName);
        Save = block.Bool() ? RoomSave.Read(block) : null;
        AutosaveSeconds = (int)Math.Clamp(block.VarInt(), 0, int.MaxValue);
        MatchId = NetWire.Guid(block);
        // the slots' values, only when a slot has one
        if (block.AtEnd) return;
        int slots = block.Count(1);
        if (slots != Slots.Length) throw block.Fail($"values for {slots} slots in a description of {Slots.Length}");
        foreach (var slot in Slots)
        {
            int many = block.Count(2);
            if (many > MaxSlotValues) throw block.Fail($"{many} values in one slot (at most {MaxSlotValues})");
            var values = new (string, string)[many];
            for (int i = 0; i < many; i++) values[i] = (block.String() ?? "", block.String() ?? "");
            slot.Values = SessionSlot.Ordered(values);
        }
    }
}
