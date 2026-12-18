using Core.Game;
using Core.Game.AI;
using Core.Game.Village;
using Sadk.Engine.Simulation;
using Sadk.Session;
using Sadk.Session.Net;

namespace Sadk.Tests.Simulation;

/// <summary>
/// Save and load round trips across representative free-game maps without AI, computer-player round-trip continuation,
/// original save load-save-load chains, and mod content-hash separation.
/// </summary>
public sealed class SaveChainTests
{
    static readonly (string Map, int[] SaveTicks, int EndTick)[] HumanRoundTripCases =
    {
        ("MP_2P_steinfjord", new[] { 500, 1500, 2500 }, 3500),
        ("MP_4P_quicksand", new[] { 500, 1500, 2500 }, 3500),
        ("MP_6P_ship_ahoi", new[] { 500, 1500, 2500 }, 3500),
        ("sp03_the_sun", new[] { 0, 200 }, 500),
    };

    [Fact]
    public void ModContentHashDiffersBetweenBaseAndModdedCatalog()
    {
        if (!MatchKit.Available) return;
        int baseHash = NetSession.ContentHash(MatchIdentity.Of(MatchKit.Catalog(), MatchKit.Registry));
        int moddedHash = NetSession.ContentHash(MatchIdentity.Of(MatchKit.RuleLayersCatalog(), MatchKit.Registry));
        Assert.NotEqual(baseHash, moddedHash);
    }

    [Heavy]
    [Fact]
    public void RepresentativeFreeGameMapsRoundTripWithoutComputersAtMultipleTicks()
    {
        if (!MatchKit.Available) return;
        var catalog = MatchKit.Catalog();
        foreach (var (mapName, saveTicks, endTick) in HumanRoundTripCases)
        {
            var map = MatchKit.Map(mapName);
            var world = MatchKit.Build(map, MatchKit.WithoutComputers(map), catalog);
            var host = MatchKit.GameSpeedHost(world);
            var reference = new Dictionary<int, (uint Checksum, uint State, IReadOnlyList<(string Id, uint Hash)> Systems)>();
            var saves = new List<(int Tick, byte[] Bytes)>();

            for (int t = world.Tick; t <= endTick; t++)
            {
                reference[t] = (world.ComputeStateHash(), world.ComputeStateHash(), world.ComputeStateHashes());
                if (Array.IndexOf(saveTicks, t) >= 0) saves.Add((t, host.Save()));
                if (t < endTick) host.Step(1);
            }

            foreach (var (tick, bytes) in saves)
            {
                var loaded = World.Load(catalog, MatchKit.Registry, SaveGame.Parse(bytes, MatchKit.Registry));
                Assert.Empty(loaded.BuildWarnings);
                Assert.Equal(tick, loaded.Tick);
                var loadedHost = MatchKit.GameSpeedHost(loaded);
                loadedHost.Flush();
                Assert.True(loadedHost.Save().AsSpan().SequenceEqual(bytes), $"{mapName} @{tick}: re-saved bytes differ");

                for (int t = tick; t <= endTick; t++)
                {
                    var r = reference[t];
                    Assert.Equal(r.Checksum, loaded.ComputeStateHash());
                    Assert.Equal(r.State, loaded.ComputeStateHash());
                    if (t < endTick) loadedHost.Step(1);
                }
            }
        }
    }

    [Heavy]
    [Fact]
    public void ComputerPlayersRoundTripAndContinueBuildingOnIcicles()
    {
        if (!MatchKit.Available) return;
        var map = MatchKit.Map("MP_4P_icicles");
        var catalog = MatchKit.Catalog();
        var world = MatchKit.Build(map, catalog: catalog);
        var host = MatchKit.GameSpeedHost(world);
        host.Step(2500);

        int activeAi = world.System<ComputerPlayerSystem>().AiPlayers.Count(p => p.Active);
        Assert.Equal(3, activeAi);
        var bytes = host.Save();

        var loaded = World.Load(catalog, MatchKit.Registry, SaveGame.Parse(bytes, MatchKit.Registry));
        Assert.Empty(loaded.BuildWarnings);
        var loadedHost = MatchKit.GameSpeedHost(loaded);
        loadedHost.Flush();
        Assert.True(loadedHost.Save().AsSpan().SequenceEqual(bytes), "re-saved AI save bytes differ");
        Assert.Equal(activeAi, loaded.System<ComputerPlayerSystem>().AiPlayers.Count(p => p.Active));

        int before = loaded.System<VillageSystem>().Buildings.Count(b => loaded.System<PlayerTable>()[b.Owner].Kind == SlotKind.Computer);
        int equalTicks = 0;
        for (int t = 0; t < 200; t++)
        {
            host.Step(1);
            loadedHost.Step(1);
            if (equalTicks < t) continue;
            var differ = world.ComputeStateHashes().Zip(loaded.ComputeStateHashes())
                .Where(p => p.First.Hash != p.Second.Hash)
                .Select(p => p.First.Id)
                .ToList();
            if (differ.Count == 0) equalTicks++;
            else Assert.DoesNotContain("core.game.ai", differ);
        }
        Assert.True(equalTicks >= 90, $"AI world diverged unexpectedly early after {equalTicks} ticks");
        loadedHost.Step(2800);
        int after = loaded.System<VillageSystem>().Buildings.Count(b => loaded.System<PlayerTable>()[b.Owner].Kind == SlotKind.Computer);
        Assert.True(after > before, $"expected AI buildings to grow from {before}, got {after}");
    }

    [Heavy]
    [Theory]
    [InlineData("MPSaveTest-Start.aav")]
    [InlineData("NavalCombatTest.aav")]
    [InlineData("2026-10-17 15-50-03 Wüstensturm.aav")]
    public void OriginalSavesChainThroughLoadSaveLoadWithZeroRemakeWarnings(string fileName)
    {
        if (!MatchKit.Available || OriginalSaveTests.Folder is not { } folder) return;
        string path = Path.Combine(folder, fileName);
        if (!File.Exists(path)) return;

        var catalog = MatchKit.Catalog();
        var origSave = SaveGame.ReadFile(path, MatchKit.Registry);
        var w1 = World.Load(catalog, MatchKit.Registry, origSave);
        Assert.All(w1.BuildWarnings, w => Assert.StartsWith("the save has no section of core.game.", w));

        var h1 = MatchKit.GameSpeedHost(w1);
        h1.Flush();
        h1.Step(300);
        uint ck1 = w1.ComputeStateHash();
        var bytes1 = h1.Save();

        var w2 = World.Load(catalog, MatchKit.Registry, SaveGame.Parse(bytes1, MatchKit.Registry));
        Assert.Empty(w2.BuildWarnings);
        var h2 = MatchKit.GameSpeedHost(w2);
        h2.Flush();
        Assert.Equal(ck1, w2.ComputeStateHash());
        Assert.Equal(bytes1, h2.Save());

        h2.Step(300);
        uint ck2 = w2.ComputeStateHash();
        var bytes2 = h2.Save();

        var w3 = World.Load(catalog, MatchKit.Registry, SaveGame.Parse(bytes2, MatchKit.Registry));
        Assert.Empty(w3.BuildWarnings);
        var h3 = MatchKit.GameSpeedHost(w3);
        h3.Flush();
        Assert.Equal(ck2, w3.ComputeStateHash());
        Assert.Equal(bytes2, h3.Save());
        h3.Step(100);
        Assert.Equal(w2.Tick + 100, w3.Tick);
    }

    /// <summary>
    /// A save late in a match at the game's tick interval (0.1, no binary fraction) re-saves byte-equal: the driver keeps the
    /// next tick time as the float32 sum the save stores, so the saved accumulated time stays below it and the load rule
    /// (<c>World.LoadLogic</c>) leaves the clock as saved. The Pentagon save stands past 8192 s, where float32 adds 0.1 as
    /// 0.0996, so a sum kept in double parted from the saved one by more than an interval within 300 ticks.
    /// </summary>
    [Fact]
    public void ALateSaveAtTheGamesTickIntervalReSavesByteEqual()
    {
        if (!MatchKit.Available || OriginalSaveTests.Folder is not { } folder) return;
        string path = Path.Combine(folder, "2026-08-08 14-16-09 Pentagon.aav");
        if (!File.Exists(path)) return;

        var catalog = MatchKit.Catalog();
        var w1 = World.Load(catalog, MatchKit.Registry, SaveGame.ReadFile(path, MatchKit.Registry));
        var h1 = MatchKit.GameSpeedHost(w1);
        h1.Flush();
        h1.Step(300);
        var bytes1 = h1.Save();

        var w2 = World.Load(catalog, MatchKit.Registry, SaveGame.Parse(bytes1, MatchKit.Registry));
        var h2 = MatchKit.GameSpeedHost(w2);
        h2.Flush();
        Assert.Equal(bytes1, h2.Save());
    }
}
