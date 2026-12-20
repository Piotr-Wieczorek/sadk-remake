using Core.Game.Entities;
using Core.Game.MapScript;
using Core.Game.Village;
using Sadk.Engine.Content;
using Sadk.Engine.Registry;
using Sadk.Engine.Simulation;
using Xunit.Abstractions;

namespace Sadk.Tests.Simulation;

/// <summary>
/// The moments of api-27 (docs/remake/mod-api.md M5): each is announced where the original's code path makes its transition,
/// made only while wanted (<see cref="World.Wants{T}"/>): a match that nobody listens to makes none, and one whose moments a
/// handler of the world hears keeps the same state, tick for tick.
/// </summary>
public sealed class MomentEventsTests(ITestOutputHelper output)
{
    /// <summary>
    /// The types of the moments made while wanted, which a base match never makes.
    /// </summary>
    static readonly Type[] Moments =
    [
        typeof(GoodDelivered), typeof(NeedServed), typeof(DepositHarvested), typeof(DepositSown),
        typeof(BuildingOccupied), typeof(BuildingTerritoryChanged), typeof(OrderUnserved), typeof(OrderSupplierFound), typeof(GoodsSpilled),
        typeof(ConstructionStroke),
        typeof(SoldierKilled), typeof(AttackStarted), typeof(BuildingConquered), typeof(ShipConditionChanged), typeof(PlayerLockChanged),
    ];

    /// <summary>
    /// The moments six computer players make in their first 3,000 ticks on MP_6P_middle_of_nowhere (a sowing comes later in such
    /// a match, and no computer player removes a building or waits for a settler there that early: <c>GathererMatchTests</c>
    /// hears the forester's sowing, this class's light tests a spill, an unserved order and the locks, <c>FightEndTests</c> the
    /// military's moments, <c>NavyPieceTests</c> a ship's condition).
    /// </summary>
    static readonly Type[] Early =
        [typeof(GoodDelivered), typeof(NeedServed), typeof(DepositHarvested), typeof(BuildingOccupied), typeof(BuildingTerritoryChanged), typeof(ConstructionStroke)];

    sealed class Run(World world)
    {
        public World World { get; } = world;
        public readonly List<(int Tick, SimEvent Event)> Events = new();

        public void Step(int ticks)
        {
            for (int i = 0; i < ticks; i++)
            {
                World.BeginTick();
                World.UpdateSystems();
                foreach (var e in World.TakeEvents()) Events.Add((World.Tick, e));
            }
        }

        public IEnumerable<T> Of<T>() => Events.Select(e => e.Event).OfType<T>();
    }

    /// <summary>
    /// Six computer players build up on MP_6P_middle_of_nowhere for 3,000 ticks twice: once with nothing listening, once with a
    /// handler of the world for every moment. The first makes none of the moments, the second those of <see cref="Early"/>;
    /// their state hashes stay equal, and their other events too. What each moment says agrees with the others: a delivered
    /// good's package served its need first; a harvest's next stage and a sowing's deposit were shown in the same tick; a
    /// building is occupied once and takes its land right after; a stroke follows its site's change.
    /// </summary>
    [Fact, Heavy]
    public void TheMomentsAreMadeOnlyWhileWantedAndChangeNothing()
    {
        if (!MatchKit.Available) return;
        var map = MatchKit.Map("MP_6P_middle_of_nowhere");
        var plain = new Run(MatchKit.Build(map));
        var heard = new Run(MatchKit.Build(map));
        int handled = 0;
        var owner = heard.World.System<VillageSystem>();
        foreach (var type in Moments)
            typeof(MomentEventsTests).GetMethod(nameof(Listen), System.Reflection.BindingFlags.NonPublic | System.Reflection.BindingFlags.Static)!
                .MakeGenericMethod(type).Invoke(null, [heard.World, owner, (Action)(() => handled++)]);
        plain.World.TakeEvents();
        heard.World.TakeEvents();
        for (int step = 0; step < 6; step++)
        {
            plain.Step(500);
            heard.Step(500);
            Assert.Equal(plain.World.ComputeStateHashes(), heard.World.ComputeStateHashes());
        }
        output.WriteLine($"ticks: {heard.World.Tick}");
        Assert.DoesNotContain(plain.Events, e => Moments.Contains(e.Event.GetType()));
        foreach (var type in Moments)
        {
            int n = heard.Events.Count(e => e.Event.GetType() == type);
            output.WriteLine($"{type.Name}: {n}");
            if (Early.Contains(type)) Assert.True(n > 0, $"no {type.Name} in {heard.World.Tick} ticks");
        }
        Assert.Equal(heard.Events.Count(e => Moments.Contains(e.Event.GetType())), handled);
        // the other events are the same in both, in the same order
        Assert.Equal(plain.Events.Select(e => (e.Tick, e.Event.GetType())), heard.Events.Where(e => !Moments.Contains(e.Event.GetType())).Select(e => (e.Tick, e.Event.GetType())));

        // a delivery of a need's good follows the need's service by the same package, for the same building and good
        var served = new Dictionary<EntityId, NeedServed>();
        foreach (var (tick, e) in heard.Events)
            switch (e)
            {
                case NeedServed s:
                    Assert.True(s.Building.IsValid != s.Ship.IsValid);
                    Assert.InRange(s.RequestedAt, 0, tick);
                    served[s.Package] = s;
                    break;
                case GoodDelivered d when !d.Returned:
                    Assert.True(served.Remove(d.Package, out var need), $"tick {tick}: {d} without its need's service");
                    Assert.Equal((need.Good, need.Building, need.Ship, need.Owner), (d.Good, d.Building, d.Ship, d.Owner));
                    break;
                case GoodDelivered d:
                    Assert.True(d.Building.IsValid);
                    break;
            }
        Assert.Contains(heard.Of<GoodDelivered>(), d => d.Carrier.IsValid);

        // a harvest names the gatherer's building and the next stage that was shown at once; a sowing follows the deposit's
        // showing in the same tick
        var village = heard.World.System<VillageSystem>();
        foreach (var (tick, e) in heard.Events)
            switch (e)
            {
                case DepositHarvested h:
                    Assert.True(h.By.IsValid);
                    if (h.Next.IsValid)
                        Assert.Contains(heard.Events, x => x.Tick == tick && x.Event is DepositShown shown && shown.Id == h.Next && shown.Cell == h.Cell);
                    else Assert.Contains(heard.Events, x => x.Tick == tick && x.Event is DepositDepleted dd && dd.Id == h.Deposit);
                    break;
                case DepositSown s:
                    Assert.True(s.By.IsValid);
                    Assert.Contains(heard.Events, x => x.Tick == tick && x.Event is DepositShown shown && shown.Id == s.Deposit);
                    break;
            }
        Assert.Contains(heard.Of<DepositHarvested>(), h => h.Next.IsValid);

        // a building is occupied once; one with a territory range takes its land in the same tick; a stroke follows its
        // site's change in the same tick
        var occupied = new HashSet<EntityId>();
        var events = heard.Events;
        for (int i = 0; i < events.Count; i++)
            switch (events[i].Event)
            {
                case BuildingOccupied o:
                    Assert.True(occupied.Add(o.Building), $"{o} twice");
                    if (((BuildingDef?)o.Type?.Definition)?.Military.TerritoryRange > 0)
                        Assert.Contains(events.Skip(i + 1).TakeWhile(x => x.Tick == events[i].Tick), x => x.Event is BuildingTerritoryChanged { Active: true } t && t.Building == o.Building);
                    break;
                case BuildingTerritoryChanged t:
                    Assert.True(t.Radius > 0);
                    break;
                case ConstructionStroke st:
                    Assert.True(st.Builder.IsValid && st.Work > 0f);
                    Assert.Contains(events.Take(i).Reverse().TakeWhile(x => x.Tick == events[i].Tick),
                        x => x.Event is ConstructionChanged c && c.Id == st.Building || x.Event is UpgradeChanged u && u.Id == st.Building);
                    break;
            }
        Assert.Contains(heard.Of<BuildingTerritoryChanged>(), t => t.Active);
    }

    static void Listen<T>(World world, SimSystem owner, Action counted) where T : SimEvent => world.On<T>(owner, _ => counted());

    static SimEvent[] Tick(World w, int ticks = 1)
    {
        var all = new List<SimEvent>();
        for (int i = 0; i < ticks; i++)
        {
            w.BeginTick();
            w.UpdateSystems();
            all.AddRange(w.TakeEvents());
        }
        return all.ToArray();
    }

    /// <summary>
    /// A finished hut with remains, its output stock filled, removed with its goods (<c>Village_SpillBuildingGoodsOnRemoval</c>
    /// S 005594e0): its stock goes onto its flag until the flag is full for a good, the rest is lost. <see cref="GoodsSpilled"/>
    /// names what the flag took, as the packages that appeared there, and what was lost; together they are the hut's stock (the
    /// refund of its construction keeps none: no good of the fixture's tribe list). Nothing is made where nothing wants it.
    /// </summary>
    [Fact]
    public void ARemovedBuildingsSpillIsAnnouncedWithWhatTheFlagTookAndWhatWasLost()
    {
        var types = PlacementTests.Types(h =>
        {
            h.Create("remainsSmall", "rm_create", "00000501");
            h.Call("bp_setRemains", Sadk.Tests.Base.PropertiesHarness.G("hut"), Sadk.Tests.Base.PropertiesHarness.G("remainsSmall"));
        });
        foreach (bool wanted in new[] { false, true })
        {
            var world = PlacementTests.Build(types);
            var village = world.System<VillageSystem>();
            var hut = village.PlaceBuilding(world.System<Core.Game.PlayerTable>()[0], world.Registry!.Get(BaseKinds.Building, "hut"), new MapPos(14, 12),
                new PlaceOptions { BatchEditing = true });
            Assert.True(hut.Finished);
            var (plank, stone) = (world.Registry.Get(BaseKinds.Good, "plank"), world.Registry.Get(BaseKinds.Good, "stone"));
            village.AddToStock(hut, plank, 60);
            village.AddToStock(hut, stone, 3);
            var stock = hut.OutputStock.Entries.Where(e => e.Value > 0).Select(e => (Good: e.Key, Count: e.Value)).ToList();
            world.TakeEvents();
            using var interest = wanted ? world.Interest.Want<GoodsSpilled>() : null;
            village.RemoveBuilding(hut, true);
            var events = world.TakeEvents();
            if (!wanted)
            {
                Assert.Empty(events.OfType<GoodsSpilled>());
                continue;
            }
            var spill = Assert.Single(events.OfType<GoodsSpilled>());
            Assert.Equal((hut.Id, 0, hut.EntranceFlag, false), (spill.Building, spill.Owner, spill.Flag, spill.UpgradeCancelled));
            Assert.NotEmpty(spill.Lost);                                     // more than the flag takes
            var packages = events.OfType<EntityAdded>().Where(a => a.Kind == EntityKind.Package).GroupBy(a => a.Type!)
                .Select(g => (g.Key, g.Count())).OrderBy(g => g.Key.Id).ToList();
            Assert.Equal(packages, spill.Placed.Select(p => (p.Good, p.Amount)).OrderBy(g => g.Good.Id).ToList());
            var together = spill.Placed.Concat(spill.Lost).GroupBy(p => p.Good).Select(g => (g.Key, g.Sum(p => p.Amount))).OrderBy(g => g.Key.Id);
            Assert.Equal(stock.OrderBy(g => g.Good.Id), together);
        }
    }

    // a store's order for a good no depot holds: the castle's order (a store's category) waits for a hermit
    static (World World, VillageSystem Village, Building Castle, RegistryEntry Hermit) Hermits()
    {
        var types = PlacementTests.Types(h => h.Create("hermit", "gp_create", "00000399"));
        var world = PlacementTests.Build(types);
        var village = world.System<VillageSystem>();
        return (world, village, Assert.Single(village.Buildings), world.Registry!.Get(BaseKinds.Good, "hermit"));
    }

    /// <summary>
    /// A settler order whose node finds no supplier (<c>OrderSystem::Update</c> S 005626c0) is announced once per spell
    /// (<see cref="OrderUnserved"/>), not at every visit; the first visit that finds a supplier ends the spell
    /// (<see cref="OrderSupplierFound"/>), and the order served then ends with its removal. An order left waiting after another
    /// took the only unit begins a second spell. The marks are kept whether anything wants the events or not: a twin world that
    /// wants nothing keeps the same state, tick for tick.
    /// </summary>
    [Fact]
    public void AnOrderWithoutASupplierIsAnnouncedOncePerSpellAndAgainAfterItsSupplierWasFound()
    {
        var (world, village, castle, hermit) = Hermits();
        var (plain, plainVillage, plainCastle, _) = Hermits();
        using var unserved = world.Interest.Want<OrderUnserved>();
        using var found = world.Interest.Want<OrderSupplierFound>();
        var a = village.CreateBuildingOrder(castle, hermit);
        var b = village.CreateBuildingOrder(castle, hermit);
        plainVillage.CreateBuildingOrder(plainCastle, hermit);
        plainVillage.CreateBuildingOrder(plainCastle, hermit);
        int category = village.CategoryOf(a).Id;
        var events = new List<SimEvent>();
        void Run(int ticks)
        {
            for (int i = 0; i < ticks; i++)
            {
                events.AddRange(Tick(world));
                Assert.Empty(Tick(plain).OfType<OrderUnserved>());
                Assert.Equal(plain.ComputeStateHash(), world.ComputeStateHash());
            }
        }
        Run(10);
        Assert.Equal(new[] { new OrderUnserved(a.Id, 0, hermit, category, castle.EntranceFlag), new OrderUnserved(b.Id, 0, hermit, category, castle.EntranceFlag) },
            events.OfType<OrderUnserved>());
        Assert.Empty(events.OfType<OrderSupplierFound>());
        Assert.True(a.IsUnserved && b.IsUnserved && a.IsUnservedUnder(village.CategoryOf(a)));
        Assert.Equal(new[] { a, b }, village.UnservedOrders);

        // one hermit in the castle: both orders find it, the older is served, the younger waits again for the next one
        events.Clear();
        village.AddToStock(castle, hermit, 1);
        plainVillage.AddToStock(plainCastle, hermit, 1);
        Run(10);
        var spells = events.Where(e => e is OrderUnserved or OrderSupplierFound or SettlerOrderServed).ToList();
        Assert.Equal(new SimEvent[]
            {
                new OrderSupplierFound(a.Id, 0, hermit, category, castle.EntranceFlag, castle.Id),
                new OrderSupplierFound(b.Id, 0, hermit, category, castle.EntranceFlag, castle.Id),
            }, spells.Take(2));
        Assert.IsType<SettlerOrderServed>(spells[2]);
        Assert.Equal(a.Id, ((SettlerOrderServed)spells[2]).Order);
        Assert.Equal(new OrderUnserved(b.Id, 0, hermit, category, castle.EntranceFlag), Assert.Single(spells.Skip(3)));
        Assert.DoesNotContain(a, village.Orders);
        Assert.False(a.IsUnserved);
        Assert.Equal(new[] { b }, village.UnservedOrders);

        // a cancelled order ends its spell with its removal
        village.RemoveOrder(b);
        plainVillage.RemoveOrder(plainVillage.Orders.Single());
        Assert.Empty(village.UnservedOrders);
        Run(3);
    }

    /// <summary>
    /// A spell outlives a save: a world loaded in the middle of one keeps the mark (the remake section's record
    /// <c>Remake Unserved Orders</c>), announces nothing again, and has the state hash of the world that ran on. A save written
    /// before the marks (the same save without the record) loads with them clear, and the next visit announces the order once.
    /// </summary>
    [Fact]
    public void AWaitingOrderKeepsItsSpellThroughASaveAndASaveWithoutTheMarksAnnouncesItAgain()
    {
        if (!MatchKit.Available) return;
        var loaded = MatchKit.Map("MP_2P_steinfjord");
        var world = MatchKit.Build(loaded, MatchKit.WithoutComputers(loaded));
        var village = world.System<VillageSystem>();
        var castle = village.DepotBuildings.First(b => b.Owner == 0);
        var good = world.Registry!.Entries(BaseKinds.Good)
            .First(g => g.Definition is GoodDef && !village.DepotBuildings.Any(d => d.OutputStock.HasGood(g)));
        var order = village.CreateBuildingOrder(castle, good);
        using (world.Interest.Want<OrderUnserved>())
            Assert.Equal(order.Id, Assert.Single(Tick(world, 5).OfType<OrderUnserved>()).Order);
        var bytes = world.Save(world.CurrentClock);

        World Load(byte[] save)
        {
            var w = World.Load(world.Catalog, MatchKit.Registry, SaveGame.Parse(save, MatchKit.Registry));
            w.TakeEvents();
            return w;
        }
        var again = Load(bytes);
        Assert.Equal(world.ComputeStateHash(), again.ComputeStateHash());
        Assert.True(again.Save(again.CurrentClock).AsSpan().SequenceEqual(bytes), "saved again, the bytes differ");
        Assert.True(again.System<VillageSystem>().OrderById(order.Id)!.IsUnserved);
        using (again.Interest.Want<OrderUnserved>())
            Assert.Empty(Tick(again, 5).OfType<OrderUnserved>());
        Tick(world, 5);
        Assert.Equal(world.ComputeStateHash(), again.ComputeStateHash());

        var old = Load(WithoutRecord(bytes, "core.game.village.remakestate", "Remake Unserved Orders"));
        Assert.False(old.System<VillageSystem>().OrderById(order.Id)!.IsUnserved);
        Assert.Empty(old.System<VillageSystem>().UnservedOrders);
        using (old.Interest.Want<OrderUnserved>())
            Assert.Equal(order.Id, Assert.Single(Tick(old, 5).OfType<OrderUnserved>()).Order);
    }

    // the save without one record of an extension section (its last), as a save written before that record was
    static byte[] WithoutRecord(byte[] save, string section, string record)
    {
        var (offset, length) = SaveGame.Parse(save, MatchKit.Registry).Extensions[section];
        var name = System.Text.Encoding.ASCII.GetBytes(record);
        var tag = new byte[12];
        System.Buffers.Binary.BinaryPrimitives.WriteUInt32LittleEndian(tag.AsSpan(4), Sadk.Formats.Container.Crc32.Compute(name));
        System.Buffers.Binary.BinaryPrimitives.WriteUInt32LittleEndian(tag.AsSpan(8), (uint)name.Length);
        int at = save.AsSpan(offset, length).IndexOf(tag);
        Assert.True(at >= 0, $"no record {record} in {section}");
        var stripped = new List<byte>(save.Length);
        stripped.AddRange(save.AsSpan(0, offset - 4).ToArray());
        stripped.AddRange(BitConverter.GetBytes(at));
        stripped.AddRange(save.AsSpan(offset, at).ToArray());
        stripped.AddRange(save.AsSpan(offset + length).ToArray());
        return stripped.ToArray();
    }

    /// <summary>
    /// The marks cost a base match nothing: a world whose order waits allocates nothing more per tick than the same world
    /// without the order, when nothing wants the events.
    /// </summary>
    [Fact]
    public void AWaitingOrdersVisitsAllocateNothing()
    {
        long PerTicks(bool order)
        {
            var (world, village, castle, hermit) = Hermits();
            if (order) village.CreateBuildingOrder(castle, hermit);
            Tick(world, 20);
            long before = GC.GetAllocatedBytesForCurrentThread();
            for (int i = 0; i < 200; i++)
            {
                world.BeginTick();
                world.UpdateSystems();
                world.TakeEvents();
            }
            return GC.GetAllocatedBytesForCurrentThread() - before;
        }
        PerTicks(true);
        long without = PerTicks(false), with = PerTicks(true);
        output.WriteLine($"200 ticks: {without} bytes without the order, {with} with it");
        Assert.Equal(without, with);
    }

    /// <summary>
    /// The player's lock maps (mod-surface.md A10): a lock (S 005bfeb0) and an unlock (S 005bf040) that change a map are announced
    /// while wanted, a lock set again and a lock lifted that was not set are not; <c>ClearLockMaps</c> (S 005be9e0) announces each
    /// lock it lifts by category and id. Lock maps without a world (the tests' own) announce nothing.
    /// </summary>
    [Fact]
    public void APlayersLocksAreAnnouncedWhenTheyChangeWhileWanted()
    {
        if (!MatchKit.Available) return;
        var loaded = MatchKit.Map("MP_2P_steinfjord");
        var world = MatchKit.Build(loaded, MatchKit.WithoutComputers(loaded));
        var locks = world.System<MapScriptSystem>().Locks;
        world.TakeEvents();
        locks.Lock(0, PlayerLocks.Buildings, 7);
        Assert.Empty(world.TakeEvents().OfType<PlayerLockChanged>());
        Assert.True(locks.IsLocked(0, PlayerLocks.Buildings, 7));
        using (world.Interest.Want<PlayerLockChanged>())
        {
            locks.Lock(0, PlayerLocks.Buildings, 7);                   // set again: no change
            locks.Unlock(1, PlayerLocks.Buildings, 7);                 // not set for player 1
            locks.Lock(1, PlayerLocks.Jobs, 30);
            locks.Unlock(0, PlayerLocks.Buildings, 7);
            locks.Lock(0, PlayerLocks.Jobs, 31);
            locks.Lock(0, PlayerLocks.Buildings, 9);
            locks.Lock(0, PlayerLocks.Buildings, 2);
            locks.Clear(0);
            Assert.Equal(new[]
                {
                    new PlayerLockChanged(1, PlayerLocks.Jobs, 30, true), new PlayerLockChanged(0, PlayerLocks.Buildings, 7, false),
                    new PlayerLockChanged(0, PlayerLocks.Jobs, 31, true), new PlayerLockChanged(0, PlayerLocks.Buildings, 9, true),
                    new PlayerLockChanged(0, PlayerLocks.Buildings, 2, true), new PlayerLockChanged(0, PlayerLocks.Buildings, 2, false),
                    new PlayerLockChanged(0, PlayerLocks.Buildings, 9, false), new PlayerLockChanged(0, PlayerLocks.Jobs, 31, false),
                },
                world.TakeEvents().OfType<PlayerLockChanged>());
            Assert.Empty(locks.Locked(0, PlayerLocks.Buildings));
            Assert.True(locks.IsLocked(1, PlayerLocks.Jobs, 30));
            var own = new PlayerLocks();
            own.Lock(0, PlayerLocks.Buildings, 7);
            Assert.Empty(world.TakeEvents().OfType<PlayerLockChanged>());
        }
    }
}
