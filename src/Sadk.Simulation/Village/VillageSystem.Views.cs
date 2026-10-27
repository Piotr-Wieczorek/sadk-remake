using Core.Game.Settlers;
using Core.Game.Statistics;
using Core.Game.Transport;
using Core.Game.Village.Orders;
using Sadk.Engine.Content;
using Sadk.Engine.Registry;
using Sadk.Engine.Simulation;

namespace Core.Game.Village;

/// <remarks>
/// <para>
/// The village's read-only views for the interface (sim-boundary.md §4, §6.1): the goods balance of the goods bar and the
/// statistics lists, and the building queries of the statistics panel's buildings tab. They read the village, the player table,
/// the transport, the settlers and the statistics, change nothing and draw no random number.
/// </para>
/// </remarks>
public sealed partial class VillageSystem : IPlayerStockView, IPlayerBuildingsView
{
    /// <summary>
    /// <c>GameQuery_GetPlayerGoodStockAndPending(player, good)</c> S 00533c40 (hud-panels.md §3.2.2):
    /// <list type="bullet">
    /// <item><description><c>amount</c>: the good in the player's stock and in its mobile stock (<c>Player +0xa0</c>, <c>+0x34</c>);</description></item>
    /// <item><description><c>delta</c>, starting at 0: for the tribe's tool good (<c>TribeProperty +0xbc</c>) −1 per open settler order of the
    /// player whose settler good costs that good (<c>OrderSystem</c> list, <c>GoodAmountList_HasPositiveAmount</c>); −1 per need of
    /// the player for the good whose target is no building or a building that is not a depot (the transport's need list, the
    /// target property's <c>+0x54</c>, the depot flag; [known] S 00533c40, disassembly 00533d7b-00533da2: the building reference
    /// invalid (a ship need), or <c>BuildingProperty +0x54</c> == 0, written only by <c>bp_setDepot</c> S 0054d320); +1 per building of the player whose product
    /// slot 0 is the good and whose first worker is in a work cycle (<c>Worker::IsInWorkCycle</c> S 0065c7d0, the worker's
    /// virtual slot +0x28, ai-player.md).</description></item>
    /// </list>
    /// </summary>
    public GoodBalance StockAndPending(int player, RegistryEntry good)
    {
        if (!World.TryGetSystem<PlayerTable>(out var players) || !PlayerTable.IsSlot(player)) return default;
        var p = players[player];
        int id = good.Id;
        int amount = p.Stock.CountOf(id) + p.MobileStock.CountOf(id);
        int delta = 0;
        if (p.TribeDef?.WorkerToolGood?.Entry == good)
            foreach (var o in Orders)
                if (OwnerOf(o) == player && o.Good.Definition is GoodDef settler
                    && settler.Costs.Any(c => c.Good?.Entry == good && c.Amount > 0))
                    delta--;
        if (World.TryGetSystem<TransportSystem>(out var transport))
            foreach (var n in transport.Needs)
            {
                int owner = n.Building?.Owner ?? (World.TryGet<IEntityView>(n.Ship, out var ship) ? ship.Owner : -1);
                if (owner == player && n.Good == good && (n.Building is null || !n.Building.Definition.Depot)) delta--;
            }
        if (World.TryGetSystem<SettlerSystem>(out var settlers))
            foreach (var b in Buildings)
                if (b.Owner == player && b.Definition.Production.Product.Good?.Entry == good && b.WorkerCount > 0
                    && b.WorkerSlots.Count > 0 && settlers.ById(b.WorkerSlots[0]) is { IsInWorkCycle: true })
                    delta++;
        return new GoodBalance(amount, delta);
    }

    // an order's player: its building's, else its flag's, street's or ship's owner (Need::GetOwner, the order's vtbl +4)
    int OwnerOf(SettlerOrder o)
    {
        if (o.Building is { } b) return b.Owner;
        foreach (var target in new[] { o.Flag, o.Street, o.Ship })
            if (target.IsValid && World.TryGet<IEntityView>(target, out var v)) return v.Owner;
        return -1;
    }

    /// <summary>
    /// <c>Player::GetBuildingCount</c> S 005bf860 and <c>GetConstructionCount</c> S 005bf880: the player's count cache
    /// (<see cref="Player.BuildingCounts"/>, refreshed by the player table) for the type.
    /// </summary>
    public (int Finished, int Unfinished) CountOf(int player, RegistryEntry type) =>
        PlayerTable.IsSlot(player) && World.TryGetSystem<PlayerTable>(out var players)
        && players[player].BuildingCounts.TryGetValue(type.Id, out var n) ? n : (0, 0);

    /// <summary>
    /// <c>GameQueryHelper::GetAverageBuildingProductivity</c> S 00533160 (read 2026-10-27): over the productivity table in
    /// ascending building id, every entry whose building exists, is of the type, belongs to the player and is finished adds its
    /// value and counts one, both float32 stored after every add; <c>(sum / count) · 100.0</c> (<c>FDIVR; FMUL double</c>
    /// S 007d8ff0; <c>FSTP float</c>), one float32 rounding of each step at the x87's 24-bit precision
    /// (<see cref="Logic.X87Single"/>); 0 when none. Its two callers, <c>logic.pl_getBuildingProductivity</c> S 005ad3a0
    /// (<see cref="MapScript.LogicLibrary.GetBuildingProductivity"/>, truncated) and the statistics panel (S 00643f60), read the
    /// same float.
    /// </summary>
    public float AverageProductivity(int player, RegistryEntry type)
    {
        if (!World.TryGetSystem<StatisticsSystem>(out var statistics)) return 0f;
        float count = 0f, sum = 0f;
        foreach (ulong id in statistics.Productivity.Buildings)
        {
            if (ById(new EntityId(unchecked((long)id))) is not { } b || b.Owner != player || !ReferenceEquals(b.Definition, type.Definition)
                || !b.Finished) continue;
            statistics.Productivity.TryGet(id, out float value);
            count += 1f;
            sum += value;
        }
        return count != 0f ? (float)(sum / count * 100.0) : 0f;
    }

    /// <summary>
    /// <c>GameQueryHelper::GetAverageBuildingHealth</c> S 00533e60: over the village's buildings in order, every building of the
    /// player whose type is the type, or whose type is a territory building of the same <c>size</c> while the building's tribe
    /// (<c>+0x34</c>) differs from its owner's (a captured building), adds <c>Hitpoints::GetRatio</c> S 0055b850 and counts one
    /// (float32); the mean, 0 when none.
    /// </summary>
    public float AverageHealth(int player, RegistryEntry type)
    {
        if (type.Definition is not BuildingDef def || !PlayerTable.IsSlot(player) || !World.TryGetSystem<PlayerTable>(out var players)) return 0f;
        var ownerTribe = players[player].Tribe;
        float sum = 0f, count = 0f;
        foreach (var b in Buildings)
        {
            if (b.Owner != player) continue;
            bool same = ReferenceEquals(b.Definition, def)
                || (b.Definition.Military.TerritoryBuilding && !ReferenceEquals(b.Tribe, ownerTribe) && b.Definition.Size == def.Size);
            if (!same) continue;
            sum += b.HitpointRatio;
            count += 1f;
        }
        return count > 0f ? sum / count : sum;
    }

    /// <summary>
    /// <c>NVillage::System::FindNearestBuildingOfType(player, pos, type, completedOnly, maxDist)</c> S 00557830 as a view: the id of
    /// <see cref="NearestBuildingOfType"/>, none for a type that is no building type.
    /// </summary>
    public EntityId NearestOfType(int player, MapPos from, RegistryEntry type, int maxDist, bool completedOnly) =>
        type.Definition is BuildingDef def ? NearestBuildingOfType(player, from, def, maxDist, completedOnly)?.Id ?? EntityId.None
        : EntityId.None;

    /// <summary>
    /// <c>NVillage::System::FindNearestBuildingOfType(player, pos, type, completedOnly, maxDist)</c> S 00557830: over the village's
    /// buildings in vector order, the player's building of the type (finished only with <paramref name="completedOnly"/>) whose
    /// hex distance to <paramref name="from"/> is below the best so far, which starts at <c>maxDist + 1</c> (int, a signed
    /// compare): the nearest within <paramref name="maxDist"/>, the first of equal distances; null for none. The computer
    /// players' site scores (<c>ScoreSite</c> S 00534830, <c>ScoreSupplierProximity</c> S 00532640) and the statistics panel
    /// (S 00643a90) call it.
    /// </summary>
    public Building? NearestBuildingOfType(int player, MapPos from, BuildingDef type, int maxDist, bool completedOnly)
    {
        Building? best = null;
        int bestD = maxDist + 1;
        foreach (var b in Buildings)
        {
            if (b.Owner != player || (completedOnly && !b.Finished) || !ReferenceEquals(b.Definition, type)) continue;
            int d = HexGrid.Distance(b.Cell, from);
            if (d < bestD)
            {
                bestD = d;
                best = b;
            }
        }
        return best;
    }
}
