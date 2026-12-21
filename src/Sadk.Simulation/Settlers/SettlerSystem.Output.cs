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

    // the settlers marked since the last collection, in the order they were marked, and those compared after every tick (they
    // move, or an input follows something that moves on its own), in the order they came; the collection's number, so a
    // collection compares a settler once; the sacrifice tables' version at the last collection: the presentation's
    // bookkeeping, neither saved nor hashed
    readonly List<Settler> marked = new();
    readonly List<Settler> watched = new();
    int collections;
    int sacrificeVersion;

    /// <summary>
    /// Marks a settler and its render inputs for the next collection (<see cref="CollectMotion"/>): a source its inputs read was
    /// written (<see cref="Settler.DrawnStateChanged"/>). Only bookkeeping.
    /// </summary>
    internal void MarkRenderInputs(Settler s)
    {
        s.InputsMarked = true;
        MarkMotion(s);
    }

    /// <summary>
    /// Marks a settler for the next collection without its render inputs: only a source of its motion sample was written (its
    /// fine position, fine mode, the path mode, its path). Only bookkeeping.
    /// </summary>
    internal void MarkMotion(Settler s)
    {
        if (s.RenderMarked) return;
        s.RenderMarked = true;
        marked.Add(s);
    }

    /// <summary>
    /// Marks the building <paramref name="building"/> for the village's announcement after the tick
    /// (<see cref="Core.Game.Village.VillageSystem.MarkRenderInputs"/>): what it draws reads one of its settlers. Nothing for none.
    /// </summary>
    internal void MarkBuildingRenderInputs(EntityId building)
    {
        if (!building.IsValid) return;
        FindWorkSystems();
        if (workVillage?.ById(building) is { } b) workVillage.MarkRenderInputs(b);
    }

    /// <summary>
    /// The samples and render inputs (<see cref="SettlerRenderInputsChanged"/>, emitted here, after the tick's systems: the
    /// presentation keeps them with the figure and reads nothing of the world) of the settlers that may have changed since the
    /// last collection: the samples of those marked where a source of their sample was written (<see cref="MarkMotion"/>: the
    /// fine position, fine mode, the path) and of those that move, every tick; the inputs of those marked where a source of
    /// their inputs was written (<see cref="MarkRenderInputs"/>: the state, the look-at cell, the cell, the start and end of a
    /// walk, the flag queue and the ship, the references their class holds, the sacrifice tables, their workplace's links), and
    /// every tick of those whose inputs follow something that moves on its own (<see cref="FollowsMovingInputs"/>). A compared
    /// settler hands out its sample when it moves or the sample changed, and announces its inputs when they changed. Both only
    /// read the world; what they remember is the presentation's (<see cref="Settler.LastSample"/>,
    /// <see cref="Settler.LastInputs"/>: neither saved nor hashed). With <see cref="World.CheckRenderInputMarks"/> every other
    /// sample and every other settler's inputs are compared too, and one that changed throws.
    /// </summary>
    public void CollectMotion(List<MotionSample> into)
    {
        int n = ++collections;
        // a sacrifice table changed: the speed effect of every settler, and the production time a worker's animation follows
        if (SacrificeSys?.ModifiersVersion is { } version && version != sacrificeVersion)
        {
            sacrificeVersion = version;
            MarkAll();
        }
        for (int i = 0; i < marked.Count; i++)
        {
            var s = marked[i];
            s.RenderMarked = false;
            if (ReferenceEquals(ById(s.Id), s)) Collect(s, n, into);
            s.InputsMarked = false;
        }
        marked.Clear();
        int kept = 0;
        for (int i = 0; i < watched.Count; i++)
        {
            var s = watched[i];
            if (!ReferenceEquals(ById(s.Id), s)) s.RenderWatched = false;
            else Collect(s, n, into);
            if (s.RenderWatched) watched[kept++] = s;
        }
        watched.RemoveRange(kept, watched.Count - kept);
        if (World.CheckRenderInputMarks) CheckUnmarked(n);
    }

    void MarkAll()
    {
        // All's order, walked by index (no iterator object)
        for (int t = 0; t < SettlerTypes.Count; t++)
        {
            var list = lists[t];
            for (int i = 0; i < list.Count; i++) MarkRenderInputs(list[i]);
        }
    }

    // one settler of a collection, once: its sample when it moves or changed, its inputs (when marked or followed) when they
    // changed, and whether it is compared again after the next tick
    void Collect(Settler s, int n, List<MotionSample> into)
    {
        if (s.CollectedIn != n)
        {
            s.CollectedIn = n;
            var sample = SampleOf(s);
            s.Heading = sample.Heading;
            ResendChangedPath(s);
            if (sample.Moving || s.LastSample != sample)
            {
                s.LastSample = sample;
                into.Add(sample);
            }
            s.RenderWatched = sample.Moving;
        }
        if (s.InputsCollectedIn != n && (s.InputsMarked || s.InputsWatched))
        {
            s.InputsCollectedIn = n;
            AnnounceRenderInputs(s);
            s.InputsWatched = FollowsMovingInputs(s);
        }
        bool watch = s.RenderWatched || s.InputsWatched;
        // the watched list holds a settler once: it is added when it starts being watched and dropped when it stops
        if (watch && !s.WatchListed)
        {
            s.WatchListed = true;
            watched.Add(s);
        }
        s.RenderWatched = watch;
        if (!watch) s.WatchListed = false;
    }

    /// <summary>
    /// Whether one of the settler's render inputs follows something no write to the settler announces, so they are compared
    /// after every tick: the ship it waits for or builds (the ship sails), a soldier's opponent (it walks), a worker's work target
    /// when its workplace's behaviour says it moves (<see cref="Work.IWorkBehaviour.WorkTargetMoves"/>: a hunted animal), and a
    /// worker's animation speed while it works at its workplace (the production cycle's duration, which a mod's cycle may compute
    /// from anything).
    /// </summary>
    bool FollowsMovingInputs(Settler s)
    {
        if (s.Movement.Ship >= 0) return true;
        switch (s)
        {
            case Worker w:
                if (w.IsInWorkCycle && !w.IsAwayFromWorkplace) return true;
                FindWorkSystems();
                return workVillage?.ById(w.WorkplaceBuilding) is { } b && workVillage.WorkOf(b).WorkTargetMoves(new Work.WorkContext(workVillage, w, b));
            case Constructor c:
                return c.ConstructionShip.IsValid;
            case ISoldierView soldier:
                return soldier.Opponent.IsValid;
            default:
                return false;
        }
    }

    // CheckRenderInputMarks: the settlers this collection did not compare have the sample they handed out last, and those whose
    // inputs it did not compare the inputs they announced last
    void CheckUnmarked(int n)
    {
        for (int t = 0; t < SettlerTypes.Count; t++)
        {
            var list = lists[t];
            for (int i = 0; i < list.Count; i++)
            {
                var s = list[i];
                if (s.CollectedIn != n)
                {
                    var sample = SampleOf(s);
                    if (sample.Moving || s.LastSample != sample)
                        throw new InvalidOperationException($"after tick {World.Tick}: {s} has the sample {sample}, handed out {s.LastSample}, unmarked");
                    if (s.PathChangedSinceCollect)
                        throw new InvalidOperationException($"after tick {World.Tick}: {s} changed its path, unmarked");
                }
                if (s.InputsCollectedIn == n) continue;
                var inputs = RenderInputsOf(s);
                if (inputs != s.LastInputs)
                    throw new InvalidOperationException($"after tick {World.Tick}: {s} has the render inputs {inputs}, announced {s.LastInputs}, unmarked");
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
        s.System.MarkMotion(s);
        if (copy is not null) return new SettlerPathChanged(s.Id) { Cells = copy };
        if (s.PathWithoutCells is not { } notice || notice.Id != s.Id)
            s.PathWithoutCells = notice = new SettlerPathChanged(s.Id);
        return notice;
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
