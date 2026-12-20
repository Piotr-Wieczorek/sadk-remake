using Core.Game.AI.Construction;
using Core.Game.AI.Expansion;
using Sadk.Engine.Simulation;

namespace Core.Game.AI.Military;

/// <summary>
/// <c>NAI::Casern</c> (<c>MilitarySystem+0x204</c>, 0x68; ai-player.md §3.10): where the computer player builds a casern. An
/// order owner (id 9) of the construction system. Its switch (<c>+0x64</c>) is <see cref="AiPlayer.CasernPlacementEnabled"/>,
/// which the need creation sets from stage 2.
/// </summary>
public sealed class CasernPlacement
{
    /// <summary>
    /// The score the best position starts from after a sweep (<c>FLT_MIN</c>, 0x00800000): only a positive score qualifies.
    /// </summary>
    public const float NoScore = 1.1754944e-38f;

    readonly AiPlayer player;

    internal CasernPlacement(AiPlayer player) => this.player = player;

    /// <summary>
    /// +0x08: active.
    /// </summary>
    public bool Active { get; internal set; }

    /// <summary>
    /// +0x0c: the sweep over the AI cell grid, one position per call.
    /// </summary>
    public MinMaxCellIterator Cursor { get; } = new();

    /// <summary>
    /// +0x24: the pending construction order.
    /// </summary>
    public ConstructionOrder Order { get; } = new();

    /// <summary>
    /// +0x50: the best score of the running sweep.
    /// </summary>
    public float BestScore { get; internal set; } = NoScore;

    /// <summary>
    /// +0x58 / +0x5c: the cell of the best score, (−1, −1) for none.
    /// </summary>
    public GridPos BestPos { get; internal set; } = GridPos.None;

    /// <summary>
    /// +0x60: the tribe's casern type (<c>AiTribe_FindCasernBuilding</c> S 0059f7e0: the first of the tribe's buildings with the
    /// casern flag), −1 for none.
    /// </summary>
    public int CasernType { get; internal set; } = -1;


    public ConstructionOrder Request => Order;

    /// <summary>
    /// <c>NAI::Casern::ResetPlacement</c> S 00597cf0 (from <c>MilitarySystem::Activate</c> S 00584d00): the sweep reset
    /// (<c>AiCellPair_Reset</c> S 005a7e70), the casern type looked up, no best position, the score <see cref="NoScore"/>, the
    /// switch off, active.
    /// [decision: closed — the player's activation, deactivation and load call it in the original's order (AiPlayer.Activate, Deactivate, Load)]
    /// </summary>
    internal void Activate()
    {
        Cursor.Init(player.Map.Width, player.Map.Height);
        CasernType = FindCasernType();
        BestPos = GridPos.None;
        BestScore = NoScore;
        player.CasernPlacementEnabled = false;
        Active = true;
    }

    /// <summary>
    /// <c>NAI::Casern::Deactivate</c> S 00597d30: a pending order invalidated, not active, no casern type.
    /// [decision: closed — the player's activation, deactivation and load call it in the original's order (AiPlayer.Activate, Deactivate, Load)]
    /// </summary>
    internal void Deactivate()
    {
        if (Order.IsValid) Order.Invalidate();
        Active = false;
        CasernType = -1;
    }

    /// <summary>
    /// The casern type again after a load (<c>NAI::Casern::Load</c> S 00597da0: it is not saved).
    /// [decision: closed — the player's activation, deactivation and load call it in the original's order (AiPlayer.Activate, Deactivate, Load)]
    /// </summary>
    internal void Resolve() => CasernType = FindCasernType();

    int FindCasernType()
    {
        if (player.Tribe is not { } tribe) return -1;
        foreach (var b in AiData.BuildingsOf(tribe))
            if (b.Military.Casern) return AiData.IdOf(b);
        return -1;
    }

    /// <summary>
    /// <c>NAI::Casern::UpdateBestPosition</c> S 00598110 (every 3 ticks): with a casern type, the switch on, no order pending and a
    /// tool stock of at least 10 (<c>NAI_IsCountBelow10</c> S 00582f00, <see cref="Sadk.Engine.Content.AiLimitsSection.ToolStock"/>),
    /// the sweep steps on; when it wraps and a best position was found, the casern is ordered there (by cell, priority 30,
    /// <see cref="Sadk.Engine.Content.AiOrdersSection.CasernPriority"/>) and the best is reset. Then the
    /// position under the sweep is scored (<see cref="Score"/>) and becomes the best when it beats it.
    /// </summary>
    public void Update()
    {
        if (CasernType == -1 || !player.CasernPlacementEnabled || Order.IsValid || player.Stock(player.ToolGood) < player.Limits.ToolStock) return;
        if (Cursor.Advance() && BestPos.X >= 0)
        {
            Order.SetCell(CasernType, BestPos, player.Orders.CasernPriority, player.Now);
            BestPos = GridPos.None;
            BestScore = NoScore;
        }
        float score = Score(Cursor.Pos);
        if (BestScore < score)
        {
            BestPos = Cursor.Pos;
            BestScore = score;
        }
    }

    /// <summary>
    /// <c>NAI::Casern::ScorePosition</c> S 00597ea0, in single precision: −1 without an AI cell at the position or with an own
    /// casern-list building that is no depot within 25 of the cell's centre (<c>GameQuery_MinDistanceToOwnBuildingList78</c>
    /// S 005338d0); else minus the enemy-minus-allied threat of value 0 summed over the cell's 2 × 2 low-res positions (x outer,
    /// y inner; <c>MilitarySystem::GetEnemyMinusAlliedGridValue</c> S 00585240), divided by <c>(counters[4] + 1)²</c> of the
    /// cell's territory element, halved when the cell's enemy military is farther than 48
    /// (<see cref="AiPlayer.MinDistanceToEnemyMilitary(AiCell)"/>); 25 and 48 are the profile's
    /// <see cref="Sadk.Engine.Content.AiLimitsSection.CasernSpacing"/> and <see cref="Sadk.Engine.Content.AiLimitsSection.CasernEnemyDistance"/>.
    /// </summary>
    public float Score(GridPos pos)
    {
        var limits = player.Limits;
        if (player.Cells.At(pos) is not { } cell || MinDistanceToOwnCasern(cell.Centre) < limits.CasernSpacing) return -1f;
        var corner = GridPos.LowResOf(new MapPos(pos.X << 4, pos.Y << 4));
        float sum = 0f;
        for (int dx = 0; dx < 2; dx++)
            for (int dy = 0; dy < 2; dy++)
                sum = player.Military.EnemyMinusAllied(0, new GridPos(corner.X + dx, corner.Y + dy)) + sum;
        uint n = player.TerritoryMap.At(corner).Counters[TerritoryMapElement.Caserns] + 1;
        float score = -sum / (float)(n * n);
        if (player.MinDistanceToEnemyMilitary(cell) > limits.CasernEnemyDistance) score *= 0.5f;
        return score;
    }

    // GameQuery_MinDistanceToOwnBuildingList78 S 005338d0 with skipFlag54: the hex distance (cap 1000) to the player's nearest
    // building of the village's casern list (+0x74) that is no depot (BuildingProperty+0x54)
    public int MinDistanceToOwnCasern(MapPos pos)
    {
        int best = 1000;
        foreach (var b in player.Village.CasernBuildings)
            if (b.Owner == player.GamePlayer.Index && !b.Definition.Depot && HexGrid.Distance(b.Cell, pos) is var d && d < best) best = d;
        return best;
    }

    /// <summary>
    /// Slot +4 (<c>Generic_ResetOrderAt24</c> S 0059d620): the order invalidated.
    /// </summary>
    public void OnPlaced(MapPos pos) => Order.Invalidate();

    /// <summary>
    /// <c>NAI::Casern::OnOrderFinished</c> S 00598000: an order that found no place (not "could not afford") raises
    /// <c>counters[4]</c> of the territory element at the order's cell; the order invalidated.
    /// </summary>
    public void OnOrderFinished(bool couldNotAfford)
    {
        if (!couldNotAfford) player.TerritoryMap.At(GridPos.LowResOf(new MapPos(Order.CellPos.X << 4, Order.CellPos.Y << 4))).Counters[TerritoryMapElement.Caserns]++;
        Order.Invalidate();
    }
}
