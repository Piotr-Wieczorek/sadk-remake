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
/// The system has no tick of its own.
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

    /// <summary>
    /// The workers with a step job, building by building in vector order and slot by slot.
    /// </summary>
    List<Worker> JobWorkers()
    {
        var list = new List<Worker>();
        if (Village is not { } village || !World.TryGetSystem<SettlerSystem>(out var settlers)) return list;
        foreach (var b in village.Buildings)
            foreach (var id in b.WorkerSlots)
                if (settlers.ById(id) is Worker { StepJob: not null } w) list.Add(w);
        return list;
    }

    /// <summary>
    /// The remake's record (tag <c>Remake Buildings</c> v0): the count, then per building in vector order its id,
    /// <c>lastRegenTick</c>, whether it is a sacrifice building and, when it is, the free ticket and the target player.
    /// </summary>
    public void Save(SaveWriter w)
    {
        w.Section("Remake Buildings", 0);
        var buildings = Village?.Buildings ?? Array.Empty<Building>();
        w.Count(buildings.Count);
        foreach (var b in buildings)
        {
            w.Unique(b.Id);
            w.Int32(b.LastRegenTick);
            bool sacrifice = Village!.WorkOf(b).IsSacrifice;
            w.Bool(sacrifice);
            if (!sacrifice) continue;
            w.Bool(b.Sacrifice.FreeTicket);
            w.Int32(b.Sacrifice.TargetPlayer);
        }
        var workers = JobWorkers();
        if (workers.Count == 0) return;
        w.Section("Remake Work Jobs", 0);
        w.Count(workers.Count);
        foreach (var worker in workers)
        {
            var job = worker.StepJob!;
            w.Unique(worker.Id);
            w.String(job.Behaviour);
            w.Bool(job.InOtherwise);
            w.Int32(job.Step);
            w.Int32(job.Phase);
            w.Int32(job.Timer);
            w.Int32(job.Done);
            w.Int32(job.Cost);
            w.Cells(job.Targets);
        }
    }

    /// <summary>
    /// The step jobs (the record <c>Remake Work Jobs</c> of <see cref="Save"/>, without the section), only while a worker has
    /// one.
    /// </summary>
    public override void WriteChecksum(ChecksumWriter w)
    {
        foreach (var worker in JobWorkers())
        {
            var job = worker.StepJob!;
            w.Int64(worker.Id.Value);
            w.String(job.Behaviour);
            w.Bool(job.InOtherwise);
            w.Int32(job.Step);
            w.Int32(job.Phase);
            w.Int32(job.Timer);
            w.Int32(job.Done);
            w.Int32(job.Cost);
            w.Int32(job.Targets.Count);
            foreach (var cell in job.Targets)
            {
                w.Int32(cell.X);
                w.Int32(cell.Y);
            }
        }
    }

    public void Load(SaveReader r, SaveLoad load)
    {
        r.Section("Remake Buildings", 0);
        var village = Village;
        // the id record (12 + 8), the tick (4), the flag (4)
        for (int n = r.Count(28); n > 0; n--)
        {
            var id = r.Unique();
            int lastRegenTick = r.Int32();
            bool sacrifice = r.Bool();
            bool freeTicket = sacrifice && r.Bool();
            int targetPlayer = sacrifice ? r.Int32() : -1;
            if (village?.ById(id) is not { } b)
            {
                load.Warn($"the building {id} of the remake's building state is not in the village");
                continue;
            }
            b.LastRegenTick = lastRegenTick;
            if (!sacrifice) continue;
            b.Sacrifice.FreeTicket = freeTicket;
            b.Sacrifice.TargetPlayer = targetPlayer;
        }
        if (r.Remaining > 0) LoadJobs(r, load, village);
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
        // the id record (12 + 8), the name (4), the flag (4), five ints (20), the target count (4)
        for (int n = r.Count(52); n > 0; n--)
        {
            var id = r.Unique();
            string behaviour = r.String();
            bool inOtherwise = r.Bool();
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
            var branch = inOtherwise ? job.Job.OtherwiseSteps : job.Job.Steps;
            if (step < 0 || step > branch.Count || targets.Count != job.Targets.Count)
            {
                load.Warn($"the worker {id}'s work job {behaviour} does not fit its plan (step {step} of {branch.Count}, {targets.Count} targets of {job.Targets.Count})");
                continue;
            }
            job.InOtherwise = inOtherwise;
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
