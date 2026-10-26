using System.Xml.Linq;
using Core.Game.Military;
using Core.Game.Statistics;
using Core.Game.Village;
using Godot;
using Core.Game.Rendering.Panels;
using Sadk.Engine.Content;
using Sadk.Engine.Registry;
using Sadk.Engine.Simulation;

namespace Core.Game.Rendering.Hud;

/// <summary>
/// The goods' curve colours of <c>iconconfig.xml &lt;GoodColors&gt;</c> (<c>IconConfig::LoadFromXml</c> S 00611320 fills the
/// map at <c>IconConfig +0x1c</c>: for every good of the properties the child named after the good's name with every space
/// made <c>_</c>, its <c>color</c> read by <c>nUi_Xml_ReadColorAttr</c> S 004c1530, <see cref="UiPlayerColours.ParseColour"/>).
/// <c>IconConfig::GetGoodColor</c> S 0060f270 answers a good without an entry white.
/// </summary>
public sealed class GoodColours
{
    readonly Dictionary<string, Color> colours = new(StringComparer.Ordinal);

    public int Count => colours.Count;

    public static GoodColours Read(XDocument? iconConfig)
    {
        var g = new GoodColours();
        foreach (var e in iconConfig?.Root?.Element("GoodColors")?.Elements() ?? Enumerable.Empty<XElement>())
            if (UiPlayerColours.ParseColour((string?)e.Attribute("color")) is { } c) g.colours.TryAdd(e.Name.LocalName, c);
        return g;
    }

    /// <summary>
    /// <c>GetGoodColor</c> S 0060f270: the good's colour, white when the file has none for it.
    /// </summary>
    public Color Of(RegistryEntry? good) => good?.Definition is GoodDef d ? Of(d.Name) : Colors.White;

    /// <summary>
    /// A good's colour by its name (every space made <c>_</c> for the lookup), white when the file has none.
    /// </summary>
    public Color Of(string goodName) => colours.TryGetValue(goodName.Replace(' ', '_'), out var c) ? c : Colors.White;
}

/// <summary>
/// The values of one good row of the inventory tab (<c>StatsGoodInfo::SetGoodData</c> S 0064c8e0): the good, the count in the
/// stores (<c>countDepots</c>) and the trend (<c>countOutside</c>).
/// </summary>
public readonly record struct StatsGoodRow(RegistryEntry Good, int Count, int Delta)
{
    /// <summary>
    /// <c>countDepots</c>: the count, red (255, 0, 0) when 0, else white.
    /// </summary>
    public (string Text, Color Colour) CountText => (Count.ToString(), Count == 0 ? new Color(1, 0, 0) : Colors.White);

    /// <summary>
    /// <c>countOutside</c>: the trend with a leading <c>+</c> when positive, red when negative, else white.
    /// </summary>
    public (string Text, Color Colour) DeltaText => ((Delta > 0 ? "+" : "") + Delta, Delta < 0 ? new Color(1, 0, 0) : Colors.White);
}

/// <summary>
/// The values of one building row of the buildings tab (<c>StatsBuilding::Refresh</c> S 00643f60): the finished and the
/// unfinished count, the row's opacity, and which bar shows what: <see cref="Bar"/> 0 the green productivity bar
/// (<c>m_progress0</c>), 1 the red health bar (<c>m_progress1</c>), −1 none; <see cref="Fill"/> its fill and <see cref="Text"/>
/// <c>m_textProducing</c>.
/// </summary>
public readonly record struct StatsBuildingRow(int Finished, int Unfinished, float Opacity, int Bar, float Fill, string Text);

/// <summary>
/// The statistics panel's rules over the simulation (hud-panels.md §3.1.4 to §3.1.6), without Godot nodes: which players and
/// goods the rows show, the rows' numbers and the inventory curves' points.
/// </summary>
public static class StatisticsRules
{
    /// <summary>
    /// The player rows (<c>playerInfo0..5</c>; ids 0..5, <c>StatisticPanel::ctor</c> S 00621d20).
    /// </summary>
    public const int PlayerRows = 6;

    /// <summary>
    /// <c>StatsPlayerInfo::Refresh</c> S 00645400 and <c>StatsGraphPlayers::RefreshGraphs</c> S 00642fe0 step 1: a player is
    /// listed when active (<c>+0x50</c>), shown in player lists (<c>Player::IsShownInPlayerLists</c> S 005be7a0) and spotted by
    /// the viewer (<c>viewer.spotted[i]</c>, Player <c>+0x98</c>; a player has spotted itself from the start).
    /// </summary>
    public static bool Shows(IPlayerView p, IPlayerView viewer, int mapType) =>
        p.Active && DiplomacyRules.IsShownInPlayerLists(p, mapType) && viewer.HasSpotted(p.Index);

    /// <summary>
    /// <c>StatsGraphInventory::RefreshGraphs</c> S 00642590 step 1: the largest history element with index 1 or more over all
    /// curves (element 0, the seed, is passed over; a history of no or one element adds nothing); <see cref="int.MinValue"/>
    /// when none.
    /// </summary>
    public static int InventoryMax(IEnumerable<IReadOnlyList<int>> histories)
    {
        int max = int.MinValue;
        foreach (var h in histories)
            for (int j = 1; j < h.Count; j++) max = Math.Max(max, h[j]);
        return max;
    }

    /// <summary>
    /// <c>StatsGraphInventory::RefreshGraphs</c> S 00642590 step 3: <c>x_j = j · (1 / (n − 1))</c>, <c>y_j = history_j · (1 / max)</c>
    /// with <paramref name="max"/> 1 when 0, element 0 included. One element gives <c>0 · (1 / 0)</c>, not a number, as x.
    /// </summary>
    public static Vector2[] InventoryPoints(IReadOnlyList<int> history, int max)
    {
        int n = history.Count;
        float xStep = 1f / (n - 1);
        float yScale = 1f / (max == 0 ? 1 : max);
        var p = new Vector2[n];
        for (int j = 0; j < n; j++) p[j] = new Vector2(j * xStep, history[j] * yScale);
        return p;
    }

    /// <summary>
    /// <c>StatsGoodList::FillFromGoodVectors</c> S 00644430 (the goods list, fill mode 0): first every good of the tribe's goods
    /// list (<c>TribeProperty +0x24</c>, script order) whose type is <c>Ware</c> (0), then every good of its jobs list
    /// (<c>+0x34</c>) whose settler type is not <c>Soldier</c> (3), until <paramref name="rows"/> are filled.
    /// </summary>
    public static List<RegistryEntry> GoodRowGoods(TribeDef tribe, int rows)
    {
        var list = new List<RegistryEntry>();
        foreach (var r in tribe.Goods)
            if (list.Count < rows && r.Entry is { Definition: GoodDef { Type: GoodType.Ware } } g) list.Add(g);
        foreach (var r in tribe.Jobs)
            if (list.Count < rows && r.Entry is { Definition: GoodDef d } g && d.SettlerType != SettlerType.Soldier) list.Add(g);
        return list;
    }

    /// <summary>
    /// <c>StatsGoodList::FillFromGoodTable</c> S 006446c0 and <c>LayoutItems</c> S 00644a50 (the soldier list, fill mode 1): for
    /// kind 0 (sword) and 1 (bow) the soldier good of every level of the tribe in ascending order
    /// (<c>SoldierLevelRange(tribe, kind, 1)</c> S 005703d0, <c>MilitaryConfig::GetSoldierId</c> S 00554090), one line per kind. A
    /// kind without levels gives an empty line (the original's do-while would read level 0 once and then run on; no shipped
    /// tribe lacks a kind).
    /// </summary>
    public static List<List<RegistryEntry?>> SoldierRowGoods(MilitaryConfigDef config, RegistryEntry tribe)
    {
        var lines = new List<List<RegistryEntry?>>();
        for (int kind = 0; kind < SoldierTable.Kinds; kind++)
            lines.Add(SoldierTable.LevelRange(config, tribe, kind, ascending: true).Select(l => SoldierTable.GetSoldier(config, tribe, kind, l)?.Entry).ToList());
        return lines;
    }

    /// <summary>
    /// A good row's numbers (<c>FillFromGoodVectors</c> / <c>FillFromGoodTable</c>): the count is the good in the list player's
    /// stock and mobile stock (<c>Player +0x34</c> + <c>+0xa0</c>, <c>NLogic::Stock::GetCount</c>); the trend is the second
    /// value of <c>GameQuery_GetPlayerGoodStockAndPending</c> S 00533c40 for the screen's local player (<see cref="GoodStockQuery"/>).
    /// Both players are the local one.
    /// </summary>
    public static StatsGoodRow GoodRow(World world, int player, RegistryEntry good)
    {
        var (amount, delta) = GoodStockQuery.Of(world, player, good);
        return new StatsGoodRow(good, amount, delta);
    }

    /// <summary>
    /// The building rows (<c>StatisticPanel::ctor</c> S 00621d20): every building of the viewing tribe's list
    /// (<c>TribeProperty +0x44</c>, tribe order) whose property has <c>constructionTime &gt; 0</c> and <c>size ≠ 0</c> (the
    /// original's second alternative, a headquarters with a construction time, is contained in the first).
    /// </summary>
    public static List<RegistryEntry> BuildingTypes(TribeDef tribe) =>
        tribe.Buildings.Select(r => r.Entry).OfType<RegistryEntry>()
            .Where(e => e.Definition is BuildingDef { Construction.ConstructionTime: > 0, Size: not 0 }).ToList();

    /// <summary>
    /// <c>bldOffset</c> + (column, line) × <c>bldSpread</c>, a new line after <c>numBldPerLine</c> rows
    /// (<c>StatisticPanel::OnXmlLoaded</c> S 006225d0).
    /// </summary>
    public static Vector2 BuildingRowPlace(int index, Vector2 offset, Vector2 spread, int perLine) =>
        perLine <= 0 ? offset : offset + new Vector2(index % perLine * spread.X, index / perLine * spread.Y);

    /// <summary>
    /// <c>StatsBuilding::Refresh</c> S 00643f60 for <paramref name="type"/> and the viewing player:
    /// <list type="bullet">
    /// <item><description>the counts <c>Player::GetBuildingCount</c> S 005bf860 (finished) and <c>GetConstructionCount</c>
    /// S 005bf880 (unfinished) of the player's count cache; opacity 0.4 (the float at S 007e77f0) when their sum is below 1, else
    /// 1;</description></item>
    /// <item><description>a type with <c>health</c> above 0: the red bar filled with the mean hit point ratio
    /// (<c>GetAverageBuildingHealth</c> S 00533e60), the text <c>trunc(mean × 100.0)%</c>;</description></item>
    /// <item><description>else, when the type has <c>productivity</c> and a planting deposit or a product in slot 0
    /// (<c>BuildingProperty::HasGoods(0)</c> S 00552f40): the green bar filled with <c>avg × 0.01</c> (the double of 0.01f,
    /// S 007d4a70) and the text <c>trunc(avg + 0.5)%</c> (S 007d4a90), <c>avg</c> from
    /// <c>GetAverageBuildingProductivity</c> S 00533160;</description></item>
    /// <item><description>else no bar and no text.</description></item>
    /// </list>
    /// </summary>
    public static StatsBuildingRow BuildingRow(World world, int player, RegistryEntry type)
    {
        var def = (BuildingDef)type.Definition!;
        var p = world.System<PlayerTable>()[player];
        var (finished, unfinished) = p.BuildingCounts.TryGetValue(type.Id, out var n) ? n : (0, 0);
        float opacity = unfinished + finished < 1 ? 0.4f : 1f;
        if (def.Health > 0)
        {
            float mean = AverageHealth(world, player, type);
            return new StatsBuildingRow(finished, unfinished, opacity, 1, mean, (int)(mean * 100.0) + "%");
        }
        if (!def.Production.Productivity || (def.Production.PlantingDeposit is null && def.Production.Product.Good is null))
            return new StatsBuildingRow(finished, unfinished, opacity, -1, 0f, "");
        float avg = AverageProductivity(world, player, type);
        return new StatsBuildingRow(finished, unfinished, opacity, 0, (float)(avg * (double)0.01f), (int)(avg + 0.5) + "%");
    }

    /// <summary>
    /// <c>GameQueryHelper::GetAverageBuildingProductivity</c> S 00533160: over the productivity table in ascending building id,
    /// every entry whose building exists, is of the type, belongs to the player and is finished adds its value (float32) and
    /// counts one; <c>(sum / count) · 100</c>, 0 when none.
    /// </summary>
    public static float AverageProductivity(World world, int player, RegistryEntry type)
    {
        if (!world.TryGetSystem<StatisticsSystem>(out var statistics) || !world.TryGetSystem<VillageSystem>(out var village)) return 0f;
        float count = 0f, sum = 0f;
        foreach (ulong id in statistics.Productivity.Buildings)
        {
            if (village.ById(new EntityId(unchecked((long)id))) is not { } b || b.Owner != player || !ReferenceEquals(b.Definition, type.Definition)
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
    public static float AverageHealth(World world, int player, RegistryEntry type)
    {
        if (!world.TryGetSystem<VillageSystem>(out var village)) return 0f;
        var def = (BuildingDef)type.Definition!;
        var ownerTribe = world.System<PlayerTable>()[player].Tribe;
        float sum = 0f, count = 0f;
        foreach (var b in village.Buildings)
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
    /// <c>NVillage::System::FindNearestBuildingOfType(player, pos, type, completedOnly, maxDist)</c> S 00557830: the player's
    /// building of the type nearest to <paramref name="from"/> closer than <c>maxDist + 1</c>, the first of equal distances in
    /// the village's order. A building row's click asks from cell (0, 0) with 9 999 999 and finished or not
    /// (<c>StatsBuilding::OnButtonClick</c> S 00643a90), so "nearest" is nearest to the map's origin.
    /// </summary>
    public static Building? NearestOfType(World world, int player, MapPos from, RegistryEntry type, int maxDist, bool completedOnly)
    {
        if (!world.TryGetSystem<VillageSystem>(out var village)) return null;
        Building? best = null;
        long bestD = (long)maxDist + 1;
        foreach (var b in village.Buildings)
        {
            if (b.Owner != player || (completedOnly && !b.Finished) || !ReferenceEquals(b.Definition, type.Definition)) continue;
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
