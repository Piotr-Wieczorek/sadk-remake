using Core.Game;
using Core.Game.Map;
using Core.Game.Net;
using Core.Game.Village;
using Sadk.Engine.Content;
using Sadk.Engine.Simulation;
using Sadk.Formats.Map;
using Sadk.Session;
using Sadk.Tests.Base;
using static Sadk.Tests.Base.PropertiesHarness;
using Cell = Sadk.Formats.Map.Cell;

namespace Sadk.Tests.Simulation;

/// <summary>
/// The placement core (village-buildings.md §3.1..§3.4, map-resources.md §3.4..§3.6, streets-transport.md §3.1): the
/// predicates on a flat fixture map owned by a start castle, the footprints, the levelling, the territory owner rule, the
/// ids of a placement, the command 0x20002, then the start of every shipped free-game map.
/// </summary>
public sealed class PlacementTests
{
    internal const int W = 24, H = 24;
    static readonly MapPos Start = new(8, 10);

    internal static PropertiesHarness Types(Action<PropertiesHarness>? more = null)
    {
        var h = new PropertiesHarness();
        h.Create("plank", "gp_create", "00000301");
        h.Create("stone", "gp_create", "00000302");
        h.Create("bavarians", "tp_create", "00000101");
        h.Call("tp_setName", G("bavarians"), "Bavarian");
        h.Call("tp_addBonusResources", G("bavarians"), G("plank"), 2);
        h.Create("castle", "bp_create", "00000201");
        h.Call("bp_setSize", G("castle"), 4);
        h.Call("bp_setDepot", G("castle"), 1);
        h.Call("bp_setCasern", G("castle"), true);
        h.Call("bp_setTerritoryBuilding", G("castle"), true);
        h.Call("bp_setTerritoryRange", G("castle"), 9);
        h.Call("bp_setExploreRadius", G("castle"), 12);
        h.Call("bp_setWorkerLimit", G("castle"), 0);
        h.Call("bp_setConstructionTime", G("castle"), -1);
        h.Create("hut", "bp_create", "00000202");
        h.Call("bp_setSize", G("hut"), 7);
        h.Call("bp_addFrameCost", G("hut"), G("plank"), 2);
        h.Call("bp_addCost", G("hut"), G("stone"), 1);
        h.Call("bp_addCost", G("hut"), G("plank"), 1);
        h.Create("tower", "bp_create", "00000203");
        h.Call("bp_setSize", G("tower"), 7 | 0x40);
        h.Create("hall", "bp_create", "00000204");
        h.Call("bp_setSize", G("hall"), 4);
        h.Create("tribeLarge", "bp_create", "00000205");
        h.Call("bp_setSize", G("tribeLarge"), 4);
        h.Call("bp_setDoorOffsetDirection", G("tribeLarge"), G("bavarians"), 4);
        foreach (var b in new[] { "castle", "hut", "tower", "hall", "tribeLarge" }) h.Call("tp_addBuilding", G("bavarians"), G(b));
        more?.Invoke(h);
        h.Registry.Freeze();
        return h;
    }

    /// <summary>
    /// A flat map: every cell buildable ground, every height 0, no owner; one start position.
    /// </summary>
    internal static S2mMap Fixture(Action<S2mMap>? edit = null)
    {
        var m = new S2mMap
        {
            Width = W, Height = H, VertexWidth = 4 * W + 1, VertexHeight = 4 * H + 1, UidCounter = 1000, MinHeight = -100,
        };
        m.Heights = new int[m.VertexWidth * m.VertexHeight];
        m.Patterns = new int[W * H];
        m.GridStates = Enumerable.Repeat(GridBits.Buildable, W * H).ToArray();
        m.GroundResources = Enumerable.Repeat(new GroundResource(0, -1), W * H).ToArray();
        m.Territory = Enumerable.Repeat(-1, W * H).ToArray();
        m.Exploration = Enumerable.Range(0, 8).Select(_ => new byte[W * H]).ToArray();
        m.Continent = Enumerable.Repeat(-1, W * H).ToArray();
        m.Info.Name = "fixture";
        m.Info.Width = W;
        m.Info.Height = H;
        m.Info.StartPositions.Add(new Cell(Start.X, Start.Y));
        for (int i = 0; i < 8; i++) { m.Info.Players[i] = (-1, i, -1, 0); m.Info.PlayerNames[i] = "COMPUTER"; }
        m.Info.InitialGoods[0x101] = new List<(int, int)> { (0x301, 5), (0x302, 4) };
        edit?.Invoke(m);
        return m;
    }

    internal static World Build(PropertiesHarness? types = null, S2mMap? map = null, int startResources = 2, SimulationCatalog? catalog = null) =>
        new(catalog ?? MatchKit.Catalog(), new MatchSetup
        {
            Map = new MapRef("maps/fixture.sadkmap", ""), StartResources = startResources,
            Slots = Enumerable.Range(0, 8).Select(i => i == 0 ? new MatchSlot(SlotKind.LocalHuman, 0x101, Name: "p0") : new MatchSlot(Colour: i)).ToArray(),
        }, new WorldInputs((types ?? Types()).Registry, map ?? Fixture()));

    static BuildingDef Def(World w, string key) => (BuildingDef)w.Registry!.Get(BaseKinds.Building, key).Definition;

    [Fact]
    public void TheStartCastleIsPlacedCompletedWithItsFlagTerritoryAndStock()
    {
        var world = Build(startResources: 1);
        var village = world.System<VillageSystem>();
        var map = world.System<MapSystem>();
        var castle = Assert.Single(village.Buildings);
        Assert.Equal((new EntityId(1000), Start, "castle"), (castle.Id, castle.Cell, castle.Type!.Key));
        Assert.False(castle.UnderConstruction);
        Assert.True(castle.TerritoryActive);
        Assert.Equal(1, castle.SoldierKind);                     // completed before its territory was active, no soldier stocked
        // the ids: building, flag, the flag's two net continents
        var flag = world.System<StreetNetSystem>().FlagById(castle.EntranceFlag)!;
        Assert.Equal((new EntityId(1001), HexGrid.Step(Start, 1), new EntityId(1002), new EntityId(1003)),
            (flag.Id, flag.Cell, flag.NetContinent(0), flag.NetContinent(1)));
        Assert.Equal(castle.Id, flag.Building);
        Assert.Equal(1004ul, world.Ids.Next);
        Assert.Equal(castle.Id, map.ObjectAt(Start, CellLayer.Building));
        Assert.Equal(flag.Id, map.ObjectAt(flag.Cell, CellLayer.Flag));
        // blocking: 0x1 on the anchor, 0x100 on the four footprint cells
        Assert.True(map.HasBits(Start, GridBits.Blocked));
        Assert.All(PlacementClassSet.Base.Footprint(Start, 4), c => Assert.True(map.HasBits(c, GridBits.Building)));
        // territory: the spiral of radius 9, its outer ring the border
        int owned = map.Territory.ToArray().Count(o => o == 0);
        Assert.Equal(HexGrid.Spiral(Start, 9).Count(map.InMap), owned);
        Assert.All(HexGrid.Ring(Start, 9).Where(map.InMap), c => Assert.True(map.HasBits(c, GridBits.Border), $"{c}"));
        Assert.False(map.HasBits(HexGrid.Step(Start, 0, 8), GridBits.Border));
        // the sight of 12 (more than the range of 9)
        Assert.True(map.IsExplored(HexGrid.Step(Start, 0, 12), 0));
        // the stock: the map's goods for the tribe plus the bonus (start resources 1), recounted into the player's stock
        var plank = world.Registry!.Get(BaseKinds.Good, "plank");
        Assert.Equal(7, castle.OutputStock.GetCount(plank));
        Assert.Equal(7, world.System<PlayerTable>()[0].Stock.CountOf(0x301));
        Assert.Equal(4, world.System<PlayerTable>()[0].Stock.CountOf(0x302));
        // the construction flags of the first pass: the castle's cells hold none, an open owned cell holds a large site
        Assert.Equal(0u, map.ConstructionFlagsAt(Start, 0));
        Assert.Equal(7u | 0x20 | 0x40, map.ConstructionFlagsAt(new MapPos(13, 12), 0));
        Assert.Equal(0u, map.ConstructionFlagsAt(new MapPos(20, 2), 0));            // not owned
        var events = world.TakeEvents();
        Assert.Contains(events, e => e is BuildingCompleted c && c.Id == castle.Id);
        var added = Assert.Single(events.OfType<BuildingAdded>());
        Assert.Equal((0f, 0f, AddReason.Placed), (added.RemainingA, added.RemainingB, added.Reason));
        Assert.Contains(events, e => e is MapChanged { Player: 0 } c && c.Layer == MapLayer.ConstructionFlags);
    }

    [Fact]
    public void FootprintsAreOneCellOrTheAnchorAndItsWestSouthWestAndSouthEastNeighbours()
    {
        foreach (int size in new[] { 1, 2, 6, 7, 8, 0x10, 0x47 })
            Assert.Equal(new[] { new MapPos(5, 5) }, PlacementClassSet.Base.Footprint(new MapPos(5, 5), size));
        // odd row: 3 (−1, 0), then 5 (+1, +1) from an odd row... each step from the cell before
        Assert.Equal(new[] { new MapPos(5, 5), new MapPos(4, 5), new MapPos(5, 6), new MapPos(6, 6) }, PlacementClassSet.Base.Footprint(new MapPos(5, 5), 4));
        Assert.Equal(new[] { new MapPos(5, 4), new MapPos(4, 4), new MapPos(4, 5), new MapPos(5, 5) }, PlacementClassSet.Base.Footprint(new MapPos(5, 4), 0x44));
    }

    [Fact]
    public void EachPlacementRuleRefusesInTheOriginalsTerms()
    {
        var world = Build();
        var map = world.System<MapSystem>();
        var q = map.Query;
        var t = new MapPos(12, 10);                    // four cells east of the castle: owned, open
        Assert.True(q.CanPlaceBuildingAt(7, t, 0));
        // 1: the owner
        Assert.False(q.CanPlaceBuildingAt(7, t, 1));
        Assert.False(q.CanPlaceBuildingAt(7, new MapPos(20, 20), 0));
        // 2: a military type keeps 4 cells away from a territory building (the castle is 4 away, then 5)
        Assert.False(q.CanPlaceBuildingAt(7 | 0x40, t, 0));
        Assert.True(q.CanPlaceBuildingAt(7 | 0x40, new MapPos(13, 10), 0));
        // 3: the entrance flag cell needs buildable ground (a mine's the mining bit), and no flag next to it
        var flagCell = HexGrid.Step(t, 1);
        map.ClearBits(flagCell, GridBits.Buildable);
        Assert.False(q.CanPlaceBuildingAt(7, t, 0));
        map.SetBits(flagCell, GridBits.Buildable);
        world.System<StreetNetSystem>().LogicPlaceFlag(0, HexGrid.Step(flagCell, 0));
        Assert.False(q.CanPlaceBuildingAt(7, t, 0));
        // 4: no logic object on a neighbour
        var t2 = new MapPos(12, 13);
        Assert.True(q.CanPlaceBuildingAt(7, t2, 0));
        map.SetBits(HexGrid.Step(t2, 3), GridBits.LogicObject);
        Assert.False(q.CanPlaceBuildingAt(7, t2, 0));
        map.ClearBits(HexGrid.Step(t2, 3), GridBits.LogicObject);
        // 5: a small type skips a steep neighbour that is water, a medium one (rule 9) does not
        var steep = HexGrid.Step(t2, 0);
        map.SetHeight(steep.SampleVertex, 3000);
        Assert.False(q.CanPlaceBuildingAt(7, t2, 0));
        map.SetBits(steep, GridBits.Water);
        Assert.True(q.CanPlaceBuildingAt(7, t2, 0));
        Assert.False(q.CanPlaceBuildingAt(6, t2, 0));
        map.SetHeight(steep.SampleVertex, 0);
        map.ClearBits(steep, GridBits.Water);
        // 6: a mine needs the mining bit on the anchor and its flag cell, nothing else
        Assert.False(q.CanPlaceBuildingAt(8, t2, 0));
        map.SetBits(t2, GridBits.Mining);
        map.SetBits(HexGrid.Step(t2, 1), GridBits.Mining);
        Assert.True(q.CanPlaceBuildingAt(8, t2, 0));
        map.ClearBits(t2, GridBits.Mining);
        map.ClearBits(HexGrid.Step(t2, 1), GridBits.Mining);
        // 7: a deposit on a footprint cell
        var large = new MapPos(13, 12);
        Assert.True(q.CanPlaceBuildingAt(4, large, 0));
        map.SetBits(HexGrid.Step(large, 3), GridBits.Deposit);
        Assert.False(q.CanPlaceBuildingAt(4, large, 0));
        Assert.True(q.CanPlaceBuildingAt(7, large, 0));          // the small footprint is the anchor alone
        map.ClearBits(HexGrid.Step(large, 3), GridBits.Deposit);
        // 9: outside the map within radius 2 fails a medium type; a small one (rule 5 skips out-of-map cells) does not
        var edge = new MapPos(1, 10);
        Assert.True(q.CanPlaceBuildingAt(7, edge, 0));
        Assert.False(q.CanPlaceBuildingAt(6, edge, 0));
    }

    /// <summary>
    /// The construction flags share between the five sizes what does not depend on the size, and read the cells around a cell row
    /// by row: on random ground with buildings and flags they are what the rules say asked one size at a time along the spiral
    /// (S 00675610, S 0052dc30, S 00675f40).
    /// </summary>
    [Fact]
    public void TheConstructionFlagsAreWhatEachSizeAsksOnItsOwn()
    {
        uint[] someBits = { GridBits.Blocked, GridBits.Street, GridBits.Water, GridBits.Shore, GridBits.Mining, GridBits.Border, GridBits.Cliff,
            GridBits.Deposit, GridBits.Building, GridBits.LogicObject, GridBits.Harbour, GridBits.ShipTile, GridBits.ShipGround };
        var seen = new HashSet<uint>();
        for (int round = 0; round < 12; round++)
        {
            var random = new Random(300 + round);
            var world = Build();
            var map = world.System<MapSystem>();
            var village = world.System<VillageSystem>();
            var q = map.Query;
            foreach (var type in new[] { "hut", "tower", "hall" })
                village.PlaceBuilding(world.System<PlayerTable>()[0], world.Registry!.Get(BaseKinds.Building, type), new MapPos(random.Next(3, 16), random.Next(3, 18)));
            for (int i = 0; i < 4; i++) world.System<StreetNetSystem>().LogicPlaceFlag(0, new MapPos(random.Next(2, 18), random.Next(2, 20)));
            for (int y = 0; y < H && round % 3 == 2; y++)           // mountain in the east
                for (int x = 12; x < W; x++)
                {
                    map.SetBits(new MapPos(x, y), GridBits.Mining);
                    map.ClearBits(new MapPos(x, y), GridBits.Buildable);
                }
            for (int i = 0; i < 25 * round; i++)
            {
                var c = new MapPos(random.Next(W), random.Next(H));
                if (random.Next(4) == 0) map.ClearBits(c, GridBits.Buildable);
                else map.SetBits(c, someBits[random.Next(someBits.Length)]);
            }
            for (int y = 0; y < H && round % 2 == 1; y++)
                for (int x = 0; x < W; x++) map.SetHeight(new MapPos(x, y).SampleVertex, random.Next(500 * round));
            for (int y = 0; y < H; y++)
                for (int x = 0; x < W; x++)
                {
                    var c = new MapPos(x, y);
                    var around = HexGrid.Spiral(c, 2).Where(map.InMap).ToList();
                    Assert.Equal(around.Sum(n => Math.Max(map.SampleHeight(n), map.WaterLevel)) / around.Count, map.AverageHeightInRadius(c, 2));
                    bool open = !HexGrid.Spiral(c, 4).Where(map.InMap).Any(n => village.BuildingAt(n) is { Definition.Military.TerritoryRange: > 0 });
                    Assert.Equal(open, q.HasNoTerritoryBuildingWithinRadius4(c));
                    uint flags = 0;
                    if (map.TerritoryAt(c) == 0)
                    {
                        foreach (var (size, value) in new[] { (4, 7u), (2, 3u), (1, 1u), (8, 8u), (0x10, 0x10u) })
                            if (flags == 0 && q.CanPlaceBuildingAt(size, c, 0)) flags = value;
                        if (q.CanPlaceFlagAt(c, 0)) flags += 0x20;
                    }
                    if ((flags & 1) != 0 && open) flags += 0x40;
                    Assert.Equal(flags, q.ComputeCellFlags(c, 0));
                    seen.Add(flags & 0x1f);
                }
        }
        Assert.Superset(new HashSet<uint> { 0, 1, 3, 7, 8 }, seen);
    }

    /// <summary>
    /// Rule 8: the slope of a large type is tested on hex ring 3, but the walk starts on the corner three steps in direction
    /// 4 and ends on it untested, so a steep corner passes while the same slope on the next ring cell fails.
    /// </summary>
    [Fact]
    public void TheLargeSlopeTestSkipsTheRingThreeCorner()
    {
        var world = Build();
        var map = world.System<MapSystem>();
        var q = map.Query;
        var large = new MapPos(13, 12);
        Assert.True(q.CanPlaceBuildingAt(4, large, 0));
        var corner = HexGrid.Step(large, 4, 3);
        map.SetHeight(corner.SampleVertex, 3000);
        Assert.True(q.CanPlaceBuildingAt(4, large, 0));
        map.SetHeight(corner.SampleVertex, 0);
        foreach (var other in HexGrid.Ring(large, 3).Where(c => c != corner))
        {
            map.SetHeight(other.SampleVertex, 3000);
            Assert.False(q.CanPlaceBuildingAt(4, large, 0), $"{other}");
            map.SetHeight(other.SampleVertex, 0);
        }
        // a small type does not look at ring 3
        map.SetHeight(HexGrid.Step(corner, 0).SampleVertex, 3000);
        Assert.True(q.CanPlaceBuildingAt(7, large, 0));
        // nor may a large type stand within 2 of another large building's anchor
        map.SetHeight(HexGrid.Step(corner, 0).SampleVertex, 0);
        Assert.False(q.CanPlaceBuildingAt(4, HexGrid.Step(Start, 0, 2), 0));
    }

    /// <summary>
    /// <c>SmoothElevationRing3</c> S 00673910 averages, for each ring vertex, the vertices a second walker meets stepping once in
    /// each direction 0..5 from it, not its six neighbours: a raised true neighbour that the walker misses changes nothing.
    /// </summary>
    [Fact]
    public void TheRingSmoothingWalksTheBinarysHexagon()
    {
        var world = Build();
        var map = world.System<MapSystem>();
        var v = new FinePos(60, 60);
        var firstRing = HexGrid.Step(HexGrid.Step(v, 4, 3), 0);          // the first ring vertex visited
        Assert.Equal(new FinePos(59, 63), firstRing);
        // (59, 64) is a neighbour of (59, 63) (direction 4 from an odd row) at distance 4 from v: outside the disk and the ring
        var missed = HexGrid.Step(firstRing, 4);
        Assert.Equal(4, HexGrid.Distance(v, missed));
        map.SetHeight(missed, 600);
        map.LevelVertexDisk(v, 0);
        Assert.Equal(0, map.HeightAt(firstRing));
        // (60, 63) is on the walker's path (direction 0): raised, it gives the ring vertex a sixth of itself
        map.SetHeight(new FinePos(60, 63), 600);
        map.LevelVertexDisk(v, 0);
        Assert.Equal(100, map.HeightAt(firstRing));
    }

    /// <summary>
    /// Bulldozing levels the anchor to the average of radius 2, then (size 4 only, ground still uneven) the neighbours to the
    /// anchor's height in the directions 4, 5, 0, 1, 2, 3; the smoothing is sequential, so the order shows in the heights.
    /// </summary>
    [Fact]
    public void LevellingRunsInTheOriginalsOrder()
    {
        static S2mMap Hilly() => Fixture(m =>
        {
            for (int i = 0; i < m.Heights.Length; i++) m.Heights[i] = (i * 7919 % 1201) - 300;
        });
        var anchor = new MapPos(13, 15);
        var placed = Build(map: Hilly());
        var village = placed.System<VillageSystem>();
        var players = placed.System<PlayerTable>();
        placed.MapBatch.Begin();
        village.PlaceBuilding(players[0], placed.Registry!.Get(BaseKinds.Building, "hall"), anchor);
        placed.MapBatch.End();

        int[] Manual(int[] order)
        {
            var w = Build(map: Hilly());
            var m = w.System<MapSystem>();
            m.LevelCellToAverageHeight(anchor, 2);
            foreach (int dir in order) m.LevelCellToCellHeight(HexGrid.Step(anchor, dir), anchor);
            m.FlattenAroundCell(HexGrid.Step(anchor, 1));
            return m.Heights.ToArray();
        }
        var expected = Manual(new[] { 4, 5, 0, 1, 2, 3 });
        Assert.Equal(expected, placed.System<MapSystem>().Heights.ToArray());
        Assert.NotEqual(expected, Manual(new[] { 0, 1, 2, 3, 4, 5 }));
        // the anchor and its neighbours stand level
        var map = placed.System<MapSystem>();
        Assert.All(HexGrid.Neighbours(anchor).Where(c => c != HexGrid.Step(anchor, 1)), c => Assert.Equal(map.SampleHeight(anchor), map.SampleHeight(c)));
    }

    [Fact]
    public void TheTerritoryOwnerRule()
    {
        var c = new MapPos(10, 10);
        // nearer than 3: the first source in list order, whatever the influence
        Assert.Equal(3, MapSystem.ComputeCellOwner(c, new[] { new TerritorySource(HexGrid.Step(c, 0, 2), 3, 1), new TerritorySource(c, 1, 20) }));
        // otherwise the largest r / d² (r doubled below 5): 9 / 16 · 2 beats 11 / 36
        Assert.Equal(2, MapSystem.ComputeCellOwner(c, new[] { new TerritorySource(HexGrid.Step(c, 0, 6), 5, 11), new TerritorySource(HexGrid.Step(c, 3, 4), 2, 9) }));
        // equal influence: the lower player index
        Assert.Equal(1, MapSystem.ComputeCellOwner(c, new[] { new TerritorySource(HexGrid.Step(c, 0, 5), 4, 9), new TerritorySource(HexGrid.Step(c, 3, 5), 1, 9) }));
        // out of reach: nobody
        Assert.Equal(-1, MapSystem.ComputeCellOwner(c, new[] { new TerritorySource(HexGrid.Step(c, 0, 10), 0, 9) }));
        // exactly at the radius still counts
        Assert.Equal(0, MapSystem.ComputeCellOwner(c, new[] { new TerritorySource(HexGrid.Step(c, 0, 9), 0, 9) }));
    }

    [Fact]
    public void TheCommandPlacesASiteWithItsFlagAndContinentsOrNothing()
    {
        var world = Build();
        world.TakeEvents();
        var t = new MapPos(12, 13);
        ulong next = world.Ids.Next;
        uint before = world.ComputeStateHash();
        // refused: not the sender's territory, an unknown type, no slot
        Assert.False(world.Execute(new PlaceBuilding(0x202, 20, 20), 0).Accepted);
        Assert.False(world.Execute(new PlaceBuilding(0x999, t.X, t.Y), 0).Accepted);
        Assert.False(world.Execute(new PlaceBuilding(0x202, t.X, t.Y), 9).Accepted);
        Assert.Equal(before, world.ComputeStateHash());
        Assert.Equal(next, world.Ids.Next);
        world.TakeEvents();

        Assert.True(world.Execute(new PlaceBuilding(0x202, t.X, t.Y), 0).Accepted);
        var site = world.System<VillageSystem>().BuildingAt(t)!;
        Assert.Equal(new EntityId((long)next), site.Id);
        var flag = world.System<StreetNetSystem>().FlagById(site.EntranceFlag)!;
        Assert.Equal((new EntityId((long)next + 1), new EntityId((long)next + 2), new EntityId((long)next + 3)), (flag.Id, flag.NetContinent(0), flag.NetContinent(1)));
        Assert.Equal(next + 4, world.Ids.Next);
        Assert.True(site.UnderConstruction);
        Assert.Equal((1f, 1f), (site.Construction.RemainingA, site.Construction.RemainingB));
        // one request per unit, frame cost first
        Assert.Equal(new[] { "plank", "plank", "stone", "plank" }, site.NeedGoods.Select(g => g.Key));
        Assert.False(site.TerritoryActive);                     // a worker type is not occupied as a site
        var events = world.TakeEvents();
        Assert.Equal(new[] { EntityKind.Building, EntityKind.Flag }, events.OfType<EntityAdded>().Select(e => e.Kind));
        Assert.Equal((1f, 1f), events.OfType<BuildingAdded>().Select(b => (b.RemainingA, b.RemainingB)).Single());
        Assert.Contains(events, e => e is CommandResolved { Result.Accepted: true });
        // the cell is taken now, and its construction flags say so
        var map = world.System<MapSystem>();
        Assert.Equal(0u, map.ConstructionFlagsAt(t, 0) & 0x1f);
        Assert.False(world.Execute(new PlaceBuilding(0x202, t.X, t.Y), 0).Accepted);
    }

    [Fact]
    public void AnExistingOwnFlagIsReusedAndDrawsNoIds()
    {
        var world = Build();
        var net = world.System<StreetNetSystem>();
        var t = new MapPos(12, 13);
        var flag = net.LogicPlaceFlag(0, HexGrid.Step(t, 1));
        ulong next = world.Ids.Next;
        Assert.True(world.Execute(new PlaceBuilding(0x202, t.X, t.Y), 0).Accepted);
        Assert.Equal(next + 1, world.Ids.Next);
        Assert.Equal(flag.Id, world.System<VillageSystem>().BuildingAt(t)!.EntranceFlag);
        Assert.Single(net.FlagsOf(0), f => f.Cell == flag.Cell);
    }

    [Fact]
    public void TheDoorDirectionMovesTheEntranceButNotTheFlag()
    {
        var world = Build();
        var t = new MapPos(13, 12);
        Assert.True(world.Execute(new PlaceBuilding(0x205, t.X, t.Y), 0).Accepted);
        var b = world.System<VillageSystem>().BuildingAt(t)!;
        Assert.Equal(HexGrid.Step(t, 4), b.Entrance);
        Assert.Equal(HexGrid.Step(t, 1), world.System<StreetNetSystem>().FlagById(b.EntranceFlag)!.Cell);
        Assert.True(world.Execute(new PlaceBuilding(0x202, 12, 10), 0).Accepted);
        Assert.Equal(new MapPos(12, 10), world.System<VillageSystem>().BuildingAt(new MapPos(12, 10))!.Entrance);
    }

    // ── The shipped maps ────────────────────────────────────────────────────────────────────────────────────────

    /// <summary>
    /// Every shipped free-game map: a castle for every active slot, completed, with its flag, a territory of its own and
    /// construction flags on owned cells only; no warning; and two builds agree.
    /// </summary>
    [Heavy]
    [Fact]
    public void EveryFreeGameMapStartsWithItsCastlesAndConstructionFlags()
    {
        if (!MatchKit.Available) return;
        foreach (var name in MatchKit.FreeGameMaps)
        {
            var loaded = MatchKit.Map(name);
            var world = MatchKit.Build(loaded);
            Assert.True(world.BuildWarnings.Count == 0, $"{name}: {string.Join("; ", world.BuildWarnings)}");
            var players = world.System<PlayerTable>().ActivePlayers.ToList();
            var village = world.System<VillageSystem>();
            var map = world.System<MapSystem>();
            Assert.Equal(players.Select(p => p.Index), village.Buildings.Select(b => b.Owner));
            foreach (var b in village.Buildings)
            {
                Assert.False(b.UnderConstruction, name);
                Assert.True(b.Definition.Depot && b.Definition.Military.TerritoryBuilding, name);
                Assert.True(b.EntranceFlag.IsValid, name);
                Assert.True(b.TerritoryActive, name);
                Assert.Equal(b.Owner, map.TerritoryAt(b.Cell));
            }
            foreach (var p in players)
            {
                int owned = 0, buildable = 0;
                for (int y = 0; y < map.Height; y++)
                    for (int x = 0; x < map.Width; x++)
                    {
                        var c = new MapPos(x, y);
                        uint f = map.ConstructionFlagsAt(c, p.Index);
                        if (map.TerritoryAt(c) == p.Index) owned++;
                        else Assert.True(f == 0, $"{name}: player {p.Index} has flags {f:x} on {c}, not owned");
                        if ((f & 0x1f) != 0) buildable++;
                    }
                Assert.True(owned > 200, $"{name}: player {p.Index} owns {owned}");
                Assert.True(buildable > 10, $"{name}: player {p.Index} can build on {buildable}");
                Assert.True(p.Stock.TotalUnits > 0, $"{name}: player {p.Index} has no stock");
            }
            var again = MatchKit.Build(MatchKit.Map(name));
            Assert.Equal(world.ComputeStateHash(), again.ComputeStateHash());
        }
    }

    /// <summary>
    /// A session that places a building replays to the same net tick checksums, and two runs agree.
    /// </summary>
    [Fact]
    public void APlacementReplaysToTheSameChecksums()
    {
        if (!MatchKit.Available) return;
        var loaded = MatchKit.Map("MP_2P_steinfjord");
        var world = MatchKit.Build(loaded);
        var map = world.System<MapSystem>();
        var tribe = world.System<PlayerTable>()[0].TribeDef!;
        // a small type of the player's tribe that is built, and the first cell its construction flags allow
        var type = tribe.Buildings.Select(r => r.Entry!).First(e => e.Definition is BuildingDef { Size: 7, Construction.ConstructionTime: > 0 });
        var cell = Enumerable.Range(0, map.Width * map.Height).Select(i => new MapPos(i % map.Width, i / map.Width))
            .First(c => (map.ConstructionFlagsAt(c, 0) & 1) != 0);
        var host = MatchKit.Host(world);
        host.Step(2);
        host.Submit(new PlaceBuilding(type.OriginalId!.Value, cell.X, cell.Y));
        host.Step(4);
        Assert.NotNull(world.System<VillageSystem>().BuildingAt(cell));
        var log = host.FinishLog();
        var result = Replay.Run(world.Catalog, log, SimKit.Options(), inputs: new WorldInputs(MatchKit.Registry, MatchKit.Map("MP_2P_steinfjord").Map));
        Assert.True(result.Matches, string.Join(", ", result.Mismatches));
        Assert.True(result.Compared > 4);
    }
}
