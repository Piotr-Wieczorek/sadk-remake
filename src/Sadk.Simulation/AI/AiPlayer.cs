using Core.Game.AI.Construction;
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
    public AiProfileDef? Profile { get; private set; }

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
    /// +0xb0 and +0xc0: the script's forbidden harbour positions and attack exclusions.
    /// </summary>
    public List<MapPos> ForbiddenHarborPositions { get; } = new();

    public List<int> EnemyExclusions { get; } = new();

    /// <summary>
    /// +0x30: the building mirror by Unique.
    /// </summary>
    public SortedDictionary<EntityId, AiBuilding> Buildings { get; } = new();

    /// <summary>
    /// +0x3c <c>needsA</c> (plain goods) and +0x48 <c>needsB</c> (group goods, good type 3), by Unique.
    /// </summary>
    public SortedDictionary<EntityId, AiNeed> NeedsA { get; } = new();

    /// <inheritdoc cref="NeedsA"/>
    public SortedDictionary<EntityId, AiNeed> NeedsB { get; } = new();

    /// <summary>
    /// +0x54: the productions by Unique.
    /// </summary>
    public SortedDictionary<EntityId, AiProduction> Productions { get; } = new();

    /// <summary>
    /// The harbours by Unique.
    /// </summary>
    public SortedDictionary<EntityId, AiHarbor> Harbors { get; } = new();

    public CellSystem Cells { get; }

    public ConstructionSystem Construction { get; }

    public NeedCreation NeedCreation { get; }

    public NeedsArrangement NeedsArrangement { get; }

    public NeedsConstruction NeedsConstruction { get; }

    /// <summary>
    /// The game time in seconds (<c>GameSystem.nextTickTime</c>).
    /// </summary>
    public float Now => System.Now;

    /// <summary>
    /// TerritoryMap, ResourceSystem, ExpansionSystem, MilitaryBuildingCreation, ConqueredContinents, the resource annotation
    /// grids (Expansion/).
    /// </summary>
    partial void CreateExpansionModules();

    /// <summary>
    /// DestructionSystem, LockSmith, FoodArrangement, GoodsArrangement, ProductionControl, CellDepotCreation, CellClearing
    /// (Economy/).
    /// </summary>
    partial void CreateEconomyModules();

    /// <summary>
    /// <c>Player::Activate</c> S 00582870: start position and continent, the profile, every module activated and the order
    /// owners registered (ForesterConstruction, ShipConstruction, ConstructionHunter by the construction system's own
    /// <c>Activate</c>, then NeedsConstruction, CellDepotCreation, CellClearing, MilitaryBuildingCreation,
    /// CatapultConstruction, Casern), the two resource annotation grids, all switches 1, <c>waterStreets</c> from the profile.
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
        Construction.RegisterOrderOwner(NeedsConstruction);
        ActivateTerritory();
        Cells.Activate();
        RegisterCellOwners();
        ActivateExpansion();
        ActivateEconomy();
        NeedCreation.Activate();
        ActivateConquered();
        ExpansionEnabled = CoinProductionEnabled = NeedsEnabled = SacrificesEnabled = CatapultsLocalEnabled = true;
        WaterStreets = Profile?.WaterStreets ?? true;
        ShipConstructionEnabled = ForestingEnabled = AttackAllowed = true;
        Enabled = true;
        Active = true;
    }

    /// <summary>
    /// <c>TerritoryMap::Initialize</c> (Expansion/).
    /// </summary>
    partial void ActivateTerritory();

    /// <summary>
    /// CellDepotCreation and CellClearing registered as order owners, in this order (Economy/).
    /// </summary>
    partial void RegisterCellOwners();

    /// <summary>
    /// ExpansionSystem, MilitaryBuildingCreation (registered as an order owner; CatapultConstruction and Casern follow with the
    /// military half), ResourceSystem, ResourceMapAdds and LowResResourceMapAdds made and initialised (Expansion/).
    /// </summary>
    partial void ActivateExpansion();

    /// <summary>
    /// DestructionSystem, LockSmith, FoodArrangement, GoodsArrangement, ProductionControl (Economy/).
    /// </summary>
    partial void ActivateEconomy();

    /// <summary>
    /// ConqueredContinents (Expansion/); the sacrifice manager follows with the military half.
    /// </summary>
    partial void ActivateConquered();

    /// <summary>
    /// <c>Player::Deactivate</c> S 005839a0: every need, production, building mirror, cell and harbour dropped; the player's
    /// buildings stay in the world.
    /// </summary>
    internal void Deactivate()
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

    partial void DeactivateExpansion();

    partial void DeactivateEconomy();

    /// <summary>
    /// <c>Player::Update(tick)</c> S 00582af0 (§4): nothing while not enabled; with <c>t = tick + 5 · index</c> (unsigned)
    /// arrangement (13), selection (17), the cells (every tick), then, only with at least one cell: resource system (23),
    /// expansion, military, construction, destruction (every tick), need creation (47), locksmith (337), food and goods
    /// arrangement (643), production control (67), conquered continents (1323), sacrifices (647, with the switch).
    /// </summary>
    internal void Update(int tick)
    {
        if (!Enabled) return;
        uint t = unchecked((uint)(tick + GamePlayer.Index * 5));
        if (t % 13 == 0) NeedsArrangement.Update();
        if (t % 17 == 0) NeedsConstruction.SelectConstruction();
        Cells.Update(t);
        if (Cells.All.Count == 0) return;
        UpdateExpansion(t);
        UpdateMilitary(t);
        Construction.Tick(t);
        UpdateDestruction(t);
        if (t % 47 == 0) NeedCreation.Update();
        UpdateEconomy(t);
        UpdateConquered(t);
    }

    /// <summary>
    /// Rows 4 and 5 of §4: the resource system (23) and the expansion system.
    /// </summary>
    partial void UpdateExpansion(uint t);

    /// <summary>
    /// Row 6 of §4: <c>MilitarySystem::Update</c> S 00585380 (MilitaryBuildingCreation 311 in Expansion/, the attack system, the
    /// attack watches and the limiter in Military/; [TODO] S 00585380: the soldier, weapon, coin, catapult, upgrade and casern
    /// modules are not ported).
    /// </summary>
    partial void UpdateMilitary(uint t);

    /// <summary>
    /// Row 8 of §4: <c>DestructionSystem::Update</c>.
    /// </summary>
    partial void UpdateDestruction(uint t);

    /// <summary>
    /// Rows 10 to 12 of §4 after need creation: locksmith (337), food and goods arrangement (643), production control (67)
    /// (Economy/).
    /// </summary>
    partial void UpdateEconomy(uint t);

    /// <summary>
    /// Row 13 of §4: conquered continents (1323) (Expansion/); row 14, the sacrifice manager (647), is the military half's.
    /// </summary>
    partial void UpdateConquered(uint t);

    // ── Needs and productions ─────────────────────────────────────────────────────────────────────────────────────

    /// <summary>
    /// A good's type is 3 ("EitherGroup").
    /// </summary>
    public bool IsGroup(int good) => Data.Good(good)?.Type == GoodType.EitherGroup;

    /// <summary>
    /// <c>PropertyGroupIter</c> (<c>Init</c> S 007767c0, <c>Next</c> S 00776690): the goods of the player's tribe list, in
    /// script order, of which the group good's cost list holds a positive amount.
    /// </summary>
    public IEnumerable<int> GroupMembers(int group)
    {
        var g = Data.Good(group);
        if (g is null || Tribe is not { } t) yield break;
        foreach (int m in Data.GoodsOf(t))
            if (g.Costs.Any(c => AiData.IdOf(c.Good) == m && c.Amount > 0)) yield return m;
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

    partial void ReleaseClaim(AiNeed n);

    /// <summary>
    /// <c>NAI_UnlinkNeedResourceSystem</c>: off the resource system's queue (Expansion/).
    /// </summary>
    internal void DequeueResourceNeed(AiNeed n)
    {
        Dequeue(n);
        n.PlacementPending = false;
    }

    partial void Dequeue(AiNeed n);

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
    public AiNeed? FindNeedOfTypeWithoutBuilding(int good) =>
        NeedsA.Values.FirstOrDefault(n => n.GoodId == good && n.Building is null)
        ?? NeedsB.Values.FirstOrDefault(n => n.GoodId == good && n.Building is null);

    /// <summary>
    /// <c>Player::CountNeedsOfType</c> S 00582c90: the needs of a good over <c>needsA</c> and <c>needsB</c>.
    /// </summary>
    public int CountNeedsOfType(int good) => NeedsA.Values.Count(n => n.GoodId == good) + NeedsB.Values.Count(n => n.GoodId == good);

    /// <summary>
    /// <c>NAI_LinkNeedProduction</c> S 00597ae0.
    /// </summary>
    internal static void LinkNeedProduction(AiNeed n, AiProduction p)
    {
        n.Production = p;
        p.ServedNeed = n;
    }

    /// <summary>
    /// <c>NAI_LinkBuildingNeed</c> S 00597860.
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
    /// The second stock (gamePlayer +0xa0, <c>pMobileStock</c>).
    /// </summary>
    public int MobileStock(int good) => GamePlayer.MobileStock.CountOf(good);

    /// <summary>
    /// <c>Stock::HasAll</c> on the player's stock for a set of good amounts.
    /// </summary>
    public bool StockHasAll(Dictionary<int, int> set) => set.All(kv => kv.Key == -1 || Stock(kv.Key) >= kv.Value);

    /// <summary>
    /// The tribe's worker tool (<c>workerToolGoodId</c>, +0xbc).
    /// </summary>
    public int ToolGood => Tribe is { } t ? AiData.IdOf(t.WorkerToolGood) : -1;

    /// <summary>
    /// <c>PlayerStatistics.regionSize</c> (+0xa4): the owned cells of the last territory sample.
    /// </summary>
    public int Territory => World.TryGetSystem<StatisticsSystem>(out var s) && s.Initialized ? s[Slot].RegionSize : 0;
}
