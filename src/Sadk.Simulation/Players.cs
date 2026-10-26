using Core.Game.Map;
using Core.Game.MapScript;
using Core.Game.Military;
using Core.Game.Village;
using Sadk.Engine.Content;
using Sadk.Engine.Registry;
using Sadk.Engine.Simulation;

namespace Core.Game;

/// <summary>
/// A player's military settings (<c>NPlayer::Military</c>, game-commands.md §2.5): the garrison allocation factors per
/// distance tier, the "ignore distance" flags per other player and the share of soldiers that defend. The in-game settings
/// panel sets them with commands; the allocation and the defence are the military subsystem's (military.md §3.1).
/// </summary>
public sealed partial class MilitarySettings : IMilitarySettingsView
{
    readonly bool[] ignoreDistance = new bool[PlayerTable.SlotCount];

    public MilitarySettings() => Reset();

    /// <summary>
    /// Allocation factor, far tier (+0x08).
    /// </summary>
    public float FarFactor { get; set; }

    /// <summary>
    /// Allocation factor, medium tier (+0x0c).
    /// </summary>
    public float MediumFactor { get; set; }

    /// <summary>
    /// Allocation factor, near tier (+0x10).
    /// </summary>
    public float NearFactor { get; set; }

    /// <summary>
    /// The share of soldiers that defend (+0x1c).
    /// </summary>
    public float DefenseFactor { get; set; }

    /// <summary>
    /// Whether this player's buildings ignore the distance to player <c>other</c> (+0x14 + other).
    /// </summary>
    public bool IgnoresDistanceTo(int other) => ignoreDistance[other];

    public void SetIgnoreDistance(int other, bool value) => ignoreDistance[other] = value;

    /// <summary>
    /// The defaults, constants of the code and not data: <c>NPlayer::Military::ResetDefaults</c> S 005c0930 takes the three
    /// tier factors from its callee <c>MilitaryConfig::GetDefaultDistanceAllocationFactor</c> S 00553f40 (tiers 0, 1, 2:
    /// 0.1, 0.3, 1.0; one source, not two), clears the flags and sets the defence share from the float at S 007d877c (0.5).
    /// </summary>
    public void Reset()
    {
        FarFactor = 0.1f;
        MediumFactor = 0.3f;
        NearFactor = 1.0f;
        DefenseFactor = 0.5f;
        Array.Clear(ignoreDistance);
    }

    /// <summary>
    /// The original's order (<c>NPlayer::Military::Store</c> S 005c09d0): three floats, eight flag bytes, one float.
    /// </summary>
    public void WriteChecksum(ChecksumWriter w)
    {
        w.Single(FarFactor);
        w.Single(MediumFactor);
        w.Single(NearFactor);
        foreach (var f in ignoreDistance) w.Bool(f);
        w.Single(DefenseFactor);
    }
}

/// <summary>
/// What the presentation reads of a player's military settings.
/// </summary>
public interface IMilitarySettingsView
{
    float FarFactor { get; }
    float MediumFactor { get; }
    float NearFactor { get; }
    float DefenseFactor { get; }
    bool IgnoresDistanceTo(int other);
}

/// <summary>
/// A multiset of goods (<c>NLogic::Stock</c>, logic-core.md §2.5): a count per good id in ascending id order, the sum of all
/// counts, and a stamp raised by every unit added or removed.
/// </summary>
public sealed partial class GoodStock
{
    readonly SortedDictionary<int, int> goods = new();

    public IReadOnlyDictionary<int, int> Goods => goods;

    /// <summary>
    /// <c>totalUnits</c> (+0x14).
    /// </summary>
    public int TotalUnits { get; private set; }

    /// <summary>
    /// <c>changeStamp</c> (+0x18): never read by the original.
    /// </summary>
    public int ChangeStamp { get; private set; }

    public int CountOf(int good) => goods.GetValueOrDefault(good);

    /// <summary>
    /// Adds <c>n</c> units of a good, one by one as the original's <c>AddOne</c> does.
    /// </summary>
    public void Add(int good, int n = 1)
    {
        for (int i = 0; i < n; i++)
        {
            goods[good] = goods.GetValueOrDefault(good) + 1;
            TotalUnits++;
            ChangeStamp++;
        }
    }

    /// <summary>
    /// Removes one unit; false when there is none.
    /// </summary>
    public bool RemoveOne(int good)
    {
        if (!goods.TryGetValue(good, out int n) || n <= 0) return false;
        if (n == 1) goods.Remove(good);
        else goods[good] = n - 1;
        TotalUnits--;
        ChangeStamp++;
        return true;
    }

    public void Clear()
    {
        goods.Clear();
        TotalUnits = 0;
    }

    /// <summary>
    /// The contents in canonical form (the remake's: the count, the pairs in good order, the total; the original's
    /// <c>Stock::StoreContents</c> S 00539910 is not settled byte for byte).
    /// </summary>
    public void WriteChecksum(ChecksumWriter w)
    {
        w.Int32(goods.Count);
        foreach (var (good, n) in goods) { w.Int32(good); w.Int32(n); }
        w.Int32(TotalUnits);
    }
}

/// <summary>
/// The transport priority of each good (<c>NPlayer::GoodPriorities</c>, players-victory.md §2.6): a list of
/// <c>{good, rank}</c>, by default every good of the tribe that is not a settler, with the rank its good property gives the
/// tribe (<c>gp_setTransportPriority</c>).
/// </summary>
public sealed partial class GoodPriorities
{
    readonly List<(int Good, int Rank)> entries = new();

    public bool Initialized { get; private set; }

    public IReadOnlyList<(int Good, int Rank)> Entries => entries;

    /// <summary>
    /// The rank of a good, 0 when it is not listed (<c>GetRankOfGood</c>).
    /// </summary>
    public int RankOf(int good)
    {
        foreach (var e in entries)
            if (e.Good == good) return e.Rank;
        return 0;
    }

    /// <summary>
    /// <c>InitFromGoodTable</c> S 005c2bf0: the tribe's goods (<c>tp_addGood</c> order) whose type is not <c>Settler</c>; a
    /// player without a tribe gets none; the list is initialised either way. A good the tribe has no rank for is listed with
    /// rank 0 and reported ([deviation: crash] S 005c2bf0: the original looks the key up unchecked). The original appends to
    /// the list; its two callers run it on an empty one (<c>HandleResetGoodPriorities</c> S 007828d0 clears it first,
    /// <c>Player::Init</c> S 005bea90 runs on players the set-up has just reset with <c>Player::Reset</c> S 005bea50), so
    /// this one empties it itself.
    /// </summary>
    public void InitFromGoodTable(TribeDef? tribe, Action<string> warn)
    {
        entries.Clear();
        Initialized = true;
        if (tribe is null) return;
        foreach (var r in tribe.Goods)
        {
            if (r.Entry?.Definition is not GoodDef good || good.Type == GoodType.Settler) continue;
            int id = r.Entry.Id;
            if (!good.TransportPriority.TryGetValue(tribe, out int rank))
            {
                warn($"the good {r.Entry.Key} has no transport priority for the tribe {tribe.Name}: rank 0");
                rank = 0;
            }
            entries.Add((id, rank));
        }
    }

    /// <summary>
    /// <c>NPlayer::GoodPriorities::Clear</c> S 005c28f0: no entries, not initialised.
    /// </summary>
    public void Reset()
    {
        entries.Clear();
        Initialized = false;
    }

    /// <summary>
    /// <c>NPlayer::GoodPriorities::SetPriorities</c> S 005c2b50 (command <c>0x20021</c>): the list becomes a copy of
    /// <c>list</c> as it is, unknown goods, duplicates and any ranks included (a vector assignment,
    /// <c>Stl_VectorPair8_Assign</c> S 005c2940); the initialised flag stays.
    /// </summary>
    public void Replace(IReadOnlyList<GoodRank> list)
    {
        entries.Clear();
        foreach (var e in list) entries.Add((e.Good, e.Rank));
    }

    /// <summary>
    /// <c>"Good Priorities"</c> v1 as the checksum stream sees it: the initialised byte, the count, each good and rank.
    /// </summary>
    public void WriteChecksum(ChecksumWriter w)
    {
        w.Bool(Initialized);
        w.Int32(entries.Count);
        foreach (var (good, rank) in entries) { w.Int32(good); w.Int32(rank); }
    }
}

/// <summary>
/// One consumer of a distribution group (<c>ArrangementObject</c>, 0x14 bytes): its weight, accumulator and building type,
/// and whether it was picked this round.
/// </summary>
public sealed class ArrangementEntry : IArrangementEntryView
{
    /// <summary>
    /// The lowest weight an entry takes: the float at S 007e3c20, 0.001.
    /// </summary>
    public static float MinWeight => 0.001f;

    public float Weight { get; set; }
    public float Accumulator { get; set; }
    public int BuildingType { get; init; }
    public bool Used { get; set; }

    /// <summary>
    /// <c>NPlayer::ArrangementObject::SetWeight</c> S 005c2df0: the weight, but <see cref="MinWeight"/> when that is greater.
    /// The x87 compare (<c>FCOMP</c>, then <c>TEST AH,0x41</c>) keeps the given value unless 0.001 is strictly greater, so a
    /// NaN is stored as it is; the accumulator is untouched.
    /// </summary>
    public void SetWeight(float weight) => Weight = MinWeight > weight ? MinWeight : weight;
}

/// <summary>
/// A goods-distribution group (<c>GoodArrangementGroup</c>): the group id (an input good's <c>gp_setArrangementGoodId</c>) and
/// the building types that consume it.
/// </summary>
public sealed class ArrangementGroup : IArrangementGroupView
{
    public int GroupId { get; init; }
    public bool Initialized { get; set; } = true;
    public List<ArrangementEntry> Entries { get; } = new();

    IReadOnlyList<IArrangementEntryView> IArrangementGroupView.Entries => Entries;

    /// <summary>
    /// <c>NPlayer::GoodArrangementGroup::ResetToDefaults</c> S 005c0d40 (command <c>0x20020</c>): every entry, in order, takes
    /// its building type's default weight (<c>bp_setArrangementValue</c>, <c>BuildingProperty+0xe4</c>) through
    /// <see cref="ArrangementEntry.SetWeight"/>; the accumulators stay. The entries come from the tribe's building types, so
    /// each type is in the registry (the original looks it up unchecked).
    /// </summary>
    public void ResetToDefaults(Sadk.Engine.Registry.Registry registry)
    {
        foreach (var e in Entries)
            if (registry.TryGetById(BaseKinds.Building, e.BuildingType, out var type) && type.Definition is BuildingDef b)
                e.SetWeight(b.Production.ArrangementValue);
    }

    /// <summary>
    /// <c>NPlayer::ArrangementBase::AddEntry</c> S 005c38a0: appends an entry of the building type with the weight, but
    /// <see cref="ArrangementEntry.MinWeight"/> unless <c>0.001 &lt;= weight</c> (so a NaN becomes 0.001), accumulator 0,
    /// not used.
    /// </summary>
    public ArrangementEntry AddEntry(int buildingType, float weight)
    {
        var e = new ArrangementEntry { BuildingType = buildingType, Weight = ArrangementEntry.MinWeight <= weight ? weight : ArrangementEntry.MinWeight };
        Entries.Add(e);
        return e;
    }

    /// <summary>
    /// <c>NPlayer::ArrangementBase::PickNext</c> S 005c30c0: every accumulator grows by its weight (float32, in list order);
    /// the first unused entry with the strictly largest accumulator (from −1.0), else the first entry, has its accumulator
    /// set to 0; its building type.
    /// </summary>
    public int PickNext()
    {
        foreach (var e in Entries) e.Accumulator = e.Weight + e.Accumulator;
        var best = Entries[0];
        float bestAccumulator = -1.0f;
        foreach (var e in Entries)
            if (!e.Used && bestAccumulator < e.Accumulator)
            {
                bestAccumulator = e.Accumulator;
                best = e;
            }
        best.Accumulator = 0f;
        return best.BuildingType;
    }
}

/// <summary>
/// The goods distribution (<c>NPlayer::GoodArrangement</c>, players-victory.md §2.6).
/// </summary>
public sealed partial class GoodArrangement
{
    readonly List<ArrangementGroup> groups = new();

    public bool Initialized { get; private set; }
    public IReadOnlyList<ArrangementGroup> Groups => groups;

    /// <summary>
    /// <c>InitFromTribe</c> S 005c1370 (read 2026-10-16): for every building type of the tribe in <c>tp_addBuilding</c> order
    /// whose default weight (<c>bp_setArrangementValue</c>) is at least 0 and whose product slot 0 is set, each good of that
    /// product's input list records the building type under the good's group id, once; every group id with more than one
    /// building type becomes a group, in ascending group id order (a <c>std::map</c> keyed by the id), its entries in
    /// recording order, each with the type's default weight, at least 0.001 (<c>ArrangementBase::AddEntry</c> S 005c38a0),
    /// accumulator 0, not used. A player without a tribe gets none.
    /// </summary>
    public void InitFromTribe(TribeDef? tribe)
    {
        groups.Clear();
        Initialized = true;
        if (tribe is null) return;
        var byGroup = new SortedDictionary<int, List<(int Type, float Weight)>>();
        foreach (var r in tribe.Buildings)
        {
            if (r.Entry?.Definition is not BuildingDef b) continue;
            float weight = b.Production.ArrangementValue;
            if (!(weight >= 0.0f) || b.Production.Product.Good?.Entry?.Definition is not GoodDef product) continue;
            int type = r.Entry.Id;
            foreach (var input in product.Costs)
            {
                if (input.Good?.Entry?.Definition is not GoodDef good) continue;
                int group = GroupIdOf(good);
                if (!byGroup.TryGetValue(group, out var list)) byGroup[group] = list = new();
                if (!list.Exists(e => e.Type == type)) list.Add((type, weight));
            }
        }
        foreach (var (id, list) in byGroup)
        {
            if (list.Count < 2) continue;
            var g = new ArrangementGroup { GroupId = id };
            foreach (var (type, weight) in list) g.AddEntry(type, weight);
            groups.Add(g);
        }
    }

    public void Reset()
    {
        groups.Clear();
        Initialized = false;
    }

    /// <summary>
    /// The distribution group a good is listed under (<c>GoodProperty+0x78</c>, <c>gp_setArrangementGoodId</c>; the good's own
    /// id unless the data names another, properties-data.md).
    /// </summary>
    public static int GroupIdOf(GoodDef good) => good.ArrangementGood?.Entry?.Id ?? good.ArrangementGood?.OriginalId ?? -1;

    /// <summary>
    /// <c>NPlayer::GoodArrangement::FindGroupForGood</c> S 005c10f0: the first group whose id is the good's group
    /// (<see cref="GroupIdOf"/>); null when there is none.
    /// </summary>
    public ArrangementGroup? FindGroupForGood(GoodDef good)
    {
        int id = GroupIdOf(good);
        foreach (var group in groups)
            if (group.GroupId == id) return group;
        return null;
    }

    /// <summary>
    /// <c>"Good Arrangement"</c> v4 as the checksum stream sees it: the initialised byte, the count, per group its byte, its
    /// entry count and entries (weight, accumulator, building type), its id. The entries' <c>used</c> byte is not stored.
    /// </summary>
    public void WriteChecksum(ChecksumWriter w)
    {
        w.Bool(Initialized);
        w.Int32(groups.Count);
        foreach (var g in groups)
        {
            w.Bool(g.Initialized);
            w.Int32(g.Entries.Count);
            foreach (var e in g.Entries) { w.Single(e.Weight); w.Single(e.Accumulator); w.Int32(e.BuildingType); }
            w.Int32(g.GroupId);
        }
    }
}

/// <summary>
/// What the presentation reads of a player.
/// </summary>
public interface IPlayerView
{
    int Index { get; }
    bool Active { get; }
    string Name { get; }

    /// <summary>
    /// The name is a text key (a computer's localised name).
    /// </summary>
    bool NameIsKey { get; }

    SlotKind Kind { get; }
    RegistryEntry? Tribe { get; }
    int ColorIndex { get; }
    int Team { get; }

    /// <summary>
    /// The start resources the player was created with (the original's <c>state</c>), one of <see cref="StartResourceLevels"/>.
    /// </summary>
    int State { get; }

    /// <summary>
    /// <c>Player::IsStateNotDefault</c> S 005be330: the player's mines need food.
    /// </summary>
    bool MinesNeedFood { get; }

    bool HasSpotted(int other);
    bool HasReached(int other);
    IMilitarySettingsView Military { get; }
}

/// <summary>
/// What the presentation reads of the player table.
/// </summary>
public interface IPlayersView
{
    bool IsActive(int index);
    IMilitarySettingsView MilitaryOf(int index);
    IPlayerView PlayerOf(int index);
}

/// <summary>
/// The values of <c>Player+0xec</c> <c>state</c>, the start resources of the match (<c>GameLoadDescriptor+0x20</c>, the setup's
/// <c>StartResources</c> combo box, players-victory.md §2.4; the names are the UI keys' <c>..._STARTRESOURCES_*</c>): kept as the
/// original's numbers because saves store them and the checksum compares them.
/// </summary>
public static class StartResourceLevels
{
    public const int High = 0, Medium = 1, Low = 2, Hardcore = 3;
}

/// <summary>
/// One slot of the player table (<c>ai::player::Player</c>, 0xf0 bytes, players-victory.md §2.2). The constructor's values are
/// <c>Player::ctor</c>'s (S 005bfed0): index −1, colour 0, kind 0, name "?", state 2, inactive. The lock maps
/// (set by map scripts) are kept by <see cref="PlayerLocks"/> and the sacrifice system; the messages are presentation state
/// (sim-boundary.md §7).
/// </summary>
public sealed partial class Player : IPlayerView
{
    readonly bool[] spotted = new bool[PlayerTable.SlotCount], reached = new bool[PlayerTable.SlotCount];
    readonly MapPos[] reachedPos = Enumerable.Repeat(MapPos.None, PlayerTable.SlotCount).ToArray();

    internal Player(int slot) => Slot = slot;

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
    /// by the player's update in phase 1 (players-victory.md §3.9 step 4).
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
    /// <c>Player::IsEnemyOf</c> S 005be280 (players-victory.md §3.1): another index and another team, or no team.
    /// </summary>
    public bool IsEnemyOf(Player other) => Index != other.Index && (Team != other.Team || Team == -1);

    /// <summary>
    /// <c>Player::IsStateDefault</c> S 005be350 (read 2026-10-16): whether the start stock gets the tribe's bonus list: a
    /// computer at start resources 3, anyone else at 0 or 1.
    /// </summary>
    public bool GetsStartBonus => Kind == SlotKind.Computer
        ? State == StartResourceLevels.Hardcore
        : State is StartResourceLevels.High or StartResourceLevels.Medium;

    /// <summary>
    /// <c>Player::IsStateNotDefault</c> S 005be330: whether the player's mines need food: a computer unless at start
    /// resources 3, anyone else unless at 0.
    /// </summary>
    public bool MinesNeedFood => Kind == SlotKind.Computer ? State != StartResourceLevels.Hardcore : State != StartResourceLevels.High;

    /// <summary>
    /// <c>Player::Init</c> S 005bea90 (players-victory.md §3.3): index and colour, name, kind, a fresh building count and
    /// relation flags (itself spotted and reached), the update phase, team, state, active, the tribe, then the default
    /// priorities and distribution of the tribe.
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
        if (index != -1)
        {
            spotted[index] = true;
            reached[index] = true;
        }
        State = state;
        Active = true;
        TribeId = tribeId;
        Tribe = tribe;
        Priorities.InitFromGoodTable(TribeDef, warn);
        Arrangement.InitFromTribe(TribeDef);
    }

    /// <summary>
    /// Writes <see cref="Team"/> (<c>NLogic::System::SetPlayerTeam</c> S 00527b30's first step; the map script's
    /// <c>logic.pl_changeTeam</c>).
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
    /// </summary>
    internal void Reset()
    {
        Priorities.Reset();
        Arrangement.Reset();
        Stock.Clear();
        MobileStock.Clear();
        Active = false;
    }

    /// <summary>
    /// <c>Player::StoreChecksum</c> S 005be6e0 (logic-core.md §3.6): index, colour, tribe, priorities, distribution, military,
    /// the stock (active only), team, 8 × (spotted, reached), state. Name, kind, messages, update phase, ship names, contact
    /// positions and the mobile stock are left out.
    /// </summary>
    public void WriteChecksum(ChecksumWriter w)
    {
        w.Int32(Index);
        w.Int32(ColorIndex);
        w.Int32(TribeId);
        Priorities.WriteChecksum(w);
        Arrangement.WriteChecksum(w);
        Military.WriteChecksum(w);
        if (Active) Stock.WriteChecksum(w);
        w.Int32(Team);
        for (int i = 0; i < PlayerTable.SlotCount; i++) { w.Bool(spotted[i]); w.Bool(reached[i]); }
        w.Int32(State);
    }

    /// <summary>
    /// The checksum's fields and those it leaves out.
    /// </summary>
    public void WriteState(ChecksumWriter w)
    {
        WriteChecksum(w);
        w.String(Name);
        w.Bool(NameIsKey);
        w.Int32((int)Kind);
        w.Int32(UpdatePhase);
        w.UInt32(ShipNameIndex);
        foreach (var p in reachedPos) { w.Int32(p.X); w.Int32(p.Y); }
        MobileStock.WriteChecksum(w);
    }
}

/// <summary>
/// Where a new game's player starts (<c>Game_CreatePlayersFromDescriptor</c> S 005abb60 step 7): the player, its start
/// position, the start building type (the first building type with depot, casern and territory building all set, in the
/// order of the building property map; null when the registry has none), the map's starting goods for its tribe and the
/// tribe's bonus list when the player gets it (<c>Depot::AddInitialStock</c> S 0055b020: both lists are added to the start
/// building's depot).
/// </summary>
public sealed record PlayerStart(Player Player, MapPos Position, RegistryEntry? StartBuilding, IReadOnlyList<(int Good, int Amount)> InitialGoods,
    IReadOnlyList<GoodAmount> Bonus);

/// <summary>
/// The systems that act on each active player of a new game, in slot order, after all players exist
/// (<c>Game_CreatePlayersFromDescriptor</c> S 005abb60 step 7): first <see cref="ActivateComputer"/> for a computer, then
/// <see cref="PlaceStart"/>; the fog-of-war reveal follows. Every system that implements it is called in tick order. The
/// village system places the start building there through its normal placement path (no placement check, completed at
/// once, the depot filled with <see cref="PlayerStart.InitialGoods"/> and <see cref="PlayerStart.Bonus"/>, the player's stocks
/// recounted).
/// </summary>
public interface INewPlayerHandler
{
    /// <summary>
    /// <c>NAI::System::ActivatePlayer(player, start, level)</c>: the computer player of a computer slot starts, at level
    /// 1..3 (the setup's 0, 1, 2; another stored value is 1).
    /// </summary>
    void ActivateComputer(Player player, MapPos start, int level) { }

    /// <summary>
    /// The start building at the start position, with the initial stock (<c>NVillage::System::PlaceBuilding</c>,
    /// <c>Depot::AddInitialStock</c>, <c>Player::RecountStocks</c>).
    /// </summary>
    void PlaceStart(PlayerStart start) { }
}

/// <summary>
/// The player table (<c>ai::player::PlayerTable</c>, eight slots of 0xf0 bytes and the neutral player, players-victory.md
/// §2.1) as step 3 of the tick (§4; <c>PlayerTable::UpdateAll</c> S 005bddd0 from <c>NLogic::System::Update</c> S 00527070 after
/// the street planners and before the village: each active player's <see cref="UpdatePlayer"/>, slot 0..7). A new game creates
/// the players from the setup in the world build's
/// <see cref="WorldBuildPhase.NewGame"/> phase; a world without a map activates the setup's <see cref="MatchSetup.Players"/>.
/// </summary>
[SimSystem("core.game.players", After = "core.game.streetplanners")]
public sealed partial class PlayerTable : SimSystem, IPlayersView, IPlayerContactsView
{
    /// <summary>
    /// The simulation's player slots (<c>NLogic::System::ctor</c> S 00528360: street planners, player table and victory
    /// conditions are eight each).
    /// </summary>
    public static int SlotCount => 8;

    readonly Player[] players = Enumerable.Range(0, SlotCount).Select(i => new Player(i)).ToArray();

    public Player this[int index] => players[index];

    /// <summary>
    /// The neutral player (+0x780): index −1, name "Unknown", kind 0, the first tribe of the tribe map, no team, state 2
    /// (<c>InitNeutralPlayer</c> S 005be010); not a slot, never updated.
    /// </summary>
    public Player Neutral { get; } = new(-1);

    /// <summary>
    /// <c>bNeutralInitialized</c> (+0x870).
    /// </summary>
    public bool NeutralInitialized { get; private set; }

    /// <summary>
    /// Whether <c>index</c> names a slot at all (the original does not check a sender's index, game-commands.md §2.2).
    /// </summary>
    public static bool IsSlot(int index) => index >= 0 && index < SlotCount;

    public bool IsActive(int index) => IsSlot(index) && players[index].Active;

    public IMilitarySettingsView MilitaryOf(int index) => players[index].Military;

    public IPlayerView PlayerOf(int index) => players[index];

    int IPlayerContactsView.Slots => SlotCount;

    RegistryEntry? IPlayerContactsView.TribeOf(int slot) => IsSlot(slot) ? players[slot].Tribe : null;

    bool IPlayerContactsView.HasSpotted(int slot, int other) => IsSlot(slot) && IsSlot(other) && players[slot].HasSpotted(other);

    /// <summary>
    /// The active players in slot order.
    /// </summary>
    public IEnumerable<Player> ActivePlayers => players.Where(p => p.Active);

    public override void Start(MatchSetup setup)
    {
        InitNeutral();
        foreach (var p in setup.Players)
        {
            if (!IsSlot(p)) throw new InvalidDataException($"the setup names player {p}; the table has slots 0..{SlotCount - 1}");
            players[p].Init(p, "?", SlotKind.LocalHuman, null, -1, -1, setup.StartResources, _ => { });
        }
    }

    /// <summary>
    /// <c>PlayerTable::UpdateAll</c> S 005bddd0: <see cref="UpdatePlayer"/> for every active slot in order.
    /// </summary>
    public override void Update()
    {
        foreach (var p in players)
            if (p.Active) UpdatePlayer(p);
    }

    /// <summary>
    /// The good amounts of the low-resources warning: 20 for the first cost of the tribe's construction good, 10 less for each
    /// further one, then the tribe's worker tool with 5 (<c>Player::Update</c> S 005bf8a0, players-victory.md §3.9 step 5).
    /// </summary>
    public static IReadOnlyList<(RegistryEntry Good, int Threshold)> LowResourceThresholds(TribeDef tribe)
    {
        var list = new List<(RegistryEntry, int)>();
        int threshold = 20;
        if (tribe.ConstructionGood?.Definition is { } construction)
            foreach (var cost in construction.Costs)
            {
                if (cost.Good?.Entry is { } good) list.Add((good, threshold));
                threshold -= 10;
            }
        if (tribe.WorkerToolGood?.Entry is { } tool) list.Add((tool, 5));
        return list;
    }

    /// <summary>
    /// The soldier count of the low-soldiers warning: the player's building stock cache of every soldier good of the tribe,
    /// both kinds, every level (<c>MilitaryConfig::GetSoldierId</c> over <c>SoldierLevelRange</c>).
    /// </summary>
    public int StockedSoldiers(Player p)
    {
        if (p.Tribe is not { } tribe) return 0;
        var config = World.TryGetSystem<MilitarySystem>(out var military) ? military.Config
            : World.Registry is { } r && r.TryGet(BaseKinds.Config, BaseKinds.MilitaryConfigKey, out var e) && e.Definition is MilitaryConfigDef c ? c : null;
        if (config is null) return 0;
        int sum = 0;
        for (int kind = 0; kind < SoldierTable.Kinds; kind++)
            foreach (int level in SoldierTable.LevelRange(config, tribe, kind, false))
                if (SoldierTable.GetSoldier(config, tribe, kind, level)?.Entry?.Id is { } id) sum += p.Stock.CountOf(id);
        return sum;
    }

    /// <summary>
    /// <c>ai::player::Player::Update</c> S 005bf8a0 (players-victory.md §3.9), after the message timers (frame time, the
    /// presentation's):
    /// <list type="number">
    /// <item><description>the phase steps through 0..21 (<c>phase &lt; 21 ? phase + 1 : 0</c>);</description></item>
    /// <item><description>phase 0: both stock caches recounted (<see cref="VillageSystem.RecountStocks"/>);</description></item>
    /// <item><description>phase 1: the building counts per type, in ascending type id
    /// (<see cref="VillageSystem.CountPlayerBuildingsOfType"/>);</description></item>
    /// <item><description>phase 10 after tick 50 (unsigned): <c>!low resources</c> (type 3, the good's name as argument, no
    /// cell) for every good of <see cref="LowResourceThresholds"/> whose building and mobile counts together are below its
    /// threshold, in that order; then <c>!low soldiers</c> (type 1, empty argument, no cell) when fewer than 5 soldiers are
    /// stocked (<see cref="StockedSoldiers"/>). Each is posted or, when the player has it already, refreshed (its timer back to
    /// 600).</description></item>
    /// </list>
    /// </summary>
    void UpdatePlayer(Player p)
    {
        p.UpdatePhase = p.UpdatePhase < 21 ? p.UpdatePhase + 1 : 0;
        var village = World.TryGetSystem<VillageSystem>(out var v) ? v : null;
        if (p.UpdatePhase == 0) village?.RecountStocks(p);
        if (p.UpdatePhase == 1 && village is not null && World.Registry is { } registry && registry.TryGetKind(BaseKinds.Building, out _))
            foreach (var type in registry.EntriesById(BaseKinds.Building))
                p.BuildingCounts[type.Id] = village.CountPlayerBuildingsOfType(p, type);
        if (p.UpdatePhase != 10 || unchecked((uint)World.Tick) <= 50 || p.TribeDef is not { } tribe) return;
        foreach (var (good, threshold) in LowResourceThresholds(tribe))
        {
            int id = good.Id;
            if (p.Stock.CountOf(id) + p.MobileStock.CountOf(id) < threshold)
                World.Emit(new MessagePosted(p.Index, "!low resources", 3, MapPos.None)
                {
                    Args = new[] { (good.Definition as GoodDef)?.Name ?? good.Key }, Refresh = true,
                });
        }
        if (StockedSoldiers(p) < 5)
            World.Emit(new MessagePosted(p.Index, "!low soldiers", 1, MapPos.None) { Args = new[] { "" }, Refresh = true });
    }

    void InitNeutral()
    {
        var tribe = World.Registry is { } r && r.TryGetKind(BaseKinds.Tribe, out _) ? r.EntriesById(BaseKinds.Tribe).FirstOrDefault() : null;
        Neutral.Init(-1, "Unknown", SlotKind.Closed, tribe, tribe?.Id ?? -1, -1, StartResourceLevels.Low, _ => { });
        NeutralInitialized = true;
    }

    public override void Build(WorldBuildPhase phase, WorldBuild build)
    {
        if (phase == WorldBuildPhase.NewGame) CreatePlayers(build);
    }

    /// <summary>
    /// <c>Game_CreatePlayersFromDescriptor</c> S 005abb60 (re-read 2026-10-16; players-victory.md §3.4) without the shuffle,
    /// which the original never enables:
    /// <list type="number">
    /// <item><description>the start building type: the first building type with depot, casern and territory building, in the
    /// building map's order (ascending signed id);</description></item>
    /// <item><description>all players removed; the start positions in map order;</description></item>
    /// <item><description>map types 0, 3, 100 and 0x67 copy the setup's slots into the map info; types 1 and 0x65 read the
    /// map's own slots, all others the setup's;</description></item>
    /// <item><description>for each start position i (slot i; slots beyond the start positions are never created) whose kind
    /// is not 0: <c>CreatePlayer(i, name, kind, tribe, team, state = start resources)</c>, then its colour;</description></item>
    /// <item><description><c>RevealAllies</c>: every active player spots every active player that is not its enemy;</description></item>
    /// <item><description>for each active slot in order: a computer's AI activated at level 1..3 and, when the slots came
    /// from the setup, renamed to the text key <c>&lt;tribe name&gt;_AI_&lt;level&gt;_&lt;slot&gt;</c>; the start building and
    /// its stock (<see cref="INewPlayerHandler"/>); with the fog of war off, <c>ExploreArea((W/2, H/2), 2·max(W, H))</c>.</description></item>
    /// </list>
    /// </summary>
    void CreatePlayers(WorldBuild build)
    {
        var registry = build.Registry;
        var map = World.System<MapSystem>();
        var info = map.Info;
        var setup = build.Setup;
        var startBuilding = registry.TryGetKind(BaseKinds.Building, out _)
            ? registry.EntriesById(BaseKinds.Building).FirstOrDefault(e => e.Definition is BuildingDef { Depot: true } b
                                                                                    && b.Military.Casern && b.Military.TerritoryBuilding)
            : null;
        if (startBuilding is null) build.Warn("no building type has depot, casern and territory building: the players get no start building");
        RemoveAllPlayers();
        var starts = info.StartPositions;
        if (setup.MapType is 0 or 3 or 100 or 0x67) info.CopySetupFrom(setup.Slots);
        bool fromMap = setup.MapType is 1 or 0x65;
        IReadOnlyList<MatchSlot> slots = fromMap ? info.Slots : setup.Slots;
        if (starts.Count > SlotCount) build.Warn($"the map has {starts.Count} start positions; only the first {SlotCount} have player slots");
        int count = Math.Min(starts.Count, SlotCount);
        MatchSlot SlotAt(int i) => i < slots.Count ? slots[i] : new MatchSlot(Colour: i);
        for (int i = 0; i < count; i++)
        {
            var slot = SlotAt(i);
            if (slot.Kind == SlotKind.Closed) continue;
            RegistryEntry? tribe = null;
            if (slot.Tribe != -1 && !registry.TryGetById(BaseKinds.Tribe, slot.Tribe, out tribe!))
            {
                build.Warn($"slot {i}: the tribe {(uint)slot.Tribe:x8} is not in the registry");
                tribe = null;
            }
            var p = players[i];
            p.Init(i, slot.Name, slot.Kind, tribe, slot.Tribe, slot.Team, setup.StartResources, build.Warn);
            p.ColorIndex = slot.Colour;
            World.Emit(new PlayerAdded(i, p.Name, false, p.Kind, tribe, p.ColorIndex, p.Team));
        }
        RevealAllies();
        var handlers = World.Systems.OfType<INewPlayerHandler>().ToList();
        for (int i = 0; i < count; i++)
        {
            var p = players[i];
            if (!p.Active) continue;
            var start = starts[i];
            if (p.Kind == SlotKind.Computer)
            {
                int raw = SlotAt(i).AiLevel;
                int level = raw switch { 1 => 2, 2 => 3, _ => 1 };
                foreach (var h in handlers) h.ActivateComputer(p, start, level);
                if (!fromMap)
                {
                    p.Rename($"{p.TribeDef?.Name ?? ""}_AI_{raw}_{i}", true);
                    World.Emit(new PlayerRenamed(i, p.Name, true));
                }
            }
            IReadOnlyList<GoodAmount> bonus = p.GetsStartBonus && p.TribeDef is { } t ? t.BonusResources.ToArray() : Array.Empty<GoodAmount>();
            var placement = new PlayerStart(p, start, startBuilding, info.InitialGoodsFor(p.TribeId), bonus);
            foreach (var h in handlers) h.PlaceStart(placement);
            if (setup.RevealMap)
                map.ExploreArea(new MapPos(map.Width / 2, map.Height / 2), 2 * Math.Max(map.Width, map.Height), i);
        }
    }

    /// <summary>
    /// <c>PlayerTable::RemoveAllPlayers</c>: every slot reset (an active one announced as removed).
    /// </summary>
    void RemoveAllPlayers()
    {
        foreach (var p in players)
        {
            if (p.Active) World.Emit(new PlayerRemoved(p.Slot));
            p.Reset();
        }
    }

    /// <summary>
    /// <c>PlayerTable::RevealAllies</c> S 005bdf70: for every ordered pair of distinct active players that are not enemies,
    /// the first spots the second.
    /// </summary>
    void RevealAllies()
    {
        foreach (var a in players)
        {
            if (!a.Active) continue;
            foreach (var b in players)
                if (b.Active && a != b && !a.IsEnemyOf(b)) a.SetSpotted(b.Index);
        }
    }

    /// <summary>
    /// The original's frame (<c>PlayerTable::StoreChecksum</c> S 005bde70): per slot −1 when inactive, else the index and
    /// the player's checksum fields.
    /// </summary>
    public override void WriteChecksum(ChecksumWriter w)
    {
        foreach (var p in players)
        {
            if (!p.Active) { w.Int32(-1); continue; }
            w.Int32(p.Index);
            p.WriteChecksum(w);
        }
    }

    public override void WriteState(ChecksumWriter w)
    {
        w.Bool(NeutralInitialized);
        foreach (var p in players)
        {
            if (!p.Active) { w.Int32(-1); continue; }
            w.Int32(p.Index);
            p.WriteState(w);
        }
    }
}
