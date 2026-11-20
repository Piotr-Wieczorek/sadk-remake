using System.Diagnostics;
using System.Globalization;
using System.Net;
using Sadk.Engine.Assets;
using Sadk.Engine.Simulation;
using Sadk.Session;
using Sadk.Session.Net;

namespace Sadk.Headless;

static partial class Program
{
    static int HostCommand(Dictionary<string, string> opts) => NetCommand(opts, hosting: true);

    static int JoinCommand(Dictionary<string, string> opts) => NetCommand(opts, hosting: false);

    /// <summary>
    /// <c>host</c> and <c>join</c>: two processes play one match in lockstep over TCP on 127.0.0.1 (network-session.md §3).
    /// The host opens the session on a map (<c>--slots</c> names the joiners' slots as <c>remote</c>), waits until every
    /// human slot is filled, starts the loading; each side builds its world from the session's setup, runs <c>--ticks</c>
    /// ticks with its own <c>--commands</c> script, then the sides exchange their per-system state hashes and print a
    /// summary. Exit code 0: in sync and equal at the end; 3: a desync or a difference; 1: an error or a refusal.
    /// </summary>
    static int NetCommand(Dictionary<string, string> opts, bool hosting)
    {
        var mapName = opts.GetValueOrDefault("map") is { Length: > 0 } m ? m
            : hosting ? throw new InvalidOperationException("--map=<name> needed") : "";
        var (_, output) = Locate(opts);
        var enabled = opts.TryGetValue("enable", out var list) ? list.Split(',', StringSplitOptions.RemoveEmptyEntries) : Array.Empty<string>();
        if (LoadModSet(opts, output, enabled) is not { } loaded) return 1;
        int code = RunNet(loaded.Set, loaded.Vfs, mapName, opts, hosting);
        loaded.Set.Unload();
        loaded.Vfs.Dispose();
        return code;
    }

    static double? SecondsOption(Dictionary<string, string> opts, string key, double? fallback)
    {
        if (!opts.TryGetValue(key, out var v)) return fallback;
        return double.TryParse(v, NumberStyles.Float, CultureInfo.InvariantCulture, out var s) && s > 0 ? s : null;
    }

    [System.Runtime.CompilerServices.MethodImpl(System.Runtime.CompilerServices.MethodImplOptions.NoInlining)]
    static int RunNet(Sadk.Engine.Mods.ModSet set, VirtualFileSystem vfs, string mapName, Dictionary<string, string> opts, bool hosting)
    {
        var catalog = set.Simulation!;
        int port = IntOption(opts, "port", 5479);
        double wait = SecondsOption(opts, "wait", 60) ?? 60;
        var tag = hosting ? "host" : "join";
        var options = new NetSessionOptions
        {
            Name = opts.GetValueOrDefault("name") is { Length: > 0 } n ? n : tag,
            ContentHash = NetSession.ContentHash(MatchIdentity.Of(catalog, set.Registry)),
            Password = opts.GetValueOrDefault("password"),
            PingSeconds = SecondsOption(opts, "ping", 2.5),
            StallTimeoutSeconds = SecondsOption(opts, "stall-timeout", 30),
        };
        Console.WriteLine($"[{tag}] content hash {options.ContentHash:x8}, protocol {options.ProtocolVersion:x8}");

        LoadedMap? map = null;
        NetSession session;
        var clock = Stopwatch.StartNew();
        try
        {
            if (hosting)
            {
                MatchSetup setup;
                (map, setup) = BuildMatch(set, vfs, mapName, opts);
                var link = TcpLink.Listen(IPAddress.Loopback, port);
                session = NetSession.Host(link, catalog.Commands, options, setup, catalog.MatchSettings().Record);
                Console.WriteLine($"[host] session on 127.0.0.1:{link.Port}: {map.Ref.Path}, {session.Description.MaxPlayers} players, waiting for the human slots");
                while (!session.StartLoading())
                {
                    session.Pump();
                    PrintNotices(tag, session);
                    if (clock.Elapsed.TotalSeconds > wait) throw new TimeoutException($"the human slots were not filled within {wait} s");
                    Thread.Sleep(10);
                }
            }
            else
            {
                var link = TcpLink.Connect("127.0.0.1", port, TimeSpan.FromSeconds(wait));
                session = NetSession.Join(link, catalog.Commands, options);
            }
            while (!session.LoadingRequested)
            {
                session.Pump();
                PrintNotices(tag, session);
                if (session.Failure is { } failure) throw new InvalidOperationException($"refused: {failure}");
                if (clock.Elapsed.TotalSeconds > wait) throw new TimeoutException($"the match did not start within {wait} s");
                Thread.Sleep(10);
            }
        }
        catch (Exception e) when (e is IOException or InvalidDataException or FormatException or TimeoutException or System.Net.Sockets.SocketException or InvalidOperationException)
        {
            Console.WriteLine($"[{tag}] error: {e.Message}");
            return 1;
        }

        var localSetup = session.LocalSetup;
        map ??= MatchMaps.Load(vfs, set.Registry, localSetup.Map ?? throw new InvalidOperationException("the session's setup has no map"));
        var scriptSource = set.MatchScripts is { } support ? map.ScriptSource(vfs, support, _ => { }) : null;
        var world = new World(catalog, localSetup, new WorldInputs(set.Registry, map.Map, scriptSource) { MatchSettings = session.MatchSettings });
        var host = new SimHost(world, session, SimHostOptions.For(set, session.LocalPlayer) with { Fences = true });
        session.StateHashes = world.ComputeStateHashes;
        host.Flush();
        Console.WriteLine($"[{tag}] player {session.LocalPlayer} on {map.Ref.Path}, game seed {localSetup.GameSeed:x8}; net tick 0 checksum {host.Log.Checksums[0].Value:x8}, state hash {world.ComputeStateHash():x8}");
        foreach (var (name, value) in session.MatchSettings) Console.WriteLine($"[{tag}]   match setting {name} = {value}");

        var script = opts.GetValueOrDefault("commands") is { Length: > 0 } path ? ReadScript(path, set) : new List<(int Tick, IGameCommand Command)>();
        int end = IntOption(opts, "ticks", 1000);
        int? desyncAt = opts.ContainsKey("desync-at") ? IntOption(opts, "desync-at", 0) : null;
        int next = 0;
        double lastReport = 0;
        var run = Stopwatch.StartNew();
        while (world.Tick < end)
        {
            if (desyncAt is { } at0 && world.Tick >= at0)
            {
                // the test switch: a change only this side makes, outside the lockstep
                desyncAt = null;
                var depot = world.System<Core.Game.Village.VillageSystem>().DepotBuildings.First(b => b.Owner == session.LocalPlayer);
                var good = depot.OutputStock.Entries.First().Key;
                depot.OutputStock.AddEntry(good, 1);
                Console.WriteLine($"[{tag}] desync induced at tick {world.Tick}: one {good.Key} added to player {session.LocalPlayer}'s castle stock here only");
            }
            while (next < script.Count && script[next].Tick <= world.Tick)
            {
                var (at, command) = script[next];
                var result = host.Submit(command, force: true);
                if (!result.Queued) break;
                Console.WriteLine($"[{tag}] tick {world.Tick} (net tick {host.Net.NetTick}): {command} {result}");
                next++;
            }
            if (host.Step(1).Ticks == 0)
            {
                if (session.Failure is { } failure)
                {
                    PrintNotices(tag, session);
                    Console.WriteLine($"[{tag}] the session ended at tick {world.Tick}: {failure}");
                    return 1;
                }
                if (run.Elapsed.TotalSeconds - lastReport > 5)
                {
                    lastReport = run.Elapsed.TotalSeconds;
                    Console.WriteLine($"[{tag}] tick {world.Tick}: {session.Waiting}");
                }
                Thread.Sleep(1);
            }
            PrintNotices(tag, session);
        }
        long ms = run.ElapsedMilliseconds;
        var log = host.FinishLog();
        Console.WriteLine($"[{tag}] {end} ticks in {ms} ms: net tick {host.Net.NetTick}, net tick length {world.Session.NetTickLength}, checksum {log.EndChecksum:x8}, state hash {world.ComputeStateHash():x8}");

        // the end: the sides compare their state hashes at the same tick
        session.ShareStateHashes(world.Tick, world.ComputeStateHashes());
        int peers = Math.Max(0, session.ExpectedChecksums - 1);
        var deadline = Stopwatch.StartNew();
        IReadOnlyList<DesyncReport> compared = Array.Empty<DesyncReport>();
        bool desync = session.Notices.Any(n => n.Kind == SessionNoticeKind.Desync);
        while (deadline.Elapsed.TotalSeconds < 30)
        {
            session.Pump();
            PrintNotices(tag, session);
            compared = session.CompareHashes(world.Tick);
            if (compared.Count >= peers && (!desync || session.DesyncReports.Count > 0)) break;
            Thread.Sleep(10);
        }
        // let the other side take this side's hashes before the link closes
        var linger = Stopwatch.StartNew();
        while (linger.ElapsedMilliseconds < 500)
        {
            session.Pump();
            Thread.Sleep(10);
        }
        PrintNotices(tag, session);

        int checksumsCompared = host.Log.Checksums.Count;
        Console.WriteLine($"[{tag}] summary: {checksumsCompared} net tick checksums taken, in sync {session.InSync}" +
                          (session.ChecksumReport.Length > 0 ? $" ({session.ChecksumReport})" : ""));
        foreach (var report in session.DesyncReports) Console.WriteLine($"[{tag}] desync report: {report}");
        bool equal = compared.Count >= peers;
        foreach (var report in compared)
        {
            var since = report.Systems.Where(s => s.SinceBuild).Select(s => s.System).ToList();
            Console.WriteLine(!report.Diverged.Any()
                ? $"[{tag}] at tick {world.Tick} equal to {report.PeerName}" + (since.Count > 0 ? $" but for the per-machine values of the build ({string.Join(", ", since)})" : "")
                : $"[{tag}] at tick {world.Tick} different from {report.PeerName}: {string.Join(", ", report.Diverged.Select(s => s.System))}");
            equal &= !report.Diverged.Any();
        }
        if (compared.Count < peers) Console.WriteLine($"[{tag}] {peers - compared.Count} peer(s) sent no state hashes");
        session.Shutdown();
        bool ok = equal && session.InSync && !session.Notices.Any(n => n.Kind is SessionNoticeKind.Desync or SessionNoticeKind.NoSyncStart);
        Console.WriteLine($"[{tag}] result: {(ok ? "in sync, equal" : "DESYNC")}");
        return ok ? 0 : 3;
    }

    static void PrintNotices(string tag, NetSession session)
    {
        while (session.TryTakeNotice(out var notice)) Console.WriteLine($"[{tag}] {notice.Kind}: {notice.Text}");
    }
}
