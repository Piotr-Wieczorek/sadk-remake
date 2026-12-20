using Core.Game;
using Core.Game.Debug;
using Core.Game.Map;
using Core.Game.Military;
using Core.Game.Net;
using Core.Game.Village;
using Sadk.Engine.Content;
using Sadk.Engine.Simulation;
using Xunit.Abstractions;

namespace Sadk.Tests.Simulation;

/// <summary>
/// The remake's god mode (core.game's <see cref="GodModeSystem"/>) on MP_2P_steinfjord with the shipped data: a god's building is
/// complete in the tick it is placed, through the original's batch-editing branch (<c>Building::ctor_Place</c> S 0055d980: the
/// worker inside, a military building's first soldier at its door, the territory active); its depots stay full while the
/// transport takes from them; its garrisons fill from the headquarters; an upgrade completes in the next tick; a network setup has
/// no gods; the same session twice gives the same checksums; a save keeps the flags, and the setup's form carries them.
/// </summary>
public sealed class GodModeTests(ITestOutputHelper output)
{
    // player 0's (the scots') woodcutter and guard house of the scripted sessions of SaveLoadTests, at the same cells
    const int Woodcutter = 1519546275, GuardHouse = 317093379;
    static readonly MapPos WoodcutterCell = new(46, 60), GuardHouseCell = new(52, 56), CastleFlag = new(46, 55);

    static World? Open(bool god = true, bool network = false, IReadOnlyList<int>? gods = null)
    {
        if (!MatchKit.Available) return null;
        var map = MatchKit.Map("MP_2P_steinfjord");
        // the computer as a remote human: no computer player places buildings into the comparisons
        var setup = MatchKit.WithoutComputers(map) with { GodPlayers = gods ?? (god ? new[] { 0 } : Array.Empty<int>()), Network = network };
        var world = MatchKit.Build(map, setup);
        world.TakeEvents();
        return world;
    }

    static Building Place(World world, int type, MapPos cell)
    {
        var result = world.Execute(new PlaceBuilding(type, cell.X, cell.Y), 0);
        Assert.True(result.Accepted, result.ToString());
        return world.System<VillageSystem>().BuildingAt(cell)!;
    }

    // a land street from the building's flag to the castle's flag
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

    [Fact]
    public void AGodsBuildingIsCompleteInTheTickItIsPlaced()
    {
        if (Open() is not { } world) return;
        var wood = Place(world, Woodcutter, WoodcutterCell);
        var guard = Place(world, GuardHouse, GuardHouseCell);
        var events = world.TakeEvents();
        foreach (var b in new[] { wood, guard })
        {
            Assert.True(b.Finished, $"{b} is finished");
            Assert.Empty(b.NeedGoods);
            Assert.Contains(events, e => e is BuildingCompleted c && c.Id == b.Id);
            Assert.True(b.TerritoryActive);
        }
        // Workers::SpawnWorker: the worker inside; Soldiers::SpawnSoldier(0): one soldier of kind 0, level 0 at the door
        Assert.Equal(1, wood.WorkerCount);
        Assert.Contains(events, e => e is EntityAdded { Kind.Name: "settler", Type.Definition: GoodDef { SettlerType: SettlerType.Worker } } a && a.Cell == wood.Entrance);
        var soldier = Assert.Single(events.OfType<EntityAdded>(), e => e.Type?.Definition is GoodDef { SettlerType: SettlerType.Soldier });
        var military = world.System<MilitarySystem>();
        var tribe = world.System<PlayerTable>()[0].Tribe!;
        Assert.Equal((0, 0), (SoldierTable.FindSoldierKind(military.Config, tribe, soldier.Type!), SoldierTable.FindSoldierLevel(military.Config, tribe, soldier.Type!)));
        Assert.Equal(soldier.Id, Assert.Single(guard.Military.Garrison));
        // the territory of the guard house is the owner's at once
        Assert.Equal(0, world.System<MapSystem>().TerritoryAt(GuardHouseCell));

        // the same placements of a player that is no god are construction sites with their requests
        if (Open(god: false) is not { } plain) return;
        var site = Place(plain, Woodcutter, WoodcutterCell);
        Assert.True(site.UnderConstruction);
        Assert.NotEmpty(site.NeedGoods);
        Assert.Equal(0, site.WorkerCount);
    }

    [Fact]
    public void TheDepotsStayFullWhileTheTransportTakesFromThem()
    {
        if (Open() is not { } world) return;
        var village = world.System<VillageSystem>();
        var castle = village.Buildings.First(b => b.Owner == 0);
        var tribe = world.System<PlayerTable>()[0].TribeDef!;
        // the cheat's goods (Cheat_FillStoreWithGoods S 005eba50): the tribe's goods and jobs without the groups (types 2, 3)
        var goods = tribe.Goods.Concat(tribe.Jobs).Select(r => r.Entry!)
            .Where(e => e.Definition is GoodDef { Type: not (GoodType.WareGroup or GoodType.EitherGroup) } d
                        && (d.Type != GoodType.Settler || village.CanAcceptSettler(castle, e)))
            .Distinct().ToList();
        Assert.Contains(goods, g => g.Definition is GoodDef { SettlerType: SettlerType.Soldier });
        Assert.Contains(goods, g => g.Definition is GoodDef { Type: GoodType.Ware });
        // a workshop that consumes a ware, connected to the castle: its inputs come from the castle as for any player
        var type = tribe.Buildings.Select(r => r.Entry!).First(e => e.Definition is BuildingDef
            {
                Production: { WorkingMode: BuildingWorkingMode.Producing, WorkerLimit: > 0, Product.Good.Entry.Definition: GoodDef { Costs.Count: > 0 } },
                Size: 7 or 6,
            } d && world.System<MapSystem>().Query.CanPlaceBuildingTypeAt(d, WoodcutterCell, 0));
        var workshop = Place(world, type.OriginalId!.Value, WoodcutterCell);
        Connect(world, WoodcutterCell);
        int lowest = int.MaxValue;
        var events = Run(world, 1500, w =>
        {
            foreach (var g in goods) lowest = Math.Min(lowest, castle.OutputStock.GetCount(g));
        });
        int fromCastle = events.Count(e => e is EntityAdded { Kind.Name: "package" } p && p.Cell == castle.Cell);
        int cycles = events.Count(e => e is ProductionChanged { Running: false } p && p.Id == workshop.Id);
        output.WriteLine($"{type.Key}: {fromCastle} packages out of the castle, {cycles} production cycles, the lowest count {lowest} of {goods.Count} goods");
        Assert.True(fromCastle > 0);
        Assert.True(cycles > 0);
        Assert.True(lowest >= GodModeSystem.StockLevel - 10, $"lowest {lowest}");
        // every tick before the village the depots are back at the level
        world.BeginTick();
        world.System<PlayerTable>().Update();
        world.System<GodModeSystem>().Update();
        Assert.All(goods, g => Assert.True(castle.OutputStock.GetCount(g) >= GodModeSystem.StockLevel, g.Key));
    }

    /// <summary>
    /// The god mode's sight and stock are the cheat pieces of the mod set: a mod's <c>WhatCanEyeSee</c> is the god's reveal at the
    /// start, a mod's <c>ItsLikeAJackpot</c> names the goods its depots are topped up with, and a jackpot that is no goods cheat
    /// tops up nothing.
    /// </summary>
    [Fact]
    public void TheGodsSightAndStockAreTheCheatPieces()
    {
        if (!MatchKit.Available) return;
        var map = MatchKit.Map("MP_2P_steinfjord");
        var setup = MatchKit.WithoutComputers(map) with { GodPlayers = new[] { 0 } };
        World With(params Type[] types)
        {
            var world = MatchKit.Build(map, setup, MatchKit.Catalog(SimulationSource.Of("test", types)));
            world.TakeEvents();
            return world;
        }
        int Explored(World w)
        {
            var m = w.System<MapSystem>();
            return Enumerable.Range(0, m.Width * m.Height).Count(i => m.IsExplored(new MapPos(i % m.Width, i / m.Width), 0));
        }
        var plain = With();
        var near = With(typeof(SimTestTypes.NearSightCheat), typeof(SimTestTypes.OneWareJackpot));
        Assert.IsType<SimTestTypes.NearSightCheat>(Cheats.Of(near, CheatNames.Explore));
        Assert.True(Explored(near) < Explored(plain), $"{Explored(near)} explored with the mod's sight, {Explored(plain)} with core.game's");
        // one tick: core.game's god has every good of the list at the level, the mod's god only the mod's one ware
        Run(plain, 1);
        Run(near, 1);
        var village = near.System<VillageSystem>();
        var castle = village.Buildings.First(b => b.Owner == 0 && b.Finished && b.Definition.Depot);
        var plainCastle = plain.System<VillageSystem>().Buildings.First(b => b.Owner == 0 && b.Finished && b.Definition.Depot);
        var ware = Assert.Single(Cheats.Of(near, CheatNames.Jackpot) is IGoodsCheat g ? g.Goods(near, 0).ToList() : []).Entry;
        Assert.Equal(GodModeSystem.StockLevel, castle.OutputStock.GetCount(ware));
        var other = ((IGoodsCheat)Cheats.Of(plain, CheatNames.Jackpot)!).Goods(plain, 0).Select(x => x.Entry)
            .First(e => e != ware && e.Definition is GoodDef { Type: GoodType.Ware });
        Assert.Equal(GodModeSystem.StockLevel, plainCastle.OutputStock.GetCount(other));
        Assert.True(castle.OutputStock.GetCount(other) < GodModeSystem.StockLevel);
        // a jackpot that is no goods cheat: no top-up at all
        var none = With(typeof(SimTestTypes.NoJackpot));
        var noneCastle = none.System<VillageSystem>().Buildings.First(b => b.Owner == 0 && b.Finished && b.Definition.Depot);
        int before = noneCastle.OutputStock.TotalUnits;
        Run(none, 1);
        Assert.True(noneCastle.OutputStock.TotalUnits <= before);
    }

    [Fact]
    public void AGodsGarrisonFillsFromTheHeadquarters()
    {
        if (Open() is not { } world) return;
        var guard = Place(world, GuardHouse, GuardHouseCell);
        Connect(world, GuardHouseCell);
        var military = world.System<MilitarySystem>();
        int wanted = military.Garrisons.WantedGarrison(guard);
        int Present(World w) => guard.Military.Garrison.Count(id => military.SoldierById(id) is { } s && military.IsPresentInBuilding(s, true));
        var events = Run(world, 1500, done: w => Present(w) == wanted && guard.Military.Garrison.Count == wanted);
        output.WriteLine($"guard house: {Present(world)} of {wanted} present after tick {world.Tick}");
        Assert.True(wanted > 1);
        Assert.Equal(wanted, Present(world));
        // the headquarters serves its highest level first (SpawnSoldierForOrder S 00565020)
        var tribe = world.System<PlayerTable>()[0].Tribe!;
        Assert.Contains(events, e => e is EntityAdded { Type.Definition: GoodDef { SettlerType: SettlerType.Soldier } } a
                                     && SoldierTable.FindSoldierLevel(military.Config, tribe, a.Type!) > 0);
    }

    [Fact]
    public void AnUpgradeOfAGodCompletesInTheNextTick()
    {
        if (Open() is not { } world) return;
        // the cell of SaveLoadTests' upgrade session, where the tower fits
        var guard = Place(world, GuardHouse, new MapPos(51, 56));
        Run(world, 1);
        var village = world.System<VillageSystem>();
        Assert.Equal(0, village.UpgradeBlockReason(guard));
        var target = guard.Definition.Military.Upgrade!.Entry!;
        Assert.True(world.Execute(new StartUpgrade(guard.Id.Value), 0).Accepted);
        Assert.False(guard.Upgrade.Site.IsUnderConstruction);
        Run(world, 1);
        Assert.Same(target, guard.Type);
        Assert.False(guard.Upgrade.Active);
    }

    [Fact]
    public void ANetworkSetupHasNoGodsAndRefusesTheCommand()
    {
        if (Open(network: true) is not { } world) return;
        Assert.Contains(world.BuildWarnings, w => w.Contains("god players"));
        Assert.Empty(world.System<GodModeSystem>().Gods);
        var site = Place(world, Woodcutter, WoodcutterCell);
        Assert.True(site.UnderConstruction);
        Assert.Equal(new CommandResult(false, "debug-offline-only"), world.Execute(new DebugGodMode(0), 0));
    }

    [Fact]
    public void TheCommandSwitchesTheModeAndASaveKeepsIt()
    {
        if (Open(god: false) is not { } world) return;
        var gods = world.System<GodModeSystem>();
        Assert.Empty(gods.Gods);
        Assert.True(world.Execute(new DebugGodMode(0), 0).Accepted);
        Assert.Equal(CommandResult.Refused("player-inactive"), world.Execute(new DebugGodMode(5), 0));
        Assert.True(Place(world, Woodcutter, WoodcutterCell).Finished);
        Assert.True(world.Execute(new DebugGodMode(), 1).Accepted);       // −1: the sender
        Assert.True(world.Execute(new DebugGodMode(0, false), 0).Accepted);
        Assert.True(Place(world, GuardHouse, GuardHouseCell).UnderConstruction);
        // the tick driver from here (its fences count the ids taken from now on)
        var host = MatchKit.Host(world);
        host.Step(3);
        Assert.Equal(new[] { 1 }, gods.Gods);
        var bytes = host.Save();
        var loaded = World.Load(MatchKit.Catalog(), MatchKit.Registry, SaveGame.Parse(bytes, MatchKit.Registry));
        Assert.Equal(new[] { 1 }, loaded.System<GodModeSystem>().Gods);
        Assert.Empty(loaded.StartSetup.GodPlayers);
        var loadedHost = MatchKit.Host(loaded);
        loadedHost.Flush();
        Assert.True(loadedHost.Save().AsSpan().SequenceEqual(bytes), "saved again, the same bytes");

        // a setup's gods are in its saved form (version 4); a version 3 setup has none
        if (Open() is not { } god) return;
        var again = World.Load(MatchKit.Catalog(), MatchKit.Registry, SaveGame.Parse(MatchKit.Host(god).Save(), MatchKit.Registry));
        Assert.Equal(new[] { 0 }, again.StartSetup.GodPlayers);
        Assert.Equal(new[] { 0 }, again.System<GodModeSystem>().Gods);
    }

    [Heavy]
    [Fact]
    public void TheSameGodSessionTwiceGivesTheSameChecksums()
    {
        List<uint>? first = null;
        for (int run = 0; run < 2; run++)
        {
            if (Open() is not { } world) return;
            Place(world, Woodcutter, WoodcutterCell);
            Connect(world, WoodcutterCell);
            Place(world, GuardHouse, GuardHouseCell);
            Connect(world, GuardHouseCell);
            var sums = new List<uint>();
            Run(world, 600, w => sums.Add(w.ComputeStateHash()));
            if (first is null) first = sums;
            else Assert.Equal(first, sums);
        }
        // a session without gods hashes as before the mode existed: the system writes nothing then
        if (Open(god: false) is not { } plain) return;
        var w = new ChecksumWriter();
        plain.System<GodModeSystem>().WriteChecksum(w);
        Assert.Equal(new ChecksumWriter().Value, w.Value);
    }

    [Fact]
    public void TheSetupCarriesTheGodsInItsForm()
    {
        var setup = new MatchSetup { Slots = MatchSetup.DefaultSlots.Select((s, i) => i == 2 ? s with { Kind = SlotKind.LocalHuman } : s).ToArray() };
        Assert.Equal(new[] { 2 }, MatchSetups.GodPlayers("true", setup.Slots));
        Assert.Empty(MatchSetups.GodPlayers("false", setup.Slots));
        Assert.Empty(MatchSetups.GodPlayers(null, setup.Slots));
        Assert.Equal(new[] { 0, 3 }, MatchSetups.GodPlayers("3, 0,3", setup.Slots));
        Assert.Throws<FormatException>(() => MatchSetups.GodPlayers("8", setup.Slots));
        var god = setup with { GodPlayers = new[] { 0, 3 } };
        var w = new SimBinaryWriter();
        god.Write(w);
        var read = MatchSetup.Read(new SimBinaryReader(w.Written.ToArray()));
        Assert.Equal(god, read);
        Assert.NotEqual(setup, read);
        // the form of version 3 is version 4's without the gods
        var v3 = new SimBinaryWriter();
        setup.Write(v3);
        var bytes = v3.Written.ToArray()[..^1];
        Assert.Equal(setup, MatchSetup.Read(new SimBinaryReader(bytes), 3));
    }
}
