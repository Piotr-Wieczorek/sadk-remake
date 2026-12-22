using System.Diagnostics;
using Sadk.Engine.Assets;
using Sadk.Engine.Simulation;
using Sadk.Session;

namespace Sadk.Headless;

static partial class Program
{
    /// <summary>
    /// The package a save was started from, as its setup names it; empty for a save that does not say (one of the original's). A file that
    /// is no save is reported when it is read.
    /// </summary>
    static string MapOfSave(string path)
    {
        try { return SaveGame.ReadStart(path).Setup?.Map?.Path ?? ""; }
        catch (Exception e) when (e is IOException or InvalidDataException or SaveFormatException) { return ""; }
    }

    /// <summary>
    /// <c>world --load=&lt;file&gt;</c>: a world built from a save (instead of <c>--map</c>), then <c>--commands</c> (their ticks
    /// absolute: commands at or after the save's tick run) and <c>--ticks</c> as for a map; <c>--save=&lt;file&gt;</c> writes the
    /// world at the end. Prints the save, the build's warnings, the checksum and the state hash.
    /// </summary>
    [System.Runtime.CompilerServices.MethodImpl(System.Runtime.CompilerServices.MethodImplOptions.NoInlining)]
    static int RunLoadedWorld(Sadk.Engine.Mods.ModSet set, VirtualFileSystem vfs, string path, Dictionary<string, string> opts)
    {
        var clock = Stopwatch.StartNew();
        var save = SaveGame.ReadFile(path, set.Registry);
        // the save's map script from the package it was started from (MatchMaps.ForSave), as the game loads it
        var map = MatchMaps.ForSave(vfs, save);
        var world = World.Load(set.Simulation!, set.Registry, save, set.MatchScripts is { } support ? map.ScriptSource(vfs, support, runCode: AllowsMapCode(opts)) : null);
        long ms = clock.ElapsedMilliseconds;
        using var host = new SimHost(world, new OfflineTransport(set.Simulation!.Commands), SimHostOptions.For(set) with { Fences = true, Check = NoCheck(opts) });
        var built = host.Flush().Records.SelectMany(r => r.Events.ToArray()).ToList();
        Console.WriteLine($"{save}; loaded in {ms} ms: tick {world.Tick}, unique id counter {world.Ids.Next}");
        foreach (var g in built.OfType<EntityAdded>().GroupBy(e => e.Kind.Name).OrderBy(g => g.Key, StringComparer.Ordinal))
            Console.WriteLine($"  {g.Key,-12} {g.Count(),6} added");
        if (map.SinceSave == SavedMapState.Missing) Console.WriteLine($"  warning: the save's map {map.Ref.Path} is gone: the match runs without its script and its mods");
        if (map.SinceSave == SavedMapState.Changed) Console.WriteLine($"  warning: {map.Ref.Path} has changed since the match was started on it: its scripts and mods are the new ones");
        foreach (var m in world.MissingMods) Console.WriteLine($"  warning: the save ran with the mod {m}, which is not loaded");
        foreach (var m in world.ChangedMods) Console.WriteLine($"  warning: the save ran with another {m}");
        foreach (var w in world.BuildWarnings) Console.WriteLine($"  warning: {w}");
        Console.WriteLine($"state hash {world.ComputeStateHash():x8}");
        if (opts.GetValueOrDefault("commands") is { Length: > 0 } script)
        {
            var commands = ReadScript(script, set);
            Drive(host, world, commands.Where(c => c.Tick >= world.Tick).ToList(), Math.Max(world.Tick, commands.Count > 0 ? commands[^1].Tick + 1 : world.Tick), null);
        }
        int ticks = IntOption(opts, "ticks", 0);
        // a save with a map script: its build events (the quests as loaded, onLoaded's calls), then tick by tick as a map's run
        if (world.View<IMapScriptView>() is { HasScript: true })
        {
            PrintScriptEvents(-1, built);
            if (ticks > 0) PrintScriptSummary(world, RunScriptTicks(set, host, world, ticks), Array.Empty<string>());
        }
        else if (ticks > 0)
        {
            var stepping = Stopwatch.StartNew();
            var tickTimes = new List<StepTime>(ticks);
            var census = opts.ContainsKey("events") ? new EventCensus() : null;
            var watch = opts.ContainsKey("gc") ? new GcWatch() : null;
            double slowMs = SlowTickOption(world, opts);
            long allocated = 0;
            for (int t = 0; t < ticks; t++)
            {
                long a0 = GC.GetAllocatedBytesForCurrentThread();
                var p0 = GC.GetTotalPauseDuration();
                long t0 = Stopwatch.GetTimestamp();
                var stepped = host.Step(1).Records;
                double tickMs = Stopwatch.GetElapsedTime(t0).TotalMilliseconds;
                long bytes = GC.GetAllocatedBytesForCurrentThread() - a0;
                double pauseMs = (GC.GetTotalPauseDuration() - p0).TotalMilliseconds;
                allocated += bytes;
                PrintSlowTick(world, tickMs, slowMs);
                census?.Add(stepped);
                var check = FirstCheck(stepped);
                tickTimes.Add(new StepTime(tickMs, world.Tick, check is { } c ? NetTickCheck.PartName(c.Part, world.CheckParts) : "-", bytes, pauseMs));
            }
            Console.WriteLine($"{ticks} ticks in {stepping.ElapsedMilliseconds} ms");
            watch?.Print(tickTimes);
            PrintTickTimes(tickTimes, allocated, SteadyFrom(opts));
            census?.Print(ticks, IntOption(opts, "events", 30));
        }
        Console.WriteLine($"tick {world.Tick}: state hash {world.ComputeStateHash():x8}");
        if (opts.ContainsKey("hash-cost")) PrintHashCost(world, IntOption(opts, "hash-cost", 20));
        if (opts.ContainsKey("navy")) PrintNavy(world);
        if (opts.ContainsKey("census")) PrintCensus(world);
        if (opts.GetValueOrDefault("save") is { Length: > 0 } output)
        {
            host.SaveFile(output);
            Console.WriteLine($"saved to {output} after tick {world.Tick}");
        }
        return 0;
    }

    /// <summary>
    /// <c>world --map=&lt;name&gt; --roundtrip=&lt;tick&gt;,&lt;tick&gt; --ticks=&lt;end&gt; [--commands=&lt;file&gt;]</c>: the save and
    /// load check. One run from the map to the end tick records the state hash after every tick (and every
    /// system's state hash) and saves the world at each named tick, before that tick's commands; then each save is loaded into
    /// a new world, saved again (the bytes must be equal), and run to the end with the commands from its tick on, compared tick
    /// by tick. Prints the first difference with the systems whose state differs.
    /// </summary>
    [System.Runtime.CompilerServices.MethodImpl(System.Runtime.CompilerServices.MethodImplOptions.NoInlining)]
    static int RunRoundTrip(Sadk.Engine.Mods.ModSet set, VirtualFileSystem vfs, string mapName, Dictionary<string, string> opts)
    {
        var (map, setup) = BuildMatch(set, vfs, mapName, opts);
        var saveTicks = opts["roundtrip"].Split(',', StringSplitOptions.RemoveEmptyEntries).Select(int.Parse).Order().ToArray();
        int end = IntOption(opts, "ticks", saveTicks.Length > 0 ? saveTicks[^1] + 2000 : 2000);
        var commands = opts.GetValueOrDefault("commands") is { Length: > 0 } script ? ReadScript(script, set) : new();
        string? keep = opts.GetValueOrDefault("save");
        var options = SimHostOptions.For(set) with { Fences = true };

        var clock = Stopwatch.StartNew();
        var world = new World(set.Simulation!, setup, new WorldInputs(set.Registry, map.Map));
        using var host = new SimHost(world, new OfflineTransport(set.Simulation!.Commands), options);
        var reference = new Dictionary<int, (uint State, IReadOnlyList<(string Id, uint Hash)> Systems)>();
        var saves = new List<(int Tick, byte[] Bytes)>();
        Drive(host, world, commands, end, t =>
        {
            reference[t] = (world.ComputeStateHash(), world.ComputeStateHashes());
            if (Array.IndexOf(saveTicks, t) >= 0)
            {
                var bytes = host.Save();
                saves.Add((t, bytes));
                if (keep is not null) SaveGame.WriteFile(Path.Combine(keep, $"{map.Map.Info.Name}-{t}{SaveGame.FileExtension}"), bytes);
            }
        });
        Console.WriteLine($"reference: {map.Map.Info.Name} to tick {world.Tick} in {clock.ElapsedMilliseconds} ms, state hash {world.ComputeStateHash():x8}");
        int failures = 0;
        foreach (var (tick, bytes) in saves)
        {
            clock.Restart();
            World loaded;
            try
            {
                loaded = World.Load(set.Simulation!, set.Registry, SaveGame.Parse(bytes, set.Registry));
            }
            catch (Exception e) when (e is SaveFormatException or InvalidDataException or InvalidOperationException or NotImplementedException)
            {
                Console.WriteLine($"  tick {tick}: the load failed: {e.Message}");
                failures++;
                continue;
            }
            using var loadedHost = new SimHost(loaded, new OfflineTransport(set.Simulation!.Commands), options);
            loadedHost.Flush();
            foreach (var w in loaded.BuildWarnings) Console.WriteLine($"  tick {tick}: warning: {w}");
            var again = loadedHost.Save();
            string resave = again.AsSpan().SequenceEqual(bytes) ? "equal" : $"DIFFERENT (at byte 0x{FirstDifference(bytes, again):x} of {bytes.Length})";
            int? diverged = null;
            Drive(loadedHost, loaded, commands.Where(c => c.Tick >= tick).ToList(), end, t =>
            {
                if (diverged is not null) return;
                var r = reference[t];
                uint state = loaded.ComputeStateHash();
                if (state == r.State) return;
                diverged = t;
                var mine = loaded.ComputeStateHashes();
                var differ = mine.Zip(r.Systems).Where(p => p.First.Hash != p.Second.Hash).Select(p => p.First.Id);
                Console.WriteLine($"  tick {tick}: diverged at tick {t} (state hash {state:x8} vs {r.State:x8}): {string.Join(", ", differ)}");
            }, stop: () => diverged is not null);
            Console.WriteLine($"  save at tick {tick}: {bytes.Length} bytes, loaded and run to {loaded.Tick} in {clock.ElapsedMilliseconds} ms; " +
                              $"saved again: {resave}; {(diverged is null ? "every tick equal" : $"DIVERGED at {diverged}")}");
            if (diverged is not null || resave != "equal") failures++;
        }
        Console.WriteLine(failures == 0 ? "round trip: equal" : $"round trip: {failures} of {saves.Count} saves differ");
        return failures == 0 ? 0 : 1;
    }

    /// <summary>
    /// <c>--census</c>: how full the map is at the end, per player: the settlers (by owner), then the buildings, flags and
    /// streets with the buildings by type and the depots' stock (<see cref="PrintPlayerSummary"/>).
    /// </summary>
    static void PrintCensus(World world)
    {
        if (world.Map is not { } map) return;
        var ids = new List<EntityId>();
        world.Query(EntityKind.Settler, GridRect.All(map.Width, map.Height), ids);
        var settlers = new SortedDictionary<int, int>();
        foreach (var id in ids)
            if (world.TryGet<ISettlerView>(id, out var s)) settlers[s.Owner] = settlers.GetValueOrDefault(s.Owner) + 1;
        Console.WriteLine($"settlers by owner: {string.Join(", ", settlers.Select(kv => $"{kv.Key}: {kv.Value}"))}");
        PrintPlayerSummary(world);
    }

    /// <summary>
    /// <c>--navy</c>: the sea routes (their harbours with their owners and cells, their path's ends, their ships) and the ships
    /// (owner, state, expedition, route, cell, cargo) through the world's views.
    /// </summary>
    [System.Diagnostics.CodeAnalysis.SuppressMessage("Performance", "CA1859", Justification = "it prints what the presentation sees: the world's views, not the concrete world")]
    static void PrintNavy(IWorldView world)
    {
        if (world.Map is not { } map) return;
        var ids = new List<EntityId>();
        world.Query(EntityKind.ShipRoute, GridRect.All(map.Width, map.Height), ids);
        foreach (var id in ids)
        {
            if (!world.TryGet<IShipRouteView>(id, out var r)) continue;
            string Harbour(EntityId h) => world.TryGet<IEntityView>(h, out var v) ? $"{h} (owner {v.Owner}, cell {v.Cell})" : "none";
            Console.WriteLine($"  route {id}: A {Harbour(r.HarbourA)}, B {Harbour(r.HarbourB)}, path {r.Path.Count} cells " +
                              $"{(r.Path.Count > 0 ? $"{r.Path[0]} .. {r.Path[^1]}" : "")}, ships [{string.Join(", ", r.Ships)}]");
        }
        ids.Clear();
        world.Query(EntityKind.Ship, GridRect.All(map.Width, map.Height), ids);
        foreach (var id in ids)
            if (world.TryGet<IShipView>(id, out var s))
                Console.WriteLine($"  ship {id}: owner {s.Owner}, cell {s.Cell}, state {s.State}, finished {s.Finished}, route {s.Route}, " +
                                  $"expedition {(s.ExpeditionActive ? $"state {s.ExpeditionState}" : "off")}, military {s.MilitaryActive}, " +
                                  $"{s.Packages.Count} packages, {s.CargoSettlers.Count} settlers, units [{string.Join(", ", s.ExpeditionUnits)}], " +
                                  $"orders {s.ExpeditionOrders.Count}");
    }

    /// <summary>
    /// <c>--no-check</c>, a measurement: the net ticks' checks left out (each an empty one), so a run's tick times show what the
    /// simulation alone costs beside a run with them. Null without it: the world's own check.
    /// </summary>
    static Func<World, int, NetTickCheck>? NoCheck(Dictionary<string, string> opts) =>
        opts.ContainsKey("no-check") ? static (_, _) => default : null;

    /// <summary>
    /// <c>--hash-cost[=&lt;repeats&gt;]</c>: what the lockstep's hashes cost on this world, each the median of the repeats in
    /// microseconds: the whole state hash, a net tick's check over every part in turn (<see cref="World.ComputeNetTickCheck"/>: the
    /// mean and the slowest), and each part's hash (<see cref="World.ComputePartHash"/>), largest first.
    /// </summary>
    static void PrintHashCost(World world, int repeats)
    {
        repeats = Math.Max(1, repeats);
        static double Median(List<double> v) { v.Sort(); return v[v.Count / 2]; }
        double Time(Action a)
        {
            var samples = new List<double>(repeats);
            for (int i = 0; i < repeats; i++)
            {
                long t0 = Stopwatch.GetTimestamp();
                a();
                samples.Add(Stopwatch.GetElapsedTime(t0).TotalMicroseconds);
            }
            return Median(samples);
        }
        Console.WriteLine($"hash cost at tick {world.Tick} (median of {repeats}, µs):");
        Console.WriteLine($"  state hash {Time(() => world.ComputeStateHash()),10:F1}");
        var parts = world.CheckParts;
        var rows = new List<(string Id, double Us)>();
        for (int part = 0; part < parts.Count; part++)
        {
            int p = part;
            rows.Add((parts[p], Time(() => world.ComputeNetTickCheck(p))));
        }
        Console.WriteLine($"  net tick check: mean {rows.Average(r => r.Us):F1}, slowest {rows.Max(r => r.Us):F1} ({rows.MaxBy(r => r.Us).Id}), {parts.Count} parts");
        foreach (var (id, us) in rows.OrderByDescending(r => r.Us))
            Console.WriteLine($"  {id,-40} {us,10:F1}");
    }

    static int FirstDifference(byte[] a, byte[] b)
    {
        int n = Math.Min(a.Length, b.Length);
        for (int i = 0; i < n; i++)
            if (a[i] != b[i]) return i;
        return n;
    }
}
