using System.Diagnostics;
using Sadk.Engine.Assets;
using Sadk.Engine.Simulation;
using Sadk.Session;

namespace Sadk.Headless;

static partial class Program
{
    /// <summary>
    /// <c>world --load=&lt;file&gt;</c>: a world built from a save (instead of <c>--map</c>), then <c>--commands</c> (their ticks
    /// absolute: commands at or after the save's tick run) and <c>--ticks</c> as for a map; <c>--save=&lt;file&gt;</c> writes the
    /// world at the end. Prints the save, the build's warnings, the checksum and the state hash.
    /// </summary>
    [System.Runtime.CompilerServices.MethodImpl(System.Runtime.CompilerServices.MethodImplOptions.NoInlining)]
    static int RunLoadedWorld(Sadk.Engine.Mods.ModSet set, string path, Dictionary<string, string> opts)
    {
        int Int(string key, int fallback) => opts.TryGetValue(key, out var v) && int.TryParse(v, out var n) ? n : fallback;
        var clock = Stopwatch.StartNew();
        var save = SaveGame.ReadFile(path, set.Registry);
        var world = World.Load(set.Simulation!, set.Registry, save);
        long ms = clock.ElapsedMilliseconds;
        var host = new SimHost(world, new OfflineTransport(set.Simulation!.Commands), SimHostOptions.For(set) with { Fences = true });
        var built = host.Flush().Records.SelectMany(r => r.Events.ToArray()).ToList();
        Console.WriteLine($"{save}; loaded in {ms} ms: tick {world.Tick}, unique id counter {world.Ids.Next}");
        foreach (var g in built.OfType<EntityAdded>().GroupBy(e => e.Kind.Name).OrderBy(g => g.Key, StringComparer.Ordinal))
            Console.WriteLine($"  {g.Key,-12} {g.Count(),6} added");
        foreach (var w in world.BuildWarnings) Console.WriteLine($"  warning: {w}");
        Console.WriteLine($"checksum {world.ComputeChecksum():x8}, state hash {world.ComputeStateHash():x8}");
        if (opts.GetValueOrDefault("commands") is { Length: > 0 } script)
        {
            var commands = ReadScript(script, set);
            Drive(host, world, commands.Where(c => c.Tick >= world.Tick).ToList(), Math.Max(world.Tick, commands.Count > 0 ? commands[^1].Tick + 1 : world.Tick), null);
        }
        int ticks = Int("ticks", 0);
        if (ticks > 0) host.Step(ticks);
        Console.WriteLine($"tick {world.Tick}: checksum {world.ComputeChecksum():x8}, state hash {world.ComputeStateHash():x8}");
        if (opts.ContainsKey("navy")) PrintNavy(world);
        if (opts.GetValueOrDefault("save") is { Length: > 0 } output)
        {
            host.SaveFile(output);
            Console.WriteLine($"saved to {output} after tick {world.Tick}");
        }
        return 0;
    }

    /// <summary>
    /// <c>world --map=&lt;name&gt; --roundtrip=&lt;tick&gt;,&lt;tick&gt; --ticks=&lt;end&gt; [--commands=&lt;file&gt;]</c>: the save and
    /// load check. One run from the map to the end tick records the checksum and the state hash after every tick (and every
    /// system's state hash) and saves the world at each named tick, before that tick's commands; then each save is loaded into
    /// a new world, saved again (the bytes must be equal), and run to the end with the commands from its tick on, compared tick
    /// by tick. Prints the first difference with the systems whose state differs.
    /// </summary>
    [System.Runtime.CompilerServices.MethodImpl(System.Runtime.CompilerServices.MethodImplOptions.NoInlining)]
    static int RunRoundTrip(Sadk.Engine.Mods.ModSet set, VirtualFileSystem vfs, string mapName, Dictionary<string, string> opts)
    {
        int Int(string key, int fallback) => opts.TryGetValue(key, out var v) && int.TryParse(v, out var n) ? n : fallback;
        var map = MatchMaps.Load(vfs, set.Registry, mapName);
        var setup = MatchSetups.ForMap(map, set.Registry, opts.GetValueOrDefault("slots")) with
        {
            StartResources = Int("resources", 2), RevealMap = opts.ContainsKey("reveal"), WinCondition = Int("win", 0),
        };
        setup = setup with { GodPlayers = God(opts, setup) };
        var saveTicks = opts["roundtrip"].Split(',', StringSplitOptions.RemoveEmptyEntries).Select(int.Parse).Order().ToArray();
        int end = Int("ticks", saveTicks.Length > 0 ? saveTicks[^1] + 2000 : 2000);
        var commands = opts.GetValueOrDefault("commands") is { Length: > 0 } script ? ReadScript(script, set) : new();
        string? keep = opts.GetValueOrDefault("save");
        var options = SimHostOptions.For(set) with { Fences = true };

        var clock = Stopwatch.StartNew();
        var world = new World(set.Simulation!, setup, new WorldInputs(set.Registry, map.Map));
        var host = new SimHost(world, new OfflineTransport(set.Simulation!.Commands), options);
        var reference = new Dictionary<int, (uint Checksum, uint State, IReadOnlyList<(string Id, uint Hash)> Systems)>();
        var saves = new List<(int Tick, byte[] Bytes)>();
        Drive(host, world, commands, end, t =>
        {
            reference[t] = (world.ComputeChecksum(), world.ComputeStateHash(), world.ComputeStateHashes());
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
            var loadedHost = new SimHost(loaded, new OfflineTransport(set.Simulation!.Commands), options);
            loadedHost.Flush();
            foreach (var w in loaded.BuildWarnings) Console.WriteLine($"  tick {tick}: warning: {w}");
            var again = loadedHost.Save();
            string resave = again.AsSpan().SequenceEqual(bytes) ? "equal" : $"DIFFERENT (at byte 0x{FirstDifference(bytes, again):x} of {bytes.Length})";
            int? diverged = null;
            Drive(loadedHost, loaded, commands.Where(c => c.Tick >= tick).ToList(), end, t =>
            {
                if (diverged is not null) return;
                var r = reference[t];
                if (loaded.ComputeChecksum() == r.Checksum && loaded.ComputeStateHash() == r.State) return;
                diverged = t;
                var mine = loaded.ComputeStateHashes();
                var differ = mine.Zip(r.Systems).Where(p => p.First.Hash != p.Second.Hash).Select(p => p.First.Id);
                Console.WriteLine($"  tick {tick}: diverged at tick {t} (checksum {loaded.ComputeChecksum():x8} vs {r.Checksum:x8}): {string.Join(", ", differ)}");
            }, stop: () => diverged is not null);
            Console.WriteLine($"  save at tick {tick}: {bytes.Length} bytes, loaded and run to {loaded.Tick} in {clock.ElapsedMilliseconds} ms; " +
                              $"saved again: {resave}; {(diverged is null ? "every tick equal" : $"DIVERGED at {diverged}")}");
            if (diverged is not null || resave != "equal") failures++;
        }
        Console.WriteLine(failures == 0 ? "round trip: equal" : $"round trip: {failures} of {saves.Count} saves differ");
        return failures == 0 ? 0 : 1;
    }

    /// <summary>
    /// <c>--navy</c>: the sea routes (their harbours with their owners and cells, their path's ends, their ships) and the ships
    /// (owner, state, expedition, route, cell, cargo) through the world's views.
    /// </summary>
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

    static int FirstDifference(byte[] a, byte[] b)
    {
        int n = Math.Min(a.Length, b.Length);
        for (int i = 0; i < n; i++)
            if (a[i] != b[i]) return i;
        return n;
    }

    /// <summary>
    /// A command script (<c>RunScript</c>'s format) as (tick, command) pairs in file order.
    /// </summary>
    static List<(int Tick, IGameCommand Command)> ReadScript(string path, Sadk.Engine.Mods.ModSet set)
    {
        var registry = set.Simulation!.Commands;
        var json = new System.Text.Json.JsonSerializerOptions { PropertyNameCaseInsensitive = true };
        var result = new List<(int, IGameCommand)>();
        foreach (var raw in File.ReadAllLines(path))
        {
            var line = raw.Split('#', 2)[0].Trim();
            if (line.Length == 0) continue;
            var parts = line.Split(' ', 3, StringSplitOptions.RemoveEmptyEntries);
            if (parts.Length < 2 || !int.TryParse(parts[0], out int tick) || !registry.TryGet(parts[1], out var type))
                throw new InvalidOperationException($"{path}: cannot read \"{line}\"");
            result.Add((tick, (IGameCommand)(System.Text.Json.JsonSerializer.Deserialize(parts.Length > 2 ? parts[2] : "{}", type.Type, json)
                ?? throw new InvalidDataException($"{path}: no fields for {parts[1]}"))));
        }
        return result;
    }

    /// <summary>
    /// Runs a session tick by tick to <paramref name="end"/>: at every tick reached (the gap after it) <paramref name="atTick"/>
    /// first, then the commands of that tick (as <c>RunScript</c> submits them), then the next tick.
    /// </summary>
    static void Drive(SimHost host, World world, List<(int Tick, IGameCommand Command)> commands, int end, Action<int>? atTick, Func<bool>? stop = null)
    {
        int next = 0;
        while (next < commands.Count && commands[next].Tick < world.Tick) next++;
        while (true)
        {
            atTick?.Invoke(world.Tick);
            if (stop?.Invoke() == true) return;
            while (next < commands.Count && commands[next].Tick <= world.Tick) host.Submit(commands[next++].Command, force: true);
            if (world.Tick >= end) return;
            host.Step(1);
        }
    }
}
