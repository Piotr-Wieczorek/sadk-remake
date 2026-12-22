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
    /// <c>host</c> and <c>join</c>: two processes play one match in lockstep over the UDP link on 127.0.0.1 (network-session.md §3,
    /// docs/remake/multiplayer.md §2).
    /// The host opens the session on a map (<c>--slots</c> names the joiners' slots as <c>remote</c>), waits until every
    /// human slot is filled, starts the loading; each side builds its world from the session's setup, runs <c>--ticks</c>
    /// ticks with its own <c>--commands</c> script, then the sides exchange their per-system state hashes and print a
    /// summary. Exit code 0: in sync and equal at the end; 3: a desync or a difference; 1: an error or a refusal.
    /// <para>
    /// Assetshare (docs/remake/multiplayer.md §4): the host sends the room's map and the mods of its set to who asks. A joiner refused
    /// for a map it lacks, or for a set that differs, fetches what is missing from the host (into the user folder's
    /// <c>maps-received/</c> and the game folder's <c>mods/received/</c>), loads the host's set and joins again, up to three rounds;
    /// <c>--no-fetch</c> leaves it refused.
    /// </para>
    /// </summary>
    static int NetCommand(Dictionary<string, string> opts, bool hosting)
    {
        Console.WriteLine($"game {Sadk.Engine.Mods.EngineInfo.Version}, lockstep build {Sadk.Session.LockstepBuild.Short}");
        var mapName = opts.GetValueOrDefault("map") is { Length: > 0 } m ? m
            : hosting ? throw new InvalidOperationException("--map=<name> needed") : "";
        var (_, output) = Locate(opts);
        var enabled = opts.TryGetValue("enable", out var list) ? list.Split(',', StringSplitOptions.RemoveEmptyEntries) : Array.Empty<string>();
        bool fetch = !hosting && !opts.ContainsKey("no-fetch");
        Sadk.Engine.Mods.RoomMods? room = null;
        for (int round = 1; ; round++)
        {
            // the host's map brings its mods; a joiner names the map (--map) to have them loaded before it joins, since they are part of the
            // content hash; after a fetch it is the room's map with the host's mods
            if (LoadModSetFor(opts, output, enabled, mapName, room) is not { } loaded) return 1;
            if (!hosting && mapName.Length == 0) MountMaps(loaded.Vfs, null);
            var retry = new JoinRetry();
            int code = RunNet(loaded.Set, loaded.Vfs, MapName(mapName), opts, hosting, retry);
            var wanted = fetch && retry.Needs is { } needs
                ? RoomFetch.Wanted(needs, loaded.Vfs, new Sadk.Engine.Mods.InstalledMods(Catalog(opts), enabled, ""))
                : Array.Empty<AssetRequest>();
            // the fetch runs on the link the join ran on, a mod's of the loaded set included, so before the set goes
            bool fetched = retry.Needs is not null && code != 0 && wanted.Count > 0 && round <= 3 && Fetch(opts, retry, wanted);
            loaded.Set.Unload();
            loaded.Vfs.Dispose();
            if (retry.Needs is null || code == 0) return code;
            if (wanted.Count == 0)
            {
                // the map is here and the set has the host's mods: what differs is no file (the engine, the build, a setting)
                if (fetch && room is null)
                {
                    room = RoomFetch.RoomModsOf(retry.Needs);
                    mapName = MapOf(output, retry.Needs) ?? mapName;
                    Console.WriteLine("[join] joining again with the host's mods");
                    continue;
                }
                return code;
            }
            if (!fetched) return 1;
            room = RoomFetch.RoomModsOf(retry.Needs);
            mapName = MapOf(output, retry.Needs) ?? mapName;
            Console.WriteLine($"[join] joining again on {mapName} with the host's mods");
        }
    }

    // the socket of a UDP link, the ladder's included
    static UdpNode? NodeOf(INetLink link) => link switch
    {
        UdpLink u => u.Node,
        LadderLink l => l.Link.Node,
        _ => null,
    };

    // --reconnector=<host wait>,<client waits>,<retries>,<waits failed>
    static ReconnectorTimes ReconnectorOption(Dictionary<string, string> opts, ReconnectorTimes ini)
    {
        if (opts.GetValueOrDefault("reconnector") is not { Length: > 0 } text) return ini;
        var v = text.Split(',').Select(t => double.Parse(t, System.Globalization.CultureInfo.InvariantCulture)).ToArray();
        if (v.Length != 4) throw new InvalidOperationException("--reconnector=<host wait>,<client waits>,<retries>,<waits failed>");
        return new ReconnectorTimes { HostWaitForClients = v[0], ClientWaits = v[1], ClientRetries = (int)v[2], ClientWaitsFailed = v[3] };
    }

    // --rendezvous=<host[:port]>: the lobby's rendezvous (Rendezvous.DefaultPort without a port)
    static IPEndPoint? RendezvousOption(Dictionary<string, string> opts)
    {
        if (opts.GetValueOrDefault("rendezvous") is not { Length: > 0 } text) return null;
        var (host, port) = text.LastIndexOf(':') is var i and > 0 && int.TryParse(text[(i + 1)..], out int p) ? (text[..i], p) : (text, Rendezvous.DefaultPort);
        return new IPEndPoint(NetAddress.Resolve(host), port);
    }

    // --ladder=direct,punch,relay: the rungs a joiner tries (all without the option)
    static LadderRungs LadderOption(Dictionary<string, string> opts) =>
        opts.GetValueOrDefault("ladder") is { Length: > 0 } text
            ? text.Split(',', StringSplitOptions.RemoveEmptyEntries | StringSplitOptions.TrimEntries).Aggregate((LadderRungs)0, (all, r) => all | r switch
            {
                "direct" => LadderRungs.Direct,
                "punch" => LadderRungs.Punched,
                "relay" => LadderRungs.Relayed,
                _ => throw new InvalidOperationException($"--ladder: {r} is no rung (direct, punch, relay)"),
            })
            : LadderRungs.All;

    /// <summary>
    /// What a refused joiner needs to try again after a fetch: what the room needs and where its host is.
    /// </summary>
    sealed class JoinRetry
    {
        public RoomNeeds? Needs;
        public string Host = "";
        public int Port;
    }

    // the logical path of the room's map among the installed and received ones
    static string? MapOf(string output, RoomNeeds needs)
    {
        using var vfs = Files(output);
        return MatchMaps.FindByGuid(vfs, needs.MapGuid.Value, needs.MapHash)?.Path;
    }

    /// <summary>
    /// The link a run's sessions go on (<c>--transport</c>): the UDP link (null name), the plain TCP link of the tests (<c>tcp</c>), or
    /// a link of the registry by its name (<see cref="NetLinks"/>: <c>engine.udp</c>, <c>engine.tcp</c>, a mod's). Null kind and a
    /// name: no such link.
    /// </summary>
    static (string? Name, bool Tcp, NetLinkKind? Kind) TransportOption(Dictionary<string, string> opts)
    {
        string? name = opts.GetValueOrDefault("transport") is { Length: > 0 } tn ? tn : null;
        if (name is null || string.Equals(name, "udp", StringComparison.OrdinalIgnoreCase)) return (null, false, null);
        if (string.Equals(name, "tcp", StringComparison.OrdinalIgnoreCase)) return (name, true, null);
        return (name, false, NetLinks.For(name));
    }

    /// <summary>
    /// Fetches what a room needs from its host and keeps it (<see cref="RoomFetch"/>), on the link the join ran on (docs/remake/multiplayer.md
    /// §4): the lobby's ladder, the UDP link, the TCP link or a link of the registry; false (after the reason is printed) when not all
    /// of it came.
    /// </summary>
    static bool Fetch(Dictionary<string, string> opts, JoinRetry retry, IReadOnlyList<AssetRequest> wanted)
    {
        var network = new UdpNodeOptions { LossPercent = IntOption(opts, "loss", 0), LossSeed = IntOption(opts, "loss-seed", 0) };
        var address = NetAddress.Resolve(retry.Host);
        double wait = SecondsOption(opts, "wait", 60) ?? 60;
        var (linkName, useTcp, namedLink) = TransportOption(opts);
        Console.WriteLine($"[join] fetching from the host{(linkName is null ? "" : $" on {linkName}")}: {string.Join(", ", wanted)}");
        var clock = Stopwatch.StartNew();
        var to = new IPEndPoint(address, retry.Port);
        var path = LanNetworks.IsLocal(address) ? LinkPath.Lan : LinkPath.Direct;
        // through the same ladder, or on the same link, as the join
        using var fetch = new RoomFetch(
            namedLink is not null ? namedLink.Connect(new NetLinkConnect(to, path, TimeSpan.FromSeconds(wait)))
            : useTcp ? TcpLink.Connect(retry.Host, retry.Port, TimeSpan.FromSeconds(wait))
            : RendezvousOption(opts) is { } server
                ? LadderLink.Connect(LadderOption(opts).HasFlag(LadderRungs.Direct) ? to : null, server, IntOption(opts, "game-id", 0), null, network, LadderOption(opts))
                : UdpLink.Connect(to, new UdpHello(path), network),
            wanted, RoomFetch.DefaultPartFolder);
        while (!fetch.Done)
        {
            fetch.Pump();
            if (clock.Elapsed.TotalSeconds > wait)
            {
                Console.WriteLine($"[join] error: the fetch did not end within {wait} s");
                return false;
            }
            Thread.Sleep(2);
        }
        foreach (var r in fetch.Results)
            Console.WriteLine(r.Bytes is { } bytes ? $"[join] received {r.Name}: {bytes.Length} bytes in {clock.ElapsedMilliseconds} ms" : $"[join] not received: {r.Request}: {Say(r.Refusal ?? "")}");
        if (fetch.Failure is { } failure)
        {
            Console.WriteLine($"[join] error: {Say(failure)}");
            return false;
        }
        try
        {
            foreach (var line in fetch.Store(Path.Combine(GameFolder(opts), "mods"))) Console.WriteLine($"[join] kept {line}");
        }
        catch (Exception e) when (e is IOException or InvalidDataException or UnauthorizedAccessException)
        {
            Console.WriteLine($"[join] error: {e.Message}");
            return false;
        }
        return true;
    }

    // a host's refusal in words
    static string Say(string refusal) => AssetRefusal.Parse(refusal) switch
    {
        (AssetRefusal.Forbidden, [var mod, ..]) => $"the author of {mod} does not want it passed on (Transfer forbidden)",
        (AssetRefusal.NotRoom, [var what, ..]) => $"the host does not send {what}: it is not the room's",
        var (key, _) => key,
    };

    static double? SecondsOption(Dictionary<string, string> opts, string key, double? fallback)
    {
        if (!opts.TryGetValue(key, out var v)) return fallback;
        return double.TryParse(v, NumberStyles.Float, CultureInfo.InvariantCulture, out var s) && s > 0 ? s : null;
    }

    [System.Runtime.CompilerServices.MethodImpl(System.Runtime.CompilerServices.MethodImplOptions.NoInlining)]
    static int RunNet(Sadk.Engine.Mods.ModSet set, VirtualFileSystem vfs, string mapName, Dictionary<string, string> opts, bool hosting, JoinRetry retry)
    {
        var catalog = set.Simulation!;
        int port = IntOption(opts, "port", 5479);
        string hostAddr = opts.GetValueOrDefault("host") is { Length: > 0 } h ? h : "127.0.0.1";
        // --lan: the LAN game (docs/remake/multiplayer.md §2): the host announces its room to the network.ini broadcast port (from
        // the UDP link's socket, or from one of its own for another link), the joiner searches the network and joins the first game
        // it finds (--game=<name>: the one of that name)
        bool lan = opts.ContainsKey("lan");
        // the match transport is the UDP link; --transport=tcp the plain TCP link of the tests; any other name a link of the
        // registry (NetLinks: engine.udp, engine.tcp, a mod's); a fetch of the room's map and mods goes on the same link
        var (linkName, useTcp, namedLink) = TransportOption(opts);
        if (linkName is not null && !useTcp && namedLink is null)
        {
            Console.WriteLine($"[net] error: no link named {linkName} (links: udp, tcp, {string.Join(", ", NetLinks.Names)})");
            return 1;
        }
        // the lobby's connection ladder speaks to the rendezvous from the UDP link's own socket: no other link has one to lend it
        if (linkName is not null && opts.ContainsKey("rendezvous"))
        {
            Console.WriteLine($"[net] error: --rendezvous needs the engine's UDP link: the lobby's connection ladder (the rendezvous, the hole punch " +
                              $"and the relay, docs/remake/multiplayer.md §3) runs on its socket, and --transport={linkName} has none");
            return 1;
        }
        // --loss=<percent>: the UDP socket drops that share of what arrives (an impaired network, for measurements)
        var network = new UdpNodeOptions { LossPercent = IntOption(opts, "loss", 0), LossSeed = IntOption(opts, "loss-seed", 0) };
        var ini = vfs.Find(NetworkIni.FileName) is { } iniEntry ? NetworkIni.Parse(vfs.ReadAllBytes(iniEntry)) : new NetworkIni();
        // --rendezvous=<host[:port]> --game-id=<n>: a lobby game's connection ladder (docs/remake/multiplayer.md §3) through the lobby's
        // rendezvous; the host registers, the joiner climbs direct, punched, relayed (--ladder=direct,punch,relay leaves rungs out)
        var rendezvousServer = RendezvousOption(opts);
        int gameId = IntOption(opts, "game-id", 0);
        LanAnnouncement? announcement = null;
        Rendezvous? rendezvous = null;
        double wait = SecondsOption(opts, "wait", 60) ?? 60;
        var tag = hosting ? "host" : "join";
        var options = new NetSessionOptions
        {
            Name = opts.GetValueOrDefault("name") is { Length: > 0 } n ? n : tag,
            ContentHash = NetSession.ContentHash(MatchIdentity.Of(catalog, set.Registry)),
            Password = opts.GetValueOrDefault("password"),
            PingSeconds = SecondsOption(opts, "ping", 2.5),
            StallTimeoutSeconds = SecondsOption(opts, "stall-timeout", 30),
            FindMap = (guid, hash) => MatchMaps.FindByGuid(vfs, guid.Value, hash)?.Name,
            // --reconnect=<s>: how long a host keeps a dropped player's slot (0: the original's rules); --reconnector=<host wait>,
            // <client waits>,<retries>,<waits failed>: network.ini's [Reconnector] for a test
            ReconnectSeconds = SecondsOption(opts, "reconnect", 60) ?? 0,
            Reconnector = ReconnectorOption(opts, ini.Reconnector),
        };
        Console.WriteLine($"[{tag}] transport {(namedLink is not null ? linkName : useTcp ? "tcp" : network.LossPercent > 0 ? $"udp, {network.LossPercent} % loss" : "udp")}, content hash {options.ContentHash:x8}, protocol {options.ProtocolVersion:x8}");

        LoadedMap? map = null;
        NetSession? session = null;
        LadderLink? ladderLink = null;
        AssetServer? assets = null;
        int assetLog = 0;
        void PumpAssets()
        {
            if (assets is null) return;
            assets.Pump();
            while (assetLog < assets.Log.Count) Console.WriteLine($"[host] assetshare: {assets.Log[assetLog++]}");
        }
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
                if (namedLink is not null)
                {
                    link = namedLink.Listen(new NetLinkListen(bindIp, port));
                    boundPort = link is IListeningLink listening ? listening.Port : port;
                }
                else if (useTcp)
                {
                    var tcp = TcpLink.Listen(bindIp, port);
                    link = tcp;
                    boundPort = tcp.Port;
                }
                else
                {
                    var udp = UdpLink.Listen(bindIp, port, network);
                    link = udp;
                    boundPort = udp.Port;
                    if (rendezvousServer is not null)
                    {
                        rendezvous = new Rendezvous(udp.Node, rendezvousServer);
                        rendezvous.Register(gameId, Rendezvous.OwnAddresses(udp.Port));
                        Console.WriteLine($"[host] registered at the rendezvous {rendezvousServer} as game {gameId}");
                    }
                }
                var guid = map.Map.Info.GuidValid ? new NetGuid(new Guid(map.Map.Info.Guid)) : NetGuid.Empty;
                var brings = Sadk.Engine.Mods.MapBrings.Of(vfs, map.Ref.Path);
                session = NetSession.Host(link, catalog.Commands, options, setup, catalog.MatchSettings().Record, guid,
                    RoomNeeds.Of(MatchIdentity.Of(catalog, set.Registry), map.Ref.Path, guid, map.Ref.ContentHash,
                        brings.Scripts.Count > 0 || brings.Mods.Any(m => m.Source.HasCode)));
                Console.WriteLine($"[host] session on {bindIp}:{boundPort}: {map.Ref.Path}, {session.Description.MaxPlayers} players, waiting for the human slots");
                var hosted = session;
                assets = new AssetServer(session.Files, new RoomAssets(vfs, () => hosted.Description.Needs, () => set.Mods.Select(m => m.Source)).Provide);
                if (lan)
                {
                    announcement = new LanAnnouncement(session, ini);
                    Console.WriteLine($"[host] announced on the LAN to UDP port {announcement.ListPort}: game '{announcement.Info.GameName}'");
                }
                // as the game's Start: every player says ready (a joiner does once it has the room's map, assetshare may come first)
                session.SendPlayerReady(true);
                while (!(session.Description.AreAllSlotsReady() && session.StartLoading()))
                {
                    session.Pump();
                    PumpAssets();
                    if (rendezvous is not null)
                    {
                        rendezvous.Pump();
                        while (rendezvous.TryTakePeer(out var peer))
                            Console.WriteLine($"[host] {peer.Outside} meets the game through the rendezvous{(peer.Relay is { } r ? $", relay {r}" : "")}");
                    }
                    announcement?.Pump();
                    PrintNotices(tag, session);
                    if (clock.Elapsed.TotalSeconds > wait) throw new TimeoutException($"the human slots were not filled within {wait} s");
                    Thread.Sleep(10);
                }
            }
            else
            {
                if (lan) (hostAddr, port) = FindLanGame(ini, opts.GetValueOrDefault("game"), clock, wait);
                INetLink link;
                if (namedLink is not null) link = namedLink.Connect(new NetLinkConnect(new IPEndPoint(NetAddress.Resolve(hostAddr), port), LinkPath.Direct, TimeSpan.FromSeconds(wait)));
                else if (useTcp) link = TcpLink.Connect(hostAddr, port, TimeSpan.FromSeconds(wait));
                else if (rendezvousServer is not null)
                {
                    var rungs = LadderOption(opts);
                    var ladder = LadderLink.Connect(rungs.HasFlag(LadderRungs.Direct) ? new IPEndPoint(NetAddress.Resolve(hostAddr), port) : null,
                        rendezvousServer, gameId, null, network, rungs);
                    ladderLink = ladder;
                    link = ladder;
                }
                else
                {
                    var address = NetAddress.Resolve(hostAddr);
                    link = UdpLink.Connect(new IPEndPoint(address, port), new UdpHello(LanNetworks.IsLocal(address) ? LinkPath.Lan : LinkPath.Direct), network);
                }
                session = NetSession.Join(link, catalog.Commands, options);
            }
            bool ready = false;
            bool saidPath = false;
            while (!session.LoadingRequested)
            {
                session.Pump();
                if (ladderLink is { Path: not LinkPath.Unknown } climbed && !saidPath)
                {
                    saidPath = true;
                    Console.WriteLine($"[join] reached the host {climbed.Path}{(climbed.Failures.Count > 0 ? $" after: {string.Join("; ", climbed.Failures)}" : "")}");
                }
                if (!hosting && !ready && session.Failure is null && session.LocalSlot >= 0 && session.Description.MapName.Length > 0)
                    ready = session.SendPlayerReady(true);
                announcement?.Pump();
                PrintNotices(tag, session);
                if (session.Failure is { } failure)
                {
                    if (!hosting)
                    {
                        // a refusal assetshare may mend: a map that is not here, or a set that differs (NetCommand fetches and joins again)
                        retry.Needs = session.RefusedNeeds ?? (failure.Contains(NetSession.MapNotExisting, StringComparison.Ordinal) ? session.Description.Needs : null);
                        (retry.Host, retry.Port) = (hostAddr, port);
                    }
                    throw new InvalidOperationException($"refused: {failure}{Needed(session.RefusedNeeds, RoomNeeds.Of(MatchIdentity.Of(catalog, set.Registry)))}");
                }
                if (clock.Elapsed.TotalSeconds > wait) throw new TimeoutException($"the match did not start within {wait} s");
                Thread.Sleep(10);
            }
        }
        catch (Exception e) when (e is IOException or InvalidDataException or FormatException or TimeoutException or System.Net.Sockets.SocketException or InvalidOperationException)
        {
            announcement?.Dispose();
            session?.Dispose();
            Console.WriteLine($"[{tag}] error: {e.Message}");
            return 1;
        }
        // BC_Stop: the match starts loading (BeginGameStarting S 0040b170); the room takes no one any more
        rendezvous?.Dispose();
        announcement?.Pump();
        if (announcement is not null) Console.WriteLine($"[host] LAN announcement {(announcement.Active ? "still open" : "closed")} at the start of the loading");
        announcement?.Dispose();

        MatchSetup localSetup;
        if (session.Description.Setup is null)
        {
            // a room (the game's LAN or lobby host): the map by the session's GUID, the setup as SetupSession S 004562d0 fills it
            if (map is null)
            {
                if (MatchMaps.FindByGuid(vfs, session.Description.MapGuid.Value, session.Description.Needs?.MapHash ?? "") is not { } found)
                {
                    Console.WriteLine($"[{tag}] error: Map not found: '{session.Description.MapName}'");
                    session.Dispose();
                    return 1;
                }
                map = MatchMaps.Load(vfs, set.Registry, found.Path);
            }
            localSetup = session.BuildRoomSetup(map.Ref);
        }
        else
        {
            localSetup = session.LocalSetup;
            var named = localSetup.Map ?? throw new InvalidOperationException("the session's setup has no map");
            // the setup names the host's package; a joiner's copy may lie elsewhere (received from the host): found by the GUID and the hash,
            // and the setup keeps the host's name, so both sides record the same
            if (map is null && MatchMaps.Find(vfs, named.Path) is null
                && MatchMaps.FindByGuid(vfs, session.Description.MapGuid.Value, session.Description.Needs?.MapHash ?? "") is { } copy)
                named = named with { Path = copy.Path };
            map ??= MatchMaps.Load(vfs, set.Registry, named);
        }
        var scriptSource = set.MatchScripts is { } support ? map.ScriptSource(vfs, support, _ => { }, AllowsMapCode(opts)) : null;
        var world = new World(catalog, localSetup, new WorldInputs(set.Registry, map.Map, scriptSource) { MatchSettings = session.MatchSettings });
        // --desync-at=<tick>: one unit of this side's castle stock changes at the tick, outside the lockstep (a real divergence);
        // --desync-at=<tick>:<part>: from the tick on this side's check and state hashes differ in that part (a part of
        // World.CheckParts, "random" or "ids"), as if its state had parted, until a resync brings the host's world: how soon each
        // part's difference is seen (docs/remake/multiplayer.md §6)
        var desyncText = opts.GetValueOrDefault("desync-at") ?? "";
        int? desyncAt = opts.ContainsKey("desync-at") ? int.Parse(desyncText.Split(':')[0] is { Length: > 0 } dt ? dt : "0", System.Globalization.CultureInfo.InvariantCulture) : null;
        string? desyncPart = desyncText.Split(':') is [_, var dp] && dp.Length > 0 ? dp : null;
        bool tainted = false;
        NetTickCheck Check(World w, int netTick)
        {
            var c = w.ComputeNetTickCheck(netTick);
            if (!tainted) return c;
            return desyncPart switch
            {
                "random" => c with { Random = c.Random ^ 1 },
                "ids" => c with { Ids = c.Ids ^ 1 },
                _ => w.CheckParts[c.Part] == desyncPart ? c with { Hash = ~c.Hash } : c,
            };
        }
        IReadOnlyList<(string Id, uint Hash)> StateHashes(World w)
        {
            var hashes = w.ComputeStateHashes();
            if (!tainted) return hashes;
            // a piece of a system (<id>/<piece>) taints the system's state hash
            string id = desyncPart is "random" or "ids" ? World.HeadPart : desyncPart!.Split('/')[0];
            return hashes.Select(h => h.Id == id ? (h.Id, ~h.Hash) : h).ToArray();
        }
        SimHostOptions HostOptions() => SimHostOptions.For(set, session.LocalPlayer) with { Fences = true, Check = desyncPart is null ? null : Check };
        void Attach(World w)
        {
            session.StateHashes = () => StateHashes(w);
            session.CheckParts = w.CheckParts;
        }
        if (desyncPart is not null && desyncPart is not ("random" or "ids") && !world.CheckParts.Contains(desyncPart))
        {
            Console.WriteLine($"[{tag}] error: --desync-at names the part {desyncPart}, which the match does not have (parts: random, ids, {string.Join(", ", world.CheckParts)})");
            world.Drop();   // no host took it
            session.Dispose();
            return 1;
        }
        // the mods' transports wrap the session (docs/remake/multiplayer.md §2 "Links")
        var transport = CommandTransports.Apply(session, localSetup, session.LocalSlot);
        var host = new SimHost(world, transport, HostOptions());
        Attach(world);
        host.Flush();
        Console.WriteLine($"[{tag}] player {session.LocalPlayer} on {map.Ref.Path}, game seed {localSetup.GameSeed:x8}; net tick 0 check {host.Log.Checksums[0].Value}, state hash {world.ComputeStateHash():x8}, {world.CheckParts.Count} parts in turn");
        foreach (var (name, value) in session.MatchSettings) Console.WriteLine($"[{tag}]   match setting {name} = {value}");

        var script = opts.GetValueOrDefault("commands") is { Length: > 0 } path ? ReadScript(path, set) : new List<(int Tick, IGameCommand Command)>();
        int end = IntOption(opts, "ticks", 1000);
        // --cut-at=<tick>:<seconds>: this side's socket hears nothing for that long (the link ends, the player comes back);
        // --die-at=<tick>: this side's process ends without a word (its players change host)
        var cut = opts.GetValueOrDefault("cut-at") is { Length: > 0 } cutText && cutText.Split(':') is [var ct, var cs]
            ? (Tick: int.Parse(ct, System.Globalization.CultureInfo.InvariantCulture), Seconds: double.Parse(cs, System.Globalization.CultureInfo.InvariantCulture))
            : ((int Tick, double Seconds)?)null;
        int? dieAt = opts.ContainsKey("die-at") ? IntOption(opts, "die-at", 0) : null;
        // --save-at=<tick>:<file>: this side's world saved to the file after the tick (a save of the running match);
        // --load-at=<tick>:<file>: the host loads the save file into the running match at the tick (docs/remake/multiplayer.md §9)
        static (int Tick, string Path)? TickFile(string? text) =>
            text is { Length: > 0 } && text.IndexOf(':') is var colon and > 0
                ? (int.Parse(text[..colon], System.Globalization.CultureInfo.InvariantCulture), text[(colon + 1)..]) : null;
        var saveAt = TickFile(opts.GetValueOrDefault("save-at"));
        var loadAt = TickFile(opts.GetValueOrDefault("load-at"));
        Stopwatch? cutClock = null;
        // a resync (docs/remake/multiplayer.md §5): the host's world as a save, loaded here, driven on from the host's tick
        void Resynced(ResyncLoad load)
        {
            var save = SaveGame.Parse(load.Save, set.Registry);
            save.Seats = localSetup.Slots.Select(s => s.Kind).ToArray();
            var loaded = World.Load(catalog, set.Registry, save, scriptSource);
            // the host's world is the host's: what this side played as parted is gone with its own (dropped, SimHost.Dispose)
            host.Dispose();
            world = loaded;
            tainted = false;
            host = SimHost.Resume(world, CommandTransports.Apply(session, world.Setup, session.LocalSlot), HostOptions(), load.At);
            Attach(world);
            host.Flush();
            session.ResyncDone(load.Round);
            Console.WriteLine($"[{tag}] resync {load.Round}: the host's world loaded at tick {world.Tick} (net tick {load.At.NetTick}), state hash {world.ComputeStateHash():x8}");
        }
        // the host's load into the running match: the save loaded with this side's seats, driven on from the held net tick at the
        // save's tick, and handed to the players as a resync's world
        void LoadedIntoMatch(NetTickState at, byte[] bytes)
        {
            var save = SaveGame.Parse(bytes, set.Registry);
            save.Seats = localSetup.Slots.Select(s => s.Kind).ToArray();
            var loaded = World.Load(catalog, set.Registry, save, scriptSource);
            // the running world gives way to the loaded one (dropped, SimHost.Dispose)
            host.Dispose();
            world = loaded;
            tainted = false;
            host = SimHost.Resume(world, CommandTransports.Apply(session, world.Setup, session.LocalSlot), HostOptions(), at with { Tick = world.Tick });
            Attach(world);
            host.Flush();
            session.ProvideMatchLoad(at, world.Tick, host.Save());
            Console.WriteLine($"[{tag}] the save loaded into the match at net tick {at.NetTick}: tick {world.Tick}, state hash {world.ComputeStateHash():x8}");
            // a save made while a cinematic played: the host ends it as a skipped one, as the game's host does
            if (world.View<Sadk.Engine.Simulation.ISacrificesView>() is { Paused: true }
                && set.Simulation!.Commands.TryGet("core.game.cinematicfinished", out var finished))
                Console.WriteLine($"[{tag}] the loaded cinematic ended as a skipped one: {host.Submit((IGameCommand)Activator.CreateInstance(finished.Type)!, force: true)}");
        }
        int next = 0;
        double lastReport = 0;
        var run = Stopwatch.StartNew();
        // the cinematic's pause (the sacrifices'), printed when it begins or ends: a map's cinematic and its end on every side
        bool? cinematicPause = null;
        while (world.Tick < end)
        {
            if (world.View<ISacrificesView>()?.Paused is { } pausedNow && pausedNow != cinematicPause)
            {
                if (cinematicPause is not null || pausedNow)
                    Console.WriteLine($"[{tag}] tick {world.Tick}: the cinematic's pause {(pausedNow ? "begins" : "ends")}");
                cinematicPause = pausedNow;
            }
            if (session.ResyncSaveWanted is { } held && host.Net == held) session.ProvideResyncSave(held, host.Save());
            if (session.ResyncWanted is { } load) Resynced(load);
            if (session.MatchLoadWanted is { } wanted && host.Net == wanted.At) LoadedIntoMatch(wanted.At, wanted.Save);
            if (saveAt is { } sa && world.Tick >= sa.Tick)
            {
                saveAt = null;
                host.SaveFile(sa.Path);
                Console.WriteLine($"[{tag}] saved to {sa.Path} after tick {world.Tick} (--save-at)");
            }
            if (loadAt is { } la && world.Tick >= la.Tick)
            {
                loadAt = null;
                bool taken = session.LoadIntoMatch(SaveGame.ReadPlain(la.Path), world.Setup);
                Console.WriteLine($"[{tag}] tick {world.Tick}: {la.Path} {(taken ? "loads into the match" : "refused by the session")} (--load-at)");
            }
            if (dieAt is { } die && world.Tick >= die)
            {
                Console.WriteLine($"[{tag}] the process ends at tick {world.Tick} without a word (--die-at)");
                Console.Out.Flush();
                Environment.Exit(9);
            }
            if (cut is { } c && world.Tick >= c.Tick && cutClock is null && NodeOf(session.Link) is { } cutNode)
            {
                cutNode.Layer.Deaf = true;
                cutClock = Stopwatch.StartNew();
                Console.WriteLine($"[{tag}] the socket hears nothing from tick {world.Tick} on for {c.Seconds} s (--cut-at)");
            }
            if (cut is { } c2 && cutClock is { } cc && cc.Elapsed.TotalSeconds >= c2.Seconds && NodeOf(session.Link) is { } back && back.Layer.Deaf)
            {
                back.Layer.Deaf = false;
                Console.WriteLine($"[{tag}] the socket hears again at tick {world.Tick}");
            }
            if (desyncAt is { } at0 && world.Tick >= at0)
            {
                desyncAt = null;
                if (desyncPart is not null)
                {
                    tainted = true;
                    Console.WriteLine($"[{tag}] desync played at tick {world.Tick} (net tick {host.Net.NetTick}): this side's {desyncPart} differs from here on");
                }
                else
                {
                    // the test switch: a change only this side makes, outside the lockstep
                    var depot = world.System<Core.Game.Village.VillageSystem>().DepotBuildings.First(b => b.Owner == session.LocalPlayer);
                    var good = depot.OutputStock.Entries.First().Key;
                    depot.OutputStock.AddEntry(good, 1);
                    Console.WriteLine($"[{tag}] desync induced at tick {world.Tick}: one {good.Key} added to player {session.LocalPlayer}'s castle stock here only");
                }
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
        Console.WriteLine($"[{tag}] {end} ticks in {ms} ms: net tick {host.Net.NetTick}, net tick length {world.Session.NetTickLength}, state hash {log.EndStateHash:x8}");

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
        if (session.Resyncs > 0) Console.WriteLine($"[{tag}] resyncs: {session.Resyncs}");

        int checksumsCompared = host.Log.Checksums.Count;
        Console.WriteLine($"[{tag}] summary: {checksumsCompared} net tick checks taken, in sync {session.InSync}" +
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
        host.Dispose();
        // a desync a resync mended is no failure: the end's state hashes and checksums say whether the sides agree
        bool mended = session.Resyncs > 0;
        bool ok = equal && session.InSync && (mended || !session.Notices.Any(n => n.Kind is SessionNoticeKind.Desync or SessionNoticeKind.NoSyncStart));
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
        Console.WriteLine($"[join] searching the LAN: the hosts' records on UDP port {browser.ListenPort}"); 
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

    // what a host that refused the content hash plays with, against this set
    static string Needed(RoomNeeds? needs, RoomNeeds own)
    {
        if (needs is null) return "";
        var mods = needs.Differences(own).Select(d => d.Own is null ? $"{d.Id} {d.Host} is not loaded here" : d.Host is null ? $"{d.Id} {d.Own} is loaded only here"
            : $"{d.Id} is {d.Host} at the host and {d.Own} here{(d.Host == d.Own ? ", with other files" : "")}").ToList();
        return $": the host plays {needs.MapName}{(mods.Count > 0 ? "; " + string.Join("; ", mods) : needs.Engine != own.Engine ? $" with the engine {needs.Engine}" : " with another build")}"
            + (mods.Count > 0 ? "; name its map with --map=<name> to load the map's mods" : "");
    }

    static void PrintNotices(string tag, NetSession session)
    {
        while (session.TryTakeNotice(out var notice)) Console.WriteLine($"[{tag}] {notice.Kind}: {notice.Text}");
    }
}
