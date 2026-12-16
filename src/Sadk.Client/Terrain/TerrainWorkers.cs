using Godot;

namespace Core.Game.Rendering.Terrain;

/// <summary>
/// Runs the renderer's ground work off the main thread (docs/remake/renderer.md §10.2, §13; sim-boundary.md §4.3: CPU-heavy
/// presentation work runs on worker threads and is applied on the main thread): the terrain's baked normals, the ground decals'
/// pictures, the plots' cover, the ground occlusion: Godot's <c>WorkerThreadPool</c> (<see cref="GodotTerrainWorkers"/>).
/// </summary>
public interface ITerrainWorkers
{
    /// <summary>
    /// Starts <c>count</c> items of work, each called once with its index on some worker. <c>urgent</c> work is waited for
    /// on the main thread; the rest is background work that must leave the engine's own short tasks and the main thread their
    /// cores.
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
/// <see cref="ITerrainWorkers"/> on Godot's <c>WorkerThreadPool</c> (renderer.md §10.4; Godot-first): each work is a group
/// task. The terrain's background work runs at low priority, so it never holds the threads the engine's own short tasks
/// wait for, and leaves the main thread its core; only the first picture, which the main thread waits for, runs at high
/// priority on every thread.
/// </summary>
public sealed partial class GodotTerrainWorkers : ITerrainWorkers
{
    /// <summary>
    /// The one the renderer's layers share (it holds no state of its own).
    /// </summary>
    public static GodotTerrainWorkers Shared { get; } = new();

    // the works started and not yet waited for, and the node whose leaving the tree (the program's end) waits for them
    readonly HashSet<Work> open = new();
    Node? atExit;

    public ITerrainWork Start(string name, int count, Action<int> item, bool urgent)
    {
        if (count <= 0) return new Work(this, -1, finished: true);
        var work = new Work(this, WorkerThreadPool.AddGroupTask(Callable.From(item), count, -1, urgent, name));
        lock (open)
        {
            open.Add(work);
            if (atExit is null && Engine.GetMainLoop() is SceneTree tree)
            {
                atExit = new AtExit(this) { Name = "TerrainWorkersAtExit" };
                tree.Root.CallDeferred(Node.MethodName.AddChild, atExit);
            }
        }
        return work;
    }

    /// <summary>
    /// Waits for every work started and not yet waited for: Godot's pool reports a group task nobody waited for when the
    /// program ends (<c>Pages in use exist at exit in PagedAllocator: WorkerThreadPool::Group</c>), and a layer that goes with
    /// the program (a rebuild under way, a job let go) no longer polls its work. Called when the scene tree goes.
    /// </summary>
    public void FinishAll()
    {
        Work[] left;
        lock (open) left = open.ToArray();
        foreach (var work in left) work.Finish();
    }

    sealed partial class AtExit(GodotTerrainWorkers workers) : Node
    {
        public override void _ExitTree() => workers.FinishAll();
    }

    sealed class Work(GodotTerrainWorkers workers, long id, bool finished = false) : ITerrainWork
    {
        public bool IsCompleted => finished || WorkerThreadPool.IsGroupTaskCompleted(id);

        public void Finish()
        {
            // once per task: the owner and the program's end may both come here
            lock (this)
            {
                if (finished) return;
                WorkerThreadPool.WaitForGroupTaskCompletion(id);
                finished = true;
            }
            lock (workers.open) workers.open.Remove(this);
        }
    }
}

/// <summary>
/// One piece of background work with a result on the renderer's workers (<see cref="ITerrainWorkers"/>: Godot's
/// <c>WorkerThreadPool</c> at low priority in the game), polled from the main thread: the terrain's baked normals, the ground
/// decals' pictures, the plot cover and the ground occlusion run this way, so all of the renderer's background work shares one pool
/// and leaves the engine's own tasks and the main thread their cores.
/// <code><![CDATA[
/// job = WorkerJob<Image>.Start(GodotTerrainWorkers.Shared, "bake", () => Bake());
/// // every frame:
/// if (job is { IsCompleted: true } done) { job = null; if (done.Error is null) Use(done.Result); }
/// ]]></code>
/// A job no longer wanted is let go with <see cref="Abandon"/>, so the pool can release it once it has run (Godot's pool needs
/// every task waited for once).
/// </summary>
public sealed class WorkerJob<T>
{
    // jobs let go before they ran out, released once they have (on the main thread, with the next job's start or poll)
    static readonly List<ITerrainWork> abandoned = new();
    ITerrainWork work = null!;
    T result = default!;
    Exception? error;
    bool finished;

    WorkerJob() { }

    /// <summary>
    /// Starts <paramref name="run"/> on a worker; an exception it throws is the job's <see cref="Error"/>.
    /// </summary>
    public static WorkerJob<T> Start(ITerrainWorkers workers, string name, Func<T> run, bool urgent = false)
    {
        Sweep();
        var job = new WorkerJob<T>();
        job.work = workers.Start(name, 1, _ =>
        {
            try { job.result = run(); }
            catch (Exception e) { job.error = e; }
        }, urgent);
        return job;
    }

    /// <summary>
    /// Whether the work has run (then it is released, and its result or error may be read).
    /// </summary>
    public bool IsCompleted
    {
        get
        {
            if (finished) return true;
            if (!work.IsCompleted) return false;
            work.Finish();
            finished = true;
            Sweep();
            return true;
        }
    }

    /// <summary>
    /// What the work threw, or null; read once it is completed.
    /// </summary>
    public Exception? Error => IsCompleted ? error : null;

    /// <summary>
    /// The work's result; read once it is completed without an error.
    /// </summary>
    public T Result => IsCompleted ? result : throw new InvalidOperationException("the work has not run yet");

    /// <summary>
    /// Waits for the job to run out (a map closing: Godot's pool wants every task waited for, also at exit).
    /// </summary>
    public void Wait()
    {
        if (finished) return;
        work.Finish();
        finished = true;
    }

    /// <summary>
    /// The result is not wanted any more: the work runs out and is released then.
    /// </summary>
    public void Abandon()
    {
        if (finished) return;
        finished = true;
        abandoned.Add(work);
    }

    static void Sweep()
    {
        for (int i = abandoned.Count - 1; i >= 0; i--)
        {
            if (!abandoned[i].IsCompleted) continue;
            abandoned[i].Finish();
            abandoned.RemoveAt(i);
        }
    }
}
