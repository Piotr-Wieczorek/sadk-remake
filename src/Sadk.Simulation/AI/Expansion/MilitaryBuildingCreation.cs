using Core.Game.AI.Construction;
using Core.Game.AI.Needs;
using Core.Game.AI.Save;
using Core.Game.Map;
using Core.Game.Military;
using Core.Game.Settlers;
using Core.Game.Village;
using Sadk.Engine.Content;
using Sadk.Engine.Simulation;

namespace Core.Game.AI.Expansion;

/// <summary>
/// <c>NAI::MilitaryBuildingCreation</c> (0x68, <c>MilitarySystem+0x0c</c>; ai-player.md §3.8; read 2026-10-16): the military
/// building planner that turns the expansion system's current target into a construction order (priority 20) and reports the
/// result back. As an order owner its id is 3 (slot 3 of its order-owner vtable S 007ea450 is <c>ReturnConst3</c> S 0059af50;
/// slot 1 S 0059a1b0, slot 2 S 0059af60).
/// </summary>
public sealed class MilitaryBuildingCreation
{
    /// <summary>
    /// The radius that makes an order a cell order (<c>IssueConstructionOrder</c> S 0059a0b0: <c>CMP 0x10</c> at S 0059a0ea); the
    /// cell-mode retry of <c>OnOrderFinished</c> S 0059af60 passes it (S 0059afe3). The order's radii and priority are the
    /// profile's (<see cref="Sadk.Engine.Content.AiOrdersSection.MilitaryTargetRadius"/>,
    /// <see cref="Sadk.Engine.Content.AiOrdersSection.MilitaryFreeRadius"/>, <see cref="Sadk.Engine.Content.AiOrdersSection.MilitaryPriority"/>),
    /// the site's threat limit too (<see cref="Sadk.Engine.Content.AiLimitsSection.MilitaryThreatLimit"/>).
    /// [decision: closed — the mode's mark: the original tells a cell order from a ring order by this radius]
    /// </summary>
    public const int CellOrderRadius = 16;

    readonly AiPlayer player;

    internal MilitaryBuildingCreation(AiPlayer player)
    {
        this.player = player;
        Ranking = new MilitaryBuildingRanking(player);
    }

    /// <summary>
    /// +0x0c.
    /// </summary>
    public bool Active { get; private set; }

    /// <summary>
    /// +0x10: its construction request.
    /// </summary>
    public ConstructionOrder Order { get; } = new();

    /// <summary>
    /// +0x3c: the expansion target of the order in work (reported as succeeded at the next update when still set).
    /// </summary>
    public ExpansionTarget Target { get; } = new();

    /// <summary>
    /// +0x50: updates skipped after a placement.
    /// </summary>
    public int CooldownTicks { get; private set; }

    /// <summary>The updates skipped after a placement (the original's 3).</summary>
    public int CooldownAfterPlacement { get; set; } = 3;

    /// <summary>
    /// +0x54: the retry index, the rank bias of the next order.
    /// </summary>
    public int AttemptIndex { get; private set; }

    /// <summary>
    /// +0x58.
    /// </summary>
    public MilitaryBuildingRanking Ranking { get; }


    public ConstructionOrder Request => Order;

    /// <summary>
    /// S 00599f80: the ranking built, active.
    /// [decision: closed — the player's activation, deactivation and load call it in the original's order (AiPlayer.Activate, Deactivate, Load)]
    /// </summary>
    internal void Activate()
    {
        Ranking.Build();
        Active = true;
    }

    /// <summary>
    /// <c>MilitaryBuildingCreation::Deactivate</c> S 00599fa0 [known], in this order: the ranking cleared
    /// (<c>MilitaryBuildingRanking::Clear</c> S 005a8220), a pending order invalidated (<c>ConstructionOrder::Invalidate</c>
    /// S 005a1640, when +0x30 != −1), a remembered target's kind 0 (<c>Generic_SetMode04_0</c> S 00774b90 on +0x3c, when +0x40
    /// != 0; position and time stay), the active byte cleared.
    /// [decision: closed — the player's activation, deactivation and load call it in the original's order (AiPlayer.Activate, Deactivate, Load)]
    /// </summary>
    internal void Deactivate()
    {
        Ranking.Clear();
        if (Order.IsValid) Order.Invalidate();
        if (Target.Kind != 0) Target.Kind = 0;
        Active = false;
    }

    /// <summary>
    /// <c>MilitaryBuildingCreation::Update</c> S 0059abb0 (every 311 ticks): nothing while its order is set; while the cooldown
    /// runs it counts down. A remembered target is reported as succeeded and forgotten. With a current expansion target and at
    /// least one soldier of any kind and level in the player's stock: the retry index 0, then by kind: 1 the low-res site search
    /// towards the target (<see cref="FindBuildPosition(MapPos)"/>), order radius 12; 2 the order in the AI cell of the target with the
    /// type of the site's rank; 3 the site search without a target, radius 20. No site: the expansion failed. The target is
    /// remembered.
    /// </summary>
    public void Update()
    {
        if (Order.IsValid) return;
        if (CooldownTicks > 0)
        {
            CooldownTicks--;
            return;
        }
        var expansion = player.Expansion;
        if (Target.Kind != 0)
        {
            expansion.OnExpansionSucceeded();
            Target.Kind = 0;
        }
        var request = expansion.Current;
        if (request.Kind == 0 || !HasStockedSoldier()) return;
        AttemptIndex = 0;
        switch (request.Kind)
        {
            case 1:
            {
                var site = FindBuildPosition(request.Pos);
                if (site.X == -1)
                {
                    expansion.OnExpansionFailed();
                    return;
                }
                IssueOrderForSite(site, player.Orders.MilitaryTargetRadius);
                break;
            }
            case 2:
            {
                int rank = Ranking.ComputeSiteRank(request.Pos, false, 0);
                InitAtCell(GridPos.CellOf(request.Pos), Ranking.GetTypeForRank(rank), player.Orders.MilitaryPriority);
                break;
            }
            case 3:
            {
                var site = FindBuildPosition(MapPos.None);
                if (site.X == -1)
                {
                    expansion.OnExpansionFailed();
                    return;
                }
                IssueOrderForSite(site, player.Orders.MilitaryFreeRadius);
                break;
            }
        }
        Target.CopyFrom(request);
    }

    /// <summary>
    /// The soldier test of S 0059abb0: for kind 0, then 1, the tribe's levels (<c>SoldierLevelRange</c>) until one soldier good
    /// is in the player's stock.
    /// </summary>
    public bool HasStockedSoldier()
    {
        var config = player.System.MilitaryConfig;
        if (config is null || player.Tribe?.Entry is not { } tribe) return false;
        for (int kind = 0; kind < SoldierTable.KindCount(config); kind++)
            foreach (int level in SoldierTable.LevelRange(config, tribe, kind, true))
                if (SoldierTable.GetSoldier(config, tribe, kind, level)?.Entry?.Id is { } id && player.Stock(id) > 0) return true;
        return false;
    }

    /// <summary>
    /// <c>IssueOrderForSite</c> S 0059a150: the rank of the site with the retry index as bias, then the order.
    /// </summary>
    public void IssueOrderForSite(MapPos pos, int radius) => IssueConstructionOrder(pos, radius, Ranking.ComputeSiteRank(pos, false, AttemptIndex));

    /// <summary>
    /// <c>IssueConstructionOrder</c> S 0059a0b0: the type of the rank; radius 16 orders by the AI cell of <c>pos</c>, any other
    /// radius by position and radius; priority 20.
    /// </summary>
    public void IssueConstructionOrder(MapPos pos, int radius, int rank)
    {
        int type = Ranking.GetTypeForRank(rank);
        if (radius == CellOrderRadius) InitAtCell(GridPos.CellOf(pos), type, player.Orders.MilitaryPriority);
        else
        {
            Order.Pos = pos;
            Order.Radius = radius;
            Order.BuildingType = type;
            Order.Priority = player.Orders.MilitaryPriority;
            Order.Mode = 1;
            Order.Timestamp = player.Now;
        }
    }

    /// <summary>
    /// <c>ConstructionOrder::InitAtCell</c> S 005a17e0: the cell, type, priority, mode 0 and now; position and radius are left as
    /// they are.
    /// [decision: closed — the player's activation, deactivation and load call it in the original's order (AiPlayer.Activate, Deactivate, Load)]
    /// </summary>
    void InitAtCell(GridPos cell, int type, int priority)
    {
        Order.CellPos = cell;
        Order.BuildingType = type;
        Order.Priority = priority;
        Order.Mode = 0;
        Order.Timestamp = player.Now;
    }

    /// <summary>
    /// The order's map position: <c>16 · cell</c> in cell mode, else its position (S 0059a1b0, S 0059af60).
    /// </summary>
    MapPos OrderPos => Order.Mode == 0 ? new MapPos(Order.CellPos.X << 4, Order.CellPos.Y << 4) : Order.Pos;

    /// <summary>
    /// Slot 1 <c>ResetOrder</c> S 0059a1b0 (the building was placed): <c>counters[0]</c> of the territory element at the order's
    /// position halved, the order invalidated, the cooldown 3.
    /// </summary>
    public void OnPlaced(MapPos pos)
    {
        var e = player.TerritoryMap.At(GridPos.LowResOf(OrderPos));
        e.Counters[TerritoryMapElement.FailedMilitaryOrders] >>= 1;
        Order.Invalidate();
        CooldownTicks = player.Limits.MilitaryCooldown;
    }

    /// <summary>
    /// Slot 2 <c>OnOrderFinished</c> S 0059af60: the retry index raised; while the rank of the order's position with that bias is
    /// at least 0 the order is re-issued (cell mode by cell, else with its radius). Else, after "no place" (not after "could not
    /// afford"): the remembered target forgotten and an upgrade of an own territory building around the spot tried
    /// (<see cref="TryUpgradeNearbyBuilding"/>): success reports the expansion as succeeded and halves <c>counters[0]</c> at the
    /// order's position, failure reports it as failed and raises the counter. The order is invalidated.
    /// <para>
    /// After "could not afford" with no rank left the target stays remembered, so the next update reports the expansion as
    /// succeeded (as the original does).
    /// </para>
    /// </summary>
    public void OnOrderFinished(bool couldNotAfford)
    {
        AttemptIndex++;
        var pos = OrderPos;
        int rank = Ranking.ComputeSiteRank(pos, false, AttemptIndex);
        if (rank > -1)
        {
            int radius = Order.Mode == 0 ? CellOrderRadius : Order.Radius;
            Order.Invalidate();
            IssueConstructionOrder(pos, radius, rank);
            return;
        }
        if (!couldNotAfford)
        {
            Target.Kind = 0;
            var e = player.TerritoryMap.At(GridPos.LowResOf(pos));
            if (TryUpgradeNearbyBuilding())
            {
                player.Expansion.OnExpansionSucceeded();
                e.Counters[TerritoryMapElement.FailedMilitaryOrders] >>= 1;
            }
            else
            {
                player.Expansion.OnExpansionFailed();
                e.Counters[TerritoryMapElement.FailedMilitaryOrders]++;
            }
        }
        Order.Invalidate();
    }

    /// <summary>
    /// <c>TryUpgradeNearbyBuilding</c> S 0059adc0: in cell mode the 16 x 16 block of the order's cell, row by row from
    /// <c>(16 x, 16 y)</c> (<c>AiMilitary_TryUpgradeBuildingInCells</c> S 0059a890); else the hex rings 0..radius around the order's
    /// position (<c>AiMilitary_TryUpgradeBuildingInRing</c> S 0059aa00). The first own territory building anchored on a visited
    /// cell whose upgrade can start (<c>Upgrade::GetBlockReason</c> 0) and whose upgrade type's frame cost and cost (once) the
    /// player's stock holds is upgraded (<see cref="VillageSystem.StartUpgrade"/>).
    /// </summary>
    public bool TryUpgradeNearbyBuilding()
    {
        if (Order.Mode == 0)
        {
            int x0 = Order.CellPos.X << 4, y0 = Order.CellPos.Y << 4;
            for (int row = 0; row < 16; row++)
                for (int col = 0; col < 16; col++)
                    if (TryUpgradeAt(new MapPos(x0 + col, y0 + row))) return true;
            return false;
        }
        var cursor = Order.Pos;
        int max = Order.Radius, ring = 0, side = 6, step = 0;
        while (true)
        {
            if (TryUpgradeAt(cursor)) return true;
            if (side > 5)
            {
                cursor = HexGrid.Step(cursor, 4);
                ring++;
                side = 0;
                step = 0;
            }
            if (max < ring) return false;
            cursor = HexGrid.Step(cursor, side);
            step++;
            if (ring <= step)
            {
                side++;
                step = 0;
            }
        }
    }

    bool TryUpgradeAt(MapPos c)
    {
        if (!player.Map.InMap(c) || player.Village.BuildingAt(c) is not { } b || b.Owner != player.GamePlayer.Index) return false;
        return player.TryUpgrade(b);
    }

    /// <summary>
    /// <c>FindBuildPosition(target)</c> S 0059a7d0 with <c>LowResSiteQuery</c> (<c>Init</c> S 005a8ba0) and the low-res flood fill
    /// (<c>AiLowResSearch_Run</c> S 0059a560): breadth first over the low-res grid from the low-res cell of the player's start;
    /// a neighbour (directions 0..7 of <see cref="MilitaryMap.Neighbor"/>) inside the grid, not visited and accepted by
    /// <see cref="CanExpandCell"/> is scored (<see cref="ScoreCell"/>), queued and marked; a refused one stays unmarked. The best
    /// position, or (−1, −1).
    /// </summary>
    public MapPos FindBuildPosition(MapPos target) => FindBuildPosition(target, out _);

    /// <summary>
    /// <see cref="FindBuildPosition(MapPos)"/> with the best score.
    /// </summary>
    public MapPos FindBuildPosition(MapPos target, out float bestScore)
    {
        var map = player.Map;
        int w = (map.Width + 7) / 8, h = (map.Height + 7) / 8;
        if (visited.Length < w * h) visited = new bool[w * h];
        else Array.Clear(visited, 0, w * h);
        var query = new SiteQuery(target, player);
        var start = GridPos.LowResOf(player.Start);
        // CanExpandCell(start, start) is true
        ScoreCell(ref query, start);
        queue.Clear();
        queue.Enqueue(start);
        if (start.X >= 0 && start.Y >= 0 && start.X < w && start.Y < h) visited[start.Y * w + start.X] = true;
        while (queue.Count > 0)
        {
            var cur = queue.Dequeue();
            for (int dir = 0; dir < 8; dir++)
            {
                var n = MilitaryMap.Neighbor(cur, dir);
                if (n.X < 0 || n.Y < 0 || n.X >= w || n.Y >= h || visited[n.Y * w + n.X] || !CanExpandCell(in query, cur, n)) continue;
                ScoreCell(ref query, n);
                queue.Enqueue(n);
                visited[n.Y * w + n.X] = true;
            }
        }
        bestScore = query.BestScore;
        return query.Best;
    }

    // the fill's marks and queue, kept between the calls
    bool[] visited = Array.Empty<bool>();
    readonly Queue<GridPos> queue = new();

    // one FindBuildPosition: the target, the best so far, and what every cell's tests read the same (the start's continent
    // and map test, the own military map, the slots' masks of the threat sum)
    struct SiteQuery
    {
        public SiteQuery(MapPos target, AiPlayer player)
        {
            Target = target;
            var map = player.Map;
            StartInMap = map.InMap(player.Start);
            StartContinent = StartInMap ? map.ContinentAt(player.Start) : -1;
            Own = player.System.MilitaryMaps[player.GamePlayer.Index];
            player.Military.SlotMasks(out Active, out Enemy);
        }

        public readonly MapPos Target;
        public readonly bool StartInMap;
        public readonly int StartContinent;
        public readonly MilitaryMap Own;
        public readonly int Active, Enemy;
        public float BestScore;
        public MapPos Best = MapPos.None;
    }

    /// <summary>
    /// <c>LowResSiteQuery::CanExpandCell</c> S 005a8bf0: the start cell always; another cell when <c>(8 x, 8 y)</c> is on the map,
    /// on the continent of the player's start position (read now) and inside the player's military map.
    /// [decision: closed — its signature carries the port's own unopened types]
    /// </summary>
    bool CanExpandCell(in SiteQuery q, GridPos from, GridPos to)
    {
        if (from == to) return true;
        var map = player.Map;
        var full = new MapPos(to.X * 8, to.Y * 8);
        if (!map.InMap(full) || !q.StartInMap) return false;
        if (q.StartContinent != map.ContinentAt(full)) return false;
        return q.Own.Contains(to);
    }

    /// <summary>
    /// <c>LowResSiteQuery::ScoreCell</c> S 005a8cc0: with the enemy-minus-allied threat below 40 and either a neighbour of non-zero
    /// own threat or (own score, no own unfinished threat and a neighbour of zero own score):
    /// <code><![CDATA[
    /// score = 100 / (4 * d + max(1, ownThreat)) / (counters[0] + 1)      d = hexDistance((8x, 8y), target), 1 without a target
    /// ]]></code>
    /// a strictly higher score keeps <c>(8 x, 8 y)</c>. It never stops the fill.
    /// [decision: closed — its signature carries the port's own unopened types]
    /// </summary>
    void ScoreCell(ref SiteQuery q, GridPos cell)
    {
        var own = q.Own;
        if (!own.Contains(cell)) return;
        var e = own.At(cell);
        // the conjunction is pure: the neighbour tests first, the threat sum over every slot's 3 x 3 last
        if (!own.HasNeighborWithNonzeroThreat(cell) && !(e.Score != 0 && e.ThreatUnfinished == 0 && own.HasNeighborWithZeroScore(cell))) return;
        if (!(player.Military.EnemyMinusAllied(0, cell, q.Active, q.Enemy) < player.Limits.MilitaryThreatLimit)) return;
        var territory = player.TerritoryMap.At(cell);
        var full = new MapPos(cell.X * 8, cell.Y * 8);
        float distance = q.Target.X != -1 ? HexGrid.Distance(full, q.Target) : 1.0f;
        float threat = e.Threat;
        float denominator = distance * 4.0f + (1.0f <= threat ? threat : 1.0f);
        float score = 100.0f / denominator / ((float)territory.Counters[TerritoryMapElement.FailedMilitaryOrders] + 1.0f);
        if (q.BestScore < score)
        {
            q.Best = full;
            q.BestScore = score;
        }
    }

    /// <summary>
    /// <c>MilitaryBuildingCreation::Store</c> S 00599fd0: the tag <c>Ai MilitaryBuildingCreation</c> v0; active; the order; the
    /// target; the cooldown; the retry index.
    /// [decision: closed — the computer player's save, written and read whole by its system in the original's section order; a mod keeps its own state in its own saved fields]
    /// </summary>
    internal void Save(SaveWriter w)
    {
        w.Section("Ai MilitaryBuildingCreation", 0);
        w.Bool(Active);
        AiSave.Order(w, Order);
        AiSave.Target(w, Target);
        w.Int32(CooldownTicks);
        w.Int32(AttemptIndex);
    }

    /// <summary>
    /// <c>MilitaryBuildingCreation::Load</c> S 0059a030: the fields of <see cref="Save"/>, then the ranking rebuilt
    /// (<c>MilitaryBuildingRanking::Build</c> S 005a8310).
    /// [decision: closed — the computer player's save, written and read whole by its system in the original's section order; a mod keeps its own state in its own saved fields]
    /// </summary>
    internal void Load(SaveReader r)
    {
        r.Section("Ai MilitaryBuildingCreation", 0);
        Active = r.Bool();
        AiSave.Order(r, Order);
        AiSave.Target(r, Target);
        CooldownTicks = r.Int32();
        AttemptIndex = r.Int32();
        Ranking.Build();
    }
}

/// <summary>
/// <c>ai::military::MilitaryBuildingRanking</c> (ai-player.md §3.8 step 5; read 2026-10-16): the tribe's military building types
/// ranked by their soldier limit, and the wanted rank at a position.
/// </summary>
public sealed class MilitaryBuildingRanking
{
    readonly AiPlayer player;
    readonly List<int> rankToType = new();

    internal MilitaryBuildingRanking(AiPlayer player) => this.player = player;

    /// <summary>
    /// +0x04: rank → building type, dense from 0.
    /// </summary>
    public IReadOnlyList<int> Types => rankToType;

    /// <summary>
    /// <c>MilitaryBuildingRanking::Build</c> S 005a8310: over the tribe's buildings in script order, a territory building with a
    /// soldier limit above 0 enters a map soldier limit → type (an equal limit: the later type replaces the earlier); the
    /// types in ascending limit become ranks 0..n−1. The key is <c>ai.militaryRanking</c>'s
    /// (<see cref="IAiMilitaryRankingRule"/>) while a mod layers it.
    /// [decision: closed — the player's activation, deactivation and load call it in the original's order (AiPlayer.Activate, Deactivate, Load)]
    /// </summary>
    internal void Build()
    {
        rankToType.Clear();
        if (player.Tribe is not { } tribe) return;
        var rule = player.System.MilitaryRankingRule;
        var byLimit = new SortedDictionary<int, int>();
        foreach (var r in tribe.Buildings)
        {
            if (r.Entry is not { Definition: BuildingDef b } entry) continue;
            var query = new AiMilitaryRankingQuery(player.Slot, entry, b.Military.TerritoryBuilding, b.Military.SoldierLimit);
            int key = rule is null ? CoreGameAiMilitaryRanking.Original(query) : rule.Key(query);
            if (key >= 0) byLimit[key] = AiData.IdOf(b);
        }
        rankToType.AddRange(byLimit.Values);
    }

    /// <summary>
    /// <c>MilitaryBuildingRanking::Clear</c> S 005a8220: the rank → type map emptied (its tree erased, size 0).
    /// [decision: closed — the player's activation, deactivation and load call it in the original's order (AiPlayer.Activate, Deactivate, Load)]
    /// </summary>
    internal void Clear() => rankToType.Clear();

    /// <summary>
    /// <c>MilitaryBuildingRanking::FindRankOfType</c> S 005a7fb0: the rank whose type is <paramref name="type"/>, in rank order;
    /// 0 when no rank has it (as rank 0 itself).
    /// </summary>
    public int FindRankOfType(int type)
    {
        for (int rank = 0; rank < rankToType.Count; rank++)
            if (rankToType[rank] == type) return rank;
        return 0;
    }

    /// <summary>
    /// <c>GetTypeForRank</c> S 005a8250: the type of the first rank ≥ <c>rank</c>, the highest when <c>rank</c> is above them all.
    /// An empty ranking (a fault in the original) gives −1, no request.
    /// </summary>
    public int GetTypeForRank(int rank)
    {
        if (rankToType.Count == 0) return -1;
        return rankToType[Math.Clamp(rank, 0, rankToType.Count - 1)];
    }

    /// <summary>
    /// <c>MilitaryBuildingRanking::ComputeSiteRank(pos, aggressive, bias)</c> S 005a8040 (§3.8 step 5):
    /// <code><![CDATA[
    /// d = MinDistanceToEnemyMilitaryBuilding(pos, player, 1, 1)
    /// r = d < 19 ? (aggressive ? +1 : -1) : (d == 24 ? +1 : -1)
    /// aggressive (unless d < 19 and not aggressive) and stocked soldiers of both kinds > 30:     r += 1
    /// a map-table resource (not on water) within +-4 resource cells:                             r += 1
    /// aggressive and an own depot or casern-list building within 4:                              r += 1
    /// stock of the construction good's last input > 40:                                          r += 1
    /// logic tick < 18000 (unsigned) and no enemy spotted:                                         r -= 1
    /// rank = max(r, 0) - bias
    /// ]]></code>
    /// The aggressive store test is <see cref="HasOwnStoreWithin4"/> (the nearest reachable own depot, then casern-list
    /// building). Only the military half's upgrade rule passes <c>aggressive</c>. The facts go to <c>ai.siteRank</c>
    /// (<see cref="IAiSiteRankRule"/>, the sum above <see cref="CoreGameAiSiteRank.Original"/>) while a mod layers it; the
    /// soldiers are counted only when aggressive and the enemy's sighting only before tick 18000 while none does, as the
    /// original does.
    /// </summary>
    public int ComputeSiteRank(MapPos pos, bool aggressive, int bias)
    {
        var ai = player.System;
        var rule = ai.SiteRankRule;
        int d = ai.MinDistanceToEnemyMilitary(pos, player.GamePlayer.Index);
        int tick = player.World.Tick;
        int soldiers = aggressive || rule is not null ? player.StockedSoldiers() : 0;
        bool resource = ai.ResourceMap.HasKind1ResourceInRadius(ai, new GridPos(pos.X / 4, pos.Y / 4), 4);
        bool store = aggressive && HasOwnStoreWithin4(pos);
        int input = player.Tribe is { } tribe && ai.TribeData(tribe).ConstructionInputs is { Count: > 0 } inputs ? player.Stock(inputs[^1]) : 0;
        bool spotted = ((uint)tick < (uint)CoreGameAiSiteRank.Early || rule is not null) && player.HasSpottedEnemy();
        var query = new AiSiteRankQuery(player.Slot, pos, aggressive, bias, d, soldiers, resource, store, input, tick, spotted);
        return rule is null ? CoreGameAiSiteRank.Original(query, CoreGameAiSiteRank.Near, CoreGameAiSiteRank.Medium,
            CoreGameAiSiteRank.Soldiers, CoreGameAiSiteRank.Inputs, CoreGameAiSiteRank.Early) : rule.Rank(query);
    }

    /// <summary>
    /// The aggressive store test of S 005a8040 [known]: the nearest reachable own depot-list building
    /// (<c>FindNearestReachable_ListDef54_AnyDist</c> S 005586d0 = <c>BuildingList_FindNearestReachable</c> S 00557fe0 on the
    /// depot list, limit −2, mode 1, layer 1) within hex distance 4 of its anchor (+0x20); failing that
    /// <c>HasOwnBuildingWithin4</c> S 005a7f60: the nearest reachable own casern-list building (S 00558700, same arguments)
    /// with hex distance &lt; 5.
    /// </summary>
    public bool HasOwnStoreWithin4(MapPos pos)
    {
        var village = player.Village;
        int me = player.GamePlayer.Index;
        var depot = village.FindNearest(me, pos, HomeList.Depot, -2, HomeSearch.ByDistance);
        if (depot.Found && HexGrid.Distance(pos, depot.Anchor) <= 4) return true;
        var casern = village.FindNearest(me, pos, HomeList.Casern, -2, HomeSearch.ByDistance);
        return casern.Found && HexGrid.Distance(pos, casern.Anchor) < 5;
    }
}
