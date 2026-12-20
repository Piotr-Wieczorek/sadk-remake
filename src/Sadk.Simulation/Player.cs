using Sadk.Engine;
using Core.Game.MapScript;
using Sadk.Engine.Content;
using Sadk.Engine.Registry;
using Sadk.Engine.Simulation;

namespace Core.Game;

/// <summary>
/// One slot of the player table (<c>ai::player::Player</c>, 0xf0 bytes, players-victory.md §2.2). The constructor's values are
/// <c>Player::ctor</c>'s (S 005bfed0): index −1, colour 0, kind 0, name "?", state 2, inactive. The lock maps
/// (set by map scripts) are kept by <see cref="PlayerLocks"/> and the sacrifice system; the messages are presentation state
/// (sim-boundary.md §7).
/// </summary>
[ModApi]
public sealed partial class Player : IPlayerView
{
    readonly bool[] spotted = new bool[PlayerTable.SlotCount], reached = new bool[PlayerTable.SlotCount];
    readonly MapPos[] reachedPos = Enumerable.Repeat(MapPos.None, PlayerTable.SlotCount).ToArray();
    // the row of the relations table (PlayerTable.RelationOf), written by the table for both players of a pair
    readonly PlayerRelation[] relations = new PlayerRelation[PlayerTable.SlotCount];
    readonly PlayerTable? table;

    internal Player(int slot, PlayerTable? table = null)
    {
        Slot = slot;
        this.table = table;
    }

    /// <summary>
    /// The slot this entry occupies in the table (the neutral player's is −1).
    /// </summary>
    public int Slot { get; }

    /// <summary>
    /// +0x00: the player index (0..7), −1 while unused.
    /// </summary>
    public int Index { get; private set; } = -1;

    /// <summary>
    /// +0x04: the colour table index; <c>Init</c> sets the index, the setup's colour follows (<c>SetColorIndex</c>).
    /// </summary>
    public int ColorIndex { get; set; }

    /// <summary>
    /// +0x08: 0 none, 1 computer, 2 local human, 3 remote human.
    /// </summary>
    public SlotKind Kind { get; private set; }

    /// <summary>
    /// +0x18: the display name.
    /// </summary>
    public string Name { get; private set; } = "?";

    public bool NameIsKey { get; private set; }

    /// <summary>
    /// +0x44: the tribe's original id, −1 none.
    /// </summary>
    public int TribeId { get; private set; } = -1;

    /// <summary>
    /// +0x48: the tribe's registry entry.
    /// </summary>
    public RegistryEntry? Tribe { get; private set; }

    public TribeDef? TribeDef => Tribe?.Definition as TribeDef;

    public MilitarySettings Military { get; } = new();
    IMilitarySettingsView IPlayerView.Military => Military;

    /// <summary>
    /// +0x50.
    /// </summary>
    public bool Active { get; internal set; }

    /// <summary>
    /// +0x54: the staggering counter of the player's update, 0..21; <c>index · 2</c> at creation (players-victory.md §3.9).
    /// </summary>
    public int UpdatePhase { get; set; }

    /// <summary>
    /// +0x58: the next ship name number.
    /// </summary>
    public uint ShipNameIndex { get; set; }

    /// <summary>
    /// +0x94: the team, −1 none.
    /// </summary>
    public int Team { get; private set; } = -1;

    /// <summary>
    /// +0xec: the start resources of the match, one of <see cref="StartResourceLevels"/> (the original calls it <c>state</c>),
    /// <see cref="StartResourceLevels.Low"/> by default.
    /// </summary>
    public int State { get; private set; } = StartResourceLevels.Low;

    /// <summary>
    /// +0x34: the goods in the player's buildings (a cache, recounted by the player's update).
    /// </summary>
    public GoodStock Stock { get; } = new();

    /// <summary>
    /// +0xa0: the goods and units outside buildings (a cache).
    /// </summary>
    public GoodStock MobileStock { get; } = new();

    /// <summary>
    /// +0x38: per building type id (ascending), the player's finished and unfinished buildings counted under it; a cache, recounted
    /// by the player's update in phase 1 (players-victory.md §3.9 step 4). The map script reads it (<c>logic.pl_getBuildingCount</c>,
    /// <c>logic.pl_getConstructionCount</c>), and its quests decide by it.
    /// <para>
    /// [original-bug] S 005be3c0: the original does not save the counts, so a loaded game's script sees no building until the next
    /// phase 1, up to 22 ticks after the load (players-victory.md §7): a quest's progress text and a quest that would finish in those
    /// ticks differ from the uninterrupted game. core.game saves them in the player's tail; the state hash leaves them out, as the
    /// original's checksum does (players-victory.md §8).
    /// </para>
    /// </summary>
    public SortedDictionary<int, (int Finished, int Unfinished)> BuildingCounts { get; } = new();

    public GoodPriorities Priorities { get; } = new();
    public GoodArrangement Arrangement { get; } = new();

    public bool HasSpotted(int other) => spotted[other];
    public bool HasReached(int other) => reached[other];
    public MapPos ReachedAt(int other) => reachedPos[other];

    /// <summary>
    /// <c>Player::SetPlayerSpotted</c>.
    /// </summary>
    public void SetSpotted(int other) => spotted[other] = true;

    public void SetReached(int other, MapPos at)
    {
        reached[other] = true;
        reachedPos[other] = at;
    }

    /// <summary>
    /// <c>Player::IsEnemyOf</c> S 005be280 (players-victory.md §3.1): another index, and <c>players.hostility</c>'s
    /// <see cref="IHostilityRule.IsEnemy"/> for the pair (the original's: another team, or no team). A player is never its own
    /// enemy.
    /// </summary>
    public bool IsEnemyOf(Player other)
    {
        if (Index == other.Index) return false;
        return table?.Hostility is { } rule ? rule.IsEnemy(HostilityWith(other)) : CoreGameHostility.ByTeam(Team, other.Team);
    }

    /// <summary>
    /// Whether <paramref name="other"/> explores what this player explores and is spotted by it: <c>players.hostility</c>'s
    /// <see cref="IHostilityRule.SharesSight"/> (the original's: not an enemy, the <c>!IsEnemyOf</c> of S 00674800 and
    /// S 005bdf70). A player always shares its own sight.
    /// </summary>
    public bool SharesSightWith(Player other)
    {
        if (Index == other.Index) return true;
        return table?.Hostility is { } rule ? rule.SharesSight(HostilityWith(other)) : !CoreGameHostility.ByTeam(Team, other.Team);
    }

    /// <summary>
    /// The relation to another slot in the table (<see cref="PlayerTable.RelationOf"/>); <see cref="PlayerRelation.ByTeam"/> for
    /// an index that is no slot.
    /// </summary>
    public PlayerRelation RelationTo(int other) => PlayerTable.IsSlot(other) ? relations[other] : PlayerRelation.ByTeam;

    internal void SetRelation(int other, PlayerRelation relation) => relations[other] = relation;

    bool IPlayerView.IsEnemyOf(int other) => table is not null && PlayerTable.IsSlot(other) && IsEnemyOf(table[other]);

    // the pair as the rule is asked about it
    HostilityQuery HostilityWith(Player other) =>
        new(Index, other.Index, Team, other.Team, PlayerTable.IsSlot(Index) ? RelationTo(other.Index) : PlayerRelation.ByTeam);

    /// <summary>
    /// <c>Player::IsStateDefault</c> S 005be350 (read 2026-10-16): whether the start stock gets the tribe's bonus list,
    /// <c>players.startLevel</c>'s <see cref="IStartLevelRule.GetsStartBonus"/> (the original's: a computer at start resources
    /// 3, anyone else at 0 or 1).
    /// </summary>
    public bool GetsStartBonus => table?.StartLevel is { } rule
        ? rule.GetsStartBonus(new StartLevelQuery(Index, Kind.Shared(), State))
        : CoreGameStartLevel.OriginalGetsStartBonus(Kind, State);

    /// <summary>
    /// <c>Player::IsStateNotDefault</c> S 005be330: whether the player's mines need food, <c>players.startLevel</c>'s
    /// <see cref="IStartLevelRule.MinesNeedFood"/> (the original's: a computer unless at start resources 3, anyone else unless
    /// at 0).
    /// </summary>
    public bool MinesNeedFood => table?.StartLevel is { } rule
        ? rule.MinesNeedFood(new StartLevelQuery(Index, Kind.Shared(), State))
        : CoreGameStartLevel.OriginalMinesNeedFood(Kind, State);

    /// <summary>
    /// <c>Player::Init</c> S 005bea90 (players-victory.md §3.3): index and colour, name, kind, a fresh building count and
    /// relation flags (itself spotted and reached), the load flag of both stocks (<see cref="GoodStock.LoadFlag"/>), the update
    /// phase, team, state, active, the tribe, then the default priorities and distribution of the tribe.
    /// [decision: closed — a step of the table's player creation; a player's start is match.playerStart's]
    /// </summary>
    internal void Init(int index, string name, SlotKind kind, RegistryEntry? tribe, int tribeId, int team, int state, Action<string> warn)
    {
        Index = ColorIndex = index;
        Name = name;
        NameIsKey = false;
        Kind = kind;
        UpdatePhase = index * 2;
        BuildingCounts.Clear();
        Team = team;
        Array.Clear(spotted);
        Array.Clear(reached);
        Array.Fill(reachedPos, MapPos.None);
        Array.Clear(relations);
        if (index != -1)
        {
            spotted[index] = true;
            reached[index] = true;
        }
        State = state;
        Active = true;
        TribeId = tribeId;
        Tribe = tribe;
        Stock.LoadFlag = true;          // Generic_SetByte04True on +0x34 and +0xa0
        MobileStock.LoadFlag = true;
        Priorities.InitFromGoodTable(TribeDef, warn);
        Arrangement.InitFromTribe(TribeDef);
    }

    /// <summary>
    /// Writes <see cref="Team"/> (<c>NLogic::System::SetPlayerTeam</c> S 00527b30's first step; the map script's
    /// <c>logic.pl_changeTeam</c>); the rest of it, and the event, are <see cref="PlayerTable.ChangeTeam"/>'s:
    /// [decision: closed — a step of <see cref="PlayerTable.ChangeTeam"/>]
    /// </summary>
    internal void SetTeam(int team) => Team = team;

    internal void Rename(string name, bool isKey)
    {
        Name = name;
        NameIsKey = isKey;
    }

    /// <summary>
    /// <c>ai::player::Player::Reset</c> S 005bea50: priorities, distribution, both stocks emptied, inactive; the military
    /// settings and ship names stay.
    /// [decision: closed — a step of the table's player removal and load]
    /// </summary>
    internal void Reset()
    {
        Priorities.Reset();
        Arrangement.Reset();
        Stock.Reset();
        MobileStock.Reset();
        Active = false;
    }
}
