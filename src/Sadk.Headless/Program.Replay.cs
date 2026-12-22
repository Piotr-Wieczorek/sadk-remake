using System.Diagnostics;
using Sadk.Engine.Assets;

namespace Sadk.Headless;

static partial class Program
{
    static int ReplayCommand(Dictionary<string, string> opts)
    {
        var path = opts.GetValueOrDefault("log") is { Length: > 0 } l ? l : throw new InvalidOperationException("--log=<file.sadkreplay> needed");
        var data = File.ReadAllBytes(path);
        var header = Sadk.Session.CommandLog.ReadHeader(data);
        var mods = header.Identity.Mods ?? Array.Empty<(string Id, string Version)>();
        Console.WriteLine($"log {path}: mods {string.Join(", ", mods.Select(m => $"{m.Id} {m.Version}"))}, players {string.Join(",", header.Setup.Players)}" +
                          (header.Setup.Map is { } m ? $", map {m.Path}" : ""));
        var (_, output) = Locate(opts);
        // the log's simulation mods, unless --enable names others
        var enabled = opts.TryGetValue("enable", out var list) ? list.Split(',', StringSplitOptions.RemoveEmptyEntries) : mods.Select(m => m.Id).ToArray();
        if (LoadModSetFor(opts, output, enabled, header.Setup.Map?.Path ?? "") is not { } loaded) return 1;
        int ticks = IntOption(opts, "ticks", -1);
        int code = RunReplay(loaded.Set, loaded.Vfs, data, ticks, opts);
        loaded.Set.Unload();
        loaded.Vfs.Dispose();
        return code;
    }

    /// <summary>
    /// The replay itself, in a frame of its own, so nothing of the mods' code outlives it into the unload.
    /// </summary>
    [System.Runtime.CompilerServices.MethodImpl(System.Runtime.CompilerServices.MethodImplOptions.NoInlining)]
    static int RunReplay(Sadk.Engine.Mods.ModSet set, VirtualFileSystem vfs, byte[] data, int ticks, Dictionary<string, string> opts)
    {
        Sadk.Session.CommandLog log;
        try { log = Sadk.Session.CommandLog.Read(data, set.Simulation!.Commands); }
        catch (InvalidDataException e) { Console.WriteLine($"error: {e.Message}"); return 1; }
        var matchSettings = set.Simulation!.MatchSettings(defaults: true);
        matchSettings.Apply(log.Identity.MatchSettings ?? Array.Empty<(string, string)>());
        var replayIdentity = Sadk.Engine.Simulation.MatchIdentity.Of(set.Simulation!, set.Registry, matchSettings);
        foreach (var warning in log.Identity.Compare(replayIdentity, "the log", set.Simulation!.BaseOwners))
            Console.WriteLine($"warning: {warning}");
        Sadk.Engine.Simulation.WorldInputs? inputs = null;
        if (log.Setup.Map is { } mapRef)
        {
            try
            {
                var loaded = Sadk.Engine.Simulation.MatchMaps.Load(vfs, set.Registry, mapRef);
                inputs = new(set.Registry, loaded.Map, set.MatchScripts is { } support ? loaded.ScriptSource(vfs, support, runCode: log.Setup.RunsMapScript && AllowsMapCode(opts)) : null);
            }
            catch (Exception e) when (e is IOException or InvalidDataException)
            {
                Console.WriteLine($"error: {e.Message}");
                return 1;
            }
        }
        var options = Sadk.Session.SimHostOptions.For(set) with { Fences = true };
        var clock = Stopwatch.StartNew();
        Sadk.Session.ReplayResult result;
        try { result = Sadk.Session.Replay.Run(set.Simulation!, log, options, ticks >= 0 ? ticks : null, inputs); }
        catch (InvalidOperationException e)
        {
            Console.WriteLine($"error: {e.Message}");
            return 1;
        }
        Console.WriteLine($"replay: {result.EndTick + 1} ticks, {log.Commands.Count} commands in the log, {result.Compared} net tick checks compared, " +
                          $"{result.Mismatches.Count} differ ({clock.ElapsedMilliseconds} ms)");
        foreach (var m in result.Mismatches.Take(10))
            Console.WriteLine($"  {m}");
        if (result.CommandsLeft > 0) Console.WriteLine($"  {result.CommandsLeft} commands of the log did not run");
        Console.WriteLine($"state hash at tick {result.EndTick}: {result.EndStateHash:x8}" +
                          (result.LoggedEndStateHash is { } end ? (end == result.EndStateHash ? " (as logged)" : $" (the log has {end:x8})") : ""));
        if (!log.Checked)
        {
            // a log of a format before the net tick checks: its checksums are the original's, which this build does not compute
            Console.WriteLine("unproven: the log is of a format before 11; its checksums are of the original's form, so the commands ran and nothing was compared");
            return result.CommandsLeft == 0 ? 0 : 1;
        }
        return result.Matches ? 0 : 1;
    }
}
