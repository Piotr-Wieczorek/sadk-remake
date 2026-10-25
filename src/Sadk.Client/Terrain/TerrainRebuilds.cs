using System.Collections.Concurrent;
using System.Numerics;

namespace Core.Game.Rendering.Terrain;

/// <summary>
/// Runs the terrain's work off the main thread (docs/remake/renderer.md §10.4, §10.5; sim-boundary.md §4.3: CPU-heavy
/// presentation work runs on worker threads and is applied on the main thread). The game's is Godot's
/// <c>WorkerThreadPool</c> (<see cref="TerrainLayer"/>); <see cref="TaskTerrainWorkers"/> runs on .NET's pool for tests and
/// hosts without Godot.
/// </summary>
public interface ITerrainWorkers
{
    /// <summary>
    /// Starts <c>count</c> items of work, each called once with its index on some worker. <c>urgent</c> work is waited for
    /// on the main thread (the first picture); the rest is background work that must leave the engine's own short tasks
    /// and the main thread their cores.
    /// </summary>
    ITerrainWork Start(string name, int count, Action<int> item, bool urgent);
}

/// <summary>
/// Work started by <see cref="ITerrainWorkers.Start"/>.
/// </summary>
public interface ITerrainWork
{
    /// <summary>
    /// Whether every item has run.
    /// </summary>
    bool IsCompleted { get; }

    /// <summary>
    /// Waits until every item has run and releases the work (Godot's pool needs every task waited for once); called once
    /// per work, also after <see cref="IsCompleted"/>.
    /// </summary>
    void Finish();
}

/// <summary>
/// <see cref="ITerrainWorkers"/> on .NET's thread pool: the items of one work in parallel.
/// </summary>
public sealed class TaskTerrainWorkers : ITerrainWorkers
{
    public ITerrainWork Start(string name, int count, Action<int> item, bool urgent) =>
        new Work(Task.Run(() => Parallel.For(0, count, item)));

    sealed class Work(Task task) : ITerrainWork
    {
        public bool IsCompleted => task.IsCompleted;
        public void Finish() => task.Wait();
    }
}

/// <summary>
/// The terrain's levels of detail and rebuilds without Godot (renderer.md §10.3-§10.5): every frame the levels are chosen
/// (<see cref="TerrainLodSelector"/>) and what changed (a block's level, its stitching, a neighbour's level it stitches to, or
/// its ground) is rebuilt as one batch on the workers: the blocks' geometry at their levels (<see cref="TerrainMesher.BuildBlock"/>),
/// merged per region (<see cref="TerrainMesher.Merge"/>), and the caller's meshes made from that (<c>finish</c>, on the worker
/// too). A finished batch is handed to the main thread (<see cref="Step"/>), which puts all its meshes in place in one frame.
/// <para>
/// Ground changes: <see cref="Changed"/> stamps the blocks with a new version. The surface is updated on the main thread
/// while workers may read it (<see cref="TerrainSurface.UpdateHeights"/>), so a block built before or during a change is
/// stale: a batch region holding a block that changed after the batch was planned is dropped whole (its old meshes stay,
/// its blocks are planned again), and a built block level is kept only when its block has not changed since it was
/// requested. A mesh made from half-old, half-new ground is never shown.
/// </para>
/// <para>
/// The levels finer than the fine grid (the refined settings' near levels) are kept on the CPU for the wanted level and one
/// level either side (<see cref="Evict"/>) and built ahead of need, one at a time per block; a block whose wanted dense level
/// is not built yet shows its next coarser level. The original's levels (the fine grid and coarser) are kept within a memory
/// budget (<see cref="CacheBudget"/>, the setting <c>&lt;Terrain cache&gt;</c>), the least recently used dropped first; a batch
/// takes a kept level instead of building it again. Whatever is kept, a level is dropped as soon as its block's ground changes
/// (<see cref="Changed"/>) and a level built from ground that changed while it was built is never kept, so a kept mesh always
/// equals a fresh build.
/// </para>
/// </summary>
public sealed class TerrainRebuilds
{
    readonly TerrainMesher mesher;
    readonly TerrainLodChain chain;
    readonly TerrainLodSelector selector;
    readonly ITerrainWorkers workers;
    readonly Func<Job, IReadOnlyList<TerrainMeshSurface>, object?>? finish;
    readonly int regionBlocks;
    readonly int[] shown, stitch;
    readonly long[] signature;
    readonly int[] changedAt;
    readonly SortedSet<int> dirty = new();
    readonly Dictionary<(int Block, int Level), TerrainBlockMesh> cache = new();
    // the original's levels in the cache, least recently used first, and their bytes (TerrainBlockMesh.Bytes)
    readonly LinkedList<(int Block, int Level)> recent = new();
    readonly Dictionary<(int Block, int Level), LinkedListNode<(int Block, int Level)>> recentNodes = new();
    long keptBytes, budget;
    // the dense levels in the cache (Evict walks only them)
    readonly HashSet<(int Block, int Level)> denseKeys = new();
    readonly HashSet<(int, int)> building = new();
    readonly ConcurrentQueue<(int Version, int Block, int Level, TerrainBlockMesh? Mesh, Exception? Failed)> built = new();
    // block levels whose build threw: not asked for again (the failure is reported once)
    readonly HashSet<(int, int)> failed = new();
    readonly List<ITerrainWork> requests = new();
    Batch? batch;
    int version;

    /// <param name="mesher">the map's patches and surface</param>
    /// <param name="chain">the levels</param>
    /// <param name="regionBlocks">a region's side in blocks (the draw unit of the levels up to the fine grid)</param>
    /// <param name="workers">where the work runs</param>
    /// <param name="finish">run on the worker for every job once its surfaces are merged (the caller's meshes); its result is
    /// the job's <see cref="Job.Output"/></param>
    public TerrainRebuilds(TerrainMesher mesher, TerrainLodChain chain, int regionBlocks, ITerrainWorkers workers,
        Func<Job, IReadOnlyList<TerrainMeshSurface>, object?>? finish = null)
    {
        this.mesher = mesher;
        this.chain = chain;
        this.workers = workers;
        this.finish = finish;
        this.regionBlocks = Math.Max(1, regionBlocks);
        selector = new TerrainLodSelector(mesher.Grid, chain, mesher.Scales);
        int count = mesher.Grid.Count;
        shown = new int[count];
        Array.Fill(shown, -1);
        stitch = new int[count];
        signature = new long[count];
        Array.Fill(signature, -1);
        changedAt = new int[count];
        RegionsX = (mesher.Grid.Columns + this.regionBlocks - 1) / this.regionBlocks;
        RegionsY = (mesher.Grid.Rows + this.regionBlocks - 1) / this.regionBlocks;
    }

    public int RegionsX { get; }
    public int RegionsY { get; }
    public TerrainLodChain Chain => chain;

    /// <summary>
    /// How far the selection point may move in one frame before the move is a jump (a minimap click, a good button, a message):
    /// a region's side. Scrolling and orbiting move it a few cells per frame; a move past a region leaves the drawn meshes at
    /// levels that fit the old place, which a jump must not show (see <see cref="IsJump"/>).
    /// </summary>
    public float JumpDistance
    {
        get
        {
            var (min, max) = mesher.Grid.Rects[0];
            return Math.Max(max.X - min.X, max.Y - min.Y) * regionBlocks;
        }
    }

    /// <summary>
    /// Whether the selection point moved from <c>from</c> to <c>to</c> by more than <paramref name="distance"/>
    /// (<see cref="JumpDistance"/>). The caller steps a jump with <c>sync</c>: the levels of the new place are built before
    /// the frame is drawn, as the first picture's are, and the geomorph (a function of the eye alone) then runs on meshes
    /// that were made for that eye, so nothing reshapes after the jump.
    /// </summary>
    public static bool IsJump(Vector2 from, Vector2 to, float distance) => Vector2.DistanceSquared(from, to) > distance * distance;

    /// <summary>
    /// The level each block is drawn at (an index into the chain; -1 before the first batch).
    /// </summary>
    public IReadOnlyList<int> Shown => shown;

    /// <summary>
    /// The block levels kept on the CPU, and those being built.
    /// </summary>
    public IReadOnlyCollection<TerrainBlockMesh> Cached => cache.Values;
    public int Building => building.Count;

    /// <summary>
    /// The bytes the original's levels may keep on the CPU (<see cref="BudgetOf"/>; 0 keeps none). A smaller budget drops the
    /// least recently used levels at once.
    /// </summary>
    public long CacheBudget
    {
        get => budget;
        set
        {
            budget = Math.Max(0, value);
            Trim();
        }
    }

    /// <summary>
    /// The bytes the original's levels kept now take (<see cref="TerrainBlockMesh.Bytes"/>), at most <see cref="CacheBudget"/>.
    /// </summary>
    public long KeptBytes => keptBytes;

    /// <summary>
    /// How many of the original's levels are kept.
    /// </summary>
    public int KeptLevels => recent.Count;

    /// <summary>
    /// The budget of a cache stage in bytes (the remake's own values, chosen from measurements on the shipped maps at the
    /// default terrain detail Low, 2026-10-19; docs/remake/renderer.md §10.4): Low (16 MB) about the blocks around the camera,
    /// a third of what a camera orbiting at the match's distances reuses; Medium (64 MB) all of that (about 58 MB on
    /// MP_2P_steinfjord) and most of a camera touring the map; High (192 MB) every level of every block of the largest shipped
    /// map (MP_6P_middle_of_nowhere: 190 MB; MP_2P_steinfjord 140 MB).
    /// </summary>
    public static long BudgetOf(TerrainCacheStage stage) => stage switch
    {
        TerrainCacheStage.Low => LowBudget,
        TerrainCacheStage.Medium => MediumBudget,
        TerrainCacheStage.High => HighBudget,
        _ => 0,
    };

    /// <summary>
    /// The stages' budgets in bytes (<see cref="BudgetOf"/>).
    /// </summary>
    public const long LowBudget = 16L << 20, MediumBudget = 64L << 20, HighBudget = 192L << 20;

    /// <summary>
    /// Whether a ground change is not drawn yet: blocks to rebuild, or a batch running that rebuilds some.
    /// </summary>
    public bool Pending => dirty.Count > 0 || batch is { Dirty.Count: > 0 };

    /// <summary>
    /// Whether nothing is under way: no batch, no level built ahead, no ground change waiting.
    /// </summary>
    public bool Idle => batch is null && requests.Count == 0 && dirty.Count == 0;

    /// <summary>
    /// What the rebuilds did since the last <see cref="TakeCounters"/>: block levels built ahead of need, batches applied and
    /// their region meshes, batch regions dropped as stale, batches that rebuilt changed ground with their worker
    /// milliseconds, and the block levels the planned batches took from the cache (<c>Reused</c>) or built (<c>Rebuilt</c>).
    /// </summary>
    public readonly record struct Counters(int Built, int Batches, int Meshes, int Dropped, int GroundBatches, double GroundMilliseconds,
        int Reused = 0, int Rebuilt = 0);

    Counters counters;

    public Counters TakeCounters()
    {
        var c = counters;
        counters = default;
        return c;
    }

    /// <summary>
    /// One rebuild: the levels and stitching it was planned with and its jobs.
    /// </summary>
    public sealed class Batch
    {
        public required int[] Levels;
        public required int[] Stitch;
        public required long[] Signatures;
        public readonly List<Job> Jobs = new();
        public readonly ConcurrentBag<TerrainBlockMesh> Built = new();
        // the changed blocks this batch rebuilds (planned again when it is dropped)
        public readonly List<int> Dirty = new();
        // the change version when planned: a member block changed later is stale
        public int PlannedAt;
        public ITerrainWork? Work;
        public Exception? Failed;
        // the milliseconds from planning to being put in place (a frame boundary), and the workers' own: from the first
        // job's start to the last one's end
        public double Milliseconds, WorkMilliseconds;
        public long Started;
        internal long FirstItem = long.MaxValue, LastItem;

        /// <summary>
        /// The jobs put in place (the others were dropped as stale).
        /// </summary>
        public IEnumerable<Job> Applied => Jobs.Where(j => !j.Dropped);
    }

    /// <summary>
    /// One mesh of a batch: a region's blocks at the fine grid or coarser, or its blocks finer than that (<see cref="Near"/>).
    /// </summary>
    public sealed class Job
    {
        public required int Region;
        public required bool Near;
        public readonly List<(int Block, int Level, TerrainBlockMesh? Mesh)> Members = new();
        public IReadOnlyList<TerrainMeshSurface> Surfaces = Array.Empty<TerrainMeshSurface>();
        public object? Output;
        public bool Dropped;
    }

    /// <summary>
    /// The ground of these blocks changed (heights, or patterns whose patches the mesher made again): their meshes are
    /// rebuilt with the next batch, at the level they want; what was built of them before is stale. Returns how many were
    /// not waiting for a rebuild yet.
    /// </summary>
    public int Changed(IEnumerable<int> blocks)
    {
        version++;
        int added = 0;
        foreach (int b in blocks)
        {
            changedAt[b] = version;
            if (dirty.Add(b)) added++;
            for (int l = 0; l < chain.Count; l++) Drop((b, l));
        }
        return added;
    }

    /// <summary>
    /// One frame on the main thread: takes the block levels built ahead, chooses the levels from the selection point, hands
    /// back a finished batch (its <see cref="Batch.Applied"/> jobs to put in place, the dropped ones' outputs to free) and
    /// starts the next. With <c>sync</c> (the first picture) every block gets its wanted level at once and the batch is
    /// waited for.
    /// </summary>
    public IReadOnlyList<Batch> Step(Vector2 eye, bool sync)
    {
        TakeBuilt();
        selector.Update(eye);
        var want = selector.Levels;
        var applied = new List<Batch>(1);
        if (batch is { Work.IsCompleted: true } || (sync && batch is not null)) applied.Add(Complete(batch!));
        if (batch is null && Plan(want, sync) is { } next)
        {
            batch = next;
            Start(next, urgent: sync);
            if (sync) applied.Add(Complete(next));
        }
        // ahead of need: the next finer dense level when a block is close to its band
        var grid = mesher.Grid;
        if (!chain.Faithful)
            for (int b = 0; b < grid.Count; b++)
            {
                int w = want[b];
                if (w > 0 && chain.Resolutions[w - 1] > 4
                    && grid.NearestDistance(b, eye) < chain.BandEnds[w - 1] + TerrainLodChain.Hysteresis)
                    Request(b, w - 1);
            }
        Evict(want);
        return applied;
    }

    /// <summary>
    /// Waits for every work under way (a map closing, a setting rebuilding the terrain): Godot's pool needs every task
    /// waited for.
    /// </summary>
    public void Close()
    {
        batch?.Work?.Finish();
        batch = null;
        foreach (var w in requests) w.Finish();
        requests.Clear();
        while (built.TryDequeue(out _)) { }
        building.Clear();
        cache.Clear();
        denseKeys.Clear();
        recent.Clear();
        recentNodes.Clear();
        keptBytes = 0;
    }

    // the original's levels (the fine grid and coarser) are the budgeted ones; the dense levels are kept by Evict's rule
    bool Budgeted(int level) => chain.Resolutions[level] <= TerrainLayer.FineResolution;

    // a built level of a block whose ground has not changed since it was planned goes into the cache: a dense one always (Evict
    // keeps the ones near need), one of the original's as the most recently used within the budget
    void Keep(TerrainBlockMesh m)
    {
        var key = (m.Block, m.Level);
        if (!Budgeted(m.Level))
        {
            cache[key] = m;
            denseKeys.Add(key);
            return;
        }
        if (budget <= 0 || m.Bytes > budget) return;
        Drop(key);
        cache[key] = m;
        recentNodes[key] = recent.AddLast(key);
        keptBytes += m.Bytes;
        Trim();
    }

    // a kept level taken by a batch becomes the most recently used
    void Touch((int, int) key)
    {
        if (!recentNodes.TryGetValue(key, out var node)) return;
        recent.Remove(node);
        recent.AddLast(node);
    }

    void Drop((int, int) key)
    {
        if (!cache.Remove(key, out var m)) return;
        if (denseKeys.Remove(key)) return;
        if (!recentNodes.Remove(key, out var node)) return;
        recent.Remove(node);
        keptBytes -= m.Bytes;
    }

    // the least recently used of the original's levels go until the rest fits the budget
    void Trim()
    {
        while (keptBytes > budget && recent.First is { } oldest) Drop(oldest.Value);
    }

    // the block levels built ahead of need: kept unless their block changed since they were requested
    void TakeBuilt()
    {
        for (int i = requests.Count - 1; i >= 0; i--)
            if (requests[i].IsCompleted)
            {
                requests[i].Finish();
                requests.RemoveAt(i);
            }
        while (built.TryDequeue(out var b))
        {
            building.Remove((b.Block, b.Level));
            if (b.Failed is not null)
            {
                failed.Add((b.Block, b.Level));
                Failure ??= b.Failed;
                continue;
            }
            if (changedAt[b.Block] > b.Version) continue;
            Keep(b.Mesh!);
            counters = counters with { Built = counters.Built + 1 };
        }
    }

    bool SingleAt(IReadOnlyList<int> levels, int block) => levels[block] >= 0 && chain.Resolutions[levels[block]] > 4;

    /// <summary>
    /// The region of a block.
    /// </summary>
    public int RegionOf(int block)
    {
        var grid = mesher.Grid;
        int bx = block % grid.Columns, by = block / grid.Columns;
        return by / regionBlocks * RegionsX + bx / regionBlocks;
    }

    // a block's drawn state: its level, its stitch bits and the levels of the neighbours it stitches to
    long Signature(int b, int[] levels, int[] masks)
    {
        long sig = levels[b] * 16L + masks[b];
        for (int s = 0; s < 4; s++)
        {
            int n = mesher.Grid.Neighbour(b, s);
            sig = sig * 8 + ((masks[b] & (1 << s)) != 0 && n >= 0 ? levels[n] + 1 : 0);
        }
        return sig;
    }

    /// <summary>
    /// The level a block can show: the wanted one when built, cheap enough to build with the batch (the original's levels)
    /// or when the block's ground changed (it keeps its level: no coarser stand-in that would pop); else the next coarser one
    /// while the wanted one is built ahead. <c>sync</c> takes every level.
    /// </summary>
    int Target(int block, int want, bool sync)
    {
        for (int l = want; l < chain.Count; l++)
        {
            if (sync || cache.ContainsKey((block, l)) || chain.Resolutions[l] <= 4 || dirty.Contains(block)) return l;
            Request(block, l);
        }
        return chain.Count - 1;
    }

    /// <summary>
    /// The next batch: the levels to show, their stitching, and the regions and blocks whose meshes change; null when
    /// nothing does.
    /// </summary>
    Batch? Plan(IReadOnlyList<int> want, bool sync)
    {
        var grid = mesher.Grid;
        var levels = new int[grid.Count];
        for (int b = 0; b < levels.Length; b++) levels[b] = Target(b, want[b], sync);
        var masks = new int[grid.Count];
        TerrainLayer.StitchMasks(grid, chain, levels, masks);
        var sigs = new long[grid.Count];
        var regionsDirty = new SortedSet<int>();
        var nearDirty = new SortedSet<int>();
        for (int b = 0; b < grid.Count; b++)
        {
            sigs[b] = Signature(b, levels, masks);
            if (sigs[b] == signature[b] && !dirty.Contains(b)) continue;
            bool wasNear = SingleAt(shown, b), isNear = SingleAt(levels, b);
            // a near block rebuilds its region's near mesh; one joining or leaving the near blocks rebuilds both
            if (isNear || wasNear) nearDirty.Add(RegionOf(b));
            if (!(isNear && wasNear)) regionsDirty.Add(RegionOf(b));
        }
        if (regionsDirty.Count + nearDirty.Count == 0) return null;
        var next = new Batch { Levels = levels, Stitch = masks, Signatures = sigs, PlannedAt = version };
        // the changed blocks are rebuilt by this batch; a change after this point marks them again
        next.Dirty.AddRange(dirty);
        dirty.Clear();
        int reused = 0, rebuilt = 0;
        TerrainBlockMesh? Kept(int b)
        {
            if (!cache.TryGetValue((b, levels[b]), out var m))
            {
                rebuilt++;
                return null;
            }
            Touch((b, levels[b]));
            reused++;
            return m;
        }
        void AddJob(int r, bool nearPart)
        {
            var job = new Job { Region = r, Near = nearPart };
            int cx = r % RegionsX, cy = r / RegionsX;
            for (int by = cy * regionBlocks; by < Math.Min(grid.Rows, (cy + 1) * regionBlocks); by++)
                for (int bx = cx * regionBlocks; bx < Math.Min(grid.Columns, (cx + 1) * regionBlocks); bx++)
                {
                    int b = by * grid.Columns + bx;
                    if (SingleAt(levels, b) == nearPart) job.Members.Add((b, levels[b], Kept(b)));
                }
            next.Jobs.Add(job);
        }
        foreach (int r in regionsDirty) AddJob(r, false);
        foreach (int r in nearDirty) AddJob(r, true);
        counters = counters with { Reused = counters.Reused + reused, Rebuilt = counters.Rebuilt + rebuilt };
        return next;
    }

    // a batch's work on the workers, one item per job: the missing block levels, the merged surfaces, the caller's meshes
    void Start(Batch b, bool urgent)
    {
        b.Started = System.Diagnostics.Stopwatch.GetTimestamp();
        b.Work = workers.Start("terrain rebuild", b.Jobs.Count, j =>
        {
            long t0 = System.Diagnostics.Stopwatch.GetTimestamp();
            for (long seen = Interlocked.Read(ref b.FirstItem); t0 < seen; seen = Interlocked.Read(ref b.FirstItem))
                if (Interlocked.CompareExchange(ref b.FirstItem, t0, seen) == seen) break;
            try
            {
                var job = b.Jobs[j];
                var meshes = new List<TerrainBlockMesh>(job.Members.Count);
                foreach (var (block, level, mesh) in job.Members)
                {
                    var m = mesh ?? mesher.BuildBlock(block, chain, level);
                    if (mesh is null) b.Built.Add(m);
                    meshes.Add(m);
                }
                job.Surfaces = mesher.Merge(job.Region, meshes, x => b.Stitch[x], x => b.Levels[x], chain);
                if (finish is not null) job.Output = finish(job, job.Surfaces);
            }
            catch (Exception e) { b.Failed ??= e; }
            long t1 = System.Diagnostics.Stopwatch.GetTimestamp();
            for (long seen = Interlocked.Read(ref b.LastItem); t1 > seen; seen = Interlocked.Read(ref b.LastItem))
                if (Interlocked.CompareExchange(ref b.LastItem, t1, seen) == seen) break;
        }, urgent);
    }

    /// <summary>
    /// A finished batch on the main thread: a region with a block whose ground changed after the batch was planned is
    /// dropped whole (its region and near meshes; its blocks keep their drawn state and are planned again); the rest takes
    /// the levels and stitches it was made for. The built block levels are kept unless stale.
    /// </summary>
    Batch Complete(Batch b)
    {
        b.Work?.Finish();
        batch = null;
        b.Milliseconds = System.Diagnostics.Stopwatch.GetElapsedTime(b.Started).TotalMilliseconds;
        b.WorkMilliseconds = b.LastItem > b.FirstItem
            ? (b.LastItem - b.FirstItem) * 1000.0 / System.Diagnostics.Stopwatch.Frequency : 0;
        // the levels built from ground that did not change since the batch was planned are kept (the original's within the
        // budget)
        foreach (var m in b.Built)
            if (changedAt[m.Block] <= b.PlannedAt) Keep(m);
        if (b.Failed is not null)
        {
            // nothing of it is shown; its blocks are planned again
            foreach (var job in b.Jobs) job.Dropped = true;
            foreach (int d in b.Dirty) dirty.Add(d);
            return b;
        }
        var stale = new HashSet<int>();
        foreach (var job in b.Jobs)
            foreach (var (block, _, _) in job.Members)
                if (changedAt[block] > b.PlannedAt) stale.Add(job.Region);
        var dropped = new HashSet<int>();
        foreach (var job in b.Jobs)
        {
            if (!stale.Contains(job.Region)) continue;
            job.Dropped = true;
            foreach (var (block, _, _) in job.Members) dropped.Add(block);
        }
        // a region's blocks that took no part in its jobs (a near block whose region mesh was not rebuilt) keep their state too
        foreach (int d in b.Dirty) if (stale.Contains(RegionOf(d))) { dirty.Add(d); dropped.Add(d); }
        for (int blk = 0; blk < shown.Length; blk++)
        {
            if (dropped.Contains(blk) || stale.Contains(RegionOf(blk))) { signature[blk] = -1; continue; }
            shown[blk] = b.Levels[blk];
            stitch[blk] = b.Stitch[blk];
            signature[blk] = b.Signatures[blk];
        }
        int applied = b.Jobs.Count(j => !j.Dropped);
        // the dense levels dropped with a stale region are built again with its next batch
        counters = counters with
        {
            Batches = counters.Batches + 1, Meshes = counters.Meshes + applied, Dropped = counters.Dropped + stale.Count,
            GroundBatches = counters.GroundBatches + (b.Dirty.Count > 0 ? 1 : 0),
            GroundMilliseconds = counters.GroundMilliseconds + (b.Dirty.Count > 0 ? b.WorkMilliseconds : 0),
        };
        return b;
    }

    /// <summary>
    /// The first exception a block level built ahead threw, if any (the level is not asked for again; the batch builds it
    /// when the block needs it).
    /// </summary>
    public Exception? Failure { get; private set; }

    void Request(int block, int level)
    {
        if (cache.ContainsKey((block, level)) || failed.Contains((block, level)) || !building.Add((block, level))) return;
        int at = version;
        requests.Add(workers.Start("terrain level", 1, _ =>
        {
            try { built.Enqueue((at, block, level, mesher.BuildBlock(block, chain, level), null)); }
            catch (Exception e) { built.Enqueue((at, block, level, null, e)); }
        }, urgent: false));
    }

    /// <summary>
    /// Keeps the built dense levels (finer than the fine grid) a block may show soon: the wanted one and one level to either
    /// side; the rest are dropped. The original's levels stay within their budget (<see cref="CacheBudget"/>).
    /// </summary>
    void Evict(IReadOnlyList<int> want)
    {
        List<(int, int)>? drop = null;
        foreach (var (block, level) in denseKeys)
        {
            int w = want[block];
            if (level < w - 1 || level > w + 1) (drop ??= new()).Add((block, level));
        }
        if (drop is null) return;
        foreach (var k in drop) Drop(k);
    }
}
