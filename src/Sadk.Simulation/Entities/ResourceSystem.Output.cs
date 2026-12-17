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

    /// <summary>
    /// The animals' motion samples (sim-boundary.md §6.2), by ascending id: an animal whose step runs gives its sample
    /// (<see cref="Animal.Motion"/>) every tick, one that stands only when it changed.
    /// </summary>
    public void CollectMotion(List<MotionSample> into)
    {
        foreach (var a in animals.Values)
        {
            var sample = a.Motion;
            if (!sample.Moving && a.LastSample == sample) continue;
            a.LastSample = sample;
            into.Add(sample);
        }
    }

    /// <summary>
    /// What the next tick adds to a deposit's growth and removal counter by the deposit's rule as it stands
    /// (<see cref="UpdateDeposit"/>, <c>NResources::Deposit::Update</c> S 005431a0): the type's speed while the growth is below 1
    /// and at least the type's start size, and 1 while it is being removed. Only reads.
    /// </summary>
    [ModApi(Since = "0.3")]
    public (float Growth, int DepletedTicks) PerTickOf(Deposit d)
    {
        var def = DefOf(d);
        return (d.Growth < 1.0f && d.Growth >= def.GrowingStartSize ? def.GrowingSpeed : 0f, d.DepletedTicks != 0 ? 1 : 0);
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
