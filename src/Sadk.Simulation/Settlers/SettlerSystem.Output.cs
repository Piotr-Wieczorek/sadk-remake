using Core.Game.Map;
using Core.Game.Map.Kernels;
using Core.Game.Settlers.Kernels;
using Sadk.Engine.Simulation;

namespace Core.Game.Settlers;

/// <remarks>
/// <para>
/// What the presentation reads (docs/remake/sim-boundary.md §5, §6): the settlers as entities (ISettlerView), their motion
/// samples after each tick. The events come from the settlers themselves: EntityAdded at creation, EntityRemoved (Entered,
/// Died, Removed) at the erase, EntityStateChanged at every state change, ActionTimerStarted at every timer start,
/// SettlerPathChanged where the original notifies the scene of a new path (callback slot +0x5c: a walk start, a new step on a
/// changed path), CarriedPackageChanged when the hands change.
/// </para>
/// </remarks>
public sealed partial class SettlerSystem : IEntityProvider, IMotionSource
{
    public bool TryGetEntity(EntityId id, out object entity)
    {
        var s = ById(id);
        entity = s!;
        return s is not null;
    }

    public void Query(EntityKind kind, GridRect cells, ICollection<EntityId> into)
    {
        if (kind != EntityKind.Settler) return;
        foreach (var s in All)
            if (cells.Contains(s.Cell)) into.Add(s.Id);
    }

    /// <summary>
    /// A settler's motion sample: while a step runs, the fine positions it goes from and to (the cell centres of the rough
    /// step, or the fine mover's step) and the progress; standing, its position twice and −1. The street is the one the
    /// settler serves while it walks a street route (a carrier's), none otherwise. The heading is the running step's hex
    /// direction, or the last step's while standing (<see cref="Settler.Heading"/>, kept by <see cref="CollectMotion"/> in the
    /// tick: a read from another thread between ticks writes nothing).
    /// </summary>
    internal MotionSample SampleOf(Settler s)
    {
        var m = s.Movement;
        var grid = m.World.Grid;
        FinePoint from, to;
        if (!m.Interpolator.IsMoving) from = to = m.FinePos;
        else if (m.Fine.Moving)
        {
            from = m.Fine.StepPos;
            to = m.Fine.RequestedPos;
        }
        else
        {
            from = grid.CenterOf(m.Rough.StepCell);
            to = grid.CenterOf(m.Rough.RequestedCell);
        }
        // the view only reads: the heading kept on the settler is written by the tick's collection (CollectMotion)
        byte heading = from != to ? (byte)grid.DirectionTo(from, to) : s.Heading;
        var flags = MotionFlags.None;
        if (m.Fine.Moving) flags |= MotionFlags.FineMode;
        if (m.IsQueued) flags |= MotionFlags.Queued;
        if (m.IsAboard) flags |= MotionFlags.Aboard;
        if (s.State == SettlerStates.Dying) flags |= MotionFlags.Dying;
        var street = m.Rough.Path.Mode == PathMode.Street ? new EntityId(m.Rough.Path.Street.CurrentStreet) : EntityId.None;
        return new MotionSample(s.Id, MapGrid.Of(from), MapGrid.Of(to), m.Interpolator.Progress, street, heading, flags)
        {
            Cell = s.Cell,
        };
    }

    /// <summary>
    /// The samples of every settler that is moving or whose sample changed since it gave the last one, list by list.
    /// </summary>
    public void CollectMotion(List<MotionSample> into)
    {
        foreach (var s in All)
        {
            var sample = SampleOf(s);
            s.Heading = sample.Heading;
            if (!sample.Moving && s.LastSample == sample) continue;
            s.LastSample = sample;
            into.Add(sample);
        }
    }
}
