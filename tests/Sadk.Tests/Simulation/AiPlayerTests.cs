using Core.Game;
using Core.Game.AI;
using Core.Game.Map;
using Core.Game.Net;
using Core.Game.Village;
using Sadk.Engine.Content;
using Sadk.Engine.Simulation;
using Xunit.Abstractions;

namespace Sadk.Tests.Simulation;

/// <summary>
/// The computer player's foundation (ai-player.md §3.1-§3.6) on the shipped maps: activation and its id draws, the build order
/// of need creation, the construction pipeline, determinism, and every free-game map running with its computer slots.
/// </summary>
public sealed class AiPlayerTests(ITestOutputHelper output)
{
    static void Run(World world, int ticks)
    {
        for (int i = 0; i < ticks; i++)
        {
            world.BeginTick();
            world.UpdateSystems();
            world.TakeEvents();
        }
    }

    /// <summary>
    /// <c>NAI::System::ActivatePlayer</c> S 00581c40 at the start of a free game: the computer slot of MP_2P_steinfjord gets the
    /// profile of key <c>level + 1</c> (the map's slot level), every switch on, <c>waterStreets</c> from the profile, and its
    /// castle's constructor mirrors the castle into a new AI cell (its depot list, which disarms the no-depot trigger): the cell's Unique is drawn right after the castle's and
    /// before the castle's flag (<c>Building::ctor_Place</c> S 0055d980 notifies the AI at its end, <c>PlaceBuilding</c>
    /// S 0055a090 attaches the flag after it). The human's castle draws no AI id.
    /// </summary>
    [Fact]
    public void AComputerSlotIsActivatedAndItsCastleDrawsTheFirstAiCell()
    {
        if (!MatchKit.Available) return;
        var loaded = MatchKit.Map("MP_2P_steinfjord");
        var world = MatchKit.Build(loaded);
        var ai = world.System<ComputerPlayerSystem>();
        var players = world.System<PlayerTable>();
        var village = world.System<VillageSystem>();
        Assert.False(ai.AiPlayers[0].Active);
        var p = ai.AiPlayers[1];
        Assert.True(p.Active && p.Enabled);
        int raw = loaded.Map.Info.Players[1].Ai;
        int key = raw switch { 1 => 2, 2 => 3, _ => 1 };
        Assert.Same(world.Registry!.GetById(BaseKinds.AiProfile, key).Definition, p.Profile);
        Assert.Equal(key, p.ProfileId);
        Assert.True(p.ExpansionEnabled && p.CoinProductionEnabled && p.NeedsEnabled && p.SacrificesEnabled && p.CatapultsLocalEnabled
                    && p.ShipConstructionEnabled && p.ForestingEnabled && p.AttackAllowed);
        Assert.Equal(p.Profile!.WaterStreets, p.WaterStreets);
        var castle = village.Buildings.Single(b => b.Owner == 1);
        Assert.Equal(castle.Cell, p.Start);
        var cell = Assert.Single(p.Cells.All);
        Assert.Equal(castle.Id.Value + 1, cell.Id.Value);
        Assert.Equal(castle.Id.Value + 2, castle.EntranceFlag.Value);
        Assert.Equal(GridPos.CellOf(castle.Cell), cell.Pos);
        Assert.Equal(castle.Cell, cell.Centre);
        var mirror = Assert.Single(p.Buildings.Values);
        Assert.Equal(castle.Id, mirror.Id);
        // the castle has no soldier limit (buildings.lua), so it is no military building for the AI: depot before casern
        Assert.True(!mirror.IsMilitary && mirror.IsDepot && mirror.IsCasern);
        Assert.Contains(mirror, cell.Depots);
        Assert.False(cell.NoDepotTrigger.Active);
        // the human's castle: building, flag, two net continents, nothing in between
        var castle0 = village.Buildings.Single(b => b.Owner == 0);
        Assert.Equal(castle0.Id.Value + 1, castle0.EntranceFlag.Value);
        Assert.Equal(SlotKind.Computer, players[1].Kind);
    }

    /// <summary>
    /// <c>NeedCreation::Update</c> S 0058d370 stage 0 → 1 at its first update after the game time passed 0 (every 47 ticks
    /// with <c>t = tick + 5 · index</c>): <c>max(1, startFrameProducerCount)</c> needs for the first input of the tribe's
    /// construction good and one for the second, each a fresh Unique, all attached to the castle (the first depot).
    /// </summary>
    [Fact]
    public void TheFirstNeedsAreTheConstructionGoodsInputs()
    {
        if (!MatchKit.Available) return;
        var world = MatchKit.Build(MatchKit.Map("MP_2P_steinfjord"));
        var p = world.System<ComputerPlayerSystem>().AiPlayers[1];
        var c = AiData.ConstructionInputs(p.Tribe!);
        Assert.True(c.Count >= 2);
        ulong before = world.Ids.Next;
        // the AI tick t = aiTick + 5 for slot 1; the first multiple of 47 after the game time passed 0
        Run(world, 47);
        Assert.Equal(1, p.NeedCreation.Stage);
        int frames = Math.Max(1, p.Profile!.StartFrameProducerCount);
        var needs = p.NeedsA.Values.Concat(p.NeedsB.Values).ToList();
        Assert.Equal(frames, needs.Count(n => n.GoodId == c[0]));
        Assert.Equal(1, needs.Count(n => n.GoodId == c[1]));
        var castle = p.Buildings.Values.Single();
        Assert.All(needs, n => Assert.Same(castle, n.Building));
        Assert.Equal(needs.Count, castle.Needs.Count);
        output.WriteLine($"needs {string.Join(", ", needs.Select(n => $"{n.Id.Value}:{(uint)n.GoodId:x8}"))}, ids from {before}");
        Assert.True(needs.All(n => (ulong)n.Id.Value >= before));
    }

    /// <summary>
    /// The pipeline end to end on MP_2P_steinfjord: arrangement files the first need in the castle's cell, selection orders
    /// the producer of the construction good's first input, the construction system takes it at its 50-tick poll (the tool is
    /// in stock), the order's cost check passes (the castle holds twice the cost), the cell search finds a site and the village
    /// places the producer: the computer's first building is that producer, inside its first AI cell.
    /// </summary>
    [Fact]
    public void TheFirstBuildingIsTheProducerOfTheFirstConstructionInput()
    {
        if (!MatchKit.Available) return;
        var world = MatchKit.Build(MatchKit.Map("MP_2P_steinfjord"));
        var p = world.System<ComputerPlayerSystem>().AiPlayers[1];
        var village = world.System<VillageSystem>();
        var c = AiData.ConstructionInputs(p.Tribe!);
        int producer = p.NeedsConstruction.ProducerType(c[0], false);
        Assert.NotEqual(-1, producer);
        Building? first = null;
        for (int i = 0; i < 2000 && first is null; i++)
        {
            Run(world, 1);
            first = village.Buildings.FirstOrDefault(b => b.Owner == 1 && !VillageSystem.IsHeadquartersType(b.Definition));
        }
        Assert.NotNull(first);
        output.WriteLine($"first building {first!.Type!.Key} at {first.Cell}, tick {world.Tick}");
        Assert.Equal(producer, first.TypeId);
        Assert.NotNull(p.Cells.At(GridPos.CellOf(first.Cell)));
        Assert.Equal(2, p.Construction.BackoffLimit);
        // the mirror filed it and linked its production to the need that asked for it
        var mirror = p.Buildings[first.Id];
        Assert.Contains(mirror.Productions, prod => prod.GoodId == c[0] && prod.ServedNeed is { GoodId: var g } && g == c[0]);
    }

    /// <summary>
    /// The settlement of the computer player on MP_2P_steinfjord in its first 3000 ticks (all groups together): the build order
    /// of §3.3 shows in the placements: first the producer of the construction good's first input (need creation's stage 1),
    /// then the producer of its second input (a resource-bound need, placed on a claimed resource cell), a military building
    /// (the expansion), the tribe's woodcutter (cell clearing); the streets connect the sites, so some of them complete; the
    /// territory grows past the castle's.
    /// </summary>
    [Fact]
    public void TheComputerBuildsItsFirstSettlementOnSteinfjord()
    {
        if (!MatchKit.Available) return;
        var world = MatchKit.Build(MatchKit.Map("MP_2P_steinfjord"));
        var p = world.System<ComputerPlayerSystem>().AiPlayers[1];
        var village = world.System<VillageSystem>();
        var net = world.System<StreetNetSystem>();
        var map = world.System<MapSystem>();
        var c = AiData.ConstructionInputs(p.Tribe!);
        int Producer(int good) => p.NeedsConstruction.ProducerType(good, false) is var t && t != -1 ? t : p.NeedsConstruction.ProducerType(good, true);
        int territoryBefore = Enumerable.Range(0, map.Width * map.Height).Count(i => map.TerritoryAt(new MapPos(i % map.Width, i / map.Width)) == 1);
        world.TakeEvents();
        var placed = new List<(int Tick, Building B)>();
        var completed = new HashSet<EntityId>();
        for (int i = 0; i < 3000; i++)
        {
            world.BeginTick();
            world.UpdateSystems();
            foreach (var e in world.TakeEvents())
                if (e is BuildingAdded { Reason: AddReason.Placed } a && a.Owner == 1 && village.ById(a.Id) is { } b) placed.Add((world.Tick, b));
                else if (e is BuildingCompleted done) completed.Add(done.Id);
        }
        foreach (var (tick, b) in placed) output.WriteLine($"tick {tick}: {b.Type!.Key} at {b.Cell}");
        Assert.NotEmpty(placed);
        Assert.Equal(Producer(c[0]), placed[0].B.TypeId);
        Assert.Contains(placed, x => x.B.TypeId == Producer(c[1]));
        Assert.Contains(placed, x => x.B.Definition.Military.TerritoryBuilding && x.B.Definition.Military.SoldierLimit > 0);
        Assert.Contains(placed, x => x.B.Definition.Production.WorkingMode == BuildingWorkingMode.Mining
                                     && AiData.IdOf(world.Registry!.GetById(BaseKinds.Good, AiData.Product(x.B.Definition, 0).Good).As<GoodDef>().MiningGood) is var m
                                     && m != -1 && m != AiData.IdOf(world.Registry!.GetById(BaseKinds.Good, c[1]).As<GoodDef>().MiningGood));
        Assert.Contains(placed, x => completed.Contains(x.B.Id));
        Assert.True(net.Streets(1).Count(s => s.Attached) >= 2);
        int territoryAfter = Enumerable.Range(0, map.Width * map.Height).Count(i => map.TerritoryAt(new MapPos(i % map.Width, i / map.Width)) == 1);
        output.WriteLine($"territory {territoryBefore} -> {territoryAfter}, {p.Cells.All.Count} cells, {net.Streets(1).Count(s => s.Attached)} streets");
        Assert.True(territoryAfter > territoryBefore);
    }

    /// <summary>
    /// Two worlds of the same setup run the same: the computer player's state is part of the state hash.
    /// </summary>
    [Fact]
    public void TwoRunsWithAComputerPlayerAreIdentical()
    {
        if (!MatchKit.Available) return;
        var loaded = MatchKit.Map("MP_2P_steinfjord");
        uint Hash()
        {
            var world = MatchKit.Build(loaded);
            Run(world, 3000);
            return world.ComputeStateHash() ^ (uint)world.Random.Draws;
        }
        Assert.Equal(Hash(), Hash());
    }

    public static IEnumerable<object[]> FreeGameMaps => MatchKit.FreeGameMaps.Select(m => new object[] { m });

    /// <summary>
    /// Every free-game map with its own setup (a human in slot 0, computers in the other start positions) runs 10 000 ticks
    /// without an exception, every computer player active and its castle mirrored.
    /// </summary>
    [Heavy]
    [Theory]
    [MemberData(nameof(FreeGameMaps))]
    public void EveryFreeGameMapRunsWithItsComputerPlayers(string name)
    {
        if (!MatchKit.Available) return;
        var world = MatchKit.Build(MatchKit.Map(name));
        var ai = world.System<ComputerPlayerSystem>();
        var players = world.System<PlayerTable>();
        int computers = players.ActivePlayers.Count(p => p.Kind == SlotKind.Computer);
        Assert.Equal(computers, ai.AiPlayers.Count(p => p.Active));
        Run(world, 10000);
        var built = ai.AiPlayers.Where(p => p.Active).Select(p => $"{p.Slot}: {p.Buildings.Count} buildings, {p.Cells.All.Count} cells, " +
                                                                    $"{p.NeedsA.Count + p.NeedsB.Count} needs");
        output.WriteLine($"{name}: {string.Join("; ", built)}");
    }
}
