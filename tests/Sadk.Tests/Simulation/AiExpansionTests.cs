using Core.Game.AI;
using Core.Game.AI.Expansion;
using Core.Game.Entities;
using Core.Game.Logic;
using Core.Game.Map;
using Core.Game.Net;
using Core.Game.Village;
using Sadk.Engine.Content;
using Sadk.Engine.Simulation;
using Xunit.Abstractions;

namespace Sadk.Tests.Simulation;

/// <summary>
/// The computer player's expansion group (ai-player.md §2.2, §3.2, §3.4, §3.8, §3.11) on MP_2P_steinfjord: the shared resource
/// maps against a recomputation from the map's grids and deposits, the military map and the (+1, +1) weight of the threat sums,
/// a computer player that expands with military buildings and places its resource-bound needs in claimed resource cells, and two
/// identical worlds staying identical.
/// </summary>
public sealed class AiExpansionTests(ITestOutputHelper output)
{
    static void Run(World world, int ticks, Func<bool>? until = null)
    {
        for (int i = 0; i < ticks; i++)
        {
            world.BeginTick();
            world.UpdateSystems();
            world.TakeEvents();
            if (until?.Invoke() == true) return;
        }
    }

    /// <summary>
    /// <c>NAI::ResourceMap::UpdateCell</c> S 00587e90 recomputed by hand for every 4 x 4 cell (a deposit gives kind 2 with its
    /// chain's stage count, else the map table kind 1 with 1000 as 7 and the buildable-ground good skipped, merged by id, kind and
    /// continent); the sizes of <c>ResizeForMap</c> S 00588aa0 / S 00589220; every low-res cell the merge of its 16 cells.
    /// </summary>
    [Fact]
    public void TheResourceMapsSummariseTheMapsResources()
    {
        if (!MatchKit.Available) return;
        var loaded = MatchKit.Map("MP_2P_steinfjord");
        var world = MatchKit.Build(loaded, MatchKit.WithoutComputers(loaded));
        var ai = world.System<ComputerPlayerSystem>();
        var map = world.System<MapSystem>();
        var res = world.System<ResourceSystem>();
        var rm = ai.ResourceMap;
        Assert.True(rm.Initialized);
        Assert.Equal((map.Width + 3) / 4, rm.Width);
        Assert.Equal((map.Height + 3) / 4, rm.Height);
        Assert.Equal(Math.Max(1, rm.Width * rm.Height / 600), rm.CellsPerStep);
        int kind1 = 0, kind2 = 0;
        for (int x = 0; x < rm.Width; x++)
            for (int y = 0; y < rm.Height; y++)
            {
                var expected = new List<ResourceMapElement>();
                void Add(ResourceMapElement e)
                {
                    int i = expected.FindIndex(o => o.ResourceId == e.ResourceId && o.SourceKind == e.SourceKind && o.AreaId == e.AreaId);
                    if (i >= 0) expected[i] = expected[i] with { Amount = expected[i].Amount + e.Amount };
                    else expected.Add(e);
                }
                for (int cx = 4 * x; cx < 4 * x + 4; cx++)
                    for (int cy = 4 * y; cy < 4 * y + 4; cy++)
                    {
                        var c = new MapPos(cx, cy);
                        if (!map.InMap(c)) continue;
                        if (res.DepositAt(c) is { } d)
                        {
                            int stages = 1;
                            for (var next = d.Definition?.NextDeposit; next is { IsResolved: true }; next = ((DepositDef)next.Entry!.Definition).NextDeposit) stages++;
                            Add(new ResourceMapElement(AiData.IdOf(d.Definition?.Good), 2, stages, map.ContinentAt(c)));
                            kind2++;
                            continue;
                        }
                        var r = map.ResourceAt(c);
                        if (r.Type == -1) continue;
                        if (ai.Data.Good(r.Type) is { } g && GoodRulesDef.Of(g) is { FoundOnBuildableGround: true }) continue;
                        Add(new ResourceMapElement(r.Type, 1, r.Amount == 1000 ? 7 : r.Amount, map.ContinentAt(c)));
                        kind1++;
                    }
                Assert.Equal(expected, rm.At(new GridPos(x, y)).Items);
            }
        output.WriteLine($"resource map {rm.Width} x {rm.Height}, {rm.CellsPerStep} per step; {kind2} deposit cells, {kind1} table cells");
        Assert.True(kind1 > 0 && kind2 > 0);

        // CellSystem::GetResourceAmountForCell S 0058a990: the deposits (kind 2) of a good in the 16 x 16 block of each castle on the
        // castle's continent, each counted by its chain's stages, by hand from the deposit layer
        foreach (var castle in world.System<VillageSystem>().Buildings.Where(b => b.Definition.Depot))
        {
            var block = GridPos.CellOf(castle.Cell);
            int continent = map.ContinentAt(castle.Cell);
            var byGood = new Dictionary<int, int>();
            for (int cx = block.X * 16; cx < block.X * 16 + 16; cx++)
                for (int cy = block.Y * 16; cy < block.Y * 16 + 16; cy++)
                {
                    var c = new MapPos(cx, cy);
                    if (!map.InMap(c) || map.ContinentAt(c) != continent || res.DepositAt(c) is not { } d) continue;
                    int stages = 1;
                    for (var next = d.Definition?.NextDeposit; next is { IsResolved: true }; next = ((DepositDef)next.Entry!.Definition).NextDeposit) stages++;
                    int good = AiData.IdOf(d.Definition?.Good);
                    byGood[good] = byGood.GetValueOrDefault(good) + stages;
                }
            foreach (var (good, amount) in byGood)
                Assert.Equal(amount, ai.LowResResourceMap.At(block).GetAmount(ai, good, continent, 2));
            output.WriteLine($"player {castle.Owner}'s castle block {block}: {string.Join(", ", byGood.Select(kv => $"{(uint)kv.Key:x8} {kv.Value}"))}");
            Assert.NotEmpty(byGood);
        }

        var low = ai.LowResResourceMap;
        Assert.Equal((rm.Width + 3) / 4, low.Width);
        Assert.Equal((rm.Height + 3) / 4, low.Height);
        for (int x = 0; x < low.Width; x++)
            for (int y = 0; y < low.Height; y++)
            {
                var sums = new Dictionary<(int, int, int), int>();
                for (int rx = 4 * x; rx < 4 * x + 4; rx++)
                    for (int ry = 4 * y; ry < 4 * y + 4; ry++)
                    {
                        var p = new GridPos(rx, ry);
                        if (!rm.IsValid(p)) continue;
                        foreach (var e in rm.At(p).Items)
                            sums[(e.ResourceId, e.SourceKind, e.AreaId)] = sums.GetValueOrDefault((e.ResourceId, e.SourceKind, e.AreaId)) + e.Amount;
                    }
                var got = low.At(new GridPos(x, y)).Items;
                Assert.Equal(sums.Count, got.Count);
                foreach (var e in got) Assert.Equal(sums[(e.ResourceId, e.SourceKind, e.AreaId)], e.Amount);
            }
    }

    /// <summary>
    /// <c>MilitaryMap::UpdateCell</c> S 00586790 after one full sweep: the block of each castle holds its <c>aiScore</c> and its
    /// threat (<c>garrison · (aiThreat / soldierLimit)</c> for a garrisoned territory building that is no depot, else
    /// <c>aiThreat</c>); the own 3 x 3 sum S 00584d80 weighs the castle's cell 0.5 at the castle's cell and 1.0 one cell up and
    /// left (the (+1, +1) quirk).
    /// </summary>
    [Fact]
    public void TheMilitaryMapWeighsTheCastles()
    {
        if (!MatchKit.Available) return;
        var loaded = MatchKit.Map("MP_2P_steinfjord");
        var world = MatchKit.Build(loaded, MatchKit.WithoutComputers(loaded));
        var ai = world.System<ComputerPlayerSystem>();
        var village = world.System<VillageSystem>();
        var mm = ai.MilitaryMaps[0];
        Assert.True(mm.Initialized);
        int cells = mm.Width * mm.Height;
        Run(world, cells);
        Assert.Equal(new GridPos(0, 0), mm.Cursor);
        foreach (var castle in village.Buildings.Where(b => b.Definition.Depot && b.Definition.Military.TerritoryBuilding))
        {
            var map = ai.MilitaryMaps[castle.Owner];
            var p = GridPos.LowResOf(castle.Cell);
            var d = castle.Definition;
            int threat = d.Ai.Threat;
            var e = map.At(p);
            output.WriteLine($"player {castle.Owner} castle at {castle.Cell}: low-res {p}, score {e.Score}, threat {e.Threat}, unfinished {e.ThreatUnfinished}");
            int score = 0, expectedThreat = 0;
            for (int x = p.X * 8; x < p.X * 8 + 8; x++)
                for (int y = p.Y * 8; y < p.Y * 8 + 8; y++)
                    if (village.BuildingAt(new MapPos(x, y)) is { } b && b.Owner == castle.Owner)
                    {
                        score += b.Definition.Ai.Score;
                        var bd = b.Definition;
                        expectedThreat += bd.Military.TerritoryBuilding && !bd.Depot && bd.Military.SoldierLimit != 0
                            ? b.Military.Garrison.Count * (bd.Ai.Threat / bd.Military.SoldierLimit) : bd.Ai.Threat;
                    }
            Assert.Equal(score, e.Score);
            Assert.Equal(expectedThreat, e.Threat);
            Assert.Equal(threat, e.Threat);
            Assert.Equal(150, e.Score); // bp_setAiScore(castle, 150)
            Assert.Equal(50, e.Threat); // bp_setAiThreat(castle, 50)
            var player = ai.AiPlayers[castle.Owner];
            Assert.Equal(e.Threat * 0.5f, player.Military.SumOwnGridValue3x3(0, p));
            Assert.Equal(e.Threat * 1.0f, player.Military.SumOwnGridValue3x3(0, new GridPos(p.X - 1, p.Y - 1)));
            Assert.Equal(e.Threat * 0.5f, player.Military.SumOwnGridValue3x3(0, new GridPos(p.X + 1, p.Y + 1)));
        }
    }

    /// <summary>
    /// The computer player of MP_2P_steinfjord (slot 1, the map's own setup): within 3000 ticks it orders and places two military
    /// buildings through MilitaryBuildingCreation (owner id 3), and every resource-bound need it placed holds a claim on a
    /// resource cell of its mining good inside its cell. (The sites are finished only once the street group connects them.)
    /// </summary>
    [Fact]
    public void AComputerPlayerExpandsWithMilitaryBuildings()
    {
        if (!MatchKit.Available) return;
        var loaded = MatchKit.Map("MP_2P_steinfjord");
        var world = MatchKit.Build(loaded);
        var ai = world.System<ComputerPlayerSystem>();
        var village = world.System<VillageSystem>();
        var map = world.System<MapSystem>();
        var computer = ai.AiPlayers.First(p => p.Active);
        int slot = computer.Slot;
        int startTerritory = Enumerable.Range(0, map.Width * map.Height).Count(i => map.TerritoryAt(new MapPos(i % map.Width, i / map.Width)) == slot);
        bool Military(Building b) => b.Owner == slot && b.Definition.Military.TerritoryBuilding && !b.Definition.Depot && b.Definition.Military.SoldierLimit > 0;
        int firstOrder = -1, firstPlaced = -1;
        Run(world, 3000, () =>
        {
            if (firstOrder < 0 && computer.Military.MilitaryCreation.Order.IsValid) firstOrder = world.Tick;
            if (firstPlaced < 0 && village.Buildings.Any(Military)) firstPlaced = world.Tick;
            return village.Buildings.Count(Military) >= 2;
        });
        int territory = Enumerable.Range(0, map.Width * map.Height).Count(i => map.TerritoryAt(new MapPos(i % map.Width, i / map.Width)) == slot);
        var military = village.Buildings.Where(Military).ToList();
        output.WriteLine($"tick {world.Tick}: first military order at {firstOrder}, first military building at {firstPlaced}; " +
                         $"{military.Count} military buildings ({military.Count(b => b.Finished)} finished); territory {startTerritory} -> {territory}; " +
                         $"cells {computer.Cells.All.Count}; expansion source {computer.Expansion.Source}, current kind {computer.Expansion.Current.Kind}");
        foreach (var b in military) output.WriteLine($"  {b.Definition.Name} at {b.Cell}, finished {b.Finished}");
        Assert.True(firstOrder >= 0, "MilitaryBuildingCreation never ordered");
        Assert.True(firstPlaced >= 0, "no military building was placed");
        Assert.True(military.Count >= 2, "fewer than two military buildings were placed");

        var claimed = 0;
        foreach (var n in computer.NeedsA.Values.Where(n => n.IsResourceBound && n.Cell is not null && n.ResourcePos.IsValid))
        {
            Assert.Equal(n.Id, computer.ResourceAdds.ClaimAt(n.ResourcePos));
            Assert.Equal(n.Cell!.Pos, new GridPos(n.ResourcePos.X / 4, n.ResourcePos.Y / 4));
            Assert.True(ai.ResourceMap.At(n.ResourcePos).GetTotalAmount(computer.MiningGoodOf(n)) > 0);
            claimed++;
        }
        output.WriteLine($"{claimed} placed resource-bound needs hold their claims; queued with the resource system: {computer.ResourceAi.Queue.Count}");
        Assert.True(claimed > 0, "no resource-bound need was placed in a claimed resource cell");
    }

    /// <summary>
    /// The first military building the computer player places, connected to its castle by a street (standing in for the street
    /// group), is finished and garrisoned: the territory grows, the AI's cell validator adds cells on the new land, and the
    /// military map of the new building's block counts its <c>aiScore</c>.
    /// </summary>
    [Fact]
    public void TheFirstMilitaryBuildingGrowsTheTerritory()
    {
        if (!MatchKit.Available) return;
        var loaded = MatchKit.Map("MP_2P_steinfjord");
        var world = MatchKit.Build(loaded);
        var ai = world.System<ComputerPlayerSystem>();
        var village = world.System<VillageSystem>();
        var net = world.System<StreetNetSystem>();
        var map = world.System<MapSystem>();
        var computer = ai.AiPlayers.First(p => p.Active);
        int slot = computer.Slot;
        int Territory() => Enumerable.Range(0, map.Width * map.Height).Count(i => map.TerritoryAt(new MapPos(i % map.Width, i / map.Width)) == slot);
        int startTerritory = Territory(), startCells = computer.Cells.All.Count;
        Building? guard = null;
        Run(world, 3000, () => (guard = village.Buildings.FirstOrDefault(b => b.Owner == slot && b.Definition.Military.TerritoryBuilding
                                                                             && !b.Definition.Depot && b.Definition.Military.SoldierLimit > 0)) is not null);
        Assert.NotNull(guard);
        var castle = village.Buildings.First(b => b.Owner == slot && b.Definition.Depot);
        var from = net.FlagById(guard!.EntranceFlag)!;
        var to = net.FlagById(castle.EntranceFlag)!;
        Assert.True(world.Execute(new StartStreet(from.Cell.X, from.Cell.Y, false), slot).Accepted);
        Assert.True(world.Execute(new ExtendStreet(to.Cell.X, to.Cell.Y), slot).Accepted);
        Run(world, 12000, () => guard.TerritoryActive && computer.Cells.All.Count > startCells);
        int territory = Territory();
        output.WriteLine($"{guard.Definition.Name} at {guard.Cell}: finished {guard.Finished}, territory active {guard.TerritoryActive} at tick {world.Tick}; " +
                         $"territory {startTerritory} -> {territory}; cells {startCells} -> {computer.Cells.All.Count}");
        Assert.True(guard.Finished && guard.TerritoryActive);
        Assert.True(territory > startTerritory);
        Assert.True(computer.Cells.All.Count > startCells);
    }

    /// <summary>
    /// Two worlds of the same setup with a computer player stay identical, the AI's state (resource maps, military maps, the
    /// player's modules) included in the state hash.
    /// </summary>
    [Heavy]
    [Fact]
    public void TwoIdenticalWorldsStayIdentical()
    {
        if (!MatchKit.Available) return;
        var loaded = MatchKit.Map("MP_2P_steinfjord");
        var a = MatchKit.Build(loaded);
        var b = MatchKit.Build(loaded);
        for (int step = 0; step < 6; step++)
        {
            Run(a, 1000);
            Run(b, 1000);
            Assert.Equal(a.ComputeStateHash(), b.ComputeStateHash());
        }
        var ai = a.System<ComputerPlayerSystem>();
        output.WriteLine($"tick {a.Tick}: state hash {a.ComputeStateHash():x8}; computer cells {ai.AiPlayers.First(p => p.Active).Cells.All.Count}");
    }
}
