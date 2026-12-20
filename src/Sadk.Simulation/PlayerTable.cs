using Sadk.Engine;
using Core.Game.Map;
using Core.Game.Military;
using Core.Game.Village;
using Sadk.Engine.Content;
using Sadk.Engine.Registry;
using Sadk.Engine.Simulation;

namespace Core.Game;

/// <summary>
/// The player table (<c>ai::player::PlayerTable</c>, eight slots of 0xf0 bytes and the neutral player, players-victory.md
/// §2.1) as step 3 of the tick (§4; <c>PlayerTable::UpdateAll</c> S 005bddd0 from <c>NLogic::System::Update</c> S 00527070 after
/// the street planners and before the village: each active player's <see cref="UpdatePlayer"/>, slot 0..7). A new game creates
/// the players from the setup in the world build's
/// <see cref="WorldBuildPhase.NewGame"/> phase; a world without a map activates the setup's <see cref="MatchSetup.Players"/>.
/// </summary>
[ModApi]
[SimSystem("core.game.players", After = "core.game.streetplanners")]
public sealed partial class PlayerTable : SimSystem, IPlayersView, IPlayerContactsView
{
    /// <summary>
    /// The simulation's player slots (<c>NLogic::System::ctor</c> S 00528360: street planners, player table and victory
    /// conditions are eight each).
    /// </summary>
    public static int SlotCount => 8;

    readonly Player[] players = Enumerable.Range(0, SlotCount).Select(i => new Player(i)).ToArray();

    // the warnings' one empty argument, shared by every post (a read-only list: no post can change it)
    static readonly IReadOnlyList<string> EmptyArgument = [""];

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

    /// <summary>
    /// <c>PlayerTable::HasEnemyOf</c> S 005bdf30: an active player entry that is an enemy of the player (false for an index that
    /// is not a slot).
    /// </summary>
    public bool HasEnemyOf(int player)
    {
        if (!IsSlot(player)) return false;
        var owner = players[player];
        for (int i = 0; i < SlotCount; i++)
            if (players[i].Active && players[i].IsEnemyOf(owner)) return true;
        return false;
    }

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
            : World.Config<MilitaryConfigDef>(BaseKinds.MilitaryConfigKey);
        if (config is null) return 0;
        int sum = 0;
        for (int kind = 0; kind < SoldierTable.KindCount(config); kind++)
            for (int level = SoldierTable.GetMaxSoldierLevel(config, tribe, kind); level >= 0; level--)   // SoldierTable.LevelRange, descending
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
            World.Emit(new MessagePosted(p.Index, "!low soldiers", 1, MapPos.None) { Args = EmptyArgument, Refresh = true });
    }

    void InitNeutral()
    {
        var tribe = World.Registry is { } r && r.TryGetKind(BaseKinds.Tribe, out _) && r.EntriesById(BaseKinds.Tribe) is [var first, ..] ? first : null;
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
    /// <item><description>for each active slot in order: a computer's AI activated with the profile of its slot's level
    /// (the original's level 0..2 → profile 1..3; the remake's levels are data, <see cref="AiLevels.ProfileId"/>) and, when the
    /// slots came from the setup, renamed to the text key <c>&lt;tribe name&gt;_AI_&lt;level&gt;_&lt;slot&gt;</c>; the start building and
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
        var chosen = WithFixedTribes(setup.Slots, build, info);
        if (setup.MapType is MapTypes.FreeGame or MapTypes.UserMap or MapTypes.FreeGameAlias or MapTypes.UserMapAlias) info.CopySetupFrom(chosen);
        bool fromMap = setup.MapType is MapTypes.Campaign or MapTypes.CampaignA2m;
        IReadOnlyList<MatchSlot> slots = fromMap ? info.Slots : chosen;
        if (starts.Count > SlotCount) build.Warn($"the map has {starts.Count} start positions; only the first {SlotCount} have player slots");
        int count = Math.Min(starts.Count, SlotCount);
        MatchSlot SlotAt(int i) => i < slots.Count ? slots[i] : new MatchSlot(Colour: i);
        // the remake's own: the original creates such a player without a people (CreatePlayer), who can build nothing
        var missing = Enumerable.Range(0, count).Select(i => (Slot: i, Data: SlotAt(i)))
            .Where(s => s.Data.Kind != SlotKind.Closed && s.Data.Tribe != -1 && !registry.TryGetById(BaseKinds.Tribe, s.Data.Tribe, out _))
            .Select(s => (s.Slot, s.Data.Tribe)).ToList();
        if (missing.Count > 0) throw new MissingTribeException(missing);
        for (int i = 0; i < count; i++)
        {
            var slot = SlotAt(i);
            if (slot.Kind == SlotKind.Closed) continue;
            var tribe = slot.Tribe != -1 && registry.TryGetById(BaseKinds.Tribe, slot.Tribe, out var t0) ? t0 : null;
            var p = players[i];
            p.Init(i, slot.Name, slot.Kind, tribe, slot.Tribe, slot.Team, setup.StartResources, build.Warn);
            p.ColorIndex = slot.Colour;
            World.Emit(new PlayerAdded(i, p.Name, false, p.Kind, tribe, p.ColorIndex, p.Team));
        }
        RevealAllies();
        var handlers = World.Systems.OfType<INewPlayerHandler>().ToList();
        var village = World.TryGetSystem<VillageSystem>(out var v) ? v : null;
        for (int i = 0; i < count; i++)
        {
            var p = players[i];
            if (!p.Active) continue;
            // the remake's own: a player whose headquarters the map has (its section core.game.buildings) starts there
            var start = village?.MapHeadquarters(i) ?? starts[i];
            if (p.Kind == SlotKind.Computer)
            {
                int raw = SlotAt(i).AiLevel;
                int profile = AiLevels.ProfileId(registry, raw);
                foreach (var h in handlers) h.ActivateComputer(p, start, profile);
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
    /// The setup's slots, each slot whose tribe the map fixes (<see cref="FixedTribes"/>) with the map's: the remake's own rule. A
    /// player for whom the setup named another is said among the build's warnings (a slot list or an intent asked for it; the setup
    /// screens show the map's).
    /// </summary>
    static IReadOnlyList<MatchSlot> WithFixedTribes(IReadOnlyList<MatchSlot> setup, WorldBuild build, MapInfoState info)
    {
        if (info.FixedTribeSlots.Count == 0) return setup;
        var slots = setup.ToArray();
        foreach (int i in info.FixedTribeSlots)
        {
            if (i >= slots.Length || info.Slots[i].Tribe is not (var tribe and not -1) || tribe == slots[i].Tribe) continue;
            if (slots[i].Kind != SlotKind.Closed && slots[i].Tribe != -1 && i < info.StartPositions.Count)
                build.Warn($"slot {i}: the map fixes its tribe to {Name(tribe)}; the setup's {Name(slots[i].Tribe)} is not used");
            slots[i] = slots[i] with { Tribe = tribe };
        }
        return slots;

        string Name(int tribe) => build.Registry.TryGetById(BaseKinds.Tribe, tribe, out var e) ? e.Key : $"{(uint)tribe:x8}";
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
}
