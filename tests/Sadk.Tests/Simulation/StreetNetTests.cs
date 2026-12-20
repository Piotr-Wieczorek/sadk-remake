using Core.Game.Map;
using Core.Game.Military;
using Core.Game.Net;
using Core.Game.Net.Kernels;
using Core.Game.Settlers;
using Core.Game.Village;
using Sadk.Engine.Content;
using Sadk.Engine.Simulation;
using Sadk.Session;
using CoreRemoveFlag = Core.Game.Net.RemoveFlag;
using CoreRemoveStreet = Core.Game.Net.RemoveStreet;

namespace Sadk.Tests.Simulation;

/// <summary>
/// The street net on a shipped map (streets-transport.md §3.1-§3.7, §8): streets built from the start castle's entrance flag by
/// the original's commands, the split with its id draws, removal cascades, the two net kinds, the cached path costs and the
/// upgrade per tribe. Needs the converted installation.
/// </summary>
public sealed class StreetNetTests
{
    const string MapName = "MP_2P_steinfjord";

    sealed class Hands : IStreetNetHooks
    {
        public HashSet<EntityId> Carrying { get; } = new();
        public List<EntityId> BuildingsRemoved { get; } = new();
        public bool IsCarryingPackage(EntityId carrier) => Carrying.Contains(carrier);
        public void RemoveBuilding(EntityId building) => BuildingsRemoved.Add(building);
    }

    sealed record Session(World World, StreetNetSystem Net, StreetPlannerSystem Planners, Hands Hands)
    {
        public Flag Castle => Net.FlagsOf(0)[0];

        public CommandResult Run(IGameCommand command, int sender = 0) => World.Execute(command, sender);

        public void Tick()
        {
            World.BeginTick();
            World.UpdateSystems();
        }
    }

    static Session? Open(Func<int, MatchSlot, MatchSlot>? slot = null, SimulationCatalog? catalog = null)
    {
        if (!MatchKit.Available) return null;
        var map = MatchKit.Map(MapName);
        var world = MatchKit.Build(map, MatchKit.Setup(map, slot), catalog);
        var net = world.System<StreetNetSystem>();
        var hands = new Hands();
        net.AddHooks(hands);
        world.TakeEvents();
        return new Session(world, net, world.System<StreetPlannerSystem>(), hands);
    }

    // the cells at hex distance d of the flag, in spiral order, to which a street can be planned and on which a flag can stand
    static IEnumerable<MapPos> Targets(Session s, Flag from, int d)
    {
        var queries = (IStreetNetQueries)s.Net;
        var cells = new List<MapPos>();
        foreach (var c in HexGrid.Ring(from.Cell, d))
            if (s.Net.Map.InMap(c) && queries.CanPlaceFlagAt(from.Owner, c) && queries.PreviewStreet(from.Owner, StreetType.Land, new[] { from.Cell }, c, cells))
                yield return c;
    }

    // a street from a flag to a new flag on a cell, through the commands: start, extend, then the flag that completes it
    static Street Build(Session s, Flag from, MapPos to)
    {
        Assert.True(s.Run(new StartStreet(from.Cell.X, from.Cell.Y, false)).Accepted);
        Assert.Equal(5, s.Planners[from.Owner].State);
        Assert.True(s.Run(new ExtendStreet(to.X, to.Y)).Accepted);
        Assert.Equal(3, s.Planners[from.Owner].State);
        Assert.False(s.Planners[from.Owner].CanComplete);
        Assert.True(s.Run(new CreateFlag(to.X, to.Y)).Accepted);
        Assert.Equal(4, s.Planners[from.Owner].State);
        Assert.False(s.Planners[from.Owner].IsActive);
        var street = s.Net.Streets(from.Owner)[^1];
        Assert.True(street.Attached);
        Assert.Equal(from.Cell, street.Path[0]);
        Assert.Equal(to, street.Path[^1]);
        return street;
    }

    [Fact]
    public void AStreetFromTheCastleFlagIsBuiltByTheCommandsAndRegisteredOnTheMap()
    {
        if (Open() is not { } s) return;
        var castle = s.Castle;
        var to = Targets(s, castle, 6).First();
        ulong before = s.World.Ids.Next;
        var street = Build(s, castle, to);
        var map = s.Net.Map;
        // the inner cells carry the bit and the street's id; the flag cells carry the bit only
        for (int i = 1; i < street.Path.Count - 1; i++)
        {
            Assert.True(map.HasBits(street.Path[i], GridBits.Street));
            Assert.Equal(street.Id, map.ObjectAt(street.Path[i], CellLayer.Street));
        }
        Assert.True(map.HasBits(street.Path[0], GridBits.Street));
        Assert.False(map.ObjectAt(street.Path[0], CellLayer.Street).IsValid);
        Assert.False(map.ObjectAt(street.Path[^1], CellLayer.Street).IsValid);
        // the path is a chain of neighbours with no cell twice
        for (int i = 1; i < street.Path.Count; i++) Assert.Equal(1, HexGrid.Distance(street.Path[i - 1], street.Path[i]));
        Assert.Equal(street.Path.Count, street.Path.Distinct().Count());
        // ids: the street under construction 1; the end flag 3 (placed first by 0x20004); the street 1; the kind-1 continent 1
        Assert.Equal(before + 6, s.World.Ids.Next);
        var end = s.Net.FindFlagAt(0, to)!;
        Assert.Equal(new EntityId((long)before + 1), end.Id);
        Assert.Equal(new EntityId((long)before + 4), street.Id);
        Assert.Equal(new EntityId((long)before + 5), castle.NetContinent(1));
        Assert.Equal(castle.NetContinent(1), end.NetContinent(1));
        // unmanned: the goods net does not join them
        Assert.NotEqual(castle.NetContinent(0), end.NetContinent(0));
        // the length is the float32 measure of its steps
        Assert.True(street.Length >= 2 * (street.Path.Count - 1));
        var events = s.World.TakeEvents();
        var added = Assert.Single(events.OfType<StreetAdded>());
        Assert.Equal(street.Id, added.Id);
        Assert.Equal(street.Path, added.Path);
    }

    [Fact]
    public void SplittingAMannedStreetDrawsElevenIdsInTheOriginalsOrder()
    {
        if (Open() is not { } s) return;
        var castle = s.Castle;
        var to = Targets(s, castle, 8).First();
        var street = Build(s, castle, to);
        var carrier = new EntityId(1L << 40);
        s.Net.LinkCarrier(street, carrier, 1);
        // an upgraded, busy street: the split's halves stay upgraded (net.streetSplit, core.game's; the original's PlaceFlag
        // S 00666900 builds both as land streets) with fresh traffic
        street.Traffic.Type = StreetType.Upgraded;
        street.Traffic.TrafficCount = 40;
        street.Traffic.TickCounter = 3000;
        street.Traffic.AvgTraffic = 150f;
        var end = s.Net.FindFlagAt(0, to)!;
        Assert.Equal(castle.NetContinent(0), end.NetContinent(0));
        var cell = street.Path.Skip(2).Take(street.Path.Count - 4).First(c => s.Net.Map.Query.CanPlaceFlagAt(c, 0, false));
        int at = street.Path.ToList().IndexOf(cell);
        var oldPath = street.Path.ToArray();
        long n = (long)s.World.Ids.Next;
        Assert.True(s.Run(new CreateFlag(cell.X, cell.Y)).Accepted);
        // carrier unlinked: kind 0 from start, then end (2); old street gone: kind 1 from its start (1); the flag and its two
        // continents (3); street A and the kind-1 link (2); street B and the kind-1 link (2); the carrier on his half: kind 0 (1)
        Assert.Equal(n + 11, (long)s.World.Ids.Next);
        var flag = s.Net.FindFlagAt(0, cell)!;
        Assert.Equal(new EntityId(n + 3), flag.Id);
        var a = s.Net.FindStreet(new EntityId(n + 6))!;
        var b = s.Net.FindStreet(new EntityId(n + 8))!;
        Assert.Equal(oldPath.Take(at + 1), a.Path);
        Assert.Equal(oldPath.Skip(at).Reverse(), b.Path);
        Assert.Null(s.Net.FindStreet(street.Id));
        Assert.All(new[] { a, b }, half =>
        {
            Assert.Equal(StreetType.Upgraded, half.StreetType);
            Assert.Equal(0, half.Traffic.TrafficCount);
            Assert.Equal(0, half.Traffic.TickCounter);
            Assert.Equal(0f, half.Traffic.AvgTraffic);
        });
        // no hook knows the carrier's cell: he goes to B, whose end flags now share the last id
        Assert.Equal(carrier, b.Carrier);
        Assert.False(a.Carrier.IsValid);
        Assert.Equal(new EntityId(n + 10), flag.NetContinent(0));
        Assert.Equal(new EntityId(n + 10), end.NetContinent(0));
        Assert.Equal(new EntityId(n + 9), castle.NetContinent(1));
        Assert.Equal(castle.NetContinent(1), end.NetContinent(1));
        // half A is paved and has no carrier: it orders a first one, who comes ([original-bug] S 00668e10: the original's
        // paved street orders only its second carrier)
        for (int i = 0; i < 3000 && !a.Carrier.IsValid; i++) s.Tick();
        Assert.True(a.Carrier.IsValid);
    }

    [Fact]
    public void ThePavedHalvesOfASplitStreetStayPaved()
    {
        // net.streetSplit: core.game keeps an upgraded street's halves upgraded and a land street's land (the original's halves
        // are land streets, S 00666900)
        var paved = new StreetSplitQuery(0, StreetType.Upgraded, 150f);
        var split = MatchKit.Catalog().Rules.Get<IStreetSplitRule>();
        Assert.Equal(StreetType.Upgraded, split.HalfType(paved));
        Assert.Equal(StreetType.Land, split.HalfType(paved with { Type = StreetType.Land }));
    }

    [Fact]
    public void RemovingAFlagRemovesItsStreetsAndAFlagOnLostTerritoryGoesInTheNextTick()
    {
        if (Open() is not { } s) return;
        var castle = s.Castle;
        var targets = Targets(s, castle, 6).ToList();
        var first = Build(s, castle, targets[0]);
        var far = targets.First(t => HexGrid.Distance(t, targets[0]) > 3);
        var second = Build(s, castle, far);
        var end = s.Net.FindFlagAt(0, targets[0])!;
        Assert.True(s.Run(new CoreRemoveFlag(end.Id.Value)).Accepted);
        Assert.Null(s.Net.FindStreet(first.Id));
        Assert.NotNull(s.Net.FindStreet(second.Id));
        Assert.Null(s.Net.FlagById(end.Id));
        Assert.All(first.Path.Skip(1), c => Assert.False(s.Net.Map.ObjectAt(c, CellLayer.Street).IsValid));
        // the castle's flag is blocked (headquarters) only through the village's hook; the building is reported when it goes
        var farFlag = s.Net.FindFlagAt(0, far)!;
        s.Net.Map.SetTerritory(far, 1);
        s.Tick();
        Assert.Null(s.Net.FlagById(farFlag.Id));
        Assert.Null(s.Net.FindStreet(second.Id));
        Assert.Empty(castle.Links);
        Assert.False(s.Run(new CoreRemoveStreet(second.Id.Value)).Accepted);
    }

    /// <summary>
    /// Another player's flag or street is not removed: the original's executors check no owner (S 007813d0, S 00781290), so a
    /// peer could remove another player's flag with its building; the remake refuses the command.
    /// </summary>
    [Fact]
    public void AnotherPlayersFlagOrStreetIsNotRemoved()
    {
        if (Open() is not { } s) return;
        var castle = s.Castle;
        var to = Targets(s, castle, 6).First();
        var street = Build(s, castle, to);
        var end = s.Net.FindFlagAt(0, to)!;
        Assert.Equal("not-your-flag", s.Run(new CoreRemoveFlag(end.Id.Value), 1).Reason);
        Assert.Equal("not-your-street", s.Run(new CoreRemoveStreet(street.Id.Value), 1).Reason);
        Assert.Equal("not-your-street", s.Run(new CoreRemoveStreet(street.Id.Value), -1).Reason);
        Assert.NotNull(s.Net.FlagById(end.Id));
        Assert.NotNull(s.Net.FindStreet(street.Id));
        Assert.True(s.Run(new CoreRemoveStreet(street.Id.Value), 0).Accepted);
    }

    [Fact]
    public void GoodsConnectOnlyThroughMannedStreetsAndACutPartKeepsAnIdTheIndexNoLongerHolds()
    {
        if (Open() is not { } s) return;
        var castle = s.Castle;
        var to = Targets(s, castle, 6).First();
        var street = Build(s, castle, to);
        var end = s.Net.FindFlagAt(0, to)!;
        Assert.Equal(castle.NetContinent(1), end.NetContinent(1));
        Assert.NotEqual(castle.NetContinent(0), end.NetContinent(0));
        Assert.Equal(PathCostCache.NotConnected, s.Net.GetFlagPathCost(castle, end, 0));
        Assert.Equal(street.Length, s.Net.GetFlagPathCost(castle, end, 1));
        s.Net.LinkCarrier(street, new EntityId(1L << 40), 1);
        Assert.Equal(castle.NetContinent(0), end.NetContinent(0));
        Assert.Equal(street.Length, s.Net.GetFlagPathCost(castle, end, 0));
        Assert.Equal(end.Cell, s.Net.GetNextHopFlagCell(castle, end, 0, true));
        int continent = s.Net.Map.ContinentAt(end.Cell);
        Assert.True(s.Net.NetContinents.Contains(continent, end.NetContinent(1)));
        // the cut: only the start flag's side is re-flooded; the end flag keeps the old id, which left the index
        var old = end.NetContinent(1);
        Assert.True(s.Run(new CoreRemoveStreet(street.Id.Value)).Accepted);
        Assert.Equal(old, end.NetContinent(1));
        Assert.NotEqual(old, castle.NetContinent(1));
        Assert.False(s.Net.NetContinents.Contains(continent, old));
    }

    [Fact]
    public void ACachedCostKeepsTheBusyFactorUntilTheContinentIsRecomputed()
    {
        if (Open() is not { } s) return;
        var castle = s.Castle;
        var to = Targets(s, castle, 6).First();
        var street = Build(s, castle, to);
        var end = s.Net.FindFlagAt(0, to)!;
        var carrier = new EntityId(1L << 40);
        s.Net.LinkCarrier(street, carrier, 1);
        s.Hands.Carrying.Add(carrier);
        Assert.Equal(3 * street.Length, s.Net.GetFlagPathCost(castle, end, 0));
        s.Hands.Carrying.Clear();
        // stale: the cache answers, in either direction, with the factor of the tick it was filled
        Assert.Equal(3 * street.Length, s.Net.GetFlagPathCost(castle, end, 0));
        Assert.Equal(3 * street.Length, s.Net.GetFlagPathCost(end, castle, 0));
        Assert.Equal(1, s.Net.PathCosts.Count(0, 0));
        // the next hop never reads the cache
        Assert.Equal(end.Cell, s.Net.GetNextHopFlagCell(castle, end, 0, true));
        // a second carrier link does not re-flood; the first slot's unlink and relink do, and empty the cache
        s.Net.UnlinkCarrier(street, 1, false);
        s.Net.LinkCarrier(street, carrier, 1);
        Assert.Equal(0, s.Net.PathCosts.Count(0, 0));
        Assert.Equal(street.Length, s.Net.GetFlagPathCost(castle, end, 0));
    }

    [Heavy]
    [Fact]
    public void AStreetIsUpgradedAfterTheMeasuringPeriodOnlyWhenItsTribeHasASecondCarrier()
    {
        if (!MatchKit.Available) return;
        var seen = new HashSet<bool>();
        foreach (var tribe in MatchKit.Registry.Entries(BaseKinds.Tribe))
        {
            if (tribe.Definition is not TribeDef def || def.Buildings.Count == 0) continue;
            if (Open((i, slot) => slot with { Tribe = tribe.OriginalId ?? -1 }) is not { } s) return;
            if (s.Net.FlagsOf(0).Count == 0) continue;
            var castle = s.Castle;
            var street = Build(s, castle, Targets(s, castle, 6).First());
            s.Net.LinkCarrier(street, new EntityId(1L << 40), 1);
            street.Traffic.TrafficCount = 131 / Math.Max(1, street.Length) * 2 + 2;
            s.World.TakeEvents();
            for (int t = 0; t < StreetTraffic.MeasuringLimit; t++) s.Tick();
            Assert.Equal(StreetType.Land, street.StreetType);
            s.Tick();
            bool hasSecond = def.SecondCarrier?.Entry is not null;
            Assert.Equal(hasSecond ? StreetType.Upgraded : StreetType.Land, street.StreetType);
            Assert.Equal(hasSecond ? 1 : 0, s.World.TakeEvents().OfType<StreetUpgraded>().Count());
            seen.Add(hasSecond);
        }
        // the shipped tribes include both: some with a second carrier, one without
        Assert.Equal(2, seen.Count);
    }

    /// <summary>
    /// <c>net.streetUpgrade</c>: a layer over the base game's rule is asked for the order in every update of a street and for
    /// the upgrade at the end of its measuring period, and the match ends as without it; the base game's rule alone runs its
    /// answers directly, without the query.
    /// </summary>
    [Heavy]
    [Fact]
    public void AStreetUpgradeLayerIsAskedInEveryUpdateAndLeavesTheMatchAsItWas()
    {
        if (Open() is not { } plain) return;
        var counted = Open(catalog: MatchKit.Catalog(SimulationSource.Of("streettest", typeof(SimTestTypes.CountedStreetUpgrade))))!;
        var layer = Assert.IsType<SimTestTypes.CountedStreetUpgrade>(counted.Net.StreetUpgrade);
        foreach (var s in new[] { plain, counted })
        {
            var street = Build(s, s.Castle, Targets(s, s.Castle, 6).First());
            s.Net.LinkCarrier(street, new EntityId(1L << 40), 1);
            street.Traffic.TrafficCount = 131 / Math.Max(1, street.Length) * 2 + 2;
            s.World.TakeEvents();
        }
        for (int t = 0; t <= StreetTraffic.MeasuringLimit; t++)
        {
            plain.Tick();
            counted.Tick();
        }
        Assert.True(layer.OrderAsks > StreetTraffic.MeasuringLimit && layer.UpgradeAsks > 0, $"{layer.OrderAsks} {layer.UpgradeAsks}");
        Assert.Equal(plain.World.TakeEvents().OfType<StreetUpgraded>().Count(), counted.World.TakeEvents().OfType<StreetUpgraded>().Count());
        // the systems' states (the world's own part records the mod set, which differs)
        Assert.Equal(plain.World.ComputeStateHashes().Where(h => h.Id != World.HeadPart), counted.World.ComputeStateHashes().Where(h => h.Id != World.HeadPart));
    }

    [Fact]
    public void AnUpgradedStreetOrdersItsTribesSecondCarrierWhichTakesTheSecondSlotAndWaitsOnTheStreet()
    {
        // Street::Update S 00668e10: the period's end upgrades the street and the same update orders the tribe's second carrier
        // (tp_setSecondCarrierId); the order system serves it from the castle (the settler good or its cost list,
        // CanBuildingSupply S 00562440) and VillageOrder_LinkSettlerToDestination S 00561e20 links the arrival into the second
        // slot (StreetLink_LinkCarrierSlot98) because the first holds the helper
        if (!MatchKit.Available) return;
        int tested = 0;
        foreach (var tribe in MatchKit.Registry.Entries(BaseKinds.Tribe))
        {
            if (tribe.Definition is not TribeDef { SecondCarrier.Entry: { } second } def || def.Buildings.Count == 0) continue;
            if (Open((i, slot) => i == 0 ? slot with { Tribe = tribe.OriginalId ?? -1 }
                    : slot.Kind == SlotKind.Computer ? slot with { Kind = SlotKind.RemoteHuman } : slot) is not { } s) return;
            if (s.Net.FlagsOf(0).Count == 0) continue;
            var castle = s.Castle;
            var street = Build(s, castle, Targets(s, castle, 6).First());
            for (int t = 0; t < 100 && !street.Carrier.IsValid; t++) s.Tick();
            Assert.True(street.Carrier.IsValid);
            Assert.False(street.SecondCarrier.IsValid);
            var settlers = s.World.System<SettlerSystem>();
            Assert.True(Core.Game.Logic.GoodRulesDef.Of(settlers.ById(street.Carrier)!.Profession)?.StreetCarrier);
            // the period ends in the next update: length × deliveries above 260 gives an average above 130
            street.Traffic.TickCounter = StreetTraffic.MeasuringLimit;
            street.Traffic.TrafficCount = 260 / street.Length + 1;
            s.World.TakeEvents();
            s.Tick();
            Assert.Equal(StreetType.Upgraded, street.StreetType);
            Assert.Equal(new StreetUpgraded(street.Id, 0), s.World.TakeEvents().OfType<StreetUpgraded>().Single());
            Assert.True(street.Orders.Count == 1 || street.SecondCarrier.IsValid);
            for (int t = 0; t < 100 && !street.SecondCarrier.IsValid; t++) s.Tick();
            Assert.True(street.SecondCarrier.IsValid);
            Assert.Empty(street.Orders);
            Assert.Same(second, settlers.ById(street.SecondCarrier)!.Profession);
            // the street stays upgraded and orders nothing more while both slots are held
            s.Tick();
            Assert.Equal(StreetType.Upgraded, street.StreetType);
            Assert.Empty(street.Orders);
            // the second carrier runs the carrier's own state machine (one class, Carrier::Update S 0065b710): out of the castle
            // to its working position, the street's middle cell (S 0065ab00), where it waits for packages
            var ox = settlers.ById(street.SecondCarrier)!;
            for (int t = 0; t < 1000 && ox.Cell != street.Mid; t++) s.Tick();
            Assert.Equal(street.Mid, ox.Cell);
            Assert.Equal(SettlerStates.CarrierWaitForPackage, ox.State);
            tested++;
        }
        // the Bavarians (good_oxen) and the Egyptians (good_helper)
        Assert.Equal(2, tested);
    }

    [Fact]
    public void ACancelledPlanRemovesItsStreetAndAnInvalidOneIsCancelledInTheNextTick()
    {
        if (Open() is not { } s) return;
        var castle = s.Castle;
        var to = Targets(s, castle, 6).First();
        // with no street under construction both run (S 00783eb0, S 00783f60) and change nothing
        Assert.True(s.Run(new CancelStreet()).Accepted);
        Assert.True(s.Run(new ExtendStreet(to.X, to.Y)).Accepted);
        Assert.False(s.Planners[0].IsActive);
        Assert.DoesNotContain(s.Net.Streets(0), x => !x.Attached);
        Assert.True(s.Run(new StartStreet(castle.Cell.X, castle.Cell.Y, false)).Accepted);
        Assert.True(s.Run(new ExtendStreet(to.X, to.Y)).Accepted);
        var planned = s.Planners[0].Street!;
        Assert.False(planned.Attached);
        Assert.Contains(planned, s.Net.Streets(0));
        // a click on the path commits up to it: a new street under construction with the cut path
        var mid = planned.Path[planned.Path.Count / 2];
        var cut = planned.Path.Take(planned.Path.Count / 2 + 1).ToArray();
        Assert.True(s.Run(new ExtendStreet(mid.X, mid.Y)).Accepted);
        Assert.Equal(2, s.Planners[0].State);
        Assert.NotEqual(planned.Id, s.Planners[0].StreetId);
        Assert.Equal(cut, s.Planners[0].Path);
        Assert.True(s.Run(new CancelStreet()).Accepted);
        Assert.Equal(6, s.Planners[0].State);
        Assert.DoesNotContain(s.Net.Streets(0), x => !x.Attached);
        Assert.All(cut.Skip(1), c => Assert.False(s.Net.Map.HasBits(c, GridBits.Street)));
        // a plan whose cell is lost goes in the next tick
        Assert.True(s.Run(new StartStreet(castle.Cell.X, castle.Cell.Y, false)).Accepted);
        Assert.True(s.Run(new ExtendStreet(to.X, to.Y)).Accepted);
        s.Net.Map.SetTerritory(s.Planners[0].Path[2], 1);
        s.Tick();
        Assert.False(s.Planners[0].IsActive);
        Assert.Equal(6, s.Planners[0].State);
        Assert.Contains(s.World.TakeEvents().OfType<StreetPlannerChanged>(), e => e.State == 6 && e.Command == 0);
    }

    [Fact]
    public void AStreetEndingOnAnotherStreetSplitsItAfterDrawingItsOwnId()
    {
        if (Open() is not { } s) return;
        var castle = s.Castle;
        var targets = Targets(s, castle, 8).ToList();
        var first = Build(s, castle, targets[0]);
        // a second flag away from the first street, then a street from it to an inner cell of the first
        var other = targets.First(t => HexGrid.Distance(t, targets[0]) >= 6);
        Build(s, castle, other);
        var from = s.Net.FindFlagAt(0, other)!;
        var queries = (IStreetNetQueries)s.Net;
        var cells = new List<MapPos>();
        var end = first.Path.Skip(2).Take(first.Path.Count - 4)
            .First(c => s.Net.CanSplitStreetWithFlagAt(c, StreetType.Land, 0) && queries.PreviewStreet(0, StreetType.Land, new[] { from.Cell }, c, cells));
        Assert.True(s.Run(new StartStreet(from.Cell.X, from.Cell.Y, false)).Accepted);
        long n = (long)s.World.Ids.Next;
        // the extension reaches a cell where a flag may split the first street: ready at once, so 0x20008 builds it
        Assert.True(s.Run(new ExtendStreet(end.X, end.Y)).Accepted);
        Assert.Equal(4, s.Planners[0].State);
        var built = s.Net.FindStreet(new EntityId(n))!;
        Assert.True(built.Attached);
        Assert.Equal(end, built.Path[^1]);
        Assert.Null(s.Net.FindStreet(first.Id));
        // the new street's id first, then the split's: the old street's kind-1 unlink, the flag and its continents
        var flag = s.Net.FindFlagAt(0, end)!;
        Assert.Equal(new EntityId(n + 2), flag.Id);
        // the inner cells of no street are crossed: every cell before the end is the new street's own
        Assert.All(built.Path.Skip(1).SkipLast(1), c => Assert.Equal(built.Id, s.Net.Map.ObjectAt(c, CellLayer.Street)));
        Assert.Equal(3, flag.Links.Count);
    }

    [Fact]
    public void OrderScholarDoesNothingAndTheOwnerRemovesAFlag()
    {
        if (Open() is not { } s) return;
        var castle = s.Castle;
        Assert.False(s.Run(new OrderScholar(castle.Id.Value)).Accepted);
        // the castle's entrance flag: block reason 2, the headquarters type (from the building type's data)
        Assert.Equal(2, ((IStreetNetQueries)s.Net).GetRemoveBlockReason(castle.Id));
        Assert.False(s.Run(new CoreRemoveFlag(castle.Id.Value)).Accepted);
        var to = Targets(s, castle, 6).First();
        Build(s, castle, to);
        var end = s.Net.FindFlagAt(0, to)!;
        // player 1 may not remove player 0's flag (the original checks no owner, S 007813d0: AnotherPlayersFlagOrStreetIsNotRemoved);
        // its owner may
        Assert.False(s.Run(new CoreRemoveFlag(end.Id.Value), 1).Accepted);
        Assert.True(s.Run(new CoreRemoveFlag(end.Id.Value), 0).Accepted);
        Assert.Null(s.Net.FlagById(end.Id));
    }

    static uint ScriptedSession()
    {
        var s = Open()!;
        var host = new SimHost(s.World, new OfflineTransport(s.World.Catalog.Commands), SimKit.Options());
        var castle = s.Castle;
        var targets = Targets(s, castle, 6).ToList();
        void Submit(IGameCommand c) => Assert.True(host.Submit(c).Queued);
        host.Step(3);
        Submit(new StartStreet(castle.Cell.X, castle.Cell.Y, false));
        host.Step(1);
        Submit(new ExtendStreet(targets[0].X, targets[0].Y));
        host.Step(1);
        Submit(new CreateFlag(targets[0].X, targets[0].Y));
        host.Step(2);
        var far = targets.First(t => HexGrid.Distance(t, targets[0]) > 3);
        Submit(new StartStreet(castle.Cell.X, castle.Cell.Y, false));
        Submit(new ExtendStreet(far.X, far.Y));
        Submit(new CreateFlag(far.X, far.Y));
        host.Step(5);
        var street = s.Net.Streets(0)[0];
        var inner = street.Path[street.Path.Count / 2];
        Submit(new CreateFlag(inner.X, inner.Y));
        host.Step(20);
        return host.FinishLog().EndStateHash ?? 0;
    }

    [Fact]
    public void AScriptedSessionGivesEqualChecksumsTwice()
    {
        if (!MatchKit.Available) return;
        uint a = ScriptedSession(), b = ScriptedSession();
        Assert.Equal(a, b);
        Assert.NotEqual(0u, a);
    }

    /// <summary>
    /// <c>Flag::GetRemoveBlockReason</c> S 00669f70: a building that is the target of a fight (<c>Military+0x70</c>) blocks its
    /// flag's removal with reason 3 (the tooltip <c>Action_Flag_Destroy_3</c>), tested before the building's other reasons; the
    /// command 0x20005 is refused. The attack session of SaveLoadTests (a guard house, its street, the attack at tick 1400).
    /// </summary>
    [Heavy]
    [Fact]
    public void ABuildingUnderAttackBlocksItsFlagsRemovalWithReasonThree()
    {
        if (!MatchKit.Available) return;
        var world = MatchKit.Build(MatchKit.Map("MP_2P_steinfjord"));
        var host = MatchKit.Host(world);
        var military = world.System<MilitarySystem>();
        var village = world.System<VillageSystem>();
        Building? target = null;
        while (world.Tick < 2600 && target is null)
        {
            if (world.Tick == 0) host.Submit(new PlaceBuilding(317093379, 52, 56), force: true);
            if (world.Tick == 1)
            {
                host.Submit(new StartStreet(52, 55, false), force: true);
                host.Submit(new ExtendStreet(46, 55), force: true);
            }
            if (world.Tick == 1400) host.Submit(new StartAttack(69627, 1f), force: true);
            host.Step(1);
            target = military.Fights.Select(f => village.ById(f.Target)).FirstOrDefault(b => b is not null);
        }
        Assert.NotNull(target);
        Assert.True(target!.Fight.IsValid);
        var net = world.System<StreetNetSystem>();
        var flag = net.FlagById(target.EntranceFlag)!;
        Assert.Equal(3, net.RemoveBlockReason(flag));
        Assert.Equal(CommandResult.Refused("flag-blocked"), world.Execute(new CoreRemoveFlag(flag.Id.Value), target.Owner));
        Assert.Same(flag, net.FlagById(flag.Id));
    }
    [Fact]
    // the carrier test of a link's cost asks only the hooks that answer it themselves: the same answer as all of them, for every
    // carrier of every street on a map whose computer players have built and carried
    public void TheCarrierTestAsksTheHooksThatAnswerIt()
    {
        if (!MatchKit.Available) return;
        var world = MatchKit.Build(MatchKit.Map("MP_6P_ship_ahoi"));
        MatchKit.Host(world).Step(2500);
        var net = world.System<StreetNetSystem>();
        var all = world.Systems.OfType<IStreetNetHooks>().ToArray();
        int asked = 0, carrying = 0;
        for (int p = 0; p < Core.Game.PlayerTable.SlotCount; p++)
            foreach (var street in net.Streets(p))
                foreach (var carrier in new[] { street.Carrier, street.SecondCarrier })
                {
                    if (!carrier.IsValid) continue;
                    bool expected = all.Any(h => h.IsCarryingPackage(carrier));
                    Assert.Equal(expected, net.IsCarryingPackage(carrier));
                    asked++;
                    if (expected) carrying++;
                }
        Assert.True(asked >= 50 && carrying > 0 && carrying < asked, $"{asked} carriers, {carrying} carrying");
        var hands = new Hands();
        net.AddHooks(hands);
        var free = Enumerable.Range(0, Core.Game.PlayerTable.SlotCount).SelectMany(net.Streets).Select(s => s.Carrier)
            .First(c => c.IsValid && !net.IsCarryingPackage(c));
        hands.Carrying.Add(free);
        Assert.True(net.IsCarryingPackage(free));
    }
}
