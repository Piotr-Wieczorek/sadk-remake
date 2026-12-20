using Core.Game.AI.Needs;
using Core.Game.AI.Save;
using Core.Game.Map;
using Core.Game.Navy;
using Core.Game.Net;
using Sadk.Engine.Content;
using Sadk.Engine.Registry;
using Sadk.Engine.Simulation;

namespace Core.Game.AI.Expansion;

/// <summary>
/// <c>NAI::ExpansionSystem</c> (<c>Player+0x2c</c>; ai-player.md §3.8; read 2026-10-16): the arbiter of the expansion requests.
/// The producers (<see cref="IExpansionProducer"/>, the match's <see cref="ComputerPlayerSystem.ExpansionProducers"/>) each
/// hold one <see cref="ExpansionTarget"/> per player: the original's four, 1 the <see cref="AiResourceSystem"/>, 2 the cells'
/// CellExpansion, 3 <see cref="NeedsArrangement"/>, 4 the attack execution's fallback
/// (<see cref="Military.AiMilitarySystem.AttackExpansionTarget"/>), and a mod's after them.
/// <see cref="MilitaryBuildingCreation"/> consumes the current target and reports the result.
/// </summary>
public sealed class ExpansionSystem
{
    readonly AiPlayer player;

    internal ExpansionSystem(AiPlayer player) => this.player = player;

    public bool Active { get; internal set; }

    /// <summary>
    /// +0x0c: the target <see cref="MilitaryBuildingCreation"/> works on.
    /// </summary>
    public ExpansionTarget Current { get; } = new();

    /// <summary>
    /// +0x20: the oldest request, promoted to <see cref="Current"/> on the next round.
    /// </summary>
    public ExpansionTarget Candidate { get; } = new();

    /// <summary>
    /// +0x34: the producer of the request in work, its <see cref="IExpansionProducer.Id"/> (0 none, 1 resources, 2 cells,
    /// 3 need arrangement, 4 attack execution, a mod's above).
    /// </summary>
    public int Source { get; private set; }

    /// <summary>
    /// +0x38.
    /// </summary>
    public Expedition Expedition { get; } = new();

    /// <summary>
    /// <c>Init_Member38_SetFlag8</c> S 00590bd0: the expedition and the system active.
    /// [decision: closed — the player's activation, deactivation and load call it in the original's order (AiPlayer.Activate, Deactivate, Load)]
    /// </summary>
    internal void Activate()
    {
        Expedition.Active = true;
        Active = true;
    }

    /// <summary>
    /// <c>ExpansionSystem::Deactivate</c> S 00590bf0 [known] (from <c>Player::Deactivate</c> S 005839a0, after
    /// <c>MilitarySystem::Deactivate</c>), in this order: a set current target's kind 0 and a set candidate's kind 0 (only the
    /// kind: <c>Generic_SetMode04_0</c> S 00774b90, guarded by kind != 0; position and time stay), the expedition inactive
    /// (S 0058c1d0), no source (+0x34 = 0), inactive.
    /// [decision: closed — the player's activation, deactivation and load call it in the original's order (AiPlayer.Activate, Deactivate, Load)]
    /// </summary>
    internal void Deactivate()
    {
        if (Current.Kind != 0) Current.Kind = 0;
        if (Candidate.Kind != 0) Candidate.Kind = 0;
        Expedition.Active = false;
        Source = 0;
        Active = false;
    }

    /// <summary>
    /// <c>ExpansionSystem::Update(t)</c> S 00590fd0: only with the player's <c>expansionEnabled</c>; every 211 ticks the expedition;
    /// every 29 ticks, without a source, the oldest of the producers' requests (the original's four, in the order of their
    /// ids, then a mod's) becomes the candidate (<see cref="ConsiderCandidate"/>, the best time from <c>FLT_MAX</c>, strictly
    /// older), else a set candidate is promoted to <see cref="Current"/> and its kind cleared (only the kind:
    /// <c>Generic_SetMode04_0</c> S 00774b90). The source stays until the result is reported.
    /// </summary>
    public void Update(uint t)
    {
        if (!player.ExpansionEnabled) return;
        if (AiPlayer.Due(t, player.Periods.ShipRoutes)) Expedition.UpdateShipRoutes(player);
        if (!AiPlayer.Due(t, player.Periods.Expansion)) return;
        if (Source == 0)
        {
            float best = float.MaxValue;
            foreach (var producer in player.System.ExpansionProducerTable)
                ConsiderCandidate(producer.Id, producer.TargetOf(player), ref best);
            return;
        }
        if (Candidate.Kind != 0)
        {
            Current.CopyFrom(Candidate);
            Candidate.Kind = 0;
        }
    }

    /// <summary>
    /// <c>ExpansionSystem::ConsiderCandidate</c> S 00590f80: a set request with a timestamp below the best becomes the candidate.
    /// </summary>
    public void ConsiderCandidate(int source, ExpansionTarget target, ref float best)
    {
        if (target.Kind == 0 || !(target.Time < best)) return;
        Candidate.CopyFrom(target);
        Source = source;
        best = target.Time;
    }

    /// <summary>
    /// <c>ExpansionSystem::OnExpansionSucceeded</c> S 00590c30: the source's producer drops its request
    /// (<see cref="IExpansionProducer.Finish"/>: the resource system halves its failure counter of the target's low-res resource
    /// cell and drops its request; the cells and the need arrangement drop theirs, kind 0; the attack execution clears its
    /// fallback); then no source and the current target's kind 0.
    /// [decision: closed — the player's mirror of the village, kept by the village's events in the original's order; a call out of that order breaks its links]
    /// </summary>
    internal void OnExpansionSucceeded() => Finish(true);

    /// <summary>
    /// <c>ExpansionSystem::OnExpansionFailed</c> S 00590cd0: as <see cref="OnExpansionSucceeded"/>, but the resource system raises
    /// its failure counter.
    /// [decision: closed — the player's mirror of the village, kept by the village's events in the original's order; a call out of that order breaks its links]
    /// </summary>
    internal void OnExpansionFailed() => Finish(false);

    void Finish(bool succeeded)
    {
        foreach (var producer in player.System.ExpansionProducerTable)
            if (producer.Id == Source)
            {
                producer.Finish(player, succeeded);
                break;
            }
        Source = 0;
        Current.Kind = 0;
    }

    /// <summary>
    /// <c>ExpansionSystem::Store</c> S 00590e70: the tag <c>Ai ExpansionSystem</c> v1; active; the current target; the candidate;
    /// the source; the expedition (S 005a0240: the tag <c>AI Expedition</c> v0, active).
    /// [decision: closed — the computer player's save, written and read whole by its system in the original's section order; a mod keeps its own state in its own saved fields]
    /// </summary>
    internal void Save(SaveWriter w)
    {
        w.Section("Ai ExpansionSystem", 1);
        w.Bool(Active);
        AiSave.Target(w, Current);
        AiSave.Target(w, Candidate);
        w.Int32(Source);
        w.Section("AI Expedition", 0);
        w.Bool(Expedition.Active);
    }

    /// <summary>
    /// <c>ExpansionSystem::Load</c> S 00590ed0: the fields of <see cref="Save"/>; a version-0 record holds no expedition, which is
    /// then set active when the player is.
    /// [decision: closed — the computer player's save, written and read whole by its system in the original's section order; a mod keeps its own state in its own saved fields]
    /// </summary>
    internal void Load(SaveReader r, bool playerActive)
    {
        int v = r.Section("Ai ExpansionSystem", 0, 1);
        Active = r.Bool();
        AiSave.Target(r, Current);
        AiSave.Target(r, Candidate);
        Source = r.Int32();
        if (v > 0)
        {
            r.Section("AI Expedition", 0);
            Expedition.Active = r.Bool();
        }
        else if (playerActive) Expedition.Active = true;
    }
}

/// <summary>
/// <c>NAI::Expedition</c> (<c>ExpansionSystem+0x38</c>; ai-player.md §3.8): expedition ships towards unexplored or free harbours,
/// through the navy's route interface (<see cref="NavySystem"/>, <see cref="Expeditions"/>). Its only state is the saved
/// <see cref="Active"/> byte (ctor S 005a02a0, Store S 005a0240, Load S 005a0280), which <see cref="UpdateShipRoutes"/> does not
/// read.
/// </summary>
public sealed class Expedition
{
    public bool Active { get; internal set; }

    /// <summary>
    /// <c>Expedition::UpdateShipRoutes</c> S 005a02c0 (read 2026-10-26), every 211 ticks (<see cref="ExpansionSystem.Update"/>; the
    /// <see cref="Active"/> byte is not consulted), no random draw:
    /// <list type="number">
    /// <item><description>only when the player's stock holds the cost of the tribe's expedition building
    /// (<c>ShipConfig::GetExpeditionBuilding</c> S 00555510): the frame cost and the cost (<c>+0x58</c>, <c>+0x68</c>) joined with
    /// <c>GoodAmountList_AddList</c> S 00552bb0 (a good of both lists once, with the sum; <see cref="AiData.CostSet"/>), tested by
    /// <c>Stock::HasAll</c> S 00539a90 (<see cref="AiPlayer.StockHasAll"/>);</description></item>
    /// <item><description>then over the AI cells in vector order, the harbours of each cell (<c>Cell+0xfc</c>) in order whose flag
    /// cell is not a forbidden harbour position (<c>Player::IsHarborPositionForbidden</c> S 00583610, <c>Player+0xb0</c>), and the
    /// exits of the flag's navy harbour in order that have a ship route; no break: every route is visited, an assignment made
    /// on the way is seen by the routes after it;</description></item>
    /// <item><description>per route: an active expedition of the player on it (<c>HasActivePlayerExpedition</c> S 005ba780) is told
    /// to found the colony when it waits for orders (<c>IsPlayerExpeditionWaitingForOrders</c> S 005ba870,
    /// <c>OrderPlayerExpeditionFoundColony</c> S 005ba8f0), else nothing; without one, the route's far end (harbour A unless A is
    /// this harbour, then B): when its cell is unexplored for the player or it has no owner (<c>+0x08 == -1</c>), and
    /// <c>CanAssignShip</c> S 005baa90 (<c>GetAssignShipBlockReason</c> S 005ba970 == 0) allows it, the nearest idle ship is
    /// assigned (<c>AssignNearestIdleShip</c> S 005ba720).</description></item>
    /// </list>
    /// <para>
    /// Completeness: S 005a02c0 complete; its callees are the navy's ports (<see cref="NavySystem.HasActivePlayerExpedition"/>,
    /// <see cref="NavySystem.IsPlayerExpeditionWaitingForOrders"/>, <see cref="NavySystem.OrderPlayerExpeditionFoundColony"/>,
    /// <see cref="NavySystem.GetAssignShipBlockReason"/>, <see cref="NavySystem.AssignNearestIdleShip"/>).
    /// [deviation: crash] S 005a02c0: the original reads an undefined value for a tribe without an expedition building and
    /// resolves its references unchecked; the remake then orders nothing, or skips the harbour or route whose reference is gone
    /// (guards for cases the shipped data and the reference links do not produce).
    /// </para>
    /// [decision: closed — a step of the computer player's tasks in the original's order; a mod wraps or replaces the task by its name (ai.task)]
    /// </summary>
    internal void UpdateShipRoutes(AiPlayer player)
    {
        var world = player.World;
        if (!world.TryGetSystem<NavySystem>(out var navy) || !world.TryGetSystem<StreetNetSystem>(out var net)) return;
        var game = player.GamePlayer;
        if (game.Tribe is not { } tribe || !navy.Config.ExpeditionBuilding.TryGetValue((TribeDef)tribe.Definition, out var building)
            || building.Entry?.Definition is not BuildingDef def)
            return;
        if (!player.StockHasCost(def, 1)) return;
        int pi = game.Index;
        var map = player.Map;
        foreach (var cell in player.Cells.All)
            foreach (var aiHarbour in cell.Harbors)
            {
                if (net.FlagById(aiHarbour.Flag) is not { } flag || player.ForbiddenHarborPositions.Contains(flag.Cell)) continue;
                if (navy.HarbourById(flag.Harbour) is not { } harbour) continue;
                foreach (var exit in harbour.Exits)
                {
                    if (!exit.Route.IsValid || navy.RouteById(exit.Route) is not { } route) continue;
                    if (navy.HasActivePlayerExpedition(route, pi))
                    {
                        if (navy.IsPlayerExpeditionWaitingForOrders(route, pi)) navy.OrderPlayerExpeditionFoundColony(route, pi);
                        continue;
                    }
                    var farId = route.HarbourA != harbour.Id ? route.HarbourA : route.HarbourB;
                    if (navy.HarbourById(farId) is not { } far) continue;
                    bool unexplored = map.InMap(far.Cell) && !map.IsExplored(far.Cell, pi);
                    if ((unexplored || far.Owner == -1) && navy.GetAssignShipBlockReason(route, pi) == 0)
                        navy.AssignNearestIdleShip(route, pi);
                }
            }
    }
}

/// <summary>
/// <c>NAI::ResourceSystem</c> (<c>Player+0x70</c>; ai-player.md §3.8; read 2026-10-16): the queue of resource-bound needs no owned
/// cell could take (<c>AddPendingNeed</c> S 00590320, <c>RemovePendingNeed</c> S 00590340) and the expansion request towards the
/// best outside resource of the first of them.
/// </summary>
public sealed class AiResourceSystem
{
    readonly AiPlayer player;
    readonly List<AiNeed> queue = new();

    internal AiResourceSystem(AiPlayer player) => this.player = player;

    public bool Active { get; internal set; }

    /// <summary>
    /// +0x0c: the queued needs, in queueing order.
    /// </summary>
    public IReadOnlyList<AiNeed> Queue => queue;

    /// <summary>
    /// +0x20: the kind-1 request.
    /// </summary>
    public ExpansionTarget Target { get; } = new();

    /// <summary>
    /// +0x34: the mining good of the request, −1 for none (the constructor S 00590370).
    /// </summary>
    public int State { get; private set; } = -1;

    /// <summary>
    /// S 00590320: queued, <c>placementPending</c> set.
    /// [decision: closed — the player's mirror of the village, kept by the village's events in the original's order; a call out of that order breaks its links]
    /// </summary>
    internal void AddPending(AiNeed n)
    {
        queue.Add(n);
        n.PlacementPending = true;
    }

    /// <summary>
    /// S 00590340 (the remove of <c>ReferencesBuilding::Remove</c>, the first equal reference) without the flag, which the
    /// foundation's <see cref="AiPlayer.DequeueResourceNeed"/> clears.
    /// [decision: closed — the player's mirror of the village, kept by the village's events in the original's order; a call out of that order breaks its links]
    /// </summary>
    internal void Remove(AiNeed n) => queue.Remove(n);

    /// <summary>
    /// <c>ResourceSystem::Deactivate</c> S 00590750: every queued need taken off (its flag cleared), inactive.
    /// [decision: closed — the player's activation, deactivation and load call it in the original's order (AiPlayer.Activate, Deactivate, Load)]
    /// </summary>
    internal void Deactivate()
    {
        foreach (var n in queue.ToList()) player.DequeueResourceNeed(n);
        queue.Clear();
        Active = false;
    }

    /// <summary>
    /// <c>ResourceSystem::UpdateExpansionTarget</c> S 00590820 (every 23 ticks, not gated by <c>expansionEnabled</c>): only without a
    /// request and with a queued need. For the first need's mining good <c>G</c>, over the low-res resource cells (x outer, y
    /// inner) and their elements of <c>G</c> on a continent of <see cref="ConqueredContinents"/> with an amount above 2:
    /// <c>score = (ScoreLowResCandidate + amount) / (failures + 1)</c> (float; the failures are <c>value0</c> of the
    /// <see cref="LowResResourceMapAdds"/>); the strictly highest above 0 wins. The need leaves the queue whatever the result.
    /// With a winner: <see cref="State"/> = <c>G</c> and a kind-1 request at <c>4 · r</c> for the first resource cell <c>r</c>
    /// (x outer, y inner) from <c>4 · best</c> to <c>4 · best + 4</c> <b>inclusive</b> (5 x 5 cells: the end comes from the next
    /// low-res cell's origin) that holds <c>G</c>; none, no request.
    /// </summary>
    public void UpdateExpansionTarget()
    {
        if (Target.Kind != 0 || queue.Count == 0) return;
        var need = queue[0];
        int good = player.MiningGoodOf(need);
        var ai = player.System;
        var best = BestExpansionCell(good, out _);
        player.DequeueResourceNeed(need);
        if (best.X < 0) return;
        State = player.MiningGoodOf(need);
        var map = ai.ResourceMap;
        for (int x = best.X * 4; x <= best.X * 4 + 4; x++)
            for (int y = best.Y * 4; y <= best.Y * 4 + 4; y++)
            {
                var r = new GridPos(x, y);
                if (map.IsValid(r) && map.At(r).GetTotalAmount(State) > 0)
                {
                    Target.Set(1, new MapPos(x * 4, y * 4), player.Now);
                    return;
                }
            }
    }

    /// <summary>
    /// The scan of <see cref="UpdateExpansionTarget"/>: over the low-res resource grid (x outer, y inner) every item of the good
    /// on a conquered area with more than 2 left scores <c>(ScoreLowResCandidate + amount) / (failures + 1)</c>; a strictly
    /// higher score than the best (start 0) keeps the cell. The best cell, or (−1, −1).
    /// </summary>
    public GridPos BestExpansionCell(int good, out float bestScore)
    {
        var low = player.System.LowResResourceMap;
        bestScore = 0f;
        var best = GridPos.None;
        for (int x = 0; x < low.Width; x++)
            for (int y = 0; y < low.Height; y++)
            {
                var p = new GridPos(x, y);
                if (!low.IsValid(p)) continue;
                var items = low.At(p).Items;
                // the candidate score depends on the cell and the good alone (pure): once per cell
                float candidate = 0f;
                bool scored = false;
                for (int i = 0; i < items.Count; i++)
                {
                    var e = items[i];
                    if (e.ResourceId != good || !player.Conquered.Contains(e.AreaId) || e.Amount <= 2) continue;
                    if (!scored)
                    {
                        candidate = ScoreLowResCandidate(p, good);
                        scored = true;
                    }
                    float score = candidate + e.Amount;
                    score /= (float)(player.LowResResourceAdds.Failures(p) + 1u);
                    if (bestScore < score)
                    {
                        best = p;
                        bestScore = score;
                    }
                }
            }
        return best;
    }

    /// <summary>
    /// <c>ResourceSystem::ScoreLowResCandidate(lowResPos, need)</c> S 00590400: <c>C</c> = the own AI cell whose centre is nearest
    /// to <c>16 · lowResPos</c> (<c>CellSystem::FindNearestCell</c> S 0058abe0, strictly, from 1000000); <c>r</c> = the nearest
    /// unclaimed resource cell of the good in the low-res cell, from <c>C</c>'s centre in resource cells
    /// (<see cref="ResourceMapAdds.FindNearestUnclaimedCell"/>). Without <c>C</c> or <c>r</c>: −1000. Else
    /// <code><![CDATA[
    /// cost = 6 * enemyMinusAllied(threat, lowRes(4 r)) + 30 * hexDistance(C.centre, 4 r)   (float), at least 1
    /// cost = cost + 360 + cost + 360   when an AI cell stands at lowResPos (16 x 16 = one AI cell)
    /// score = 1200 - cost
    /// ]]></code>
    /// </summary>
    public float ScoreLowResCandidate(GridPos lowResPos, int good)
    {
        var origin = new MapPos(lowResPos.X << 4, lowResPos.Y << 4);
        AiCell? nearest = null;
        int bestDistance = 1000000;
        foreach (var c in player.Cells.All)
        {
            int d = HexGrid.Distance(c.Centre, origin);
            if (d < bestDistance)
            {
                bestDistance = d;
                nearest = c;
            }
        }
        if (nearest is null) return -1000f;
        var reference = new GridPos(nearest.Centre.X / 4, nearest.Centre.Y / 4);
        var free = player.ResourceAdds.FindNearestUnclaimedCell(player.System.ResourceMap, lowResPos, reference, good);
        if (free.X < 0) return -1000f;
        var freePos = new MapPos(free.X * 4, free.Y * 4);
        float threat = player.Military.EnemyMinusAllied(0, GridPos.LowResOf(freePos));
        int distance = HexGrid.Distance(nearest.Centre, freePos);
        float cost = threat * 6.0f + distance * 30.0f;
        if (cost <= 1.0f) cost = 1.0f;
        if (player.Cells.At(GridPos.CellOf(origin)) is not null) cost = cost + 360.0f + cost + 360.0f;
        return 1200.0f - cost;
    }

    /// <summary>
    /// <c>ClearTargetHalveCellCounter</c> S 00590650 / <c>ClearTargetIncrementCellCounter</c> S 005906d0: the failure counter of the
    /// low-res resource cell of the request's position (<c>pos / 16</c>) halved (success) or raised; the request's kind 0 and
    /// <see cref="State"/> −1.
    /// [decision: closed — the player's mirror of the village, kept by the village's events in the original's order; a call out of that order breaks its links]
    /// </summary>
    internal void ClearTarget(bool succeeded)
    {
        var p = new GridPos(Target.Pos.X / 16, Target.Pos.Y / 16);
        var adds = player.LowResResourceAdds;
        uint v = adds.Failures(p);
        adds.SetFailures(p, succeeded ? v >> 1 : v + 1);
        Target.Kind = 0;
        State = -1;
    }

    /// <summary>
    /// <c>ResourceSystem::Store</c> S 005905a0: the tag <c>Ai ResourceSystem</c> v0; active; the queue (<c>Ai ReferncesNeed</c>);
    /// the request; the state.
    /// [decision: closed — the computer player's save, written and read whole by its system in the original's section order; a mod keeps its own state in its own saved fields]
    /// </summary>
    internal void Save(SaveWriter w)
    {
        w.Section("Ai ResourceSystem", 0);
        w.Bool(Active);
        AiSave.Refs(w, AiSave.ReferencesNeed, queue, static n => n.Id);
        AiSave.Target(w, Target);
        w.Int32(State);
    }

    /// <summary>
    /// <c>ResourceSystem::Load</c> S 005905f0 with the post-load S 00582e10 (the queue's references resolved at the relink, in
    /// their order).
    /// [decision: closed — the computer player's save, written and read whole by its system in the original's section order; a mod keeps its own state in its own saved fields]
    /// </summary>
    internal void Load(SaveReader r, AiLoad ctx)
    {
        r.Section("Ai ResourceSystem", 0);
        Active = r.Bool();
        var ids = AiSave.Refs(r, AiSave.ReferencesNeed);
        AiSave.Target(r, Target);
        State = r.Int32();
        queue.Clear();
        ctx.Link(() =>
        {
            foreach (var id in ids)
                if (player.FindNeed(id) is { } n) queue.Add(n);
                else ctx.Missing("a queued need of the resource system", id);
        });
    }
}

/// <summary>
/// <c>NAI::ConqueredContinents</c> (<c>Player+0x8c</c>; ai-player.md §3.8): the set of continent ids of the player's cells.
/// <c>Rebuild</c> S 0058b600 (every 1323 ticks and on a script's map change): cleared, then every cell's <c>continentId</c> inserted.
/// Activation only sets it active (empty until the first rebuild).
/// </summary>
public sealed class ConqueredContinents
{
    // the set as an ascending list (the original's tree's order), walked without allocating: the checksum writes it at every
    // net tick
    readonly List<int> ids = new();

    public bool Active { get; internal set; }

    public IReadOnlyCollection<int> Ids => ids;

    public bool Contains(int id) => ids.BinarySearch(id) >= 0;

    public void Rebuild(CellSystem cells)
    {
        ids.Clear();
        foreach (var c in cells.All) Add(c.ContinentId);
    }

    void Add(int id)
    {
        int i = ids.BinarySearch(id);
        if (i < 0) ids.Insert(~i, id);
    }

    /// <summary>
    /// <c>ClearList10_ResetFlag8</c>.
    /// </summary>
    internal void Deactivate()
    {
        ids.Clear();
        Active = false;
    }

    /// <summary>
    /// <c>ConqueredContinents::Store</c> S 0058b510: the tag <c>Ai ConqueredContinents</c> v0, active, the count, the ids.
    /// [decision: closed — the computer player's save, written and read whole by its system in the original's section order; a mod keeps its own state in its own saved fields]
    /// </summary>
    internal void Save(SaveWriter w)
    {
        w.Section("Ai ConqueredContinents", 0);
        w.Bool(Active);
        w.Count(ids.Count);
        foreach (int id in ids) w.Int32(id);
    }

    /// <summary>
    /// <c>ConqueredContinents::Load</c> S 0058b6b0: the ids inserted into the set.
    /// [decision: closed — the computer player's save, written and read whole by its system in the original's section order; a mod keeps its own state in its own saved fields]
    /// </summary>
    internal void Load(SaveReader r)
    {
        r.Section("Ai ConqueredContinents", 0);
        Active = r.Bool();
        ids.Clear();
        int n = r.Count(4);
        for (int i = 0; i < n; i++) Add(r.Int32());
    }
}
