using Core.Game.AI.Expansion;
using Core.Game.Military;
using Core.Game.Village;
using Sadk.Engine.Content;

namespace Core.Game.AI.Military;

/// <summary>
/// <c>NAI::MilitaryUpgrade</c> (<c>MilitarySystem+0x1e4</c>; ai-player.md §3.10): every 37 AI ticks one of the village's territory
/// buildings, round robin, is looked at: an own one that is no depot and whose type ranks below what its site wants is
/// upgraded while the stock holds the upgrade's cost twice, and its soldier kind follows the player's choice.
/// </summary>
public sealed class MilitaryUpgrade
{
    readonly AiPlayer player;

    internal MilitaryUpgrade(AiPlayer player)
    {
        this.player = player;
        Ranking = new MilitaryBuildingRanking(player);
    }

    /// <summary>
    /// +0x08: active (set by <see cref="Activate"/>; <see cref="Update"/> does not test it).
    /// </summary>
    public bool Active { get; internal set; }

    /// <summary>
    /// +0x0c: the index into the village's territory buildings looked at next (unsigned).
    /// </summary>
    public uint NextBuildingIndex { get; internal set; }

    /// <summary>
    /// +0x10: the module's own rank → type map of the tribe's territory buildings.
    /// </summary>
    public MilitaryBuildingRanking Ranking { get; }

    /// <summary>
    /// <c>MilitaryUpgrade::Activate</c> S 005981b0: the index 0, the ranking built, active.
    /// [decision: closed — the player's activation, deactivation and load call it in the original's order (AiPlayer.Activate, Deactivate, Load)]
    /// </summary>
    internal void Activate()
    {
        NextBuildingIndex = 0;
        Ranking.Build();
        Active = true;
    }

    /// <summary>
    /// <c>MilitaryUpgrade::Deactivate</c> S 005981d0: the ranking emptied, not active.
    /// [decision: closed — the player's activation, deactivation and load call it in the original's order (AiPlayer.Activate, Deactivate, Load)]
    /// </summary>
    internal void Deactivate()
    {
        Ranking.Clear();
        Active = false;
    }

    /// <summary>
    /// <c>NAI::MilitaryUpgrade::Update</c> S 005982a0 (every 37 ticks, from <c>MilitarySystem::Update</c> S 00585380): with territory
    /// buildings in the village, the index wraps to 0 at their count and its building is looked at. One of the player's that is
    /// no depot (<c>BuildingProperty+0x54</c>): when its upgrade can start (<c>Upgrade::GetBlockReason</c> 0, S 00567190) and the
    /// rank of its type (<see cref="MilitaryBuildingRanking.FindRankOfType"/>) is below the rank its site wants
    /// (<see cref="MilitaryBuildingRanking.ComputeSiteRank"/>, aggressive, no bias), the upgrade starts if the stock holds the
    /// upgrade type's frame cost and cost twice (<c>Upgrade::Start</c> S 005671a0; the type the village answers,
    /// <see cref="VillageSystem.UpgradeTargetOf"/>); then, when the building may toggle its soldier
    /// kind (<c>Military::CanToggleSoldierKind</c> S 00560390), it toggles to the kind <see cref="ChooseSoldierKind"/> picks when
    /// that differs (<c>ToggleSoldierKind</c> S 005600d0). The index goes on by one either way.
    /// </summary>
    public void Update()
    {
        var village = player.Village;
        var buildings = village.TerritoryBuildings;
        if (buildings.Count == 0) return;
        if ((uint)buildings.Count <= NextBuildingIndex) NextBuildingIndex = 0;
        var b = buildings[(int)NextBuildingIndex];
        if (b.Owner == player.GamePlayer.Index && !b.Definition.Depot)
        {
            if (village.UpgradeBlockReason(b) == 0)
            {
                int current = Ranking.FindRankOfType(AiData.IdOf(b.Definition));
                int wanted = Ranking.ComputeSiteRank(b.Cell, true, 0);
                // the block reason 0 means the building has an upgrade target (village.upgradeTarget: the type's upgrade in the
                // base game)
                if (current < wanted && village.UpgradeTargetOf(b)?.Definition is BuildingDef target
                    && player.StockHasCost(target, 2))
                    village.StartUpgrade(b);
            }
            if (player.World.TryGetSystem<MilitarySystem>(out var military) && military.Garrisons.CanToggleSoldierKind(b)
                && player.Buildings.TryGetValue(b.Id, out var mirror))
            {
                // [deviation: crash] S 005982a0: a building the computer player does not mirror (Player::FindBuilding null) is
                // dereferenced by the choice in the original; it keeps its kind here
                if (ChooseSoldierKind(mirror) != b.SoldierKind) military.Garrisons.ToggleSoldierKind(b);
            }
        }
        NextBuildingIndex++;
    }

    /// <summary>
    /// <c>AiMilitary_ChooseSoldierKind</c> S 0059f370: over the military buildings of the building's AI cell (<c>+0x64</c>), the share
    /// of swordsmen buildings (soldier kind 0); none: swordsmen. Then, every operation in single precision (the x87 runs at 24
    /// bits): one draw of the world's generator, <c>(r % 50 + 25) / 100</c>; the stock's share of swordsmen among the soldiers
    /// of both kinds and every level of the tribe (the buildings' share when the stock holds none); the score
    /// <code><![CDATA[
    /// ratio[2] · draw + (ratio[0] · swordBowRatio + ratio[1] · stockShare)     (the profile's BattleCalcRatio, SwordBowRatio)
    /// ]]></code>
    /// Above the buildings' share plus <c>1/n</c>: swordsmen; below it less <c>1/n</c>: bowmen; between: the building's kind
    /// (<see cref="CoreGameAiSoldierKind.Original"/>; <c>ai.soldierKind</c>'s answer, <see cref="IAiSoldierKindRule"/>, while a
    /// mod layers it).
    /// </summary>
    public int ChooseSoldierKind(AiBuilding building)
    {
        // [deviation: crash] S 0059f370: the original dereferences the cell, the cell's buildings and their village buildings
        // unchecked; a building without them keeps its kind here, one without a village building is counted as bowmen
        if (building.Cell is not { } cell || building.Village is not { } own) return building.Village?.SoldierKind ?? 0;
        int count = 0, swordBuildings = 0;
        foreach (var m in cell.Military)
        {
            count++;
            if (m.Village is { SoldierKind: 0 }) swordBuildings++;
        }
        if (count == 0) return 0;
        float n = count;
        float buildingShare = swordBuildings / n;
        var profile = player.Profile ?? new AiProfileDef();
        float swordBow = profile.Battle.SwordBowRatio;
        float draw = (int)(player.World.Random.Next() % 50 + 25) / 100f;
        int total = 0, swords = 0;
        var config = player.Village.MilitaryConfig;
        if (player.GamePlayer.Tribe is { } tribe)
            for (int kind = 0; kind < 2; kind++)
                foreach (int level in SoldierTable.LevelRange(config, tribe, kind, false))
                {
                    int stocked = SoldierTable.GetSoldier(config, tribe, kind, level)?.Entry?.Id is int id ? player.Stock(id) : 0;
                    total += stocked;
                    if (kind == 0) swords += stocked;
                }
        float stockShare = total != 0 ? (float)swords / total : buildingShare;
        var ratio = profile.Battle.BattleCalcRatio;
        var query = new AiSoldierKindQuery(player.Slot, own.Cell, own.SoldierKind, count, buildingShare, stockShare, swordBow,
            ratio[1], ratio[0], ratio[2], draw);
        return player.System.SoldierKindRule is { } rule ? rule.Kind(query) : CoreGameAiSoldierKind.Original(query);
    }
}
