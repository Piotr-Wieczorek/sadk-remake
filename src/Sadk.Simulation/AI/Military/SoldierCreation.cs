using Core.Game.Military;
using Core.Game.Military.Barracks;
using Core.Game.Net;
using Core.Game.Village;
using Sadk.Engine.Content;

namespace Core.Game.AI.Military;

/// <summary>
/// <c>NAI::SoldierCreation</c> (ai-player.md §3.10): which of the computer player's caserns trains soldiers.
/// </summary>
public sealed class SoldierCreation
{
    /// <summary>
    /// The stock every soldier input must reach (<c>Player::IsGoodStockBelowMargin</c> S 005824d0: <c>margin + 0x28</c>).
    /// </summary>
    public const int StockFloor = 40;

    readonly AiPlayer player;

    internal SoldierCreation(AiPlayer player) => this.player = player;

    /// <summary>
    /// +0x08: active (set by the activation, cleared by the deactivation; the update does not test it).
    /// </summary>
    public bool Active { get; internal set; }

    internal void Activate() => Active = true;

    internal void Deactivate() => Active = false;

    /// <summary>
    /// <c>NAI::SoldierCreation::Update</c> S 00599860 (every 409 ticks): over the cells on the player's start continent, in order,
    /// their casern-list buildings (<c>Cell+0x13c</c>) in order: each finished one gets both training slots switched off (where
    /// on) and its promotion switched to whether its output stock holds a soldier that can rise
    /// (<c>SoldierUpgrade::HasUpgradableSoldier</c> S 00569940), then is scored (<see cref="Score"/>); the first with the highest
    /// score above <c>−FLT_MAX</c> (strictly) gets each slot back on where <see cref="ShouldEnableSlot"/> says so.
    /// </summary>
    internal void Update()
    {
        var village = player.Village;
        float best = -float.MaxValue;
        Building? chosen = null;
        foreach (var cell in player.Cells.All)
        {
            if (cell.ContinentId != player.StartContinentId) continue;
            foreach (var ai in cell.Caserns)
            {
                // [deviation: crash] S 00599860: the original resolves the village building and its training unchecked
                if (ai.Village is not { Finished: true, Training: { } training } v) continue;
                for (int slot = 0; slot < 2; slot++)
                    if (training.Slots[slot].Enabled) village.SetTrainingSlot(v, slot, false);
                bool upgradable = SoldierUpgrade.HasUpgradableSoldier(village.MilitaryConfig, player.GamePlayer.Tribe, v.OutputStock,
                    village.JobLocksOf(v));
                if (training.Upgrade.Enabled != upgradable) village.SetTrainingUpgrade(v, upgradable);
                float score = Score(v);
                if (best < score)
                {
                    best = score;
                    chosen = v;
                }
            }
        }
        if (chosen is not { Training: { } t }) return;
        for (int slot = 0; slot < 2; slot++)
        {
            bool enable = ShouldEnableSlot(chosen, slot);
            if (t.Slots[slot].Enabled != enable) village.SetTrainingSlot(chosen, slot, enable);
        }
    }

    /// <summary>
    /// <c>NAI::SoldierCreation::ScoreBuilding</c> S 00599540, in single precision: twice the distance to the nearest enemy
    /// military building (<c>MinDistanceToEnemyMilitaryBuilding</c> S 005337e0), less the summed path cost from the building's
    /// flag to each cell's supplier: the first building of the cell's default list (<c>Cell+0x50</c>) whose slot-0 product the
    /// level-0 soldiers of both kinds take (a positive amount in their recipes); a supplier on another street network
    /// (<c>Flag+0x40[0]</c>) or none adds nothing. The sum starts at <c>FLT_MAX</c>, which the first connected cost replaces.
    /// </summary>
    public float Score(Building building)
    {
        float baseScore = player.System.MinDistanceToEnemyMilitary(building.Cell, building.Owner) * 2;
        var config = player.Village.MilitaryConfig;
        var soldierInputs = new List<GoodAmount>();
        if (player.GamePlayer.Tribe is { } tribe)
            for (int kind = 0; kind < 2; kind++)
                if (SoldierTable.GetSoldier(config, tribe, kind, 0)?.Entry?.Definition is GoodDef soldier) soldierInputs.AddRange(soldier.Costs);
        var net = player.World.System<StreetNetSystem>();
        var from = net.FlagById(building.EntranceFlag);
        float sum = float.MaxValue;
        foreach (var cell in player.Cells.All)
        {
            Building? supplier = null;
            foreach (var ai in cell.Default)
                if (ai.Village is { } v && AiData.HasProduct(v.Definition, 0)
                    && Takes(soldierInputs, AiData.Product(v.Definition, 0).Good))
                {
                    supplier = v;
                    break;
                }
            // [deviation: crash] S 00599540: a building without a flag faults in the original; it adds nothing here
            if (supplier is null || from is null || net.FlagById(supplier.EntranceFlag) is not { } to
                || from.NetContinent(0) != to.NetContinent(0)) continue;
            int cost = net.GetFlagPathCost(from, to, 0);
            sum = sum != float.MaxValue ? sum + cost : cost;
        }
        return baseScore - sum;
    }

    // GoodAmountList_HasPositiveAmount over the two recipes appended (GoodAmountList_AddList): a positive amount of the good
    static bool Takes(List<GoodAmount> inputs, int good)
    {
        int amount = 0;
        foreach (var c in inputs)
            if (AiData.IdOf(c.Good) == good) amount += c.Amount;
        return amount > 0;
    }

    /// <summary>
    /// <c>NAI::SoldierCreation::ShouldEnableSlot</c> S 00599780: a slot stays off when an input of the tribe's construction good
    /// (<c>TribeProperty+0xb4</c>'s recipe, in order) that the slot's soldier costs (a positive amount) is short:
    /// <see cref="AiPlayer.IsGoodStockBelowMargin"/> with the margin 0 for a slot that is on and 20 for one that is off (the
    /// update has just switched every slot off, so 20).
    /// </summary>
    public bool ShouldEnableSlot(Building building, int slot)
    {
        if (building.Training is not { } t) return false;
        var trainingSlot = t.Slots[slot];
        int margin = trainingSlot.Enabled ? 0 : 20;
        if (player.Tribe?.ConstructionGood?.Entry?.Definition is not GoodDef construction) return true;
        foreach (var input in construction.Costs)
        {
            int good = AiData.IdOf(input.Good);
            if (Takes(trainingSlot.Costs.ToList(), good) && player.IsGoodStockBelowMargin(good, margin)) return false;
        }
        return true;
    }
}
