using Sadk.Engine.Simulation;

namespace Core.Game.AI;

// The cells' side of the expansion (ai-player.md §3.2; read 2026-10-16): CellExpansion S 0059e1c0, the territory map's cell
// bookkeeping, the threat trigger S 00594b20 and the harbours of a cell (Cell::AddHarbor S 005957e0).
public sealed partial class CellSystem
{
    /// <summary>
    /// <c>CellExpansion</c> (+0x28) active byte.
    /// </summary>
    public bool CellExpansionActive { get; private set; }

    /// <summary>
    /// <c>CellExpansion</c> +0x0c: the kind-2 expansion request ("this threatened cell wants a military building").
    /// </summary>
    public ExpansionTarget CellExpansionTarget { get; } = new();

    partial void ActivateExpansionStep() => CellExpansionActive = true;

    /// <summary>
    /// <c>TerritoryMap::OnCellAdded</c> S 00591260.
    /// </summary>
    partial void CellAdded(AiCell c) => Player.TerritoryMap.SetCell(c, true);

    /// <summary>
    /// <c>TerritoryMap::OnCellRemoved</c> S 00591330.
    /// </summary>
    partial void CellRemoved(AiCell c) => Player.TerritoryMap.SetCell(c, false);

    /// <summary>
    /// <c>CellExpansion::Update</c> S 0059e1c0 (every 19 ticks): only without an open request; among the cells (vector order) with
    /// an armed threat trigger the strictly highest <c>(now − startTime) · value</c> above 0; its trigger restarted
    /// (<c>Trigger::ResetStartTime</c> S 005a7980: only the start time) and a kind-2 request at <c>(16 x, 16 y)</c> of the cell.
    /// </summary>
    partial void UpdateExpansion()
    {
        if (CellExpansionTarget.Kind != 0) return;
        float now = Player.Now, best = 0f;
        AiCell? pick = null;
        foreach (var c in All)
        {
            if (!c.ThreatTrigger.Active) continue;
            float score = (now - c.ThreatTrigger.StartTime) * c.ThreatTrigger.Value;
            if (best < score)
            {
                pick = c;
                best = score;
            }
        }
        if (pick is null) return;
        pick.ThreatTrigger.StartTime = now;
        CellExpansionTarget.Set(2, new MapPos(pick.Pos.X << 4, pick.Pos.Y << 4), now);
    }

    /// <summary>
    /// <c>CellExpansion::Store</c> S 0059e050: active, the request.
    /// </summary>
    partial void WriteExpansion(ChecksumWriter w)
    {
        w.Bool(CellExpansionActive);
        CellExpansionTarget.Write(w);
    }
}

public sealed partial class AiCell
{
    /// <summary>
    /// <c>Cell::UpdateThreatTrigger</c> S 00594b20 (§3.2):
    /// <code><![CDATA[
    /// score = ((E0 - E2) / 100 + (#default - 5 * #military)) / (territory(16 x, 16 y).counters[0] + 1)
    /// ]]></code>
    /// <c>E0</c>, <c>E2</c> = the enemy-minus-allied 3 x 3 sums of <c>value[0]</c> and <c>value[2]</c> at the low-res cell of the
    /// centre (<see cref="AiPlayer.EnemyMinusAllied"/>), the counter that of the territory element at the low-res cell of the
    /// block's corner (float, <c>counters[0]</c> unsigned). A score above 0 arms an idle trigger (<c>Trigger::Start</c>, then the
    /// value = score; an armed trigger keeps its value); a score of 0 or below disarms it.
    /// </summary>
    partial void UpdateThreatTrigger()
    {
        var player = Player;
        float defaults = Default.Count, military = Military.Count * 5;
        var low = GridPos.LowResOf(Centre);
        float e0 = player.EnemyMinusAllied(0, low);
        float e2 = player.EnemyMinusAllied(2, low);
        var corner = GridPos.LowResOf(new MapPos(Pos.X << 4, Pos.Y << 4));
        float counter = player.TerritoryMap.At(corner).Counters[0];
        float score = ((e0 - e2) / 100.0f + (defaults - military)) / (counter + 1.0f);
        if (score <= 0f)
        {
            if (ThreatTrigger.Active) ThreatTrigger.Stop();
        }
        else if (!ThreatTrigger.Active)
        {
            ThreatTrigger.Start(player.Now);
            ThreatTrigger.Value = score;
        }
    }

    /// <summary>
    /// <c>Cell::AddHarbor</c> S 005957e0 (through <c>NAI_LinkHarborCell</c> S 00597b70): the harbour's cell set, filed, the centre
    /// refined with the harbour flag's position, the threat trigger recomputed.
    /// </summary>
    internal void AddHarbor(AiHarbor h)
    {
        h.AiCell = this;
        Harbors.Add(h);
        UpdateCentreIfCloser(h.Cell);
        UpdateThreatTrigger();
    }

    /// <summary>
    /// <c>Cell::RemoveHarbor</c> S 00594770 (through <c>NAI_UnlinkHarborCell</c> S 00597b90): the harbour's entry taken off the cell
    /// by its Unique (<c>AiReferences_RemoveByUniqueId</c>); the centre and the threat trigger stay.
    /// </summary>
    internal void RemoveHarbor(AiHarbor h)
    {
        int i = Harbors.FindIndex(x => x.Id == h.Id);
        if (i >= 0) Harbors.RemoveAt(i);
    }
}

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
    partial void PlaceResourceNeed(AiNeed n, ref bool placed)
    {
        int good = player.MiningGoodOf(n);
        var goodDef = player.Data.Good(n.GoodId);
        int firstInput = goodDef is { Costs.Count: > 0 } ? AiData.IdOf(goodDef.Costs[0].Good) : -1;
        int best = 100000;
        AiCell? bestCell = null;
        var bestPos = GridPos.None;
        foreach (var cell in player.Cells.All)
        {
            if (!cell.CanAcceptNeed(n)) continue;
            var r = player.ResourceAdds.FindBestOwnedCell(player, player.System.ResourceMap, cell.Pos, good);
            if (r.X < 0) continue;
            int input = firstInput == -1 ? 0 : MinDistanceToCellWithType(firstInput, cell.Centre);
            int consumer = MinDistanceToConsumer(n.GoodId, cell.Centre);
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
            return;
        }
        if (n.ResourcePos.X >= 0) player.ReleaseResourceClaim(n);
        n.ResourcePos = bestPos;
        player.ResourceAdds.Claim(n);
        if (n.PlacementPending) player.DequeueResourceNeed(n);
        AiPlayer.LinkNeedCell(n, bestCell);
        placed = true;
    }
}

public sealed partial class NeedsConstruction
{
    /// <summary>
    /// The "special" test of <c>TryStartRequest</c> S 00593070: over the elements of the claimed resource cell of the shared
    /// resource map that hold the need's mining good, the first one a map-table element (kind 1) and none after it of another
    /// kind. A claimed position off the resource map (a fault in the original) is not special.
    /// </summary>
    partial void IsSpecialResource(AiNeed need, ref bool special)
    {
        var map = player.System.ResourceMap;
        if (!map.IsValid(need.ResourcePos)) return;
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
    }
}
