namespace Sadk.Presentation.Rendering;

/// <summary>
/// The threads the presentation's background work takes together while a map loads and a match runs: the parallel loops (the
/// terrain's normals and bakes, the shore field, the ground occlusion, the terrain's level of detail, the streets' lays) and
/// the world's build (<see cref="Run{T}"/>). They share one scheduler that runs at most <see cref="MaxThreads"/> of their
/// tasks at once, every core but two: the two left are for the threads that must keep running, the main thread's frame and
/// Godot's audio mixing thread, which decodes the streamed music (issue #3).
/// <para>
/// The limit holds for all of them together, not per loop: two loops that overlap share the same <see cref="MaxThreads"/>.
/// A thread that starts a loop does not run its bodies itself; it waits while the scheduler's threads do. A loop started
/// inside a task of the scheduler (a loop nested in a loop) runs its bodies inline on that task's thread, so nesting cannot
/// deadlock. What can: a task of the scheduler that blocks on work queued behind it on the same scheduler without waiting
/// for that task itself (an <c>await</c> continuation of code that captured the scheduler); <see cref="Run{T}"/> hides the
/// scheduler from the work it runs for that reason. Not limited: Godot's own worker pool (shader compilation, the terrain's
/// group tasks of <c>GodotTerrainWorkers</c>), the editor's and the converter's loops.
/// </para>
/// </summary>
public static class ParallelWork
{
    /// <summary>
    /// The threads the presentation's background work takes at once: <see cref="Environment.ProcessorCount"/> − 2, at least 1.
    /// </summary>
    public static int MaxThreads { get; } = Math.Max(1, Environment.ProcessorCount - 2);

    /// <summary>
    /// The one scheduler of all of it: the concurrent half of a <see cref="ConcurrentExclusiveSchedulerPair"/> over the thread
    /// pool, limited to <see cref="MaxThreads"/>.
    /// </summary>
    public static TaskScheduler Scheduler { get; } =
        new ConcurrentExclusiveSchedulerPair(TaskScheduler.Default, MaxThreads).ConcurrentScheduler;

    /// <summary>
    /// The options every <see cref="Parallel.For(int, int, ParallelOptions, Action{int})"/> of the presentation passes: one
    /// shared instance on <see cref="Scheduler"/>, so a loop allocates nothing for them.
    /// </summary>
    public static ParallelOptions Options { get; } = new() { TaskScheduler = Scheduler };

    /// <summary>
    /// A long piece of work on <see cref="Scheduler"/> (the world's build): it holds one of the <see cref="MaxThreads"/> while
    /// it runs. The scheduler is hidden from the work (<see cref="TaskCreationOptions.HideScheduler"/>): code inside it that
    /// starts tasks or loops of its own without naming a scheduler, or awaits and then blocks (the map script's compilation
    /// blocks on Roslyn's analysers), gets the thread pool's, so nothing of it queues behind the slot the work itself holds.
    /// With one thread (<see cref="MaxThreads"/> = 1, two or three cores) the presentation's loops wait while it runs.
    /// </summary>
    public static Task<T> Run<T>(Func<T> work) =>
        Task.Factory.StartNew(work, CancellationToken.None, TaskCreationOptions.DenyChildAttach | TaskCreationOptions.HideScheduler, Scheduler);
}
