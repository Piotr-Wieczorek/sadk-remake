using Sadk.Engine;
using Sadk.Engine.Content;
using Sadk.Engine.Registry;
using Sadk.Formats.Map;

namespace Core.MapEditor.Import;

/// <summary>
/// What <c>NLogic::MapInfo::Load</c> S 0052bd40 does after it read a map info of an older version (map-format.md §4.2), which
/// the reader (<c>S2mReader</c>, Godot- and registry-free) leaves to whoever holds the registry: a map info of version 13 or
/// before gets its starting goods from the tribes (<c>ResetInitialGoodsFromTribes</c> S 0052b550,
/// <see cref="NewMaps.ResetInitialGoodsFromTribes"/>), one of 12 or before its sacrifices (<c>ResetSacrificesFromTribes</c>
/// S 0052bb40, <see cref="NewMaps.ResetSacrificesFromTribes"/>), one of 14 or before has its starting goods made the tribes'
/// own (<see cref="NormalizeInitialGoods"/>). A version-15 map info is left as it is.
/// </summary>
[ModApi(Since = "0.3")]
public static class MapInfoUpgrades
{
    /// <summary>
    /// The upgrades of a map info read with <paramref name="version"/> (<see cref="MapInfo.Version"/>), in the original's order.
    /// </summary>
    public static void Apply(MapInfo info, int version, Registry registry)
    {
        if (version <= 13) NewMaps.ResetInitialGoodsFromTribes(info, registry);
        if (version <= 12) NewMaps.ResetSacrificesFromTribes(info, registry);
        if (version <= 14) NormalizeInitialGoods(info, registry);
    }

    /// <summary>
    /// <c>NLogic::MapInfo::NormalizeInitialGoodsForTribes</c> S 0052a670 (read 2026-12-13): for each tribe of the starting goods, in
    /// the order of the tribes' ids, each good of a copy of its list that is neither one of the tribe's goods nor one of its jobs
    /// (<see cref="TribeDef.Goods"/>, <see cref="TribeDef.Jobs"/>) is taken off the list (<c>GoodAmountList_RemoveAmount</c>
    /// S 005525b0: its amount taken from the good's first entry, the entry dropped at 0 and the last entry put in its place); when
    /// the good stands for a mining good (<see cref="GoodDef.MiningGood"/>) and one of the tribe's goods stands for the same
    /// (<c>GoodIdList_FindGoodByMiningGood</c> S 00552d20: the first in the tribe's list), that good gets the amount first
    /// (<c>GoodAmountList_AddAmount</c> S 00552aa0: added to its entry, or a new entry at the end).
    /// <para>
    /// [deviation: crash] S 0052a670: the original takes the tribe's and the good's properties without a test and reads through a
    /// null for an id the property scripts never made; the remake leaves the list of an unknown tribe as it is and drops an
    /// unknown good as one the tribe does not use.
    /// </para>
    /// </summary>
    public static void NormalizeInitialGoods(MapInfo info, Registry registry)
    {
        foreach (var tribeId in info.InitialGoods.Keys.Order().ToList())
        {
            if (!registry.TryGetById(BaseKinds.Tribe, tribeId, out var tribeEntry) || tribeEntry.Definition is not TribeDef tribe) continue;
            var list = info.InitialGoods[tribeId];
            var uses = tribe.Goods.Concat(tribe.Jobs).Where(g => g.Entry is not null).Select(g => g.Entry!.Id).ToHashSet();
            foreach (var (good, amount) in list.ToList())
            {
                if (uses.Contains(good)) continue;
                if (registry.TryGetById(BaseKinds.Good, good, out var goodEntry) && goodEntry.Definition is GoodDef { MiningGood.Entry: { } mining }
                    && FindByMiningGood(tribe, mining.Id) is { } replacement)
                    AddAmount(list, replacement, amount);
                RemoveAmount(list, good, amount);
            }
        }
    }

    // GoodIdList_FindGoodByMiningGood S 00552d20: the first of the tribe's goods that stands for the mining good, or none
    static int? FindByMiningGood(TribeDef tribe, int mining)
    {
        foreach (var g in tribe.Goods)
            if (g.Entry?.Definition is GoodDef { MiningGood.Entry: { } m } && m.Id == mining) return g.Entry.Id;
        return null;
    }

    // GoodAmountList_AddAmount S 00552aa0
    static void AddAmount(List<(int Good, int Amount)> list, int good, int amount)
    {
        int at = list.FindIndex(e => e.Good != -1 && e.Good == good);
        if (at >= 0) list[at] = (good, list[at].Amount + amount);
        else list.Add((good, amount));
    }

    // GoodAmountList_RemoveAmount S 005525b0: the first entry of the good loses the amount; at exactly 0 the last entry takes its place
    static void RemoveAmount(List<(int Good, int Amount)> list, int good, int amount)
    {
        int at = list.FindIndex(e => e.Good != -1 && e.Good == good);
        if (at < 0) return;
        int left = list[at].Amount - amount;
        if (left != 0)
        {
            list[at] = (good, left);
            return;
        }
        list[at] = list[^1];
        list.RemoveAt(list.Count - 1);
    }
}
