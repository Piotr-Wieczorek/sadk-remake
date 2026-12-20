using Sadk.Engine;
using Sadk.Engine.Simulation;

namespace Core.Game.Entities;

/// <remarks>
/// <para>
/// What the presentation draws of the animals and the deposits (docs/remake/sim-boundary.md §4.4, §6.2): the animals' motion
/// samples and the deposits' growth and removal (<see cref="DepositGrowthChanged"/>), handed out where they changed.
/// </para>
/// </remarks>
public sealed partial class ResourceSystem : IMotionSource, IRenderInputSource
{
    // the deposits watched for leaving their announced course (Deposit.Watched), in the order they came onto the active list,
    // and the tick of the last announcement: the presentation's bookkeeping, neither saved nor hashed
    readonly List<Deposit> watched = new();
    int announcedTick = int.MinValue;

    // the animals marked since the last collection (their sample's sources written: the step's start and end, the next cell, the
    // heading, the state), in the order they were marked, and those whose step runs; the collection's number; whether the next
    // collection compares every animal (a built or loaded world): the presentation's bookkeeping, neither saved nor hashed
    readonly List<Animal> markedAnimals = new();
    readonly List<Animal> walkingAnimals = new();
    int animalCollections;
    bool collectAllAnimals = true;

    /// <summary>
    /// Marks an animal for the next motion collection: a source of its sample was written. Only bookkeeping.
    /// </summary>
    internal void MarkMotion(Animal a)
    {
        if (a.MotionMarked) return;
        a.MotionMarked = true;
        markedAnimals.Add(a);
    }

    /// <summary>
    /// The animals' motion samples (sim-boundary.md §6.2): an animal whose step runs gives its sample (<see cref="Animal.Motion"/>)
    /// every tick, one that stands only when it changed. Compared are the animals marked since the last collection and those whose
    /// step runs (after a world's build or load every animal, by ascending id); with <see cref="World.CheckRenderInputMarks"/>
    /// every other animal too, and one whose sample changed throws.
    /// </summary>
    public void CollectMotion(List<MotionSample> into)
    {
        int n = ++animalCollections;
        if (collectAllAnimals)
        {
            collectAllAnimals = false;
            foreach (var a in animals.Values) Collect(a, n, into);
        }
        for (int i = 0; i < markedAnimals.Count; i++)
        {
            var a = markedAnimals[i];
            a.MotionMarked = false;
            if (a.CollectedIn != n && animals.TryGetValue(a.Id, out var held) && held == a) Collect(a, n, into);
        }
        markedAnimals.Clear();
        int kept = 0;
        for (int i = 0; i < walkingAnimals.Count; i++)
        {
            var a = walkingAnimals[i];
            if (!animals.TryGetValue(a.Id, out var held) || held != a) a.MotionWatched = false;
            else if (a.CollectedIn != n) Collect(a, n, into);
            if (a.MotionWatched) walkingAnimals[kept++] = a;
        }
        walkingAnimals.RemoveRange(kept, walkingAnimals.Count - kept);
        if (!World.CheckRenderInputMarks) return;
        foreach (var a in animals.Values)
        {
            if (a.CollectedIn == n) continue;
            var sample = a.Motion;
            if (sample.Moving || a.LastSample != sample)
                throw new InvalidOperationException($"after tick {World.Tick}: {a} has the sample {sample}, handed out {a.LastSample}, unmarked");
        }
    }

    // one animal of a collection: its sample when it walks or changed, and whether it is compared after the next tick
    void Collect(Animal a, int n, List<MotionSample> into)
    {
        a.CollectedIn = n;
        var sample = a.Motion;
        if (sample.Moving || a.LastSample != sample)
        {
            a.LastSample = sample;
            into.Add(sample);
        }
        if (sample.Moving && !a.MotionWatched) walkingAnimals.Add(a);
        a.MotionWatched = sample.Moving;
    }

    /// <summary>
    /// What the next tick adds to a deposit's growth and removal counter by the deposit's rule as it stands
    /// (<see cref="UpdateDeposit"/>, <c>NResources::Deposit::Update</c> S 005431a0): the type's speed while the growth is below 1
    /// and at least the type's start size, and 1 while it is being removed; while a mod layers <c>resources.depositGrowth</c>,
    /// the rule's next growth less the growth. Only reads.
    /// </summary>
    [ModApi(Since = "0.3")]
    public (float Growth, int DepletedTicks) PerTickOf(Deposit d)
    {
        var def = DefOf(d);
        var rule = GrowthRule;
        float growth = rule.IsBase
            ? d.Growth < 1.0f && d.Growth >= def.GrowingStartSize ? def.GrowingSpeed : 0f
            : NextGrowth(rule, d, def) - d.Growth;
        return (growth, d.DepletedTicks != 0 ? 1 : 0);
    }

    /// <summary>
    /// <see cref="DepositGrowthChanged"/> for every watched deposit the scene knows whose growth or removal counter left the
    /// course it announced last. A deposit is watched from when it comes onto the active list (it needs updates) until it
    /// needs none and its course stands; a watched deposit's course is stepped once when a tick passed since the last call, as
    /// the event's consumers step theirs with every tick record, and then compared. Only reads the world; what it remembers
    /// is the presentation's (<see cref="Deposit.Announced"/>, <see cref="Deposit.Watched"/>).
    /// </summary>
    public void AnnounceRenderInputs()
    {
        bool ticked = announcedTick != int.MinValue && World.Tick != announcedTick;
        announcedTick = World.Tick;
        for (int i = 0; i < active.Count; i++)
        {
            var d = active[i];
            if (d.Watched) continue;
            d.Watched = true;
            watched.Add(d);
        }
        int kept = 0;
        for (int i = 0; i < watched.Count; i++)
        {
            var d = watched[i];
            if (!depositById.TryGetValue(d.Id, out var live) || live != d)
            {
                d.Watched = false;
                continue;
            }
            var course = ticked ? d.Announced.Next : d.Announced;
            if (d.Shown && (course.Growth != d.Growth || course.DepletedTicks != d.DepletedTicks))
            {
                var (growth, depleted) = PerTickOf(d);
                course = new DepositCourse(d.Growth, growth, d.DepletedTicks, depleted);
                World.Emit(new DepositGrowthChanged(d.Id, course.Growth, course.GrowthPerTick, course.DepletedTicks, course.DepletedPerTick));
            }
            d.Announced = course;
            if (!d.NeedsUpdate && course.Stands) d.Watched = false;
            else watched[kept++] = d;
        }
        watched.RemoveRange(kept, watched.Count - kept);
    }
}
