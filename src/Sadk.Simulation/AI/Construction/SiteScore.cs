using Core.Game.AI.Economy;
using Core.Game.Entities;
using Core.Game.Map;
using Core.Game.Map.Kernels;
using Core.Game.Settlers;
using Core.Game.Village;
using Sadk.Engine.Content;
using Sadk.Engine.Simulation;

namespace Core.Game.AI.Construction;

/// <summary>
/// <c>ai::game::GameQueryHelper::ScoreSite(player, type, pos)</c> S 00534830 (ai-player.md §3.6; the body read 2026-10-16): the
/// quality of a site for a building type. Its callers are the AI's site search and its demolition rule. [known] S 00534830
/// and its helpers S 00532640, S 00532540, S 0052cae0, S 00539060, S 005326e0, S 005345d0, S 00533760, S 00534230,
/// S 00540940 / S 00542890 / S 00542900, S 005409f0 / S 00542870 / S 00542d00, S 00557830, S 00557fe0. [deviation: crash] S 00534830:
/// the <c>InMap</c> guard before the construction flags and the null checks on the good and the planting deposit are the
/// remake's (the original indexes unguarded); they matter only for out-of-map positions or broken data.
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
        bool notMine = !data.HasRole(bp, AiRoleNames.Mine);
        if (!AiData.HasProduct(bp, 0) || hunting)
        {
            int planted = AiData.PlantedGood(bp);
            if (planted != -1) score = SupplierProximity(ai, player, planted, pos);
        }
        else
        {
            var g = data.Good(AiData.Product(bp, 0).Good);
            if (g is not null && g.EnableDeposits && notMine) score = CountDepositsInRange(ai, pos, g, bp.Production.WorkingRadius);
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
        bool planter = bp.Production.WorkingMode == BuildingWorkingMode.Farming;
        bool territory = bp.Military.TerritoryBuilding;
        if (hunting) score = HuntingGrounds(ai, player, pos, bp);
        if (planter) score = PlantableRing(ai, pos, bp) + score;
        if (territory) score = TerritoryGain(ai, player, pos, bp.Military.TerritoryRange);
        if (bp.Depot) score = SpacingFromOwnDepots(ai, player, pos);
        if (bp.Military.Casern) score = EnemyMilitaryDistance(ai, player, pos);
        if (notMine)
        {
            int maxDist = LimitsOf(ai, player).FarmSpacing - (planter ? 1 : 0);
            var farm = FirstFarmType(ai, player);
            var near = farm is null ? null : ai.Village.NearestBuildingOfType(player, pos, farm, maxDist, false);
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
    /// <c>ScoreSupplierProximity</c> S 00532640 (read 2026-10-16): the nearest own building (any construction state) of the type
    /// that produces the good (<c>PropertiesDb::FindBuildingProducingGood</c> S 00546070, the first of the building map;
    /// <c>FindNearestBuildingOfType(..., false, 1000)</c> S 00557830: distance at most 1000, the first of equal distances in the
    /// village's order); without a producing type the nearest finished own depot whose continent is reachable from the site's
    /// (<c>FindNearestReachable_ListDef54_AnyDist</c> S 005586d0, mode 1, any distance). <c>max(1, 15 − distance)</c> (15 the profile's
    /// <see cref="AiLimitsSection.SupplierDistance"/>), 0.1 when
    /// there is none.
    /// </summary>
    public static float SupplierProximity(ComputerPlayerSystem ai, int player, int good, MapPos pos)
    {
        var producer = ai.ProducerOf(good);
        MapPos? at = null;
        if (producer is null)
        {
            var home = ai.Village.FindNearest(player, pos, HomeList.Depot, -2, HomeSearch.ByDistance);
            if (home.Id.IsValid) at = home.Anchor;
        }
        else if (ai.Village.NearestBuildingOfType(player, pos, producer, 1000, false) is { } b) at = b.Cell;
        if (at is not { } cell) return 0.1f;
        float v = LimitsOf(ai, player).SupplierDistance - HexGrid.Distance(cell, pos);
        return 1.0f <= v ? v : 1.0f;
    }

    /// <summary>
    /// <c>Resources_CountDepositsInRange</c> S 00540940 with <c>ResourceTypeCountSearch</c> (<c>CanExpand</c> S 00542890,
    /// <c>Visit</c> S 00542900): a flood fill from the site over cells within the radius that hold a deposit or are walkable,
    /// counting the deposits of the good's mining good (<c>GoodProperty</c> +0xbc) that are not depleted.
    /// </summary>
    public static float CountDepositsInRange(ComputerPlayerSystem ai, MapPos pos, GoodDef good, int radius)
    {
        if (!ai.World.TryGetSystem<ResourceSystem>(out var res) || !ai.Map.InMap(pos)) return 0f;
        var search = new DepositCountSearch(ai.Map, res, pos, AiData.IdOf(good.MiningGood), radius);
        ai.DepositFill.Run(MapGrid.Of(pos), search);
        return search.Count;
    }

    /// <summary>
    /// <c>Resources_SumMapResourceAmountInRange</c> S 005409f0 with <c>MapResourceAmountSumSearch</c> (<c>CanExpand</c>
    /// S 00542870: within the radius; <c>Visit</c> S 00542d00): the map resource amounts of the good's mining good over the hex
    /// disc, 1000 counting as 7 (the fill reaches exactly the disc, so the sum is taken over it).
    /// </summary>
    public static float SumMapResourceInRange(ComputerPlayerSystem ai, MapPos pos, GoodDef good, int radius)
    {
        var map = ai.Map;
        int target = AiData.IdOf(good.MiningGood);
        int sum = 0;
        foreach (var c in HexGrid.SpiralWalk(pos, radius))
        {
            if (!map.InMap(c)) continue;
            var r = map.ResourceAt(c);
            if (r.Type != target) continue;
            sum += r.Amount == 1000 ? 7 : r.Amount;
        }
        return sum;
    }

    /// <summary>
    /// <c>ScoreHuntingGrounds</c> S 00532540 (read 2026-10-16): with <c>R</c> the working radius, <c>R − distance</c> to the
    /// nearest huntable animal within <c>R</c> (<c>Resources_FindNearestHuntableAnimal</c> S 005407a0) plus <c>R − distance</c> to
    /// the first animal spawn point within <c>R</c> that can give the slot-0 product
    /// (<c>LogicSpawnSystem::FindAnimalSpawnInRange</c> S 0052cae0, <c>SpawnAnimal::CanProvideGood</c> S 00539060: one of its
    /// animal types has the good among its stack goods of any tribe).
    /// </summary>
    public static float HuntingGrounds(ComputerPlayerSystem ai, int player, MapPos pos, BuildingDef bp)
    {
        int r = bp.Production.WorkingRadius;
        float score = 0f;
        if (ai.World.TryGetSystem<ResourceSystem>(out var res)
            && res.FindNearestHuntableAnimal(player, ai.Players[player].Tribe, pos, r) is { } animal)
            score = r - HexGrid.Distance(animal.Cell, pos) + 0.0f;
        int product = AiData.Product(bp, 0).Good;
        if (ai.World.TryGetSystem<SpawnPointSystem>(out var spawns))
            foreach (var s in spawns.Spawns)
            {
                if (s.Definition is not { Type: SpawnType.Animal } d || HexGrid.Distance(s.Cell, pos) > r) continue;
                if (!SpawnGives(d, product)) continue;
                score = r - HexGrid.Distance(s.Cell, pos) + score;
                break;
            }
        return score;
    }

    /// <summary>
    /// <c>ScorePlantableRing</c> S 005326e0 (read 2026-10-16): the 12 cells of the ring at distance 2 (from 2 steps in direction 4,
    /// 2 steps in each of the directions 0..5); a cell counts when the planting deposit fits with clearance
    /// (<c>CanPlaceDepositWithClearance</c> S 0052ef40) or holds a deposit planting the same good.
    /// </summary>
    // whether one of the spawn's animals stacks the good among its goods
    public static bool SpawnGives(SpawnPointTypeDef spawn, int good)
    {
        foreach (var u in spawn.UniqueIds)
        {
            if (u.Entry?.Definition is not AnimalDef a) continue;
            foreach (var kv in a.StackGoods)
                foreach (var g in kv.Value)
                    if (AiData.IdOf(g) == good) return true;
        }
        return false;
    }

    public static float PlantableRing(ComputerPlayerSystem ai, MapPos pos, BuildingDef bp)
    {
        if (bp.Production.PlantingDeposit?.Entry?.Definition is not DepositDef dep || !ai.World.TryGetSystem<ResourceSystem>(out var res)) return 0f;
        int good = AiData.IdOf(dep.Good);
        float n = 0f;
        var c = HexGrid.Step(pos, 4, 2);
        for (int dir = 0; dir < 6; dir++)
            for (int step = 0; step < 2; step++)
            {
                if (ai.Map.InMap(c) && (res.CanPlaceDepositWithClearance(c, dep) || (res.DepositAt(c)?.Definition is { } d && AiData.IdOf(d.Good) == good)))
                    n += 1.0f;
                c = HexGrid.Step(c, dir);
            }
        return n;
    }

    /// <summary>
    /// <c>ScoreTerritoryGain</c> S 005345d0 (read 2026-10-16): 0 when an own building of the village's territory-building list
    /// (+0x3c) is closer than 5 (<see cref="AiLimitsSection.TerritorySpacing"/>); else, with <c>d</c> the distance to the nearest of them (100 without one), the cells of the
    /// rings 0..range on the site's continent not owned by the player, plus <c>d</c>; 0 when no cell is gained and <c>d</c> is below
    /// 6 (<see cref="AiLimitsSection.TerritoryNoGainDistance"/>).
    /// </summary>
    public static float TerritoryGain(ComputerPlayerSystem ai, int player, MapPos pos, int range)
    {
        var map = ai.Map;
        var limits = LimitsOf(ai, player);
        int nearest = 100;
        foreach (var b in ai.Village.TerritoryBuildings)
        {
            if (b.Owner != player) continue;
            int d = HexGrid.Distance(b.Cell, pos);
            if (d < limits.TerritorySpacing) return 0f;
            if (d < nearest) nearest = d;
        }
        int continent = map.InMap(pos) ? map.ContinentAt(pos) : -1, gain = 0;
        foreach (var c in HexGrid.SpiralWalk(pos, range))
            if (map.InMap(c) && map.ContinentAt(c) == continent && map.TerritoryAt(c) != player) gain++;
        if (gain == 0 && nearest < limits.TerritoryNoGainDistance) return 0f;
        return gain + nearest;
    }

    /// <summary>
    /// <c>ScoreSpacingFromOwnStockBuildings</c> S 00533760: 0 with an own building of the depot list (+0x20) closer than 11
    /// (<see cref="AiLimitsSection.DepotSiteSpacing"/>), else 1.
    /// </summary>
    public static float SpacingFromOwnDepots(ComputerPlayerSystem ai, int player, MapPos pos)
    {
        var depots = ai.Village.DepotBuildings;
        int spacing = LimitsOf(ai, player).DepotSiteSpacing;
        for (int i = 0; i < depots.Count; i++)
            if (depots[i].Owner == player && HexGrid.Distance(depots[i].Cell, pos) < spacing) return 0f;
        return 1f;
    }

    /// <summary>
    /// <c>ScoreEnemyMilitaryDistance</c> S 00534230: 0 with an own building of the casern list (+0x74) whose type is no depot
    /// closer than 11 (<see cref="AiLimitsSection.CasernSiteSpacing"/>); else <c>MinDistanceToEnemyMilitaryBuilding(pos, player, 1, 1)</c> S 005337e0.
    /// </summary>
    public static float EnemyMilitaryDistance(ComputerPlayerSystem ai, int player, MapPos pos)
    {
        var caserns = ai.Village.CasernBuildings;
        int spacing = LimitsOf(ai, player).CasernSiteSpacing;
        for (int i = 0; i < caserns.Count; i++)
        {
            var b = caserns[i];
            if (b.Owner == player && !b.Definition.Depot && HexGrid.Distance(b.Cell, pos) < spacing) return 0f;
        }
        return ai.MinDistanceToEnemyMilitary(pos, player);
    }

    /// <summary>
    /// The limits of the player's profile (<see cref="AiPlayer.Limits"/>), the defaults for a player the system does not run.
    /// </summary>
    static AiLimitsSection LimitsOf(ComputerPlayerSystem ai, int player) => ai.Of(player)?.Limits ?? DefaultLimits;

    static readonly AiLimitsSection DefaultLimits = new();

    /// <summary>
    /// <c>Player_FindBuildingTypeOfKind2</c> S 00533ab0: the first building type of the tribe with working mode 2.
    /// </summary>
    public static BuildingDef? FirstFarmType(ComputerPlayerSystem ai, int player) =>
        ai.Players[player].TribeDef is { } t ? ai.TribeData(t).FirstFarm : null;
}

/// <summary>
/// <c>ai::game::ResourceTypeCountSearch</c> (<c>CanExpand</c> S 00542890, <c>Visit</c> S 00542900): the start cell always; else
/// a cell holding a deposit or walkable, within the radius of the centre. Each entered cell's deposit counts when its good is
/// the wanted one and it is not depleted; the search never stops early.
/// </summary>
sealed class DepositCountSearch(MapSystem map, ResourceSystem resources, MapPos centre, int good, int radius) : IFloodFillPredicate
{
    public int Count { get; private set; }

    public bool CanExpand(GridCell from, GridCell to)
    {
        if (from == to) return true;
        var c = MapGrid.Of(to);
        if (!map.ObjectAt(c, EntityKind.Deposit).IsValid && !map.Grid.IsWalkable(to)) return false;
        return HexGrid.Distance(c, centre) <= radius;
    }

    public bool Visit(GridCell c)
    {
        if (resources.DepositAt(MapGrid.Of(c)) is { } d && d.Definition is { } def && AiData.IdOf(def.Good) == good && d.DepletedTicks == 0) Count++;
        return false;
    }
}
