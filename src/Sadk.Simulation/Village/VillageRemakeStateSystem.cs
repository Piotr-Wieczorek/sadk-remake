using Core.Game.Settlers;
using Core.Game.Work;
using Sadk.Engine.Content;
using Sadk.Engine.Simulation;

namespace Core.Game.Village;

/// <summary>
/// The buildings' state that the original does not save (its <c>VillageBuilding</c> record, <see cref="Building.Save"/>, ends
/// with <c>markedOutsideTerritory</c>), as an extension section of the remake (save-format.md §3.8): per building
/// <c>Hitpoints+0x10</c> <c>lastRegenTick</c> and, for a sacrifice building (working mode 9), <c>VillageSacrifice.freeTicket</c>
/// and <c>.targetPlayer</c> (quests-sacrifices-stats.md §7), so that a loaded game continues as the uninterrupted one. A save
/// without it (the original's) keeps the constructor's values, as the original's load does: <c>lastRegenTick</c> 0 makes the
/// first regeneration step due at once, the sacrifice has no free ticket and no target.
/// <para>
/// While a worker runs a job of a step-built behaviour (<see cref="Worker.StepJob"/>, docs/remake/mods.md §14.1), a second
/// record follows with the jobs, and the jobs enter the checksum and the state hash; without one (every match of the base
/// game) the section and the checksum are as they were, and a save without the record has no job.
/// </para>
/// <para>
/// The system owns the buildings' component states too (docs/remake/mods.md §14.2; made and removed by the village,
/// <c>VillageSystem.Components.cs</c>): its tick is theirs, right after the village's update (<see cref="Update"/>), and while
/// some building has one a third record follows with them, and they enter the checksum and the state hash. Without one (every
/// match of the base game) nothing of them is written.
/// </para>
/// <para>
/// While some settler order waits without a supplier (<see cref="VillageSystem.UnservedOrders"/>, the marks of
/// <see cref="OrderUnserved"/>), a fourth record follows with their ids and marks, and they enter the checksum and the
/// state hash; a save without the record (one written before the marks, or while no order waited) loads with every mark
/// clear, and the next visit of a waiting order's node announces it again.
/// </para>
/// </summary>
[SimSystem(SystemId, After = "core.game.village", Before = "core.game.streetnet")]
[SaveSection(SavePart.Extension)]
public sealed class VillageRemakeStateSystem : SimSystem, ISaveSection
{
    /// <summary>
    /// The system's id, also the key of its extension section.
    /// </summary>
    public const string SystemId = "core.game.village.remakestate";

    VillageSystem? Village => World.TryGetSystem<VillageSystem>(out var village) ? village : null;

    // the scratch list of JobWorkers, refilled by every call (the checksum asks at every net tick); it grows with the workers
    readonly List<Worker> jobWorkers = new();

    /// <summary>
    /// The workers with a step job, building by building in vector order and slot by slot, in a list of the system's own that
    /// the next call refills.
    /// </summary>
    List<Worker> JobWorkers()
    {
        var list = jobWorkers;
        list.Clear();
        if (Village is not { } village || !World.TryGetSystem<SettlerSystem>(out var settlers)) return list;
        var buildings = village.Buildings;
        for (int i = 0; i < buildings.Count; i++)
        {
            var slots = buildings[i].WorkerSlots;
            for (int j = 0; j < slots.Count; j++)
                if (settlers.ById(slots[j]) is Worker { StepJob: not null } w) list.Add(w);
        }
        return list;
    }

    /// <summary>
    /// The components' tick (<see cref="VillageSystem.UpdateComponents"/>).
    /// </summary>
    public override void Update() => Village?.UpdateComponents();

    /// <summary>
    /// The remake's record (tag <c>Remake Buildings</c> v0): the count, then per building in vector order its entry
    /// (<see cref="Building.SaveRemakeState"/>: its id, <c>lastRegenTick</c>, whether it is a sacrifice building and, when it
    /// is, the free ticket and the target player).
    /// </summary>
    public void Save(SaveWriter w)
    {
        w.Section("Remake Buildings", 0);
        var buildings = Village?.Buildings ?? Array.Empty<Building>();
        w.Count(buildings.Count);
        foreach (var b in buildings) b.SaveRemakeState(w, Village!.WorkOf(b));
        SaveJobs(w);
        SaveComponents(w);
        SaveUnservedOrders(w);
    }

    /// <summary>
    /// The record <c>Remake Unserved Orders</c> v0, only while some order waits without a supplier: the count, then per order in
    /// the list's order (<see cref="VillageSystem.UnservedOrders"/>) its id and its marks (an i32: bit 0 under its category, bit 1
    /// under the one it is also indexed under).
    /// </summary>
    void SaveUnservedOrders(SaveWriter w)
    {
        if (Village is not { UnservedOrders: { Count: > 0 } list }) return;
        w.Section("Remake Unserved Orders", 0);
        w.Count(list.Count);
        for (int i = 0; i < list.Count; i++)
        {
            w.Unique(list[i].Id);
            w.Int32(list[i].UnservedMarks);
        }
    }

    // the waiting orders as the record holds them, without the section and the count; nothing while none waits
    void WriteUnservedOrders(ChecksumWriter w)
    {
        if (Village is not { UnservedOrders: { Count: > 0 } list }) return;
        for (int i = 0; i < list.Count; i++)
        {
            w.Int64(list[i].Id.Value);
            w.Int32(list[i].UnservedMarks);
        }
    }

    /// <summary>
    /// The record <c>Remake Unserved Orders</c>: each order's marks restored in the saved order; an order the village does not
    /// hold is skipped with a warning.
    /// </summary>
    void LoadUnservedOrders(SaveReader r, SaveLoad load, VillageSystem? village)
    {
        r.Section("Remake Unserved Orders", 0);
        // the id record (12 + 8), the marks (4)
        for (int n = r.Count(24); n > 0; n--)
        {
            var id = r.Unique();
            int marks = r.Int32();
            if (village is null) continue;
            if (village.OrderById(id) is not { } order)
            {
                load.Warn($"the order {id} waiting without a supplier is not in the village");
                continue;
            }
            village.SetUnservedMarks(order, (byte)(marks & 3));
        }
    }

    /// <summary>
    /// The record <c>Remake Work Jobs</c> v0, only while a worker has a step job: the count, then per worker its id, the
    /// behaviour's name, the branch (<see cref="JobState.Branch"/>, an i32: a save of the one-fallback lists wrote its flag in
    /// the same four bytes as 0 or 1), the step, phase, timer, done and cost counters and the targets.
    /// </summary>
    void SaveJobs(SaveWriter w)
    {
        var workers = JobWorkers();
        if (workers.Count == 0) return;
        w.Section("Remake Work Jobs", 0);
        w.Count(workers.Count);
        foreach (var worker in workers)
        {
            var job = worker.StepJob!;
            w.Unique(worker.Id);
            w.String(job.Behaviour);
            w.Int32(job.Branch);
            w.Int32(job.Step);
            w.Int32(job.Phase);
            w.Int32(job.Timer);
            w.Int32(job.Done);
            w.Int32(job.Cost);
            w.Cells(job.Targets);
        }
    }

    /// <summary>
    /// The record <c>Remake Components</c> v0, only while some building has a component state: the count of such buildings,
    /// then per building in vector order its id and its count of components, and per component in its type's order the
    /// component's name and the state's own block (<see cref="SaveWriter.Block"/>, what <see cref="ComponentState.Save"/>
    /// writes, u32 length first, so a load that does not know the component skips it).
    /// </summary>
    void SaveComponents(SaveWriter w)
    {
        if (Village is not { } village || !village.AnyComponents()) return;
        w.Section("Remake Components", 0);
        w.Count(village.Buildings.Count(b => b.ComponentStates.Count > 0));
        foreach (var b in village.Buildings)
        {
            if (b.ComponentStates.Count == 0) continue;
            w.Unique(b.Id);
            w.Count(b.ComponentStates.Count);
            foreach (var c in b.ComponentStates)
            {
                w.String(c.Name);
                w.Block(c.State.Save);
            }
        }
    }

    /// <summary>
    /// The step jobs (the record <c>Remake Work Jobs</c> of <see cref="Save"/>, without the section), only while a worker has
    /// one; then the components (<see cref="WriteComponents"/>); then the orders that wait without a supplier, while some does.
    /// </summary>
    public override void WriteChecksum(ChecksumWriter w)
    {
        WriteJobs(w);
        WriteComponents(w, state: false);
        WriteUnservedOrders(w);
    }

    /// <summary>
    /// As <see cref="WriteChecksum"/>, with the component states' <see cref="ComponentState.WriteState"/>.
    /// </summary>
    public override void WriteState(ChecksumWriter w)
    {
        WriteJobs(w);
        WriteComponents(w, state: true);
        WriteUnservedOrders(w);
    }

    /// <summary>
    /// The components as the record <c>Remake Components</c> holds them, without the section and the counts of buildings:
    /// per building with a state its id and count, per component its name and the state's checksum part (or state hash part);
    /// nothing while no building has one.
    /// </summary>
    void WriteComponents(ChecksumWriter w, bool state)
    {
        if (Village is not { } village) return;
        foreach (var b in village.Buildings)
        {
            if (b.ComponentStates.Count == 0) continue;
            w.Int64(b.Id.Value);
            w.Int32(b.ComponentStates.Count);
            foreach (var c in b.ComponentStates)
            {
                w.String(c.Name);
                if (state) c.State.WriteState(w);
                else c.State.WriteChecksum(w);
            }
        }
    }

    void WriteJobs(ChecksumWriter w)
    {
        foreach (var worker in JobWorkers())
        {
            var job = worker.StepJob!;
            w.Int64(worker.Id.Value);
            w.String(job.Behaviour);
            w.Int32(job.Branch);
            w.Int32(job.Step);
            w.Int32(job.Phase);
            w.Int32(job.Timer);
            w.Int32(job.Done);
            w.Int32(job.Cost);
            var targets = job.Targets;
            w.Int32(targets.Count);
            for (int i = 0; i < targets.Count; i++)
            {
                w.Int32(targets[i].X);
                w.Int32(targets[i].Y);
            }
        }
    }

    public void Load(SaveReader r, SaveLoad load)
    {
        r.Section("Remake Buildings", 0);
        var village = Village;
        // the id record (12 + 8), the tick (4), the flag (4)
        for (int n = r.Count(28); n > 0; n--) Building.LoadRemakeState(r, id => village?.ById(id), load);
        if (r.AtSection("Remake Work Jobs")) LoadJobs(r, load, village);
        if (r.AtSection("Remake Components")) LoadComponents(r, load, village);
        if (r.AtSection("Remake Unserved Orders")) LoadUnservedOrders(r, load, village);
    }

    /// <summary>
    /// The record <c>Remake Components</c>: each saved state read into a state its type makes for the building
    /// (<see cref="ComponentStore.Restore"/>, then <see cref="ComponentState.Load"/> on its block, which it must read to the
    /// end). A building that is not there, or a component no mod of this set registers, is skipped with a warning. The
    /// components a save does not hold are made after the load, and the ones the building's type no longer lists go
    /// (<see cref="PostLoad"/>).
    /// </summary>
    void LoadComponents(SaveReader r, SaveLoad load, VillageSystem? village)
    {
        r.Section("Remake Components", 0);
        // the id record (12 + 8), the count (4)
        for (int n = r.Count(24); n > 0; n--)
        {
            var id = r.Unique();
            var b = village?.ById(id);
            if (b is null) load.Warn($"the building {id} of the saved components is not in the village");
            // the name (4), the block's length (4)
            for (int k = r.Count(8); k > 0; k--)
            {
                string name = r.String();
                var block = r.Block();
                if (b is null) continue;
                if (World.Components.Restore(ComponentHolder.Entity(EntityKind.Building, b.Id), b.Definition, name) is not { } c)
                {
                    load.Warn($"the building {b.Definition.Name} {id} had the component {name}, which no mod of this set registers");
                    continue;
                }
                c.State.Load(block, load);
                block.ExpectEnd($"the component {name} of the building {id}");
            }
        }
    }

    /// <summary>
    /// After the load: every building's components in line with its type (<see cref="VillageSystem.SyncComponents"/>), so the
    /// states a save does not hold (a save made without the component's mod) are made as for a finished building, and the
    /// ones it holds stay in the type's order. Nothing for the base game's buildings.
    /// </summary>
    public void PostLoad(SaveLoad load)
    {
        if (Village is not { } village) return;
        foreach (var b in village.Buildings) village.SyncComponents(b);
    }

    /// <summary>
    /// The record <c>Remake Work Jobs</c>: each job rebuilt by its behaviour's name, the plan of the worker's workplace, with
    /// the saved place, costs and targets. A worker, workplace or behaviour that does not match (another mod set) loses its
    /// job with a warning.
    /// </summary>
    void LoadJobs(SaveReader r, SaveLoad load, VillageSystem? village)
    {
        r.Section("Remake Work Jobs", 0);
        var settlers = World.TryGetSystem<SettlerSystem>(out var s) ? s : null;
        // the id record (12 + 8), the name (4), the branch (4), five ints (20), the target count (4)
        for (int n = r.Count(52); n > 0; n--)
        {
            var id = r.Unique();
            string behaviour = r.String();
            int branchIndex = r.Int32();
            int step = r.Int32(), phase = r.Int32(), timer = r.Int32(), done = r.Int32(), cost = r.Int32();
            var targets = r.Cells();
            if (settlers?.ById(id) is not Worker worker || village?.ById(worker.WorkplaceBuilding) is not { } b)
            {
                load.Warn($"the worker {id} of a saved work job is not at a workplace");
                continue;
            }
            if (village.WorkOf(b) is not StepBehaviour work || WorkBehaviourNames.Of(b.Definition) != behaviour)
            {
                load.Warn($"the worker {id} ran the work job {behaviour}, which its workplace {b.Definition.Name} does not run here");
                continue;
            }
            var job = new JobState(behaviour, work.PlanFor(new WorkContext(village, worker, b)));
            var branches = job.Job.Branches;
            if (branchIndex < 0 || branchIndex >= branches.Count || step < 0 || step > branches[branchIndex].Count || targets.Count != job.Targets.Count)
            {
                load.Warn($"the worker {id}'s work job {behaviour} does not fit its plan (branch {branchIndex} of {branches.Count}, step {step}, {targets.Count} targets of {job.Targets.Count})");
                continue;
            }
            job.Branch = branchIndex;
            job.Step = step;
            job.Phase = phase;
            job.Timer = timer;
            job.Done = done;
            job.Cost = cost;
            for (int i = 0; i < targets.Count; i++) job.SetTarget(i, targets[i]);
            worker.StepJob = job;
        }
    }
}
