using System.Security.Cryptography;
using Sadk.Engine.Simulation;

namespace Sadk.Session.Net;

/// <summary>
/// A player of the save a room starts from (<see cref="RoomSave"/>): its index in the save's player table, whether a human played
/// it, the name the save gives it (the human who had it when that match started), and its room tribe, colour and team as the room
/// shows them.
/// </summary>
public sealed record RoomSavePlayer(int Index, bool Human, string Name, sbyte Tribe, sbyte Colour, sbyte Team);

/// <summary>
/// The save a room starts from instead of a map (docs/remake/multiplayer.md §9): its name, the tick it was written after, the
/// SHA-256 of its plaintext (hex) and the plaintext's length, and its active players. The host's file goes to every player at the
/// loading start; a player's own file of the same name is not used.
/// </summary>
public sealed record RoomSave(string Name, int Tick, string Hash, int Length, IReadOnlyList<RoomSavePlayer> Players)
{
    /// <summary>
    /// The player indices the save's humans had, ascending.
    /// </summary>
    public IEnumerable<int> HumanIndices => Players.Where(p => p.Human).Select(p => p.Index).OrderBy(i => i);

    /// <summary>
    /// The SHA-256 of a plaintext as <see cref="Hash"/> writes it.
    /// </summary>
    public static string HashOf(ReadOnlySpan<byte> plain) => Convert.ToHexString(SHA256.HashData(plain));

    /// <summary>
    /// The room's record of a save's plaintext: its setup's active players (<see cref="SaveGame.SavedSetup"/>), with the room tribe of
    /// each nation (<paramref name="roomTribe"/>, -1 when the room has none for it).
    /// </summary>
    public static RoomSave Of(string name, byte[] plain, MatchSetup setup, int tick, Func<int, sbyte> roomTribe)
    {
        var players = new List<RoomSavePlayer>();
        for (int i = 0; i < setup.Slots.Count; i++)
        {
            var s = setup.Slots[i];
            if (s.Kind == SlotKind.Closed) continue;
            players.Add(new RoomSavePlayer(i, s.Kind.Shared() == SlotKind.LocalHuman, s.Name, roomTribe(s.Tribe), (sbyte)s.Colour, (sbyte)s.Team));
        }
        return new RoomSave(name, tick, HashOf(plain), plain.Length, players);
    }

    internal void Write(SimBinaryWriter w)
    {
        w.String(Name);
        w.Int32(Tick);
        w.String(Hash);
        w.Int32(Length);
        w.VarUInt((ulong)Players.Count);
        foreach (var p in Players)
        {
            w.VarInt(p.Index);
            w.Bool(p.Human);
            w.String(p.Name);
            w.Byte((byte)p.Tribe);
            w.Byte((byte)p.Colour);
            w.Byte((byte)p.Team);
        }
    }

    internal static RoomSave Read(SimBinaryReader r)
    {
        string name = r.String() ?? "";
        int tick = r.Int32();
        string hash = r.String() ?? "";
        int length = r.Int32();
        int count = r.Count(1);
        if (count > MatchSetup.SlotCount) throw new InvalidDataException($"a room save of {count} players");
        var players = new RoomSavePlayer[count];
        for (int i = 0; i < count; i++)
            players[i] = new RoomSavePlayer((int)r.VarInt(), r.Bool(), r.String() ?? "", (sbyte)r.Byte(), (sbyte)r.Byte(), (sbyte)r.Byte());
        return new RoomSave(name, tick, hash, length, players);
    }
}

/// <summary>
/// A match started from a save in the room, and the autosave every machine of a network match writes (docs/remake/multiplayer.md
/// §9; the maintainer's mpsave mod for the original, sadk-resurrected <c>docs/multiplayer-save.md</c>). The original's room has no
/// such choice (<c>SetupGameDialog::SetupSession</c> S 004562d0 always writes map type 0): a remake addition.
/// <list type="bullet">
/// <item><description>The host picks a save (<see cref="SetRoomSave"/>): the room's human slots become the save's humans, one slot each
/// (<see cref="SessionDescription.MaxPlayers"/> their count); the save's computer players come with its world and take no slot.</description></item>
/// <item><description>Who plays which player (<see cref="AssignSaveSeats"/>): the mpsave mod's <c>AssignByName</c>, with the host's
/// swaps (<see cref="SetSaveSeat"/>) kept first.</description></item>
/// <item><description>A human of the save nobody takes becomes a computer player (<see cref="SaveSeats"/>).</description></item>
/// <item><description>At the loading start the host's file goes to every player on the file channel, packed with Brotli as a
/// resync's world (§5); each machine loads it with its own seats and the match starts from the save's tick at net tick 0.</description></item>
/// </list>
/// </summary>
public sealed partial class NetSession
{
    // the first byte of the room's save on the file channel (a resync's is 0x52, assetshare's 0x41..0x45)
    const byte StartSaveFrame = 0x53;

    // ---- a save loaded into the running match ----

    // the host's save that waits to be loaded at the held boundary; how many loads took a resync's round
    byte[]? matchLoad;
    int matchLoads;

    /// <summary>
    /// The host loads a save into the running match (docs/remake/multiplayer.md §9): every player is held at the next net tick boundary
    /// as for a resync (§5); there the host's driver loads the save into its own world (<see cref="MatchLoadWanted"/>) and gives the
    /// loaded world to <see cref="ProvideMatchLoad"/>, which sends it to every player as a resync's world; the players load it between
    /// the same two net ticks (<see cref="ResyncWanted"/>) and the lockstep goes on from the save's tick. Only a save of this match's
    /// map whose humans are this match's humans (by player index) is taken: each machine loads it with its own seats. False, and
    /// nothing held, when this peer is not the host of a running match, the save does not fit, or a resync, a reconnect or another
    /// load is under way. A load is not one of the resyncs <see cref="NetSessionOptions.Resyncs"/> counts.
    /// </summary>
    /// <param name="save">the save file's bytes (plain, <see cref="SaveGame.ReadPlain"/>)</param>
    /// <param name="running">the setup the host's running world was built on (<c>World.Setup</c>): a room's match has its setup from
    /// <see cref="BuildRoomSetup"/>, not from the description, so the caller names it</param>
    public bool LoadIntoMatch(byte[] save, MatchSetup running)
    {
        var (setup, _) = SaveGame.ReadStartOf(save);
        lock (sync)
        {
            if (!IsHost || state != NetSessionState.GameRunning || matchLoad is not null || resyncHold || resyncing.Count > 0
                || reconnectState != ReconnectState.None)
                return false;
            if (setup?.Map is not { } map || map.ContentHash != running.Map?.ContentHash) return false;
            static IEnumerable<int> Humans(MatchSetup s) =>
                s.Slots.Select((slot, i) => (slot.Kind, i)).Where(x => x.Kind is SlotKind.LocalHuman or SlotKind.RemoteHuman).Select(x => x.i);
            if (!Humans(setup).SequenceEqual(Humans(running))) return false;
            int round = ++resyncRounds;
            matchLoads++;
            for (int slot = 0; slot < description.Slots.Length; slot++)
            {
                uint id = description.Slots[slot].PlayerId;
                if (id == NetIds.None || id == NetIds.Host) continue;
                resyncing[id] = new ResyncPeer(round, id, slot);
                SendEvent(new IntEvent(NetEventIds.ResyncHold, round), id);
            }
            matchLoad = save;
            resyncHold = true;
            resyncHeldAt = null;
            Notice(SessionNoticeKind.ResyncStarted, $"the host loads a save into the match (round {round}): the match waits while every player loads it",
                message: SessionMessage.SyncStatus(ResyncHangKey));
            return true;
        }
    }

    /// <summary>
    /// The host's save to load into the running match (<see cref="LoadIntoMatch"/>) and the net tick boundary the match holds at, once
    /// every player is held: the host's driver loads the save with its own seats, drives the loaded world from there
    /// (<see cref="SimHost.Resume"/> with the boundary's net tick and the loaded tick), and gives the loaded world as a save to
    /// <see cref="ProvideMatchLoad"/>. Null while none waits.
    /// </summary>
    public (NetTickState At, byte[] Save)? MatchLoadWanted
    {
        get
        {
            lock (sync)
                return matchLoad is { } save && resyncHold && resyncHeldAt is { } at && resyncing.Values.All(p => p.Ready) ? (at, save) : null;
        }
    }

    /// <summary>
    /// The host's world loaded from the save at the held boundary <paramref name="at"/> (<see cref="MatchLoadWanted"/>), standing at
    /// <paramref name="loadedTick"/>, as a save: it goes to every player as a resync's world with the host's net tick, and the match goes
    /// on once each has it.
    /// </summary>
    public void ProvideMatchLoad(NetTickState at, int loadedTick, byte[] loadedWorld)
    {
        lock (sync)
        {
            if (matchLoad is null || !resyncHold || resyncHeldAt != at) return;
            matchLoad = null;
            // what parted belonged to the world before the load
            parted.Clear();
            SendResync(at, loadedTick, loadedWorld);
            Notice(SessionNoticeKind.ResyncDone, $"the host loaded the save: the match goes on from tick {loadedTick} at net tick {at.NetTick}");
        }
    }

    /// <summary>
    /// The computer level a human of a save nobody takes plays at: the room's default for a slot made a computer
    /// (<c>NComm_Manager::SetSlotSetup</c> S 0040bcd0 → <c>PlayerInfo::SetupAi</c> with level 1).
    /// </summary>
    public const int FormerHumanLevel = 1;

    // the room's save (the host's from its file, a player's as it came) and the host's seat choices by player GUID
    byte[]? startSave;
    readonly Dictionary<NetGuid, byte> pinnedSeats = new();

    /// <summary>
    /// The plaintext of the save the match starts from (<see cref="SessionDescription.Save"/>), once this machine has it; null for a
    /// match from a map.
    /// </summary>
    public byte[]? StartSave
    {
        get { lock (sync) return description.Save is null ? null : startSave; }
    }

    /// <summary>
    /// The interval of the network match's autosave in seconds of game time, from the host's setting (0: none). Every machine turns
    /// it into ticks with its own tick interval, the same data on every machine (<see cref="SimHost.SaveEvery"/>).
    /// </summary>
    public int AutosaveSeconds
    {
        get { lock (sync) return description.AutosaveSeconds; }
    }

    /// <summary>
    /// Host: the network match's autosave interval in seconds of game time (the host's setting; 0: none), carried with the room's
    /// description so every machine saves after the same ticks.
    /// </summary>
    public bool SetAutosaveSeconds(int seconds)
    {
        lock (sync)
        {
            if (!IsHost || state != NetSessionState.SessionStarted) return false;
            seconds = Math.Max(0, seconds);
            if (description.AutosaveSeconds == seconds) return true;
            description.AutosaveSeconds = seconds;
            BroadcastGameInfo();
            return true;
        }
    }

    /// <summary>
    /// Host: the room starts from this save (<paramref name="plain"/>, its plaintext): the room's slots become one human slot per
    /// human of the save, the host first, then the players already in the room in their slot order, then open ones; a player past
    /// them is turned away as by a smaller map (<c>!GAME FULL</c>). AI and closed slots go: the save's computer players come with its
    /// world. Then who plays which player (<see cref="AssignSaveSeats"/>). The map, its GUID and what it needs are the caller's
    /// (<see cref="SetGameSettings"/>, the save's map). Refused for a save without a human or with more players than the room has
    /// slots.
    /// </summary>
    public bool SetRoomSave(RoomSave save, byte[] plain)
    {
        lock (sync)
        {
            if (!IsHost || state != NetSessionState.SessionStarted) return false;
            int humans = save.Players.Count(p => p.Human);
            if (humans == 0 || humans > SessionDescription.SlotCount || save.Players.Count > MatchSetup.SlotCount) return false;
            if (save.Hash != RoomSave.HashOf(plain)) return false;
            var slots = description.Slots;
            var occupied = slots.Where(s => s.Kind == SlotKindNet.Human && s.State == SlotState.Occupied).ToList();
            int own = description.FindSlotByGuid(options.Guid, connectedOnly: false);
            if (own >= 0 && occupied.Remove(slots[own])) occupied.Insert(0, slots[own]);
            var laid = new SessionSlot[SessionDescription.SlotCount];
            for (int i = 0; i < laid.Length; i++)
            {
                if (i < occupied.Count) laid[i] = occupied[i];
                else
                {
                    laid[i] = new SessionSlot();
                    if (i < humans) laid[i].ResetToOpenRoom(i);
                    else laid[i].Clear();
                }
            }
            description.Slots = laid;
            if (own >= 0) hostSlot = 0;
            description.MaxPlayers = (sbyte)humans;
            description.Save = save;
            startSave = plain;
            pinnedSeats.Clear();
            ResetHumanReadyStates();
            RefreshSlotsLocked();
            BroadcastGameInfo();
            return true;
        }
    }

    /// <summary>
    /// Host: the room starts from a map again; the human slots lose the save's seats (the next map's start positions are set anew).
    /// </summary>
    public bool ClearRoomSave()
    {
        lock (sync)
        {
            if (!IsHost || state != NetSessionState.SessionStarted || description.Save is null) return false;
            description.Save = null;
            startSave = null;
            pinnedSeats.Clear();
            foreach (var s in description.Slots)
                if (s.Kind is SlotKindNet.Human or SlotKindNet.Open) s.PlayerIndex = 0xff;
            ResetHumanReadyStates();
            BroadcastGameInfo();
            return true;
        }
    }

    /// <summary>
    /// Host: the human slot <paramref name="slot"/> plays the save's player <paramref name="player"/>; the slot that had it gets the
    /// slot's former one (the host swaps two players' seats). The choice holds for the slot's player before any match by name
    /// (<see cref="AssignSaveSeats"/>) until the room's save changes.
    /// </summary>
    public bool SetSaveSeat(int slot, int player)
    {
        lock (sync)
        {
            if (!IsHost || state != NetSessionState.SessionStarted || description.Save is not { } save) return false;
            if (slot < 0 || slot >= description.MaxPlayers || !save.HumanIndices.Contains(player)) return false;
            var s = description.Slots[slot];
            if (s.Kind is not (SlotKindNet.Human or SlotKindNet.Open)) return false;
            byte old = s.PlayerIndex;
            for (int i = 0; i < description.MaxPlayers; i++)
            {
                var other = description.Slots[i];
                if (i == slot || other.PlayerIndex != player) continue;
                other.PlayerIndex = old;
                if (other.Kind == SlotKindNet.Human && other.Owner.IsValid) pinnedSeats[other.Owner] = old;
            }
            s.PlayerIndex = (byte)player;
            if (s.Kind == SlotKindNet.Human && s.Owner.IsValid) pinnedSeats[s.Owner] = (byte)player;
            ResetHumanReadyStates();
            BroadcastGameInfo();
            return true;
        }
    }

    /// <summary>
    /// Who plays which player of the room's save, on the host before every description it sends (the mpsave mod's
    /// <c>assign_players</c> with <c>AssignByName</c>, multiplayer-save.md "Who plays which player"; "playing human": a human slot with
    /// a player, "human of the save": a player a human had):
    /// <list type="number">
    /// <item><description>the host's choice for a playing human (<see cref="SetSaveSeat"/>) stands;</description></item>
    /// <item><description>a playing human whose name equals the name of a human of the save gets that player; names compare byte for
    /// byte, and a name is no match when it is empty or two playing humans or two humans of the save have it;</description></item>
    /// <item><description>a playing human still without a player keeps the slot's player when that is a human of the save nobody got;</description></item>
    /// <item><description>then the lowest free human of the save (the mod refuses the load here; the remake's room has one human
    /// slot per human of the save, so a free one is always left, and the host may swap);</description></item>
    /// <item><description>the open slots take the rest in slot order: a human of the save that is still open at the start becomes a
    /// computer player (<see cref="SaveSeats"/>).</description></item>
    /// </list>
    /// Each slot shows its player's tribe, colour and team. No two slots share a player, so <c>FindSlotByPlayerIndex</c> S 00413380
    /// finds the right one.
    /// </summary>
    void AssignSaveSeats()
    {
        if (description.Save is not { } save) return;
        var humans = save.HumanIndices.ToList();
        int limit = Math.Clamp((int)description.MaxPlayers, 0, SessionDescription.SlotCount);
        var slots = Enumerable.Range(0, limit).Where(i => description.Slots[i].Kind is SlotKindNet.Human or SlotKindNet.Open).ToList();
        var playing = slots.Where(i => description.Slots[i].Kind == SlotKindNet.Human).ToList();
        var seat = new Dictionary<int, int>();
        var taken = new HashSet<int>();
        void Give(int slot, int player)
        {
            seat[slot] = player;
            taken.Add(player);
        }
        foreach (int i in playing)
            if (pinnedSeats.TryGetValue(description.Slots[i].Owner, out byte p) && humans.Contains(p) && !taken.Contains(p)) Give(i, p);
        var saveNames = save.Players.Where(p => p.Human && p.Name.Length > 0).GroupBy(p => p.Name, StringComparer.Ordinal)
            .Where(g => g.Count() == 1).ToDictionary(g => g.Key, g => g.First().Index, StringComparer.Ordinal);
        var playingNames = playing.GroupBy(i => description.Slots[i].Name, StringComparer.Ordinal).Where(g => g.Count() == 1)
            .Select(g => g.Key).ToHashSet(StringComparer.Ordinal);
        foreach (int i in playing)
        {
            var name = description.Slots[i].Name;
            if (!seat.ContainsKey(i) && playingNames.Contains(name) && saveNames.TryGetValue(name, out int p) && !taken.Contains(p)) Give(i, p);
        }
        foreach (int i in playing)
            if (!seat.ContainsKey(i) && description.Slots[i].PlayerIndex is var own && humans.Contains(own) && !taken.Contains(own)) Give(i, own);
        foreach (int i in slots)
            if (!seat.ContainsKey(i) && humans.FirstOrDefault(h => !taken.Contains(h), -1) is >= 0 and var free) Give(i, free);
        foreach (int i in slots)
        {
            var s = description.Slots[i];
            if (!seat.TryGetValue(i, out int p))
            {
                s.PlayerIndex = 0xff;
                continue;
            }
            s.PlayerIndex = (byte)p;
            var player = save.Players.First(x => x.Index == p);
            s.Tribe = player.Tribe;
            s.Colour = player.Colour;
            s.Team = player.Team;
        }
    }

    /// <summary>
    /// This machine's seats in the save the match starts from (<see cref="SaveGame.Seats"/>, <see cref="SaveGame.SeatNames"/>,
    /// <see cref="SaveGame.SeatLevels"/>), by player index: a human of the save whose slot a player holds is that player's
    /// (local for this machine's, remote for another's, with the slot's name); a human of the save no slot holds is a computer player
    /// of <see cref="FormerHumanLevel"/>; every other player keeps the save's kind. Null for a match from a map.
    /// </summary>
    public (SlotKind[] Kinds, string?[] Names, int?[] Levels)? SaveSeats
    {
        get
        {
            lock (sync)
            {
                if (description.Save is not { } save) return null;
                var kinds = new SlotKind[MatchSetup.SlotCount];
                var names = new string?[MatchSetup.SlotCount];
                var levels = new int?[MatchSetup.SlotCount];
                for (int i = 0; i < kinds.Length; i++) kinds[i] = SlotKind.Closed;
                foreach (var p in save.Players)
                {
                    if (p.Index < 0 || p.Index >= kinds.Length) continue;
                    kinds[p.Index] = SlotKind.Computer;
                    if (p.Human) levels[p.Index] = FormerHumanLevel;
                }
                foreach (var s in description.Slots)
                {
                    if (s.Kind != SlotKindNet.Human || s.PlayerIndex >= kinds.Length) continue;
                    if (!save.Players.Any(p => p.Human && p.Index == s.PlayerIndex)) continue;
                    kinds[s.PlayerIndex] = s.Owner == options.Guid ? SlotKind.LocalHuman : SlotKind.RemoteHuman;
                    names[s.PlayerIndex] = s.Name;
                    levels[s.PlayerIndex] = null;
                }
                return (kinds, names, levels);
            }
        }
    }

    /// <summary>
    /// This machine's seats onto the room's save read for the match (<see cref="SaveSeats"/>), and its own map of the save
    /// (<paramref name="map"/>, a received copy's path differs from the host's). The loaded world runs as a network match
    /// (<see cref="MatchSetup.Network"/>), also from an offline match's save: the simulation reads the mode where the original tests
    /// it (the <c>!DEFEAT</c> letter), and god mode stays off between players. Nothing for a match from a map.
    /// </summary>
    public void SeatSave(SaveGame save, MapRef? map = null)
    {
        if (SaveSeats is not { } seats) return;
        save.Seats = seats.Kinds;
        save.SeatNames = seats.Names;
        save.SeatLevels = seats.Levels;
        save.Network = true;
        if (map is not null) save.MapAt = map;
    }

    // ---- the loading start ----

    // StartLoading in a save room: the open human slots below the player count are closed (their humans of the save become
    // computer players), the seats stand as assigned; no random start positions
    void CloseOpenSaveSlots()
    {
        for (int i = 0; i < description.MaxPlayers; i++)
            if (description.Slots[i].Kind == SlotKindNet.Open) description.Slots[i].SetupClosed();
    }

    // after StartLoading in a save room: the host's file to every player, packed with Brotli as a resync's world
    void SendStartSave()
    {
        if (description.Save is not { } save || startSave is null) return;
        var packed = Pack(startSave);
        foreach (var s in description.Slots)
        {
            if (s.Kind != SlotKindNet.Human || s.PlayerId == NetIds.None || s.Owner == options.Guid) continue;
            var w = new SimBinaryWriter();
            w.Byte(StartSaveFrame);
            w.String(save.Hash);
            w.Int32(startSave.Length);
            w.Block(packed);
            link.Send(s.PlayerId, NetChannel.File, w.ToArray());
        }
        Notice(SessionNoticeKind.StartLoading, $"the save {save.Name} (tick {save.Tick}) sent to the players ({packed.Length} bytes packed of {startSave.Length})");
    }

    void ReceiveStartSave(byte[] data)
    {
        try
        {
            var r = new SimBinaryReader(data);
            r.Byte();
            string hash = r.String() ?? "";
            int raw = r.Int32();
            var packed = r.Block();
            var plain = Unpack(packed.Bytes(packed.Remaining), raw);
            if (RoomSave.HashOf(plain) != hash || description.Save is { } save && save.Hash != hash)
            {
                Notice(SessionNoticeKind.Error, "the host's save does not match the room's");
                return;
            }
            startSave = plain;
            Notice(SessionNoticeKind.StartLoading, $"the host's save arrived ({plain.Length} bytes)");
        }
        catch (Exception e) when (e is InvalidDataException or EndOfStreamException or IOException)
        {
            Notice(SessionNoticeKind.Error, $"the host's save does not read: {e.Message}");
        }
    }
}
