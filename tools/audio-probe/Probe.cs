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
//   two fades of the music's volume as MusicPlayer runs them (AudioMath.Fade.cs of the game, copied in by run.sh), 255 to
//   63 and back at 256 steps a second, each with the main thread asleep for 300 ms a quarter of a second into the fade:
//   one by the original's rule (the step is the frame's whole time), one by the remake's (AudioMath.FadeStep);
//   a hard cut of 150 ms (what AudioService.Replace did at a change of mod set before), the check of the alignment.
// PROBE_CAPTURE=godot records the Master bus with an AudioEffectRecord into res://rec.wav (for a machine without PulseAudio;
// run.sh says what it misses).
public partial class Probe : Node
{
    static readonly Stopwatch clock = Stopwatch.StartNew();
    static double Now => clock.Elapsed.TotalMilliseconds;
    static readonly List<string> log = new();
    static void Log(string what) { lock (log) log.Add($"{Now:0.0}\t{what}"); }

    AudioStreamPlayer player = null!;
    AudioEffectRecord? record;
    static int MaxThreads => Math.Max(1, System.Environment.ProcessorCount - 2);
    static readonly TaskScheduler limited = new ConcurrentExclusiveSchedulerPair(TaskScheduler.Default, MaxThreads).ConcurrentScheduler;
    static object? keep;

    public override void _Ready()
    {
        int bus = AudioServer.BusCount;
        AudioServer.AddBus();
        AudioServer.SetBusName(bus, "Music");
        player = new AudioStreamPlayer { Stream = Tone(), Bus = "Music" };
        AddChild(player);
        Log($"info\tcores {System.Environment.ProcessorCount}, cap {MaxThreads}, driver {AudioServer.GetDriverName()}, mix rate {AudioServer.GetMixRate()}, output latency {AudioServer.GetOutputLatency() * 1000:0.0} ms");
        if (System.Environment.GetEnvironmentVariable("PROBE_CAPTURE") == "godot")
        {
            record = new AudioEffectRecord { Format = AudioStreamWav.FormatEnum.Format16Bits };
            AudioServer.AddBusEffect(0, record);
            record.SetRecordingActive(true);
            Log("record\tstart (the Master bus)");
        }
        player.Play();
        Log("tone\tplay");
        _ = Task.Run(Script);
    }

    // the tone: the game's way (Ogg Vorbis held in memory, decoded on the mixing thread) when run.sh could make it with sox,
    // else 120 s of the same tone as 16-bit PCM (the fades do not depend on the stream's kind)
    static AudioStream Tone()
    {
        var ogg = ProjectSettings.GlobalizePath("res://tone.ogg");
        if (System.IO.File.Exists(ogg))
        {
            var stream = AudioStreamOggVorbis.LoadFromBuffer(System.IO.File.ReadAllBytes(ogg));
            stream.Loop = true;
            return stream;
        }
        const int rate = 44100, seconds = 120;
        var pcm = new byte[rate * seconds * 4];
        for (int i = 0; i < rate * seconds; i++)
        {
            short v = (short)(0.5 * 32767 * Math.Sin(2 * Math.PI * 440 * i / rate));
            BitConverter.TryWriteBytes(pcm.AsSpan(4 * i), v);
            BitConverter.TryWriteBytes(pcm.AsSpan(4 * i + 2), v);
        }
        Log("tone\tpcm (no tone.ogg)");
        return new AudioStreamWav { Data = pcm, Format = AudioStreamWav.FormatEnum.Format16Bits, MixRate = rate, Stereo = true, LoopMode = AudioStreamWav.LoopModeEnum.Forward, LoopEnd = rate * seconds };
    }

    // the music's fade, as MusicPlayer.Update runs it: 0 none, 1 the original's step (the frame's whole time), 2 the remake's;
    // by the frame's real time, as the game's AudioService takes it from PresentationClock (Godot's own delta is at most
    // max_physics_steps_per_frame physics ticks, about 148 ms, however long the frame)
    int fadeRule;
    float current = 255, target = 255;
    double lastFrame = -1;

    void Fade(float dt)
    {
        if (fadeRule == 0) return;
        float step = fadeRule == 1 ? dt : Sadk.Presentation.Audio.AudioMath.FadeStep(dt);
        float before = current;
        current = Sadk.Presentation.Audio.AudioMath.Ramp(current, target, Sadk.Presentation.Audio.AudioMath.MusicRamp, step);
        float gain = Sadk.Presentation.Audio.AudioMath.MusicGain(current);
        player.VolumeDb = gain > 0 ? Mathf.LinearToDb(gain) : -80f;
        if (Math.Abs(current - before) > 20) Log($"fade\tstep of {current - before:0.0} volume steps in a frame of {dt * 1000:0} ms");
    }

    // the phases run on a thread of their own; the ones that must stall the main thread ask it to
    volatile int mainAction; // 1: collect, 2: block 300 ms, 3: hard cut, 9: quit
    readonly SemaphoreSlim mainDone = new(0);

    void OnMain(int action) { mainAction = action; mainDone.Wait(); }

    public override void _Process(double delta)
    {
        if (delta > 0.05) Log($"frame\tlong frame {delta * 1000:0} ms");
        double now = Now;
        Fade(lastFrame < 0 ? (float)delta : (float)((now - lastFrame) / 1000));
        lastFrame = now;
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
            case 5: fadeRule = 1; target = 63; break;
            case 6: fadeRule = 2; target = 63; break;
            case 7: target = 255; break;
            case 9:
                if (record is not null)
                {
                    record.SetRecordingActive(false);
                    record.GetRecording().SaveToWav(ProjectSettings.GlobalizePath("res://rec.wav"));
                }
                System.IO.File.WriteAllLines(ProjectSettings.GlobalizePath("res://phases.log"), log);
                GetTree().Quit();
                break;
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
            // the fades, each with a stall of the main thread a quarter of a second in
            foreach (var (rule, action) in new[] { ("fade-original", 5), ("fade-remake", 6) })
            {
                Log($"{rule}\tstart (255 to 63 at 256 a second, {(action == 5 ? "the step the frame's whole time" : "the step bounded by AudioMath.FadeStep")})");
                OnMain(action);
                await Task.Delay(250);
                OnMain(2);
                await Task.Delay(1500);
                OnMain(7);
                await Task.Delay(1500);
                Log($"{rule}\tend");
                await Task.Delay(500);
            }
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
