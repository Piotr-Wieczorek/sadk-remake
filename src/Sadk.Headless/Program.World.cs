using System.Diagnostics;
using Sadk.Engine.Assets;

namespace Sadk.Headless;

static partial class Program
{
    /// <summary>
    /// The low five bits of a cell's construction flags: the building size that fits, <c>ConstructionBits.Small</c> to
    /// <c>ConstructionBits.Ship</c> (map-resources.md §2.3, §3.5).
    /// </summary>
    const uint SizeBits = 0x1f;

    static int WorldCommand(Dictionary<string, string> opts)
    {
        string? load = opts.GetValueOrDefault("load") is { Length: > 0 } l ? l : null;
        var mapName = opts.GetValueOrDefault("map") is { Length: > 0 } m ? m
            : load is null ? throw new InvalidOperationException("--map=<name> or --load=<save> needed") : "";
        var (_, output) = Locate(opts);
        // the built-in base game (core.game) is always loaded; --enable adds mods
        var enabled = opts.TryGetValue("enable", out var list) ? list.Split(',', StringSplitOptions.RemoveEmptyEntries) : Array.Empty<string>();
        // with the mods of the map, a save's the ones of the map it was started from
        if (LoadModSetFor(opts, output, enabled, load is null ? mapName : MapOfSave(load)) is not { } loaded) return 1;
        mapName = MapName(mapName);
        int code;
        try
        {
            code = load is not null ? RunLoadedWorld(loaded.Set, loaded.Vfs, load, opts)
                : opts.ContainsKey("roundtrip") ? RunRoundTrip(loaded.Set, loaded.Vfs, mapName, opts)
                : RunWorld(loaded.Set, loaded.Vfs, mapName, opts);
        }
        catch (Exception e)
        {
            // a simulation that throws names the mods whose patches may have caused it (mod-surface.md §3.2 P10); the failure
            // itself goes on as before
            try
            {
                foreach (var line in loaded.Set.Blame(e).Lines) Console.Error.WriteLine(line);
            }
            catch (Exception x)
            {
                Console.Error.WriteLine($"the patchers of the failure could not be named: {x.Message}");
            }
            throw;
        }
        loaded.Set.Unload();
        loaded.Vfs.Dispose();
        return code;
    }

    /// <summary>
    /// The god players of <c>--god</c> (the local human) or <c>--god=&lt;slots&gt;</c> (<see cref="Sadk.Engine.Simulation.MatchSetups.GodPlayers"/>).
    /// </summary>
    static IReadOnlyList<int> God(Dictionary<string, string> opts, Sadk.Engine.Simulation.MatchSetup setup) =>
        opts.TryGetValue("god", out var g) ? Sadk.Engine.Simulation.MatchSetups.GodPlayers(g is { Length: > 0 } ? g : "true", setup.Slots) : Array.Empty<int>();

    /// <summary>
    /// The integer value of <c>--&lt;key&gt;=&lt;n&gt;</c>, <paramref name="fallback"/> when the option is missing or not a number.
    /// </summary>
    static int IntOption(Dictionary<string, string> opts, string key, int fallback) =>
        opts.TryGetValue(key, out var v) && int.TryParse(v, out var n) ? n : fallback;

    /// <summary>
    /// The unsigned integer value of <c>--&lt;key&gt;=&lt;n&gt;</c> (decimal or <c>0x</c> hex), <paramref name="fallback"/> when missing;
    /// throws <see cref="InvalidOperationException"/> when present and not a valid unsigned integer.
    /// </summary>
    static uint UIntOption(Dictionary<string, string> opts, string key, uint fallback)
    {
        if (!opts.TryGetValue(key, out var v)) return fallback;
        if (v.StartsWith("0x", StringComparison.OrdinalIgnoreCase))
            return uint.TryParse(v.AsSpan(2), System.Globalization.NumberStyles.HexNumber, System.Globalization.CultureInfo.InvariantCulture, out var hex)
                ? hex
                : throw new InvalidOperationException($"invalid --{key} value: {v}");
        return uint.TryParse(v, System.Globalization.NumberStyles.Integer, System.Globalization.CultureInfo.InvariantCulture, out var n)
            ? n
            : throw new InvalidOperationException($"invalid --{key} value: {v}");
    }

    /// <summary>
    /// The map package of <paramref name="mapName"/> and the setup of a free game on it: the map's own slots changed by
    /// <c>--slots</c>, <c>--resources</c>, <c>--reveal</c>, <c>--win</c>, <c>--victory</c> (a mod's victory condition by its name),
    /// <c>--seed</c> and <c>--god</c>.
    /// </summary>
    static (Sadk.Engine.Simulation.LoadedMap Map, Sadk.Engine.Simulation.MatchSetup Setup) BuildMatch(
        Sadk.Engine.Mods.ModSet set, VirtualFileSystem vfs, string mapName, Dictionary<string, string> opts)
    {
        var map = Sadk.Engine.Simulation.MatchMaps.Load(vfs, set.Registry, mapName);
        var setup = Sadk.Engine.Simulation.MatchSetups.ForMap(map, set.Registry, opts.GetValueOrDefault("slots")) with
        {
            StartResources = IntOption(opts, "resources", 2), RevealMap = opts.ContainsKey("reveal"), WinCondition = IntOption(opts, "win", 0),
            Victory = opts.GetValueOrDefault("victory") is { Length: > 0 } victory ? victory : null,
            GameSeed = UIntOption(opts, "seed", 0),
        };
        return (map, setup with { GodPlayers = God(opts, setup) });
    }

    /// <summary>
    /// The world's build and its report, in a frame of its own (the mods' code must not outlive it).
    /// </summary>
    [System.Runtime.CompilerServices.MethodImpl(System.Runtime.CompilerServices.MethodImplOptions.NoInlining)]
    static int RunWorld(Sadk.Engine.Mods.ModSet set, VirtualFileSystem vfs, string mapName, Dictionary<string, string> opts)
    {
        Sadk.Engine.Simulation.LoadedMap map;
        Sadk.Engine.Simulation.MatchSetup setup;
        try
        {
            (map, setup) = BuildMatch(set, vfs, mapName, opts);
        }
        catch (Exception e) when (e is IOException or InvalidDataException or FormatException)
        {
            Console.WriteLine($"error: {e.Message}");
            return 1;
        }
        var clock = Stopwatch.StartNew();
        var scriptLog = new List<string>();
        var scriptSource = set.MatchScripts is { } support ? map.ScriptSource(vfs, support, scriptLog.Add, AllowsMapCode(opts)) : null;
        var world = new Sadk.Engine.Simulation.World(set.Simulation!, setup, new Sadk.Engine.Simulation.WorldInputs(set.Registry, map.Map, scriptSource));
        long buildMs = clock.ElapsedMilliseconds;
        var options = Sadk.Session.SimHostOptions.For(set) with { Fences = true, Check = NoCheck(opts) };
        var host = new Sadk.Session.SimHost(world, new Sadk.Session.OfflineTransport(set.Simulation!.Commands), options);
        var messages = new MessageTally { TickSeconds = host.Clock.TickInterval };
        // the build's events are published with the first advance: run none and read them
        var built = host.Flush().Records.SelectMany(r => r.Events.ToArray()).ToList();
        Console.WriteLine($"map {map.Ref.Path}: {map.Map.Info.Name}, {map.Map.Width} × {map.Map.Height} cells, world part {map.Ref.ContentHash[..16]}…, " +
                          $"map type {setup.MapType}" + (map.Script is { } mapScript ? $", map script {mapScript.Name}" : ""));
        if (scriptSource is not null) PrintScriptEvents(-1, built);
        Console.WriteLine($"built in {buildMs} ms: tick {world.Tick}, unique id counter {world.Ids.Next} (the map stores {map.Map.UidCounter})");
        foreach (var rule in world.Rules.Rules) Console.WriteLine($"  rule {rule}");
        foreach (var g in built.OfType<Sadk.Engine.Simulation.EntityAdded>().GroupBy(e => e.Kind.Name).OrderBy(g => g.Key, StringComparer.Ordinal))
            Console.WriteLine($"  {g.Key,-12} {g.Count(),6} added{(g.Any(e => e.Reason != Sadk.Engine.Simulation.AddReason.Loaded) ? $" ({g.Count(e => e.Reason != Sadk.Engine.Simulation.AddReason.Loaded)} new)" : "")}");
        var names = new Dictionary<int, string>();
        foreach (var e in built)
            switch (e)
            {
                case Sadk.Engine.Simulation.PlayerAdded p:
                    names[p.Index] = $"player {p.Index}: kind {p.Kind}, {p.Tribe?.Key ?? "no tribe"}, colour {p.Colour}, team {p.Team}, \"{p.Name}\"";
                    break;
                case Sadk.Engine.Simulation.PlayerRenamed r when names.ContainsKey(r.Index):
                    names[r.Index] += $" → \"{r.Name}\"{(r.NameIsKey ? " (text key)" : "")}";
                    break;
            }
        foreach (var (_, line) in names.OrderBy(k => k.Key)) Console.WriteLine("  " + line);
        foreach (var w in world.BuildWarnings) Console.WriteLine($"  warning: {w}");
        // the placed buildings and flags, and per player its territory and construction flags
        foreach (var b in built.OfType<Sadk.Engine.Simulation.BuildingAdded>())
        {
            world.TryGet<Sadk.Engine.Simulation.IBuildingView>(b.Id, out var view);
            Console.WriteLine($"  building {b.Id}: {b.Type?.Key}, player {b.Owner}, anchor {b.Cell}, entrance {b.Entrance}, flag {view?.EntranceFlag}, " +
                              (view is { UnderConstruction: false } ? "completed" : $"site {view?.RemainingA}/{view?.RemainingB}"));
        }
        foreach (var f in built.OfType<Sadk.Engine.Simulation.EntityAdded>().Where(e => e.Kind == Sadk.Engine.Simulation.EntityKind.Flag))
            Console.WriteLine($"  flag {f.Id}: player {f.Owner}, cell {f.Cell}");
        if (world.Map is { } mv)
            foreach (var p in names.Keys.Order())
            {
                int owned = 0, flagCells = 0, military = 0;
                var sizes = new SortedDictionary<uint, int>();
                for (int y = 0; y < mv.Height; y++)
                    for (int x = 0; x < mv.Width; x++)
                    {
                        var c = new Sadk.Engine.Simulation.MapPos(x, y);
                        if (mv.Territory[y * mv.Width + x] == p) owned++;
                        uint f = mv.ConstructionFlagsAt(c, p);
                        if ((f & SizeBits) != 0) sizes[f & SizeBits] = sizes.GetValueOrDefault(f & SizeBits) + 1;
                        if ((f & Sadk.Engine.Simulation.ConstructionBits.Flag) != 0) flagCells++;
                        if ((f & Sadk.Engine.Simulation.ConstructionBits.Military) != 0) military++;
                    }
                Console.WriteLine($"  player {p}: territory {owned} cells; construction flags {string.Join(", ", sizes.Select(kv => $"{kv.Key}: {kv.Value}"))}; " +
                                  $"flag {flagCells}, military {military}");
            }
        Console.WriteLine($"net tick 0 check: {host.Log.Checksums[0].Value}");
        Console.WriteLine($"state hash: {world.ComputeStateHash():x8}");
        int ticks = IntOption(opts, "ticks", 0);
        var script = opts.GetValueOrDefault("commands");
        bool scripted = !string.IsNullOrEmpty(script);
        if (scripted && RunScript(script!, set, host, world, messages) < 0) return 1;
        if (ticks > 0 && scriptSource is not null && !scripted)
        {
            // a map script: tick by tick, its events printed, and every cinematic it starts finished at once, as a
            // presentation that skips it would (lua.md §4.3: the command core.game.cinematicfinished)
            clock.Restart();
            int cinematics = RunScriptTicks(set, host, world, ticks);
            long ms = clock.ElapsedMilliseconds;
            var log = host.FinishLog();
            Console.WriteLine($"{ticks} ticks in {ms} ms: tick {world.Tick}, net tick {host.Net.NetTick}, state hash {log.EndStateHash:x8}");
            PrintScriptSummary(world, cinematics, scriptLog);
        }
        else if (ticks > 0)
        {
            clock.Restart();
            // without a script one tick at a time: a building's destroy countdown starting (a player's demolish order on an attacked
            // building, or a computer player burning a building it expects to lose, ai-player.md §3.13) shows no event
            var countdowns = new List<string>();
            // the report's event lines of a run with --stream, made as its steps returned their records (none is kept)
            List<string>? streamed = null;
            Sadk.Session.FrameTicks frame;
            if (scripted || !world.TryGetSystem<Core.Game.Village.VillageSystem>(out var countdownVillage)) frame = host.Step(ticks);
            else
            {
                var running = new HashSet<Sadk.Engine.Simulation.EntityId>();
                // --stream: each step's records are read when it returns them and none is kept (a long run's measurement); by
                // default every record is kept for the end report
                bool stream = opts.ContainsKey("stream");
                var records = new List<Sadk.Session.TickRecord>();
                var lines = new List<string>();
                var census = opts.ContainsKey("events") ? new EventCensus() : null;
                var watch = opts.ContainsKey("gc") ? new GcWatch() : null;
                var tickTimes = new List<StepTime>(ticks);
                double slowMs = SlowTickOption(world, opts);
                long allocated = 0;
                for (int t = 0; t < ticks; t++)
                {
                    long a0 = GC.GetAllocatedBytesForCurrentThread();
                    var p0 = GC.GetTotalPauseDuration();
                    long t0 = System.Diagnostics.Stopwatch.GetTimestamp();
                    var stepped = host.Step(1).Records;
                    double tickMs = System.Diagnostics.Stopwatch.GetElapsedTime(t0).TotalMilliseconds;
                    long bytes = GC.GetAllocatedBytesForCurrentThread() - a0;
                    double pauseMs = (GC.GetTotalPauseDuration() - p0).TotalMilliseconds;
                    allocated += bytes;
                    PrintSlowTick(world, tickMs, slowMs);
                    if (!stream) records.AddRange(stepped);
                    else
                        foreach (var r in stepped)
                            foreach (var e in r.Events.Span)
                                if (ReportLine(r, e) is { } line) lines.Add(line);
                    census?.Add(stepped);
                    var check = FirstCheck(stepped);
                    tickTimes.Add(new StepTime(tickMs, world.Tick, check is { } c ? Sadk.Engine.Simulation.NetTickCheck.PartName(c.Part, world.CheckParts) : "-", bytes, pauseMs));
                    foreach (var b in countdownVillage.Buildings)
                        if (b.DestroyCountdown >= 0 && running.Add(b.Id))
                            countdowns.Add($"  tick {world.Tick}: building {b.Id} ({b.Type?.Key} of player {b.Owner} at {b.Cell}): destroy countdown {b.DestroyCountdown} started");
                }
                frame = new Sadk.Session.FrameTicks(records, ticks, false);
                // what the run keeps alive is measured while it is still held: the records of a run without --stream
                watch?.Print(tickTimes);
                GC.KeepAlive(records);
                PrintTickTimes(tickTimes, allocated, SteadyFrom(opts));
                census?.Print(ticks, IntOption(opts, "events", 30));
                streamed = stream ? lines : null;
            }
            long ms = clock.ElapsedMilliseconds;
            // a script's milestones and its end summary cover the ticks run after it
            if (scripted) PrintMilestones(frame, messages);
            var log = host.FinishLog();
            if (scripted) PrintScriptSummary(world, messages);
            Console.WriteLine($"{ticks} ticks in {ms} ms: tick {world.Tick}, net tick {host.Net.NetTick}, state hash {log.EndStateHash:x8}");
            if (!scripted)
            {
                // without a script: the buildings placed and completed (a computer player's build order), the attacks and the
                // territory buildings removed (ReportLine), then per player the buildings by type, flags, streets and depot stock
                if (streamed is not null)
                    foreach (var line in streamed) Console.WriteLine(line);
                else
                    foreach (var r in frame.Records)
                        foreach (var e in r.Events.Span)
                            if (ReportLine(r, e) is { } line) Console.WriteLine(line);
                foreach (var line in countdowns) Console.WriteLine(line);
                PrintPlayerSummary(world);
            }
        }
        else if (scripted) PrintScriptSummary(world, messages);
        if (opts.ContainsKey("navy")) PrintNavy(world);
        if (opts.ContainsKey("hash-cost")) PrintHashCost(world, IntOption(opts, "hash-cost", 20));
        if (opts.GetValueOrDefault("log") is { Length: > 0 } path)
        {
            host.FinishLog().Write(path, set.Simulation!.Commands);
            Console.WriteLine($"log written to {path}");
        }
        if (opts.GetValueOrDefault("save") is { Length: > 0 } savePath)
        {
            host.SaveFile(savePath);
            Console.WriteLine($"saved to {savePath} after tick {world.Tick}");
        }
        return 0;
    }

    /// <summary>
    /// The time of each tick of a run tick by tick (the systems and the net tick's check together): the mean, the 99th percentile and
    /// the slowest ticks, each with the part of the check in turn at it (<see cref="Sadk.Engine.Simulation.World.CheckParts"/>), and
    /// the mean per part in turn, slowest first: where a part's hash makes its tick slow.
    /// </summary>
    /// <summary>
    /// <c>--slow=&lt;ms&gt;</c>: the threshold (−1 without the option), and the world measuring its systems
    /// (<see cref="Sadk.Engine.Simulation.World.MeasureSystems"/>) when it is given.
    /// </summary>
    static double SlowTickOption(Sadk.Engine.Simulation.World world, Dictionary<string, string> opts)
    {
        double slowMs = opts.TryGetValue("slow", out var text) && double.TryParse(text, System.Globalization.CultureInfo.InvariantCulture, out var v) ? v : -1;
        world.MeasureSystems = slowMs >= 0;
        return slowMs;
    }

    /// <summary>
    /// A tick slower than the <c>--slow</c> threshold: its systems of 1 ms or more, slowest first.
    /// </summary>
    static void PrintSlowTick(Sadk.Engine.Simulation.World world, double tickMs, double slowMs)
    {
        if (slowMs < 0 || tickMs <= slowMs) return;
        var times = world.SystemTimes;
        double perMs = System.Diagnostics.Stopwatch.Frequency / 1000.0;
        var parts = Enumerable.Range(0, times.Count).Where(i => times[i] / perMs >= 1.0).OrderByDescending(i => times[i])
            .Select(i => $"{world.Systems[i].GetType().Name} {times[i] / perMs:F1}");
        Console.WriteLine($"  slow tick {world.Tick}: {tickMs:F1} ms: {string.Join(", ", parts)}");
    }

    // the tick times, and the bytes the ticks allocated on the thread that ran them (the host's step: the systems, the net tick
    // check, the records), a tick on average; then the same for the steps after the warm-up (steadyFrom), when the run has them
    static void PrintTickTimes(List<StepTime> times, long allocated, int steadyFrom)
    {
        if (times.Count == 0) return;
        Console.WriteLine($"allocated a tick: {allocated / (double)times.Count / 1024:F1} KB ({allocated} bytes in {times.Count} ticks)");
        var sorted = times.Select(t => t.Ms).Order().ToArray();
        Console.WriteLine($"tick times (ms): mean {sorted.Average():F2}, median {sorted[sorted.Length / 2]:F2}, " +
                          $"p99 {sorted[Math.Min(sorted.Length - 1, (int)(sorted.Length * 0.99))]:F2}, slowest {sorted[^1]:F2}");
        foreach (var s in times.OrderByDescending(t => t.Ms).Take(5))
            Console.WriteLine($"  tick {s.Tick}: {s.Ms:F2} ms, part in turn {s.Part}");
        var byPart = times.GroupBy(t => t.Part).Select(g => (Part: g.Key, Mean: g.Average(t => t.Ms), Max: g.Max(t => t.Ms))).OrderByDescending(p => p.Mean).Take(8);
        Console.WriteLine("  by part in turn (mean / slowest ms): " + string.Join(", ", byPart.Select(p => $"{p.Part} {p.Mean:F2}/{p.Max:F2}")));
        if (times.Count <= steadyFrom) return;
        var steady = times.Skip(steadyFrom).ToList();
        long bytes = steady.Sum(t => t.Bytes);
        var ms = steady.Select(t => t.Ms).Order().ToArray();
        Console.WriteLine($"steady from step {steadyFrom + 1} (ticks {steady[0].Tick} to {steady[^1].Tick}): allocated a tick {bytes / (double)steady.Count / 1024:F1} KB " +
                          $"({bytes} bytes in {steady.Count} ticks); tick times (ms): mean {ms.Average():F2}, median {ms[ms.Length / 2]:F2}, " +
                          $"p99 {ms[Math.Min(ms.Length - 1, (int)(ms.Length * 0.99))]:F2}, slowest {ms[^1]:F2}");
    }
}
