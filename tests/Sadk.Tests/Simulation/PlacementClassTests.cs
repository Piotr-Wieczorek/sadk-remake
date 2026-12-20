using System.Diagnostics;
using Core.Game;
using Core.Game.Map;
using Core.Game.Net;
using Core.Game.Village;
using Sadk.Engine.Content;
using Sadk.Engine.Simulation;
using Sadk.Formats.Map;
using Xunit.Abstractions;
using static Sadk.Tests.Base.PropertiesHarness;

namespace Sadk.Tests.Simulation;

/// <summary>
/// The placement classes as a kind (<see cref="IPlacementClass"/>, docs/remake/mods.md §14.6): one evaluator over the classes'
/// values answers what the original's tests of the size mask's bits answered (<see cref="OriginalPlacement"/>, S 0052fbe0,
/// S 00675610) for every mask the original's data has and every mask of one class, allocation-free and no slower; a mod's class
/// joins the construction flags, the placement and the footprints, and survives a save.
/// </summary>
public sealed class PlacementClassTests(ITestOutputHelper output)
{
    /// <summary>
    /// The masks on which the evaluator and the original's code agree by construction: every mask of the land classes (bits
    /// 1, 2, 4, with or without the flag and the military bit), and the mine and the ship site alone. The original's data has
    /// 0, 4, 6, 7, 8, 0x10, 0x44, 0x46 and 0x47. A mask that mixes the mine or the ship site with another bit is tested by its
    /// lowest class here, where the original's exact compares (<c>size == 8</c>, <c>size == 0x10</c>, S 0052fa00, S 0052f460)
    /// mix the rules of both.
    /// </summary>
    static readonly int[] Masks = Enumerable.Range(0, 0x80).Where(m => (m & 0x18) == 0).Concat([8, 0x10]).ToArray();

    [Fact]
    public void TheBaseClassesAreTheOriginalsFive()
    {
        var classes = PlacementClassSet.Resolve(SimKit.Catalog(SimKit.CoreGame).Named);
        Assert.Equal(new[] { PlacementClassNames.Small, PlacementClassNames.Medium, PlacementClassNames.Large, PlacementClassNames.Mine,
            PlacementClassNames.Ship }, classes.All.Select(c => c.Name));
        Assert.Equal(new[] { 1u, 3u, 7u, 8u, 0x10u }, classes.All.Select(c => c.Plot));
        Assert.Equal(new[] { 2, 1, 0, 3, 4 }, classes.All.Select(c => c.Probe));
        Assert.Equal((0x1fu, 1u), (classes.ClassBits, classes.MilitaryMarks));
        // the class a mask is tested by: the lowest of its class bits (the build menu's tab, BuildMenuModel.Tab)
        Assert.Equal(new[] { -1, 0, 1, 2, 3, 4, 2, 1, 0, -1 }, new[] { 0, 7, 6, 4, 8, 0x10, 0x44, 0x46, 0x47, 0x40 }.Select(m => classes.ClassOf(m).Id));
        Assert.True(classes.ClassOf(0x10).ShipSite);
        Assert.Equal(classes.All.Select(c => (c.Name, c.Plot, c.Probe, c.FootprintSteps.Count)), PlacementClassSet.Base.All.Select(c => (c.Name, c.Plot, c.Probe, c.FootprintSteps.Count)));
    }

    /// <summary>
    /// The footprint of every mask of the evaluator's domain is the original iterator's (S 0055ac80); a mask of the large class
    /// with the mine's or the ship site's bit is four cells here, where the iterator stops at one.
    /// </summary>
    [Fact]
    public void TheFootprintsAreTheOriginalIterators()
    {
        var classes = PlacementClassSet.Base;
        foreach (var anchor in new[] { new MapPos(5, 5), new MapPos(5, 4) })
            for (int m = 0; m < 0x80; m++)
            {
                bool mixed = (m & 7) == 4 && (m & 0x18) != 0;
                var old = OriginalPlacement.Footprint(anchor, m).ToList();
                var now = classes.Footprint(anchor, m).ToList();
                if (mixed) Assert.Equal((1, 4), (old.Count, now.Count));
                else Assert.Equal(old, now);
            }
    }

    /// <summary>
    /// Random ground with buildings, flags, mountains, bits and heights (the rounds of
    /// <see cref="PlacementTests.TheConstructionFlagsAreWhatEachSizeAsksOnItsOwn"/>): for every cell, both players, every mask of
    /// the domain and the default and a random choice of centre, second player and border: the evaluator's answer is the old
    /// code's, and so are the construction flags, the footprint test and the entrance test, with the map's territory and with
    /// every cell owned (the map editor's).
    /// </summary>
    [Fact]
    public void TheEvaluatorAnswersAsTheOldCodeOnRandomGround() => CompareOnRandomGround([0, 5], 2);

    /// <summary>
    /// <see cref="TheEvaluatorAnswersAsTheOldCodeOnRandomGround"/> over twelve rounds and every choice of the arguments for every
    /// mask.
    /// </summary>
    [Heavy]
    [Fact]
    public void TheEvaluatorAnswersAsTheOldCodeOnRandomGroundInEveryRound() => CompareOnRandomGround(Enumerable.Range(0, 12).ToArray(), Masks.Length);

    // rounds of random ground; per cell and player every mask asked with the default arguments, and `withArguments` masks drawn
    // at random asked with random arguments
    void CompareOnRandomGround(int[] rounds, int withArguments)
    {
        uint[] someBits = { GridBits.Blocked, GridBits.Street, GridBits.Water, GridBits.Shore, GridBits.Mining, GridBits.Border, GridBits.Cliff,
            GridBits.Deposit, GridBits.Building, GridBits.LogicObject, GridBits.Harbour, GridBits.ShipTile, GridBits.ShipGround };
        long samples = 0, placeable = 0;
        var flagsSeen = new HashSet<uint>();
        foreach (int round in rounds)
        {
            var random = new Random(900 + round);
            var world = PlacementTests.Build();
            var map = world.System<MapSystem>();
            var village = world.System<VillageSystem>();
            foreach (var type in new[] { "hut", "tower", "hall" })
                village.PlaceBuilding(world.System<PlayerTable>()[0], world.Registry!.Get(BaseKinds.Building, type), new MapPos(random.Next(3, 16), random.Next(3, 18)));
            for (int i = 0; i < 4; i++) world.System<StreetNetSystem>().LogicPlaceFlag(0, new MapPos(random.Next(2, 18), random.Next(2, 20)));
            for (int y = 0; y < PlacementTests.H && round % 3 == 2; y++)
                for (int x = 12; x < PlacementTests.W; x++)
                {
                    map.SetBits(new MapPos(x, y), GridBits.Mining);
                    map.ClearBits(new MapPos(x, y), GridBits.Buildable);
                }
            for (int i = 0; i < 25 * round; i++)
            {
                var c = new MapPos(random.Next(PlacementTests.W), random.Next(PlacementTests.H));
                if (random.Next(4) == 0) map.ClearBits(c, GridBits.Buildable);
                else map.SetBits(c, someBits[random.Next(someBits.Length)]);
            }
            for (int y = 0; y < PlacementTests.H && round % 2 == 1; y++)
                for (int x = 0; x < PlacementTests.W; x++) map.SetHeight(new MapPos(x, y).SampleVertex, random.Next(500 * round));
            foreach (int owner in new[] { -1, 1 })
            {
                var now = owner < 0 ? map.Query : GameQuery.AllOwnedBy(map, owner);
                var old = new OriginalPlacement(map, owner);
                for (int y = -1; y <= PlacementTests.H; y++)
                    for (int x = -1; x <= PlacementTests.W; x++)
                    {
                        var c = new MapPos(x, y);
                        foreach (int player in new[] { 0, 1 })
                        {
                            if (map.InMap(c))
                            {
                                uint flags = old.ComputeCellFlags(c, player);
                                Assert.Equal(flags, now.ComputeCellFlags(c, player));
                                flagsSeen.Add(flags);
                            }
                            foreach (int size in Masks)
                            {
                                bool expected = old.CanPlaceBuildingAt(size, c, player);
                                Assert.True(expected == now.CanPlaceBuildingAt(size, c, player), $"round {round}, {c}, player {player}, size {size:x}");
                                samples++;
                                if (expected) placeable++;
                            }
                            for (int k = 0; k < withArguments; k++)
                            {
                                int size = withArguments == Masks.Length ? Masks[k] : Masks[random.Next(Masks.Length)];
                                bool ignoreCentre = random.Next(2) == 0, allowBorder = random.Next(2) == 0;
                                int alt = random.Next(3) - 1;
                                Assert.True(old.CanPlaceBuildingAt(size, c, player, ignoreCentre, alt, allowBorder)
                                    == now.CanPlaceBuildingAt(size, c, player, ignoreCentre, alt, allowBorder),
                                    $"round {round}, {c}, player {player}, size {size:x}, centre {ignoreCentre}, alt {alt}, border {allowBorder}");
                                Assert.Equal(old.IsBuildingFootprintFree(size, c, player, ignoreCentre, alt, allowBorder),
                                    now.IsBuildingFootprintFree(size, c, player, ignoreCentre, alt, allowBorder));
                                var flag = HexGrid.Step(c, 1);
                                Assert.Equal(old.CanUseEntranceFlagCell(flag, player, size, allowBorder), now.CanUseEntranceFlagCell(flag, player, size, allowBorder));
                                samples++;
                            }
                        }
                    }
            }
        }
        output.WriteLine($"{samples} placement answers compared ({placeable} placeable), construction flags {string.Join(" ", flagsSeen.Order().Select(f => f.ToString("x")))}");
        Assert.Superset(new HashSet<uint> { 0, 3, 8, 0x20, 0x23, 0x27, 0x63, 0x67 }, flagsSeen);
        Assert.True(placeable > 1_000, $"{placeable} placeable");
    }

    /// <summary>
    /// Shipped maps after a stretch of computer play (streets, flags, sites and buildings of every class on the ground): the
    /// construction flags of every cell for every slot, and 40,000 random answers of <c>CanPlaceBuildingTypeAt</c> over every
    /// building type of the installation, random players, centre, second player and border, are the old code's. Skipped
    /// without a conversion.
    /// </summary>
    [Heavy]
    [Fact]
    public void TheEvaluatorAnswersAsTheOldCodeOnTheShippedMaps()
    {
        if (!MatchKit.Available) return;
        var types = MatchKit.Registry.Entries(BaseKinds.Building).Select(e => (BuildingDef)e.Definition!).ToList();
        Assert.Equal(new[] { 0, 4, 6, 7, 8, 0x10, 0x44, 0x46, 0x47 }, types.Select(t => t.Size).Distinct().Order());
        foreach (var (name, ticks) in new[] { ("MP_6P_ship_ahoi", 6000), ("MP_4P_sudden_frost", 6000), ("sp04_hayfield", 3000) })
        {
            var world = MatchKit.Build(MatchKit.Map(name));
            MatchKit.Host(world).Step(ticks);
            var map = world.System<MapSystem>();
            var old = new OriginalPlacement(map);
            var players = world.System<PlayerTable>().ActivePlayers.Select(p => p.Index).ToArray();
            long cells = 0, fits = 0, placeable = 0;
            for (int y = 0; y < map.Height; y++)
                for (int x = 0; x < map.Width; x++)
                    for (int p = 0; p < 8; p++)
                    {
                        var c = new MapPos(x, y);
                        uint flags = old.ComputeCellFlags(c, p);
                        Assert.True(flags == map.Query.ComputeCellFlags(c, p), $"{name} {c} player {p}");
                        Assert.Equal(flags, map.ConstructionFlagsAt(c, p));
                        cells++;
                        if ((flags & 0x1f) != 0) fits++;
                    }
            var random = new Random(name.Length);
            for (int i = 0; i < 40_000; i++)
            {
                var type = types[random.Next(types.Count)];
                var c = new MapPos(random.Next(-1, map.Width + 1), random.Next(-1, map.Height + 1));
                int player = random.Next(5) == 0 ? random.Next(-1, 8) : players[random.Next(players.Length)];
                bool ignoreCentre = random.Next(4) == 0, allowBorder = random.Next(3) == 0;
                int alt = random.Next(4) == 0 ? players[random.Next(players.Length)] : -1;
                bool expected = old.CanPlaceBuildingTypeAt(type, c, player, ignoreCentre, alt, allowBorder);
                Assert.True(expected == map.Query.CanPlaceBuildingTypeAt(type, c, player, ignoreCentre, alt, allowBorder),
                    $"{name} {type.Name} {c} player {player} centre {ignoreCentre} alt {alt} border {allowBorder}");
                if (expected) placeable++;
            }
            // a site anywhere near the players' own: the placeable answers the random draw rarely meets
            var owned = new List<(MapPos Cell, int Player)>();
            for (int y = 0; y < map.Height; y++)
                for (int x = 0; x < map.Width; x++)
                    if (map.TerritoryAt(new MapPos(x, y)) is >= 0 and var o) owned.Add((new MapPos(x, y), o));
            for (int i = 0; i < 40_000; i++)
            {
                var (c, player) = owned[random.Next(owned.Count)];
                var type = types[random.Next(types.Count)];
                bool expected = old.CanPlaceBuildingTypeAt(type, c, player);
                Assert.True(expected == map.Query.CanPlaceBuildingTypeAt(type, c, player), $"{name} {type.Name} {c} player {player}");
                if (expected) placeable++;
            }
            output.WriteLine($"{name} after {ticks} ticks: {cells} cell flags equal ({fits} with a class), 80000 type answers equal ({placeable} placeable)");
        }
    }

    /// <summary>
    /// The construction flags and the placement test allocate nothing, the old code's did not either.
    /// </summary>
    [Fact]
    public void TheEvaluatorAllocatesNothing()
    {
        var world = PlacementTests.Build();
        var map = world.System<MapSystem>();
        var old = new OriginalPlacement(map);
        var hut = (BuildingDef)world.Registry!.Get(BaseKinds.Building, "hut").Definition!;
        var hall = (BuildingDef)world.Registry!.Get(BaseKinds.Building, "hall").Definition!;
        uint Pass(Func<MapPos, uint> flags, Func<BuildingDef, MapPos, bool> place)
        {
            uint sum = 0;
            for (int y = 0; y < PlacementTests.H; y++)
                for (int x = 0; x < PlacementTests.W; x++)
                {
                    var c = new MapPos(x, y);
                    sum += flags(c) + (place(hut, c) ? 1u : 0) + (place(hall, c) ? 1u : 0);
                }
            return sum;
        }
        var q = map.Query;
        Func<MapPos, uint> newFlags = c => q.ComputeCellFlags(c, 0), oldFlags = c => old.ComputeCellFlags(c, 0);
        Func<BuildingDef, MapPos, bool> newPlace = (t, c) => q.CanPlaceBuildingTypeAt(t, c, 0), oldPlace = (t, c) => old.CanPlaceBuildingTypeAt(t, c, 0);
        uint expected = Pass(oldFlags, oldPlace);
        Assert.Equal(expected, Pass(newFlags, newPlace));
        long before = GC.GetAllocatedBytesForCurrentThread();
        Pass(oldFlags, oldPlace);
        long oldBytes = GC.GetAllocatedBytesForCurrentThread() - before;
        before = GC.GetAllocatedBytesForCurrentThread();
        for (int i = 0; i < 5; i++) Pass(newFlags, newPlace);
        long newBytes = GC.GetAllocatedBytesForCurrentThread() - before;
        before = GC.GetAllocatedBytesForCurrentThread();
        int cells = 0;
        foreach (var _ in map.PlacementClasses.Footprint(new MapPos(5, 5), 4)) cells++;
        Assert.Equal((0L, 0L, 0L, 4), (oldBytes, newBytes, GC.GetAllocatedBytesForCurrentThread() - before, cells));
    }

    /// <summary>
    /// The old code against the evaluator over one shipped map after computer play: a full pass of the construction flags for
    /// six slots, the placement test of every type on every owned cell, and of one type of each mask of the data four times
    /// over the owned cells; three seconds of both first, then nine pairs, each code first in every other pair. Runs only with
    /// <c>SADK_BENCH</c> set (in Release); prints the medians and the spread of each and asserts nothing (the timings of one
    /// process differ from the next by more than the codes do).
    /// </summary>
    [Fact]
    public void TheEvaluatorIsTimedAgainstTheOldCode()
    {
        if (Environment.GetEnvironmentVariable("SADK_BENCH") is null || !MatchKit.Available) return;
        var world = MatchKit.Build(MatchKit.Map("MP_6P_ship_ahoi"));
        MatchKit.Host(world).Step(6000);
        var map = world.System<MapSystem>();
        var old = new OriginalPlacement(map);
        var q = map.Query;
        var types = MatchKit.Registry.Entries(BaseKinds.Building).Select(e => (BuildingDef)e.Definition!).ToArray();
        var owned = new List<(MapPos, int)>();
        for (int y = 0; y < map.Height; y++)
            for (int x = 0; x < map.Width; x++)
                if (map.TerritoryAt(new MapPos(x, y)) is >= 0 and var o) owned.Add((new MapPos(x, y), o));
        long FlagsPass(bool newCode)
        {
            var sw = Stopwatch.StartNew();
            uint sum = 0;
            for (int p = 0; p < 6; p++)
                for (int y = 0; y < map.Height; y++)
                    for (int x = 0; x < map.Width; x++)
                        sum += newCode ? q.ComputeCellFlags(new MapPos(x, y), p) : old.ComputeCellFlags(new MapPos(x, y), p);
            GC.KeepAlive(sum);
            return sw.ElapsedTicks;
        }
        long TypesPass(bool newCode)
        {
            var sw = Stopwatch.StartNew();
            int n = 0;
            foreach (var (c, p) in owned)
                foreach (var t in types)
                    if (newCode ? q.CanPlaceBuildingTypeAt(t, c, p) : old.CanPlaceBuildingTypeAt(t, c, p)) n++;
            GC.KeepAlive(n);
            return sw.ElapsedTicks;
        }
        // one type of each mask of the data, over every owned cell
        Func<bool, long> MaskPass(int size)
        {
            var t = types.First(d => d.Size == size);
            return newCode =>
            {
                var sw = Stopwatch.StartNew();
                int n = 0;
                for (int k = 0; k < 4; k++)
                    foreach (var (c, p) in owned)
                        if (newCode ? q.CanPlaceBuildingTypeAt(t, c, p) : old.CanPlaceBuildingTypeAt(t, c, p)) n++;
                GC.KeepAlive(n);
                return sw.ElapsedTicks;
            };
        }
        var passes = new List<(string, Func<bool, long>)> { ("construction flags", FlagsPass), ("type placement", TypesPass) };
        foreach (int size in new[] { 7, 6, 4, 8, 0x10, 0x47, 0x44 }) passes.Add(($"mask {size:x}", MaskPass(size)));
        foreach (var (what, pass) in passes)
        {
            // three seconds of both, so the tiered compiler has optimised the old code's copy here as it has the evaluator, which
            // the stretch of play before ran hot
            var warm = Stopwatch.StartNew();
            while (warm.ElapsedMilliseconds < 3000)
            {
                pass(false);
                pass(true);
            }
            var oldRuns = new List<double>();
            var newRuns = new List<double>();
            // alternating, and each code first in every other pair, so neither profits from the other's warm caches
            for (int run = 0; run < 9; run++)
                foreach (bool newCode in run % 2 == 0 ? new[] { false, true } : new[] { true, false })
                    (newCode ? newRuns : oldRuns).Add(pass(newCode) * 1000.0 / Stopwatch.Frequency);
            double Median(List<double> r) => r.Order().ElementAt(r.Count / 2);
            output.WriteLine($"{what}: old {Median(oldRuns):F2} ms ({oldRuns.Min():F2}..{oldRuns.Max():F2}), new {Median(newRuns):F2} ms " +
                $"({newRuns.Min():F2}..{newRuns.Max():F2}), new/old {Median(newRuns) / Median(oldRuns):F3}; runs old {string.Join(" ", oldRuns.Select(r => r.ToString("F2")))}, " +
                $"new {string.Join(" ", newRuns.Select(r => r.ToString("F2")))}");
        }
    }

    // ── A mod's class ─────────────────────────────────────────────────────────────────────────────────────────────────

    static SimulationCatalog WithTerrace() => MatchKit.Catalog(SimulationSource.Of("test", typeof(SimTestTypes.TerracePlot)));

    [Fact]
    public void AModsClassIsResolvedAfterTheBaseGamesAndABaseNumberIsRefused()
    {
        var classes = PlacementClassSet.Resolve(WithTerrace().Named);
        var terrace = classes.Named(SimTestTypes.TerracePlot.Name)!;
        Assert.Equal((6, 7, 0x80u, 0x80u, -1), (classes.All.Count, terrace.Id, terrace.Bit, terrace.Plot, terrace.Probe));
        Assert.Equal(0x9fu, classes.ClassBits);
        Assert.Same(terrace, classes.ClassOf(0x80));
        Assert.Equal(0, classes.ClassOf(0x87).Id);                  // the lowest class of a mask
        Assert.True(PlacementClassSet.FitsFlags(0xa0, 0x80));
        Assert.False(PlacementClassSet.FitsFlags(0x27, 0x80));
        var refused = Assert.Throws<InvalidOperationException>(() =>
            PlacementClassSet.Resolve(MatchKit.Catalog(SimulationSource.Of("test", typeof(SimTestTypes.TakenIdPlot))).Named));
        Assert.Contains("share the id 2", refused.Message);
    }

    /// <summary>
    /// A building of the mod's terrace class (size 0x80): its plot joins the construction flags beside the probe's, also where a
    /// slope refuses every class of the original; it is placed on its two cells, blocks them, and a save and its load keep the
    /// state, the flags and the blocking; removed after the load, it frees both cells.
    /// </summary>
    [Fact]
    public void AModsClassIsPlacedAndKeptThroughASave()
    {
        var types = PlacementTests.Types(h =>
        {
            h.Create("terraceHouse", "bp_create", "00000206");
            h.Call("bp_setSize", G("terraceHouse"), 0x80);
            h.Call("tp_addBuilding", G("bavarians"), G("terraceHouse"));
        });
        var catalog = WithTerrace();
        var world = PlacementTests.Build(types, catalog: catalog);
        var map = world.System<MapSystem>();
        var village = world.System<VillageSystem>();
        var open = new MapPos(13, 12);
        Assert.Equal(7u | 0x80 | 0x20 | 0x40, map.ConstructionFlagsAt(open, 0));
        // a steep neighbour: no class of the original fits, the terrace does
        var steep = new MapPos(12, 14);
        map.SetHeight(HexGrid.Step(steep, 0).SampleVertex, 3000);
        map.RecomputeConstruction(new GridRect(steep.X, steep.Y, steep.X, steep.Y));
        Assert.Equal(0x80u | 0x20, map.ConstructionFlagsAt(steep, 0));
        Assert.Equal(0x80u | 0x20, new OriginalPlacement(map).ComputeCellFlags(steep, 0) | 0x80);
        var terrace = world.Registry!.Get(BaseKinds.Building, "terraceHouse");
        Assert.True(map.Query.CanPlaceBuildingTypeAt((BuildingDef)terrace.Definition!, steep, 0));
        var b = village.PlaceBuilding(world.System<PlayerTable>()[0], terrace, steep);
        var cells = new[] { steep, HexGrid.Step(steep, 3) };
        Assert.Equal(cells, b.FootprintCells);
        Assert.All(cells, c => Assert.True(map.HasBits(c, GridBits.Building)));
        Assert.False(map.HasBits(HexGrid.Step(steep, 0), GridBits.Building));
        var host = MatchKit.Host(world);
        host.Step(30);
        var save = SaveGame.Parse(host.Save(), world.Registry!);
        var loaded = World.Load(catalog, world.Registry!, save);
        Assert.Equal(world.ComputeStateHashes(), loaded.ComputeStateHashes());
        var loadedMap = loaded.System<MapSystem>();
        for (int y = 0; y < PlacementTests.H; y++)
            for (int x = 0; x < PlacementTests.W; x++)
                Assert.Equal(map.ConstructionFlagsAt(new MapPos(x, y), 0), loadedMap.ConstructionFlagsAt(new MapPos(x, y), 0));
        var again = loaded.System<VillageSystem>().ById(b.Id)!;
        Assert.Equal(cells, again.FootprintCells);
        loaded.System<VillageSystem>().RemoveBuilding(again, spill: false);
        Assert.All(cells, c => Assert.False(loadedMap.HasBits(c, GridBits.Building)));
    }
}
