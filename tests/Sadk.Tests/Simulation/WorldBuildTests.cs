using Core.Game;
using Core.Game.Entities;
using Core.Game.Map;
using Core.Game.Map.Kernels;
using Core.Game.Navy;
using Core.Game.Village;
using Sadk.Engine.Content;
using Sadk.Engine.Simulation;
using Sadk.Formats.Map;
using Sadk.Session;
using Sadk.Tests.Base;
using StartRecorder = SimTestTypes.StartRecorder;
using static Sadk.Tests.Base.PropertiesHarness;
using Animal = Sadk.Formats.Map.Animal;
using Deposit = Sadk.Formats.Map.Deposit;
using Doodad = Sadk.Formats.Map.Doodad;
using ShipRoute = Sadk.Formats.Map.ShipRoute;
using Cell = Sadk.Formats.Map.Cell;

namespace Sadk.Tests.Simulation;

/// <summary>
/// The world build from a map (docs/remake/sim-boundary.md §5.2; save-format.md §3.2, §3.6; players-victory.md §3.4): a small
/// map made here with types made through the <c>properties</c> API, then the shipped maps of the converted installation.
/// </summary>
public sealed class WorldBuildTests
{
    static PropertiesHarness Types()
    {
        var h = new PropertiesHarness();
        h.Create("tree", "dp_create", "00000011");
        h.Create("deer", "an_create", "00000021");
        h.Create("bush", "dd_create", "00000031");
        h.Create("rock", "dd_create", "00000032");
        h.Call("dd_setBlocking", G("rock"), true);
        h.Create("sign", "dd_create", "00000033");
        h.Call("dd_setLifeTime", G("sign"), 3000);
        h.Create("deerspawn", "sp_create", "00000041");
        h.Call("sp_setType", G("deerspawn"), 1);
        h.Call("sp_addUniqueId", G("deerspawn"), G("deer"));
        h.Create("bavarians", "tp_create", "00000101");
        h.Call("tp_setName", G("bavarians"), "Bavarian");
        h.Create("castle", "bp_create", "00000201");
        h.Call("bp_setDepot", G("castle"), 1);
        h.Call("bp_setCasern", G("castle"), true);
        h.Call("bp_setTerritoryBuilding", G("castle"), true);
        h.Call("tp_addBuilding", G("bavarians"), G("castle"));
        return h;
    }

    static S2mMap SmallMap()
    {
        const int w = 8, h = 8;
        var m = new S2mMap
        {
            Width = w, Height = h, VertexWidth = 4 * w + 1, VertexHeight = 4 * h + 1, UidCounter = 1000, MinHeight = -100,
            NextTickTime = 0, AccumulatedTime = 0,
        };
        m.Heights = Enumerable.Range(0, m.VertexWidth * m.VertexHeight).ToArray();
        m.Patterns = new int[w * h];
        m.GridStates = new uint[w * h];
        m.GroundResources = Enumerable.Repeat(new GroundResource(0, -1), w * h).ToArray();
        m.Territory = Enumerable.Repeat(-1, w * h).ToArray();
        m.Exploration = Enumerable.Range(0, 8).Select(_ => new byte[w * h]).ToArray();
        m.Continent = Enumerable.Repeat(-1, w * h).ToArray();
        m.Info.Name = "small";
        m.Info.Width = w;
        m.Info.Height = h;
        m.Info.StartPositions.AddRange(new[] { new Cell(1, 1), new Cell(6, 1), new Cell(3, 6) });
        for (int i = 0; i < 8; i++) { m.Info.Players[i] = (-1, i, -1, 0); m.Info.PlayerNames[i] = "COMPUTER"; }
        m.Info.InitialGoods[0x101] = new List<(int, int)> { (7, 3) };

        var route = new ShipRoute { Id = 900, HarborA = 901, HarborB = 902 };
        route.Path.AddRange(new[] { new Cell(0, 4), new Cell(1, 4) });
        m.Routes.Add(route);
        m.Harbors.Add(new Harbor { Id = 901, Cell = new Cell(0, 3), Player = -1 });
        m.Deposits.Add(new Deposit { PropertyId = 0x11, Id = 300, Cell = new Cell(2, 2), FinePos = new Cell(9, 8), Growth = 1 });
        m.Deposits.Add(new Deposit { PropertyId = 0x11, Id = 200, Cell = new Cell(4, 2), FinePos = new Cell(16, 8), Growth = -1 });
        m.Deposits.Add(new Deposit { PropertyId = 0x11, Id = 100, Cell = new Cell(5, 3), FinePos = new Cell(22, 12), Growth = 0.5f });
        m.Animals.Add(new Animal { PropertyId = 0x21, Id = 500, Home = new Cell(3, 3), CurrentCell = new Cell(3, 3), TargetCell = new Cell(3, 3), NextCell = Cell.None });
        m.Animals.Add(new Animal { PropertyId = 0x21, Id = 400, Home = new Cell(4, 4), CurrentCell = new Cell(4, 4), TargetCell = new Cell(4, 4), NextCell = Cell.None });
        m.Doodads[0].Add(new Doodad { PropertyId = 0x31, Id = 81, FinePos = new Cell(19, 16) });
        m.Doodads[0].Add(new Doodad { PropertyId = 0x31, Id = 80, FinePos = new Cell(4, 4) });
        m.Doodads[1].Add(new Doodad { PropertyId = 0x33, Id = 70, FinePos = new Cell(8, 20), Lifetime = 50 });
        m.Doodads[2].Add(new Doodad { PropertyId = 0x32, Id = 60, FinePos = new Cell(28, 20) });
        m.Spawns.Add(new Spawn(0x41, 700, new Cell(6, 6)));
        return m;
    }

    static MatchSetup SmallSetup(Func<int, MatchSlot>? slot = null) => new()
    {
        Map = new MapRef("maps/small.sadkmap", ""),
        Slots = Enumerable.Range(0, 8).Select(i => slot?.Invoke(i) ?? new MatchSlot(Colour: i)).ToArray(),
    };

    static World Small(PropertiesHarness types, MatchSetup? setup = null, S2mMap? map = null) =>
        new(MatchKit.Catalog(SimulationSource.Of("starts", typeof(StartRecorder))), setup ?? SmallSetup(), new WorldInputs(types.Registry, map ?? SmallMap()));

    static string Describe(SimEvent e) => e switch
    {
        EntityAdded a => $"+{a.Kind} {a.Id}",
        EntityRemoved r => $"-{r.Kind} {r.Id} {r.Reason}",
        MapChanged c => $"map {c.Layer} {c.Player}",
        PlayerAdded p => $"player {p.Index}",
        PlayerRenamed p => $"rename {p.Index} {p.Name}",
        _ => e.GetType().Name,
    };

    [Fact]
    public void TheBuildAnnouncesTheMapsObjectsInThePostLoadOrder()
    {
        var types = Types();
        var world = Small(types);
        var events = world.TakeEvents().Select(Describe).ToList();
        Assert.Equal(new[]
        {
            "WorldBuildBegin", "map reinitialised -1",
            // navy: routes, harbours; resources: deposits with growth ≥ 0 in file order, animals by ascending id;
            // doodads: static, temporary, blocking, each by ascending id; spawn points
            "+shipRoute 900", "+harbour 901", "+deposit 300", "+deposit 100", "+animal 400", "+animal 500",
            "+doodad 80", "+doodad 81", "+doodad 70", "+doodad 60", "+spawnPoint 700",
            "map territory -1", "map exploration -1", "WorldBuildEnd",
        }, events);
        Assert.Empty(world.BuildWarnings);
        Assert.Equal(1000ul, world.Ids.Next);
        Assert.Equal(-1, world.Tick);
        Assert.Equal(-1, world.BuiltTick);
        // the logic record's load rule: nextTickTime ≤ accumulatedTime → accumulatedTime = nextTickTime − 0.01
        Assert.Equal(new LogicClock(0, 0, -0.01f), world.StartClock);
        // the batch rests at 1 after the build
        Assert.Equal(1, world.MapBatch.Counter);
    }

    [Fact]
    public void LoadedObjectsKeepTheirIdsAndTheirDerivedState()
    {
        var world = Small(Types());
        var resources = world.System<ResourceSystem>();
        Assert.Equal(new long[] { 300, 200, 100 }, resources.Deposits.Select(d => d.Id.Value));
        // active iff depleting, growing or counting down: the grown one is not
        Assert.Equal(new long[] { 200, 100 }, resources.ActiveDeposits.Select(d => d.Id.Value));
        var map = world.System<MapSystem>();
        Assert.Equal(new EntityId(300), map.ObjectAt(new MapPos(2, 2), CellLayer.Deposit));
        Assert.Equal(new EntityId(200), map.ObjectAt(new MapPos(4, 2), CellLayer.Deposit));   // registered, though not shown
        // the grid bits are the map's: nothing set at load
        Assert.All(map.GridStates.ToArray(), b => Assert.Equal(0u, b));
        Assert.Single(resources.AnimalsAt(new MapPos(3, 3)));
        Assert.Equal(2, resources.AnimalsInBlock(new MapPos(0, 0)));
        // the doodad cell: nearest sample vertex (vertex (19, 16) lies next to cell (5, 4), not in cell 4)
        var doodads = world.System<DoodadSystem>();
        Assert.Equal(new MapPos(5, 4), doodads.ById(new EntityId(81))!.Cell);
        Assert.Equal(DoodadClass.Temporary, doodads.ById(new EntityId(70))!.Class);
        Assert.Equal(50, doodads.ById(new EntityId(70))!.Lifetime);
        // views
        Assert.True(world.TryGet<IEntityView>(new EntityId(500), out var deer) && deer.Kind == EntityKind.Animal);
        Assert.False(world.TryGet<IEntityView>(new EntityId(12345), out _));
        var found = new List<EntityId>();
        world.Query(EntityKind.Deposit, new GridRect(0, 0, 7, 7), found);
        Assert.Equal(new[] { new EntityId(100), new EntityId(200), new EntityId(300) }, found);
        Assert.Same(map, world.Map);
        Assert.Equal(map.Heights[7], world.Map!.HeightAt(new FinePos(7, 0)));
    }

    /// <summary>
    /// The map's geometry and grids as the kernels read them (<see cref="MapGrid"/>) agree with the kernels' own test grid
    /// and with the map's bits and heights.
    /// </summary>
    [Fact]
    public void TheMapGridServesTheKernelsContracts()
    {
        var m = SmallMap();
        m.GridStates[2 * 8 + 3] = GridBits.Water | GridBits.Deposit;
        m.GridStates[5 * 8 + 6] = GridBits.Building;
        var world = Small(Types(), map: m);
        var grid = world.System<MapSystem>().Grid;
        var reference = new Kernels.TestHexGrid(8, 8);
        Assert.Equal((reference.Width, reference.Height, reference.FineWidth, reference.FineHeight), (grid.Width, grid.Height, grid.FineWidth, grid.FineHeight));
        for (int y = -1; y <= 8; y++)
            for (int x = -1; x <= 8; x++)
            {
                var c = new Core.Game.Map.Kernels.GridCell(x, y);
                var f = new Core.Game.Map.Kernels.FinePoint(4 * x + 1, 4 * y + 3);
                for (int dir = 0; dir < 6; dir++)
                {
                    Assert.Equal(reference.Step(c, dir), grid.Step(c, dir));
                    Assert.Equal(reference.Step(f, dir), grid.Step(f, dir));
                }
                Assert.Equal(reference.Distance(c, new(3, 4)), grid.Distance(c, new(3, 4)));
                Assert.Equal(reference.Distance(f, new(13, 9)), grid.Distance(f, new(13, 9)));
                Assert.Equal(reference.DirectionTo(f, new(13, 9)), grid.DirectionTo(f, new(13, 9)));
                Assert.Equal(reference.CenterOf(c), grid.CenterOf(c));
                Assert.Equal(reference.CellOf(f), grid.CellOf(f));
            }
        Core.Game.Map.Kernels.IWalkTerrain terrain = grid;
        Assert.False(terrain.IsWalkable(new(3, 2)));
        Assert.True(terrain.IsWater(new(3, 2)) && terrain.HasDepositBit(new(3, 2)));
        Assert.False(terrain.IsWalkable(new(6, 5)));
        Assert.True(terrain.IsWalkable(new(1, 1)));
        Assert.False(terrain.IsWalkable(new(-1, 1)));
        Assert.Equal(m.Heights[9 * 33 + 13], terrain.VertexHeight(new(13, 9)));
    }

    [Fact]
    public void AnIdStoredTwiceKeepsTheLaterObjectAndIsReported()
    {
        var m = SmallMap();
        m.Doodads[0].Add(new Doodad { PropertyId = 0x31, Id = 81, FinePos = new Cell(12, 12) });
        m.Spawns.Add(new Spawn(0x41, 5000, new Cell(1, 6)));
        var world = Small(Types(), map: m);
        var doodads = world.System<DoodadSystem>();
        Assert.Equal(2, doodads.Of(DoodadClass.Static).Count);
        Assert.Equal(new FinePos(12, 12), doodads.ById(new EntityId(81))!.FinePos);
        Assert.Contains(world.BuildWarnings, w => w.Contains("81 is stored twice"));
        // an id the counter has not passed: kept, and reported
        Assert.Contains(world.BuildWarnings, w => w.Contains("spawn point ids are not below the unique id counter 1000"));
        Assert.Equal(2, world.System<SpawnPointSystem>().Spawns.Count);
    }

    [Fact]
    public void TheSpawnPointQueryAnswersInFileOrder()
    {
        var m = SmallMap();
        m.Spawns.Add(new Spawn(0x41, 600, new Cell(2, 6)));
        var world = Small(Types(), map: m);
        var found = new List<EntityId>();
        world.System<SpawnPointSystem>().Query(EntityKind.SpawnPoint, new GridRect(0, 0, 32, 32), found);
        Assert.Equal(new[] { new EntityId(700), new EntityId(600) }, found);
    }

    [Fact]
    public void AtHardcoreTheComputerGetsTheBonusAndFreeMinesAndThePlayerNeither()
    {
        // the diamond (StartResourceLevels.Hardcore, !tooltip_severity_hardcore): the opponents get a resource bonus and their
        // mines need no food, the player plays with moderate start resources (S 005be350, S 005be330)
        var setup = SmallSetup(i => i switch
        {
            0 => new MatchSlot(SlotKind.LocalHuman, 0x101, Colour: 4, Team: 1, Name: "Hans"),
            1 => new MatchSlot(SlotKind.Closed, Colour: 1),
            2 => new MatchSlot(SlotKind.Computer, 0x101, Colour: 6, Team: 2, AiLevel: 1),
            _ => new MatchSlot(Colour: i),
        }) with { StartResources = StartResourceLevels.Hardcore };
        var players = Small(Types(), setup).System<PlayerTable>();
        var (hans, ai) = (players[0], players[2]);
        Assert.Equal((3, 3), (hans.State, ai.State));
        Assert.Equal((false, true), (hans.GetsStartBonus, hans.MinesNeedFood));
        Assert.Equal((true, false), (ai.GetsStartBonus, ai.MinesNeedFood));
    }

    [Fact]
    public void PlayersComeFromTheSlotsInSlotOrderAndOnlyForStartPositions()
    {
        var types = Types();
        var setup = SmallSetup(i => i switch
        {
            0 => new MatchSlot(SlotKind.LocalHuman, 0x101, Colour: 4, Team: 1, Name: "Hans"),
            1 => new MatchSlot(SlotKind.Closed, Colour: 1),
            2 => new MatchSlot(SlotKind.Computer, 0x101, Colour: 6, Team: 1, AiLevel: 1, Name: "COMPUTER"),
            3 => new MatchSlot(SlotKind.Computer, 0x101, Colour: 3, Team: 2),     // no start position 3: never created
            _ => new MatchSlot(Colour: i),
        }) with { StartResources = 1 };
        var world = Small(types, setup);
        var players = world.System<PlayerTable>();
        Assert.Equal(new[] { 0, 2 }, players.ActivePlayers.Select(p => p.Index));
        var hans = players[0];
        Assert.Equal(("Hans", 4, 1, 1, SlotKind.LocalHuman), (hans.Name, hans.ColorIndex, hans.Team, hans.State, hans.Kind));
        Assert.Equal("bavarians", hans.Tribe!.Key);
        Assert.True(hans.GetsStartBonus);
        Assert.Equal(0, hans.UpdatePhase);
        // the computer: renamed to its text key <tribe name>_AI_<level>_<slot>, level 1 → AI level 2
        var ai = players[2];
        Assert.Equal(("Bavarian_AI_1_2", true), (ai.Name, ai.NameIsKey));
        Assert.Equal(4, ai.UpdatePhase);
        Assert.False(ai.GetsStartBonus);
        // allies spot each other
        Assert.True(hans.HasSpotted(2) && ai.HasSpotted(0) && hans.HasSpotted(0));
        Assert.False(hans.HasSpotted(1));
        // per active slot in order: the AI first, then the start
        Assert.Equal(new[]
        {
            "start 0 (1, 1) castle goods 1 bonus 0", "ai 2 (3, 6) 2", "start 2 (3, 6) castle goods 1 bonus 0",
            "construction all",
        }, world.System<StartRecorder>().Calls);
        var events = world.TakeEvents().Select(Describe).Where(e => e.StartsWith("player") || e.StartsWith("rename")).ToList();
        Assert.Equal(new[] { "player 0", "player 2", "rename 2 Bavarian_AI_1_2" }, events);
        // the map info took the setup's slots (a free game)
        Assert.Equal(SlotKind.Computer, world.System<MapSystem>().Info.Slots[3].Kind);
    }

    [Fact]
    public void ACampaignMapTakesTheMapsOwnSlotsAndKeepsTheNames()
    {
        var m = SmallMap();
        m.Info.PlayerController[0] = 2;
        m.Info.PlayerController[1] = 1;
        m.Info.Players[1] = (0x101, 2, -1, 2);
        var world = Small(Types(), SmallSetup() with { MapType = MapTypes.Campaign }, m);
        var players = world.System<PlayerTable>();
        Assert.Equal(new[] { 0, 1 }, players.ActivePlayers.Select(p => p.Index));
        Assert.Equal(("COMPUTER", false), (players[1].Name, players[1].NameIsKey));
        Assert.Contains("ai 1 (6, 1) 3", world.System<StartRecorder>().Calls);
    }

    [Fact]
    public void FogOfWarOffExploresTheInteriorForEveryNonEnemy()
    {
        var setup = SmallSetup(i => i == 0 ? new MatchSlot(SlotKind.LocalHuman, 0x101) : i == 1 ? new MatchSlot(SlotKind.Computer, 0x101, Colour: 1) : new MatchSlot(Colour: i))
                    with { RevealMap = true };
        var world = Small(Types(), setup);
        var map = world.System<MapSystem>();
        for (int y = 0; y < 8; y++)
            for (int x = 0; x < 8; x++)
            {
                bool inside = x > 0 && x < 6 && y > 0 && y < 6;      // RevealHexArea: 0 < x < W − 2, 0 < y < H − 2
                Assert.Equal(inside, map.IsExplored(new MapPos(x, y), 0));
                Assert.Equal(inside, map.IsExplored(new MapPos(x, y), 1));
            }
        Assert.Contains(world.TakeEvents(), e => e is MapChanged { Player: 1 } c && c.Layer == MapLayer.Exploration);
    }

    [Fact]
    public void TheBatchFlushesOnlyWhenTheOutermostBracketCloses()
    {
        var world = Small(Types());
        var recorder = world.System<StartRecorder>();
        recorder.Calls.Clear();
        var batch = world.MapBatch;
        // no bracket open: at once
        batch.InvalidateConstruction(new MapPos(3, 3), 1, 8, 8);
        Assert.Equal(new[] { "construction (2, 2)..(4, 4)" }, recorder.Calls);
        // the tick's bracket and one nested in it: collected, flushed when the counter is back above 0
        batch.Begin();
        batch.Begin();
        batch.InvalidateConstructionAround(new MapPos(0, 0), 8, 8);
        batch.End();
        Assert.Single(recorder.Calls);
        batch.End();
        Assert.Equal("construction (0, 0)..(4, 4)", recorder.Calls[1]);
        Assert.Equal(1, batch.Counter);
    }

    [Fact]
    public void ADoodadUnderABuildingGoesWhenTheBatchCloses()
    {
        var world = Small(Types());
        world.TakeEvents();
        var map = world.System<MapSystem>();
        var doodads = world.System<DoodadSystem>();
        var cell = doodads.ById(new EntityId(81))!.Cell;
        world.MapBatch.Begin();
        map.SetBits(cell, GridBits.Building);
        world.MapBatch.MarkDoodads(new GridRect(cell.X, cell.Y, cell.X, cell.Y));
        Assert.NotNull(doodads.ById(new EntityId(81)));
        world.MapBatch.End();
        Assert.Null(doodads.ById(new EntityId(81)));
        var removed = Assert.Single(world.TakeEvents().OfType<EntityRemoved>());
        Assert.Equal((new EntityId(81), RemoveReason.Obstructed), (removed.Id, removed.Reason));
        // a blocking doodad stays (the checks never look at the blocking index), a new one takes the next id
        var added = doodads.Add(world.Registry!.Get(BaseKinds.Doodad, "rock"), new FinePos(13, 13));
        Assert.Equal(new EntityId(1000), added.Id);
        Assert.Equal(added.Cell.SampleVertex, added.FinePos);        // a blocking doodad snaps to its cell's sample vertex
        Assert.True(map.HasBits(added.Cell, GridBits.LogicObject));
    }

    [Fact]
    public void AWorldNeedsTheMapItsSetupNamesAndViceVersa()
    {
        var types = Types();
        var catalog = MatchKit.Catalog();
        Assert.Throws<ArgumentException>(() => new World(catalog, SmallSetup(), new WorldInputs(types.Registry)));
        Assert.Throws<ArgumentException>(() => new World(catalog, new MatchSetup(), new WorldInputs(types.Registry, SmallMap())));
        Assert.Throws<ArgumentException>(() => new World(catalog, SmallSetup() with { Players = new[] { 0 } }, new WorldInputs(types.Registry, SmallMap())));
        // a world without a map: the begin and end, no phases
        var empty = new World(catalog, new MatchSetup { Players = new[] { 0 } });
        Assert.Equal(new[] { "WorldBuildBegin", "WorldBuildEnd" }, empty.TakeEvents().Select(Describe));
        Assert.Equal(0ul, empty.Ids.Next);
        Assert.Equal(new LogicClock(0, 0, 0), empty.StartClock);
    }

    [Fact]
    public void TheSetupWritesAndReadsBack()
    {
        var setup = SmallSetup(i => new MatchSlot((SlotKind)(i % 4), 0x101 + i, i, i - 1, i % 3, $"p{i}")) with
        {
            MapType = MapTypes.Campaign, StartResources = 0, RevealMap = true, WinCondition = 3, GameSeed = 0xABCDEF, NetTickLength = 4, Network = true,
        };
        var w = new SimBinaryWriter();
        setup.Write(w);
        var back = MatchSetup.Read(new SimBinaryReader(w.ToArray()));
        Assert.Equal(setup, back);
        // the second form (without the network flag) reads as an offline session
        var v2 = MatchSetup.Read(new SimBinaryReader(w.ToArray()[..^1]), 2);
        Assert.Equal(setup with { Network = false }, v2);
        // the first form (seed, net tick length, players) still reads
        var old = new SimBinaryWriter();
        old.UInt32(7);
        old.VarInt(1);
        old.VarUInt(2);
        old.VarInt(0);
        old.VarInt(3);
        var v1 = MatchSetup.Read(new SimBinaryReader(old.ToArray()), 1);
        Assert.Equal(new[] { 0, 3 }, v1.Players);
        Assert.Null(v1.Map);
    }

    [Fact]
    public void AMapWorldStartsItsClockAHundredthBeforeTickZero()
    {
        var world = Small(Types());
        var host = new SimHost(world, new OfflineTransport(world.Catalog.Commands), SimKit.Options(0.1));
        Assert.Equal(0, host.Advance(0.005, 0.005).Ticks);
        Assert.Equal(1, host.Advance(0.006, 0.006).Ticks);
        Assert.Equal(0, world.Tick);
    }

    // ── The shipped maps ────────────────────────────────────────────────────────────────────────────────────────

    /// <summary>
    /// Every shipped free-game map: its objects with their stored ids and counts, the counter, the grids as stored, the
    /// post-load order of the "added" events, no warning.
    /// </summary>
    [Heavy]
    [Fact]
    public void EveryFreeGameMapBuildsAsTheFileHoldsIt()
    {
        if (!MatchKit.Available) return;
        foreach (var name in MatchKit.FreeGameMaps)
        {
            var loaded = MatchKit.Map(name);
            var m = loaded.Map;
            var world = MatchKit.Build(loaded);
            Assert.True(world.BuildWarnings.Count == 0, $"{name}: {string.Join("; ", world.BuildWarnings)}");
            // the start castles take four ids each: building, flag, the flag's two net continents; a computer player's castle one
            // more between the building and its flag, its first AI cell (NAI::Player::OnBuildingAdded S 00584030 → CellSystem::AddCell
            // S 0058b2b0 → Cell::Init S 005949e0; the castle has no product and plants nothing, so no production or need)
            int starts = world.System<PlayerTable>().ActivePlayers.Count();
            int computers = world.System<PlayerTable>().ActivePlayers.Count(p => p.Kind == SlotKind.Computer);
            Assert.Equal((ulong)m.UidCounter + 4ul * (ulong)starts + (ulong)computers, world.Ids.Next);
            Assert.Equal(-1, world.Tick);
            Assert.False(loaded.HasScript, name);
            var map = world.System<MapSystem>();
            // the castles level their ground and flatten their flags' cells: every changed vertex lies near a castle
            var castles = world.System<VillageSystem>().Buildings.Select(b => b.Cell.SampleVertex).ToList();
            Assert.Equal(starts, castles.Count);
            for (int i = 0; i < m.Heights.Length; i++)
                if (m.Heights[i] != map.Heights[i])
                {
                    var v = new FinePos(i % map.VertexWidth, i / map.VertexWidth);
                    Assert.True(castles.Any(c => HexGrid.Distance(c, v) <= 8), $"{name}: vertex {v} changed");
                }
            Assert.True(m.Patterns.AsSpan().SequenceEqual(map.Patterns), name);
            Assert.Equal(m.MinHeight, map.WaterLevel);
            Assert.Equal(m.Deposits.Count, world.System<ResourceSystem>().Deposits.Count);
            var doodads = world.System<DoodadSystem>();
            Assert.Equal(m.Spawns.Count, world.System<SpawnPointSystem>().Spawns.Count);
            Assert.Equal(m.Routes.Count, world.System<NavySystem>().Routes.Count);
            Assert.Equal(m.Harbors.Count, world.System<NavySystem>().Harbours.Count);

            // the post-load order, computed from the file: routes, harbours, grown deposits in file order, animals by
            // id, static, temporary and blocking doodads each by id, spawns
            var expected = m.Routes.Select(r => r.Id!.Value)
                .Concat(m.Harbors.Select(h => h.Id!.Value))
                .Concat(m.Deposits.Where(d => d.Growth >= 0).Select(d => d.Id!.Value))
                .Concat(m.Animals.Select(a => a.Id!.Value).Order())
                .Concat(m.Doodads.SelectMany(list => list.Select(d => d.Id!.Value).Order()))
                .Concat(m.Spawns.Select(s => s.Id!.Value));
            var events = world.TakeEvents();
            Assert.Equal(expected, events.OfType<EntityAdded>().Where(e => e.Reason == AddReason.Loaded).Select(e => e.Id.Value));
            Assert.IsType<WorldBuildBegin>(events[0]);
            Assert.Contains(events, e => e is WorldBuildEnd);
            // every stored object kept its id; the new ones are the castles and their flags, with ids from the counter on
            Assert.All(events.OfType<EntityAdded>(), e => Assert.True(e.Id.IsValid && (ulong)e.Id.Value < world.Ids.Next, $"{name}: {e}"));
            Assert.All(events.OfType<EntityAdded>().Where(e => e.Reason == AddReason.Placed),
                e => Assert.True((ulong)e.Id.Value >= (ulong)m.UidCounter && (e.Kind == EntityKind.Building || e.Kind == EntityKind.Flag), $"{name}: {e}"));
            // the doodads the castles obstruct are gone, the rest stay
            int obstructed = events.OfType<EntityRemoved>().Count(r => r.Kind == EntityKind.Doodad && r.Reason == RemoveReason.Obstructed);
            Assert.Equal(m.Doodads.Sum(l => l.Count) - obstructed, Enumerable.Range(0, 3).Sum(c => doodads.Of((DoodadClass)c).Count));
        }
    }

    /// <summary>
    /// The doodad cell rule against the maps: a deposit stores its cell and the vertex it is drawn at (its sample vertex,
    /// or one step from it), and the nearest-cell rule gives the stored cell for every deposit of every shipped map, where
    /// the truncating formula alone (the remake's earlier <c>Doodad.NearestCell</c>) misses many.
    /// </summary>
    [Fact]
    public void TheNearestCellRuleGivesEveryDepositsStoredCell()
    {
        if (!MatchKit.Available) return;
        int deposits = 0, formulaMisses = 0;
        foreach (var name in MatchKit.FreeGameMaps)
        {
            var m = MatchKit.Map(name).Map;
            foreach (var d in m.Deposits)
            {
                var fine = new FinePos(d.FinePos.X, d.FinePos.Y);
                Assert.Equal(new MapPos(d.Cell.X, d.Cell.Y), HexGrid.NearestCell(fine, m.Width, m.Height));
                if (HexGrid.CellOfVertex(fine) != new MapPos(d.Cell.X, d.Cell.Y)) formulaMisses++;
                deposits++;
            }
            // and a blocking doodad's cell carries the logic-object bit the map stores for it
            foreach (var d in m.Doodads[2])
            {
                var c = HexGrid.NearestCell(new FinePos(d.FinePos.X, d.FinePos.Y), m.Width, m.Height);
                Assert.True((m.GridStates[c.Y * m.Width + c.X] & GridBits.LogicObject) != 0, $"{name}: blocking doodad {d.Id} at {c}");
            }
        }
        Assert.True(deposits > 10000, $"{deposits} deposits");
        Assert.True(formulaMisses > 1000, $"the formula misses {formulaMisses} of {deposits}");
    }

    /// <summary>
    /// Every step of every stored sea route is a single step of the direction table (map-format.md §5.1: 615 steps).
    /// </summary>
    [Fact]
    public void EverySeaRouteStepIsOneHexStep()
    {
        if (!MatchKit.Available) return;
        int steps = 0;
        foreach (var name in MatchKit.FreeGameMaps)
            foreach (var r in MatchKit.Map(name).Map.Routes)
                for (int i = 1; i < r.Path.Count; i++, steps++)
                    Assert.Equal(1, HexGrid.Distance(new MapPos(r.Path[i - 1].X, r.Path[i - 1].Y), new MapPos(r.Path[i].X, r.Path[i].Y)));
        Assert.True(steps > 0);
    }

    [Fact]
    public void TheShippedSetupMakesAHumanAndComputersWithTheMapsTribes()
    {
        if (!MatchKit.Available) return;
        var loaded = MatchKit.Map("MP_6P_ship_ahoi");
        var world = MatchKit.Build(loaded, catalog: MatchKit.Catalog(SimulationSource.Of("starts", typeof(StartRecorder))));
        var players = world.System<PlayerTable>();
        // ship_ahoi stores 2, 1, 1, 1, 1, 1, 0, 0 for its six start positions
        Assert.Equal(new[] { 0, 1, 2, 3, 4, 5 }, players.ActivePlayers.Select(p => p.Index));
        Assert.Equal(SlotKind.LocalHuman, players[0].Kind);
        Assert.All(players.ActivePlayers.Skip(1), p => Assert.True(p.NameIsKey && p.Name.Contains("_AI_"), p.Name));
        Assert.All(players.ActivePlayers, p => Assert.NotNull(p.Tribe));
        Assert.All(players.ActivePlayers, p => Assert.NotEmpty(p.Priorities.Entries));
        Assert.Equal(2, players[0].State);
        var calls = world.System<StartRecorder>().Calls;
        Assert.Equal(6, calls.Count(c => c.StartsWith("start ")));
        Assert.Equal(5, calls.Count(c => c.StartsWith("ai ")));
        Assert.All(calls.Where(c => c.StartsWith("start ")), c => Assert.Contains(" castle ", c));
    }

    /// <summary>
    /// The map objects of a match come from the world's events (<see cref="Core.Game.Rendering.Objects.SimulationObjects"/>):
    /// for every shipped map they are the objects, the order and the vertices of the map view, which reads the lists itself,
    /// so the presentation's draws are the same.
    /// </summary>
    [Heavy]
    [Fact]
    public void TheWorldsEventsGiveTheMapViewsObjectsInItsOrder()
    {
        if (!MatchKit.Available) return;
        foreach (var name in MatchKit.FreeGameMaps)
        {
            var loaded = MatchKit.Map(name);
            var world = MatchKit.Build(loaded);
            var objects = new Core.Game.Rendering.Objects.SimulationObjects();
            var events = world.TakeEvents();
            foreach (var e in events) objects.Apply(e);
            var obstructed = events.OfType<EntityRemoved>().Where(r => r.Reason == RemoveReason.Obstructed).Select(r => r.Id.Value).ToHashSet();
            // the element of a route end or a harbour is fixed by the code, not by a type
            static (Core.Game.Rendering.Objects.ObjectId, Core.Game.Rendering.Objects.MapObjectList, int, int, int) Key(Core.Game.Rendering.Objects.PlacementRequest r) =>
                (r.Id, r.List, r.List is Core.Game.Rendering.Objects.MapObjectList.Route or Core.Game.Rendering.Objects.MapObjectList.Harbor ? 0 : r.TypeId, r.Vx, r.Vy);
            // less the doodads the start castles obstruct (removed when the build's batch closes)
            var fromMap = Core.Game.Rendering.Objects.MapObjectPlacement.Requests(loaded.Map).Select(Key).Where(k => !obstructed.Contains(k.Item1.Entity)).ToList();
            // and without the start castles' flags, which the map's lists do not hold
            var fromWorld = objects.Current.Where(r => r.List != Core.Game.Rendering.Objects.MapObjectList.Flag).Select(Key).ToList();
            int first = Enumerable.Range(0, Math.Min(fromMap.Count, fromWorld.Count)).FirstOrDefault(i => fromMap[i] != fromWorld[i], -1);
            Assert.True(first < 0 && fromMap.Count == fromWorld.Count,
                $"{name}: {fromMap.Count} from the map, {fromWorld.Count} from the world; first difference at {first}: {(first >= 0 ? $"{fromMap[first]} / {fromWorld[first]}" : "")}");
        }
    }

    [Fact]
    public void TwoBuildsAreEqualAndTheSetupMatters()
    {
        if (!MatchKit.Available) return;
        var loaded = MatchKit.Map("MP_2P_steinfjord");
        var a = MatchKit.Build(loaded);
        var b = MatchKit.Build(MatchKit.Map("MP_2P_steinfjord"));
        Assert.Equal(a.ComputeStateHash(), b.ComputeStateHash());
        Assert.Equal(a.ComputeStateHash(), b.ComputeStateHash());
        Assert.Equal(a.TakeEvents().Select(Describe), b.TakeEvents().Select(Describe));
        var richer = MatchKit.Build(loaded, MatchKit.Setup(loaded) with { StartResources = 0 });
        Assert.NotEqual(a.ComputeStateHash(), richer.ComputeStateHash());
        var revealed = MatchKit.Build(loaded, MatchKit.Setup(loaded) with { RevealMap = true });
        // exploration is not in the checksum, but the reveal lets each player spot the castles on cells it explored
        // (ExploreArea's second step, S 00674800), and the spotted flags are
        Assert.NotEqual(a.ComputeStateHash(), revealed.ComputeStateHash());
        Assert.NotEqual(a.ComputeStateHash(), revealed.ComputeStateHash());
    }

    [Fact]
    public void ASessionOnAMapWorldReplaysToTheSameChecksums()
    {
        if (!MatchKit.Available) return;
        var loaded = MatchKit.Map("MP_2P_steinfjord");
        var world = MatchKit.Build(loaded);
        var transport = new OfflineTransport(world.Catalog.Commands);
        var host = MatchKit.Host(world, transport);
        host.Step(3);
        host.Submit(new SetDefenseFactor(0.25f));
        host.Step(5);
        host.Submit(new SetGameSpeed(2));
        host.Step(6);
        var log = host.FinishLog();
        var stream = new MemoryStream();
        log.Write(stream, world.Catalog.Commands);
        var read = CommandLog.Read(stream.ToArray(), world.Catalog.Commands);
        Assert.Equal(log.Setup, read.Setup);
        var again = MatchKit.Map(read.Setup.Map!.Path);
        Assert.Equal(read.Setup.Map, again.Ref);
        var result = Replay.Run(world.Catalog, read, SimKit.Options(), inputs: new WorldInputs(MatchKit.Registry, again.Map));
        Assert.True(result.Matches, string.Join(", ", result.Mismatches));
        Assert.True(result.Compared > 5);
        // the same log against bytes that differ is refused
        Assert.Throws<InvalidDataException>(() => MatchMaps.Load(MatchKit.Vfs, MatchKit.Registry, read.Setup.Map with { ContentHash = new string('0', 64) }));
    }
}
