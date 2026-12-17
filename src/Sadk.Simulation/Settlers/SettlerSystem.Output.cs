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
        // All's order, walked by index: All's iterator is an object per walk
        for (int t = 0; t < SettlerTypes.Count; t++)
        {
            var list = lists[t];
            for (int i = 0; i < list.Count; i++)
                if (cells.Contains(list[i].Cell)) into.Add(list[i].Id);
        }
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
        var sample = new MotionSample(s.Id, MapGrid.Of(from), MapGrid.Of(to), m.Interpolator.Progress, street, heading, flags)
        {
            Cell = s.Cell,
        };
        if (!m.Interpolator.IsMoving) return sample;
        // the rough path the render movement steps along (SettlerMovement +0x44 picks the street path's cells and index, else
        // the free path's); only while the step runs, so a standing settler's sample does not change with it
        var path = m.Rough.Path;
        var cells = path.Mode == PathMode.Street ? path.Street.Cells : path.Free.Cells;
        int count = cells.Count;
        return sample with
        {
            PathCount = count,
            PathIndex = path.Mode == PathMode.Street ? path.Street.Index : path.Free.Index,
            PathStart = count > 0 ? MapGrid.Of(cells[count - 1]) : MapPos.None,
            PathTarget = count > 0 ? MapGrid.Of(cells[0]) : MapPos.None,
        };
    }

    /// <summary>
    /// The samples of every settler that is moving or whose sample changed since it gave the last one, list by list; and the
    /// render inputs of every settler whose inputs changed since it announced them last (<see cref="SettlerRenderInputsChanged"/>,
    /// emitted here, after the tick's systems: the presentation keeps them with the figure and reads nothing of the world).
    /// Both only read the world; what they remember is the presentation's (<see cref="Settler.LastSample"/>,
    /// <see cref="Settler.LastInputs"/>: neither saved nor hashed).
    /// </summary>
    public void CollectMotion(List<MotionSample> into)
    {
        // All's order, walked by index (no iterator object per tick)
        for (int t = 0; t < SettlerTypes.Count; t++)
        {
            var list = lists[t];
            for (int i = 0; i < list.Count; i++)
            {
                var s = list[i];
                var sample = SampleOf(s);
                s.Heading = sample.Heading;
                ResendChangedPath(s);
                AnnounceRenderInputs(s);
                if (!sample.Moving && s.LastSample == sample) continue;
                s.LastSample = sample;
                into.Add(sample);
            }
        }
    }

    /// <summary>
    /// <see cref="SettlerRenderInputsChanged"/> when the settler's render inputs differ from those it announced last.
    /// </summary>
    internal void AnnounceRenderInputs(Settler s)
    {
        var inputs = RenderInputsOf(s);
        if (inputs == s.LastInputs) return;
        s.LastInputs = inputs;
        Emit(new SettlerRenderInputsChanged(s.Id, inputs));
    }

    /// <summary>
    /// The path change of a settler as the presentation receives it (<see cref="SettlerPathChanged"/>): with the rough path's
    /// cells when its walk follows no street (the path the sample's <see cref="MotionSample.Street"/> leaves out: a free walk,
    /// or a street path without a valid street) and no fine walk is on. Notes the cells it carries on the settler
    /// (<see cref="Settler.PathCells"/>), for <see cref="ResendChangedPath"/>.
    /// </summary>
    internal static SettlerPathChanged PathChangedOf(Settler s)
    {
        IReadOnlyList<MapPos>? copy = null;
        if (UnstreetedCells(s) is { } cells)
        {
            var array = new MapPos[cells.Count];
            for (int i = 0; i < array.Length; i++) array[i] = MapGrid.Of(cells[i]);
            copy = array;
        }
        s.PathCells = copy;
        s.PathChangedSinceCollect = true;
        return new SettlerPathChanged(s.Id) { Cells = copy };
    }

    // the rough path's cells of a walk along no street (a free walk, or a street path whose street is not valid) without a fine
    // walk on; null otherwise
    static IReadOnlyList<GridCell>? UnstreetedCells(Settler s)
    {
        var m = s.Movement;
        var path = m.Rough.Path;
        bool street = path.Mode == PathMode.Street;
        if (m.Fine.Moving || street && path.Street.CurrentStreet >= 0) return null;
        return street ? path.Street.Cells : path.Free.Cells;
    }

    /// <summary>
    /// After the tick, for a settler whose path changed since the last collection: a <see cref="SettlerPathChanged"/> again when
    /// the cells of its walk along no street at the tick's end differ from those its last change carried (the walk changed once
    /// more without a notice: its street went, or the path was cut, later in the same tick), so the presentation, which builds
    /// the walk's route from the tick's last sample, has the cells that go with it.
    /// </summary>
    void ResendChangedPath(Settler s)
    {
        if (!s.PathChangedSinceCollect) return;
        var now = UnstreetedCells(s);
        var sent = s.PathCells;
        bool same = now is null ? sent is null : sent is not null && sent.Count == now.Count;
        if (same && now is not null)
            for (int i = 0; i < now.Count && same; i++) same = sent![i] == MapGrid.Of(now[i]);
        if (!same) Emit(PathChangedOf(s));
        s.PathChangedSinceCollect = false;
    }
}
