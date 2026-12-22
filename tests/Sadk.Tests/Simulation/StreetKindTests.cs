using System.Diagnostics;
using Core.Game;
using Core.Game.Map;
using Core.Game.Map.Kernels;
using Core.Game.Net;
using Core.Game.Net.Kernels;
using Sadk.Engine.Simulation;
using Xunit.Abstractions;

namespace Sadk.Tests.Simulation;

/// <summary>
/// The street kinds (0.4.0, api-17; docs/remake/mods.md §14.6): the base game's four are the original's types, the searches
/// they name answer as the street search before the kinds (<see cref="OriginalStreetSearch"/>) on random ground in every mode
/// and on a shipped map after computer play, and a mod's kind is built, searched, upgraded and kept through a save.
/// </summary>
public sealed class StreetKindTests(ITestOutputHelper output)
{
    static readonly StreetType[] Modes = { StreetType.Land, StreetType.Upgraded, StreetType.Water, StreetType.Sea };

    [Fact]
    public void TheBaseKindsAreTheOriginalsFour()
    {
        var kinds = StreetKindSet.Base;
        Assert.Equal(new[] { StreetKindNames.Land, StreetKindNames.Upgraded, StreetKindNames.Water, StreetKindNames.Sea },
            kinds.All.Select(k => k.Name));
        Assert.Equal(Modes, kinds.All.Select(k => k.Type));
        // carriers, second carrier, water, route, ground, flags
        Assert.Equal(new[] { "TFFFTT", "TTFFFT", "TFTFFF", "FFFTFF" }, kinds.All.Select(k =>
            string.Concat(new[] { k.UsesCarriers, k.SecondCarrier, k.OnWater, k.IsRoute, k.ShapesGround, k.TakesFlags }.Select(b => b ? 'T' : 'F'))));
        Assert.Same(kinds.Of(StreetType.Upgraded), kinds.Of(StreetType.Land).UpgradesTo);
        Assert.All(kinds.All.Skip(1), k => Assert.Null(k.UpgradesTo));
        Assert.All(kinds.All, k => Assert.Equal(1f, k.SpeedFactor));
        Assert.Equal(new[] { StreetKindNames.LandSearch, StreetKindNames.LandSearch, StreetKindNames.WaterSearch, StreetKindNames.SeaSearch },
            kinds.All.Select(k => k.SearchName));
        Assert.False(kinds.ChangesSpeed);
        Assert.Null(kinds.Find((StreetType)4));
        // the rules read the kinds: the original's answers for its four types
        var rule = new CoreGameStreetUpgrade();
        foreach (var t in Modes)
        {
            var q = new StreetUpgradeQuery(0, null, t, 200f, null, false, false, false);
            Assert.False(rule.Upgrades(q));                                       // no second carrier
            Assert.Equal(t == StreetType.Sea ? StreetOrder.None : StreetOrder.FirstCarrier, rule.Order(q));
            Assert.Equal(t == StreetType.Upgraded ? StreetOrder.SecondCarrier : StreetOrder.None, rule.Order(q with { FirstCarrierValid = true }));
            Assert.Equal(t == StreetType.Upgraded ? StreetType.Upgraded : StreetType.Land,
                new CoreGameStreetSplit().HalfType(new StreetSplitQuery(0, t, 10f)));
        }
    }

    // ── The searches against the old code ────────────────────────────────────────────────────────────────────────────

    /// <summary>
    /// Random ground of the 24 × 24 fixture (the grid bits the searches read, territory of two players, flags and street
    /// objects in their layers), the search set for every mode, player and a path so far, then the endpoint test, the step cost
    /// of every cell to each neighbour after a preparation, and whole searches with their paths: equal to the old code's.
    /// </summary>
    [Fact]
    public void TheSearchesAnswerAsTheOldCodeOnRandomGround() => CompareOnRandomGround(6);

    [Fact, Trait("Category", "Heavy")]
    public void TheSearchesAnswerAsTheOldCodeOnRandomGroundInManyRounds() => CompareOnRandomGround(60);

    void CompareOnRandomGround(int rounds)
    {
        uint[] bits = { GridBits.Water, GridBits.Shore, GridBits.Street, GridBits.Border, GridBits.LogicObject, GridBits.ShipTile,
            GridBits.ShipRoute, GridBits.HarbourExit, GridBits.Harbour, GridBits.Blocked, GridBits.Deposit, GridBits.Building, GridBits.Cliff };
        long costs = 0, taken = 0, searches = 0, found = 0;
        for (int round = 0; round < rounds; round++)
        {
            var random = new Random(4100 + round);
            var world = PlacementTests.Build();
            var map = world.System<MapSystem>();
            var net = world.System<StreetNetSystem>();
            var streetIds = new[] { new EntityId(9001), new EntityId(9002), new EntityId(9003) };
            for (int y = 0; y < PlacementTests.H; y++)
                for (int x = 0; x < PlacementTests.W; x++)
                {
                    var c = new MapPos(x, y);
                    int r = random.Next(10);
                    map.SetTerritory(c, r < 6 ? 0 : r < 8 ? 1 : -1);
                    // every other round light ground, on which whole searches find their way
                    for (int k = round % 2 == 0 ? (random.Next(5) == 0 ? 1 : 0) : random.Next(3); k > 0; k--) map.SetBits(c, bits[random.Next(bits.Length)]);
                    if (random.Next(4) == 0) map.ClearBits(c, bits[random.Next(bits.Length)]);
                    if (map.HasBits(c, GridBits.Street) && random.Next(3) != 0) map.SetObject(c, CellLayer.Street, streetIds[random.Next(3)]);
                    if (random.Next(25) == 0) map.SetObject(c, CellLayer.Flag, new EntityId(9100 + x + y * PlacementTests.W));
                }
            var old = new OriginalStreetSearch(net);
            var now = new StreetSearch(net);
            foreach (var mode in Modes)
                foreach (int player in new[] { 0, 1 })
                {
                    var path = random.Next(3) == 0 ? null
                        : Enumerable.Range(0, random.Next(1, 12)).Select(_ => new MapPos(random.Next(-1, PlacementTests.W + 1), random.Next(-1, PlacementTests.H + 1))).ToList();
                    var allowed = random.Next(2) == 0 ? EntityId.None : streetIds[random.Next(3)];
                    old.SetFrom(player, mode, path, allowed);
                    now.SetFrom(player, mode, path, allowed);
                    for (int q = 0; q < 12; q++)
                    {
                        // the map's search asks only for cells of the map
                        var query = new AStarQuery(new GridCell(random.Next(PlacementTests.W), random.Next(PlacementTests.H)),
                            new GridCell(random.Next(PlacementTests.W), random.Next(PlacementTests.H)));
                        Assert.Equal(old.CanSearch(query, 0), now.CanSearch(query, 0));
                        old.PrepareSearch(query);
                        now.PrepareSearch(query);
                        for (int y = 0; y < PlacementTests.H; y += 1 + q % 3)
                            for (int x = 0; x < PlacementTests.W; x++)
                            {
                                var a = new GridCell(x, y);
                                for (int dir = 0; dir < 6; dir++)
                                {
                                    var b = MapGrid.Of(HexGrid.Step(MapGrid.Of(a), dir));
                                    if (!map.InMap(MapGrid.Of(b))) continue;
                                    int expected = old.GetStepCost(query, a, b, 0);
                                    Assert.True(expected == now.GetStepCost(query, a, b, 0), $"round {round}, {mode}, player {player}, {a} -> {b}");
                                    costs++;
                                    if (expected >= 0) taken++;
                                }
                            }
                    }
                    for (int k = 0; k < 12; k++)
                    {
                        var from = new GridCell(random.Next(PlacementTests.W), random.Next(PlacementTests.H));
                        var near = HexGrid.Step(MapGrid.Of(from), random.Next(6), random.Next(1, 6));
                        var to = map.InMap(near) ? MapGrid.Of(near) : new GridCell(random.Next(PlacementTests.W), random.Next(PlacementTests.H));
                        var (oldState, oldPath) = Search(map, old, from, to, world);
                        var (newState, newPath) = Search(map, now, from, to, world);
                        Assert.Equal(oldState, newState);
                        Assert.Equal(oldPath, newPath);
                        searches++;
                        if (oldState == AStarState.Found) found++;
                    }
                }
        }
        output.WriteLine($"{costs} step costs compared ({taken} taken), {searches} searches ({found} found)");
        Assert.True(taken > 1000 && found > 10, $"{taken} steps taken, {found} searches found");
    }

    static (AStarState, List<GridCell>) Search(MapSystem map, IAStarStepCost costs, GridCell from, GridCell to, World world)
    {
        var search = new AStar(map.Grid);
        var state = search.FindPath(from, to, costs, 0);
        var path = new List<GridCell>();
        if (state == AStarState.Found) search.BuildPath(path, false, world.Random);
        return (state, path);
    }

    /// <summary>
    /// A shipped map after computer play: from every flag of every player the land search to the cells around it, and the
    /// water and sea searches from its shore and harbour flags, equal to the old code's in state and path.
    /// </summary>
    [Fact, Trait("Category", "Heavy")]
    public void TheSearchesAnswerAsTheOldCodeOnAShippedMap()
    {
        if (!MatchKit.Available) return;
        var world = MatchKit.Build(MatchKit.Map("MP_6P_ship_ahoi"));
        MatchKit.Host(world).Step(6000);
        var map = world.System<MapSystem>();
        var net = world.System<StreetNetSystem>();
        var old = new OriginalStreetSearch(net);
        var now = new StreetSearch(net);
        int searches = 0, found = 0;
        for (int player = 0; player < 6; player++)
            foreach (var flag in net.FlagsOf(player))
                foreach (var mode in Modes)
                {
                    var path = new List<MapPos> { flag.Cell };
                    old.SetFrom(player, mode, path, EntityId.None);
                    now.SetFrom(player, mode, path, EntityId.None);
                    foreach (var target in HexGrid.Ring(flag.Cell, mode == StreetType.Sea ? 9 : 5).Where(map.InMap).Where((_, i) => i % 3 == 0))
                    {
                        var (oldState, oldPath) = Search(map, old, MapGrid.Of(flag.Cell), MapGrid.Of(target), world);
                        var (newState, newPath) = Search(map, now, MapGrid.Of(flag.Cell), MapGrid.Of(target), world);
                        Assert.Equal(oldState, newState);
                        Assert.Equal(oldPath, newPath);
                        searches++;
                        if (oldState == AStarState.Found) found++;
                    }
                }
        output.WriteLine($"{searches} searches compared ({found} found)");
        Assert.True(found > 100);
    }

    /// <summary>
    /// A search and a step cost allocate as the old code does: nothing, once the search's grid is there. The searches run in
    /// rounds of five per mode, the same searches each round; after three rounds to warm up, the least of three measured rounds
    /// is what the searches allocate: a search's own allocation shows in every round, a one-off in a single round (the runtime's,
    /// in a full suite whose other tests run beside this one) does not count. The searches of the measured rounds that allocated
    /// are named in the message with their bytes.
    /// </summary>
    [Fact]
    public void TheSearchAllocatesNothing()
    {
        var world = PlacementTests.Build();
        var map = world.System<MapSystem>();
        var net = world.System<StreetNetSystem>();
        var flag = net.FlagsOf(0)[0];
        var path = new List<MapPos> { flag.Cell };
        var cells = new List<GridCell>(64);
        var seen = new List<string>(64);
        long Run(IAStarStepCost costs, Action<StreetType> set)
        {
            var search = new AStar(map.Grid);
            long Round(bool note)
            {
                long bytes = 0;
                for (int i = 0; i < 5; i++)
                    foreach (var mode in Modes)
                    {
                        long before = GC.GetAllocatedBytesForCurrentThread();
                        set(mode);
                        search.FindPath(MapGrid.Of(flag.Cell), MapGrid.Of(HexGrid.Step(flag.Cell, 0, 4)), costs, 0);
                        cells.Clear();
                        search.BuildPath(cells, false, world.Random);
                        long one = GC.GetAllocatedBytesForCurrentThread() - before;
                        bytes += one;
                        if (note && one != 0) seen.Add($"{costs.GetType().Name} {mode}: {one}");
                    }
                return bytes;
            }
            for (int r = 0; r < 3; r++) Round(note: false);
            long least = long.MaxValue;
            for (int r = 0; r < 3; r++) least = Math.Min(least, Round(note: true));
            return least;
        }
        var old = new OriginalStreetSearch(net);
        var now = new StreetSearch(net);
        long oldBytes = Run(old, m => old.SetFrom(0, m, path, EntityId.None));
        long newBytes = Run(now, m => now.SetFrom(0, m, path, EntityId.None));
        Assert.True((oldBytes, newBytes) == (0L, 0L), $"({oldBytes}, {newBytes}) bytes; searches that allocated: {string.Join(", ", seen)}");
    }

    /// <summary>
    /// The old code against the kinds' searches on one shipped map after computer play: the land, water and sea searches from
    /// every flag to the cells around it; three seconds of both first, then nine pairs, each code first in every other pair.
    /// Runs only with <c>SADK_BENCH</c> set (in Release); prints the medians and the spread of each and asserts nothing.
    /// </summary>
    [Fact]
    public void TheSearchesAreTimedAgainstTheOldCode()
    {
        if (Environment.GetEnvironmentVariable("SADK_BENCH") is null || !MatchKit.Available) return;
        var world = MatchKit.Build(MatchKit.Map("MP_6P_ship_ahoi"));
        MatchKit.Host(world).Step(6000);
        var map = world.System<MapSystem>();
        var net = world.System<StreetNetSystem>();
        var old = new OriginalStreetSearch(net);
        var now = new StreetSearch(net);
        var search = new AStar(map.Grid);
        var jobs = new List<(int Player, StreetType Mode, MapPos From, MapPos To)>();
        for (int player = 0; player < 6; player++)
            foreach (var flag in net.FlagsOf(player))
                foreach (var mode in Modes)
                    foreach (var target in HexGrid.Ring(flag.Cell, mode == StreetType.Sea ? 9 : 5).Where(map.InMap).Where((_, i) => i % 5 == 0))
                        jobs.Add((player, mode, flag.Cell, target));
        var paths = jobs.Select(j => (IReadOnlyList<MapPos>)new List<MapPos> { j.From }).ToArray();
        long Pass(bool newCode)
        {
            var sw = Stopwatch.StartNew();
            int n = 0;
            for (int i = 0; i < jobs.Count; i++)
            {
                var (player, mode, from, to) = jobs[i];
                IAStarStepCost costs;
                if (newCode) { now.SetFrom(player, mode, paths[i], EntityId.None); costs = now; }
                else { old.SetFrom(player, mode, paths[i], EntityId.None); costs = old; }
                if (search.FindPath(MapGrid.Of(from), MapGrid.Of(to), costs, 0) == AStarState.Found) n++;
            }
            GC.KeepAlive(n);
            return sw.ElapsedTicks;
        }
        var warm = Stopwatch.StartNew();
        while (warm.ElapsedMilliseconds < 3000)
        {
            Pass(false);
            Pass(true);
        }
        var oldRuns = new List<double>();
        var newRuns = new List<double>();
        for (int run = 0; run < 9; run++)
            foreach (bool newCode in run % 2 == 0 ? new[] { false, true } : new[] { true, false })
                (newCode ? newRuns : oldRuns).Add(Pass(newCode) * 1000.0 / Stopwatch.Frequency);
        double Median(List<double> r) => r.Order().ElementAt(r.Count / 2);
        output.WriteLine($"street searches ({jobs.Count}): old {Median(oldRuns):F2} ms ({oldRuns.Min():F2}..{oldRuns.Max():F2}), new {Median(newRuns):F2} ms " +
            $"({newRuns.Min():F2}..{newRuns.Max():F2}), new/old {Median(newRuns) / Median(oldRuns):F3}; runs old {string.Join(" ", oldRuns.Select(r => r.ToString("F2")))}, " +
            $"new {string.Join(" ", newRuns.Select(r => r.ToString("F2")))}");
    }

    // ── A mod's kind ────────────────────────────────────────────────────────────────────────────────────────────────

    static SimulationCatalog WithCauseway() =>
        MatchKit.Catalog(SimulationSource.Of("test", typeof(SimTestTypes.CausewayStreet), typeof(SimTestTypes.StraightStreetSearch)));

    [Fact]
    public void AModsKindIsResolvedAfterTheBaseGamesAndABaseNumberIsRefused()
    {
        var kinds = StreetKindSet.Resolve(WithCauseway().Named);
        var causeway = kinds.Named(SimTestTypes.CausewayStreet.Name)!;
        Assert.Equal(5, kinds.All.Count);
        Assert.Same(causeway, kinds.Of((StreetType)4));
        Assert.Same(kinds.Of(StreetType.Upgraded), causeway.UpgradesTo);
        Assert.IsType<SimTestTypes.StraightStreetSearch>(causeway.Search);
        Assert.Equal(1.25f, causeway.SpeedFactor);
        Assert.True(kinds.ChangesSpeed);
        var refused = Assert.Throws<InvalidOperationException>(() =>
            StreetKindSet.Resolve(MatchKit.Catalog(SimulationSource.Of("test", typeof(SimTestTypes.TakenIdStreet))).Named));
        Assert.Contains("share the id 2", refused.Message);
        // the traffic kernel makes a busy causeway its upgrade, and orders its carriers as the land street's
        var traffic = new StreetTraffic { Type = (StreetType)4, TickCounter = StreetTraffic.MeasuringLimit, AvgTraffic = 300f };
        var registry = new Sadk.Engine.Registry.Registry();
        Sadk.Engine.Content.BaseKinds.Register(registry, "engine");
        registry.Define(Sadk.Engine.Content.BaseKinds.Good, "oxen", new Sadk.Engine.Content.GoodDef { Name = "Oxen" }, "core.game", 0x301);
        var oxen = registry.Get(Sadk.Engine.Content.BaseKinds.Good, "oxen");
        var query = new StreetUpgradeQuery(0, null, (StreetType)4, 0f, oxen, true, false, false) { Kind = causeway };
        Assert.Equal(StreetOrder.SecondCarrier, traffic.Update(100, new CoreGameStreetUpgrade(), query, out bool upgraded));
        Assert.True(upgraded);
        Assert.Equal(StreetType.Upgraded, traffic.Type);
    }

    [Fact]
    public void AModsKindIsBuiltSearchedAndKeptThroughASave()
    {
        var catalog = WithCauseway();
        var world = PlacementTests.Build(catalog: catalog);
        var net = world.System<StreetNetSystem>();
        var planners = world.System<StreetPlannerSystem>();
        var start = net.FlagsOf(0)[0];
        var end = HexGrid.Step(start.Cell, 0, 4);
        Assert.True(world.System<MapSystem>().Query.CanPlaceFlagAt(end, 0));
        var planner = planners[0];
        planner.BuildStreet(start.Cell, (StreetType)4);
        Assert.Equal(5, planner.State);
        planner.ExtendTo(end);
        Assert.Equal(3, planner.State);
        Assert.Equal(7, ((StreetSearch)typeof(StreetPlanner).GetProperty("Costs", System.Reflection.BindingFlags.NonPublic | System.Reflection.BindingFlags.Instance)!
            .GetValue(planner)!).State);                                 // the mod's search prepared it
        net.LogicPlaceFlag(0, end);
        var street = planners.BuildPlannedStreet(0)!;
        Assert.Equal((StreetType)4, street.StreetType);
        Assert.Equal(SimTestTypes.CausewayStreet.Name, street.StreetKind.Name);
        Assert.True(street.Attached);
        Assert.Equal(start.Cell, street.Path[0]);
        Assert.Equal(end, street.Path[^1]);
        var host = MatchKit.Host(world);
        host.Step(30);
        var save = SaveGame.Parse(host.Save(), world.Registry!);
        var loaded = World.Load(catalog, world.Registry!, save);
        Assert.Equal(world.ComputeStateHashes(), loaded.ComputeStateHashes());
        var again = loaded.System<StreetNetSystem>().FindStreet(street.Id)!;
        Assert.Equal((StreetType)4, again.StreetType);
        Assert.Same(loaded.System<StreetNetSystem>().StreetKinds.Named(SimTestTypes.CausewayStreet.Name), again.StreetKind);
        Assert.Equal(street.Path, again.Path);
        // without the mod the save's causeway is no kind of the world
        Assert.ThrowsAny<Exception>(() => World.Load(MatchKit.Catalog(), world.Registry!, save));
    }
}
