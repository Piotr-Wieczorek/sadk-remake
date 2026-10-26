using Core.Game.Map;
using Core.Game.Military;
using Core.Game.Settlers;
using Core.Game.Village;
using Sadk.Engine.Content;
using Sadk.Engine.Registry;
using Sadk.Engine.Simulation;

namespace Core.Game.Statistics;

// The samplers of the statistics' phases (ai::game::GameQueryHelper, read 2026-10-16; players-victory.md §3.11): each answers
// one value per player slot. An owner index outside 0..7 is passed over where the original would write outside its array.
public sealed partial class StatisticsSystem
{
    /// <summary>
    /// The military strength factor: the double at S 007e7ad8, <c>00 00 00 a0 99 99 e9 3f</c>, which is 0.8 as a float widened
    /// to double.
    /// </summary>
    public static double StrengthFactor => (double)0.8f;

    /// <summary>
    /// The weight of a soldier of a level in the strength (S 005335b0): <c>trunc((level + 1) × 0.8)</c> in double, raised to 1
    /// when below 2. Levels 0..4 weigh 1, 1, 2, 3, 4; an unknown level (−1) weighs 1.
    /// </summary>
    public static int StrengthWeight(int level)
    {
        int w = (int)((level + 1) * StrengthFactor);
        return w < 2 ? 1 : w;
    }

    /// <summary>
    /// <c>GameQueryHelper::ComputeTerritoryShare</c> S 00532fc0: the territory owner grid and the cell continent grid walked
    /// together in cell order; a cell counts for its owner when it has an owner, a continent and that continent's water byte
    /// (<c>+8</c>, the grid bit 0x4 of the flood fill's seed, S 00678d70) is 0. The percent is <c>cells × 100 / total</c> in
    /// integer division, where <c>total</c> is the continent system's land cell count (<c>+0x38</c>, the cell counts of the land
    /// continents, S 00678010); all 0 when it is 0. So water cells and cells in no continent count on neither side. The
    /// continent grid holds the record's index, as the original reads it.
    /// </summary>
    public int[] ComputeTerritoryShare(int[] cells)
    {
        Array.Clear(cells);
        var percent = new int[PlayerTable.SlotCount];
        if (!World.TryGetSystem<MapSystem>(out var map)) return percent;
        var continents = map.Continents;
        for (int y = 0; y < map.Height; y++)
            for (int x = 0; x < map.Width; x++)
            {
                var c = new MapPos(x, y);
                int owner = map.TerritoryAt(c);
                if (owner < 0 || owner >= cells.Length) continue;
                int record = map.ContinentAt(c);
                if (record < 0 || record >= continents.Count || continents[record].IsWater) continue;
                cells[owner]++;
            }
        int total = unchecked((int)map.LandCellCount);
        if (total != 0)
            for (int i = 0; i < percent.Length; i++) percent[i] = cells[i] * 100 / total;
        return percent;
    }

    /// <summary>
    /// <c>GameQueryHelper::CountBuildingsPerPlayer</c> S 00532f60: every building of the village's vector counts for its owner,
    /// construction sites included.
    /// </summary>
    public int[] CountBuildingsPerPlayer()
    {
        var counts = new int[PlayerTable.SlotCount];
        if (World.TryGetSystem<VillageSystem>(out var village))
            foreach (var b in village.Buildings)
                if (PlayerTable.IsSlot(b.Owner)) counts[b.Owner]++;
        return counts;
    }

    /// <summary>
    /// <c>GameQueryHelper::SumStoredGoodsPerPlayer</c> S 005334d0: the counts of every entry of the <b>output</b> stock of every
    /// building in the depot list, summed per owner.
    /// </summary>
    public int[] SumStoredGoodsPerPlayer()
    {
        var sums = new int[PlayerTable.SlotCount];
        if (World.TryGetSystem<VillageSystem>(out var village))
            foreach (var b in village.DepotBuildings)
                if (PlayerTable.IsSlot(b.Owner))
                    foreach (var (_, n) in b.OutputStock.Entries) sums[b.Owner] += n;
        return sums;
    }

    /// <summary>
    /// <c>GameQueryHelper::CountUnitsAndStockedKind1GoodsPerPlayer</c> S 00534110: the settlers of four lists per owner (soldiers
    /// +0x34, workers +0x04, constructors +0x14, specialists +0x44; carriers and NPCs not), plus for every active player the
    /// count in its building stock cache (<c>Player+0x34</c>, <see cref="Player.Stock"/>) of every good of the tribe's job list
    /// (<c>tp_addJob</c>) whose type is <c>Settler</c> (1).
    /// </summary>
    public int[] CountPopulationPerPlayer()
    {
        var counts = new int[PlayerTable.SlotCount];
        if (World.TryGetSystem<SettlerSystem>(out var settlers))
            foreach (var type in new[] { SettlerType.Soldier, SettlerType.Worker, SettlerType.Constructor, SettlerType.Specialist })
                foreach (var s in settlers.Of(type))
                    if (PlayerTable.IsSlot(s.Owner)) counts[s.Owner]++;
        var table = World.System<PlayerTable>();
        for (int i = 0; i < PlayerTable.SlotCount; i++)
        {
            var p = table[i];
            if (!p.Active || p.TribeDef is not { } tribe) continue;
            foreach (var r in tribe.Jobs)
                if (r.Entry is { Definition: GoodDef { Type: GoodType.Settler } } job)
                    counts[i] += p.Stock.CountOf(job.Id);
        }
        return counts;
    }

    /// <summary>
    /// <c>GameQueryHelper::ComputeMilitaryStrengthPerPlayer</c> S 005335b0: every soldier of the soldier list adds
    /// <see cref="StrengthWeight"/> of its level (<c>MilitaryConfig::FindSoldierLevel</c> with its owner's tribe) to its owner;
    /// then every active player adds, for both kinds and every level of its tribe (<c>SoldierLevelRange</c>, descending), the
    /// count of that soldier good in its building stock cache (<see cref="Player.Stock"/>) times the level's weight.
    /// [deviation: crash] S 005335b0: the original's level loop runs once even for a kind without levels (level −1, read
    /// unchecked); here such a kind adds nothing.
    /// </summary>
    public int[] ComputeMilitaryStrengthPerPlayer()
    {
        var sums = new int[PlayerTable.SlotCount];
        var config = MilitaryConfigOf(World);
        var table = World.System<PlayerTable>();
        if (World.TryGetSystem<SettlerSystem>(out var settlers))
            foreach (var s in settlers.Of(SettlerType.Soldier))
            {
                if (!PlayerTable.IsSlot(s.Owner)) continue;
                var tribe = table[s.Owner].Tribe;
                int level = tribe is null ? -1 : SoldierTable.FindSoldierLevel(config, tribe, s.Profession);
                sums[s.Owner] += StrengthWeight(level);
            }
        for (int i = 0; i < PlayerTable.SlotCount; i++)
        {
            var p = table[i];
            if (!p.Active || p.Tribe is not { } tribe) continue;
            for (int kind = 0; kind < SoldierTable.Kinds; kind++)
                foreach (int level in SoldierTable.LevelRange(config, tribe, kind, false))
                    if (SoldierTable.GetSoldier(config, tribe, kind, level)?.Entry?.Id is int id)
                        sums[i] += p.Stock.CountOf(id) * StrengthWeight(level);
        }
        return sums;
    }

    /// <summary>
    /// <c>GameQueryHelper::ComputeAvgProductivityPerPlayer</c> S 005332e0: over the productivity table in ascending id, for
    /// every entry whose building exists, <c>trunc(productivity × 100.0)</c> (the float widened to double, the double at
    /// S 007d8ff0) is added to the owner's sum and the owner's count goes up; each sum is then divided by its count (integer
    /// division; 0 without entries).
    /// </summary>
    public int[] ComputeAverageProductivityPerPlayer()
    {
        var sums = new int[PlayerTable.SlotCount];
        var counts = new int[PlayerTable.SlotCount];
        var village = World.TryGetSystem<VillageSystem>(out var v) ? v : null;
        foreach (ulong id in Productivity.Buildings)
        {
            if (village?.ById(new EntityId(unchecked((long)id))) is not { } b || !PlayerTable.IsSlot(b.Owner)) continue;
            Productivity.TryGet(id, out float p);
            sums[b.Owner] += (int)(p * 100.0);
            counts[b.Owner]++;
        }
        for (int i = 0; i < sums.Length; i++)
            if (counts[i] != 0) sums[i] /= counts[i];
        return sums;
    }

    static MilitaryConfigDef MilitaryConfigOf(World world) =>
        world.TryGetSystem<VillageSystem>(out var village) ? village.MilitaryConfig
        : world.Registry is { } r && r.TryGet(BaseKinds.Config, BaseKinds.MilitaryConfigKey, out var e) && e.Definition is MilitaryConfigDef c ? c
        : new MilitaryConfigDef();
}
