using Sadk.Engine.Content;
using Sadk.Engine.Simulation;

namespace Core.Game;

/// <summary>
/// The goods distribution (<c>NPlayer::GoodArrangement</c>, players-victory.md §2.6).
/// </summary>
public sealed partial class GoodArrangement
{
    readonly List<ArrangementGroup> groups = new();

    public bool Initialized { get; private set; }
    public IReadOnlyList<ArrangementGroup> Groups => groups;

    /// <summary>
    /// <c>InitFromTribe</c> S 005c1370 (read 2026-10-16): for every building type of the tribe in <c>tp_addBuilding</c> order
    /// whose default weight (<c>bp_setArrangementValue</c>) is at least 0 and whose product slot 0 is set, each good of that
    /// product's input list records the building type under the good's group id, once; every group id with more than one
    /// building type becomes a group, in ascending group id order (a <c>std::map</c> keyed by the id), its entries in
    /// recording order, each with the type's default weight, at least 0.001 (<c>ArrangementBase::AddEntry</c> S 005c38a0),
    /// accumulator 0, not used. A player without a tribe gets none.
    /// </summary>
    public void InitFromTribe(TribeDef? tribe)
    {
        groups.Clear();
        Initialized = true;
        if (tribe is null) return;
        var byGroup = new SortedDictionary<int, List<(int Type, float Weight)>>();
        foreach (var r in tribe.Buildings)
        {
            if (r.Entry?.Definition is not BuildingDef b) continue;
            float weight = b.Production.ArrangementValue;
            if (!(weight >= 0.0f) || b.Production.Product.Good?.Entry?.Definition is not GoodDef product) continue;
            int type = r.Entry.Id;
            foreach (var input in b.Production.Inputs())
            {
                if (input.Good?.Entry?.Definition is not GoodDef good) continue;
                int group = GroupIdOf(good);
                if (!byGroup.TryGetValue(group, out var list)) byGroup[group] = list = new();
                if (!list.Exists(e => e.Type == type)) list.Add((type, weight));
            }
        }
        foreach (var (id, list) in byGroup)
        {
            if (list.Count < 2) continue;
            var g = new ArrangementGroup { GroupId = id };
            foreach (var (type, weight) in list) g.AddEntry(type, weight);
            groups.Add(g);
        }
    }

    public void Reset()
    {
        groups.Clear();
        Initialized = false;
    }

    /// <summary>
    /// The distribution group a good is listed under (<c>GoodProperty+0x78</c>, <c>gp_setArrangementGoodId</c>; the good's own
    /// id unless the data names another, properties-data.md).
    /// </summary>
    public static int GroupIdOf(GoodDef good) => good.ArrangementGood?.Entry?.Id ?? good.ArrangementGood?.OriginalId ?? -1;

    /// <summary>
    /// <c>NPlayer::GoodArrangement::FindGroupForGood</c> S 005c10f0: the first group whose id is the good's group
    /// (<see cref="GroupIdOf"/>); null when there is none.
    /// </summary>
    public ArrangementGroup? FindGroupForGood(GoodDef good)
    {
        int id = GroupIdOf(good);
        foreach (var group in groups)
            if (group.GroupId == id) return group;
        return null;
    }
}
