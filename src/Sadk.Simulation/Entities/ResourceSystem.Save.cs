using Sadk.Engine.Simulation;
using Sadk.Formats.Map;

namespace Core.Game.Entities;

/// <summary>
/// The resource system's part of a save: the <c>resources</c> section of the map part (<see cref="ExportMap"/>), read back by the
/// map loader, and an extension section of the remake's own (<see cref="ISaveSection"/>).
/// </summary>
[SaveSection(SavePart.Extension)]
public sealed partial class ResourceSystem : IMapPartSource, ISaveSection
{
    /// <summary>
    /// The map part's sections this system writes.
    /// </summary>
    public IReadOnlyList<string> MapSections => new[] { MapPartSections.Resources };

    /// <summary>
    /// <c>NResources::System::Store</c> S 0053e960 (v6; map-resources.md §7): the deposits in vector order, the animals in id
    /// order, <c>roamTurn</c>, <c>roamSearchesThisTick</c>, <c>mapTreeType</c>. An animal's registered cell is written as the
    /// "Navy Movement" v1 record carries it.
    /// </summary>
    public void ExportMap(S2mMap m)
    {
        m.ResourcesVersion = 6;
        m.Deposits.Clear();
        foreach (var d in deposits)
            m.Deposits.Add(new Sadk.Formats.Map.Deposit
            {
                PropertyId = d.TypeId, Id = MapPartValues.Id(d.Id), Cell = MapPartValues.Cell(d.Cell),
                ReservingBuilding = MapPartValues.Id(d.ReservingBuilding), FinePos = MapPartValues.Cell(d.FinePos), Growth = d.Growth,
                DepletedTicks = d.DepletedTicks, TtlWithoutOwner = d.TtlWithoutOwner,
            });
        m.Animals.Clear();
        foreach (var a in animals.Values)
        {
            var s = new Sadk.Formats.Map.Animal
            {
                PropertyId = a.TypeId, Id = MapPartValues.Id(a.Id), TimeStamp = a.TimeStamp, Home = MapPartValues.Cell(a.Home),
                CurrentCell = MapPartValues.Cell(a.Cell), TargetCell = MapPartValues.Cell(a.Target), NextCell = MapPartValues.Cell(a.Next),
                RegisteredCell = MapPartValues.Cell(a.Registered), PathActive = a.PathActive, PathValid = a.PathValid,
                PathIndex = a.PathIndex, PathNew = a.PathNew, InterpolatorProgress = a.Interpolator.Progress,
                InterpolatorA = a.Interpolator.CarryOver, InterpolatorB = a.Interpolator.StepRate, State = a.State,
                Counter = a.Counter, Hunter = MapPartValues.Id(a.Hunter), StackIndex = a.StackIndex,
            };
            s.Path.AddRange(a.Path.Select(MapPartValues.Cell));
            m.Animals.Add(s);
        }
        m.RoamTurn = RoamTurn;
        m.RoamSearchesThisTick = RoamSearchesThisTick;
        m.MapTreeType = MapTreeType;
    }

    /// <summary>
    /// The remake's extension: the order of the active deposits (the deposits the tick updates). The original does not save
    /// the list; its load rebuilds it in deposit-vector order from the test "depleted, growing or with a lifetime"
    /// (map-resources.md §7, S 00540fd0), while the running game appends a deposit when it becomes active, so after a harvest
    /// the two orders differ and with them the order of the updates and removals. Keeping the order makes a loaded game
    /// continue exactly as the uninterrupted one; a save without this section (one of the original's) gets the original's
    /// rebuilt order. Then the animals' time stamps by id (<see cref="AfterPostLoad"/>).
    /// </summary>
    public void Save(SaveWriter w)
    {
        w.Section("Remake ActiveDeposits", 0);
        w.Count(active.Count);
        foreach (var d in active) w.Unique(d.Id);
        w.Section("Remake AnimalTimeStamps", 0);
        w.Count(animals.Count);
        foreach (var a in animals.Values)
        {
            w.Unique(a.Id);
            w.Single(a.TimeStamp);
        }
    }

    readonly Dictionary<EntityId, float> loadedTimeStamps = new();

    /// <summary>
    /// Restores the order of the active deposits over the one the map loader rebuilt.
    /// </summary>
    public void Load(SaveReader r, SaveLoad load)
    {
        r.Section("Remake ActiveDeposits", 0);
        int n = r.Count(20);
        var order = new List<Deposit>(n);
        for (int i = 0; i < n; i++)
        {
            var id = r.Unique();
            if (depositById.TryGetValue(id, out var d)) order.Add(d);
            else load.Warn($"the active deposit {id} is not in the map part");
        }
        active.Clear();
        active.AddRange(order);
        r.Section("Remake AnimalTimeStamps", 0);
        loadedTimeStamps.Clear();
        for (int n2 = r.Count(24); n2 > 0; n2--)
        {
            var id = r.Unique();
            loadedTimeStamps[id] = r.Single();
        }
    }

    /// <summary>
    /// The animals' time stamps as saved, over the clamp of the post-load (<c>Animal::PostLoad</c> S 00541bf0 clamps a stamp to
    /// at most <c>tick / 10</c>, map-resources.md §7). An animal's stamp runs up to one step ahead of the tick while it walks
    /// (<c>timeStamp += 0.1 / speed</c>), so the original's clamp moves its next step and with it the random draws of the roam:
    /// a loaded game of the original does not continue as the uninterrupted one there. The remake keeps the stamp for its own
    /// saves (deviation); a save without this section (one of the original's) keeps the original's clamp.
    /// </summary>
    public void AfterPostLoad(SaveLoad load)
    {
        foreach (var (id, stamp) in loadedTimeStamps)
            if (animals.TryGetValue(id, out var a)) a.TimeStamp = stamp;
        loadedTimeStamps.Clear();
    }
}
