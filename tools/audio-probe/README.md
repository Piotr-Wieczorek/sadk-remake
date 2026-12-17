# Audio probe: gaps in the music under load

Issue #3: does the music break while a map loads, and if so, why? The probe plays a constant 440 Hz tone the way the game
plays music: an `AudioStreamPlayer` on a `Music` bus, its Ogg Vorbis held in memory through
`AudioStreamOggVorbis.LoadFromBuffer` and decoded on Godot's mixing thread. It runs the load's phases one after another and
logs each on one clock. The tone is recorded at the operating system's output, from a PulseAudio null sink's monitor, and
not from a Godot bus, because a bus capture misses the device's underruns. The analysis lists every gap of the recording on
the log's clock, so each gap can be matched to the phase that caused it.

```sh
tools/audio-probe/run.sh <Godot .NET editor binary> [run name] [cpu list]
tools/audio-probe/run.sh ~/godot/Godot_v4.7.2-stable_mono_linux.x86_64 two-cores 0-1
```

It needs PulseAudio, or PipeWire's pulse server, with `pactl` and `parecord`. It also needs `sox`, `dotnet`, and the
Godot .NET editor of the version `GODOT_SDK` names (4.7.2 by default). It works in a scratch folder (`PROBE_DIR`, by
default `/tmp/sadk-audio-probe`). It makes the Godot project there, so the repository holds no third Godot project. It
loads a null sink named `probe` and plays into it through `PULSE_SINK`; the default sink is left alone. The cpu list
runs Godot under `taskset`, which also limits Godot's audio thread: a machine with fewer cores.

## The phases (`Probe.cs`)

1. A hard cut of 150 ms, 4 s after the start. This is the anchor: the recording is aligned on its silence. Godot's
   output starts a varying 0.5 to 1.5 s after `_Ready`, so the tone's onset does not tell the clock.
2. The load as it was before `ParallelWork`'s scheduler: three overlapping `Parallel.For` loops on the default scheduler
   and a 3 s world build on `Task.Run`.
3. The same load on one scheduler of `ProcessorCount − 2` threads, as `ParallelWork` runs it.
4. A heap of 4 million small objects, then a blocking, compacting full collection on the main thread, as
   `MemorySweep` runs it.
5. The main thread asleep for 300 ms: a long frame.
6. A hard cut of 150 ms. This is what `AudioService.Replace` did at a change of mod set before the music was handed
   over. It is the positive control, and the check of the alignment.

## The analysis (`Analyze.cs`)

The analysis finds two kinds of event:

- **Silence**: a 1 ms window whose peak is under a fifth of the tone's amplitude.
- **Click**: a sample where the recording stops being a sine, so x[n+1] ≠ 2cos(ω) x[n] − x[n−1]. The threshold is 20
  times the 99.9th percentile of the first idle second.

Events less than 20 ms apart are merged into one gap. Each gap is printed with its time on the log's clock and the last
phase logged before it. The `check:` line compares the recorded last cut with the logged one. A result whose check
failed is not aligned.

## Results on the CI runner (2026-12-17)

The runner was a 4-core Linux VM with PulseAudio and Godot 4.7.2: 34.8 ms output latency, `run/max_fps=60`. There were
five runs: two on all 4 cores, two under `taskset` on 2 cores, and one on 1 core.

- **The load:** no gap in any run, with or without the limit. On 1 core, Godot's mixing thread shared a single core
  with the main thread, three loops and the build, and it still kept up.
- **The full collection:** no gap. It took 260 to 275 ms.
- **The main thread asleep for 300 ms:** no gap.
- **The two cuts:** found in every run, 143 to 166 ms of silence. The recorded last cut was 0 to 8 ms from the logged
  one.
- **Load time with the limit:** 3.6 s instead of 3.0 s on 4 cores, and 4.9 s instead of 3.0 s on 2 cores. In the probe,
  the build and the loops overlap. In the game, the loops start after the build.

What the runner cannot show: Windows' audio path (WASAPI) and its scheduler, a real load (I/O, GPU uploads, Godot's
shader compilation on its own worker pool), and a desktop under other load.
