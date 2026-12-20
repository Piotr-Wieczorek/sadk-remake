using Core.Game.AI.Construction;
using Core.Game.AI.Save;
using Core.Game.Statistics;
using Sadk.Engine.Content;
using Sadk.Engine.Simulation;

namespace Core.Game.AI.Needs;

/// <summary>
/// <c>NAI::NeedsConstruction</c> (ai-player.md §3.5; read 2026-10-16): what to build next and its order. Every 17 ticks
/// <see cref="SelectConstruction"/> turns the best good's first placed need into a construction request of the good's
/// producer (priority 10); as an order owner (id 2, <c>Generic_ReturnConst2</c> in its vtable S 007ea1ec) it offers that
/// request to the construction system.
/// </summary>
public sealed partial class NeedsConstruction
{
    readonly AiPlayer player;
    readonly SortedDictionary<int, int>[] typeMaps = { new(), new() };

    internal NeedsConstruction(AiPlayer player) => this.player = player;

    public bool Active { get; private set; }

    /// <summary>
    /// +0x10: the request.
    /// </summary>
    public ConstructionOrder Order { get; } = new();

    /// <summary>
    /// +0x40: the need the request serves.
    /// </summary>
    public EntityId Target { get; private set; } = EntityId.None;


    public ConstructionOrder Request => Order;

    internal void Activate()
    {
        Active = true;
        RebuildTypeMaps();
    }

    /// <summary>
    /// <c>NeedsConstruction::RebuildTypeMaps</c> S 005936e0: for every good of the tribe, its producer in the normal map
    /// (types with <c>size</c> ≠ 8 and working mode ≠ 3) and in the special map (<c>size</c> 8 or working mode 3), each the
    /// first tribe building that produces the good in slot 0 or 1 (<c>FindProducerBuilding</c> S 00592c40): the rule
    /// <c>ai.producer</c> (<see cref="IAiProducerRule"/>).
    /// [decision: closed — the player's activation, deactivation and load call it in the original's order (AiPlayer.Activate, Deactivate, Load)]
    /// </summary>
    internal void RebuildTypeMaps()
    {
        typeMaps[0].Clear();
        typeMaps[1].Clear();
        if (player.Tribe is not { } tribe) return;
        var rule = player.System.ProducerRule;
        var roles = player.Data.BuildingRoles;
        foreach (int good in player.Data.GoodsOf(tribe))
        {
            if (rule.Producer(new AiProducerQuery(tribe, good, false, roles)) is { } normal) typeMaps[0][good] = AiData.IdOf(normal);
            if (rule.Producer(new AiProducerQuery(tribe, good, true, roles)) is { } special) typeMaps[1][good] = AiData.IdOf(special);
        }
    }

    /// <summary>
    /// <c>LookupMappedType(good, special)</c>: the producer of the map, −1 for none.
    /// </summary>
    public int ProducerType(int good, bool special) => typeMaps[special ? 1 : 0].GetValueOrDefault(good, -1);

    // the scratch of SelectConstruction: the productions per good and the placed needs per good, ascending (the order of the
    // sorted map it was); emptied at each call
    readonly Dictionary<int, int> existingScratch = new();
    readonly SortedList<int, int> plannedScratch = new();

    /// <summary>
    /// <c>NeedsConstruction::SelectConstruction</c> S 00593190, only while its order is free: the productions per good
    /// (existing) and the placed needs of <c>needsA</c> per good (planned); for each planned good in ascending signed id that
    /// production control wants and that <see cref="CanStaffProducer"/> allows:
    /// <code><![CDATA[
    /// score = (planned - existing) * aiPriority(G, tribe)   // the rule ai.goodPriority
    ///       * max((100 - max(stock + mobile, 1)) / 100, 0.001) / max(existing, 0.2) * max(averageProductivity, 0.1)
    /// ]]></code>
    /// the highest score above 0 wins (strictly; the score is <c>ai.constructionScore</c>'s, <see cref="IAiConstructionScoreRule"/>,
    /// while a mod layers it). Its first need in <c>needsA</c> with a cell and without a production becomes the request
    /// (<see cref="TryStartRequest"/>); a refused one has its claim released and leaves its cell.
    /// [decision: closed — a step of the computer player's tasks in the original's order; a mod wraps or replaces the task by its name (ai.task)]
    /// </summary>
    internal void SelectConstruction()
    {
        if (Order.IsValid) return;
        var existing = existingScratch;
        var planned = plannedScratch;
        existing.Clear();
        planned.Clear();
        var productions = player.Productions;
        for (int i = 0; i < productions.Count; i++)
        {
            int id = productions.GetValueAtIndex(i).GoodId;
            existing[id] = existing.GetValueOrDefault(id) + 1;
        }
        var needs = player.NeedsA;
        for (int i = 0; i < needs.Count; i++)
            if (needs.GetValueAtIndex(i) is { Cell: not null } n) planned[n.GoodId] = planned.GetValueOrDefault(n.GoodId) + 1;
        float bestScore = 0f;
        int bestType = -1;
        var rule = player.System.ConstructionScoreRule;
        for (int i = 0; i < planned.Count; i++)
        {
            int good = planned.GetKeyAtIndex(i), count = planned.GetValueAtIndex(i);
            var g = player.Data.Good(good);
            if (g is null || !IsProductionWanted(g) || !CanStaffProducer(good)) continue;
            int priority = player.Tribe is { } t ? player.System.GoodPriorityRule.Priority(new AiGoodPriorityQuery(player.Slot, t, g)) : 0;
            int ex = existing.GetValueOrDefault(good);
            int stock = player.MobileStock(good) + player.Stock(good);
            var query = new AiConstructionScoreQuery(player.Slot, g, count, ex, priority, stock, AverageProductivity(good));
            float score = rule is null ? CoreGameAiConstructionScore.Original(query) : rule.Score(query);
            if (score <= bestScore) continue;
            bestType = good;
            bestScore = score;
        }
        if (bestType == -1) return;
        AiNeed? need = null;
        for (int i = 0; i < needs.Count && need is null; i++)
            if (needs.GetValueAtIndex(i) is { Cell: not null, Production: null } n && n.GoodId == bestType) need = n;
        if (need?.Cell is not { } cell) return;
        if (!TryStartRequest(cell, need))
        {
            if (need.ResourcePos.X >= 0) player.ReleaseResourceClaim(need);
            AiPlayer.UnlinkNeedCell(need, cell);
        }
    }

    /// <summary>
    /// <c>ProductionControl::IsProductionWanted</c> S 0058bb80 (§3.9), the economy's, as <c>SelectConstruction</c> S 00593190
    /// asks it.
    /// </summary>
    public bool IsProductionWanted(GoodDef g) => player.ProductionControl.IsProductionWanted(g);

    /// <summary>
    /// <c>NeedsConstruction::GetAverageProductivity</c> S 00592fa0: the mean productivity statistic of the buildings of the
    /// player's productions of the good; 1.0 without one. [known] A production whose building has no statistic entry adds −1.0:
    /// <c>NLogic::Statistics::GetProductivity</c> S 005373b0 answers a miss with the float at S 007d5438 (−1.0f), a hit with the
    /// entry's float (+0x28).
    /// </summary>
    public float AverageProductivity(int good)
    {
        float count = 0f, sum = 0f;
        var stats = player.World.TryGetSystem<StatisticsSystem>(out var s) ? s : null;
        var productions = player.Productions;
        for (int i = 0; i < productions.Count; i++)
        {
            var p = productions.GetValueAtIndex(i);
            if (p.GoodId != good) continue;
            count += 1.0f;
            float v = -1.0f;
            if (stats is not null && p.Building is { } b && stats.Productivity.TryGet((ulong)b.Id.Value, out float pv)) v = pv;
            sum = v + sum;
        }
        return 0.0f < count ? sum / count : 1.0f;
    }

    /// <summary>
    /// <c>NeedsConstruction::CanStaffProducer</c> S 00592df0: the producer (normal map, else special map; none: true); its
    /// worker in stock: true; else the plain goods (type 0) of the worker's cost list: one in stock: true; some checked but none
    /// in stock: false; none checked: true.
    /// </summary>
    public bool CanStaffProducer(int good)
    {
        int type = ProducerType(good, false);
        if (type == -1) type = ProducerType(good, true);
        if (type == -1) return true;
        var bp = player.Data.Building(type);
        int worker = AiData.IdOf(bp?.Production.Worker);
        if (player.Stock(worker) > 0) return true;
        var wd = player.Data.Good(worker);
        if (wd is null || wd.Costs.Count == 0) return true;
        bool checkedAny = false;
        foreach (var c in wd.Costs)
        {
            if ((c.Good?.Entry?.Definition as GoodDef)?.Type != GoodType.Ware) continue;
            checkedAny = true;
            if (player.Stock(AiData.IdOf(c.Good)) > 0) return true;
        }
        return !checkedAny;
    }

    /// <summary>
    /// <c>NeedsConstruction::TryStartRequest</c> S 00593070: "special" when the need's claimed resource cell holds the wanted
    /// resource first as a map-table entry (source kind 1) and never as another kind (Expansion/); a need that is not special
    /// with fields but no deposits is refused; otherwise the order by cell with the good's producer of that map, priority 10
    /// (<see cref="Sadk.Engine.Content.AiOrdersSection.NeedsPriority"/>), now, and the need as the target.
    /// </summary>
    public bool TryStartRequest(AiCell cell, AiNeed need)
    {
        bool special = need.ResourcePos.X >= 0 && IsSpecialResource(need);
        if (!special && need.EnableFields && !need.EnableDeposits) return false;
        Order.SetCell(ProducerType(need.GoodId, special), cell.Pos, player.Orders.NeedsPriority, player.Now);
        Target = need.Id;
        return true;
    }

    /// <summary>
    /// Slot 1 S 00592b10: the order and the target reset.
    /// </summary>
    public void OnPlaced(MapPos pos)
    {
        Order.Invalidate();
        Target = EntityId.None;
    }

    /// <summary>
    /// Slot 2 S 00592b30: with "no place" (false) and both the AI cell at the order position and the need still there, the
    /// cell is marked full for the good when the need is filed in it, the need's claim released and the need taken out of its
    /// cell; then, as after a placement, the order and the target reset.
    /// </summary>
    public void OnOrderFinished(bool couldNotAfford)
    {
        if (!couldNotAfford && player.Cells.At(Order.CellPos) is { } cell && FindNeed(Target) is { } need)
        {
            var from = need.Cell;
            if (ReferenceEquals(from, cell)) cell.MarkFull(need.GoodId, player.Now);
            if (need.ResourcePos.X >= 0) player.ReleaseResourceClaim(need);
            if (from is not null) AiPlayer.UnlinkNeedCell(need, from);
        }
        Order.Invalidate();
        Target = EntityId.None;
    }

    AiNeed? FindNeed(EntityId id) => player.NeedsA.GetValueOrDefault(id) ?? player.NeedsB.GetValueOrDefault(id);

    /// <summary>
    /// <c>NeedsConstruction::Store</c> S 00592bf0: the tag <c>AI NeedsConstruction</c> v0, active, the order, the target need's
    /// Unique.
    /// [decision: closed — the computer player's save, written and read whole by its system in the original's section order; a mod keeps its own state in its own saved fields]
    /// </summary>
    internal void Save(SaveWriter w)
    {
        w.Section("AI NeedsConstruction", 0);
        w.Bool(Active);
        AiSave.Order(w, Order);
        w.Unique(Target);
    }

    /// <summary>
    /// <c>NeedsConstruction::Load</c> S 005937a0: the fields of <see cref="Save"/>, then the two type maps rebuilt
    /// (<see cref="RebuildTypeMaps"/>). Its <c>Reset</c> of an initialised module is the fresh module's state here.
    /// [decision: closed — the computer player's save, written and read whole by its system in the original's section order; a mod keeps its own state in its own saved fields]
    /// </summary>
    internal void Load(SaveReader r)
    {
        r.Section("AI NeedsConstruction", 0);
        Active = r.Bool();
        AiSave.Order(r, Order);
        Target = r.Unique();
        RebuildTypeMaps();
    }
}
