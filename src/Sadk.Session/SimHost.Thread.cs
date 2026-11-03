using System.Diagnostics;
using System.Runtime.ExceptionServices;

namespace Sadk.Session;

/// <remarks>
/// <para>
/// The ticks on a thread of their own (docs/remake/sim-boundary.md §4.3; the maintainer's decision 2026-10-18, the handoff
/// 2026-11-03). The world belongs to one thread at a time and changes hands only between two ticks: the main thread holds it
/// from the end of one frame's drawing (<see cref="EndDraw"/>) to the start of the next one's (<see cref="BeginDraw"/>), so
/// input, the interface, the frame's updates and the tick records' consumers read it as before; while Godot draws, the
/// simulation thread runs the frame's due ticks. A tick is never cut, and the order of the work inside the simulation is
/// the one the synchronous driver has, so the checksums, saves and command logs do not depend on the thread. What changes is
/// when a tick is shown: the ticks of a frame's time are handed over with the next frame (<see cref="Advance"/>), one frame
/// later, with the clock they were taken at (<see cref="Clock"/>).
/// </para>
/// <para>
/// Commands submitted while the main thread holds the world run at once in the gap, as the synchronous driver runs them; a
/// save is written then too. When the drawing ends before the ticks are done, <see cref="EndDraw"/> waits for them, so a
/// frame is never slower than one that runs its ticks itself. A frame without a drawing (a minimised window) runs the last
/// frame's ticks in its <see cref="Advance"/>. An exception on the simulation thread is thrown again by the next
/// <see cref="Advance"/>. With the fences on (debug builds, tests) the world's thread guard
/// (<see cref="Sadk.Engine.Simulation.World.GuardThread"/>) follows the handoff, so a read of the world from the wrong thread
/// throws.
/// </para>
/// </remarks>
public sealed partial class SimHost
{
    Thread? simThread;
    readonly SemaphoreSlim go = new(0, 1), done = new(0, 1);
    bool threaded, running, ran;
    volatile bool stopping;
    int mainThread;
    double pendingSim, pendingReal;
    Exception? simFailure;
    SimClock shownClock;

    /// <summary>
    /// The simulation thread's stack: 16 MiB.
    /// </summary>
    public const int StackBytes = 16 << 20;

    /// <summary>
    /// Whether the ticks run on the simulation thread (<see cref="StartThread"/>).
    /// </summary>
    public bool Threaded => threaded;

    /// <summary>
    /// From now on the ticks run on a thread of their own; the calling thread is the main thread, the only one that may call
    /// the host and read the world afterwards. Called between two frames.
    /// </summary>
    public void StartThread()
    {
        if (threaded) return;
        if (advancing) throw new InvalidOperationException("the simulation thread starts between two frames");
        mainThread = Environment.CurrentManagedThreadId;
        shownClock = LiveClock;
        stopping = false;
        // a stack as large as a game's main thread has (the ticks ran there before; searches and fills may go deep)
        simThread = new Thread(Loop, StackBytes) { IsBackground = true, Name = "simulation" };
        threaded = true;
        if (options.Fences) world.GuardThread(mainThread);
        simThread.Start();
    }

    /// <summary>
    /// Waits for the ticks that run and ends the simulation thread; the host runs its ticks in <see cref="Advance"/> again.
    /// Ticks that ran but were not handed over yet are not published.
    /// </summary>
    public void StopThread()
    {
        if (!threaded) return;
        EndDraw();
        stopping = true;
        go.Release();
        simThread!.Join();
        simThread = null;
        threaded = false;
        ran = false;
        world.GuardThread(0);
    }

    void Loop()
    {
        while (true)
        {
            go.Wait();
            if (stopping) return;
            try
            {
                RunDue();
            }
            catch (Exception e)
            {
                simFailure = e;
            }
            finally
            {
                done.Release();
            }
        }
    }

    public void BeginDraw()
    {
        if (!threaded || running || ran || simFailure is not null) return;
        CheckMainThread();
        BeginBatch(pendingSim, pendingReal);
        pendingSim = pendingReal = 0;
        running = true;
        if (options.Fences) world.GuardThread(simThread!.ManagedThreadId);
        go.Release();
    }

    public double EndDraw()
    {
        if (!running) return 0;
        CheckMainThread();
        long start = Stopwatch.GetTimestamp();
        done.Wait();
        if (options.Fences) world.GuardThread(mainThread);
        running = false;
        ran = true;
        advancing = false;
        return Stopwatch.GetElapsedTime(start).TotalMilliseconds;
    }

    // a frame with the ticks on the simulation thread: the ticks that ran while the last frame was drawn, handed over with the
    // clock as they left it; the frame's own time waits for BeginDraw
    FrameTicks AdvanceThreaded(double simSeconds, double realSeconds)
    {
        EndDraw();
        if (simFailure is { } failure)
        {
            simFailure = null;
            ExceptionDispatchInfo.Capture(failure).Throw();
        }
        if (!ran)
        {
            // the first frame, or the last frame was not drawn: its time runs here
            BeginBatch(pendingSim, pendingReal);
            RunDue();
        }
        ran = false;
        var frame = Publish(batchTicks);
        shownClock = LiveClock;
        pendingSim = simSeconds;
        pendingReal = realSeconds;
        return frame;
    }

    /// <summary>
    /// The main thread takes the world back before it changes or writes it (a command, a save, the log's end): it waits for
    /// ticks that run. Another thread may not use the host.
    /// </summary>
    void TakeWorld()
    {
        if (!threaded) return;
        CheckMainThread();
        EndDraw();
    }

    void CheckMainThread()
    {
        if (Environment.CurrentManagedThreadId != mainThread)
            throw new InvalidOperationException($"the host was called on thread {Environment.CurrentManagedThreadId}; with the ticks on their own thread only the main thread {mainThread} calls it (sim-boundary.md §4.3)");
    }
}
