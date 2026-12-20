using Core.Game;
using Core.Game.Map;
using Core.Game.Net;
using Core.Game.Village;
using Sadk.Engine.Content;
using Sadk.Engine.Registry;
using Sadk.Engine.Simulation;
using GuildMod;
using Xunit.Abstractions;

namespace Sadk.Tests.Simulation;

/// <summary>
/// The village of the accessibility pass, round 2 (docs/remake/mods.md §14.4), as a mod writes it: the mod
/// <c>src/Mods/Guild</c>, loaded with core.game from its assembly, changes two production chains through the named
/// piece <c>village.production</c> (a pretzel bakery without flour bakes with corn; a sawmill's every third plank brings a
/// wood) and the order rules through <c>village.orders</c> (a guild workshop's settler is served first), its state in
/// <c>[Saved]</c> members. The mod uses only the marked surface. Skipped without a conversion.
/// </summary>
public sealed class GuildModTests(ITestOutputHelper output)
{
    const string MapName = "MP_2P_steinfjord";

    static SimulationCatalog Guild() => MatchKit.Catalog(new SimulationSource("guild", new[] { typeof(GuildLedger).Assembly }));

    internal static SimEvent[] Step(World world)
    {
        world.BeginTick();
        world.UpdateSystems();
        return world.TakeEvents();
    }

    // player 0 a Bavarian (a god when asked: a building is finished when placed), no computer players
    internal static World? Match(SimulationCatalog catalog, bool god)
    {
        if (!MatchKit.Available) return null;
        var map = MatchKit.Map(MapName);
        int bavarians = MatchKit.Registry.Get(BaseKinds.Tribe, "bavarians").Id;
        var setup = MatchKit.Setup(map, (i, s) => i == 0 ? s with { Tribe = bavarians } : s.Kind == SlotKind.Computer ? s with { Kind = SlotKind.RemoteHuman } : s);
        return MatchKit.Build(map, god ? setup with { GodPlayers = new[] { 0 } } : setup, catalog);
    }

    // the type placed by player 0 near its castle, at the first site within 4..9 cells that takes it (and not on a cell in avoid)
    // connect: a street from its flag to the castle's (another site when none can be built)
    internal static Building Place(World world, string key, ICollection<MapPos>? avoid = null, bool connect = false)
    {
        var village = world.System<VillageSystem>();
        var net = world.System<StreetNetSystem>();
        var castle = village.DepotBuildings.First(b => b.Owner == 0);
        var castleFlag = net.FlagById(castle.EntranceFlag)!;
        var type = world.Registry!.Building(key);
        foreach (var cell in Enumerable.Range(4, 6).SelectMany(d => HexGrid.Ring(castle.Cell, d)))
        {
            if (avoid?.Any(a => HexGrid.Distance(a, cell) < 4) == true || !type.CanPlaceAt(world, cell, 0)) continue;
            if (!world.Execute(new PlaceBuilding(type.Entry!.OriginalId!.Value, cell.X, cell.Y), 0).Accepted) continue;
            var b = village.BuildingAt(cell)!;
            if (!connect) return b;
            var flag = net.FlagById(b.EntranceFlag)!;
            Assert.True(world.Execute(new StartStreet(castleFlag.Cell.X, castleFlag.Cell.Y, false), 0).Accepted);
            world.Execute(new ExtendStreet(flag.Cell.X, flag.Cell.Y), 0);
            if (flag.FindLinkToFlag(castleFlag) is not null) return b;
            world.Execute(new CancelStreet(), 0);
            village.RemoveBuilding(b, false);
        }
        Assert.Fail($"no site for {key}");
        return null!;
    }

    static RegistryEntry Good(World world, string key) => world.Registry!.Get("good", key);

    /// <summary>
    /// The pretzel bakery holds salt and corn but no flour: the base game's rule cannot start it, the guild's cycle bakes with
    /// corn (the base rules over the recipe with corn for flour), counts the bake and keeps a little corn requested. The
    /// sawmill's every third plank brings a wood as its second product, counted per sawmill; both survive a save.
    /// </summary>
    [Fact]
    public void TheGuildBakesWithCornAndTheSawmillsOffcutsBecomeWood()
    {
        if (Match(Guild(), god: true) is not { } world) return;
        Assert.IsType<GuildWorkshops>(world.System<VillageSystem>().Production);
        var bakery = Place(world, Guilds.Bakery);
        var sawmill = Place(world, Guilds.Sawmill, new[] { bakery.Cell });
        Assert.True(bakery.Finished && sawmill.Finished);
        var (flour, corn, salt, wood, plank) = (Good(world, Guilds.Flour), Good(world, Guilds.Corn), Good(world, "saltBav"),
            Good(world, Guilds.Wood), Good(world, "plank"));
        foreach (var b in new[] { bakery, sawmill })
            if (b.WorkerCount == 0) Assert.NotNull(b.SpawnWorker());
        bakery.AddInput(salt, 3);
        bakery.AddInput(corn, 3);
        sawmill.AddInput(wood, 6);
        Assert.Equal(0, bakery.InputOf(flour));

        var delivered = new Dictionary<(long, string), int>();
        for (int t = 0; t < 6000 && (delivered.GetValueOrDefault((sawmill.Id.Value, "plank")) < 3 || delivered.GetValueOrDefault((bakery.Id.Value, "pretzel")) == 0); t++)
            foreach (var e in Step(world).OfType<ProductsDelivered>())
                foreach (var (good, amount) in e.Goods)
                    delivered[(e.Building.Value, good.Key)] = delivered.GetValueOrDefault((e.Building.Value, good.Key)) + amount;
        output.WriteLine($"by tick {world.Tick}: {string.Join(", ", delivered.Select(d => $"{d.Key.Item2}@{d.Key.Item1}={d.Value}"))}");

        var ledger = world.System<GuildLedger>();
        Assert.True(delivered.GetValueOrDefault((bakery.Id.Value, "pretzel")) > 0);
        Assert.True(ledger.CornBakes > 0);
        Assert.True(bakery.InputOf(corn) < 3 || bakery.Requests.CountRequested(corn) > 0);
        Assert.Equal(0, bakery.InputOf(flour));
        int planks = delivered.GetValueOrDefault((sawmill.Id.Value, "plank"));
        Assert.True(planks >= 3);
        Assert.Equal(planks / GuildLedger.OffcutEvery, delivered.GetValueOrDefault((sawmill.Id.Value, "wood")));
        // the planks since the last offcut are the sawmill's component, in the village's record of the save
        Assert.Equal(planks % GuildLedger.OffcutEvery, sawmill.Component<Planks>(PlanksType.Name)!.Count);
        Assert.Equal(ComponentOrigin.Attached, sawmill.Component(PlanksType.Name)!.Origin);

        var loaded = World.Load(Guild(), MatchKit.Registry, SaveGame.Parse(world.Save(world.CurrentClock), MatchKit.Registry));
        var again = loaded.System<GuildLedger>();
        Assert.Equal(ledger.CornBakes, again.CornBakes);
        Assert.Empty(loaded.BuildWarnings);
        Assert.Equal(sawmill.Component<Planks>(PlanksType.Name)!.Count, loaded.Components.Get<Planks>(sawmill.Id, PlanksType.Name)!.Count);
        Assert.Equal(world.Save(world.CurrentClock), loaded.Save(loaded.CurrentClock));
        Assert.Equal(world.ComputeStateHash(), loaded.ComputeStateHash());
    }

    /// <summary>
    /// Without the mod the same bakery waits for flour: the base game's cycle does not start on corn.
    /// </summary>
    [Fact]
    public void WithoutTheGuildABakeryWithoutFlourDoesNotStart()
    {
        if (Match(MatchKit.Catalog(), god: true) is not { } world) return;
        Assert.IsType<ProductionCycle>(world.System<VillageSystem>().Production);
        var bakery = Place(world, Guilds.Bakery);
        if (bakery.WorkerCount == 0) Assert.NotNull(bakery.SpawnWorker());
        bakery.AddInput(Good(world, "saltBav"), 3);
        bakery.AddInput(Good(world, Guilds.Corn), 3);
        Assert.False(world.System<VillageSystem>().CanStartProduction(bakery));
        for (int t = 0; t < 1500; t++)
            Assert.DoesNotContain(Step(world), e => e is ProductsDelivered d && d.Building == bakery.Id);
    }

    /// <summary>
    /// Two construction sites wait for a builder, a woodcutter's placed first and a sawmill's after it: the base game serves
    /// the older order first, the guild the workshop's (<c>village.orders</c>'s <c>Select</c> over the workshops' orders, the
    /// base choice among them), counted from the <see cref="SettlerOrderServed"/> event.
    /// </summary>
    [Fact]
    public void TheGuildsWorkshopGetsItsBuilderFirst()
    {
        if (!MatchKit.Available) return;
        Assert.Equal("woodCutterBav", FirstBuilt(MatchKit.Catalog(), out _));
        Assert.Equal(Guilds.Sawmill, FirstBuilt(Guild(), out var world));
        Assert.True(world!.System<GuildLedger>().WorkshopOrdersServed > 0);
    }

    // both sites wait while the castle holds no builder (their streets joined into one net meanwhile), then one comes back
    string FirstBuilt(SimulationCatalog catalog, out World? world)
    {
        world = Match(catalog, god: false)!;
        var castle = world.System<VillageSystem>().DepotBuildings.First(b => b.Owner == 0);
        var builder = world.System<PlayerTable>()[0].TribeDef!.Constructor!.Entry!;
        // the builder good and what makes one (its cost list), held back
        var held = new[] { builder }.Concat(((GoodDef)builder.Definition!).Costs.Select(c => c.Good!.Entry!))
            .Select(g => (Good: g, Units: castle.OutputOf(g))).Where(h => h.Units > 0).ToList();
        Assert.NotEmpty(held);
        foreach (var (good, units) in held) Assert.True(castle.TakeOutput(good, units));
        var woodcutter = Place(world, "woodCutterBav", connect: true);
        var sawmill = Place(world, Guilds.Sawmill, new[] { woodcutter.Cell }, connect: true);
        for (int t = 0; t < 50; t++)
            Assert.DoesNotContain(Step(world), e => e is SettlerOrderServed s && (s.Building == woodcutter.Id || s.Building == sawmill.Id));
        Assert.Equal(2, world.System<VillageSystem>().Orders.Count(o => o.Building == woodcutter || o.Building == sawmill));
        foreach (var (good, units) in held) castle.AddOutput(good, units);
        for (int t = 0; t < 100; t++)
            foreach (var e in Step(world).OfType<SettlerOrderServed>())
                if (e.Building == woodcutter.Id || e.Building == sawmill.Id)
                {
                    output.WriteLine($"tick {world.Tick}: {world.Building(e.Building)!.Type!.Key} served first");
                    return world.Building(e.Building)!.Type!.Key;
                }
        Assert.Fail("no builder served");
        return "";
    }
}
