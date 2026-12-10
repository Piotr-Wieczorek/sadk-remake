using Core.Game.Transport;
using Core.Game.Village;
using MatchPieceMod;
using Sadk.Engine;
using Sadk.Engine.Mods;
using Sadk.Engine.Simulation;
using Sadk.Session;
using Sadk.Session.Net;
using SimTestTypes;

namespace Sadk.Tests.Simulation;

/// <summary>
/// Named pieces and systems per match (mod-surface.md P17): a bool match setting switches a piece or a system in or out of
/// each match, a <see cref="MatchSettingAttribute"/> property is set for each match, and the match records the stacks with
/// their values in its identity, its saves and its command log; the join gate hashes the mod set without the profile's
/// values, which the host gives every peer; two matches of one process keep their own pieces (P15). The test mod
/// <c>tests/TestMods/MatchPieceMod</c> charges a toll for every route core.game's next hop hands out, into a system of its own.
/// </summary>
public sealed class MatchPieceTests
{
    const string MapName = "MP_2P_steinfjord";

    static readonly string NextHopKey = $"{TransportNames.NextHopRegistry}:{TransportNames.NextHop}";

    static string TollStack(int coins) =>
        $"core.game:Core.Game.Transport.NetNextHop>matchpiece:MatchPieceMod.TollRouter[tollCoins={coins}]";

    static SimulationSource Toll => new("matchpiece", new[] { typeof(TollRouter).Assembly });

    /// <summary>
    /// <c>{core.game, matchpiece}</c> with the mod's match settings as the profile gives them (<c>("toll", "true")</c>);
    /// unnamed ones at their defaults (off, 2 coins).
    /// </summary>
    static SimulationCatalog TollCatalog(params (string Name, string Value)[] profile)
    {
        var values = new ModSettings();
        values.Declare("matchpiece", new TollSettings());
        values.SetValues(profile.Select(s => ($"matchpiece.{s.Name}", s.Value)));
        var c = SimKit.Build(new[] { SimKit.CoreGame, Toll }, values,
            new[] { ("core.game", EngineInfo.Version.ToString()), ("matchpiece", "1.0.0") });
        Assert.Empty(c.Diagnostics.Errors);
        return c;
    }

    static (string, string)[] Values(bool toll, int coins) =>
        new[] { ("matchpiece.toll", toll ? "true" : "false"), ("matchpiece.tollCoins", coins.ToString()) };

    static INextHop Router(World world) =>
        world.Named.TryGet<INextHop>(TransportNames.NextHopRegistry, TransportNames.NextHop, out var p) ? p : throw new KeyNotFoundException();

    static World Mapless(SimulationCatalog catalog, (string, string)[] values) =>
        new(catalog, new MatchSetup { Players = new[] { 0 } }, new WorldInputs { MatchSettings = values });

    static World OnMap(LoadedMap map, SimulationCatalog catalog, (string, string)[] values) =>
        new(catalog, MatchKit.Setup(map), new WorldInputs(MatchKit.Registry, map.Map) { MatchSettings = values });

    // ── the mechanism, without a map ─────────────────────────────────────────────────────────────────────────────────────

    static ModSettings PieceSettings()
    {
        var s = new ModSettings();
        s.Declare("m", new PieceMatchSettings());
        return s;
    }

    static (string, IReadOnlyList<Type>)[] Sources(params (string Owner, Type[] Types)[] sources) =>
        sources.Select(s => (s.Owner, (IReadOnlyList<Type>)s.Types)).ToArray();

    static MatchSettings Match(ModSettings settings, params (string Name, string Value)[] values)
    {
        var m = MatchSettings.From(settings, defaults: true);
        Assert.Empty(m.Apply(values));
        return m;
    }

    /// <summary>
    /// A class switched by a match setting is in a match's stack while the setting is on there, with its parameter set from the
    /// match; off, the name keeps the class below and the set records nothing (a single mod registered every class that runs).
    /// Each match gets objects of its own for the whole stack of such a name; the set's own objects stay as they were made.
    /// </summary>
    [Fact]
    public void AMatchSwitchedPieceIsInEachMatchsStackWhileItsSettingIsOn()
    {
        var settings = PieceSettings();
        var errors = new Diagnostics();
        var set = NamedImplementations.Resolve(Sources(("base", new[] { typeof(SwitchedBelow) }), ("m", new[] { typeof(MatchSwitchedAbove) })), errors, settings);
        Assert.Empty(errors);
        Assert.Equal(new[] { "m.factor", "m.on" }, set.MatchBound.Order(StringComparer.Ordinal));
        Assert.Equal(3, Assert.IsType<MatchSwitchedAbove>(Rule(set)).Factor);                // the profile's (the defaults)

        var four = set.ForMatch(Match(settings, ("m.factor", "4")));
        Assert.Equal(4, Assert.IsType<MatchSwitchedAbove>(Rule(four)).Factor);
        Assert.Equal("placement:test.switched=base:SimTestTypes.SwitchedBelow>m:SimTestTypes.MatchSwitchedAbove[factor=4]", four.Fingerprint);
        var off = set.ForMatch(Match(settings, ("m.on", "false"), ("m.factor", "4")));
        Assert.IsType<SwitchedBelow>(Rule(off));
        Assert.Null(off.Record);
        Assert.Equal("", off.Fingerprint);

        // each match's stack is its own, the class below included; the set's objects keep their values
        var seven = set.ForMatch(Match(settings, ("m.factor", "7")));
        Assert.NotSame(Rule(four), Rule(seven));
        Assert.NotSame(Below(four), Below(seven));
        Assert.NotSame(Below(set), Below(four));
        Assert.Equal(4, ((MatchSwitchedAbove)Rule(four)).Factor);
        Assert.Equal(3, ((MatchSwitchedAbove)Rule(set)).Factor);

        // a set without match settings serves every match itself
        var plain = NamedImplementations.Resolve(Sources(("base", new[] { typeof(SwitchedBelow) })), errors, settings);
        Assert.Same(plain, plain.ForMatch(Match(settings, ("m.factor", "4"))));

        static IPlacementRule Rule(NamedImplementations n) => n.TryGet<IPlacementRule>(PlacementRules.Registry, "test.switched", out var r) ? r : throw new KeyNotFoundException();
        static object Below(NamedImplementations n) => n.Registry(PlacementRules.Registry)!.TryGet("test.switched", out var i) ? i.Below!.Instance : throw new KeyNotFoundException();
    }

    /// <summary>
    /// A class switched by a match setting needs something under its name below it; a system switched by one cannot be
    /// replaced.
    /// </summary>
    [Fact]
    public void AMatchSwitchNeedsAFallbackAndASwitchedSystemNoReplacement()
    {
        var errors = new Diagnostics();
        NamedImplementations.Resolve(Sources(("m", new[] { typeof(MatchSwitchedAlone) })), errors, PieceSettings());
        Assert.Contains(errors.Texts(), e => e.Contains("switched by the match setting m.on, but nothing is registered under test.alone"));
        var catalog = SimKit.Build(new[]
        {
            SimulationSource.Of("test", typeof(LoudSystem)), SimulationSource.Of("m", typeof(QuietSystem), typeof(ReplacesQuiet)),
        }, PieceSettings());
        Assert.Contains(catalog.Diagnostics.Texts(), e => e.Contains("replaces m.quiet, which the match setting m.on switches"));
    }

    /// <summary>
    /// A system switched by a match setting is made only by a match with it on: off, the world has no such system (no tick,
    /// no record), and the system whose slot it takes ticks again. The ids of the switched systems a match runs enter its
    /// checksum.
    /// </summary>
    [Fact]
    public void AMatchSwitchedSystemRunsOnlyInAMatchWithItOn()
    {
        var catalog = SimulationCatalog.Build(new[] { SimulationSource.Of("test", typeof(LoudSystem)), SimulationSource.Of("m", typeof(QuietSystem)) }, PieceSettings());
        Assert.Empty(catalog.Diagnostics.Errors);
        Assert.Contains(catalog.Systems, s => s.Id == "m.quiet" && s.Switch == "m.on");
        var on = Mapless(catalog, new[] { ("m.on", "true") });
        var off = Mapless(catalog, new[] { ("m.on", "false") });
        foreach (var w in new[] { on, off })
        {
            w.BeginTick();
            w.UpdateSystems();
            w.TakeEvents();
        }
        Assert.Equal(1, on.System<QuietSystem>().Ticks);
        Assert.Equal(0, on.System<LoudSystem>().Ticks);
        Assert.False(off.TryGetSystem<QuietSystem>(out _));
        Assert.Equal(1, off.System<LoudSystem>().Ticks);
        Assert.Contains(on.Identity.Systems!, s => s.Id == "m.quiet");
        Assert.DoesNotContain(off.Identity.Systems!, s => s.Id == "m.quiet");
        Assert.DoesNotContain(MatchIdentity.Of(catalog, null, Match(PieceSettings(), ("m.on", "false"))).Systems!, s => s.Id == "m.quiet");
        Assert.NotEqual(on.ComputeChecksum(), off.ComputeChecksum());
    }

    // ── the test mod ─────────────────────────────────────────────────────────────────────────────────────────────────────

    /// <summary>
    /// The mod's piece and system are in a match with <c>toll</c> on, with the match's coins, and out of one with it off; such
    /// a match checksums as one without the mod and records no named implementation (its identity still names the mod set and
    /// the match settings). A base-game match runs the catalog's own pieces and records none.
    /// </summary>
    [Fact]
    public void TheTollIsOnOrOffAndParametrisedPerMatch()
    {
        var catalog = TollCatalog();
        var on = Mapless(catalog, Values(true, 4));
        Assert.Equal(4, Assert.IsType<TollRouter>(Router(on)).Coins);
        Assert.True(on.TryGetSystem<Treasury>(out _));
        Assert.Contains((NextHopKey, TollStack(4)), on.Identity.Named!);
        Assert.Contains(("matchpiece.treasury", "matchpiece"), on.Identity.Systems!);

        var off = Mapless(catalog, Values(false, 4));
        Assert.IsType<NetNextHop>(Router(off));
        Assert.False(off.TryGetSystem<Treasury>(out _));
        Assert.Null(off.Identity.Named);
        Assert.DoesNotContain(off.Identity.Systems!, s => s.Id == "matchpiece.treasury");

        // switched off, the match checksums as the base game's: the toll's settings are not hashed by their values
        var original = new World(SimKit.Catalog(SimKit.CoreGame), new MatchSetup { Players = new[] { 0 } });
        Assert.Equal(original.ComputeChecksum(), off.ComputeChecksum());
        Assert.Equal(original.ComputeStateHash(), off.ComputeStateHash());
        Assert.Equal(original.ComputeChecksum(), Mapless(catalog, Values(false, 9)).ComputeChecksum());
        Assert.NotEqual(original.ComputeChecksum(), on.ComputeChecksum());
        Assert.NotEqual(on.ComputeChecksum(), Mapless(catalog, Values(true, 5)).ComputeChecksum());

        // the base game alone: the match runs the catalog's pieces and systems and records no named implementation
        Assert.Same(original.Catalog.Named, original.Named);
        Assert.Null(original.Identity.Named);
        Assert.Equal(original.Catalog.Systems.Select(s => (s.Id, s.Owner)), original.Identity.Systems!);
    }

    /// <summary>
    /// The join gate hashes the mod set as a match at the declared defaults would run it: two machines whose profiles hold
    /// other values of a piece's (or a rule's) match settings may join, the host's values going to both; a mod set without the
    /// piece may not. A match's own identity, which its saves and log record, names its values, so two matches that differ
    /// in them differ there.
    /// </summary>
    [Fact]
    public void TheJoinHashLeavesTheProfilesValuesOutAndAMatchsIdentityHasItsOwn()
    {
        static int Hash(SimulationCatalog c) => NetSession.ContentHash(MatchIdentity.Of(c, null));
        Assert.Equal(Hash(TollCatalog()), Hash(TollCatalog(("toll", "true"), ("tollCoins", "4"))));
        Assert.NotEqual(Hash(SimKit.Catalog(SimKit.CoreGame)), Hash(TollCatalog()));
        Assert.Equal(Hash(MatchKit.RuleLayersCatalog()), Hash(MatchKit.RuleLayersCatalog(("streetLength", "7"), ("doubleHarvest", "false"))));
        Assert.Equal(Hash(MatchKit.CoreGameCatalog()), Hash(MatchKit.CoreGameCatalog(("longWaterStreets", "true"), ("waterStreetLength", "7"))));

        var catalog = TollCatalog();
        var four = Mapless(catalog, Values(true, 4)).Identity;
        var six = Mapless(catalog, Values(true, 6)).Identity;
        Assert.Contains(four.Compare(six, "the log"), w => w.Contains("named implementations") && w.Contains("[tollCoins=4]"));
        Assert.NotEqual(Bytes(four), Bytes(six));
        // the identity a replay compares a log with before its world is made is the world's
        Assert.Empty(four.Compare(MatchIdentity.Of(catalog, null, Match(catalog, Values(true, 4))), "the log"));
        Assert.Equal(Bytes(four), Bytes(MatchIdentity.Of(catalog, null, Match(catalog, Values(true, 4)))));

        static byte[] Bytes(MatchIdentity identity)
        {
            var w = new SimBinaryWriter();
            identity.Write(w);
            return w.ToArray();
        }

        static MatchSettings Match(SimulationCatalog c, (string, string)[] values)
        {
            var m = c.MatchSettings(defaults: true);
            Assert.Empty(m.Apply(values));
            return m;
        }
    }

    /// <summary>
    /// A LAN room's host gives its match settings to every joiner with the session's description, so each peer's world makes
    /// the pieces and systems of the host's values.
    /// </summary>
    [Fact]
    public void ARoomCarriesTheHostsMatchSettingsToItsJoiners()
    {
        var hub = new LoopbackHub();
        var commands = TollCatalog().Commands;
        var hostValues = Values(true, 4);
        using var host = NetSession.HostRoom(hub.Host(), commands, new NetSessionOptions { Name = "Host", Guid = NetGuid.New() }, "maps/x", NetGuid.Empty, 2,
            matchSettings: hostValues);
        using var joiner = NetSession.Join(hub.Join(), commands, new NetSessionOptions { Name = "Joiner", Guid = NetGuid.New() });
        var deadline = DateTime.UtcNow + TimeSpan.FromSeconds(5);
        while (joiner.MatchSettings.Count == 0 && DateTime.UtcNow < deadline)
        {
            host.Pump();
            joiner.Pump();
            Thread.Sleep(5);
        }
        Assert.Equal(hostValues, joiner.MatchSettings);
        Assert.Equal(hostValues, host.MatchSettings);
        // the joiner's profile says otherwise; its world takes the host's values
        var world = Mapless(TollCatalog(("tollCoins", "9")), joiner.MatchSettings.ToArray());
        Assert.Equal(4, Assert.IsType<TollRouter>(Router(world)).Coins);
        // without match settings the description stays the original's
        using var plain = NetSession.HostRoom(new LoopbackHub().Host(), commands, new NetSessionOptions { Name = "Plain", Guid = NetGuid.New() }, "maps/x", NetGuid.Empty, 2,
            matchSettings: Array.Empty<(string, string)>());
        Assert.Null(plain.Description.MatchSettings);
    }

    // ── matches on a map ─────────────────────────────────────────────────────────────────────────────────────────────────

    /// <summary>
    /// A match with the toll on at 4 coins records the next hop's stack with its value and the treasury in its save and its
    /// command log; a machine whose profile has the toll off loads the save into the same pieces, values and checksums, and
    /// replays the log to the same checksums. Replayed with other coins, the log's checksums part.
    /// </summary>
    [Fact]
    public void APiecesMatchValuesAreRecordedBySavesAndLogsAndRestoredByLoadsAndReplays()
    {
        if (!MatchKit.Available) return;
        var map = MatchKit.Map(MapName);
        var started = TollCatalog(("toll", "true"), ("tollCoins", "4"));
        var world = MatchKit.Build(map, MatchKit.Setup(map), started);
        // the game's tick interval, so a loaded world's computer players go on as the saved one's
        var host = MatchKit.GameSpeedHost(world);
        var options = SimKit.Options(world.System<VillageSystem>().GameConfig.GameSpeed);
        host.Step(Ticks);
        var treasury = world.System<Treasury>();
        Assert.True(treasury.Collected > 0);
        Assert.Equal(0, treasury.Collected % 4);
        Assert.Contains((NextHopKey, TollStack(4)), world.Identity.Named!);

        // the machine that loads and replays has the defaults (toll off, 2 coins)
        var defaults = TollCatalog();
        var save = SaveGame.Parse(host.Save(), MatchKit.Registry);
        Assert.Contains((NextHopKey, TollStack(4)), save.Identity!.Named!);
        Assert.Contains(("matchpiece.treasury", "matchpiece"), save.Identity.Systems!);
        Assert.Contains(("matchpiece.tollCoins", "4"), save.Identity.MatchSettings!);
        var loaded = World.Load(defaults, MatchKit.Registry, save);
        Assert.Equal(4, Assert.IsType<TollRouter>(Router(loaded)).Coins);
        Assert.Equal(treasury.Collected, loaded.System<Treasury>().Collected);
        Assert.Equal(world.ComputeChecksum(), loaded.ComputeChecksum());
        Assert.DoesNotContain(loaded.BuildWarnings, w => w.Contains("named implementations") || w.Contains("systems") || w.Contains("match settings"));
        var loadedHost = MatchKit.GameSpeedHost(loaded);
        host.Step(Ticks / 2);
        loadedHost.Step(Ticks / 2);
        Assert.Equal(world.ComputeStateHash(), loaded.ComputeStateHash());
        Assert.Equal(treasury.Collected, loaded.System<Treasury>().Collected);

        host.FinishLog();
        using var stream = new MemoryStream();
        host.Log.Write(stream, started.Commands);
        var log = CommandLog.Read(stream.ToArray(), started.Commands);
        Assert.Contains((NextHopKey, TollStack(4)), log.Identity.Named!);
        var replayed = Replay.Run(defaults, log, options, inputs: new WorldInputs(MatchKit.Registry, map.Map));
        Assert.True(replayed.Matches, string.Join("; ", replayed.Mismatches));
        Assert.Equal(log.Checksums.Count, replayed.Compared);
        var otherCoins = Replay.Run(defaults, log, options, inputs: new WorldInputs(MatchKit.Registry, map.Map) { MatchSettings = Values(true, 3) });
        Assert.False(otherCoins.Matches);
    }

    /// <summary>
    /// Two matches of one catalog run side by side with other tolls keep their own pieces: each ticks to the checksums and the
    /// treasury of the same match run alone, and the catalog's own piece keeps the profile's value (P15). The next hop at the
    /// stack's bottom is a <see cref="StackedPiece{TSelf, TContract}"/>, which a wrapper over it links to itself: each match
    /// has its own.
    /// </summary>
    [Fact]
    public void TwoMatchesOfOneProcessKeepTheirOwnPieces()
    {
        if (!MatchKit.Available) return;
        var map = MatchKit.Map(MapName);
        var catalog = TollCatalog(("toll", "true"));
        var one = MatchKit.Host(OnMap(map, catalog, Values(true, 1)));
        var nine = MatchKit.Host(OnMap(map, catalog, Values(true, 9)));
        var oneChecksums = new List<uint>();
        var nineChecksums = new List<uint>();
        for (int i = 0; i < Ticks / 50; i++)
        {
            one.Step(50);
            nine.Step(50);
            oneChecksums.Add(one.World.ComputeChecksum());
            nineChecksums.Add(nine.World.ComputeChecksum());
        }
        Assert.NotSame(Router(one.World), Router(nine.World));
        int routes = one.World.System<Treasury>().Collected;
        Assert.True(routes > 0);
        Assert.Equal(routes * 9, nine.World.System<Treasury>().Collected);
        Assert.True(catalog.Named.TryGet<INextHop>(TransportNames.NextHopRegistry, TransportNames.NextHop, out var own));
        Assert.Equal(2, Assert.IsType<TollRouter>(own).Coins);

        var (aloneOne, collectedOne) = Alone(1);
        Assert.Equal(oneChecksums, aloneOne);
        Assert.Equal(routes, collectedOne);
        var (aloneNine, collectedNine) = Alone(9);
        Assert.Equal(nineChecksums, aloneNine);
        Assert.Equal(routes * 9, collectedNine);

        (List<uint>, int) Alone(int coins)
        {
            var host = MatchKit.Host(OnMap(map, TollCatalog(("toll", "true")), Values(true, coins)));
            var checksums = new List<uint>();
            for (int i = 0; i < Ticks / 50; i++)
            {
                host.Step(50);
                checksums.Add(host.World.ComputeChecksum());
            }
            return (checksums, host.World.System<Treasury>().Collected);
        }
    }

    // long enough for the carriers to be given routes (the first after about 250 ticks on the map)
    const int Ticks = 600;
}
