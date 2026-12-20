using Core.Game.AI.Construction;
using Core.Game.AI.Sacrifices;
using Core.Game.Military;
using Core.Game.AI.Needs;
using Core.Game.Map;
using Core.Game.Statistics;
using Core.Game.Village;
using Sadk.Engine.Content;
using Sadk.Engine.Simulation;

namespace Core.Game.AI;

/// <summary>
/// <c>NAI::Player</c> (0xd4, ctor S 00584870; ai-player.md §2.1): one computer player with its building mirror, needs,
/// productions, harbours, cells and modules. The modules are partial pieces: the cells, needs and construction pipeline
/// (here and in <c>Needs/</c>, <c>Construction/</c>), the streets (<c>Streets/</c>), the expansion with the military and
/// resource maps (<c>Expansion/</c>) and the economy controls (<c>Economy/</c>).
/// </summary>
public sealed partial class AiPlayer
{
    internal AiPlayer(ComputerPlayerSystem system, int slot)
    {
        System = system;
        Slot = slot;
        Cells = new CellSystem(this);
        Construction = new ConstructionSystem(this);
        NeedCreation = new NeedCreation(this);
        NeedsArrangement = new NeedsArrangement(this);
        NeedsConstruction = new NeedsConstruction(this);
        CreateExpansionModules();
        CreateEconomyModules();
        SacrificeManager = new AiSacrificeManager(this);
    }

    public ComputerPlayerSystem System { get; }

    public int Slot { get; }

    public World World => System.World;

    public AiData Data => System.Data;

    public MapSystem Map => System.Map;

    public VillageSystem Village => System.Village;

    /// <summary>
    /// +0x04: the game player of the slot.
    /// </summary>
    public Player GamePlayer => System.Players[Slot];

    public TribeDef? Tribe => GamePlayer.TribeDef;

    /// <summary>
    /// +0x0c: the profile; null when the registry has none with the key.
    /// </summary>
    public AiProfileDef? Profile
    {
        get => profile;
        private set
        {
            profile = value;
            Periods = value?.Periods ?? new AiPeriodsSection();
            BuildOrder = value?.BuildOrder ?? new AiBuildOrderSection();
            Orders = value?.Orders ?? new AiOrdersSection();
            Limits = value?.Limits ?? new AiLimitsSection();
        }
    }

    AiProfileDef? profile;

    /// <summary>
    /// The periods of this player's work (<see cref="AiProfileDef.Periods"/>; the executable's without a profile).
    /// </summary>
    public AiPeriodsSection Periods { get; private set; } = new();

    /// <summary>
    /// The times of this player's build-order stages (<see cref="AiProfileDef.BuildOrder"/>; the executable's without a profile).
    /// </summary>
    public AiBuildOrderSection BuildOrder { get; private set; } = new();

    /// <summary>
    /// The priorities and radii of this player's construction requests (<see cref="AiProfileDef.Orders"/>; the executable's
    /// without a profile).
    /// </summary>
    public AiOrdersSection Orders { get; private set; } = new();

    /// <summary>
    /// The limits inside this player's tasks (<see cref="AiProfileDef.Limits"/>; the executable's without a profile).
    /// </summary>
    public AiLimitsSection Limits { get; private set; } = new();

    /// <summary>
    /// Whether work of <paramref name="period"/> ticks falls on the player's tick <paramref name="t"/> (the original's
    /// <c>t % n == 0</c>; a period of 0 or less never).
    /// </summary>
    internal static bool Due(uint t, int period) => period > 0 && t % (uint)period == 0;

    /// <summary>
    /// The profile's original id (the stored <c>profile id</c>, −1 for none).
    /// </summary>
    public int ProfileId { get; private set; } = -1;

    /// <summary>
    /// +0x10 <c>bActive</c>.
    /// </summary>
    public bool Active { get; private set; }

    /// <summary>
    /// +0xd0 <c>bEnabled</c>: cleared when the headquarters is lost.
    /// </summary>
    public bool Enabled { get; internal set; }

    /// <summary>
    /// The start position and its continent (+0x90).
    /// </summary>
    public MapPos Start { get; private set; } = MapPos.None;

    public int StartContinentId { get; private set; } = -1;

    /// <summary>
    /// The switches of §2.5 (+0x94..+0x9c), all set by <c>Activate</c>.
    /// </summary>
    public bool ExpansionEnabled, CoinProductionEnabled, NeedsEnabled, SacrificesEnabled, CatapultsLocalEnabled, WaterStreets,
        ShipConstructionEnabled, ForestingEnabled, AttackAllowed;

    /// <summary>
    /// <c>Casern.placementEnabled</c> (MilitarySystem +0x268): set when need creation reaches stage 2 (§3.3); the casern
    /// placement itself is the military half (§3.10).
    /// </summary>
    public bool CasernPlacementEnabled { get; internal set; }

    /// <summary>
    /// +0xb0 and +0xc0: the script's forbidden harbour positions and attack exclusions.
    /// </summary>
    public List<MapPos> ForbiddenHarborPositions { get; } = new();

    public List<int> EnemyExclusions { get; } = new();

    /// <summary>
    /// +0x30: the building mirror by Unique.
    /// </summary>
    /// <remarks>
    /// The original's maps by Unique are sorted lists here: the same entries in the same order, which the checksum walks by
    /// index without allocating at every net tick.
    /// </remarks>
    public SortedList<EntityId, AiBuilding> Buildings { get; } = new();

    /// <summary>
    /// +0x3c <c>needsA</c> (plain goods) and +0x48 <c>needsB</c> (group goods, good type 3), by Unique.
    /// </summary>
    public SortedList<EntityId, AiNeed> NeedsA { get; } = new();

    /// <inheritdoc cref="NeedsA"/>
    public SortedList<EntityId, AiNeed> NeedsB { get; } = new();

    /// <summary>
    /// +0x54: the productions by Unique.
    /// </summary>
    public SortedList<EntityId, AiProduction> Productions { get; } = new();

    /// <summary>
    /// The harbours by Unique.
    /// </summary>
    public SortedList<EntityId, AiHarbor> Harbors { get; } = new();

    public CellSystem Cells { get; }

    public ConstructionSystem Construction { get; }

    public NeedCreation NeedCreation { get; }

    public NeedsArrangement NeedsArrangement { get; }

    public NeedsConstruction NeedsConstruction { get; }

    /// <summary>
    /// The sacrifice manager (<c>ai::ai::AiSacrificeManager</c>, ctor S 00589c00), run by row 14 of the AI tick
    /// (<see cref="AiTaskNames.Sacrifices"/>).
    /// </summary>
    public AiSacrificeManager SacrificeManager { get; }

    /// <summary>
    /// The game time in seconds (<c>GameSystem.nextTickTime</c>).
    /// </summary>
    public float Now => System.Now;

    /// <summary>
    /// <c>Player::Activate</c> S 00582870: start position and continent, the profile, every module activated and the order
    /// owners registered (<see cref="ConstructionSystem.RegisterOrderOwners"/>: ForesterConstruction, ShipConstruction,
    /// ConstructionHunter, NeedsConstruction, CellDepotCreation, CellClearing, MilitaryBuildingCreation, CatapultConstruction,
    /// Casern, then the profile's), the two resource annotation grids, all switches 1, <c>waterStreets</c> from the profile.
    /// [decision: closed — the player's activation, deactivation and load call it in the original's order (AiPlayer.Activate, Deactivate, Load)]
    /// </summary>
    internal void Activate(MapPos start, int profileKey)
    {
        Start = start;
        StartContinentId = Map.InMap(start) ? Map.ContinentAt(start) : -1;
        Profile = Data.Profile(profileKey);
        ProfileId = Profile is null ? -1 : profileKey;
        Construction.Activate();
        NeedsArrangement.Active = true;
        NeedsConstruction.Activate();
        ActivateTerritory();
        Cells.Activate();
        ActivateExpansion();
        ActivateEconomy();
        NeedCreation.Activate();
        ActivateConquered();
        ExpansionEnabled = CoinProductionEnabled = NeedsEnabled = SacrificesEnabled = CatapultsLocalEnabled = true;
        WaterStreets = Profile?.WaterStreets ?? true;
        ShipConstructionEnabled = ForestingEnabled = AttackAllowed = true;
        Construction.RegisterOrderOwners();
        Enabled = true;
        Active = true;
    }

    /// <summary>
    /// <c>Player::Deactivate</c> S 005839a0 (the map scripts' <c>logic.ai_disable</c>): every need, production, building mirror, cell and harbour dropped; the player's
    /// buildings stay in the world.
    /// </summary>
    [Sadk.Engine.ModApi]
    public void Deactivate()
    {
        foreach (var b in Buildings.Values.ToList()) ShutdownBuilding(b);
        Buildings.Clear();
        foreach (var n in NeedsA.Values.Concat(NeedsB.Values).ToList()) ShutdownNeed(n);
        NeedsA.Clear();
        NeedsB.Clear();
        Productions.Clear();
        Harbors.Clear();
        Cells.Clear();
        DeactivateExpansion();
        DeactivateEconomy();
        Active = false;
    }

    // ── Needs and productions ─────────────────────────────────────────────────────────────────────────────────────

    /// <summary>
    /// A good's type is 3 ("EitherGroup").
    /// </summary>
    public bool IsGroup(int good) => Data.Good(good)?.Type == GoodType.EitherGroup;

    /// <summary>
    /// <c>PropertyGroupIter</c> (<c>Init</c> S 007767c0, <c>Next</c> S 00776690): the goods of the player's tribe list, in
    /// script order, of which the group good's cost list holds a positive amount. A struct walked by <c>foreach</c>, as the AI
    /// asks it for every group need it counts or places: no iterator object a question.
    /// </summary>
    public GroupMemberList GroupMembers(int group)
    {
        var g = Data.Good(group);
        return g is null || Tribe is not { } t ? default : new GroupMemberList(g, Data.GoodsOf(t));
    }

    /// <summary>
    /// The members of a group good (<see cref="GroupMembers"/>): the tribe's goods in script order of which the group's cost
    /// list holds a positive amount; empty when the good or the tribe is unknown.
    /// </summary>
    public readonly struct GroupMemberList
    {
        readonly GoodDef? group;
        readonly int[]? goods;

        internal GroupMemberList(GoodDef group, int[] goods)
        {
            this.group = group;
            this.goods = goods;
        }

        /// <summary>
        /// The members in the tribe's script order.
        /// </summary>
        public Enumerator GetEnumerator() => new(group, goods);

        /// <summary>
        /// Whether the good is a member.
        /// </summary>
        public bool Contains(int good)
        {
            foreach (int m in this)
                if (m == good) return true;
            return false;
        }

        /// <summary>
        /// The walk over the tribe's goods that yields the members.
        /// </summary>
        public struct Enumerator
        {
            readonly GoodDef? group;
            readonly int[]? goods;
            int index;

            internal Enumerator(GoodDef? group, int[]? goods)
            {
                this.group = group;
                this.goods = goods;
                index = -1;
            }

            /// <summary>
            /// The member at the walk's place.
            /// </summary>
            public readonly int Current => goods![index];

            /// <summary>
            /// Steps to the next member; false at the end.
            /// </summary>
            public bool MoveNext()
            {
                if (goods is null) return false;
                while (++index < goods.Length)
                    if (IsCostOf(group!, goods[index])) return true;
                return false;
            }
        }
    }

    // whether a good is in a group good's cost list with an amount (a member of the group); by index, as the AI asks often
    static bool IsCostOf(GoodDef group, int good)
    {
        var costs = group.Costs;
        for (int i = 0; i < costs.Count; i++)
            if (AiData.IdOf(costs[i].Good) == good && costs[i].Amount > 0) return true;
        return false;
    }

    /// <summary>
    /// <c>Player::AddNeed(good)</c> S 005841e0: a new need (one Unique), active, into <c>needsB</c> for a group good, else
    /// <c>needsA</c>.
    /// </summary>
    public AiNeed AddNeed(int good)
    {
        var def = Data.Good(good);
        var n = new AiNeed
        {
            Id = World.Ids.NewId(), GoodId = good, EnableDeposits = def?.EnableDeposits ?? false, EnableFields = def?.EnableFields ?? false,
        };
        n.Active = true;
        (def?.Type == GoodType.EitherGroup ? NeedsB : NeedsA)[n.Id] = n;
        return n;
    }

    /// <summary>
    /// <c>Player::RemoveNeed</c>: <c>Need::Shutdown</c> S 005971d0, then out of its map.
    /// </summary>
    public void RemoveNeed(AiNeed n)
    {
        ShutdownNeed(n);
        NeedsA.Remove(n.Id);
        NeedsB.Remove(n.Id);
    }

    /// <summary>
    /// <c>Need::Shutdown</c> S 005971d0: the resource claim released, out of its cell and its building, off the resource
    /// system's queue, the group links broken, inactive.
    /// [decision: closed — the player's mirror of the village, kept by the village's events in the original's order; a call out of that order breaks its links]
    /// </summary>
    void ShutdownNeed(AiNeed n)
    {
        if (n.ResourcePos.X >= 0) ReleaseResourceClaim(n);
        if (n.Cell is { } c) UnlinkNeedCell(n, c);
        if (n.Building is { } b) UnlinkBuildingNeed(b, n);
        if (n.PlacementPending) DequeueResourceNeed(n);
        if (n.Child is { } child) { n.Child = null; child.Parent = null; }
        if (n.Parent is { } parent) { parent.Child = null; n.Parent = null; }
        n.Active = false;
    }

    /// <summary>
    /// <c>NAI_UnlinkNeedResourceCell</c>: the claim on the resource annotation released (Expansion/).
    /// </summary>
    internal void ReleaseResourceClaim(AiNeed n)
    {
        ReleaseClaim(n);
        n.ResourcePos = GridPos.None;
    }

    /// <summary>
    /// <c>NAI_UnlinkNeedResourceSystem</c>: off the resource system's queue (Expansion/).
    /// </summary>
    internal void DequeueResourceNeed(AiNeed n)
    {
        Dequeue(n);
        n.PlacementPending = false;
    }

    /// <summary>
    /// <c>Player::AddProduction(good)</c> S 00584290: a new production (one Unique), active.
    /// </summary>
    public AiProduction AddProduction(int good)
    {
        var p = new AiProduction { Id = World.Ids.NewId(), GoodId = good, Active = true };
        Productions[p.Id] = p;
        return p;
    }

    /// <summary>
    /// <c>Player::FindNeedOfTypeWithoutBuilding</c> S 00582f30: the first need of the good without a building, <c>needsA</c>
    /// first, then <c>needsB</c>.
    /// </summary>
    public AiNeed? FindNeedOfTypeWithoutBuilding(int good) => NeedWithoutBuilding(NeedsA, good) ?? NeedWithoutBuilding(NeedsB, good);

    // the first need of the good without a building, in Unique order (by index: no closure, no enumerator)
    static AiNeed? NeedWithoutBuilding(SortedList<EntityId, AiNeed> needs, int good)
    {
        for (int i = 0; i < needs.Count; i++)
            if (needs.GetValueAtIndex(i) is { } n && n.GoodId == good && n.Building is null) return n;
        return null;
    }

    /// <summary>
    /// <c>NAI::Building::RequestMissingInputs</c> S 005969e0: a building that produces in slot 0 and requests its recipe (not
    /// <c>IgnoreGoodCosts</c>, or the hunting mode 7) gets, for every good of its product's recipe (<c>GoodProperty+0x04</c>, in
    /// order) its input stock holds none of, the first need of that good without a building
    /// (<see cref="FindNeedOfTypeWithoutBuilding"/>) or a new one (<see cref="AddNeed"/>) attached.
    /// </summary>
    public void RequestMissingInputs(AiBuilding building)
    {
        // [deviation: crash] S 005969e0: the original resolves the village building unchecked
        if (building.Village is not { } v) return;
        var def = v.Definition;
        if (!AiData.HasProduct(def, 0) || (def.Production.IgnoreGoodCosts && def.Production.WorkingMode != BuildingWorkingMode.Hunting)) return;
        if (Data.Good(AiData.Product(def, 0).Good) is not { } product) return;
        foreach (var cost in product.Costs)
        {
            int good = AiData.IdOf(cost.Good);
            if (cost.Good?.Entry is { } entry && v.InputStock.GetCount(entry) != 0) continue;
            var need = FindNeedOfTypeWithoutBuilding(good) ?? AddNeed(good);
            LinkBuildingNeed(building, need);
        }
    }

    /// <summary>
    /// <c>Player::CountNeedsOfType</c> S 00582c90: the needs of a good over <c>needsA</c> and <c>needsB</c>.
    /// </summary>
    public int CountNeedsOfType(int good) => CountNeeds(NeedsA, good) + CountNeeds(NeedsB, good);

    static int CountNeeds(SortedList<EntityId, AiNeed> needs, int good)
    {
        int n = 0;
        for (int i = 0; i < needs.Count; i++)
            if (needs.GetValueAtIndex(i).GoodId == good) n++;
        return n;
    }

    /// <summary>
    /// <c>Player::CountProductionsOfType</c> S 00582d90: the productions of a good (+0x18).
    /// </summary>
    public int CountProductionsOfType(int good)
    {
        var all = Productions.Values;
        int n = 0;
        for (int i = 0; i < all.Count; i++)
            if (all[i].GoodId == good) n++;
        return n;
    }

    /// <summary>
    /// A new need of <paramref name="good"/> (<see cref="AddNeed"/>), attached to the first depot of the player's first AI cell
    /// when that cell has one (the cell's +0x38 list, resolved; <c>NAI_LinkBuildingNeed</c> S 00597860), as the weapon and coin
    /// production and the sacrifice site planner add theirs.
    /// </summary>
    public AiNeed AddNeedAtFirstDepot(int good)
    {
        // the original takes the first cell unchecked; the AI tick runs its callers only with cells (AiTaskNames.Cells)
        var depot = Cells.All.Count > 0 && Cells.All[0].Depots.Count > 0 ? Cells.All[0].Depots[0] : null;
        var need = AddNeed(good);
        if (depot is not null) LinkBuildingNeed(depot, need);
        return need;
    }

    /// <summary>
    /// <c>AiPlayer_HasSpottedEnemy</c> S 0059e780: an active enemy (<see cref="IsEnemy"/>) the game player has spotted.
    /// </summary>
    public bool HasSpottedEnemy()
    {
        for (int i = 0; i < PlayerTable.SlotCount; i++)
            if (System.Players[i].Active && IsEnemy(i) && GamePlayer.HasSpotted(i)) return true;
        return false;
    }

    /// <summary>
    /// <c>NAI_LinkNeedProduction</c> S 00597ae0.
    /// [decision: closed — the player's mirror of the village, kept by the village's events in the original's order; a call out of that order breaks its links]
    /// </summary>
    internal static void LinkNeedProduction(AiNeed n, AiProduction p)
    {
        n.Production = p;
        p.ServedNeed = n;
    }

    /// <summary>
    /// <c>NAI_LinkBuildingNeed</c> S 00597860.
    /// [decision: closed — the player's mirror of the village, kept by the village's events in the original's order; a call out of that order breaks its links]
    /// </summary>
    internal static void LinkBuildingNeed(AiBuilding b, AiNeed n)
    {
        b.Needs.Add(n);
        n.Building = b;
    }

    internal static void UnlinkBuildingNeed(AiBuilding b, AiNeed n)
    {
        b.Needs.Remove(n);
        n.Building = null;
    }

    /// <summary>
    /// <c>NAI_LinkNeedCell</c> S 00597a00: the need's cell set, then <c>Cell::AddNeed</c>.
    /// [decision: closed — the player's mirror of the village, kept by the village's events in the original's order; a call out of that order breaks its links]
    /// </summary>
    internal static void LinkNeedCell(AiNeed n, AiCell c)
    {
        n.Cell = c;
        c.AddNeed(n);
    }

    internal static void UnlinkNeedCell(AiNeed n, AiCell c)
    {
        c.RemoveNeed(n);
        n.Cell = null;
    }

    /// <summary>
    /// The player's stock of a good (gamePlayer +0x34, <c>pStock</c>).
    /// </summary>
    public int Stock(int good) => GamePlayer.Stock.CountOf(good);

    /// <summary>
    /// <c>NAI::Cell::GetMinDistanceToEnemyMilitary</c> S 005956a0: with military buildings in the cell, the smallest cached
    /// enemy distance (<c>Military +0x5c</c>, <see cref="Core.Game.Military.MilitaryComponent.EnemyDistanceA"/>) of those whose
    /// territory updater is active, <c>0x7fffffff</c> when none is; without any,
    /// <c>MinDistanceToEnemyMilitaryBuilding(centre, player, 1, 1)</c>.
    /// </summary>
    public int MinDistanceToEnemyMilitary(AiCell cell)
    {
        if (cell.Military.Count == 0) return System.MinDistanceToEnemyMilitary(cell.Centre, Slot);
        int best = int.MaxValue;
        foreach (var b in cell.Military)
            if (b.Village is { TerritoryActive: true } v && v.Military.EnemyDistanceA < best) best = v.Military.EnemyDistanceA;
        return best;
    }

    /// <summary>
    /// <c>NAI::Player::IsGoodStockBelowMargin(good, margin)</c> S 005824d0: the stock of the good is below <c>margin + 40</c>
    /// (<see cref="AiLimitsSection.StockMargin"/>), halved (integer) when an AI cell holds an object of the good
    /// (<c>CellSystem::AnyCellHasObjectOfType</c> S 0058ac60).
    /// </summary>
    public bool IsGoodStockBelowMargin(int good, int margin)
    {
        int threshold = margin + Limits.StockMargin;
        var cells = Cells.All;
        for (int i = 0; i < cells.Count; i++)
            if (cells[i].CountObjectsOfType(good) > 0)
            {
                threshold /= 2;
                break;
            }
        return Stock(good) < threshold;
    }

    /// <summary>
    /// <c>Player_CountStockedSoldiersOfClass</c> for kind 0 and 1 (S 005327c0, S 005324d0): the player's stocked soldier goods
    /// of every level of both kinds.
    /// </summary>
    public int StockedSoldiers()
    {
        var config = System.MilitaryConfig;
        if (config is null || Tribe?.Entry is not { } tribe) return 0;
        int sum = 0;
        for (int kind = 0; kind < SoldierTable.KindCount(config); kind++)
            foreach (int level in SoldierTable.LevelRange(config, tribe, kind, true))
                if (SoldierTable.GetSoldier(config, tribe, kind, level)?.Entry?.Id is { } id) sum += Stock(id);
        return sum;
    }

    /// <summary>
    /// The second stock (gamePlayer +0xa0, <c>pMobileStock</c>).
    /// </summary>
    public int MobileStock(int good) => GamePlayer.MobileStock.CountOf(good);

    /// <summary>
    /// <c>Stock::HasAll</c> on the player's stock for a set of good amounts.
    /// </summary>
    public bool StockHasAll(Dictionary<int, int> set) => set.All(kv => kv.Key == -1 || Stock(kv.Key) >= kv.Value);

    /// <summary>
    /// <see cref="StockHasAll"/> of <see cref="AiData.CostSet"/>(<paramref name="type"/>, <paramref name="times"/>) without the
    /// set: every good of the two cost lists has in stock its amounts of both lists summed, times <paramref name="times"/>. The
    /// AI asks it each step of a construction order and of an expansion.
    /// </summary>
    public bool StockHasCost(BuildingDef type, int times)
    {
        var frame = type.Construction.FrameCost;
        var cost = type.Construction.Cost;
        return HasAllOf(frame) && HasAllOf(cost);

        bool HasAllOf(GoodAmountList list)
        {
            foreach (var c in list)
            {
                int id = AiData.IdOf(c.Good);
                if (id != -1 && Stock(id) < (AmountOf(frame, id) + AmountOf(cost, id)) * times) return false;
            }
            return true;
        }

        static int AmountOf(GoodAmountList list, int id)
        {
            int sum = 0;
            foreach (var c in list)
                if (AiData.IdOf(c.Good) == id) sum += c.Amount;
            return sum;
        }
    }

    /// <summary>
    /// The tribe's worker tool (<c>workerToolGoodId</c>, +0xbc).
    /// </summary>
    public int ToolGood => Tribe is { } t ? AiData.IdOf(t.WorkerToolGood) : -1;

    /// <summary>
    /// <c>PlayerStatistics.regionSize</c> (+0xa4): the owned cells of the last territory sample.
    /// </summary>
    public int Territory => World.TryGetSystem<StatisticsSystem>(out var s) && s.Initialized ? s[Slot].RegionSize : 0;
}
