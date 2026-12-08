using Core.Game.Map;
using Core.Game.Net;
using Core.Game.Transport;
using Core.Game.Village;
using Sadk.Engine.Content;
using Sadk.Engine.Mods;
using Sadk.Engine.Simulation;
using Sadk.Formats.Container;
using Sadk.Session;
using Xunit;

namespace Sadk.Tests.Simulation;

/// <summary>
/// Persistence and behavioral enforcement of the <c>SettingScope.Match</c> settings of the <c>refined</c> mod
/// (<c>fieldBlessing</c>, <c>groupedGoods</c>, <c>longWaterStreets</c>, <c>waterStreetLength</c>, <c>pavedSplits</c>,
/// <c>placeChecks</c>, <c>patternFlush</c>, <c>soldierPromotion</c>, <c>defenderBlocks</c>, <c>seaAttackShips</c>) across <see cref="ModProfile"/>, <see cref="SaveGame"/>, <see cref="World.Load(SimulationCatalog, Sadk.Engine.Registry.Registry, SaveGame, MapScriptSource)"/>, and
/// <see cref="Replay.Run"/>.
/// </summary>
public sealed class RefinedMatchSettingsTests
{
    static SimulationCatalog CatalogFromProfile(params (string Name, string Value)[] settings)
    {
        var tempDir = Path.Combine(Path.GetTempPath(), "sadk_test_profile_" + Guid.NewGuid().ToString("N"));
        try
        {
            var profile = ModProfile.Load(tempDir, "opposite");
            foreach (var (name, value) in settings)
                profile.SetSettingValue($"refined.{name}", value);
            Assert.True(profile.TrySave());

            var reloadedProfile = ModProfile.Load(tempDir, "opposite");
            var modSettings = new ModSettings();
            modSettings.Declare("refined", new global::Refined.RefinedSettings());
            modSettings.SetValues(reloadedProfile.SettingValues);
            var catalog = SimulationCatalog.Build(new[] { SimKit.CoreGame, SimKit.Refined }, modSettings);
            Assert.Empty(catalog.Diagnostics.Errors);
            return catalog;
        }
        finally
        {
            if (Directory.Exists(tempDir)) Directory.Delete(tempDir, recursive: true);
        }
    }

    static CommandLog RoundTripLog(CommandLog log, SimulationCatalog catalog)
    {
        using var stream = new MemoryStream();
        log.Write(stream, catalog.Commands);
        return CommandLog.Read(stream.ToArray(), catalog.Commands);
    }

    [Fact]
    public void EveryRefinedSettingPersistsAcrossSaveAndReplayAgainstOppositeProfile()
    {
        if (!MatchKit.Available) return;
        var map = MatchKit.Map("MP_2P_steinfjord");
        var started = MatchKit.RefinedCatalog(
            ("fieldBlessing", "false"),
            ("groupedGoods", "false"),
            ("longWaterStreets", "false"),
            ("waterStreetLength", "7"),
            ("pavedSplits", "false"),
            ("placeChecks", "false"),
            ("patternFlush", "false"),
            ("soldierPromotion", "false"),
            ("defenderBlocks", "false"),
            ("seaAttackShips", "false"));
        var opposite = CatalogFromProfile(
            ("fieldBlessing", "true"),
            ("groupedGoods", "true"),
            ("longWaterStreets", "true"),
            ("waterStreetLength", "33"),
            ("pavedSplits", "true"),
            ("placeChecks", "true"),
            ("patternFlush", "true"),
            ("soldierPromotion", "true"),
            ("defenderBlocks", "true"),
            ("seaAttackShips", "true"));

        var world = MatchKit.Build(map, MatchKit.Setup(map), started);
        var host = MatchKit.GameSpeedHost(world);
        host.Step(60);

        Assert.False(world.MatchSettings.Get<bool>("refined.fieldBlessing"));
        Assert.False(world.MatchSettings.Get<bool>("refined.groupedGoods"));
        Assert.False(world.MatchSettings.Get<bool>("refined.longWaterStreets"));
        Assert.Equal(7, world.MatchSettings.Get<int>("refined.waterStreetLength"));
        Assert.False(world.MatchSettings.Get<bool>("refined.pavedSplits"));
        Assert.False(world.MatchSettings.Get<bool>("refined.placeChecks"));
        Assert.False(world.MatchSettings.Get<bool>("refined.patternFlush"));
        Assert.False(world.MatchSettings.Get<bool>("refined.soldierPromotion"));
        Assert.False(world.MatchSettings.Get<bool>("refined.defenderBlocks"));
        Assert.False(world.MatchSettings.Get<bool>("refined.seaAttackShips"));
        Assert.False(world.Rules.Layered);

        var saveBytes = host.Save();
        var save = SaveGame.Parse(saveBytes, MatchKit.Registry);
        var expectedPairs = new[]
        {
            ("refined.fieldBlessing", "false"),
            ("refined.groupedGoods", "false"),
            ("refined.longWaterStreets", "false"),
            ("refined.pavedSplits", "false"),
            ("refined.waterStreetLength", "7"),
            ("refined.placeChecks", "false"),
            ("refined.patternFlush", "false"),
            ("refined.soldierPromotion", "false"),
            ("refined.defenderBlocks", "false"),
            ("refined.seaAttackShips", "false"),
        };
        foreach (var pair in expectedPairs)
            Assert.Contains(pair, save.Identity!.MatchSettings!);

        var loaded = World.Load(opposite, MatchKit.Registry, save);
        Assert.False(loaded.MatchSettings.Get<bool>("refined.fieldBlessing"));
        Assert.False(loaded.MatchSettings.Get<bool>("refined.groupedGoods"));
        Assert.False(loaded.MatchSettings.Get<bool>("refined.longWaterStreets"));
        Assert.Equal(7, loaded.MatchSettings.Get<int>("refined.waterStreetLength"));
        Assert.False(loaded.MatchSettings.Get<bool>("refined.pavedSplits"));
        Assert.False(loaded.MatchSettings.Get<bool>("refined.placeChecks"));
        Assert.False(loaded.MatchSettings.Get<bool>("refined.patternFlush"));
        Assert.False(loaded.MatchSettings.Get<bool>("refined.soldierPromotion"));
        Assert.False(loaded.MatchSettings.Get<bool>("refined.defenderBlocks"));
        Assert.False(loaded.MatchSettings.Get<bool>("refined.seaAttackShips"));
        Assert.Equal(world.Rules.Fingerprint, loaded.Rules.Fingerprint);
        Assert.DoesNotContain(loaded.BuildWarnings, w => w.Contains("ran by the rules") || w.Contains("match settings"));

        var loadedHost = MatchKit.GameSpeedHost(loaded);
        host.Step(60);
        loadedHost.Step(60);
        Assert.Equal(world.ComputeChecksum(), loaded.ComputeChecksum());
        Assert.Equal(world.ComputeStateHash(), loaded.ComputeStateHash());

        host.FinishLog();
        var log = RoundTripLog(host.Log, started);
        foreach (var pair in expectedPairs)
            Assert.Contains(pair, log.Identity.MatchSettings!);

        var replay = Replay.Run(opposite, log, SimKit.Options(world.System<VillageSystem>().GameConfig.GameSpeed),
            inputs: new WorldInputs(MatchKit.Registry, map.Map));
        Assert.True(replay.Matches, string.Join("; ", replay.Mismatches));
        Assert.Equal(log.Checksums.Count, replay.Compared);
        Assert.Equal(log.EndChecksum, replay.EndChecksum);
    }

    [Theory]
    [InlineData("25")]
    [InlineData("2")]
    [InlineData("40")]
    public void NonDefaultWaterStreetLengthAndMixedSwitchesPersistAgainstOppositeProfile(string waterLength)
    {
        if (!MatchKit.Available) return;
        var map = MatchKit.Map("MP_2P_steinfjord");
        var started = MatchKit.RefinedCatalog(
            ("fieldBlessing", "true"),
            ("groupedGoods", "true"),
            ("longWaterStreets", "true"),
            ("waterStreetLength", waterLength),
            ("pavedSplits", "true"));
        var opposite = MatchKit.RefinedCatalog(
            ("fieldBlessing", "false"),
            ("groupedGoods", "false"),
            ("longWaterStreets", "false"),
            ("waterStreetLength", "4"),
            ("pavedSplits", "false"));

        var world = MatchKit.Build(map, MatchKit.WithoutComputers(map), started);
        Assert.Equal("out-of-range", world.MatchSettings.Check("refined.waterStreetLength", "1", out _));
        Assert.Equal("out-of-range", world.MatchSettings.Check("refined.waterStreetLength", "41", out _));
        Assert.Null(world.MatchSettings.Check("refined.waterStreetLength", "2", out _));
        Assert.Null(world.MatchSettings.Check("refined.waterStreetLength", "40", out _));

        var host = MatchKit.Host(world);
        host.Step(40);
        var save = SaveGame.Parse(host.Save(), MatchKit.Registry);
        var loaded = World.Load(opposite, MatchKit.Registry, save);

        Assert.Equal(int.Parse(waterLength), loaded.MatchSettings.Get<int>("refined.waterStreetLength"));
        Assert.Contains($"Refined.WaterStreetsByLength[waterStreetLength={waterLength}]", loaded.Rules.Find("net.waterStreet")!.ToString());
        Assert.Equal(world.Rules.Fingerprint, loaded.Rules.Fingerprint);

        host.Step(40);
        host.FinishLog();
        var log = RoundTripLog(host.Log, started);
        var replay = Replay.Run(opposite, log, SimKit.Options(), inputs: new WorldInputs(MatchKit.Registry, map.Map));
        Assert.True(replay.Matches, string.Join("; ", replay.Mismatches));
    }

    [Theory]
    [InlineData(true)]
    [InlineData(false)]
    public void FieldBlessingAndGroupedGoodsEffectsPersistAcrossSaveLoadAndReplay(bool enabled)
    {
        if (!MatchKit.Available) return;
        var map = MatchKit.Map("MP_2P_steinfjord");
        string flag = enabled ? "true" : "false";
        string oppFlag = enabled ? "false" : "true";
        var started = MatchKit.RefinedCatalog(("fieldBlessing", flag), ("groupedGoods", flag));
        var opposite = MatchKit.RefinedCatalog(("fieldBlessing", oppFlag), ("groupedGoods", oppFlag));

        var world = MatchKit.Build(map, MatchKit.WithoutComputers(map), started);
        var host = MatchKit.Host(world);
        host.Step(10);

        var save = SaveGame.Parse(host.Save(), MatchKit.Registry);
        var loaded = World.Load(opposite, MatchKit.Registry, save);

        host.Step(10);
        host.FinishLog();
        var log = RoundTripLog(host.Log, started);
        var replayedWorld = new World(opposite, log.Setup,
            new WorldInputs(MatchKit.Registry, map.Map) { MatchSettings = log.Identity.MatchSettings });
        var replayHost = MatchKit.Host(replayedWorld, new ReplayTransport(log));
        replayHost.Step(log.EndTick - replayedWorld.Tick);

        var egyptCorn = MatchKit.Registry.Get(BaseKinds.Good, "egyptCorn");
        var farmClay = (BuildingDef)MatchKit.Registry.Get(BaseKinds.Building, "farmClay").Definition;
        var flame = MatchKit.Registry.Get(BaseKinds.Building, "sacrificeOlympicFlame");
        var milk = MatchKit.Registry.Get(BaseKinds.Good, "milk");

        foreach (var candidate in new[] { loaded, replayedWorld })
        {
            var productRule = candidate.System<VillageSystem>().ProductAmount;
            Assert.Equal(1, productRule.Amount(new ProductAmountQuery(farmClay, 0, egyptCorn, 1, 0, 0)));
            Assert.Equal(enabled ? 2 : 1, productRule.Amount(new ProductAmountQuery(farmClay, 0, egyptCorn, 1, 0, 1)));

            var groupRule = candidate.System<TransportSystem>().GroupMembership;
            var admitted = groupRule.Admit(new GroupMembershipQuery(0, milk, flame, false));
            if (enabled) Assert.True(admitted is > 0f);
            else Assert.Null(admitted);
        }
    }

    [Theory]
    [InlineData(true)]
    [InlineData(false)]
    public void LongWaterStreetsAndWaterStreetLengthEffectsPersistAcrossSaveLoadAndReplay(bool enabled)
    {
        if (!MatchKit.Available) return;
        var map = MatchKit.Map("MP_2P_steinfjord");
        string flag = enabled ? "true" : "false";
        string oppFlag = enabled ? "false" : "true";
        var started = MatchKit.RefinedCatalog(("longWaterStreets", flag), ("waterStreetLength", "5"));
        var opposite = MatchKit.RefinedCatalog(("longWaterStreets", oppFlag), ("waterStreetLength", "30"));

        var world = MatchKit.Build(map, MatchKit.WithoutComputers(map), started);
        var host = MatchKit.Host(world);
        host.Step(10);

        var save = SaveGame.Parse(host.Save(), MatchKit.Registry);
        var loaded = World.Load(opposite, MatchKit.Registry, save);

        host.Step(10);
        host.FinishLog();
        var log = RoundTripLog(host.Log, started);
        var replayedWorld = new World(opposite, log.Setup,
            new WorldInputs(MatchKit.Registry, map.Map) { MatchSettings = log.Identity.MatchSettings });
        MatchKit.Host(replayedWorld, new ReplayTransport(log)).Step(log.EndTick - replayedWorld.Tick);

        var deepCell = new WaterStreetCellQuery(0, new MapPos(10, 10), 150, 100);
        foreach (var candidate in new[] { loaded, replayedWorld })
        {
            var waterRule = candidate.System<StreetNetSystem>().WaterStreet;
            if (enabled)
            {
                Assert.True(waterRule.AllowsCell(deepCell));
                Assert.True(waterRule.AllowsLength(new WaterStreetLengthQuery(0, 5)));
                Assert.False(waterRule.AllowsLength(new WaterStreetLengthQuery(0, 6)));
            }
            else
            {
                Assert.False(waterRule.AllowsCell(deepCell));
                Assert.True(waterRule.AllowsLength(new WaterStreetLengthQuery(0, 50)));
            }
        }
    }

    [Theory]
    [InlineData(true)]
    [InlineData(false)]
    public void PavedSplitsBehavioralStreetSplitPersistsAcrossSaveLoadAndReplay(bool enabled)
    {
        if (!MatchKit.Available) return;
        var map = MatchKit.Map("MP_2P_steinfjord");
        string flag = enabled ? "true" : "false";
        string oppFlag = enabled ? "false" : "true";
        var started = MatchKit.RefinedCatalog(("pavedSplits", flag));
        var opposite = MatchKit.RefinedCatalog(("pavedSplits", oppFlag));

        var world = MatchKit.Build(map, MatchKit.WithoutComputers(map), started);
        var net = world.System<StreetNetSystem>();
        var queries = (IStreetNetQueries)net;
        var castleFlag = net.FlagsOf(0)[0];
        var cells = new List<MapPos>();
        var target = HexGrid.Ring(castleFlag.Cell, 8)
            .First(c => net.Map.InMap(c) && queries.CanPlaceFlagAt(0, c)
                && queries.PreviewStreet(0, StreetType.Land, new[] { castleFlag.Cell }, c, cells));

        var host = MatchKit.Host(world);
        host.Flush();
        Assert.True(host.Submit(new StartStreet(castleFlag.Cell.X, castleFlag.Cell.Y, false), force: true).Queued);
        Assert.True(host.Submit(new ExtendStreet(target.X, target.Y), force: true).Queued);
        Assert.True(host.Submit(new CreateFlag(target.X, target.Y), force: true).Queued);
        host.Step(5);

        var street = Assert.Single(net.Streets(0));
        street.Traffic.Type = StreetType.Upgraded;
        host.Step(5);

        // Save, load under opposite catalog, split the upgraded street via CreateFlag command, and check both halves.
        var save = SaveGame.Parse(host.Save(), MatchKit.Registry);
        var loaded = World.Load(opposite, MatchKit.Registry, save);
        var loadedNet = loaded.System<StreetNetSystem>();
        var loadedStreet = Assert.Single(loadedNet.Streets(0));
        var splitCell = loadedStreet.Path.Skip(2).Take(loadedStreet.Path.Count - 4)
            .First(c => loadedNet.Map.Query.CanPlaceFlagAt(c, 0, false));
        Assert.True(loaded.Execute(new CreateFlag(splitCell.X, splitCell.Y), 0).Accepted);
        var halves = loadedNet.Streets(0);
        Assert.Equal(2, halves.Count);
        var expectedType = enabled ? StreetType.Upgraded : StreetType.Land;
        Assert.All(halves, h => Assert.Equal(expectedType, h.StreetType));

        // Replay check against opposite catalog on a clean command-only session (no direct state mutation).
        var cleanWorld = MatchKit.Build(map, MatchKit.WithoutComputers(map), started);
        var cleanHost = MatchKit.Host(cleanWorld);
        cleanHost.Flush();
        Assert.True(cleanHost.Submit(new StartStreet(castleFlag.Cell.X, castleFlag.Cell.Y, false), force: true).Queued);
        Assert.True(cleanHost.Submit(new ExtendStreet(target.X, target.Y), force: true).Queued);
        Assert.True(cleanHost.Submit(new CreateFlag(target.X, target.Y), force: true).Queued);
        cleanHost.Step(5);
        Assert.True(cleanHost.Submit(new CreateFlag(splitCell.X, splitCell.Y), force: true).Queued);
        cleanHost.Step(5);
        cleanHost.FinishLog();

        var log = RoundTripLog(cleanHost.Log, started);
        var replay = Replay.Run(opposite, log, SimKit.Options(), inputs: new WorldInputs(MatchKit.Registry, map.Map));
        Assert.True(replay.Matches, string.Join("; ", replay.Mismatches));

        var replayedWorld = new World(opposite, log.Setup,
            new WorldInputs(MatchKit.Registry, map.Map) { MatchSettings = log.Identity.MatchSettings });
        MatchKit.Host(replayedWorld, new ReplayTransport(log)).Step(log.EndTick - replayedWorld.Tick);
        Assert.Equal(expectedType, replayedWorld.System<StreetNetSystem>().StreetSplit.HalfType(new StreetSplitQuery(0, StreetType.Upgraded, 150f)));
    }
}
