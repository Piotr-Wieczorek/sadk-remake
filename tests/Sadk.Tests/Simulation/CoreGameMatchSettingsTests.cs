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
/// core.game's match settings (<see cref="Core.Game.CoreGameMatchSettings"/>: <c>core.game.longWaterStreets</c>,
/// <c>core.game.waterStreetLength</c>) persist with the match across <see cref="ModProfile"/>, <see cref="SaveGame"/>,
/// <see cref="World.Load(SimulationCatalog, Sadk.Engine.Registry.Registry, SaveGame, MapScriptSource)"/> and
/// <see cref="Replay.Run"/>: a load and a replay under a profile of the opposite values run by the match's.
/// </summary>
public sealed class CoreGameMatchSettingsTests
{
    static SimulationCatalog CatalogFromProfile(params (string Name, string Value)[] settings)
    {
        var tempDir = Path.Combine(Path.GetTempPath(), "sadk_test_profile_" + Guid.NewGuid().ToString("N"));
        try
        {
            var profile = ModProfile.Load(tempDir, "opposite");
            foreach (var (name, value) in settings)
                profile.SetSettingValue($"core.game.{name}", value);
            Assert.True(profile.TrySave());

            var reloadedProfile = ModProfile.Load(tempDir, "opposite");
            var modSettings = SimKit.CoreGameSettings();
            modSettings.SetValues(reloadedProfile.SettingValues);
            var catalog = SimKit.Build(new[] { SimKit.CoreGame }, modSettings);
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
    public void TheSettingsPersistAcrossSaveAndReplayAgainstOppositeProfile()
    {
        if (!MatchKit.Available) return;
        var map = MatchKit.Map("MP_2P_steinfjord");
        var started = MatchKit.CoreGameCatalog(("longWaterStreets", "true"), ("waterStreetLength", "7"));
        var opposite = CatalogFromProfile(("longWaterStreets", "false"), ("waterStreetLength", "33"));

        var world = MatchKit.Build(map, MatchKit.Setup(map), started);
        var host = MatchKit.GameSpeedHost(world);
        host.Step(60);

        Assert.True(world.MatchSettings.Get<bool>("core.game.longWaterStreets"));
        Assert.Equal(7, world.MatchSettings.Get<int>("core.game.waterStreetLength"));
        Assert.True(world.Rules.Layered);

        var saveBytes = host.Save();
        var save = SaveGame.Parse(saveBytes, MatchKit.Registry);
        var expectedPairs = new[] { ("core.game.longWaterStreets", "true"), ("core.game.waterStreetLength", "7") };
        foreach (var pair in expectedPairs)
            Assert.Contains(pair, save.Identity!.MatchSettings!);

        var loaded = World.Load(opposite, MatchKit.Registry, save);
        Assert.True(loaded.MatchSettings.Get<bool>("core.game.longWaterStreets"));
        Assert.Equal(7, loaded.MatchSettings.Get<int>("core.game.waterStreetLength"));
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
    public void ANonDefaultWaterStreetLengthPersistsAgainstOppositeProfile(string waterLength)
    {
        if (!MatchKit.Available) return;
        var map = MatchKit.Map("MP_2P_steinfjord");
        var started = MatchKit.CoreGameCatalog(("longWaterStreets", "true"), ("waterStreetLength", waterLength));
        var opposite = MatchKit.CoreGameCatalog(("longWaterStreets", "false"), ("waterStreetLength", "4"));

        var world = MatchKit.Build(map, MatchKit.WithoutComputers(map), started);
        Assert.Equal("out-of-range", world.MatchSettings.Check("core.game.waterStreetLength", "1", out _));
        Assert.Equal("out-of-range", world.MatchSettings.Check("core.game.waterStreetLength", "41", out _));
        Assert.Null(world.MatchSettings.Check("core.game.waterStreetLength", "2", out _));
        Assert.Null(world.MatchSettings.Check("core.game.waterStreetLength", "40", out _));

        var host = MatchKit.Host(world);
        host.Step(40);
        var save = SaveGame.Parse(host.Save(), MatchKit.Registry);
        var loaded = World.Load(opposite, MatchKit.Registry, save);

        Assert.Equal(int.Parse(waterLength), loaded.MatchSettings.Get<int>("core.game.waterStreetLength"));
        Assert.Contains($"Core.Game.Net.WaterStreetsByLength[waterStreetLength={waterLength}]", loaded.Rules.Find("net.waterStreet")!.ToString());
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
    public void LongWaterStreetsAndWaterStreetLengthEffectsPersistAcrossSaveLoadAndReplay(bool enabled)
    {
        if (!MatchKit.Available) return;
        var map = MatchKit.Map("MP_2P_steinfjord");
        string flag = enabled ? "true" : "false";
        string oppFlag = enabled ? "false" : "true";
        var started = MatchKit.CoreGameCatalog(("longWaterStreets", flag), ("waterStreetLength", "5"));
        var opposite = MatchKit.CoreGameCatalog(("longWaterStreets", oppFlag), ("waterStreetLength", "30"));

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
}
