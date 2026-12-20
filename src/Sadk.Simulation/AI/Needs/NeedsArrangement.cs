using Core.Game.AI.Save;
using Sadk.Engine;
using Sadk.Engine.Content;
using Sadk.Engine.Simulation;

namespace Core.Game.AI.Needs;

/// <summary>
/// <c>ExpansionTarget</c> (ai-player.md §3.8, §7; <c>Store</c> S 005a0180): an expansion request of one producer, kind 0 = none,
/// 1 towards, 2 at, 3 anywhere, with its position and time.
/// </summary>
[ModApi(Since = "0.4")]
public sealed class ExpansionTarget
{
    public int Kind { get; set; }
    public MapPos Pos { get; set; } = MapPos.None;
    public float Time { get; set; }

    public bool IsSet => Kind != 0;

    /// <summary>
    /// <c>ExpansionTarget::Set(kind, pos)</c>: the kind, the position, the game time.
    /// </summary>
    public void Set(int kind, MapPos pos, float now)
    {
        Kind = kind;
        Pos = pos;
        Time = now;
    }

    public void Clear()
    {
        Kind = 0;
        Pos = MapPos.None;
        Time = 0f;
    }

    public void CopyFrom(ExpansionTarget o)
    {
        Kind = o.Kind;
        Pos = o.Pos;
        Time = o.Time;
    }
}

/// <summary>
/// <c>NAI::NeedsArrangement</c> (ai-player.md §3.4; read 2026-10-16): which cell a need goes to. Every 13 ticks
/// (<c>Update</c> S 00594650) the group needs of <c>needsB</c> until one was instantiated, then the needs of <c>needsA</c>
/// without a cell until one <see cref="TryPlaceNeed"/> answers true.
/// </summary>
public sealed partial class NeedsArrangement
{
    readonly AiPlayer player;

    internal NeedsArrangement(AiPlayer player) => this.player = player;

    public bool Active { get; internal set; }

    /// <summary>
    /// +0x0c: the kind-3 expansion request ("no cell accepts a need").
    /// </summary>
    public ExpansionTarget Target { get; } = new();

    /// <summary>
    /// +0x20: the good the tribe's first working-mode-2 building plants (<c>AiTribe_GetPlantedResourceOfMode2Building</c>
    /// S 0059faf0), −1 for none.
    /// </summary>
    public int PlantedResourceType => player.Tribe is { } t ? player.System.TribeData(t).PlantedGood : -1;

    /// <summary>
    /// S 00594650.
    /// [decision: closed — a step of the computer player's tasks in the original's order; a mod wraps or replaces the task by its name (ai.task)]
    /// </summary>
    internal void Update()
    {
        // each walk over a copy, as a placed need adds and removes needs; one list kept for the copies
        snapshot.AddRange(player.NeedsB.Values);
        foreach (var g in snapshot)
            if (g.Active && InstantiateGroupNeed(g)) break;
        snapshot.Clear();
        snapshot.AddRange(player.NeedsA.Values);
        foreach (var n in snapshot)
            if (n.Active && n.Cell is null && TryPlaceNeed(n)) break;
        snapshot.Clear();
    }

    // the copy of a need list that Update walks (scratch, empty between its calls)
    readonly List<AiNeed> snapshot = new();
    // the members' cumulative weights of a group need's roll (scratch, emptied at each roll)
    readonly SortedDictionary<int, int> weights = new();

    /// <summary>
    /// <c>NeedsArrangement::InstantiateGroupNeed</c> S 005943c0: a group need without a child rolls one among the tribe's
    /// members (<see cref="AiPlayer.GroupMembers"/>) by their <c>gp_setAiRandomValue</c>; one whose child is unplaced and queued
    /// with the resource system has the child removed and rolls among the members without deposits and fields; any other is
    /// left alone (false). The weights are a map from the running total to the member, so a member of weight 0 replaces the
    /// one before it; the roll is <c>rand % total</c> (one draw) and picks the first total above it; the child need is made and
    /// linked.
    /// </summary>
    public bool InstantiateGroupNeed(AiNeed group)
    {
        weights.Clear();
        int total = 0;
        if (group.Child is null)
        {
            foreach (int m in player.GroupMembers(group.GoodId))
            {
                total += player.Data.Good(m)?.Ai.RandomValue ?? 0;
                weights[total] = m;
            }
        }
        else
        {
            var child = group.Child;
            if (child.Cell is not null || !child.PlacementPending) return false;
            player.RemoveNeed(child);
            foreach (int m in player.GroupMembers(group.GoodId))
            {
                var g = player.Data.Good(m);
                if (g is null || g.EnableDeposits || g.EnableFields) continue;
                total += g.Ai.RandomValue;
                weights[total] = m;
            }
        }
        // [deviation: crash] S 005943c0: the original divides by the total unguarded and reads past an empty map
        if (total <= 0 || weights.Count == 0) return false;
        int roll = (int)(player.World.Random.Next() % (uint)total);
        int pick = -1;
        foreach (var (bound, member) in weights)
        {
            pick = member;                                  // the last member when no bound is above the roll
            if (roll < bound) break;
        }
        var n = player.AddNeed(pick);
        group.Child = n;
        n.Parent = group;
        return true;
    }

    /// <summary>
    /// <c>NeedsArrangement::TryPlaceNeed</c> S 00593ea0 (§3.4): the inputs check (<see cref="AreInputsSupplied"/>, else
    /// <c>!TryQueueMissingInput</c>); a plain need (neither deposits nor fields, or the planted good) goes to the acceptable
    /// cell with the lowest <c>50 · needs of the good in the cell + input distances</c> combined with the consumer distance
    /// (the first acceptable cell until a lower score below 100000 beats it), or posts the kind-3 expansion request; a
    /// resource-bound need not queued with the resource system is placed by the expansion (Expansion/).
    /// </summary>
    public bool TryPlaceNeed(AiNeed n)
    {
        if (!AreInputsSupplied(n.GoodId)) return !TryQueueMissingInput(n.GoodId);
        if ((!n.EnableDeposits && !n.EnableFields) || n.GoodId == PlantedResourceType)
        {
            var good = player.Data.Good(n.GoodId);
            AiCell? best = null;
            int bestScore = 100000;
            bool collected = false;
            foreach (var cell in player.Cells.All)
            {
                if (!cell.CanAcceptNeed(n, player.Limits.CellNeeds)) continue;
                best ??= cell;
                if (!collected)
                {
                    CollectHolders(good, false, n.GoodId);
                    collected = true;
                }
                int inputs = cell.CountNeedsOfType(n.GoodId) * 50;
                for (int i = 0; i < inputSpans.Count; i++) inputs += MinOverHolders(inputSpans[i], cell.Centre);
                int consumer = MinDistanceToConsumerOf(cell.Centre);
                int score = consumer;
                if (inputs < 100000)
                {
                    score = inputs;
                    if (consumer < 100000) score = inputs + consumer;
                }
                if (score < bestScore)
                {
                    best = cell;
                    bestScore = score;
                }
            }
            if (best is not null)
            {
                AiPlayer.LinkNeedCell(n, best);
                return true;
            }
            if (!Target.IsSet) Target.Set(3, player.Start, player.Now);
            return false;
        }
        if (n.PlacementPending) return false;
        return PlaceResourceNeed(n);
    }

    /// <summary>
    /// <c>NeedsArrangement::AreInputsSupplied</c> S 00593aa0: a good with inputs and <c>aiNeedsCosts</c> needs every input as
    /// a production in some cell or at least 6 in stock (<see cref="Sadk.Engine.Content.AiLimitsSection.InputStock"/>).
    /// </summary>
    public bool AreInputsSupplied(int good)
    {
        var g = player.Data.Good(good);
        if (g is null || g.Costs.Count == 0 || !g.Ai.NeedsCosts) return true;
        foreach (int input in AiData.InputsOf(g))
            if (!AnyCellHasObjectOfType(input) && player.Stock(input) < player.Limits.InputStock) return false;
        return true;
    }

    /// <summary>
    /// <c>NeedsArrangement::TryQueueMissingInput</c> S 00593b50: the first input that no cell produces, with a stock below 6
    /// (<see cref="Sadk.Engine.Content.AiLimitsSection.InputStock"/>) and
    /// no need without a building gets a need (false); true when there is none.
    /// </summary>
    public bool TryQueueMissingInput(int good)
    {
        foreach (int input in AiData.InputsOf(player.Data.Good(good)))
            if (!AnyCellHasObjectOfType(input) && player.Stock(input) < player.Limits.InputStock && player.FindNeedOfTypeWithoutBuilding(input) is null)
            {
                player.AddNeed(input);
                return false;
            }
        return true;
    }

    /// <summary>
    /// <c>CellSystem::AnyCellHasObjectOfType</c> S 0058ac60.
    /// </summary>
    public bool AnyCellHasObjectOfType(int good)
    {
        var cells = player.Cells.All;
        for (int i = 0; i < cells.Count; i++)
            if (cells[i].CountObjectsOfType(good) > 0) return true;
        return false;
    }

    // A cell that holds a good, as MinDistanceToCellWithType and MinDistanceToConsumer see it: its centre, whether a free
    // production halves the distance, and the factor of a consumer's distance (the cell's needs of the placed good + 1).
    readonly record struct GoodHolder(MapPos Centre, bool Half, int Factor);

    // the holders of the goods of one placement, a span per good: the inputs in list order, then the consumers
    readonly List<GoodHolder> holders = new();
    readonly List<(int Start, int Count)> inputSpans = new(), consumerSpans = new();

    /// <summary>
    /// The holders a placement's distance terms read, collected once (the cells do not change while a placement is scored):
    /// per input of <paramref name="good"/> in list order (only the first with <paramref name="firstInputOnly"/>) the cells
    /// that hold it, and per consumer of <paramref name="placed"/> (<see cref="AiTribeData.ConsumersOf"/>) the cells that hold
    /// the consumer, with the factor of <see cref="MinDistanceToConsumer"/>.
    /// </summary>
    public void CollectHolders(Sadk.Engine.Content.GoodDef? good, bool firstInputOnly, int placed)
    {
        holders.Clear();
        inputSpans.Clear();
        consumerSpans.Clear();
        if (good is not null)
            foreach (var c in good.Costs)
            {
                inputSpans.Add(Collect(AiData.IdOf(c.Good), -1));
                if (firstInputOnly) break;
            }
        if (player.Tribe is { } tribe)
            foreach (int k in player.System.TribeData(tribe).ConsumersOf(placed)) consumerSpans.Add(Collect(k, placed));
    }

    (int Start, int Count) Collect(int good, int factorGood)
    {
        int start = holders.Count;
        foreach (var c in player.Cells.All)
        {
            bool half;
            if (c.HasFreeProductionOfType(good)) half = true;
            else if (c.CountObjectsOfType(good) > 0) half = false;
            else continue;
            holders.Add(new GoodHolder(c.Centre, half, factorGood == -1 ? 1 : c.CountNeedsOfType(factorGood) + 1));
        }
        return (start, holders.Count - start);
    }

    /// <summary>
    /// The input spans of the last <see cref="CollectHolders"/>, in input order.
    /// </summary>
    public IReadOnlyList<(int Start, int Count)> InputSpans => inputSpans;

    /// <summary>
    /// <see cref="MinDistanceToCellWithType"/> over one span of <see cref="CollectHolders"/> (each holder's distance, halved
    /// for a free production, times its factor), starting from <paramref name="min"/>.
    /// </summary>
    public int MinOverHolders((int Start, int Count) span, MapPos pos, int min = 100000)
    {
        for (int i = span.Start; i < span.Start + span.Count; i++)
        {
            var h = holders[i];
            int d = HexGrid.Distance(h.Centre, pos);
            if (h.Half) d /= 2;
            d *= h.Factor;
            if (d < min) min = d;
        }
        return min;
    }

    /// <summary>
    /// <see cref="MinDistanceToConsumer"/> of the placed good of the last <see cref="CollectHolders"/> at <paramref name="pos"/>.
    /// </summary>
    public int MinDistanceToConsumerOf(MapPos pos)
    {
        int best = 100000;
        for (int i = 0; i < consumerSpans.Count; i++) best = MinOverHolders(consumerSpans[i], pos, best);
        return best;
    }

    /// <summary>
    /// <c>GetMinDistanceToCellWithType</c> S 00593c20: the smallest hex distance from <c>pos</c> to a cell centre with a free
    /// production of the good (halved) or a production of it (full); 100000 when none.
    /// </summary>
    public int MinDistanceToCellWithType(int good, MapPos pos)
    {
        int min = 100000;
        foreach (var c in player.Cells.All)
        {
            int d;
            if (c.HasFreeProductionOfType(good)) d = HexGrid.Distance(c.Centre, pos) / 2;
            else if (c.CountObjectsOfType(good) > 0) d = HexGrid.Distance(c.Centre, pos);
            else continue;
            if (d < min) min = d;
        }
        return min;
    }

    /// <summary>
    /// <c>GetMinDistanceToConsumer</c> S 00593cd0: over the tribe's goods <c>K</c> that are not settlers and whose cost list
    /// names the good (once per naming entry), and every cell: half the distance with a free production of <c>K</c>, the full
    /// distance with a production of it, else the best so far; times (needs of the good in the cell + 1); the minimum, 100000
    /// when none.
    /// </summary>
    public int MinDistanceToConsumer(int good, MapPos pos)
    {
        int best = 100000;
        if (player.Tribe is not { } tribe) return best;
        foreach (int k in player.Data.GoodsOf(tribe))
        {
            var kd = player.Data.Good(k);
            if (kd is null || kd.Type == GoodType.Settler) continue;
            foreach (int input in AiData.InputsOf(kd))
            {
                if (input != good) continue;
                foreach (var c in player.Cells.All)
                {
                    int d;
                    if (c.HasFreeProductionOfType(k)) d = HexGrid.Distance(c.Centre, pos) / 2;
                    else if (c.CountObjectsOfType(k) > 0) d = HexGrid.Distance(c.Centre, pos);
                    else d = best;
                    d *= c.CountNeedsOfType(good) + 1;
                    if (d < best) best = d;
                }
            }
        }
        return best;
    }

    /// <summary>
    /// <c>NeedsArrangement::Store</c> S 005938d0: the tag <c>AI NeedsArrangement</c> v0, active, the request.
    /// [decision: closed — the computer player's save, written and read whole by its system in the original's section order; a mod keeps its own state in its own saved fields]
    /// </summary>
    internal void Save(SaveWriter w)
    {
        w.Section("AI NeedsArrangement", 0);
        w.Bool(Active);
        AiSave.Target(w, Target);
    }

    /// <summary>
    /// <c>NeedsArrangement::Load</c> S 00593a10, the mirror of <see cref="Save"/>.
    /// [decision: closed — the computer player's save, written and read whole by its system in the original's section order; a mod keeps its own state in its own saved fields]
    /// </summary>
    internal void Load(SaveReader r)
    {
        r.Section("AI NeedsArrangement", 0);
        Active = r.Bool();
        AiSave.Target(r, Target);
    }
}
