using System.Net;
using System.Text;
using Core.Game;
using Core.Game.Chests;
using Core.Game.Entities;
using Core.Game.Map;
using Core.Game.MapScript;
using Core.Game.Net;
using Core.Game.Village;
using Sadk.Engine.Content;
using Sadk.Engine.Registry;
using Sadk.Engine.Simulation;
using Sadk.Formats.Container;
using Sadk.Session;
using Sadk.Session.Net;
using Xunit;

namespace Sadk.Tests.Simulation;

/// <summary>
/// Chests (<see cref="ChestSystem"/>): seeded network distribution across runs and TCP lockstep peers,
/// territory-driven opening and resets (neutral loss, player transfer, HQ edge cases, already-opened immunity,
/// mid-opening save/load roundtrip), and <c>logic.map_createChest</c> Lua map scripts.
/// </summary>
public sealed class ChestMatchTests
{
    sealed class Peer(TcpLink link, NetSession session) : IDisposable
    {
        public readonly TcpLink Link = link;
        public readonly NetSession Session = session;
        public World? World;
        public SimHost? Host;

        public void Dispose()
        {
            Session.Shutdown();
            Link.Dispose();
        }
    }

    static void PumpUntil(IReadOnlyList<Peer> peers, Func<bool> done, int timeoutMs = 5000)
    {
        var deadline = DateTime.UtcNow.AddMilliseconds(timeoutMs);
        while (DateTime.UtcNow < deadline && !done())
        {
            foreach (var p in peers) p.Session.Pump();
            Thread.Sleep(2);
        }
        Assert.True(done(), "the TCP session did not reach the expected state in time");
    }

    static (Peer Host, Peer Client) StartTcpMapMatch(LoadedMap map, MatchSetup setup, Action<World>? beforeFlush = null)
    {
        var catalog = MatchKit.Catalog();
        var identity = NetSession.ContentHash(MatchIdentity.Of(catalog, MatchKit.Registry));
        var hostLink = TcpLink.Listen(IPAddress.Loopback, 0);
        var hostOptions = new NetSessionOptions { Name = "host", ContentHash = identity, PingSeconds = null };
        var clientOptions = new NetSessionOptions { Name = "join", ContentHash = identity, PingSeconds = null };
        var hostSession = NetSession.Host(hostLink, catalog.Commands, hostOptions, setup, Array.Empty<(string, string)>());
        var clientLink = TcpLink.Connect("127.0.0.1", hostLink.Port, TimeSpan.FromSeconds(5));
        var clientSession = NetSession.Join(clientLink, catalog.Commands, clientOptions);
        var host = new Peer(hostLink, hostSession);
        var client = new Peer(clientLink, clientSession);
        var peers = new[] { host, client };
        PumpUntil(peers, () => client.Session.LocalSlot >= 0 && host.Session.Description.Slots.Count(s => s.IsFilled && s.Kind == SlotKindNet.Human) == 2);
        Assert.True(host.Session.StartLoading());
        PumpUntil(peers, () => peers.All(p => p.Session.LoadingRequested));
        foreach (var p in peers)
        {
            p.World = new World(catalog, p.Session.LocalSetup, new WorldInputs(MatchKit.Registry, map.Map) { MatchSettings = p.Session.MatchSettings });
            beforeFlush?.Invoke(p.World);
            double interval = p.World.System<VillageSystem>().GameConfig.GameSpeed;
            p.Host = new SimHost(p.World, p.Session, SimKit.Options(interval) with { LocalPlayer = p.Session.LocalPlayer });
            p.Session.StateHashes = p.World.ComputeStateHashes;
            p.Host.Flush();
        }
        PumpUntil(peers, () => peers.All(p => p.Session.State == NetSessionState.GameRunning));
        return (host, client);
    }

    static void RunTcp(Peer[] peers, int targetTick, int timeoutMs = 15_000)
    {
        var deadline = DateTime.UtcNow.AddMilliseconds(timeoutMs);
        while (DateTime.UtcNow < deadline)
        {
            bool allDone = true;
            foreach (var p in peers)
            {
                if (p.World!.Tick >= targetTick) continue;
                allDone = false;
                p.Host!.Step(1);
            }
            if (allDone) return;
            if (peers.All(p => p.World!.Tick >= targetTick || !string.IsNullOrEmpty(p.Session.Waiting)))
                Thread.Sleep(1);
        }
        Assert.Fail($"TCP peers did not reach tick {targetTick}");
    }

    static uint ChestStateHash(World world) =>
        world.ComputeStateHashes().Single(h => h.Id == "core.game.chests").Hash;

    static (int Player, Building Hq, MapPos Cell) FreeCellInHqTerritory(World world)
    {
        var village = world.System<VillageSystem>();
        var map = world.System<MapSystem>();
        var hq = village.DepotBuildings.First(b => b.Owner == 0 && VillageSystem.IsHeadquartersType(b.Definition));
        for (int r = 3; r < 12; r++)
            for (int y = hq.Cell.Y - r; y <= hq.Cell.Y + r; y++)
                for (int x = hq.Cell.X - r; x <= hq.Cell.X + r; x++)
                {
                    var c = new MapPos(x, y);
                    if (!map.InMap(c) || HexGrid.Distance(c, hq.Cell) != r || map.TerritoryAt(c) != hq.Owner) continue;
                    if (map.HasBits(c, GridBits.LogicObject | GridBits.Blocked | GridBits.Water)
                        || map.ObjectAt(c, CellLayer.Building).IsValid
                        || map.ObjectAt(c, CellLayer.Flag).IsValid)
                        continue;
                    return (hq.Owner, hq, c);
                }
        throw new InvalidOperationException("no free cell in headquarters territory");
    }

    static (Building GuardHouse, MapPos ExclusiveCell) PlaceGuardHouseWithExclusiveTerritoryCell(World world, int owner)
    {
        var village = world.System<VillageSystem>();
        var map = world.System<MapSystem>();
        var table = world.System<PlayerTable>();
        var tribe = table[owner].TribeDef!;
        var guardEntry = tribe.Buildings.Select(r => r.Entry!)
            .First(e => e.Definition is BuildingDef { Military: { TerritoryBuilding: true, TerritoryRange: > 0 }, Depot: false });
        var guardDef = (BuildingDef)guardEntry.Definition;
        var hq = village.DepotBuildings.First(b => b.Owner == owner && VillageSystem.IsHeadquartersType(b.Definition));

        // Find a valid buildable cell near the edge of the player's current territory so the guard house expands into neutral ground.
        var beforeTerritory = new int[map.Width * map.Height];
        for (int y = 0; y < map.Height; y++)
            for (int x = 0; x < map.Width; x++)
                beforeTerritory[y * map.Width + x] = map.TerritoryAt(new MapPos(x, y));

        foreach (var candidate in HexGrid.Spiral(hq.Cell, hq.TerritoryRange + 2))
        {
            if (HexGrid.Distance(candidate, hq.Cell) < 5) continue;
            if (!map.Query.CanPlaceBuildingTypeAt(guardDef, candidate, owner)) continue;
            var gh = village.PlaceBuilding(table[owner], guardEntry, candidate);
            gh.Complete();
            village.ActivateTerritory(gh, map);
            // Look for a free cell that was previously neutral (-1) and is now owned exclusively by this guard house.
            foreach (var cell in HexGrid.Spiral(gh.Cell, gh.TerritoryRange))
            {
                if (!map.InMap(cell) || beforeTerritory[cell.Y * map.Width + cell.X] != -1) continue;
                if (map.TerritoryAt(cell) != owner) continue;
                if (map.HasBits(cell, GridBits.LogicObject | GridBits.Blocked | GridBits.Water | GridBits.Building)
                    || map.ObjectAt(cell, CellLayer.Building).IsValid
                    || map.ObjectAt(cell, CellLayer.Flag).IsValid)
                    continue;
                return (gh, cell);
            }
            gh.Destroy();
        }
        throw new InvalidOperationException("could not find a guard house position with an exclusive newly claimed cell");
    }

    static IReadOnlyList<SimEvent> StepEvents(SimHost host, int ticks) =>
        host.Step(ticks).Records.SelectMany(r => r.Events.ToArray()).ToArray();

    [Fact]
    public void SeededPlacementIsDeterministicAcrossRunsAndDiffersInChestIdBySeed()
    {
        if (!MatchKit.Available) return;

        foreach (var (mapName, expectedCount) in new[] { ("MP_4P_icicles", 12), ("MP_4P_luscious_green", 8) })
        {
            var map = MatchKit.Map(mapName);
            var unseeded = MatchKit.Build(map, MatchKit.WithoutComputers(map));
            Assert.Empty(unseeded.System<ChestSystem>().Chests);

            var setupA = MatchKit.WithoutComputers(map) with { GameSeed = 0x12345678u };
            var a1 = MatchKit.Build(map, setupA);
            var a2 = MatchKit.Build(map, setupA);
            var chests1 = a1.System<ChestSystem>().Chests.Select(c => (c.Id, c.Cell, c.ContentKind, c.ChestId)).ToArray();
            var chests2 = a2.System<ChestSystem>().Chests.Select(c => (c.Id, c.Cell, c.ContentKind, c.ChestId)).ToArray();

            Assert.Equal(expectedCount, chests1.Length);
            Assert.Equal(chests1, chests2);
            Assert.Equal(ChestStateHash(a1), ChestStateHash(a2));
            Assert.Equal(unseeded.Random.State, a1.Random.State);

            var setupB = MatchKit.WithoutComputers(map) with { GameSeed = 0x87654321u };
            var b = MatchKit.Build(map, setupB);
            var chestsB = b.System<ChestSystem>().Chests.Select(c => (c.Id, c.Cell, c.ContentKind, c.ChestId)).ToArray();

            Assert.Equal(chests1.Select(c => c.Cell), chestsB.Select(c => c.Cell));
            Assert.NotEqual(chests1.Select(c => c.ChestId), chestsB.Select(c => c.ChestId));
            Assert.NotEqual(ChestStateHash(a1), ChestStateHash(b));
        }

        // sp03_the_sun has 2 start positions and 1 chest position: 1 / 2 == 0 distributed chests.
        var sun = MatchKit.Map("sp03_the_sun");
        var sunWorld = MatchKit.Build(sun, MatchKit.WithoutComputers(sun) with { GameSeed = 0x12345678u });
        Assert.Empty(sunWorld.System<ChestSystem>().Chests);
    }

    [Theory]
    [InlineData(0x2f6b9e17u)]
    [InlineData(0u)]
    public void NetworkSessionDistributesIdenticalChestsToHostAndJoinerInSync(uint requestedSeed)
    {
        if (!MatchKit.Available) return;
        var map = MatchKit.Map("MP_2P_steinfjord");
        var setup = MatchKit.WithoutComputers(map) with { GameSeed = requestedSeed };
        var (host, client) = StartTcpMapMatch(map, setup);
        using var _h = host;
        using var _c = client;

        Assert.NotEqual(0u, host.Session.LocalSetup.GameSeed);
        Assert.Equal(host.Session.LocalSetup.GameSeed, client.Session.LocalSetup.GameSeed);
        if (requestedSeed != 0) Assert.Equal(requestedSeed, host.Session.LocalSetup.GameSeed);

        var hostChests = host.World!.System<ChestSystem>().Chests.Select(c => (c.Id, c.Cell, c.ContentKind, c.ChestId)).ToArray();
        var clientChests = client.World!.System<ChestSystem>().Chests.Select(c => (c.Id, c.Cell, c.ContentKind, c.ChestId)).ToArray();
        Assert.Equal(6, hostChests.Length);
        Assert.All(hostChests, c => Assert.Equal(Chest.RefereeContent, c.ContentKind));
        Assert.Equal(hostChests, clientChests);
        Assert.Equal(ChestStateHash(host.World), ChestStateHash(client.World));

        RunTcp(new[] { host, client }, 100);
        Assert.True(host.Session.InSync && client.Session.InSync, host.Session.ChecksumReport);
        Assert.Equal(host.World.ComputeStateHash(), client.World.ComputeStateHash());
        Assert.Equal(host.World.ComputeStateHash(), client.World.ComputeStateHash());
    }

    [Fact]
    public void OpeningRefereeChestInTcpLockstepKeepsBothPeersInSyncWithoutGivingGoods()
    {
        if (!MatchKit.Available) return;
        var map = MatchKit.Map("MP_2P_steinfjord");
        var setup = MatchKit.WithoutComputers(map) with { GameSeed = 0x2f6b9e17u };
        MapPos? sharedCell = null;
        var (host, client) = StartTcpMapMatch(map, setup, w =>
        {
            sharedCell ??= FreeCellInHqTerritory(w).Cell;
            w.System<ChestSystem>().AddChest(Chest.RefereeContent, sharedCell.Value);
        });
        using var _h = host;
        using var _c = client;

        var (_, hostHq, _) = FreeCellInHqTerritory(host.World!);
        var (_, clientHq, _) = FreeCellInHqTerritory(client.World!);
        int hostUnitsBefore = hostHq.OutputStock.TotalUnits;
        int clientUnitsBefore = clientHq.OutputStock.TotalUnits;

        var hostChest = host.World!.System<ChestSystem>().FindAt(sharedCell!.Value)!;
        var clientChest = client.World!.System<ChestSystem>().FindAt(sharedCell.Value)!;

        int owningTime = host.World.System<ChestSystem>().OwningTime;
        RunTcp(new[] { host, client }, owningTime + 2, timeoutMs: 30_000);

        Assert.True(host.Session.InSync && client.Session.InSync, host.Session.ChecksumReport);
        Assert.Equal(host.World.ComputeStateHash(), client.World.ComputeStateHash());
        Assert.Equal(host.World.ComputeStateHash(), client.World.ComputeStateHash());
        Assert.True(hostChest.IsOpen(owningTime));
        Assert.True(clientChest.IsOpen(owningTime));
        Assert.Equal(hostUnitsBefore, hostHq.OutputStock.TotalUnits);
        Assert.Equal(clientUnitsBefore, clientHq.OutputStock.TotalUnits);
    }

    [Fact]
    public void TerritoryLossToNeutralResetsProgressWithoutFindingMessagesAndRestartsOnReclaim()
    {
        if (!MatchKit.Available) return;
        var map = MatchKit.Map("MP_2P_steinfjord");
        var world = MatchKit.Build(map, MatchKit.WithoutComputers(map));
        var mapSys = world.System<MapSystem>();
        var village = world.System<VillageSystem>();
        var hq = village.DepotBuildings.First(b => b.Owner == 0 && VillageSystem.IsHeadquartersType(b.Definition));
        var good = MatchKit.Registry.EntriesById(BaseKinds.Good).First(g => hq.OutputStock.GetCount(g) == 0);

        var (gh, cell) = PlaceGuardHouseWithExclusiveTerritoryCell(world, 0);
        var ghType = gh.Type!;
        var ghCell = gh.Cell;
        var chest = world.System<ChestSystem>().AddChest(Chest.GoodsContent, cell);
        chest.SetContentGood(good.Id, 5);
        var host = new SimHost(world, new OfflineTransport(world.Catalog.Commands), SimKit.Options() with { Fences = false });
        host.Flush();

        var first = StepEvents(host, 1).OfType<MessagePosted>().ToArray();
        Assert.Equal((0, 0), (chest.Owner, chest.OpenProgress));
        Assert.Contains(first, m => m.Player == 0 && m.MessageKey == "!chest found" && m.Cell == cell);
        Assert.Contains(first, m => m.Player != 0 && m.MessageKey == "!Player is trying to open a chest!");

        StepEvents(host, 1500);
        Assert.Equal((0, 1500), (chest.Owner, chest.OpenProgress));

        // Destroy the guard house so the chest falls back to neutral (-1).
        gh.Destroy();
        Assert.Equal(-1, mapSys.TerritoryAt(cell));

        var lost = StepEvents(host, 1).OfType<MessagePosted>().ToArray();
        Assert.Equal((-1, 0), (chest.Owner, chest.OpenProgress));
        Assert.DoesNotContain(lost, m => m.MessageKey is "!chest found" or "!Player is trying to open a chest!");

        StepEvents(host, 10);
        Assert.Equal((-1, 10), (chest.Owner, chest.OpenProgress));
        Assert.False(chest.IsOpen(world.System<ChestSystem>().OwningTime));

        // Reclaim the cell and verify progress restarts from 0, messages re-fire, and opening pays HQ.
        var rebuilt = village.PlaceBuilding(world.System<PlayerTable>()[0], ghType, ghCell);
        rebuilt.Complete();
        village.ActivateTerritory(rebuilt, mapSys);
        Assert.Equal(0, mapSys.TerritoryAt(cell));

        var reclaimed = StepEvents(host, 1).OfType<MessagePosted>().ToArray();
        Assert.Equal((0, 0), (chest.Owner, chest.OpenProgress));
        Assert.Contains(reclaimed, m => m.Player == 0 && m.MessageKey == "!chest found" && m.Cell == cell);

        var openEvents = StepEvents(host, world.System<ChestSystem>().OwningTime);
        Assert.Contains(openEvents.OfType<ChestOpened>(), o => o.Chest == chest.Id && o.Player == 0);
        Assert.Equal(5, hq.OutputStock.GetCount(good));
    }

    [Fact]
    public void TerritoryTransferBetweenPlayersResetsProgressAndPaysNewOwner()
    {
        if (!MatchKit.Available) return;
        var map = MatchKit.Map("MP_2P_steinfjord");
        var world = MatchKit.Build(map, MatchKit.WithoutComputers(map));
        var mapSys = world.System<MapSystem>();
        var village = world.System<VillageSystem>();
        var hq0 = village.DepotBuildings.First(b => b.Owner == 0 && VillageSystem.IsHeadquartersType(b.Definition));
        var hq1 = village.DepotBuildings.First(b => b.Owner == 1 && VillageSystem.IsHeadquartersType(b.Definition));
        var good = MatchKit.Registry.EntriesById(BaseKinds.Good)
            .First(g => hq0.OutputStock.GetCount(g) == 0 && hq1.OutputStock.GetCount(g) == 0);

        var (gh, cell) = PlaceGuardHouseWithExclusiveTerritoryCell(world, 0);
        var chest = world.System<ChestSystem>().AddChest(Chest.GoodsContent, cell);
        chest.SetContentGood(good.Id, 8);
        var host = new SimHost(world, new OfflineTransport(world.Catalog.Commands), SimKit.Options() with { Fences = false });
        host.Flush();

        StepEvents(host, 1501);
        Assert.Equal((0, 1500), (chest.Owner, chest.OpenProgress));

        Assert.NotNull(gh.HandOver(1));
        Assert.Equal(1, mapSys.TerritoryAt(cell));

        var transferEvents = StepEvents(host, 1).OfType<MessagePosted>().ToArray();
        Assert.Equal((1, 0), (chest.Owner, chest.OpenProgress));
        Assert.Contains(transferEvents, m => m.Player == 1 && m.MessageKey == "!chest found" && m.Cell == cell);
        Assert.Contains(transferEvents, m => m.Player == 0 && m.MessageKey == "!Player is trying to open a chest!" && m.Cell == cell);

        var openEvents = StepEvents(host, world.System<ChestSystem>().OwningTime);
        var opened = Assert.Single(openEvents.OfType<ChestOpened>());
        Assert.Equal(1, opened.Player);
        Assert.Equal(8, hq1.OutputStock.GetCount(good));
        Assert.Equal(0, hq0.OutputStock.GetCount(good));
    }

    [Heavy]
    [Fact]
    public void MidOpeningSaveLoadRoundTripMatchesUninterruptedRun()
    {
        if (!MatchKit.Available) return;
        var map = MatchKit.Map("MP_2P_steinfjord");
        var world = MatchKit.Build(map, MatchKit.WithoutComputers(map));
        var (_, hq, cell) = FreeCellInHqTerritory(world);
        var good = MatchKit.Registry.EntriesById(BaseKinds.Good).First(g => hq.OutputStock.GetCount(g) == 0);
        var chest = world.System<ChestSystem>().AddChest(Chest.GoodsContent, cell);
        chest.SetContentGood(good.Id, 9);
        var host = new SimHost(world, new OfflineTransport(world.Catalog.Commands), SimKit.Options() with { Fences = false });
        host.Flush();

        host.Step(1500);
        Assert.Equal((0, 1499), (chest.Owner, chest.OpenProgress));

        var saveBytes = host.Save();
        var loaded = World.Load(world.Catalog, MatchKit.Registry, SaveGame.Parse(saveBytes, MatchKit.Registry));
        var loadedHost = MatchKit.Host(loaded);
        loadedHost.Flush();
        Assert.True(loadedHost.Save().AsSpan().SequenceEqual(saveBytes), "immediate re-save must be byte-identical");

        var loadedChest = loaded.System<ChestSystem>().ById(chest.Id)!;
        Assert.Equal((0, 1499, good.Id, 9), (loadedChest.Owner, loadedChest.OpenProgress, loadedChest.GoodId, loadedChest.GoodCount));

        int? openedTickUninterrupted = null, openedTickLoaded = null;
        for (int t = 1501; t <= 3010; t++)
        {
            var e1 = StepEvents(host, 1);
            var e2 = StepEvents(loadedHost, 1);
            if (e1.OfType<ChestOpened>().Any()) openedTickUninterrupted = world.Tick;
            if (e2.OfType<ChestOpened>().Any()) openedTickLoaded = loaded.Tick;
            Assert.Equal(world.ComputeStateHash(), loaded.ComputeStateHash());
            Assert.Equal(world.ComputeStateHash(), loaded.ComputeStateHash());
        }

        Assert.Equal(3000, openedTickUninterrupted);
        Assert.Equal(openedTickUninterrupted, openedTickLoaded);
        var loadedHq = loaded.System<VillageSystem>().ById(hq.Id)!;
        Assert.Equal(9, hq.OutputStock.GetCount(good));
        Assert.Equal(9, loadedHq.OutputStock.GetCount(good));
    }

    [Fact]
    public void OpeningChestWithNoHqOrNonHqDepotOrMultipleHqsOrUnfinishedHq()
    {
        if (!MatchKit.Available) return;
        var map = MatchKit.Map("MP_2P_steinfjord");

        // Case A: no HQ (only non-HQ depot + guard house holding territory) -> opens cleanly, goods lost, depot untouched.
        {
            var world = MatchKit.Build(map, MatchKit.WithoutComputers(map));
            var village = world.System<VillageSystem>();
            var mapSys = world.System<MapSystem>();
            var tribe = world.System<PlayerTable>()[0].TribeDef!;
            var hq = village.DepotBuildings.First(b => b.Owner == 0 && VillageSystem.IsHeadquartersType(b.Definition));
            var storeType = tribe.Buildings.Select(r => r.Entry!)
                .First(e => e.Definition is BuildingDef d && d.Depot && !VillageSystem.IsHeadquartersType(d));
            var storeDef = (BuildingDef)storeType.Definition;
            var storeCell = HexGrid.Spiral(hq.Cell, 10)
                .First(c => HexGrid.Distance(c, hq.Cell) >= 4 && mapSys.Query.CanPlaceBuildingTypeAt(storeDef, c, 0));
            var store = village.PlaceBuilding(world.System<PlayerTable>()[0], storeType, storeCell);
            store.Complete();

            var (gh, cell) = PlaceGuardHouseWithExclusiveTerritoryCell(world, 0);
            var good = MatchKit.Registry.EntriesById(BaseKinds.Good).First(g => store.OutputStock.GetCount(g) == 0);
            var chest = world.System<ChestSystem>().AddChest(Chest.GoodsContent, cell);
            chest.SetContentGood(good.Id, 6);
            hq.Destroy();
            Assert.DoesNotContain(village.DepotBuildings, b => b.Owner == 0 && VillageSystem.IsHeadquartersType(b.Definition));

            var host = MatchKit.Host(world);
            var events = StepEvents(host, world.System<ChestSystem>().OwningTime + 2);
            Assert.Contains(events.OfType<ChestOpened>(), o => o.Chest == chest.Id && o.Player == 0);
            var config = world.Config<GameConfigDef>(BaseKinds.GameConfigKey)!;
            Assert.Equal(config.OpenChestDoodad!.Entry, chest.Type);
            Assert.Equal(0, store.OutputStock.GetCount(good));
            Assert.NotNull(gh);
        }

        // Case B: multiple HQs -> first HQ in DepotBuildings receives full payout, second gets 0.
        {
            var world = MatchKit.Build(map, MatchKit.WithoutComputers(map));
            var village = world.System<VillageSystem>();
            var mapSys = world.System<MapSystem>();
            var hq1 = village.DepotBuildings.First(b => b.Owner == 0 && VillageSystem.IsHeadquartersType(b.Definition));
            var hqType = hq1.Type!;
            var hqDef = (BuildingDef)hqType.Definition;
            var hq2Cell = HexGrid.Spiral(hq1.Cell, 12)
                .First(c => HexGrid.Distance(c, hq1.Cell) >= 6 && mapSys.InMap(c) && mapSys.TerritoryAt(c) == 0
                    && !mapSys.HasBits(c, GridBits.Blocked | GridBits.Building | GridBits.Water | GridBits.LogicObject));
            var hq2 = village.PlaceBuilding(world.System<PlayerTable>()[0], hqType, hq2Cell);
            hq2.Complete();
            var (_, _, cell) = FreeCellInHqTerritory(world);
            var good = MatchKit.Registry.EntriesById(BaseKinds.Good)
                .First(g => hq1.OutputStock.GetCount(g) == 0 && hq2.OutputStock.GetCount(g) == 0);
            var chest = world.System<ChestSystem>().AddChest(Chest.GoodsContent, cell);
            chest.SetContentGood(good.Id, 10);

            var host = MatchKit.Host(world);
            StepEvents(host, world.System<ChestSystem>().OwningTime + 2);
            Assert.Equal(10, hq1.OutputStock.GetCount(good));
            Assert.Equal(0, hq2.OutputStock.GetCount(good));
        }

        // Case C: unfinished HQ as the player's only HQ -> still receives chest goods (S 005579a0).
        {
            var hqKey = MatchKit.Registry.Entries(BaseKinds.Building)
                .First(e => e.Definition is BuildingDef d && VillageSystem.IsHeadquartersType(d)).Key;
            var customRegistry = MatchKit.RegistryWith(r =>
            {
                r.Get(BaseKinds.Building, hqKey).As<BuildingDef>().Construction.ConstructionTime = 100;
            })!;
            var map2 = MatchKit.Map("MP_2P_steinfjord");
            var world2 = new World(MatchKit.Catalog(), MatchKit.WithoutComputers(map2), new WorldInputs(customRegistry, map2.Map));
            var village2 = world2.System<VillageSystem>();
            var origHq = village2.DepotBuildings.First(b => b.Owner == 0 && VillageSystem.IsHeadquartersType(b.Definition));
            var customHqType = customRegistry.Get(BaseKinds.Building, hqKey);
            var (_, cell2) = PlaceGuardHouseWithExclusiveTerritoryCell(world2, 0);
            var unfinishedCell = HexGrid.Spiral(origHq.Cell, 12)
                .First(c => HexGrid.Distance(c, origHq.Cell) >= 6 && world2.System<MapSystem>().InMap(c)
                    && world2.System<MapSystem>().TerritoryAt(c) == 0
                    && !world2.System<MapSystem>().HasBits(c, GridBits.Blocked | GridBits.Building | GridBits.Water | GridBits.LogicObject));
            origHq.Destroy();
            var unfinishedHq = village2.PlaceBuilding(world2.System<PlayerTable>()[0], customHqType, unfinishedCell);
            Assert.True(unfinishedHq.UnderConstruction);
            var good = customRegistry.EntriesById(BaseKinds.Good).First(g => unfinishedHq.OutputStock.GetCount(g) == 0);
            var chest = world2.System<ChestSystem>().AddChest(Chest.GoodsContent, cell2);
            chest.SetContentGood(good.Id, 7);

            var host2 = MatchKit.Host(world2);
            StepEvents(host2, world2.System<ChestSystem>().OwningTime + 2);
            Assert.True(unfinishedHq.UnderConstruction);
            Assert.Equal(7, unfinishedHq.OutputStock.GetCount(good));
        }
    }

    [Fact]
    public void AlreadyOpenedChestIsUntouchedByTerritoryLossOrTransfer()
    {
        if (!MatchKit.Available) return;
        var map = MatchKit.Map("MP_2P_steinfjord");
        var world = MatchKit.Build(map, MatchKit.WithoutComputers(map));
        var village = world.System<VillageSystem>();
        var hq0 = village.DepotBuildings.First(b => b.Owner == 0 && VillageSystem.IsHeadquartersType(b.Definition));
        var hq1 = village.DepotBuildings.First(b => b.Owner == 1 && VillageSystem.IsHeadquartersType(b.Definition));
        var good = MatchKit.Registry.EntriesById(BaseKinds.Good)
            .First(g => hq0.OutputStock.GetCount(g) == 0 && hq1.OutputStock.GetCount(g) == 0);

        var (gh, cell) = PlaceGuardHouseWithExclusiveTerritoryCell(world, 0);
        var ghType = gh.Type!;
        var ghCell = gh.Cell;
        var chest = world.System<ChestSystem>().AddChest(Chest.GoodsContent, cell);
        chest.SetContentGood(good.Id, 4);
        var host = new SimHost(world, new OfflineTransport(world.Catalog.Commands), SimKit.Options() with { Fences = false });
        int owningTime = world.System<ChestSystem>().OwningTime;
        StepEvents(host, owningTime + 2);
        Assert.True(chest.IsOpen(owningTime));
        Assert.Equal((0, owningTime, 4), (chest.Owner, chest.OpenProgress, hq0.OutputStock.GetCount(good)));

        // Territory drops to neutral (-1) for 50 ticks -> chest remains untouched.
        gh.Destroy();
        Assert.Equal(-1, world.System<MapSystem>().TerritoryAt(cell));
        var neutralEvents = StepEvents(host, 50);
        Assert.Empty(neutralEvents.OfType<ChestOpened>());
        Assert.DoesNotContain(neutralEvents.OfType<MessagePosted>(), m => m.MessageKey is "!chest found" or "!chest opened!");
        Assert.Equal((0, owningTime), (chest.Owner, chest.OpenProgress));

        // Territory transfers to player 1 for 50 ticks -> chest remains untouched, player 1 gets nothing.
        var p1Gh = village.PlaceBuilding(world.System<PlayerTable>()[1], ghType, ghCell);
        p1Gh.Complete();
        village.ActivateTerritory(p1Gh, world.System<MapSystem>());
        Assert.Equal(1, world.System<MapSystem>().TerritoryAt(cell));
        var transferEvents = StepEvents(host, 50);
        Assert.Empty(transferEvents.OfType<ChestOpened>());
        Assert.DoesNotContain(transferEvents.OfType<MessagePosted>(), m => m.MessageKey is "!chest found" or "!chest opened!");
        Assert.Equal((0, owningTime, 0), (chest.Owner, chest.OpenProgress, hq1.OutputStock.GetCount(good)));

        var reloaded = World.Load(world.Catalog, MatchKit.Registry, SaveGame.Parse(host.Save(), MatchKit.Registry));
        var config = reloaded.Config<GameConfigDef>(BaseKinds.GameConfigKey)!;
        Assert.Equal(config.OpenChestDoodad!.Entry, reloaded.System<ChestSystem>().ById(chest.Id)!.Type);
    }

    [Fact]
    public void MapCreateChestInOnStartedOpensInTerritoryAndPersistsAcrossSaveLoad()
    {
        if (!MatchKit.Available) return;
        var loaded = MatchKit.Map("MP_2P_steinfjord");
        var probe = MatchKit.Build(loaded, MatchKit.WithoutComputers(loaded));
        var (_, hq, cell) = FreeCellInHqTerritory(probe);
        var good = MatchKit.Registry.EntriesById(BaseKinds.Good).First(g => hq.OutputStock.GetCount(g) == 0);
        int goodId = good.OriginalId!.Value;

        var source = $"function onStarted() logic.map_createChest({cell.X}, {cell.Y}, {goodId}, 11) end";
        var scriptFile = new MapScriptFile("script/test.lua", Encoding.Latin1.GetBytes(source));
        var scriptSource = new MapScriptSource(scriptFile, MatchKit.Vfs, MatchKit.ScriptSupport);
        var world = new World(MatchKit.Catalog(), MatchKit.WithoutComputers(loaded), new WorldInputs(MatchKit.Registry, loaded.Map, scriptSource));
        Assert.Equal(0, world.System<MapScriptSystem>().ErrorCount);

        var chest = Assert.Single(world.System<ChestSystem>().Chests);
        Assert.Equal((cell, Chest.GoodsContent, goodId, 11, -1), (chest.Cell, chest.ContentKind, chest.GoodId, chest.GoodCount, chest.Owner));

        var host = new SimHost(world, new OfflineTransport(world.Catalog.Commands), SimKit.Options() with { Fences = false });
        host.Flush();
        host.Step(1500);

        var saveBytes = host.Save();
        var save = SaveGame.Parse(saveBytes, MatchKit.Registry);
        var loadedWorld = new World(MatchKit.Catalog(), save.LoadSetup, new WorldInputs(MatchKit.Registry, save.Map, scriptSource) { Save = save });
        Assert.Equal(0, loadedWorld.System<MapScriptSystem>().ErrorCount);
        var loadedChest = Assert.Single(loadedWorld.System<ChestSystem>().Chests);
        var config = loadedWorld.Config<GameConfigDef>(BaseKinds.GameConfigKey)!;
        Assert.Equal((goodId, 11, 0, 1499, config.ChestDoodad!.Entry),
            (loadedChest.GoodId, loadedChest.GoodCount, loadedChest.Owner, loadedChest.OpenProgress, loadedChest.Type));

        var loadedHost = MatchKit.Host(loadedWorld);
        loadedHost.Flush();
        int remaining = loadedWorld.System<ChestSystem>().OwningTime - 1499 + 2;
        host.Step(remaining);
        loadedHost.Step(remaining);

        Assert.Equal(world.ComputeStateHash(), loadedWorld.ComputeStateHash());
        Assert.Equal(11, loadedWorld.System<VillageSystem>().ById(hq.Id)!.OutputStock.GetCount(good));
        Assert.Equal(config.OpenChestDoodad!.Entry, loadedChest.Type);

        var afterOpenSave = SaveGame.Parse(loadedHost.Save(), MatchKit.Registry);
        var afterOpenWorld = new World(MatchKit.Catalog(), afterOpenSave.LoadSetup,
            new WorldInputs(MatchKit.Registry, afterOpenSave.Map, scriptSource) { Save = afterOpenSave });
        Assert.Equal(config.OpenChestDoodad!.Entry, Assert.Single(afterOpenWorld.System<ChestSystem>().Chests).Type);
    }

    [Fact]
    public void MapCreateChestInOnLogicTickAndTopLevelChunk()
    {
        if (!MatchKit.Available) return;
        var loaded = MatchKit.Map("MP_2P_steinfjord");
        var probe = MatchKit.Build(loaded, MatchKit.WithoutComputers(loaded));
        var (_, hq, cell) = FreeCellInHqTerritory(probe);
        var good = MatchKit.Registry.EntriesById(BaseKinds.Good).First(g => hq.OutputStock.GetCount(g) == 0);
        int goodId = good.OriginalId!.Value;

        // Case 1: created in onLogicTick(t) at t == 5 (MapScriptSystem runs after ChestSystem in the tick).
        {
            var source = $"function onLogicTick(t) if t == 5 then logic.map_createChest({cell.X}, {cell.Y}, {goodId}, 4) end end";
            var script = new MapScriptSource(new MapScriptFile("script/tick.lua", Encoding.Latin1.GetBytes(source)), MatchKit.Vfs, MatchKit.ScriptSupport);
            var world = new World(MatchKit.Catalog(), MatchKit.WithoutComputers(loaded), new WorldInputs(MatchKit.Registry, loaded.Map, script));
            var host = MatchKit.Host(world);
            host.Step(5);
            Assert.Empty(world.System<ChestSystem>().Chests);
            host.Step(1);
            var chest = Assert.Single(world.System<ChestSystem>().Chests);
            Assert.Equal((-1, 0), (chest.Owner, chest.OpenProgress));
            host.Step(1);
            Assert.Equal((0, 0), (chest.Owner, chest.OpenProgress));
        }

        // Case 2: created in top-level chunk (runs during MapScript phase before PostLoad).
        {
            var source = $"logic.map_createChest({cell.X}, {cell.Y}, {goodId}, 4)";
            var script = new MapScriptSource(new MapScriptFile("script/top.lua", Encoding.Latin1.GetBytes(source)), MatchKit.Vfs, MatchKit.ScriptSupport);
            var world = new World(MatchKit.Catalog(), MatchKit.WithoutComputers(loaded), new WorldInputs(MatchKit.Registry, loaded.Map, script));
            Assert.Equal(0, world.System<MapScriptSystem>().ErrorCount);
            var chest = Assert.Single(world.System<ChestSystem>().Chests);
            var events = world.TakeEvents().OfType<EntityAdded>().Where(e => e.Kind == EntityKind.Chest && e.Id == chest.Id).ToArray();
            Assert.Contains(events, e => e.Reason == AddReason.Placed);
            Assert.Contains(events, e => e.Reason == AddReason.Loaded);
        }
    }

    [Fact]
    public void MapCreateChestEdgeCasesInvalidGoodCellAndZeroOrNegativeAmount()
    {
        if (!MatchKit.Available) return;
        var loaded = MatchKit.Map("MP_2P_steinfjord");
        var probe = MatchKit.Build(loaded, MatchKit.WithoutComputers(loaded));
        var mapSys = probe.System<MapSystem>();
        var (_, hq, _) = FreeCellInHqTerritory(probe);
        var good = MatchKit.Registry.EntriesById(BaseKinds.Good).First(g => hq.OutputStock.GetCount(g) == 0);
        int goodId = good.OriginalId!.Value;

        var freeCells = new List<MapPos>();
        for (int r = 3; r < 14 && freeCells.Count < 3; r++)
            for (int y = hq.Cell.Y - r; y <= hq.Cell.Y + r && freeCells.Count < 3; y++)
                for (int x = hq.Cell.X - r; x <= hq.Cell.X + r && freeCells.Count < 3; x++)
                {
                    var c = new MapPos(x, y);
                    if (!mapSys.InMap(c) || HexGrid.Distance(c, hq.Cell) != r || mapSys.TerritoryAt(c) != 0) continue;
                    if (mapSys.HasBits(c, GridBits.LogicObject | GridBits.Blocked | GridBits.Water)
                        || mapSys.ObjectAt(c, CellLayer.Building).IsValid
                        || mapSys.ObjectAt(c, CellLayer.Flag).IsValid)
                        continue;
                    freeCells.Add(c);
                }
        Assert.Equal(3, freeCells.Count);

        var source = $@"
function onStarted()
    logic.map_createChest(-1, 0, {goodId}, 3)
    logic.map_createChest({loaded.Map.Width}, 0, {goodId}, 3)
    logic.map_createChest(0, {loaded.Map.Height}, {goodId}, 3)
    logic.map_createChest({freeCells[0].X}, {freeCells[0].Y}, -1, 3)
    logic.map_createChest({freeCells[0].X}, {freeCells[0].Y}, {goodId}, 0)
    logic.map_createChest({freeCells[1].X}, {freeCells[1].Y}, {goodId}, -5)
    logic.map_createChest({freeCells[2].X}, {freeCells[2].Y}, 999999, 4)
end";
        var script = new MapScriptSource(new MapScriptFile("script/edge.lua", Encoding.Latin1.GetBytes(source)), MatchKit.Vfs, MatchKit.ScriptSupport);
        var world = new World(MatchKit.Catalog(), MatchKit.WithoutComputers(loaded), new WorldInputs(MatchKit.Registry, loaded.Map, script));
        Assert.Equal(0, world.System<MapScriptSystem>().ErrorCount);
        var chests = world.System<ChestSystem>();
        Assert.Equal(3, chests.Chests.Count);

        int beforeUnits = world.System<VillageSystem>().ById(hq.Id)!.OutputStock.TotalUnits;
        var host = MatchKit.Host(world);
        var events = StepEvents(host, chests.OwningTime + 2);
        Assert.Equal(3, events.OfType<ChestOpened>().Count());
        var config = world.Config<GameConfigDef>(BaseKinds.GameConfigKey)!;
        Assert.All(chests.Chests, c => Assert.Equal(config.OpenChestDoodad!.Entry, c.Type));
        Assert.Equal(0, world.System<VillageSystem>().ById(hq.Id)!.OutputStock.GetCount(good));
        Assert.Equal(beforeUnits, world.System<VillageSystem>().ById(hq.Id)!.OutputStock.TotalUnits);
    }
}
