using Core.Game.Entities;
using Core.Game.Map;
using Sadk.Engine.Content;
using Sadk.Engine.Simulation;
using Sadk.Formats.Map;
using Sadk.Tests.Base;
using static Sadk.Tests.Base.PropertiesHarness;
using Cell = Sadk.Formats.Map.Cell;

namespace Sadk.Tests.Simulation;

/// <summary>
/// The living map (map-resources.md §3.8-§3.11; logic-core.md §3.5): deposits growing and disappearing, animals spawning and
/// roaming, spawn points, ground resources, on a flat synthetic map with types made through the <c>properties</c> API, and
/// the twenty shipped free-game maps run twice for determinism.
/// </summary>
public sealed class LivingMapTests
{
    internal static PropertiesHarness Types()
    {
        var h = new PropertiesHarness();
        h.Create("tree", "dp_create", "00000011");                          // defaults: start 0.1, speed 0.0009
        h.Create("field", "dp_create", "00000012");
        h.Call("dp_setGrowingStartSize", G("field"), 0.2);
        h.Call("dp_setGrowingSpeed", G("field"), 0.00075);
        h.Call("dp_setLifeTime", G("field"), 3000);
        h.Create("stone2", "dp_create", "00000013");
        h.Create("stone1", "dp_create", "00000014");
        h.Call("dp_nextDeposit", G("stone2"), G("stone1"));
        h.Call("dp_setBlocking", G("stone2"), true);
        h.Call("dp_setBlocking", G("stone1"), true);
        h.Create("deer", "an_create", "00000021");
        h.Call("an_setRange", G("deer"), 6);
        h.Call("an_setMoveDistance", G("deer"), 2);
        h.Call("an_setMovementSpeed", G("deer"), 0.045);
        h.Create("sheep", "an_create", "00000022");
        h.Create("deerspawn", "sp_create", "00000041");
        h.Call("sp_setType", G("deerspawn"), 1);
        h.Call("sp_addUniqueId", G("deerspawn"), G("deer"));
        h.Create("bavarians", "tp_create", "00000101");
        h.Call("tp_setName", G("bavarians"), "Bavarian");
        return h;
    }

    static S2mMap FlatMap(int w = 32, int h = 32)
    {
        var m = new S2mMap
        {
            Width = w, Height = h, VertexWidth = 4 * w + 1, VertexHeight = 4 * h + 1, UidCounter = 1000, MinHeight = -100,
            NextTickTime = 0, AccumulatedTime = 0,
        };
        m.Heights = new int[m.VertexWidth * m.VertexHeight];
        m.Patterns = new int[w * h];
        m.GridStates = new uint[w * h];
        m.GroundResources = Enumerable.Repeat(new GroundResource(0, -1), w * h).ToArray();
        m.Territory = Enumerable.Repeat(-1, w * h).ToArray();
        m.Exploration = Enumerable.Range(0, 8).Select(_ => new byte[w * h]).ToArray();
        m.Continent = Enumerable.Repeat(-1, w * h).ToArray();
        m.Info.Name = "flat";
        m.Info.Width = w;
        m.Info.Height = h;
        m.Info.StartPositions.Add(new Cell(1, 1));
        for (int i = 0; i < 8; i++) { m.Info.Players[i] = (-1, i, -1, 0); m.Info.PlayerNames[i] = "COMPUTER"; }
        return m;
    }

    internal static World Flat(PropertiesHarness types, S2mMap? map = null, params Type[] mod) =>
        new(mod.Length == 0 ? MatchKit.Catalog() : MatchKit.Catalog(SimulationSource.Of("test", mod)), new MatchSetup
        {
            Map = new MapRef("maps/flat.sadkmap", ""),
            Slots = Enumerable.Range(0, 8).Select(i => new MatchSlot(Colour: i)).ToArray(),
        }, new WorldInputs(types.Registry, map ?? FlatMap()));

    internal static void Tick(World w, int n = 1)
    {
        for (int i = 0; i < n; i++)
        {
            w.BeginTick();
            w.UpdateSystems();
        }
    }

    internal static Sadk.Engine.Registry.RegistryEntry Entry(PropertiesHarness h, string kind, int id) => h.Registry.GetById(kind, id);

    // ── Deposits ────────────────────────────────────────────────────────────────────────────────────────────────────

    /// <summary>
    /// A sown tree grows by 0.0009 per update from 0.1 in float32 (<c>Deposit::Update</c> S 005431a0): after 500 updates it holds
    /// the float32 sum 0x3f0cccb4 (0.5499985), and it is grown, and leaves the active list, at the 1001st update, not the
    /// 1000th the decimal arithmetic would give (the sum is 0.9999...); a field (0.2, 0.00075) needs 1067.
    /// </summary>
    [Fact]
    public void DepositsGrowInFloat32AndLeaveTheActiveListWhenGrown()
    {
        var types = Types();
        var world = Flat(types);
        var resources = world.System<ResourceSystem>();
        var tree = resources.CreateDepositFromScript(Entry(types, "deposit", 0x11), new MapPos(5, 5), full: false)!;
        Assert.Equal(0.1f, tree.Growth);
        Assert.Contains(tree, resources.ActiveDeposits);
        var events = world.TakeEvents();
        Assert.Single(events.OfType<DepositShown>(), e => e.Id == tree.Id && e.Growth == 0.1f);
        Tick(world, 500);
        Assert.Equal(0x3f0cccb4u, BitConverter.SingleToUInt32Bits(tree.Growth));
        Tick(world, 500);
        Assert.True(tree.Growth < 1.0f);
        Assert.Contains(tree, resources.ActiveDeposits);
        Tick(world);
        Assert.Equal(0x3f801cf6u, BitConverter.SingleToUInt32Bits(tree.Growth));   // 1.0008838
        Assert.True(tree.IsAvailable);
        Assert.DoesNotContain(tree, resources.ActiveDeposits);

        var field = resources.CreateDeposit(Entry(types, "deposit", 0x12), new MapPos(8, 8), full: false);
        Assert.Equal(-1.0f, field.Growth);                         // planted, not sown: does not grow
        Tick(world, 5);
        Assert.Equal(-1.0f, field.Growth);
        resources.Sow(field);
        int updates = 0;
        while (field.Growth < 1.0f) { Tick(world); updates++; }
        Assert.Equal(1067, updates);
    }

    /// <summary>
    /// The active list and the removal (S 00540340, S 00542de0, S 0053f2a0): a field with a lifetime counts it down while no
    /// building reserves it, is marked depleted at 0 ("disappearing"), and is removed at the update on which its counter
    /// reaches 20, 19 updates later; a reserved one does not count down.
    /// </summary>
    [Fact]
    public void ATimedDepositDisappearsTwentyUpdatesAfterItsCountdown()
    {
        var types = Types();
        var world = Flat(types);
        var resources = world.System<ResourceSystem>();
        var map = world.System<MapSystem>();
        var field = resources.CreateDeposit(Entry(types, "deposit", 0x12), new MapPos(4, 4), full: true);
        Assert.Equal(3000, field.TtlWithoutOwner);
        Assert.Contains(field, resources.ActiveDeposits);           // grown, but counting down
        resources.Reserve(field, new EntityId(77));
        Tick(world, 10);
        Assert.Equal(3000, field.TtlWithoutOwner);
        resources.Release(field);
        resources.SetDepositTtl(field, 3);
        world.TakeEvents();
        Tick(world, 2);
        Assert.Equal(1, field.TtlWithoutOwner);
        Tick(world);
        Assert.Equal(1, field.DepletedTicks);
        Assert.Contains(world.TakeEvents(), e => e is DepositDepleted { DepletedTicks: 1 } d && d.Id == field.Id);
        Tick(world, 18);
        Assert.Equal(19, field.DepletedTicks);
        Assert.NotNull(resources.DepositById(field.Id));
        Tick(world);
        Assert.Null(resources.DepositById(field.Id));
        Assert.Equal(21, field.DepletedTicks);                      // updated twice on its last update
        Assert.Contains(world.TakeEvents(), e => e is EntityRemoved r && r.Id == field.Id);
        Assert.False(map.HasBits(new MapPos(4, 4), GridBits.Deposit));
        Assert.Equal(EntityId.None, map.ObjectAt(new MapPos(4, 4), CellLayer.Deposit));
    }

    /// <summary>
    /// <c>resources.depositGrowth</c> (<see cref="IDepositGrowthRule"/>): a layer that halves the growth grows the tree by half
    /// the type's speed per update, and the growth the screen extrapolates (<see cref="ResourceSystem.PerTickOf"/>) is the
    /// layer's; an answer that hides a known deposit is refused.
    /// </summary>
    [Fact]
    public void ADepositsGrowthIsTheRulesWhileAModLayersIt()
    {
        var types = Types();
        var world = Flat(types, null, typeof(SimTestTypes.HalvedGrowth));
        var resources = world.System<ResourceSystem>();
        var tree = resources.CreateDepositFromScript(Entry(types, "deposit", 0x11), new MapPos(5, 5), full: false)!;
        float expected = 0.1f + (0.0009f + 0.1f - 0.1f) / 2;
        Assert.Equal(expected - 0.1f, resources.PerTickOf(tree).Growth);
        Tick(world);
        Assert.Equal(expected, tree.Growth);
        var grown = Flat(types, null);
        var plain = grown.System<ResourceSystem>().CreateDepositFromScript(Entry(types, "deposit", 0x11), new MapPos(5, 5), full: false)!;
        Tick(grown);
        Assert.True(plain.Growth > tree.Growth);

        var refused = Flat(types, null, typeof(SimTestTypes.HiddenGrowth));
        refused.System<ResourceSystem>().CreateDepositFromScript(Entry(types, "deposit", 0x11), new MapPos(5, 5), full: false);
        Assert.Throws<InvalidOperationException>(() => Tick(refused));
    }

    /// <summary>
    /// The removal's update is data (<see cref="GathererLimitsSection.DepletedRemovalTicks"/>, the executable's 20 at
    /// S 00540340): at 5 a depleted field is removed on the update its counter reaches 5.
    /// </summary>
    [Fact]
    public void ADepletedDepositIsRemovedAtTheConfiguredUpdate()
    {
        var types = Types();
        types.Call("cfg_setSettlerSpeed", 0.058);
        types.Get<GameConfigDef>(BaseKinds.Config, BaseKinds.GameConfigKey).Gatherers.DepletedRemovalTicks = 5;
        var world = Flat(types);
        var resources = world.System<ResourceSystem>();
        var field = resources.CreateDeposit(Entry(types, "deposit", 0x12), new MapPos(4, 4), full: true);
        resources.SetDepositTtl(field, 1);
        Tick(world);
        Assert.Equal(1, field.DepletedTicks);
        Tick(world, 3);
        Assert.Equal(4, field.DepletedTicks);
        Assert.NotNull(resources.DepositById(field.Id));
        Tick(world);
        Assert.Null(resources.DepositById(field.Id));
        // a mod removes a deposit by the transition (open since 0.4): out of the lists, the cell cleared, announced
        var tree = resources.CreateDeposit(Entry(types, "deposit", 0x11), new MapPos(6, 6), full: true);
        world.TakeEvents();
        resources.RemoveDeposit(tree, RemoveReason.Removed);
        Assert.Null(resources.DepositById(tree.Id));
        Assert.DoesNotContain(tree, resources.Deposits);
        Assert.Equal(EntityId.None, world.System<MapSystem>().ObjectAt(new MapPos(6, 6), CellLayer.Deposit));
        Assert.Contains(world.TakeEvents(), e => e is EntityRemoved r && r.Id == tree.Id);
    }

    /// <summary>
    /// A harvest (S 00540c40): a stage with a next stage is replaced at once by the next one, full, at the same cell and
    /// vertex with a new id; the last stage is marked depleted and goes onto the active list.
    /// </summary>
    [Fact]
    public void AHarvestReplacesAStageOrDepletesTheLast()
    {
        var types = Types();
        var world = Flat(types);
        var resources = world.System<ResourceSystem>();
        var map = world.System<MapSystem>();
        var cell = new MapPos(6, 7);
        var stone = resources.CreateDeposit(Entry(types, "deposit", 0x13), cell, full: true);
        Assert.True(map.HasBits(cell, GridBits.Blocked | GridBits.Deposit));
        var next = resources.HarvestDepositAt(cell)!;
        Assert.NotEqual(stone.Id, next.Id);
        Assert.Equal(stone.FinePos, next.FinePos);
        Assert.Equal(0x14, next.TypeId);
        Assert.Equal(1.0f, next.Growth);
        Assert.DoesNotContain(next, resources.ActiveDeposits);
        Assert.Equal(next.Id, map.ObjectAt(cell, CellLayer.Deposit));
        Assert.Null(resources.HarvestDepositAt(cell));
        Assert.Equal(1, next.DepletedTicks);
        Assert.Contains(next, resources.ActiveDeposits);
        Tick(world, 19);
        Assert.Equal(EntityId.None, map.ObjectAt(cell, CellLayer.Deposit));
        Assert.False(map.HasBits(cell, GridBits.Blocked));
    }

    /// <summary>
    /// A deposit made at a cell draws one value and is drawn at the sample vertex stepped once in <c>rnd % 6</c>
    /// (<c>Deposit::ctor_AtCell</c> S 005432d0). From the new-game seed the first value is 1257492815 (direction 5).
    /// </summary>
    [Fact]
    public void ADepositMadeAtACellDrawsItsVertex()
    {
        var types = Types();
        var world = Flat(types);
        var resources = world.System<ResourceSystem>();
        long before = world.Random.Draws;
        var d = resources.CreateDeposit(Entry(types, "deposit", 0x11), new MapPos(5, 5), full: true);
        Assert.Equal(before + 1, world.Random.Draws);
        Assert.Equal(HexGrid.Step(new MapPos(5, 5).SampleVertex, (int)(1257492815u % 6)), d.FinePos);
    }

    // ── Animals ─────────────────────────────────────────────────────────────────────────────────────────────────────

    /// <summary>
    /// An animal from a spawn point (S 00538f40, S 005418e0): one draw for the type, one for the first idle counter
    /// <c>rnd % (int)(2 / 0.045 · 3)</c> = <c>rnd % 133</c>; state 6 steps to the neighbour in direction 1 at once, then it idles
    /// and roams within its range around home, never onto mining or border cells, with one draw per search and the
    /// randomised path's draws, at most two searches per tick.
    /// </summary>
    [Fact]
    public void AnimalsSpawnAndRoamFromTheNewGameSeed()
    {
        var types = Types();
        var map = FlatMap();
        // a strip of mining ground and a border the animals avoid
        for (int y = 0; y < 32; y++) { map.GridStates[y * 32 + 20] = 0x10; map.GridStates[y * 32 + 21] = 0x20; }
        map.Spawns.Add(new Spawn(0x41, 999, new Cell(12, 12)));
        var world = Flat(types, map);
        Assert.Equal(SimRandom.DefaultSeed, world.Random.State);
        var resources = world.System<ResourceSystem>();
        var deer = Entry(types, "animal", 0x21);
        var home = new MapPos(10, 10);
        var a = resources.SpawnAnimalWalking(deer, home);
        Assert.Equal((int)(1257492815u % 133u), a.Counter);
        Assert.Equal(1, world.Random.Draws);
        Assert.Equal(1, resources.AnimalsInBlock(home));
        Tick(world);
        // state 6: a walk to (10, 9) (direction 1 from an even row), neighbouring ends: no path draw
        Assert.Equal(2, a.State);
        Assert.Equal(new MapPos(10, 9), a.Target);
        Assert.Equal(1, world.Random.Draws);
        float speed = 0.045f;
        Assert.Equal(0.1f / speed, a.TimeStamp);                  // tick 0 / 10 + 0.1 / speed
        int moves = 0;
        var cells = new HashSet<MapPos>();
        for (int t = 0; t < 3000; t++)
        {
            var before = a.Cell;
            Tick(world);
            if (a.Cell != before) moves++;
            cells.Add(a.Cell);
            Assert.True(HexGrid.Distance(home, a.Cell) <= 6 + 1, $"{a.Cell} left the range");
            Assert.True(a.Cell.X < 20, $"{a.Cell} is mining ground or beyond");
            Assert.True(resources.RoamSearchesThisTick <= 2);
        }
        Assert.True(moves > 10, $"{moves} moves");
        Assert.True(cells.Count > 5, $"{cells.Count} cells");
        Assert.Same(a, resources.AnimalsAt(a.Cell).Single());
    }

    /// <summary>
    /// Two worlds from the same map run the same: the animal and deposit state and the generator are equal after 2000 ticks.
    /// </summary>
    [Fact]
    public void TheLivingMapIsDeterministic()
    {
        uint Run()
        {
            var types = Types();
            var map = FlatMap();
            map.Spawns.Add(new Spawn(0x41, 1001, new Cell(12, 12)));
            map.Spawns.Add(new Spawn(0x41, 1002, new Cell(20, 20)));
            var world = Flat(types, map);
            var resources = world.System<ResourceSystem>();
            for (int i = 0; i < 6; i++) resources.SpawnAnimalWalking(Entry(types, "animal", 0x21), new MapPos(5 + 3 * i, 8 + i));
            for (int i = 0; i < 10; i++) resources.CreateDepositFromScript(Entry(types, "deposit", 0x11), new MapPos(2 + i, 25), full: false);
            Tick(world, 2000);
            return world.ComputeStateHash() ^ (uint)world.Random.Draws;
        }
        Assert.Equal(Run(), Run());
    }

    /// <summary>
    /// <c>NLogic::SpawnAnimal::Spawn</c> S 00538f40 fires when <c>(tick + id) % (rate · spawnPointUpdateTime)</c> is 0 (default
    /// 600) and only while the block holds at most 4 animals by home; a crowded block draws nothing.
    /// </summary>
    [Fact]
    public void SpawnPointsFireOnTheirPhaseUntilTheBlockIsCrowded()
    {
        var types = Types();
        var map = FlatMap();
        map.Spawns.Add(new Spawn(0x41, 1790, new Cell(12, 12)));   // fires at tick 10, 610, 1210, ...
        var world = Flat(types, map);
        var resources = world.System<ResourceSystem>();
        Tick(world, 10);
        Assert.Empty(resources.Animals);
        world.TakeEvents();
        Tick(world);                                                       // tick 10
        Assert.Single(resources.Animals);
        Assert.Equal(AnimalStates.JustSpawned, resources.Animals.Single().State);
        Assert.Contains(world.TakeEvents(), e => e is SpawnTriggered s && s.Id == new EntityId(1790));
        Assert.Equal(2, world.Random.Draws);                              // the type and the idle counter
        for (int i = 0; i < 4; i++) resources.SpawnAnimal(Entry(types, "animal", 0x21), new MapPos(1, 1));
        Assert.Equal(5, resources.AnimalsInBlock(new MapPos(12, 12)));
        Tick(world, 600);                                                  // through tick 610: crowded
        Assert.Equal(5, resources.Animals.Count);
    }

    /// <summary>
    /// The breeding test of <c>CanStartProduction</c> S 00565bd0: more than 19 animals with their home in the anchor's block stop
    /// it.
    /// </summary>
    [Fact]
    public void BreedingStopsAboveNineteenAnimalsInTheBlock()
    {
        var types = Types();
        var world = Flat(types);
        var resources = world.System<ResourceSystem>();
        var anchor = new MapPos(17, 17);
        for (int i = 0; i < 19; i++) resources.SpawnAnimal(Entry(types, "animal", 0x21), new MapPos(16 + i % 8, 16 + i / 8));
        Assert.True(resources.BreedingAllowedAt(anchor));
        var last = resources.SpawnAnimal(Entry(types, "animal", 0x21), new MapPos(15, 31));
        Assert.True(resources.BreedingAllowedAt(anchor));                 // counted by home: another block's
        resources.EraseAnimal(last, RemoveReason.Removed);
        resources.SpawnAnimal(Entry(types, "animal", 0x21), new MapPos(16, 31));
        Assert.False(resources.BreedingAllowedAt(anchor));
        Assert.True(resources.BreedingAllowedAt(new MapPos(0, 0)));
    }

    /// <summary>
    /// The breeding test keeps the original's count of every animal in the block (S 00565bd0) and, when it refuses, falls back to
    /// fewer than 5 of the bred type ([original-bug]: twenty deer stopped a sheep farm for good): with twenty deer the sheep
    /// breed up to their fifth, then stop.
    /// </summary>
    [Fact]
    public void BreedingFallsBackToFewerThanFiveOfTheBredType()
    {
        var types = Types();
        var world = Flat(types);
        var resources = world.System<ResourceSystem>();
        var deer = Entry(types, "animal", 0x21);
        var sheep = Entry(types, "animal", 0x22);
        var anchor = new MapPos(17, 17);
        for (int i = 0; i < 15; i++) resources.SpawnAnimal(sheep, new MapPos(16 + i % 8, 20 + i / 8));
        Assert.True(resources.BreedingAllowedAt(anchor, sheep));          // 15 animals: the original's test
        for (int i = 0; i < 20; i++) resources.SpawnAnimal(deer, new MapPos(16 + i % 8, 16 + i / 8));
        Assert.False(resources.BreedingAllowedAt(anchor));                // 35 animals: the original's test alone refuses
        Assert.False(resources.BreedingAllowedAt(anchor, sheep));         // and 15 sheep are not fewer than 5
        var other = Flat(types).System<ResourceSystem>();
        for (int i = 0; i < 20; i++) other.SpawnAnimal(deer, new MapPos(16 + i % 8, 16 + i / 8));
        for (int i = 0; i < 4; i++) other.SpawnAnimal(sheep, new MapPos(16 + i, 20));
        Assert.Equal(4, other.AnimalsInBlock(anchor, sheep));
        Assert.False(other.BreedingAllowedAt(anchor));
        Assert.True(other.BreedingAllowedAt(anchor, sheep));              // 24 animals, 4 sheep: the fallback breeds
        other.SpawnAnimal(sheep, new MapPos(31, 31));
        Assert.False(other.BreedingAllowedAt(anchor, sheep));             // the fifth sheep: no more
    }

    /// <summary>
    /// <c>RemoveAllAnimalsAt</c> S 0053f840: every animal registered on the cell is erased (no corpse), uncounted from its home
    /// block and announced removed; others stay; a hunter's link is broken through the handlers.
    /// </summary>
    [Fact]
    public void ABuildingRemovesTheAnimalsOnItsCells()
    {
        var types = Types();
        var world = Flat(types);
        var resources = world.System<ResourceSystem>();
        var deer = Entry(types, "animal", 0x21);
        var cell = new MapPos(9, 9);
        var a = resources.SpawnAnimal(deer, cell);
        var b = resources.SpawnAnimal(deer, cell);
        var c = resources.SpawnAnimal(deer, new MapPos(9, 10));
        resources.LinkHunter(b, new EntityId(555));
        Assert.Equal(4, b.State);
        world.TakeEvents();
        resources.RemoveAllAnimalsAt(cell);
        Assert.Null(resources.AnimalById(a.Id));
        Assert.Null(resources.AnimalById(b.Id));
        Assert.NotNull(resources.AnimalById(c.Id));
        Assert.Empty(resources.AnimalsAt(cell));
        Assert.Equal(1, resources.AnimalsInBlock(cell));
        Assert.False(b.Hunter.IsValid);
        var removed = world.TakeEvents().OfType<EntityRemoved>().ToList();
        Assert.Equal(new[] { a.Id, b.Id }, removed.Select(r => r.Id));
        Assert.All(removed, r => Assert.Equal(RemoveReason.Obstructed, r.Reason));
    }

    /// <summary>
    /// The hunters' interface: a linked animal is not huntable; killed it dies for <c>dyingTime</c> updates (55 by default),
    /// is dead, gives its stack goods, disappears for <c>disappearingTime</c> (20) updates and is erased.
    /// </summary>
    [Fact]
    public void AHuntedAnimalDiesAndDisappears()
    {
        var types = Types();
        types.Create("leather", "gp_create", "00000301");
        types.Call("an_addStackGood", G("deer"), G("bavarians"), G("leather"));
        var world = Flat(types);
        var resources = world.System<ResourceSystem>();
        var a = resources.SpawnAnimal(Entry(types, "animal", 0x21), new MapPos(9, 9));
        Assert.Same(a, resources.FindHuntableAnimalAt(new MapPos(9, 9)));
        resources.LinkHunter(a, new EntityId(500));
        Assert.Null(resources.FindHuntableAnimalAt(new MapPos(9, 9)));
        resources.Kill(a);
        Tick(world, 54);
        Assert.Equal(5, a.State);
        Tick(world);
        Assert.Equal(7, a.State);
        var tribe = Entry(types, "tribe", 0x101);
        Assert.False(ResourceSystem.IsStackFull(a, tribe));
        resources.PopStackGood(a, tribe);
        Assert.True(ResourceSystem.IsStackFull(a, tribe));
        resources.StartDisappearing(a);
        Tick(world, 19);
        Assert.NotNull(resources.AnimalById(a.Id));
        Tick(world);
        Assert.Null(resources.AnimalById(a.Id));
    }

    // ── Doodads ─────────────────────────────────────────────────────────────────────────────────────────────────────

    [Fact]
    public void TemporaryDoodadsReuseTheirSnapshotAndExpireInIdOrder()
    {
        var types = Types();
        types.Create("sign", "dd_create", "00000033");
        types.Call("dd_setLifeTime", G("sign"), 102);
        var world = Flat(types);
        var doodads = world.System<DoodadSystem>();
        var type = Entry(types, "doodad", 0x33);
        var first = doodads.AddAtCell(type, new MapPos(3, 3));
        var second = doodads.AddAtCell(type, new MapPos(4, 3));
        world.TakeEvents();
        doodads.Update();
        doodads.RemoveObstructedAt(first.FinePos);
        long before = GC.GetAllocatedBytesForCurrentThread();
        for (int i = 0; i < 100; i++)
        {
            doodads.Update();
            doodads.RemoveObstructedAt(first.FinePos);
        }
        long bytes = GC.GetAllocatedBytesForCurrentThread() - before;
        Assert.Equal(0, bytes);
        Assert.Equal(1, first.Lifetime);
        Assert.Equal(1, second.Lifetime);
        doodads.Update();
        Assert.Equal(new[] { first.Id, second.Id }, world.TakeEvents().OfType<EntityRemoved>().Select(e => e.Id));
    }

    /// <summary>
    /// A temporary doodad (a sign) counts its lifetime down each update and expires at 0 (<c>NDoodads::System::Update</c>
    /// S 005446c0); a settler's skeleton is made only where no doodad stands (S 00656ec0, S 00544080).
    /// </summary>
    [Fact]
    public void SignsExpireAndASkeletonNeedsAFreeVertex()
    {
        var types = Types();
        types.Create("sign", "dd_create", "00000033");
        types.Call("dd_setLifeTime", G("sign"), 30);
        types.Call("dd_setType", G("sign"), 1);
        types.Create("skeleton", "dd_create", "00000034");
        types.Call("cfg_setSettlerSkeletonDoodad", G("skeleton"));
        var world = Flat(types);
        var doodads = world.System<DoodadSystem>();
        var sign = doodads.AddAtCell(Entry(types, "doodad", 0x33), new MapPos(3, 3));
        Assert.Equal(DoodadClass.Temporary, sign.Class);
        Assert.Same(sign, doodads.FindAtCell(new MapPos(3, 3), DoodadType.Sign));
        Assert.Null(doodads.FindAtCell(new MapPos(3, 3), DoodadType.Landscape));
        world.TakeEvents();
        Tick(world, 29);
        Assert.Equal(1, sign.Lifetime);
        Tick(world);
        Assert.Null(doodads.ById(sign.Id));
        Assert.Contains(world.TakeEvents(), e => e is EntityRemoved { Reason: RemoveReason.Expired } r && r.Id == sign.Id);
        var v = new MapPos(6, 6).SampleVertex;
        var skeleton = doodads.AddSkeletonAt(v);
        Assert.NotNull(skeleton);
        Assert.Equal(DoodadClass.Static, skeleton!.Class);
        Assert.Null(doodads.AddSkeletonAt(v));
    }

    // ── Ground resources ────────────────────────────────────────────────────────────────────────────────────────────

    /// <summary>
    /// <c>AddResourceAtCell</c> S 006745e0 and <c>ConsumeAnyResourceAtCell</c> S 00674e70: an amount caps at 7, unlimited (1000)
    /// becomes 7 when added to, and a cell of amount 3 yields <c>min(3, 8) − 1 = 2</c> "remains" answers.
    /// </summary>
    [Fact]
    public void GroundResourcesCapAndRunOut()
    {
        var types = Types();
        var m = FlatMap();
        m.GridStates[3 * 32 + 3] = 0x10;
        m.GroundResources[3 * 32 + 3] = new GroundResource(1000, 0x77);
        m.GridStates[4 * 32 + 4] = 0x10;
        var world = Flat(types, m);
        var map = world.System<MapSystem>();
        var unlimited = new MapPos(3, 3);
        Assert.True(map.ConsumeAnyResourceAt(unlimited));
        Assert.Equal(new CellResource(1000, 0x77), map.ResourceAt(unlimited));
        map.AddResourceAt(unlimited, 0x77, 1);
        Assert.Equal(new CellResource(7, 0x77), map.ResourceAt(unlimited));
        var cell = new MapPos(4, 4);
        map.AddResourceAt(new MapPos(5, 5), 0x77, 3);                     // no mining bit: refused
        Assert.Equal(CellResource.None, map.ResourceAt(new MapPos(5, 5)));
        map.AddResourceAt(cell, 0x77, 3);
        Assert.Equal(new CellResource(3, 0x77), map.ResourceAt(cell));
        map.AddResourceAt(cell, 0x66, 3);                                 // another type: left alone
        Assert.Equal(new CellResource(3, 0x77), map.ResourceAt(cell));
        int products = 0;
        while (map.ConsumeAnyResourceAt(cell)) products++;
        Assert.Equal(2, products);
        Assert.Equal(CellResource.None, map.ResourceAt(cell));
        Assert.Equal(unlimited, map.FindNearestResourceCell(new MapPos(2, 2), 0x77, 3));
        Assert.Equal(MapPos.None, map.FindNearestResourceCell(new MapPos(10, 10), 0x77, 3));
    }

    /// <summary>
    /// The presentation sinks a depleted deposit over the update the world removes it at: the registry's
    /// <see cref="GathererLimitsSection.DepletedRemovalTicks"/> (the executable's 20 in the base data), and a mod's other value.
    /// </summary>
    [Fact]
    public void TheDepositSinksOverTheMatchsRemovalUpdate()
    {
        Assert.Equal(ResourceSystem.RemovalTicks, Core.Game.Rendering.FeedTarget.RemovalTicksOf(null));
        if (!MatchKit.Available) return;
        var config = BaseKinds.ConfigOf<GameConfigDef>(MatchKit.Registry, BaseKinds.GameConfigKey)!;
        Assert.Equal(config.Gatherers.DepletedRemovalTicks, Core.Game.Rendering.FeedTarget.RemovalTicksOf(MatchKit.Registry));
        Assert.Equal(ResourceSystem.RemovalTicks, config.Gatherers.DepletedRemovalTicks);
    }

    // ── The shipped maps ────────────────────────────────────────────────────────────────────────────────────────────

    /// <summary>
    /// Every shipped free-game map runs 300 ticks twice with the same state hash and generator, without an exception; its
    /// animals roam.
    /// </summary>
    [Heavy]
    [Fact]
    public void EveryFreeGameMapLivesTheSameTwice()
    {
        if (!MatchKit.Available) return;
        foreach (var name in MatchKit.FreeGameMaps)
        {
            var loaded = MatchKit.Map(name);
            (uint Hash, uint State, int Moved) Run()
            {
                var world = MatchKit.Build(loaded);
                var resources = world.System<ResourceSystem>();
                var start = resources.Animals.ToDictionary(a => a.Id, a => a.Cell);
                Tick(world, 300);
                int moved = resources.Animals.Count(a => start.TryGetValue(a.Id, out var c) && c != a.Cell);
                return (world.ComputeStateHash(), world.Random.State, moved);
            }
            var first = Run();
            Assert.Equal(first, Run());
            if (loaded.Map.Animals.Count > 0) Assert.True(first.Moved > 0, $"{name}: no animal moved");
        }
    }
}
