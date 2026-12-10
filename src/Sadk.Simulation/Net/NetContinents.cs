using Core.Game.Map;
using Sadk.Engine.Simulation;

namespace Core.Game.Net;

/// <summary>
/// <c>ai::nnet::NetContinentIds</c> (0x2c bytes, streets-transport.md §2.8): which map continents (land masses) the flags of each
/// net continent stand on, both ways, and the cell of each net continent's first collected flag. Kinds 0 and 1 share it. A new
/// flag's two fresh ids are not entered (<c>NNet::Flag::ctor</c>); a net continent enters only when a recomputation collects
/// it (<see cref="AddNetContinent"/>, called by <c>RecomputeFlagContinent</c> S 00667a30). The simulation reads it only in a
/// settler's home search (<c>BuildingList_FindNearestReachable</c> S 00557fe0, mode 1).
/// </summary>
public sealed partial class NetContinentIndex
{
    readonly SortedDictionary<int, SortedSet<EntityId>> byMapContinent = new();
    // per net continent (ascending) its map continents (a list kept ascending): sorted lists instead of the original's trees,
    // the same order, walked by index without allocating (the checksum writes the index at every net tick)
    readonly SortedList<EntityId, List<int>> byNetContinent = new();
    readonly SortedDictionary<EntityId, MapPos> cells = new();

    /// <summary>
    /// +0x04: the "in use" mark (set by <c>InitPathFinder</c> and by loads of old saves; read only by <c>Load</c>).
    /// </summary>
    public bool InUse { get; set; }

    /// <summary>
    /// <c>NetContinentIds::AddNetContinent(id, flags)</c> S 006705c0: the map continent of every collected flag's cell joins the
    /// id's set (and the id that continent's set); the first flag's cell is stored as the id's cell.
    /// </summary>
    public void AddNetContinent(EntityId id, IReadOnlyList<Flag> flags, MapSystem map)
    {
        if (!byNetContinent.TryGetValue(id, out var set)) byNetContinent[id] = set = new List<int>();
        foreach (var f in flags)
        {
            int continent = map.InMap(f.Cell) ? map.ContinentAt(f.Cell) : -1;
            AddSorted(set, continent);
            if (!byMapContinent.TryGetValue(continent, out var ids)) byMapContinent[continent] = ids = new SortedSet<EntityId>();
            ids.Add(id);
        }
        if (flags.Count > 0) cells[id] = flags[0].Cell;
    }

    /// <summary>
    /// <c>NetContinentIds::RemoveNetContinent(id)</c> S 006706e0: the id erased entirely when present (its set, its entry in every
    /// map continent's set, its cell); nothing otherwise.
    /// </summary>
    public void RemoveNetContinent(EntityId id)
    {
        if (!byNetContinent.TryGetValue(id, out var set)) return;
        byNetContinent.Remove(id);
        foreach (var continent in set)
            if (byMapContinent.TryGetValue(continent, out var ids))
            {
                ids.Remove(id);
                if (ids.Count == 0) byMapContinent.Remove(continent);
            }
        cells.Remove(id);
    }

    /// <summary>
    /// <c>NNet::System::ContinentIdsContain</c> S 00664f40: the net continent stands on the map continent.
    /// </summary>
    public bool Contains(int mapContinent, EntityId netContinent) =>
        byMapContinent.TryGetValue(mapContinent, out var ids) && ids.Contains(netContinent);

    /// <summary>
    /// The cell stored for a net continent, or none.
    /// </summary>
    public MapPos CellOf(EntityId netContinent) => cells.GetValueOrDefault(netContinent, MapPos.None);

    // a set kept as an ascending list: the value inserted at its place unless it is there
    static void AddSorted(List<int> set, int value)
    {
        int i = set.BinarySearch(value);
        if (i < 0) set.Insert(~i, value);
    }
}
