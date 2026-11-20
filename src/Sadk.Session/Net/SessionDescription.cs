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
    public sbyte Tribe = -1;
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
        w.SByte(Tribe);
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
        Tribe = r.SByte(),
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
    /// The original's six session slots.
    /// </summary>
    public const int SlotCount = 6;

    public SessionSlot[] Slots = Enumerable.Range(0, SlotCount).Select(i => new SessionSlot { Colour = (sbyte)i, Team = (sbyte)i }).ToArray();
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
    /// <c>EventGameInformation::GetSlotPlayerIndex</c> S 00413290: the slot's player index when <c>slot</c> is below
    /// <see cref="MaxPlayers"/> and not -1, else -1. The original indexes before its array for other negative values; the
    /// remake answers -1 (§9 hardening).
    /// </summary>
    public int SlotPlayerIndex(int slot)
    {
        if (slot < 0 || slot >= MaxPlayers || slot >= SlotCount) return -1;
        var index = Slots[slot].PlayerIndex;
        return index == 0xff ? -1 : index;
    }

    /// <summary>
    /// <c>FindSlotByGuid(guid, true)</c> S 00413300: the slot owned by the GUID among those with a net id, else -1.
    /// </summary>
    public int FindSlotByGuid(NetGuid guid, bool connectedOnly = true)
    {
        for (int i = 0; i < SlotCount; i++)
            if (Slots[i].Owner == guid && guid.IsValid && (!connectedOnly || Slots[i].PlayerId != NetIds.None)) return i;
        return -1;
    }

    /// <summary>
    /// The slot whose occupant has the net id, else -1.
    /// </summary>
    public int FindSlotByNetId(uint netId)
    {
        if (netId == NetIds.None) return -1;
        for (int i = 0; i < SlotCount; i++)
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
        for (int i = 0; i < SlotCount; i++)
        {
            var s = Slots[i];
            if (s.Kind == SlotKindNet.Open && i < MaxPlayers) return false;
            if (s.Kind == SlotKindNet.Human && s.State == SlotState.Occupied && s.ReadyState != 2) return false;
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
    /// The original's payload (S 00413ae0): six slots, the name, the map GUID and name, the byte settings, the game id, the
    /// ranked flag, the seed, the wager, the settings CRC.
    /// </summary>
    internal void WriteOriginal(SimBinaryWriter w)
    {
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
        for (int i = 0; i < SlotCount; i++) d.Slots[i] = SessionSlot.Read(r);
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
    /// The remake's part as one block: the setup in its format version and the match settings.
    /// </summary>
    internal void WriteRemake(SimBinaryWriter w)
    {
        var block = new SimBinaryWriter();
        block.Bool(Setup is not null);
        if (Setup is not null)
        {
            block.Int32(MatchSetup.FormatVersion);
            Setup.Write(block);
        }
        var settings = MatchSettings ?? Array.Empty<(string, string)>();
        block.VarUInt((ulong)settings.Count);
        foreach (var (name, value) in settings)
        {
            block.String(name);
            block.String(value);
        }
        w.Block(block.Written);
    }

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
    }
}
