using Core.Game.AI.Expansion;

namespace Core.Game.AI.Needs;

public sealed partial class NeedsArrangement
{
    /// <summary>
    /// The resource-bound branch of <c>TryPlaceNeed</c> S 00593ea0 (§3.4 step 3; read 2026-10-16): over the acceptable cells (vector
    /// order) the resource cell <see cref="ResourceMapAdds.FindBestOwnedCell"/> finds for the need's mining good; a cell with one
    /// costs <c>input0</c> (the distance to a supplier of the good's first input, 0 without inputs) combined with the consumer
    /// distance (100000 cut-offs as for plain needs). The first cell with a resource cell is taken whatever its cost (the best stays
    /// 100000 when its cost is not below), a later one only with a strictly lower cost. The winner: the need's old claim
    /// released, the new cell claimed, the need taken off the resource system's queue, then filed in the cell (placed). None: the
    /// need queued with the resource system (<c>placementPending</c>), not placed.
    /// </summary>
    public bool PlaceResourceNeed(AiNeed n)
    {
        int good = player.MiningGoodOf(n);
        var goodDef = player.Data.Good(n.GoodId);
        int firstInput = goodDef is { Costs.Count: > 0 } ? AiData.IdOf(goodDef.Costs[0].Good) : -1;
        int best = 100000;
        AiCell? bestCell = null;
        var bestPos = GridPos.None;
        bool collected = false;
        foreach (var cell in player.Cells.All)
        {
            if (!cell.CanAcceptNeed(n, player.Limits.CellNeeds)) continue;
            var r = player.ResourceAdds.FindBestOwnedCell(player, player.System.ResourceMap, cell.Pos, good);
            if (r.X < 0) continue;
            if (!collected)
            {
                CollectHolders(goodDef, true, n.GoodId);
                collected = true;
            }
            int input = firstInput == -1 ? 0 : MinOverHolders(inputSpans[0], cell.Centre);
            int consumer = MinDistanceToConsumerOf(cell.Centre);
            int score = consumer;
            if (input < 100000)
            {
                score = input;
                if (consumer < 100000) score = input + consumer;
            }
            if (best <= score)
            {
                if (bestCell is not null) continue;
                score = best;
            }
            best = score;
            bestCell = cell;
            bestPos = r;
        }
        if (bestCell is null)
        {
            player.ResourceAi.AddPending(n);
            return false;
        }
        if (n.ResourcePos.X >= 0) player.ReleaseResourceClaim(n);
        n.ResourcePos = bestPos;
        player.ResourceAdds.Claim(n);
        if (n.PlacementPending) player.DequeueResourceNeed(n);
        AiPlayer.LinkNeedCell(n, bestCell);
        return true;
    }
}

public sealed partial class NeedsConstruction
{
    /// <summary>
    /// The "special" test of <c>TryStartRequest</c> S 00593070: over the elements of the claimed resource cell of the shared
    /// resource map that hold the need's mining good, the first one a map-table element (kind 1) and none after it of another
    /// kind. A claimed position off the resource map (a fault in the original) is not special.
    /// </summary>
    public bool IsSpecialResource(AiNeed need)
    {
        var map = player.System.ResourceMap;
        if (!map.IsValid(need.ResourcePos)) return false;
        bool special = false;
        int good = player.MiningGoodOf(need);
        bool first = true;
        foreach (var e in map.At(need.ResourcePos).Items)
        {
            if (e.ResourceId != good) continue;
            if (e.SourceKind == 1)
            {
                if (first) special = true;
            }
            else special = false;
            first = false;
        }
        return special;
    }
}
