using Core.Game;
using Core.Game.Logic;
using Core.Game.Map;
using Core.Game.Military;
using Core.Game.Net;
using Core.Game.Sacrifices;
using Core.Game.Village;
using Core.Game.Village.Kernels;
using Core.Game.Rendering.Messages;
using Sadk.Engine.Content;
using Sadk.Engine.Simulation;
using Xunit.Abstractions;

namespace Sadk.Tests.Simulation;

/// <summary>
/// The village's changes of play-test round 2 on MP_2P_steinfjord with the shipped data (player 0 a god, the computer played as a
/// remote human): the conquest's worker (<c>NVillage::System::ConquerBuilding</c> S 0055a890 → <c>Workers::SpawnWorker</c>
/// S 0055b6a0), the Olympic flame's requests once damaged (<c>Production::RebalanceInputRequests</c> S 00565f00 without the
/// remake's former casern and ignore-costs exits), no regeneration during a cinematic (<c>Hitpoints::Update</c> S 0055b910), the
/// players' contacts and message lists through a save and a load (<c>Player::Store</c> S 005be3c0, <c>Messages::Store</c>
/// S 005c1900 / <c>Load</c> S 005c2520), and two runs of the same session hashing equal.
/// </summary>
public sealed class TerritoryMatchTests(ITestOutputHelper output)
{
    // player 0's (the scots') woodcutter and guard house of GodModeTests, at the same cells
    const int Woodcutter = 1519546275, GuardHouse = 317093379;
    static readonly MapPos WoodcutterCell = new(46, 60), GuardHouseCell = new(52, 56), CastleFlag = new(46, 55);

    static World? Open()
    {
        if (!MatchKit.Available) return null;
        var map = MatchKit.Map("MP_2P_steinfjord");
        var world = MatchKit.Build(map, MatchKit.WithoutComputers(map) with { GodPlayers = new[] { 0 } });
        world.TakeEvents();
        return world;
    }

    static Building Place(World world, int type, MapPos cell)
    {
        var result = world.Execute(new PlaceBuilding(type, cell.X, cell.Y), 0);
        Assert.True(result.Accepted, result.ToString());
        return world.System<VillageSystem>().BuildingAt(cell)!;
    }

    // the type placed for player 0 at the first free, owned cell 4 to 8 steps from the castle, without the placement rules (the
    // flame needs a large site, which steinfjord's castle land does not offer; the test is about its production, not its place)
    static Building PlaceNearCastle(World world, string key)
    {
        var entry = world.Registry!.Get(BaseKinds.Building, key);
        var village = world.System<VillageSystem>();
        var map = world.System<MapSystem>();
        var castle = village.Buildings.First(b => b.Owner == 0);
        var cell = HexGrid.Spiral(castle.Cell, 8).First(c => HexGrid.Distance(c, castle.Cell) >= 4 && map.InMap(c) && map.TerritoryAt(c) == 0
            && HexGrid.Spiral(c, 2).All(n => map.InMap(n) && (map.GridStateAt(n) & (GridBits.Blocked | GridBits.Building | GridBits.Water)) == 0));
        return village.PlaceBuilding(world.System<PlayerTable>()[0], entry, cell);
    }

    static void Connect(World world, MapPos buildingCell)
    {
        Assert.True(world.Execute(new StartStreet(buildingCell.X, buildingCell.Y - 1, false), 0).Accepted);
        Assert.True(world.Execute(new ExtendStreet(CastleFlag.X, CastleFlag.Y), 0).Accepted);
    }

    static List<SimEvent> Run(World world, int ticks, Action<World>? afterTick = null, Func<World, bool>? done = null)
    {
        var events = new List<SimEvent>();
        for (int i = 0; i < ticks; i++)
        {
            world.BeginTick();
            world.UpdateSystems();
            events.AddRange(world.TakeEvents());
            afterTick?.Invoke(world);
            if (done?.Invoke(world) == true) break;
        }
        return events;
    }

    // Building.Hitpoints has an internal setter: the tests set it as a catapult's hit would leave it
    static void SetHitpoints(Building b, int hp) => typeof(Building).GetProperty(nameof(Building.Hitpoints))!.SetValue(b, hp);

    [Fact]
    public void AConqueredWoodcutterGetsAWorkerOfTheNewOwner()
    {
        if (Open() is not { } world) return;
        var village = world.System<VillageSystem>();
        var wood = Place(world, Woodcutter, WoodcutterCell);
        Assert.Equal(1, wood.WorkerCount);
        var plank = wood.Definition.Production.Product.Good?.Entry;
        world.TakeEvents();

        var conquered = village.ConquerBuilding(wood, 1);
        Assert.NotNull(conquered);
        var events = world.TakeEvents();
        Assert.Equal(1, conquered!.Owner);
        // Workers::SpawnWorker on the new building: the type's worker of the new owner, created at the entrance and linked
        Assert.Equal(1, conquered.WorkerCount);
        var added = events.OfType<EntityAdded>().Where(e => e.Kind.Name == "settler").ToList();
        var worker = Assert.Single(added, a => a.Type?.Definition is GoodDef { SettlerType: SettlerType.Worker });
        Assert.Equal((1, conquered.Entrance), (worker.Owner, worker.Cell));
        Assert.Equal(worker.Id, conquered.WorkerSlots.First(w => w.IsValid));
        output.WriteLine($"conquered {conquered.Id} (was {wood.Id}), worker {worker.Id} at {worker.Cell}; product {plank?.Key}");
    }

    [Fact]
    public void ADamagedOlympicFlameRequestsItsRecipe()
    {
        if (Open() is not { } world) return;
        var flame = PlaceNearCastle(world, "sacrificeOlympicFlame");
        var d = flame.Definition;
        Assert.True(d.Production.IgnoreGoodCosts);
        var recipe = ProductionRules.RecipeOf(d).Select(GoodLists.GoodOf).OfType<Sadk.Engine.Registry.RegistryEntry>().ToList();
        Assert.Equal(6, recipe.Count);
        Assert.All(recipe, g => Assert.Equal(0, flame.Requests.CountRequested(g)));     // ignoreGoodCosts: nothing at the start
        SetHitpoints(flame, 30);
        // the next regeneration (+1) runs Hitpoints::OnChanged → RebalanceInputRequests: per recipe good up to
        // max(1, trunc(hp / health × stockLimit)) (S 0055c200); the flame has health 60 and no stock limit (−1), so 1
        var events = Run(world, 300, done: w => flame.Hitpoints != 30);
        Assert.Equal(31, flame.Hitpoints);
        Assert.Contains(events, e => e is HitpointsChanged h && h.Id == flame.Id);
        int limit = ProductionRules.HpScaledStockLimit(d, 31);
        Assert.Equal(Math.Max(1, (int)(31f / d.Health * d.Production.StockLimit)), limit);
        output.WriteLine($"health {d.Health}, stock limit {d.Production.StockLimit}, scaled limit at 31: {limit}");
        Assert.All(recipe, g => Assert.Equal(limit, flame.Requests.CountRequested(g) + flame.InputStock.GetCount(g)));
    }

    [Fact]
    public void NoHitPointComesBackWhileACinematicRuns()
    {
        if (Open() is not { } world) return;
        var guard = Place(world, GuardHouse, GuardHouseCell);
        int rate = world.System<MilitarySystem>().Config.RegenerationRate;
        Assert.True(rate > 0);
        var sacrifices = world.System<SacrificeSystem>();
        Run(world, rate + 1);
        SetHitpoints(guard, guard.Definition.Health - 5);
        sacrifices.BeginCinematic();
        int start = world.Tick;
        Run(world, 3 * rate);
        // Hitpoints::Update: the timer restarts (lastRegenTick = now) but the point is not given while GameSystem+0xec is set
        Assert.Equal(guard.Definition.Health - 5, guard.Hitpoints);
        Assert.True(guard.LastRegenTick > start, $"last regeneration tick {guard.LastRegenTick} after {start}");
        sacrifices.EndCinematic();
        int last = guard.LastRegenTick, ended = world.Tick;
        // the next point once rate ticks passed since the timer's last restart (at once when that lies behind)
        Run(world, rate + 1, done: w => guard.Hitpoints != guard.Definition.Health - 5);
        Assert.Equal(guard.Definition.Health - 4, guard.Hitpoints);
        Assert.Equal(Math.Max(last + rate, ended + 1), world.Tick);
        Assert.Equal(world.Tick, guard.LastRegenTick);
    }

    [Fact]
    public void ContactsAndMessageListsSurviveASaveAndALoad()
    {
        if (Open() is not { } world) return;
        var players = world.System<PlayerTable>();
        players[0].SetReached(1, new MapPos(40, 41));
        players[1].SetReached(0, new MapPos(52, 56));
        players[1].SetSpotted(0);
        var host = MatchKit.Host(world);
        host.Step(3);

        // the presentation's list of player 0: a geologist's find, a read lost-territory message and a letter
        var store = new MessageStore();
        store.Post(new MessagePosted(0, "!Found Resource", 2, new MapPos(47, 60)) { Args = new[] { "IronOre" }, Refresh = true, RefreshDistance = 7 });
        store.Tick(42.5f);
        store.Post(new MessagePosted(0, "!Lost Territory.", 1, new MapPos(46, 60)) { Args = new[] { "" }, UnlessPending = true, MatchKeyOnly = true });
        store.MarkRead(store.Messages[1].Id);
        store.Post(new MessagePosted(0, "!letter", SavedMessage.LetterType, MapPos.None));
        var bytes = host.Save(new LocalMessageArchive(store, 0));
        var withoutLetter = store.Archive().Where(m => m.Type != SavedMessage.LetterType).ToList();

        var loaded = World.Load(MatchKit.Catalog(), MatchKit.Registry, SaveGame.Parse(bytes, MatchKit.Registry));
        var lp = loaded.System<PlayerTable>();
        Assert.True(lp[0].HasReached(1));
        Assert.Equal(new MapPos(40, 41), lp[0].ReachedAt(1));
        Assert.True(lp[1].HasReached(0));
        Assert.Equal(new MapPos(52, 56), lp[1].ReachedAt(0));
        Assert.True(lp[1].HasSpotted(0));
        Assert.Equal(players[0].HasSpotted(1), lp[0].HasSpotted(1));
        // Messages::Load: the list in order with its times, read flags, ids and arguments; the letter left out
        var events = loaded.TakeEvents().ToList();
        var restored = Assert.Single(events.OfType<MessagesLoaded>(), m => m.Player == 0);
        Assert.Equal(withoutLetter, restored.Messages);
        Assert.Equal(MessageStore.Lifetime - 42.5f, restored.Messages[0].TimeRemaining);
        Assert.True(restored.Messages[1].Read);
        Assert.Empty(Assert.Single(events.OfType<MessagesLoaded>(), m => m.Player == 1).Messages);
        int begin = events.FindIndex(e => e is LoadRebuildBegin), end = events.FindIndex(e => e is LoadRebuildEnd);
        Assert.InRange(events.IndexOf(restored), begin, end);
        // the presentation's store from it: a later find within 7 cells refreshes the loaded message, the ids go on
        var again = new MessageStore();
        again.Restore(restored.Messages);
        Assert.Same(again.Messages[0], again.Post(new MessagePosted(0, "!Found Resource", 2, new MapPos(50, 60))
            { Args = new[] { "IronOre" }, Refresh = true, RefreshDistance = 7 }));
        Assert.True(again.Post(new MessagePosted(0, "!new", 3, MapPos.None)).Id > withoutLetter.Max(m => m.Id));

        // the messages are no simulation state: the same world saved without a list hashes the same after a load, and a world
        // loaded without a presentation writes its loaded list again (byte for byte the save without the letter)
        var plain = World.Load(MatchKit.Catalog(), MatchKit.Registry, SaveGame.Parse(host.Save(), MatchKit.Registry));
        Assert.Equal(plain.ComputeStateHash(), loaded.ComputeStateHash());
        Assert.Equal(plain.ComputeStateHash(), loaded.ComputeStateHash());
        var loadedHost = MatchKit.Host(loaded);
        loadedHost.Flush();
        var resaved = loadedHost.Save();
        var expected = host.Save(new FixedArchive(withoutLetter));
        Assert.True(resaved.AsSpan().SequenceEqual(expected), "a loaded world's own save keeps the loaded list");
    }

    sealed class FixedArchive(IReadOnlyList<SavedMessage> player0) : IMessageArchive
    {
        public IReadOnlyList<SavedMessage>? MessagesOf(int player) => player == 0 ? player0 : null;
    }

    [Heavy]
    [Fact]
    public void TheSameSessionTwiceHashesTheSame()
    {
        List<uint>? first = null;
        for (int run = 0; run < 2; run++)
        {
            if (Open() is not { } world) return;
            var village = world.System<VillageSystem>();
            var wood = Place(world, Woodcutter, WoodcutterCell);
            Connect(world, WoodcutterCell);
            var guard = Place(world, GuardHouse, GuardHouseCell);
            Connect(world, GuardHouseCell);
            var sums = new List<uint>();
            int tick = 0;
            Run(world, 900, w =>
            {
                sums.Add(w.ComputeStateHash());
                tick++;
                // the territory given back (TerritoryUpdater::dtor), then a conquest (worker spawned, stocks moved)
                if (tick == 200) village.RemoveBuilding(guard, true);
                if (tick == 400) Assert.NotNull(village.ConquerBuilding(village.BuildingAt(WoodcutterCell)!, 1));
            });
            if (first is null) first = sums;
            else Assert.Equal(first, sums);
            output.WriteLine($"run {run}: last hash {sums[^1]:x8}, wood {wood.Id}");
        }
    }
}
