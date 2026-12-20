using Core.Game.AI.Expansion;
using Core.Game.AI.Needs;
using Sadk.Engine.Simulation;

namespace Core.Game.AI;

/// <remarks>
/// <para>
/// The cells' side of the expansion (ai-player.md §3.2; read 2026-10-16): CellExpansion S 0059e1c0, the territory map's cell
/// bookkeeping, the threat trigger S 00594b20 and the harbours of a cell (Cell::AddHarbor S 005957e0).
/// </para>
/// </remarks>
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

    /// <summary>
    /// CellExpansion.
    /// </summary>
    void ActivateExpansionStep() => CellExpansionActive = true;

    /// <summary>
    /// <c>TerritoryMap::OnCellAdded</c> S 00591260.
    /// [decision: closed — the player's mirror of the village, kept by the village's events in the original's order; a call out of that order breaks its links]
    /// </summary>
    void CellAdded(AiCell c) => Player.TerritoryMap.SetCell(c, true);

    /// <summary>
    /// <c>TerritoryMap::OnCellRemoved</c> S 00591330.
    /// [decision: closed — the player's mirror of the village, kept by the village's events in the original's order; a call out of that order breaks its links]
    /// </summary>
    void CellRemoved(AiCell c) => Player.TerritoryMap.SetCell(c, false);

    /// <summary>
    /// <c>CellExpansion::Update</c> S 0059e1c0 (every 19 ticks): only without an open request; among the cells (vector order) with
    /// an armed threat trigger the strictly highest <c>(now − startTime) · value</c> above 0; its trigger restarted
    /// (<c>Trigger::ResetStartTime</c> S 005a7980: only the start time) and a kind-2 request at <c>(16 x, 16 y)</c> of the cell
    /// (<see cref="AiTaskNames.CellExpansion"/>).
    /// </summary>
    public void UpdateExpansion()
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
}

public sealed partial class AiCell
{
    /// <summary>
    /// <c>Cell::UpdateThreatTrigger</c> S 00594b20 (§3.2):
    /// <code><![CDATA[
    /// score = ((E0 - E2) / 100 + (#default - 5 * #military)) / (territory(16 x, 16 y).counters[0] + 1)
    /// ]]></code>
    /// <c>E0</c>, <c>E2</c> = the enemy-minus-allied 3 x 3 sums of <c>value[0]</c> and <c>value[2]</c> at the low-res cell of the
    /// centre (<see cref="Military.AiMilitarySystem.EnemyMinusAllied(int, GridPos)"/>), the counter that of the territory element at the low-res cell of the
    /// block's corner (float, <c>counters[0]</c> unsigned). A score above 0 arms an idle trigger (<c>Trigger::Start</c>, then the
    /// value = score; an armed trigger keeps its value); a score of 0 or below disarms it.
    /// [decision: closed — the player's mirror of the village, kept by the village's events in the original's order; a call out of that order breaks its links]
    /// </summary>
    void UpdateThreatTrigger()
    {
        var player = Player;
        float defaults = Default.Count, military = Military.Count * 5;
        var low = GridPos.LowResOf(Centre);
        float e0 = player.Military.EnemyMinusAllied(0, low);
        float e2 = player.Military.EnemyMinusAllied(2, low);
        var corner = GridPos.LowResOf(new MapPos(Pos.X << 4, Pos.Y << 4));
        float counter = player.TerritoryMap.At(corner).Counters[TerritoryMapElement.FailedMilitaryOrders];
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
    /// [decision: closed — the player's mirror of the village, kept by the village's events in the original's order; a call out of that order breaks its links]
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
    /// [decision: closed — the player's mirror of the village, kept by the village's events in the original's order; a call out of that order breaks its links]
    /// </summary>
    internal void RemoveHarbor(AiHarbor h)
    {
        int i = Harbors.FindIndex(x => x.Id == h.Id);
        if (i >= 0) Harbors.RemoveAt(i);
    }
}
