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
        // the first collection after the load compares every animal
        collectAllAnimals = true;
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

    /// <summary>
    /// The whole state in the order of <c>NResources::System::Store</c> S 0053e960: the init byte; the deposits in vector order,
    /// each its property id and its record (<c>Deposit::Store</c>: id, cell, reserving building, fine position, growth,
    /// removal counter, time-to-live); the animals by ascending id, each its property id and its record (<c>Animal::Store</c>:
    /// id, time stamp, home; the movement: path with its active, valid, index and new flags, registered cell, current,
    /// target and next cell, the interpolator's three floats; state, counter, hunter, stack index); the roam values and the
    /// tree set. The active list and the density grid are derived (rebuilt at load) and follow at the end, so the hash also
    /// checks their consistency.
    /// </summary>
    public override void WriteState(ChecksumWriter w) => WriteStatePiece(0, 1, w);

    /// <summary>
    /// The lockstep checks the resources in a piece per 262,144 cells of the map (docs/remake/multiplayer.md §6; a 1024 x 1024 map
    /// holds some 98,000 deposits, 8 ms to hash whole on a capped processor).
    /// </summary>
    public override int StatePieces => PiecesByMapArea(1 << 18);

    /// <summary>
    /// A share of the deposits in vector order and of the animals by ascending id (<see cref="SimSystem.PieceRange"/>), each list
    /// after its count; piece 0 with the roam values, the tree set and the active list; a share of the density grid.
    /// </summary>
    public override void WriteStatePiece(int piece, int pieces, ChecksumWriter w)
    {
        w.Bool(Initialized);
        w.Int32(deposits.Count);
        var share = PieceRange(deposits.Count, piece, pieces);
        for (int i = share.Start.Value; i < share.End.Value; i++)
        {
            var d = deposits[i];
            w.Int32(d.TypeId);
            w.Int64(d.Id.Value);
            w.Int32(d.Cell.X); w.Int32(d.Cell.Y);
            w.Int64(d.ReservingBuilding.Value);
            w.Int32(d.FinePos.X); w.Int32(d.FinePos.Y);
            w.Single(d.Growth);
            w.Int32(d.DepletedTicks);
            w.Int32(d.TtlWithoutOwner);
        }
        var values = animals.Values;
        w.Int32(values.Count);
        share = PieceRange(values.Count, piece, pieces);
        for (int i = share.Start.Value; i < share.End.Value; i++)
        {
            var a = values[i];
            w.Int32(a.TypeId);
            w.Int64(a.Id.Value);
            w.Single(a.TimeStamp);
            w.Int32(a.Home.X); w.Int32(a.Home.Y);
            w.Bool(a.PathActive);
            if (a.PathActive)
            {
                w.Int32(a.Path.Count);
                foreach (var c in a.Path) { w.Int32(c.X); w.Int32(c.Y); }
                w.Bool(a.PathValid);
                w.UInt32(a.PathIndex);
                w.Bool(a.PathNew);
            }
            w.Int32(a.Registered.X); w.Int32(a.Registered.Y);
            w.Int32(a.Cell.X); w.Int32(a.Cell.Y);
            w.Int32(a.Target.X); w.Int32(a.Target.Y);
            w.Int32(a.Next.X); w.Int32(a.Next.Y);
            w.Single(a.Interpolator.Progress);
            w.Single(a.Interpolator.CarryOver);
            w.Single(a.Interpolator.StepRate);
            w.Int32(a.State);
            w.Int32(a.Counter);
            w.Int64(a.Hunter.Value);
            w.UInt32(a.StackIndex);
        }
        if (piece == 0)
        {
            w.Int32(RoamTurn);
            w.Int32(RoamSearchesThisTick);
            w.Int32(MapTreeType);
            w.Int32(active.Count);
            foreach (var d in active) w.Int64(d.Id.Value);
        }
        w.Int32s(animalAreas.AsSpan()[PieceRange(animalAreas.Length, piece, pieces)]);
    }
}
