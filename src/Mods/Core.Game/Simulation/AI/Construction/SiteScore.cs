using Sadk.Engine.Content;
using Sadk.Engine.Simulation;

namespace Core.Game.AI;

/// <summary>
/// <c>ai::game::GameQueryHelper::ScoreSite(player, type, pos)</c> S 00534830 (ai-player.md §3.6; the body read 2026-10-16): the
/// quality of a site for a building type. Its callers are the AI's site search and its demolition rule. The helper terms
/// follow the doc's one reading of each helper [inferred where marked].
/// </summary>
public static class SiteScore
{
    /// <summary>
    /// The steps of §3.6 in their order (1 to 11).
    /// </summary>
    public static float Score(ComputerPlayerSystem ai, int player, int type, MapPos pos)
    {
        var data = ai.Data;
        var bp = data.Building(type);
        if (bp is null) return 0f;
        var map = ai.Map;
        float score = 1.0f;
        bool hunting = bp.Production.WorkingMode == BuildingWorkingMode.Hunting;
        if (!AiData.HasProduct(bp, 0) || hunting)
        {
            int planted = AiData.PlantedGood(bp);
            if (planted != -1) score = SupplierProximity(ai, player, planted, pos);
        }
        else
        {
            var g = data.Good(AiData.Product(bp, 0).Good);
            if (g is not null && g.EnableDeposits && bp.Size != 8) score = CountDepositsInRange(ai, pos, g, bp.Production.WorkingRadius);
            else if (g is not null && !g.EnableFields)
            {
                if (g.Costs.Count > 0)
                {
                    score = 0f;
                    foreach (int input in AiData.InputsOf(g)) score = SupplierProximity(ai, player, input, pos) + score;
                }
            }
            else if (g is not null) score = SumMapResourceInRange(ai, pos, g, bp.Production.WorkingRadius);
        }
        bool notMine = bp.Size != 8;
        bool planter = bp.Production.WorkingMode == BuildingWorkingMode.Farming;
        bool territory = bp.Military.TerritoryBuilding;
        if (hunting) score = HuntingGrounds(ai, player, pos, bp);
        if (planter) score = PlantableRing(ai, pos, bp) + score;
        if (territory) score = TerritoryGain(ai, player, pos, bp.Military.TerritoryRange);
        if (bp.Depot) score = SpacingFromOwnDepots(ai, player, pos);
        if (bp.Military.Casern) score = EnemyMilitaryDistance(ai, player, pos);
        if (notMine)
        {
            int maxDist = 4 - (planter ? 1 : 0);
            var farm = FirstFarmType(ai, player);
            var near = farm is null ? null : NearestOwnBuildingOfType(ai, player, pos, farm, maxDist);
            if (near is not null && near.Cell != pos)
            {
                if (!territory) score = HexGrid.Distance(near.Cell, pos) > maxDist / 2 ? score * 0.2f : 0f;
                else score *= 0.5f;
            }
        }
        if (!territory && notMine)
        {
            var c = HexGrid.Step(HexGrid.Step(pos, 1), 4, 3);
            int side = 0, step = 0;
            do
            {
                if (map.InMap(c) && map.HasBits(c, GridBits.Border))
                {
                    score *= 0.4f;
                    break;
                }
                c = HexGrid.Step(c, side);
                if (++step > 2)
                {
                    side++;
                    step = 0;
                }
            }
            while (side < 6);
        }
        if (map.InMap(pos))
        {
            uint f = map.ConstructionFlagsAt(pos, player);
            int size = bp.Size;
            if (((f & 2) != 0 && (size & 1) != 0) || ((f & 4) != 0 && (size & 1) != 0) || ((f & 4) != 0 && (size & 2) != 0)) score *= 0.5f;
        }
        var n = HexGrid.Step(pos, 4);
        for (int dir = 0; dir < 6; dir++)
        {
            if (map.InMap(n) && map.HasBits(n, GridBits.ShipGround)) score *= 0.4f;
            n = HexGrid.Step(n, dir);
        }
        return score;
    }

    /// <summary>
    /// <c>ScoreSupplierProximity</c> S 00532640: the nearest own building of the type that produces the good (search radius
    /// 1000): <c>max(1, 15 − distance)</c>, 0.1 when there is none. Without a producing type the nearest own finished depot
    /// (any distance, a reachable continent) takes its place [inferred: the continent test is left out here].
    /// </summary>
    public static float SupplierProximity(ComputerPlayerSystem ai, int player, int good, MapPos pos)
    {
        var producer = ai.ProducerOf(good);
        Building? nearest = null;
        int best = int.MaxValue;
        foreach (var b in ai.Village.Buildings)
        {
            if (b.Owner != player) continue;
            bool match = producer is not null ? ReferenceEquals(b.Definition, producer) : b.Definition.Depot && b.Finished;
            if (!match) continue;
            int d = HexGrid.Distance(b.Cell, pos);
            if (producer is not null && d > 1000) continue;
            if (d < best)
            {
                best = d;
                nearest = b;
            }
        }
        if (nearest is null) return 0.1f;
        return Math.Max(1, 15 - best);
    }

    /// <summary>
    /// <c>Resources_CountDepositsInRange</c> S 00540940: the deposits of the good's mining good within the working radius
    /// [inferred: the original fills an area of that radius; here the hex disc].
    /// </summary>
    public static float CountDepositsInRange(ComputerPlayerSystem ai, MapPos pos, GoodDef good, int radius)
    {
        if (!ai.World.TryGetSystem<ResourceSystem>(out var res)) return 0f;
        int target = AiData.IdOf(good.MiningGood) is var m && m != -1 ? m : AiData.IdOf(good);
        int n = 0;
        foreach (var c in HexGrid.Spiral(pos, radius))
            if (res.DepositAt(c)?.Definition is { } d && AiData.IdOf(d.Good) is var g && (g == target || g == AiData.IdOf(good))) n++;
        return n;
    }

    /// <summary>
    /// <c>Resources_SumMapResourceAmountInRange</c> S 005409f0: the map resource amounts of the good's mining good within the
    /// working radius, 1000 counting as 7 [inferred: the hex disc instead of the original's area].
    /// </summary>
    public static float SumMapResourceInRange(ComputerPlayerSystem ai, MapPos pos, GoodDef good, int radius)
    {
        var map = ai.Map;
        int target = AiData.IdOf(good.MiningGood) is var m && m != -1 ? m : AiData.IdOf(good);
        int sum = 0;
        foreach (var c in HexGrid.Spiral(pos, radius))
        {
            if (!map.InMap(c)) continue;
            var r = map.ResourceAt(c);
            if (r.Type != target) continue;
            sum += r.Amount == 1000 ? 7 : r.Amount;
        }
        return sum;
    }

    /// <summary>
    /// <c>ScoreHuntingGrounds</c> S 00532540: <c>R − distance</c> to the nearest huntable animal within <c>R</c> [inferred: the
    /// spawn-point term of the doc is not built].
    /// </summary>
    public static float HuntingGrounds(ComputerPlayerSystem ai, int player, MapPos pos, BuildingDef bp)
    {
        int r = bp.Production.WorkingRadius;
        if (!ai.World.TryGetSystem<ResourceSystem>(out var res)) return 0f;
        int best = int.MaxValue;
        foreach (var a in res.Animals)
        {
            int d = HexGrid.Distance(a.Cell, pos);
            if (d <= r && d < best) best = d;
        }
        return best == int.MaxValue ? 0f : r - best;
    }

    /// <summary>
    /// <c>ScorePlantableRing</c> S 005326e0: the cells of the hex ring at distance 2 where the planting deposit can be placed
    /// or that hold a deposit of the same good.
    /// </summary>
    public static float PlantableRing(ComputerPlayerSystem ai, MapPos pos, BuildingDef bp)
    {
        if (bp.Production.PlantingDeposit?.Entry?.Definition is not DepositDef dep || !ai.World.TryGetSystem<ResourceSystem>(out var res)) return 0f;
        int good = AiData.IdOf(dep.Good), n = 0;
        foreach (var c in HexGrid.Ring(pos, 2))
        {
            if (!ai.Map.InMap(c)) continue;
            if (res.CanPlaceDepositAt(c, dep) || (res.DepositAt(c)?.Definition is { } d && AiData.IdOf(d.Good) == good)) n++;
        }
        return n;
    }

    /// <summary>
    /// <c>ScoreTerritoryGain</c> S 005345d0: 0 with an own territory building closer than 5; else the cells of the discs
    /// 0..range on the site's continent not owned by the player plus the distance to the nearest own territory building (100
    /// without one); 0 when no cell is gained and that distance is below 6.
    /// </summary>
    public static float TerritoryGain(ComputerPlayerSystem ai, int player, MapPos pos, int range)
    {
        var map = ai.Map;
        int nearest = 100;
        foreach (var b in ai.Village.TerritoryBuildings)
            if (b.Owner == player) nearest = Math.Min(nearest, HexGrid.Distance(b.Cell, pos));
        if (nearest < 5) return 0f;
        int continent = map.InMap(pos) ? map.ContinentAt(pos) : -1, gain = 0;
        foreach (var c in HexGrid.Spiral(pos, range))
            if (map.InMap(c) && map.ContinentAt(c) == continent && map.TerritoryAt(c) != player) gain++;
        if (gain == 0 && nearest < 6) return 0f;
        return gain + nearest;
    }

    /// <summary>
    /// <c>ScoreSpacingFromOwnStockBuildings</c> S 00533760: 0 with an own depot-type building within 10, else 1.
    /// </summary>
    public static float SpacingFromOwnDepots(ComputerPlayerSystem ai, int player, MapPos pos) =>
        ai.Village.DepotBuildings.Any(b => b.Owner == player && HexGrid.Distance(b.Cell, pos) <= 10) ? 0f : 1f;

    /// <summary>
    /// <c>ScoreEnemyMilitaryDistance</c> S 00534230: 0 with an own casern-list building that is not a depot within 10, else
    /// the distance to the nearest enemy territory building (1000 without one).
    /// </summary>
    public static float EnemyMilitaryDistance(ComputerPlayerSystem ai, int player, MapPos pos)
    {
        if (ai.Village.CasernBuildings.Any(b => b.Owner == player && !b.Definition.Depot && HexGrid.Distance(b.Cell, pos) <= 10)) return 0f;
        return ai.MinDistanceToEnemyMilitary(pos, player);
    }

    /// <summary>
    /// <c>Player_FindBuildingTypeOfKind2</c> S 00533ab0: the first building type of the tribe with working mode 2.
    /// </summary>
    static BuildingDef? FirstFarmType(ComputerPlayerSystem ai, int player) =>
        ai.Players[player].TribeDef is { } t ? AiData.BuildingsOf(t).FirstOrDefault(b => b.Production.WorkingMode == BuildingWorkingMode.Farming) : null;

    /// <summary>
    /// <c>NVillage::System::FindNearestBuildingOfType(player, pos, type, false, maxDist)</c>: the nearest own building of the
    /// type within the distance (the first of equal distances in the village's order).
    /// </summary>
    static Building? NearestOwnBuildingOfType(ComputerPlayerSystem ai, int player, MapPos pos, BuildingDef type, int maxDist)
    {
        Building? best = null;
        int bestD = int.MaxValue;
        foreach (var b in ai.Village.Buildings)
        {
            if (b.Owner != player || !ReferenceEquals(b.Definition, type)) continue;
            int d = HexGrid.Distance(b.Cell, pos);
            if (d <= maxDist && d < bestD)
            {
                bestD = d;
                best = b;
            }
        }
        return best;
    }
}
