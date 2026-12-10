using Sadk.Engine.Simulation;

namespace Core.Game.Net;

public sealed partial class NetContinentIndex
{
    /// <summary>
    /// <c>NetContinentIds::Store</c> S 0066d8e0 (streets-transport.md §7): the tag <c>Net StreetNetContinentIds</c> v0, the
    /// "in use" bool, the u32 count, then per net continent in ascending id order its <c>Unique</c>, the u32 count and the
    /// map continents (i32, ascending) of its set, and its cell. The map from map continents to net continents is not
    /// written: the load derives it.
    /// </summary>
    public void Save(SaveWriter w)
    {
        w.Section("Net StreetNetContinentIds", 0);
        w.Bool(InUse);
        w.Count(byNetContinent.Count);
        for (int i = 0; i < byNetContinent.Count; i++)
        {
            var id = byNetContinent.GetKeyAtIndex(i);
            var set = byNetContinent.GetValueAtIndex(i);
            w.Unique(id);
            w.Count(set.Count);
            foreach (int c in set) w.Int32(c);
            w.Cell(CellOf(id));
        }
    }

    /// <summary>
    /// <c>NetContinentIds::Load</c> S 006707f0: the index emptied, then all three maps rebuilt from the records.
    /// </summary>
    public void LoadFrom(SaveReader r)
    {
        r.Section("Net StreetNetContinentIds", 0);
        InUse = r.Bool();
        byMapContinent.Clear();
        byNetContinent.Clear();
        cells.Clear();
        int n = r.Count(44);
        for (int i = 0; i < n; i++)
        {
            var id = r.Unique();
            if (!byNetContinent.TryGetValue(id, out var set)) byNetContinent[id] = set = new List<int>();
            int k = r.Count(4);
            for (int j = 0; j < k; j++)
            {
                int continent = r.Int32();
                AddSorted(set, continent);
                if (!byMapContinent.TryGetValue(continent, out var ids)) byMapContinent[continent] = ids = new SortedSet<EntityId>();
                ids.Add(id);
            }
            var cell = r.Cell();
            if (cell != MapPos.None) cells[id] = cell;
        }
    }

    public void WriteState(ChecksumWriter w)
    {
        w.Bool(InUse);
        w.Int32(byNetContinent.Count);
        for (int i = 0; i < byNetContinent.Count; i++)
        {
            var id = byNetContinent.GetKeyAtIndex(i);
            var set = byNetContinent.GetValueAtIndex(i);
            w.Int64(id.Value);
            w.Int32(set.Count);
            foreach (var c in set) w.Int32(c);
            var cell = CellOf(id);
            w.Int32(cell.X);
            w.Int32(cell.Y);
        }
    }
}
