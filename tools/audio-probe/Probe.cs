using System.Diagnostics;
using Godot;

// The audio probe of tools/audio-probe (README.md; run.sh builds it as a Godot project of its own): the music path of the game
// (an AudioStreamPlayer on a Music bus, the Ogg Vorbis held in memory through LoadFromBuffer, decoded on Godot's mixing thread)
// playing a constant tone through the phases of a load, each logged on one clock (ms since the process's stopwatch):
//   a hard cut (the anchor the analysis aligns the recording on), 4 s after the start so Godot's output runs;
//   the load as before ParallelWork's scheduler: three overlapping Parallel.For loops on the default scheduler and a 3 s
//   world build on Task.Run; the same load on one scheduler of ProcessorCount − 2 threads (ParallelWork's);
//   a heap of 4 million small objects, then a blocking compacting full collection on the main thread (MemorySweep's);
//   the main thread asleep for 300 ms (a long frame);
//   a hard cut of 150 ms (what AudioService.Replace did at a change of mod set before), the check of the alignment.
public partial class Probe : Node
{
    static readonly Stopwatch clock = Stopwatch.StartNew();
    static double Now => clock.Elapsed.TotalMilliseconds;
    static readonly List<string> log = new();
    static void Log(string what) { lock (log) log.Add($"{Now:0.0}\t{what}"); }

    AudioStreamPlayer player = null!;
    static int MaxThreads => Math.Max(1, System.Environment.ProcessorCount - 2);
    static readonly TaskScheduler limited = new ConcurrentExclusiveSchedulerPair(TaskScheduler.Default, MaxThreads).ConcurrentScheduler;
    static object? keep;

    public override void _Ready()
    {
        int bus = AudioServer.BusCount;
        AudioServer.AddBus();
        AudioServer.SetBusName(bus, "Music");
        var stream = AudioStreamOggVorbis.LoadFromBuffer(System.IO.File.ReadAllBytes(ProjectSettings.GlobalizePath("res://tone.ogg")));
        stream.Loop = true;
        player = new AudioStreamPlayer { Stream = stream, Bus = "Music" };
        AddChild(player);
        Log($"info\tcores {System.Environment.ProcessorCount}, cap {MaxThreads}, driver {AudioServer.GetDriverName()}, mix rate {AudioServer.GetMixRate()}, output latency {AudioServer.GetOutputLatency() * 1000:0.0} ms");
        player.Play();
        Log("tone\tplay");
        _ = Task.Run(Script);
    }

    // the phases run on a thread of their own; the ones that must stall the main thread ask it to
    volatile int mainAction; // 1: collect, 2: block 300 ms, 3: hard cut, 9: quit
    readonly SemaphoreSlim mainDone = new(0);

    void OnMain(int action) { mainAction = action; mainDone.Wait(); }

    public override void _Process(double delta)
    {
        if (delta > 0.05) Log($"frame\tlong frame {delta * 1000:0} ms");
        int a = mainAction;
        if (a == 0) return;
        mainAction = 0;
        switch (a)
        {
            case 1:
            {
                Log("gc\tstart (main thread, full blocking compacting collection)");
                var sw = Stopwatch.StartNew();
                GC.Collect(2, GCCollectionMode.Forced, blocking: true, compacting: true);
                GC.WaitForPendingFinalizers();
                Log($"gc\tend ({sw.Elapsed.TotalMilliseconds:0} ms)");
                keep = null;
                break;
            }
            case 2: Log("block\tstart (main thread sleeps 300 ms)"); Thread.Sleep(300); Log("block\tend"); break;
            case 3: Log("cut\tstop (as StopAll + Reset at a set change before this branch)"); player.Stop(); break;
            case 4: player.Play(); Log("cut\tplay again"); break;
            case 9: System.IO.File.WriteAllLines(ProjectSettings.GlobalizePath("res://phases.log"), log); GetTree().Quit(); break;
        }
        mainDone.Release();
    }

    static void Spin(double ms) { var sw = Stopwatch.StartNew(); double x = 1; while (sw.Elapsed.TotalMilliseconds < ms) x = Math.Sqrt(x + 1.0001); if (x < 0) Log("x"); }

    // the load: three overlapping parallel loops (terrain, shore, occlusion) and the world build beside them
    static void Load(ParallelOptions options, Func<Action, Task> build)
    {
        var world = build(() => Spin(3000));
        var loops = Enumerable.Range(0, 3).Select(_ => Task.Run(() => Parallel.For(0, 4 * System.Environment.ProcessorCount, options, i => Spin(80)))).ToArray();
        Task.WaitAll(loops);
        world.Wait();
    }

    async Task Script()
    {
        try
        {
            await Task.Delay(4000);
            // the anchor: a hard cut the analysis aligns the recording on (the last cut checks the alignment)
            OnMain(3);
            await Task.Delay(150);
            OnMain(4);
            await Task.Delay(1500);
            Log("load-uncapped\tstart (default scheduler: 3 overlapping loops + world build on Task.Run)");
            Load(new ParallelOptions(), a => Task.Run(a));
            Log("load-uncapped\tend");
            await Task.Delay(2000);
            Log($"load-capped\tstart (one scheduler of {MaxThreads} threads for the 3 loops and the world build)");
            Load(new ParallelOptions { TaskScheduler = limited },
                a => Task.Factory.StartNew(a, CancellationToken.None, TaskCreationOptions.DenyChildAttach | TaskCreationOptions.HideScheduler, limited));
            Log("load-capped\tend");
            await Task.Delay(2000);
            // a heap like a loaded match's: many small objects, then the sweep's full collection on the main thread
            Log("alloc\tstart");
            var nodes = new List<object[]>(4_000_000);
            for (int i = 0; i < 4_000_000; i++) nodes.Add(new object[] { i, nodes.Count > 0 ? nodes[^1] : null! });
            keep = nodes; nodes = null!;
            Log("alloc\tend");
            await Task.Delay(1500);
            OnMain(1);
            await Task.Delay(1500);
            OnMain(2);
            await Task.Delay(1500);
            OnMain(3);
            await Task.Delay(150);
            OnMain(4);
            await Task.Delay(1500);
            Log("end");
            OnMain(9);
        }
        catch (Exception e) { Log("error\t" + e); OnMain(9); }
    }
}
