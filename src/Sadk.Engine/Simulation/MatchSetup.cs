namespace Sadk.Engine.Simulation;

/// <summary>
/// Who plays a slot (<c>MapInfo +0x48</c>, players-victory.md §2.4; the player's <c>kind</c>). The lobby session numbers its
/// slot states differently (0 open, 1 human, 2 computer, 3 closed; match-setup-room.md §3.6): convert, never copy.
/// The local and the remote human differ per machine: only presentation reads the difference.
/// </summary>
[ModApi(Since = "0.3")]
public enum SlotKind : byte
{
    Closed = 0,
    Computer = 1,
    LocalHuman = 2,
    RemoteHuman = 3,
}

/// <summary>
/// Helpers of <see cref="SlotKind"/>.
/// </summary>
[ModApi(Since = "0.3")]
public static class SlotKinds
{
    /// <summary>
    /// The kind as every machine of a match sees it: the local and the remote human are one human, so a state hash that
    /// writes a slot's kind is the same on every peer (the desync report's per-system hashes compare across machines).
    /// </summary>
    public static SlotKind Shared(this SlotKind kind) => kind == SlotKind.RemoteHuman ? SlotKind.LocalHuman : kind;
}

/// <summary>
/// One player slot of the setup, as the original's descriptor carries it (<c>MapInfo +0x48..+0xe8</c>, players-victory.md
/// §2.4): kind, tribe (the tribe entry's original id, −1 none), colour index (the original's 0..7; the remake's palette has more, the
/// presentation's PlayerPalette), team (−1 none), computer level (the
/// original's 0..2; one of <see cref="Content.AiLevels"/>, mods' levels included) and name. The defaults are <c>MapInfo::Reset</c>'s (S 0052b8d0; the colour is the slot index there).
/// </summary>
[ModApi(Since = "0.3")]
public sealed record MatchSlot(SlotKind Kind = SlotKind.Closed, int Tribe = -1, int Colour = 0, int Team = -1, int AiLevel = 0,
    string Name = "<invalid>")
{
    /// <summary>
    /// The values of the mod set's slot settings for this slot (<see cref="Mods.SettingScope.Slot"/>, mod-surface.md P18), by the
    /// setting's full name, as text (<see cref="Settings.SettingValue.Format"/>); a setting the slot has no value for has its
    /// declared default (<see cref="MatchSettings.SlotValue"/>). A remake addition, empty for every slot of the original's set-ups:
    /// a set-up writes them only when a slot holds one (<see cref="MatchSetup.Form"/> 8), so a set-up without them keeps its bytes.
    /// </summary>
    [ModApi(Since = "0.4")]
    public IReadOnlyDictionary<string, string> Values { get; init; } = NoValues;

    static readonly IReadOnlyDictionary<string, string> NoValues = new SortedDictionary<string, string>(StringComparer.Ordinal);

    /// <summary>
    /// This slot with the slot setting <paramref name="name"/> (its full name) at <paramref name="value"/>, as text; null takes
    /// the slot's own value away, so it has the declared default.
    /// </summary>
    [ModApi(Since = "0.4")]
    public MatchSlot WithValue(string name, string? value)
    {
        var values = new SortedDictionary<string, string>(StringComparer.Ordinal);
        foreach (var (k, v) in Values) values[k] = v;
        if (value is null) values.Remove(name);
        else values[name] = value;
        return this with { Values = values };
    }

    /// <summary>
    /// This slot without the values its kind cannot hold: those whose setting <paramref name="declaration"/> finds and which does
    /// not apply to <see cref="Kind"/> (<see cref="Settings.SettingDescriptor.AppliesTo"/>: a computer's setting on a slot that
    /// is no computer's). A name it does not find stays (the world's build warns of it). This slot itself when nothing goes, or
    /// without <paramref name="declaration"/>.
    /// </summary>
    [ModApi(Since = "0.4")]
    public MatchSlot Applicable(Func<string, Settings.SettingDescriptor?>? declaration)
    {
        if (declaration is null || Values.Count == 0) return this;
        var slot = this;
        foreach (var (name, _) in Values)
            if (declaration(name) is { } d && !d.AppliesTo(Kind)) slot = slot.WithValue(name, null);
        return slot;
    }

    public bool Equals(MatchSlot? other) =>
        other is not null && Kind == other.Kind && Tribe == other.Tribe && Colour == other.Colour && Team == other.Team
        && AiLevel == other.AiLevel && Name == other.Name && Values.Count == other.Values.Count
        && Values.All(v => other.Values.TryGetValue(v.Key, out var o) && o == v.Value);

    public override int GetHashCode() => HashCode.Combine(Kind, Tribe, Colour, Team, AiLevel, Name, Values.Count);
}

/// <summary>
/// A map package the world is built from: its logical path and the content hash of its manifest (assets.md §7), so a
/// replay and every peer build from the same bytes.
/// </summary>
[ModApi(Since = "0.3")]
public sealed record MapRef(string Path, string ContentHash);

/// <summary>
/// What a world is built from besides the mod set: the original's <c>GameLoadDescriptor</c> (app-shell.md §2.3,
/// players-victory.md §2.4) and the session's values. Every machine of a match, and every replay of it, builds the same
/// world from the same setup (docs/remake/sim-boundary.md §2: the simulation is a function of initial state and command
/// stream).
/// <para>
/// A world without a map (<see cref="Map"/> null) activates <see cref="Players"/> and nothing else; a world from a map
/// creates its players from <see cref="Slots"/> by the original's rules (players-victory.md §3.4). The start-position
/// shuffle (<c>+0x24</c>) is left out: the original never enables it.
/// </para>
/// </summary>
[ModApi(Since = "0.3")]
public sealed record MatchSetup
{
    /// <summary>
    /// The number of player slots: the simulation's (<c>NLogic::System::ctor</c> S 00528360) and the descriptor's.
    /// </summary>
    public static int SlotCount => 8;

    /// <summary>
    /// The seed of <see cref="SimRandom"/>; the original's every new game uses <see cref="SimRandom.DefaultSeed"/>.
    /// </summary>
    public uint RandomSeed { get; init; } = SimRandom.DefaultSeed;

    /// <summary>
    /// Base logic ticks per net tick at the start: 1 offline, 4 in a network match (<c>StartUpNetwork</c> S 0040a9a0).
    /// </summary>
    public int NetTickLength { get; init; } = 1;

    /// <summary>
    /// For a world without a map: the player indices that take part, ascending. A world from a map takes its players
    /// from <see cref="Slots"/>, and this list must be empty.
    /// </summary>
    public IReadOnlyList<int> Players { get; init; } = Array.Empty<int>();

    /// <summary>
    /// The map package (<c>+0x04</c> map name); null: a world without a map.
    /// </summary>
    public MapRef? Map { get; init; }

    /// <summary>
    /// The map type (<c>+0x00</c>, app-shell.md §2.4), one of <see cref="MapTypes"/>: <see cref="MapTypes.FreeGame"/> a free
    /// game, the <c>-map</c> start or a lobby match; <see cref="MapTypes.Campaign"/> a campaign map (players from the map's own
    /// setup); <see cref="MapTypes.CampaignA2m"/> an <c>.a2m</c>; <see cref="MapTypes.Save"/> a save.
    /// </summary>
    public int MapType { get; init; }

    /// <summary>
    /// Start resources (<c>+0x20</c>), 0..3, default 2: every player's <c>state</c> (players-victory.md §3.4).
    /// </summary>
    public int StartResources { get; init; } = 2;

    /// <summary>
    /// Fog of war off (<c>+0x28</c> = 1): every player explores the whole map at the start.
    /// </summary>
    public bool RevealMap { get; init; }

    /// <summary>
    /// The eight slots (<c>+0x2c</c> embedded <c>MapInfo</c>); slot index = start position index.
    /// </summary>
    public IReadOnlyList<MatchSlot> Slots { get; init; } = DefaultSlots;

    /// <summary>
    /// The win condition (<c>+0x244</c>): 0 endless, 1 destroy all enemies, 2 conquer, 3 coin.
    /// </summary>
    public int WinCondition { get; init; }

    /// <summary>
    /// The victory condition chosen by its name (a mod's, docs/remake/mods.md §14.4: the lobby's choice after the original's
    /// four), or null: the rule <c>victory.condition</c> names it from <see cref="WinCondition"/>, as the original does. A remake
    /// addition; every match of the original's set-ups has none.
    /// </summary>
    public string? Victory { get; init; }

    /// <summary>
    /// The match runs the map's C# script (docs/remake/map-editor.md §6.2). A remake addition: the world sets it by what it was given
    /// (<see cref="World.Setup"/>), so a save and a log say whether the script ran, and a match started without it stays without it.
    /// </summary>
    [ModApi(Since = "0.3")]
    public bool RunsMapScript { get; init; }

    /// <summary>
    /// The lobby's game seed (NComm <c>GameSeed</c>): non-zero only in a network match, where it seeds the chest placement;
    /// an offline match has none and gets no chests (players-victory.md §3.4).
    /// </summary>
    public uint GameSeed { get; init; }

    /// <summary>
    /// A seed of the match's own, for what may differ from one match to the next without touching the simulation: the random
    /// weather spells of a map (<c>WeatherPlan.SeedOf</c>, core.game's renderer) and any mod's own presentation randomness. Every
    /// new offline match draws one (core.game's <c>MatchMode</c>), and its saves, replays and command logs keep it, so a loaded
    /// match and a replay see the same weather; 0 is none: a network match, whose lobby <see cref="GameSeed"/> already differs
    /// per match and is the same on every machine, and the tests' and headless runs' setups. The remake's own (the original has
    /// none): the simulation never reads it, and no checksum holds it.
    /// </summary>
    [ModApi(Since = "0.3")]
    public uint MatchSeed { get; init; }

    /// <summary>
    /// The session is a network match: the original's network mode (NComm manager <c>+0x3c8</c>, the argument of
    /// <c>StartUpNetwork</c> S 0040a9a0: 0 offline, 1 / 2 LAN client / host, 3 / 4 Internet client / host; network-session.md
    /// §3.3) is not 0, i.e. <c>NComm_Manager_IsRole0</c> S 004083d0 is false. False for an offline session; the transport of a
    /// network session (<see cref="NetTickLength"/> 4, a lobby <see cref="GameSeed"/>) builds its setup with it set, and a
    /// replay keeps the recorded value, so every machine and every replay sees the same mode. The simulation reads it where
    /// the original tests the mode (the <c>!DEFEAT</c> letter, <c>VictoryConditions::CheckPlayerEliminated</c> S 00535b90).
    /// </summary>
    public bool Network { get; init; }

    /// <summary>
    /// The remake's god mode, a debug feature the original does not have (its nearest kin are the offline cheats
    /// <c>ItsLikeAJackpot</c> and <c>WhatCanEyeSee</c> and the editor's batch editing, camera-input-cutscenes.md §3.12,
    /// village-buildings.md §3.2): the slots whose player starts as a god, ascending. A god's buildings are placed complete,
    /// its depots never run short and it sees the whole map (core.game's <c>core.game.godmode</c> system). Part of the setup, so
    /// a command log and a save carry it and a replay is the same session; ignored in a network match (<see cref="Network"/>):
    /// a debug feature for a session of one's own, which a match between players does not offer.
    /// </summary>
    public IReadOnlyList<int> GodPlayers { get; init; } = Array.Empty<int>();

    /// <summary>
    /// Eight closed slots as <c>MapInfo::Reset</c> leaves them: colour = slot index.
    /// </summary>
    public static IReadOnlyList<MatchSlot> DefaultSlots { get; } = Enumerable.Range(0, 8).Select(i => new MatchSlot(Colour: i)).ToArray();

    /// <summary>
    /// The map types of a new game, whose world build creates the players (<c>MapType_IsDataDirS2mMap</c> S 0052c270).
    /// </summary>
    public static bool IsNewGameType(int mapType) =>
        mapType is MapTypes.FreeGame or MapTypes.Campaign or MapTypes.Tutorial or MapTypes.FreeGameAlias or MapTypes.TutorialAlias;

    /// <summary>
    /// The newest version of <see cref="Write"/>'s form.
    /// </summary>
    public static int FormatVersion => 8;

    /// <summary>
    /// The version of the form <see cref="Write"/> writes this setup in: 8 when a slot holds a value of a slot setting
    /// (<see cref="MatchSlot.Values"/>), 7 for a match with a seed of its own (<see cref="MatchSeed"/>), 6 for a match with the
    /// map's C# script (<see cref="RunsMapScript"/>), else 5, whose bytes are what they were before any of them. What stores a
    /// setup stores this beside it.
    /// </summary>
    public int Form => Slots.Any(s => s.Values.Count > 0) ? 8 : MatchSeed != 0 ? 7 : RunsMapScript ? 6 : 5;

    public void Write(SimBinaryWriter w)
    {
        w.UInt32(RandomSeed);
        w.VarInt(NetTickLength);
        w.VarUInt((ulong)Players.Count);
        foreach (var p in Players) w.VarInt(p);
        w.Bool(Map is not null);
        if (Map is not null)
        {
            w.String(Map.Path);
            w.String(Map.ContentHash);
        }
        w.VarInt(MapType);
        w.VarInt(StartResources);
        w.Bool(RevealMap);
        w.VarInt(WinCondition);
        w.UInt32(GameSeed);
        w.VarUInt((ulong)Slots.Count);
        foreach (var s in Slots)
        {
            w.Byte((byte)s.Kind);
            w.VarInt(s.Tribe);
            w.VarInt(s.Colour);
            w.VarInt(s.Team);
            w.VarInt(s.AiLevel);
            w.String(s.Name);
        }
        w.Bool(Network);
        w.VarUInt((ulong)GodPlayers.Count);
        foreach (var p in GodPlayers) w.VarInt(p);
        w.String(Victory);
        int form = Form;
        if (form >= 6) w.Bool(RunsMapScript);
        if (form >= 7) w.UInt32(MatchSeed);
        if (form >= 8)
            foreach (var s in Slots)
            {
                w.VarUInt((ulong)s.Values.Count);
                foreach (var (name, value) in s.Values.OrderBy(v => v.Key, StringComparer.Ordinal))
                {
                    w.String(name);
                    w.String(value);
                }
            }
    }

    /// <summary>
    /// Reads a setup written in <c>version</c>'s form (1: seed, net tick length and players only; 2: without
    /// <see cref="Network"/>, an offline session; 3: without <see cref="GodPlayers"/>, none; 4: without <see cref="Victory"/>,
    /// none; 5: without <see cref="RunsMapScript"/>, false; 6: without <see cref="MatchSeed"/>, 0; 7: without the slots'
    /// <see cref="MatchSlot.Values"/>, none).
    /// </summary>
    public static MatchSetup Read(SimBinaryReader r, int version = 5)
    {
        uint seed = r.UInt32();
        int length = (int)r.VarInt();
        var players = new int[r.Count()];
        for (int i = 0; i < players.Length; i++) players[i] = (int)r.VarInt();
        var setup = new MatchSetup { RandomSeed = seed, NetTickLength = length, Players = players };
        if (version < 2) return setup;
        MapRef? map = r.Bool() ? new MapRef(r.String() ?? "", r.String() ?? "") : null;
        int mapType = (int)r.VarInt(), resources = (int)r.VarInt();
        bool reveal = r.Bool();
        int win = (int)r.VarInt();
        uint gameSeed = r.UInt32();
        var slots = new MatchSlot[r.Count(6)];
        for (int i = 0; i < slots.Length; i++)
        {
            var kind = (SlotKind)r.Byte();
            slots[i] = new MatchSlot(kind, (int)r.VarInt(), (int)r.VarInt(), (int)r.VarInt(), (int)r.VarInt(), r.String() ?? "");
        }
        bool network = version >= 3 && r.Bool();
        var gods = version >= 4 ? new int[r.Count()] : Array.Empty<int>();
        for (int i = 0; i < gods.Length; i++) gods[i] = (int)r.VarInt();
        string? victory = version >= 5 ? r.String() : null;
        bool script = version >= 6 && r.Bool();
        uint matchSeed = version >= 7 ? r.UInt32() : 0;
        if (version >= 8)
            for (int i = 0; i < slots.Length; i++)
            {
                var values = new SortedDictionary<string, string>(StringComparer.Ordinal);
                for (int n = r.Count(2); n > 0; n--)
                {
                    var name = r.String() ?? "";
                    values[name] = r.String() ?? "";
                }
                if (values.Count > 0) slots[i] = slots[i] with { Values = values };
            }
        return setup with
        {
            Map = map, MapType = mapType, StartResources = resources, RevealMap = reveal, WinCondition = win, GameSeed = gameSeed,
            Slots = slots, Network = network, GodPlayers = gods, Victory = victory, RunsMapScript = script,
            MatchSeed = matchSeed,
        };
    }

    public bool Equals(MatchSetup? other) =>
        other is not null && RandomSeed == other.RandomSeed && NetTickLength == other.NetTickLength && Players.SequenceEqual(other.Players)
        && Equals(Map, other.Map) && MapType == other.MapType && StartResources == other.StartResources && RevealMap == other.RevealMap
        && WinCondition == other.WinCondition && GameSeed == other.GameSeed && Slots.SequenceEqual(other.Slots) && Network == other.Network
        && GodPlayers.SequenceEqual(other.GodPlayers) && Victory == other.Victory && RunsMapScript == other.RunsMapScript
        && MatchSeed == other.MatchSeed;

    public override int GetHashCode() => HashCode.Combine(RandomSeed, NetTickLength, Players.Count, Map, MapType, Slots.Count);
}
