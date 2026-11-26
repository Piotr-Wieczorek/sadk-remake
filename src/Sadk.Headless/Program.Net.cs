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
        string hostAddr = opts.GetValueOrDefault("host") is { Length: > 0 } h ? h : "127.0.0.1";
        // --crossplay: the original's wire (protocol 34688, no remake block, the original's build checksum), over TinCat, the
        // world built from the session as the original's SetupSession builds it (a remake standing in for an original peer)
        bool crossplay = opts.ContainsKey("crossplay");
        // --lan: the LAN game (lan-and-transport.md §3.2, §3.3) over TinCat: the host announces its session on the network.ini
        // broadcast port, the joiner searches the network and joins the first game it finds (--game=<name>: the one of that name)
        bool lan = opts.ContainsKey("lan");
        bool useTinCat = crossplay || lan || string.Equals(opts.GetValueOrDefault("transport"), "tincat", StringComparison.OrdinalIgnoreCase);
        var ini = vfs.Find(NetworkIni.FileName) is { } iniEntry ? NetworkIni.Parse(vfs.ReadAllBytes(iniEntry)) : new NetworkIni();
        LanAnnouncement? announcement = null;
        double wait = SecondsOption(opts, "wait", 60) ?? 60;
        var tag = hosting ? "host" : "join";
        var options = new NetSessionOptions
        {
            Name = opts.GetValueOrDefault("name") is { Length: > 0 } n ? n : tag,
            ContentHash = NetSession.ContentHash(MatchIdentity.Of(catalog, set.Registry)),
            Password = opts.GetValueOrDefault("password"),
            PingSeconds = SecondsOption(opts, "ping", 2.5),
            StallTimeoutSeconds = SecondsOption(opts, "stall-timeout", 30),
            FindMap = guid => MatchMaps.FindByGuid(vfs, guid.Value)?.Name,
        };
        if (crossplay)
            options = options.AsCrossplay() with
            {
                // both sides are remakes here: the reference installation's checksum stands for the original's
                ContentHash = NetSession.OriginalDrmFreeBuildChecksum,
            };
        Console.WriteLine($"[{tag}] transport {(useTinCat ? "tincat" : "tcp")}, content hash {options.ContentHash:x8}, protocol {options.ProtocolVersion:x8}");

        LoadedMap? map = null;
        NetSession session;
        var clock = Stopwatch.StartNew();
        try
        {
            if (hosting)
            {
                MatchSetup setup;
                (map, setup) = BuildMatch(set, vfs, mapName, opts);
                // a LAN host listens on every network (a joiner connects to the address its answer came from), unless --host says
                var bindIp = lan && !opts.ContainsKey("host") ? IPAddress.Any
                    : IPAddress.TryParse(hostAddr, out var parsedIp) ? parsedIp : IPAddress.Loopback;
                INetLink link;
                int boundPort;
                if (useTinCat)
                {
                    var tc = TinCatLink.Listen(bindIp, port);
                    link = tc;
                    boundPort = tc.Port;
                }
                else
                {
                    var tcp = TcpLink.Listen(bindIp, port);
                    link = tcp;
                    boundPort = tcp.Port;
                }
                session = crossplay
                    ? HostCrossplayRoom(link, catalog.Commands, options, map, opts)
                    : NetSession.Host(link, catalog.Commands, options, setup, catalog.MatchSettings().Record,
                        map.Map.Info.GuidValid ? new NetGuid(new Guid(map.Map.Info.Guid)) : NetGuid.Empty);
                Console.WriteLine($"[host] session on {bindIp}:{boundPort}: {map.Ref.Path}, {session.Description.MaxPlayers} players, waiting for the human slots");
                if (lan)
                {
                    announcement = new LanAnnouncement(session, boundPort, ini);
                    Console.WriteLine($"[host] announced on the LAN: UDP port {announcement.ListenPort}, game '{announcement.Info.GameName}'");
                }
                while (!session.StartLoading())
                {
                    session.Pump();
                    announcement?.Pump();
                    PrintNotices(tag, session);
                    if (clock.Elapsed.TotalSeconds > wait) throw new TimeoutException($"the human slots were not filled within {wait} s");
                    Thread.Sleep(10);
                }
            }
            else
            {
                if (lan) (hostAddr, port) = FindLanGame(ini, opts.GetValueOrDefault("game"), clock, wait);
                INetLink link = useTinCat
                    ? TinCatLink.Connect(hostAddr, port, TimeSpan.FromSeconds(wait))
                    : TcpLink.Connect(hostAddr, port, TimeSpan.FromSeconds(wait));
                session = NetSession.Join(link, catalog.Commands, options);
            }
            while (!session.LoadingRequested)
            {
                session.Pump();
                announcement?.Pump();
                PrintNotices(tag, session);
                if (session.Failure is { } failure) throw new InvalidOperationException($"refused: {failure}");
                if (clock.Elapsed.TotalSeconds > wait) throw new TimeoutException($"the match did not start within {wait} s");
                Thread.Sleep(10);
            }
        }
        catch (Exception e) when (e is IOException or InvalidDataException or FormatException or TimeoutException or System.Net.Sockets.SocketException or InvalidOperationException)
        {
            announcement?.Dispose();
            Console.WriteLine($"[{tag}] error: {e.Message}");
            return 1;
        }
        // BC_Stop: the match starts loading (BeginGameStarting S 0040b170)
        announcement?.Pump();
        if (announcement is not null) Console.WriteLine($"[host] LAN announcement {(announcement.Active ? "still open" : "closed")} at the start of the loading");
        announcement?.Dispose();

        MatchSetup localSetup;
        if (session.Description.Setup is null)
        {
            // the original's wire: the map by the session's GUID, the setup as SetupSession S 004562d0 fills it
            if (map is null)
            {
                if (MatchMaps.FindByGuid(vfs, session.Description.MapGuid.Value) is not { } found)
                {
                    Console.WriteLine($"[{tag}] error: Map not found: '{session.Description.MapName}'");
                    session.Dispose();
                    return 1;
                }
                map = MatchMaps.Load(vfs, set.Registry, found.Path);
            }
            localSetup = session.BuildCrossplaySetup(map.Ref, tribe => NetSession.NationForTribe(set.Registry, tribe));
        }
        else
        {
            localSetup = session.LocalSetup;
            map ??= MatchMaps.Load(vfs, set.Registry, localSetup.Map ?? throw new InvalidOperationException("the session's setup has no map"));
        }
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
        // the original's wire carries no state hashes: there the checksums alone judge the run
        int peers = session.IsCrossplay ? 0 : Math.Max(0, session.ExpectedChecksums - 1);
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

    /// <summary>
    /// <c>join --lan</c>: the network searched (<see cref="LanBrowser"/> on <c>network.ini</c>'s broadcast port) until a game shows
    /// (the one named <paramref name="game"/> when given), within <paramref name="wait"/> seconds of <paramref name="clock"/>;
    /// its address and game port.
    /// </summary>
    static (string Host, int Port) FindLanGame(NetworkIni ini, string? game, Stopwatch clock, double wait)
    {
        using var browser = new LanBrowser(ini);
        Console.WriteLine($"[join] searching the LAN: UDP port {browser.ListenPort}, broadcast to port {ini.BroadcastPort + 1}" +
                          $" and the directed broadcasts {string.Join(", ", LanBrowser.DirectedBroadcasts())}");
        int seen = -1;
        while (clock.Elapsed.TotalSeconds <= wait)
        {
            browser.Pump();
            if (browser.Version != seen)
            {
                seen = browser.Version;
                foreach (var g in browser.Games)
                    Console.WriteLine($"[join]   found '{g.GameName}' at {LanAddress.Format(g)}: {g.MapName}, {g.ConnectedHumans}/{g.MaxPlayers} humans");
            }
            var hit = browser.Games.FirstOrDefault(g => game is not { Length: > 0 } || string.Equals(g.GameName, game, StringComparison.OrdinalIgnoreCase));
            if (hit is { HostAddress: { } address })
            {
                Console.WriteLine($"[join] joining '{hit.GameName}' at {LanAddress.Format(hit)}");
                return (address.ToString(), hit.GamePort);
            }
            Thread.Sleep(10);
        }
        throw new TimeoutException($"no LAN game{(game is { Length: > 0 } ? $" named '{game}'" : "")} answered within {wait} s");
    }

    /// <summary>
    /// The host's room on the original's wire (<c>--crossplay</c>): <see cref="NetSession.HostRoom"/> on the map's name and
    /// GUID with as many slots as the map has start positions (at most six); <c>--slots</c> names the slots after the
    /// host's, in order: <c>remote</c> (open for a joiner, the default), <c>computer</c> (an AI) or <c>closed</c>.
    /// </summary>
    static NetSession HostCrossplayRoom(INetLink link, CommandRegistry commands, NetSessionOptions options, LoadedMap map, Dictionary<string, string> opts)
    {
        var guid = map.Map.Info.GuidValid ? new NetGuid(new Guid(map.Map.Info.Guid)) : NetGuid.Empty;
        int players = Math.Clamp(map.Map.Info.StartPositions.Count, 1, SessionDescription.SlotCount);
        var session = NetSession.HostRoom(link, commands, options, Path.GetFileNameWithoutExtension(map.Ref.Path), guid, players,
            startResources: (sbyte)IntOption(opts, "resources", 2), winCondition: (sbyte)IntOption(opts, "win", 0),
            fogOfWar: (sbyte)(opts.ContainsKey("reveal") ? 1 : 0));
        var kinds = opts.GetValueOrDefault("slots")?.Split(',', StringSplitOptions.TrimEntries) ?? Array.Empty<string>();
        for (int i = 0; i < kinds.Length && i + 1 < players; i++)
        {
            int slot = i + 1;
            switch (kinds[i].ToLowerInvariant())
            {
                case "computer":
                case "ai":
                    session.SetSlotSetup(slot, SlotKindNet.Ai, 0, -1, (sbyte)slot, -1);
                    break;
                case "closed":
                    session.SetSlotSetup(slot, SlotKindNet.Closed, -1, -1, -1, -1);
                    break;
            }
        }
        return session;
    }

    static void PrintNotices(string tag, NetSession session)
    {
        while (session.TryTakeNotice(out var notice)) Console.WriteLine($"[{tag}] {notice.Kind}: {notice.Text}");
    }
}
