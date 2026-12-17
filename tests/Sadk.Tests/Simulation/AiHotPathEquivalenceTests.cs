using Core.Game;
using Core.Game.AI;
using Core.Game.AI.Construction;
using Core.Game.AI.Expansion;
using Core.Game.AI.Streets;
using Core.Game.Map;
using Core.Game.Map.Kernels;
using Core.Game.Net;
using Core.Game.Net.Kernels;
using Core.Game.Village;
using Sadk.Engine.Content;
using Sadk.Engine.Registry;
using Sadk.Engine.Simulation;
using Xunit.Abstractions;

namespace Sadk.Tests.Simulation;

/// <summary>
/// The computer players' hot paths against the code they replace (docs/remake/sim-boundary.md is not touched; code review R2,
/// lane B): each test runs a copy of the former function beside today's over random inputs on six computer players of
/// MP_6P_ship_ahoi after 5,000 ticks, and asks for the same answer bit for bit: the street step cost and its latch
/// (<see cref="AiStreetPlan.GetStepCost"/>), the threat sums (<see cref="Core.Game.AI.Military.AiMilitarySystem.EnemyMinusAllied(int, GridPos)"/>),
/// <see cref="MilitaryBuildingCreation.FindBuildPosition(MapPos, out float)"/>, the need placement's distance terms
/// (<see cref="Core.Game.AI.Needs.NeedsArrangement.CollectHolders"/>), the expansion scan
/// (<see cref="AiResourceSystem.BestExpansionCell"/>), the site score's helpers and the tribe tables
/// (<see cref="AiTribeData"/>, <see cref="ComputerPlayerSystem.ProducerOf"/>); plus the allocation-free kernels.
/// </summary>
[Heavy]
public sealed class AiHotPathEquivalenceTests(AiHotPathEquivalenceTests.Match match, ITestOutputHelper output)
    : IClassFixture<AiHotPathEquivalenceTests.Match>
{
    /// <summary>
    /// Six computer players on MP_6P_ship_ahoi after 5,000 ticks, built once for the class.
    /// </summary>
    public sealed class Match
    {
        public Match()
        {
            if (!MatchKit.Available) return;
            var map = MatchKit.Map("MP_6P_ship_ahoi");
            var setup = MatchKit.Setup(map, (_, s) => s.Kind == SlotKind.LocalHuman ? s with { Kind = SlotKind.Computer } : s);
            World = MatchKit.Build(map, setup);
            for (int i = 0; i < 5000; i++)
            {
                World.BeginTick();
                World.UpdateSystems();
                World.TakeEvents();
            }
        }

        public World? World { get; }

        public ComputerPlayerSystem Ai => World!.System<ComputerPlayerSystem>();

        public IEnumerable<AiPlayer> Computers => Ai.AiPlayers.Where(p => p.Active);
    }

    static bool Same(float a, float b) => BitConverter.SingleToInt32Bits(a) == BitConverter.SingleToInt32Bits(b);

    // ── streets ───────────────────────────────────────────────────────────────────────────────────────────────────────

    /// <summary>
    /// The former shared analyzer's step cost (S 005898a0, S 005894a0, S 005896d0) with its excluded list.
    /// </summary>
    sealed class FormerStepCost(MapSystem map, StreetNetSystem net)
    {
        readonly FreeWalkStepCost walk = new(map.Grid, map.Grid);
        public Flag? Flag;
        public bool LatchEnabled;
        public EntityId TargetStreet = EntityId.None;
        public bool Water;
        public readonly List<MapPos> Excluded = new();

        public int GetStepCost(AStarQuery query, GridCell a, GridCell b, int arg)
        {
            var from = MapGrid.Of(query.From);
            var to = MapGrid.Of(query.To);
            var cell = MapGrid.Of(b);
            if (HexGrid.Distance(from, to) * 4 < HexGrid.Distance(cell, to)) return -1;
            bool isStart = b == query.From;
            if (!isStart && Excluded.Contains(cell)) return -1;
            if (Water && map.HasBits(cell, GridBits.Water)) return WaterStepCost(cell, isStart, arg);
            if (Flag is not { } flag) return -1;
            if (!map.Query.IsOwnedCellFree(cell, flag.Owner, false)) return -1;
            bool street = map.HasBits(cell, GridBits.Street);
            var onCell = map.ObjectAt(cell, CellLayer.Street);
            if (LatchEnabled && street && onCell.IsValid && !TargetStreet.IsValid)
                if (net.FindStreet(onCell) is { } s && (s.StartFlag == flag.Id || s.EndFlag == flag.Id)) TargetStreet = onCell;
            if (street && !(TargetStreet.IsValid && onCell.IsValid && TargetStreet == onCell) && !isStart) return -1;
            if (map.ObjectAt(cell, CellLayer.Flag).IsValid && !isStart) return -1;
            int cost = walk.GetStepCost(query, a, b, arg);
            if (cost != -1) cost += walk.GetStepCost(query, b, a, arg);
            return cost;
        }

        int WaterStepCost(MapPos cell, bool isStart, int arg)
        {
            if (Flag is not { } flag) return -1;
            int player = flag.Owner;
            var probe = HexGrid.Step(cell, 4);
            for (int dir = 0; dir < 6; dir++)
            {
                if (map.InMap(probe) && !map.HasBits(probe, GridBits.Water)
                    && (map.ObjectAt(probe, CellLayer.Flag).IsValid || map.Query.CanPlaceFlagAt(probe, player, false)))
                {
                    uint bits = map.GridStateAt(cell);
                    if ((bits & GridBits.Street) != 0) return -1;
                    if ((!map.ObjectAt(cell, CellLayer.Flag).IsValid || isStart) && (bits & GridBits.Border) == 0
                        && ((bits & GridBits.LogicObject) == 0 || arg != 0) && (bits & GridBits.ShipTile) == 0 && map.TerritoryAt(cell) == player)
                    {
                        if ((bits & GridBits.Shore) != 0) return 8;
                        return StreetRules.IsShallowWaterCell(map, cell, net.MaxWaterStreetDepth) ? 5 : -1;
                    }
                    return -1;
                }
                probe = HexGrid.Step(probe, dir);
            }
            return -1;
        }
    }

    [Fact]
    public void TheStreetStepCostAndItsLatchAreTheFormerAnalyzersOverRandomQueries()
    {
        if (match.World is not { } world) return;
        var map = world.System<MapSystem>();
        var net = world.System<StreetNetSystem>();
        var random = new Random(17);
        int asked = 0, latched = 0, excludedHits = 0;
        foreach (var computer in match.Computers)
        {
            var flags = net.FlagsOf(computer.GamePlayer.Index);
            if (flags.Count == 0) continue;
            for (int round = 0; round < 60; round++)
            {
                var flag = flags[random.Next(flags.Count)];
                var to = flags[random.Next(flags.Count)].Cell;
                var from = Near(to, random.Next(1, 9), random);
                if (!map.InMap(from)) continue;
                var query = new AStarQuery(MapGrid.Of(from), MapGrid.Of(to));
                var former = new FormerStepCost(map, net) { Flag = flag, LatchEnabled = random.Next(2) == 0, Water = random.Next(4) == 0 };
                var plan = new AiStreetPlan(match.Ai, flag) { Water = former.Water };
                if (former.LatchEnabled) plan.SetLatchEnabled(true);
                int excludedCount = random.Next(4) == 0 ? 0 : random.Next(1, 30);
                for (int i = 0; i < excludedCount; i++) former.Excluded.Add(i == 0 && random.Next(3) == 0 ? from : Near(to, random.Next(0, 6), random));
                plan.SetExcludedCells(former.Excluded);
                for (int step = 0; step < 300; step++)
                {
                    var a = Near(to, random.Next(0, 10), random);
                    var b = HexGrid.Step(a, random.Next(6));
                    if (random.Next(20) == 0) b = from;
                    if (!map.InMap(a) || !map.InMap(b)) continue;
                    int arg = random.Next(8) == 0 ? 1 : 0;
                    int expected = former.GetStepCost(query, MapGrid.Of(a), MapGrid.Of(b), arg);
                    int actual = plan.GetStepCost(query, MapGrid.Of(a), MapGrid.Of(b), arg);
                    Assert.True(expected == actual, $"step cost {a} → {b} for {from} → {to}: {expected} before, {actual} now");
                    Assert.Equal(former.TargetStreet, plan.TargetStreet);
                    if (former.Excluded.Contains(b) && b != from) excludedHits++;
                    asked++;
                }
                if (former.TargetStreet.IsValid) latched++;
            }
        }
        output.WriteLine($"{asked} asks, {latched} latched plans, {excludedHits} excluded cells asked");
        Assert.True(asked > 10000 && latched > 0 && excludedHits > 0, $"{asked} asks, {latched} latched, {excludedHits} excluded");
    }

    static MapPos Near(MapPos c, int radius, Random random)
    {
        for (int i = 0; i < radius; i++) c = HexGrid.Step(c, random.Next(6));
        return c;
    }

    // ── threat sums, the build position, the expansion scan ───────────────────────────────────────────────────────────

    static float FormerSum(AiPlayer player, int k, GridPos p, bool enemies)
    {
        float sum = 0f;
        var players = player.System.Players;
        var maps = player.System.MilitaryMaps;
        for (int dx = -1; dx < 2; dx++)
            for (int dy = -1; dy < 2; dy++)
            {
                float weight = dx == 1 && dy == 1 ? 1.0f : 0.5f;
                var c = new GridPos(p.X + dx, p.Y + dy);
                for (int i = 0; i < PlayerTable.SlotCount && i < maps.Count; i++)
                {
                    if (!players[i].Active || !maps[i].Contains(c)) continue;
                    if (player.IsEnemy(i) != enemies) continue;
                    sum = maps[i].At(c).Value(k) * weight + sum;
                }
            }
        return sum;
    }

    [Fact]
    public void TheThreatSumsAreTheFormerTwoWalksBitForBit()
    {
        if (match.World is null) return;
        int cells = 0;
        foreach (var computer in match.Computers)
        {
            var own = computer.System.MilitaryMaps[computer.GamePlayer.Index];
            for (int x = -1; x <= own.Width; x++)
                for (int y = -1; y <= own.Height; y++)
                    for (int k = 0; k < 5; k++)
                    {
                        var p = new GridPos(x, y);
                        float enemy = FormerSum(computer, k, p, true), allied = FormerSum(computer, k, p, false);
                        Assert.True(Same(enemy, computer.Military.SumGridValue3x3(k, p, true)), $"enemy sum at {p}, k {k}");
                        Assert.True(Same(allied, computer.Military.SumGridValue3x3(k, p, false)), $"allied sum at {p}, k {k}");
                        Assert.True(Same(enemy - allied, computer.Military.EnemyMinusAllied(k, p)), $"enemy minus allied at {p}, k {k}");
                        cells++;
                    }
        }
        Assert.True(cells > 1000);
    }

    // the former FindBuildPosition (S 0059a7d0, S 005a8bf0, S 005a8cc0): Best and BestScore
    static (MapPos Best, float Score) FormerBuildPosition(AiPlayer player, MapPos target)
    {
        var map = player.Map;
        int w = (map.Width + 7) / 8, h = (map.Height + 7) / 8;
        var visited = new bool[w * h];
        var best = MapPos.None;
        float bestScore = 0f;
        var own = player.System.MilitaryMaps[player.GamePlayer.Index];
        bool CanExpand(GridPos from, GridPos to)
        {
            if (from == to) return true;
            var full = new MapPos(to.X * 8, to.Y * 8);
            if (!map.InMap(full) || !map.InMap(player.Start)) return false;
            if (map.ContinentAt(player.Start) != map.ContinentAt(full)) return false;
            return own.Contains(to);
        }
        void Score(GridPos cell)
        {
            if (!own.Contains(cell)) return;
            var e = own.At(cell);
            var territory = player.TerritoryMap.At(cell);
            if (!(player.Military.EnemyMinusAllied(0, cell) < MilitaryBuildingCreation.ThreatLimit)) return;
            if (!own.HasNeighborWithNonzeroThreat(cell) && !(e.Score != 0 && e.ThreatUnfinished == 0 && own.HasNeighborWithZeroScore(cell))) return;
            var full = new MapPos(cell.X * 8, cell.Y * 8);
            float distance = target.X != -1 ? HexGrid.Distance(full, target) : 1.0f;
            float threat = e.Threat;
            float denominator = distance * 4.0f + (1.0f <= threat ? threat : 1.0f);
            float score = 100.0f / denominator / ((float)territory.Counters[TerritoryMapElement.FailedMilitaryOrders] + 1.0f);
            if (bestScore < score)
            {
                best = full;
                bestScore = score;
            }
        }
        var start = GridPos.LowResOf(player.Start);
        if (!CanExpand(start, start)) return (MapPos.None, 0f);
        Score(start);
        var queue = new Queue<GridPos>();
        queue.Enqueue(start);
        if (start.X >= 0 && start.Y >= 0 && start.X < w && start.Y < h) visited[start.Y * w + start.X] = true;
        while (queue.Count > 0)
        {
            var cur = queue.Dequeue();
            for (int dir = 0; dir < 8; dir++)
            {
                var n = MilitaryMap.Neighbor(cur, dir);
                if (n.X < 0 || n.Y < 0 || n.X >= w || n.Y >= h || visited[n.Y * w + n.X] || !CanExpand(cur, n)) continue;
                Score(n);
                queue.Enqueue(n);
                visited[n.Y * w + n.X] = true;
            }
        }
        return (best, bestScore);
    }

    [Fact]
    public void TheBuildPositionIsTheFormerFillsBestAndScore()
    {
        if (match.World is not { } world) return;
        var map = world.System<MapSystem>();
        var random = new Random(5);
        int found = 0;
        foreach (var computer in match.Computers)
            for (int round = 0; round < 25; round++)
            {
                var target = round == 0 ? MapPos.None : new MapPos(random.Next(map.Width), random.Next(map.Height));
                var (best, score) = FormerBuildPosition(computer, target);
                var now = computer.Military.MilitaryCreation.FindBuildPosition(target, out float nowScore);
                Assert.Equal(best, now);
                Assert.True(Same(score, nowScore), $"score {score} before, {nowScore} now");
                if (best.X >= 0) found++;
            }
        Assert.True(found > 0);
    }

    [Fact]
    public void TheExpansionScanIsTheFormerOne()
    {
        if (match.World is not { } world) return;
        int found = 0;
        var goods = MatchKit.Registry.EntriesById(BaseKinds.Good).Select(e => e.Id).ToList();
        foreach (var computer in match.Computers)
            foreach (int good in goods)
            {
                var low = computer.System.LowResResourceMap;
                float bestScore = 0f;
                var best = GridPos.None;
                for (int x = 0; x < low.Width; x++)
                    for (int y = 0; y < low.Height; y++)
                    {
                        var p = new GridPos(x, y);
                        if (!low.IsValid(p)) continue;
                        foreach (var e in low.At(p).Items)
                        {
                            if (e.ResourceId != good || !computer.Conquered.Contains(e.AreaId) || e.Amount <= 2) continue;
                            float score = computer.ResourceAi.ScoreLowResCandidate(p, good) + e.Amount;
                            score /= (float)(computer.LowResResourceAdds.Failures(p) + 1u);
                            if (bestScore < score)
                            {
                                best = p;
                                bestScore = score;
                            }
                        }
                    }
                var now = computer.ResourceAi.BestExpansionCell(good, out float nowScore);
                Assert.Equal(best, now);
                Assert.True(Same(bestScore, nowScore));
                if (best.X >= 0) found++;
            }
        Assert.True(found > 0);
    }

    // ── the need placement's distance terms ───────────────────────────────────────────────────────────────────────────

    [Fact]
    public void TheNeedPlacementsDistanceTermsAreTheFormerScans()
    {
        if (match.World is not { } world) return;
        var map = world.System<MapSystem>();
        var random = new Random(9);
        int terms = 0;
        foreach (var computer in match.Computers)
        {
            var arrangement = computer.NeedsArrangement;
            var tribe = computer.Tribe!;
            var positions = computer.Cells.All.Select(c => c.Centre).ToList();
            for (int i = 0; i < 20; i++) positions.Add(new MapPos(random.Next(map.Width), random.Next(map.Height)));
            foreach (int good in computer.System.TribeData(tribe).Goods)
            {
                var def = computer.Data.Good(good);
                foreach (bool firstOnly in new[] { false, true })
                {
                    arrangement.CollectHolders(def, firstOnly, good);
                    var inputs = def is null ? new List<int>() : AiData.InputsOf(def).ToList();
                    if (firstOnly && inputs.Count > 1) inputs.RemoveRange(1, inputs.Count - 1);
                    Assert.Equal(inputs.Count, arrangement.InputSpans.Count);
                    foreach (var pos in positions)
                    {
                        for (int k = 0; k < inputs.Count; k++)
                            Assert.Equal(arrangement.MinDistanceToCellWithType(inputs[k], pos), arrangement.MinOverHolders(arrangement.InputSpans[k], pos));
                        Assert.Equal(arrangement.MinDistanceToConsumer(good, pos), arrangement.MinDistanceToConsumerOf(pos));
                        terms++;
                    }
                }
            }
        }
        Assert.True(terms > 1000);
    }

    // ── the site score's helpers and the tables ───────────────────────────────────────────────────────────────────────

    [Fact]
    public void TheSiteScoresHelpersAreTheFormerQueries()
    {
        if (match.World is not { } world) return;
        var map = world.System<MapSystem>();
        var village = world.System<VillageSystem>();
        var ai = match.Ai;
        var random = new Random(3);
        foreach (var computer in match.Computers)
        {
            int player = computer.GamePlayer.Index;
            var tribe = computer.Tribe!;
            var hunters = AiData.BuildingsOf(tribe).Where(b => b.Production.WorkingMode == BuildingWorkingMode.Hunting).ToList();
            for (int i = 0; i < 300; i++)
            {
                var pos = new MapPos(random.Next(map.Width), random.Next(map.Height));
                float spacing = village.DepotBuildings.Any(b => b.Owner == player && HexGrid.Distance(b.Cell, pos) < 11) ? 0f : 1f;
                Assert.Equal(spacing, SiteScore.SpacingFromOwnDepots(ai, player, pos));
                float military = village.CasernBuildings.Any(b => b.Owner == player && !b.Definition.Depot && HexGrid.Distance(b.Cell, pos) < 11)
                    ? 0f : ai.MinDistanceToEnemyMilitary(pos, player);
                Assert.True(Same(military, SiteScore.EnemyMilitaryDistance(ai, player, pos)));
                foreach (var hunter in hunters)
                    Assert.True(Same(FormerHuntingGrounds(ai, player, pos, hunter), SiteScore.HuntingGrounds(ai, player, pos, hunter)));
            }
        }
    }

    static float FormerHuntingGrounds(ComputerPlayerSystem ai, int player, MapPos pos, BuildingDef bp)
    {
        int r = bp.Production.WorkingRadius;
        float score = 0f;
        if (ai.World.TryGetSystem<Core.Game.Entities.ResourceSystem>(out var res)
            && res.FindNearestHuntableAnimal(player, ai.Players[player].Tribe, pos, r) is { } animal)
            score = r - HexGrid.Distance(animal.Cell, pos) + 0.0f;
        int product = AiData.Product(bp, 0).Good;
        if (ai.World.TryGetSystem<Core.Game.Entities.SpawnPointSystem>(out var spawns))
            foreach (var s in spawns.Spawns)
            {
                if (s.Definition is not { Type: SpawnType.Animal } d || HexGrid.Distance(s.Cell, pos) > r) continue;
                bool gives = d.UniqueIds.Any(u => u.Entry?.Definition is AnimalDef a && a.StackGoods.Any(kv => kv.Value.Any(g => AiData.IdOf(g) == product)));
                if (!gives) continue;
                score = r - HexGrid.Distance(s.Cell, pos) + score;
                break;
            }
        return score;
    }

    [Fact]
    public void TheTribeTablesAndTheProducerCacheAreTheRegistryWalks()
    {
        if (match.World is null) return;
        var ai = match.Ai;
        var registry = MatchKit.Registry;
        var goods = registry.EntriesById(BaseKinds.Good).Select(e => e.Id).ToList();
        foreach (var entry in registry.EntriesById(BaseKinds.Tribe))
        {
            if (entry.Definition is not TribeDef tribe) continue;
            var table = ai.TribeData(tribe);
            Assert.Same(table, ai.TribeData(tribe));
            Assert.Equal(AiData.BuildingsOf(tribe).ToList(), table.Buildings);
            Assert.Equal(ai.Data.GoodsOf(tribe).ToList(), table.Goods);
            var farm = AiData.BuildingsOf(tribe).FirstOrDefault(b => b.Production.WorkingMode == BuildingWorkingMode.Farming);
            Assert.Same(farm, table.FirstFarm);
            Assert.Equal(farm is null ? -1 : AiData.PlantedGood(farm), table.PlantedGood);
            Assert.Equal(AiData.ConstructionInputs(tribe), table.ConstructionInputs);
            foreach (int good in goods)
            {
                var consumers = new List<int>();
                foreach (int k in ai.Data.GoodsOf(tribe))
                    if (ai.Data.Good(k) is { } kd && kd.Type != GoodType.Settler && AiData.InputsOf(kd).Contains(good)) consumers.Add(k);
                Assert.Equal(consumers, table.ConsumersOf(good));
            }
        }
        foreach (int good in goods.Append(-1).Append(123456))
        {
            BuildingDef? walked = null;
            foreach (var e in registry.EntriesById(BaseKinds.Building))
                if (e.Definition is BuildingDef b && (AiData.Product(b, 0).Good == good || AiData.Product(b, 1).Good == good))
                {
                    walked = b;
                    break;
                }
            Assert.Same(walked, ai.ProducerOf(good));
            Assert.Same(walked, ai.ProducerOf(good));
            var direct = registry.TryGetById(BaseKinds.Good, good, out var ge) ? ge : null;
            Assert.Same(direct, ai.Data.GoodEntry(good));
        }
        foreach (var e in registry.EntriesById(BaseKinds.Building)) Assert.Same(e.Definition, ai.Data.Building(e.Id));
    }

    // ── allocation ────────────────────────────────────────────────────────────────────────────────────────────────────

    [Fact]
    public void TheThreatSumTheStepCostAndTheBuildPositionAllocateNothing()
    {
        if (match.World is not { } world) return;
        var net = world.System<StreetNetSystem>();
        var computer = match.Computers.First();
        var flag = net.FlagsOf(computer.GamePlayer.Index)[0];
        var plan = new AiStreetPlan(match.Ai, flag);
        plan.SetExcludedCells(new[] { HexGrid.Step(flag.Cell, 0), HexGrid.Step(flag.Cell, 1) });
        var query = new AStarQuery(MapGrid.Of(HexGrid.Step(HexGrid.Step(flag.Cell, 3), 3)), MapGrid.Of(flag.Cell));
        var creation = computer.Military.MilitaryCreation;
        float sum = 0f;
        int cost = 0;
        void Sums()
        {
            for (int x = 0; x < 20; x++)
                for (int y = 0; y < 20; y++) sum += computer.Military.EnemyMinusAllied(0, new GridPos(x, y));
        }
        void Steps()
        {
            for (int dir = 0; dir < 6; dir++)
            {
                var a = HexGrid.Step(flag.Cell, dir);
                cost += plan.GetStepCost(query, MapGrid.Of(a), MapGrid.Of(HexGrid.Step(a, dir)), 0);
            }
        }
        void Position() => creation.FindBuildPosition(MapPos.None, out _);
        var parts = new (string Name, Action Run)[] { ("threat sums", Sums), ("step costs", Steps), ("build position", Position) };
        foreach (var (name, run) in parts)
        {
            run();
            long before = GC.GetAllocatedBytesForCurrentThread();
            run();
            long allocated = GC.GetAllocatedBytesForCurrentThread() - before;
            Assert.True(allocated == 0, $"{name}: {allocated} bytes allocated");
        }
        GC.KeepAlive(sum + cost);
    }
}
