using Core.Game;
using Core.Game.Map;
using Core.Game.Net;
using Core.Game.Settlers;
using Core.Game.Transport;
using Core.Game.Village;
using Core.Game.Village.Orders;
using Sadk.Engine.Content;
using Sadk.Engine.Registry;
using Sadk.Engine.Simulation;
using Xunit.Abstractions;

namespace Sadk.Tests.Simulation;

/// <summary>
/// Goods transport on a shipped map with the shipped data (MP_2P_steinfjord; streets-transport.md §3.6-§3.12): a woodcutter
/// site placed next to the start castle, a street from its flag to the castle's, a carrier on the street, the site's
/// materials dispatched from the castle, carried and delivered; free packages, revalidation, the give-up and determinism.
/// <para>
/// The village serves the streets' carrier orders (<c>OrderSystem::Update</c> S 005626c0: the castle supplies the carrier good,
/// the carrier is made at its entrance and linked to the street's slot) and files the site's requests at its placement.
/// </para>
/// </summary>
public sealed class TransportTests(ITestOutputHelper output)
{
    const string MapName = "MP_2P_steinfjord";

    sealed record Session(World World, StreetNetSystem Net, TransportSystem Transport, Building Castle, Building Site, Street Street)
    {
        readonly HashSet<EntityId> held = new();

        /// <summary>
        /// The street's carrier orders, or the building's settler orders, are held back: before every tick the village's open
        /// orders for it are removed, so no settler comes (it orders again, and that order is removed before the next tick).
        /// </summary>
        public void Hold(Street street) => held.Add(street.Id);

        /// <inheritdoc cref="Hold(Street)"/>
        public void Hold(Building building) => held.Add(building.Id);

        public void Tick()
        {
            var village = World.System<VillageSystem>();
            foreach (var o in village.Orders.Where(o => held.Contains(o.Street) || o.Building is { } b && held.Contains(b.Id)).ToArray())
                village.RemoveOrder(o);
            World.BeginTick();
            World.UpdateSystems();
        }
    }

    // the session over the shared registry, or over a registry of the test's own (its data changed, MatchKit.RegistryWith)
    static Session? Open(Sadk.Engine.Registry.Registry? registry = null)
    {
        if (!MatchKit.Available) return null;
        var map = registry is null ? MatchKit.Map(MapName) : MatchMaps.Load(MatchKit.Vfs, registry, MapName);
        var world = new World(MatchKit.Catalog(), MatchKit.WithoutComputers(map), new WorldInputs(registry ?? MatchKit.Registry, map.Map));
        var net = world.System<StreetNetSystem>();
        var transport = world.System<TransportSystem>();
        var village = world.System<VillageSystem>();
        var castle = village.DepotBuildings.First(b => b.Owner == 0);
        var player = world.System<PlayerTable>()[0];
        var woodcutter = player.TribeDef!.Buildings.Select(r => r.Entry!)
            .First(e => e.Key.Contains("woodcutter", StringComparison.OrdinalIgnoreCase));
        var q = world.System<MapSystem>().Query;
        var castleFlag = net.FlagById(castle.EntranceFlag)!;
        Building? site = null;
        Street? street = null;
        foreach (var cell in Enumerable.Range(4, 5).SelectMany(d => HexGrid.Ring(castle.Cell, d)))
        {
            if (!q.CanPlaceBuildingTypeAt((BuildingDef)woodcutter.Definition!, cell, 0)) continue;
            if (!world.Execute(new PlaceBuilding(woodcutter.OriginalId!.Value, cell.X, cell.Y), 0).Accepted) continue;
            site = village.BuildingAt(cell)!;
            var siteFlag = net.FlagById(site.EntranceFlag)!;
            Assert.True(world.Execute(new StartStreet(siteFlag.Cell.X, siteFlag.Cell.Y, false), 0).Accepted);
            world.Execute(new ExtendStreet(castleFlag.Cell.X, castleFlag.Cell.Y), 0);
            street = siteFlag.Links.Select(l => l.Street).FirstOrDefault(s => ReferenceEquals(s.End, castleFlag) || ReferenceEquals(s.Start, castleFlag));
            break;
        }
        Assert.NotNull(site);
        Assert.NotNull(street);
        world.TakeEvents();
        // no builder: the castle holds neither the constructor good nor its cost, so the site's materials stay in its stock
        var constructor = player.TribeDef!.Constructor!.Entry!;
        foreach (var g in new[] { constructor }.Concat(((GoodDef)constructor.Definition!).Costs.Select(c => c.Good!.Entry!)))
            castle.OutputStock.RemoveEntry(g, castle.OutputStock.GetCount(g));
        return new Session(world, net, transport, castle, site!, street!);
    }

    [Fact]
    public void TheSitesMaterialsLeaveTheCastleAndAreCarriedOverTheStreet()
    {
        if (Open() is not { } s) return;
        var site = s.Site;
        var requested = s.Transport.NeedsOf(site).Select(n => n.Good).ToList();
        output.WriteLine($"site {site} needs {string.Join(", ", requested.GroupBy(g => g.Key).Select(g => $"{g.Count()} {g.Key}"))}");
        output.WriteLine($"street {s.Street}, length {s.Street.Length}, path {string.Join(" ", s.Street.Path)}; castle {s.Castle}");
        Assert.NotEmpty(requested);
        var before = requested.Distinct().ToDictionary(g => g, g => s.Castle.OutputStock.GetCount(g));
        int firstOrder = -1, linked = -1, atMid = -1, firstPackage = -1, firstPickup = -1;
        var deliveries = new List<(int Tick, string Good)>();
        var events = new List<SimEvent>();
        var created = new List<int>();
        var delivered = new List<int>();
        for (int i = 0; i < 8000 && s.Transport.NeedsOf(site).Count > 0; i++)
        {
            s.Tick();
            var tickEvents = s.World.TakeEvents();
            events.AddRange(tickEvents);
            int tick = s.World.Tick;
            if (firstOrder < 0 && s.Street.Orders.Count > 0) firstOrder = tick;
            if (linked < 0 && s.Street.Carrier.IsValid) linked = tick;
            if (atMid < 0 && s.World.System<SettlerSystem>().ById(s.Street.Carrier) is { } c && c.Cell == s.Street.Mid) atMid = tick;
            if (firstPackage < 0 && tickEvents.OfType<EntityAdded>().Any(e => e.Kind == EntityKind.Package)) firstPackage = tick;
            if (firstPickup < 0 && tickEvents.OfType<PackagePile>().Any(e => !e.Attached)) firstPickup = tick;
            foreach (var e in tickEvents.OfType<EntityAdded>().Where(e => e.Kind == EntityKind.Package)) created.Add(tick);
            if (site.Construction.Stock.TotalUnits > delivered.Count) delivered.Add(tick);
        }
        output.WriteLine($"packages created at {string.Join(", ", created)}; delivered into the site at {string.Join(", ", delivered)}");
        // deliveries are the site's construction stock growing
        foreach (var g in requested.Distinct()) deliveries.Add((0, $"{site.Construction.Stock.GetCount(g)} {g.Key}"));
        output.WriteLine($"street order at tick {firstOrder}, carrier linked at {linked}, carrier at the street's middle at {atMid}");
        output.WriteLine($"first package created at {firstPackage}, first taken off a flag at {firstPickup}, all delivered by {s.World.Tick}");
        output.WriteLine($"site stock: {string.Join(", ", deliveries.Select(d => d.Good))}");
        Assert.True(firstOrder >= 0, "the street ordered no carrier");
        Assert.True(linked > firstOrder);
        Assert.True(firstPackage > 0);
        Assert.Empty(s.Transport.NeedsOf(site));
        foreach (var g in requested.Distinct())
        {
            int n = requested.Count(x => ReferenceEquals(x, g));
            Assert.Equal(n, site.Construction.Stock.GetCount(g));
            Assert.Equal(before[g] - n, s.Castle.OutputStock.GetCount(g));
        }
        // every package made was destroyed by its delivery; the helpers that brought the goods out went home
        Assert.Empty(s.Transport.Packages);
        Assert.Equal(events.OfType<EntityAdded>().Count(e => e.Kind == EntityKind.Package), requested.Count);
        Assert.True(s.Street.Traffic.TrafficCount > 0);
    }

    // the session with the site's requests withdrawn and the street's carrier waiting at its middle
    static Session? OpenManned(Sadk.Engine.Registry.Registry? registry = null)
    {
        if (Open(registry) is not { } s) return null;
        s.Site.Requests.ClearAll();
        for (int i = 0; i < 400 && !(s.World.System<SettlerSystem>().ById(s.Street.Carrier) is { } c && c.Cell == s.Street.Mid); i++) s.Tick();
        Assert.True(s.Street.Carrier.IsValid);
        s.World.TakeEvents();
        return s;
    }

    Package? TickUntilAssigned(Session s, Package p)
    {
        for (int i = 0; i < 10 && p.TargetBuilding is null; i++) s.Tick();
        return p;
    }

    /// <summary>
    /// The engine's building view gives the panels what they read: the requests in filing order with the package on its way, the
    /// worker slots, the depot's settlers; the same as the simulation's building.
    /// </summary>
    [Fact]
    public void TheBuildingViewShowsRequestsWorkersAndDepotSettlers()
    {
        if (Open() is not { } s) return;
        bool sawOnTheWay = false, sawDepotSettler = false;
        for (int i = 0; i < 1500; i++)
        {
            s.Tick();
            IBuildingView site = s.Site, castle = s.Castle;
            Assert.Equal(s.Site.Requests.All.Select(r => new BuildingRequest(r.Good, r.Package)), site.Requests);
            Assert.Equal(s.Site.WorkerSlots, site.Workers);
            Assert.Equal(s.Castle.DepotSettlers, castle.DepotSettlers);
            sawOnTheWay |= site.Requests.Any(r => r.OnTheWay);
            sawDepotSettler |= castle.DepotSettlers.Count > 0;
        }
        Assert.True(sawOnTheWay && sawDepotSettler);
    }

    /// <summary>
    /// "Package created" is raised in the package's constructor (S 00651670), before <c>CreateCarriedPackage</c> S 0064cce0 links
    /// it to the hand (S 0053c880); the event keeps that place and still carries the cell the package appears at: the
    /// carrier's for a package in a hand, the flag's for one put on a flag.
    /// </summary>
    [Fact]
    public void ANewPackageIsAnnouncedAtTheCellOfTheHandOrFlagBeforeItIsLinked()
    {
        if (OpenManned() is not { } s) return;
        var plank = s.Castle.OutputStock.Entries.Select(e => e.Key).First(g => g.Key.Contains("plank"));
        var carrier = s.World.System<SettlerSystem>().ById(s.Street.Carrier)!;
        Assert.NotEqual(default, carrier.Cell);
        var p = s.Transport.CreateCarriedPackage(carrier, plank);
        var events = s.World.TakeEvents().ToList();
        int added = events.FindIndex(e => e is EntityAdded a && a.Id == p.Id);
        int linked = events.FindIndex(e => e is CarriedPackageChanged c && c.Package == p.Id && c.Settler == carrier.Id);
        Assert.True(added >= 0 && linked > added, "the package is announced before its link to the hand");
        var announced = (EntityAdded)events[added];
        Assert.Equal(EntityKind.Package, announced.Kind);
        Assert.Equal(carrier.Cell, announced.Cell);
        Assert.Equal(carrier.FinePos, announced.FinePos);
        s.Transport.DiscardPackage(p);
        s.World.TakeEvents();

        var siteFlag = s.Net.FlagById(s.Site.EntranceFlag)!;
        var q = s.Transport.PutPackageOnFlag(siteFlag, plank);
        events = s.World.TakeEvents().ToList();
        added = events.FindIndex(e => e is EntityAdded a && a.Id == q.Id);
        int piled = events.FindIndex(e => e is PackagePile pile && pile.Package == q.Id && pile.Attached);
        Assert.True(added >= 0 && piled > added, "the package is announced before it is attached to the flag");
        Assert.Equal(siteFlag.Cell, ((EntityAdded)events[added]).Cell);
        Assert.Equal(siteFlag.FinePos, ((EntityAdded)events[added]).FinePos);
    }

    [Fact]
    public void AFreePackageOnAStorehousesOwnFlagGoesIntoItsStockWithoutACarrier()
    {
        if (OpenManned() is not { } s) return;
        var plank = s.Transport.Village.Depots.SelectMany(b => b.OutputStock.Entries).Select(e => e.Key).First(g => g.Key.Contains("plank"));
        int before = s.Castle.OutputStock.GetCount(plank);
        var castleFlag = s.Net.FlagById(s.Castle.EntranceFlag)!;
        var p = s.Transport.PutPackageOnFlag(castleFlag, plank);
        Assert.True(s.Transport.IsFree(p));
        Assert.Single(castleFlag.Stacks.Packages);
        // the next tick that is a multiple of 5 (PackageNeedSystem::Update S 006506a0)
        int due = (s.World.Tick / 5 + 1) * 5;
        while (s.World.Tick < due) s.Tick();
        Assert.Equal(before + 1, s.Castle.OutputStock.GetCount(plank));
        Assert.Null(s.Transport.PackageById(p.Id));
        Assert.True(castleFlag.Stacks.IsEmpty);
        var events = s.World.TakeEvents();
        Assert.Contains(events.OfType<EntityRemoved>(), e => e.Id == p.Id && e.Kind == EntityKind.Package);
        Assert.Contains(events.OfType<PackagePile>(), e => e.Package == p.Id && !e.Attached);
    }

    [Fact]
    public void AFreePackageDriftsToTheNearestStorehouseOverTheStreet()
    {
        if (OpenManned() is not { } s) return;
        var plank = s.Castle.OutputStock.Entries.Select(e => e.Key).First(g => g.Key.Contains("plank"));
        int before = s.Castle.OutputStock.GetCount(plank);
        var siteFlag = s.Net.FlagById(s.Site.EntranceFlag)!;
        var castleFlag = s.Net.FlagById(s.Castle.EntranceFlag)!;
        var p = s.Transport.PutPackageOnFlag(siteFlag, plank);
        int put = s.World.Tick;
        TickUntilAssigned(s, p);
        Assert.Same(s.Castle, p.TargetBuilding);
        Assert.Equal(0, s.World.Tick % 5);
        Assert.Equal(castleFlag.Cell, p.NextWaypoint);
        int assigned = s.World.Tick;
        for (int i = 0; i < 1000 && s.Transport.PackageById(p.Id) is not null; i++) s.Tick();
        output.WriteLine($"put on the site's flag before tick {put + 1}, returned to the castle at {assigned}, delivered by {s.World.Tick}");
        Assert.Null(s.Transport.PackageById(p.Id));
        Assert.Equal(before + 1, s.Castle.OutputStock.GetCount(plank));
        Assert.Empty(s.Transport.FreePackages);
    }

    [Fact]
    public void AWaitingPackageKeepsItsWaypointWhenTheStreetLosesItsCarrierAndSearchesAgainAfterTwoHundredChecks()
    {
        if (OpenManned() is not { } s) return;
        var plank = s.Castle.OutputStock.Entries.Select(e => e.Key).First(g => g.Key.Contains("plank"));
        var siteFlag = s.Net.FlagById(s.Site.EntranceFlag)!;
        var castleFlag = s.Net.FlagById(s.Castle.EntranceFlag)!;
        var p = s.Transport.PutPackageOnFlag(siteFlag, plank);
        TickUntilAssigned(s, p);
        Assert.Equal(castleFlag.Cell, p.NextWaypoint);
        // the carrier leaves the street before he claims the package; nobody serves the new order
        s.Hold(s.Street);
        Assert.False(p.Carrier.IsValid);
        s.Net.UnlinkCarrier(s.Street, 1, false);
        Assert.NotEqual(siteFlag.NetContinent(0), castleFlag.NetContinent(0));
        int start = s.World.Tick, count = p.RevalidateCount;
        // every 3rd tick one more check: the waypoint flag is the target flag and the street is still there (S 0064f510)
        while (p.RevalidateCount < TransportSystem.RevalidationLimit)
        {
            s.Tick();
            Assert.True(p.HasNextWaypoint);
            Assert.Equal(castleFlag.Cell, p.NextWaypoint);
            Assert.True(s.World.Tick - start < 3 * TransportSystem.RevalidationLimit + 3);
        }
        Assert.Equal(TransportSystem.RevalidationLimit - count, (s.World.Tick - start + 2) / 3);
        // the 201st check searches again: no goods route any more, so no waypoint; the return building is then dropped
        for (int i = 0; i < 3; i++) s.Tick();
        Assert.Equal(0, p.RevalidateCount);
        Assert.False(p.HasNextWaypoint);
        for (int i = 0; i < 5; i++) s.Tick();
        Assert.Null(p.TargetBuilding);
        Assert.False(p.HasTarget);
        Assert.True(s.Transport.IsFree(p));
    }

    /// <summary>
    /// The carriers' look period as data (<c>GameConfigDef.Settlers.CarrierLookPeriod</c>, the executable's 20 in
    /// <c>WaitForPackage::Update</c> S 0077ac50): with a mod's 7 the waiting carrier claims a package on its flag at its first
    /// look in its id's phase of 7 (<c>PhaseSchedule.IsDue</c>), within 7 ticks.
    /// </summary>
    [Fact]
    public void ACarrierLooksForAPackageAtTheConfiguredPeriod()
    {
        var registry = MatchKit.RegistryWith(r => r.Get(BaseKinds.Config, BaseKinds.GameConfigKey).As<GameConfigDef>().Settlers.CarrierLookPeriod = 7);
        if (registry is null || OpenManned(registry) is not { } s) return;
        var settlers = s.World.System<SettlerSystem>();
        Assert.Equal(7, settlers.Config.Settlers.CarrierLookPeriod);
        var carrier = settlers.ById(s.Street.Carrier)!;
        var plank = s.Castle.OutputStock.Entries.Select(e => e.Key).First(g => g.Key.Contains("plank"));
        var p = s.Transport.PutPackageOnFlag(s.Net.FlagById(s.Site.EntranceFlag)!, plank);
        TickUntilAssigned(s, p);
        Assert.NotNull(p.TargetBuilding);
        int assigned = s.World.Tick;
        for (int i = 0; i < 7 && !p.Carrier.IsValid; i++) s.Tick();
        Assert.Equal(carrier.Id, p.Carrier);
        int claimed = s.World.Tick;
        Assert.InRange(claimed - assigned, 1, 7);
        Assert.True(Core.Game.Settlers.Kernels.PhaseSchedule.IsDue(unchecked((uint)claimed), carrier.IdLo, 7), $"claimed at {claimed}, id phase {carrier.IdLo % 7}");
    }

    [Heavy]
    [Fact]
    public void ACarrierAtAFullFlagGivesThePackageUpAfterThreeHundredSixtyFailedTries()
    {
        if (OpenManned() is not { } s) return;
        var plank = s.Castle.OutputStock.Entries.Select(e => e.Key).First(g => g.Key.Contains("plank"));
        var siteFlag = s.Net.FlagById(s.Site.EntranceFlag)!;
        var castleFlag = s.Net.FlagById(s.Castle.EntranceFlag)!;
        // a flag in the street's middle splits it; the second half gets its carrier from the castle
        var middle = s.Street.Path[2];
        Assert.True(s.World.Execute(new CreateFlag(middle.X, middle.Y), 0).Accepted);
        var m = s.Net.FindFlagAt(0, middle)!;
        var toSite = m.FindLinkToFlag(siteFlag)!;
        var toCastle = m.FindLinkToFlag(castleFlag)!;
        var settlers = s.World.System<SettlerSystem>();
        for (int i = 0; i < 600; i++)
        {
            s.Tick();
            if (settlers.ById(toSite.Carrier) is { } a && a.Cell == toSite.Mid && settlers.ById(toCastle.Carrier) is { } b && b.Cell == toCastle.Mid) break;
        }
        Assert.True(toSite.Carrier.IsValid && toCastle.Carrier.IsValid);
        var p = s.Transport.PutPackageOnFlag(siteFlag, plank);
        TickUntilAssigned(s, p);
        Assert.Equal(m.Cell, p.NextWaypoint);
        // the site's carrier claims the package at his next look (every 20 ticks, in his id's phase)
        for (int i = 0; i < 2 * new GameConfigDef().Settlers.CarrierLookPeriod && !p.Carrier.IsValid; i++) s.Tick();
        Assert.True(p.Carrier.IsValid);
        // the street to the castle loses its carrier and gets none; the middle flag fills with planks nobody takes away
        s.Hold(toCastle);
        s.Net.UnlinkCarrier(toCastle, 1, false);
        for (int i = 0; i < 12; i++) s.Transport.PutPackageOnFlag(m, plank);
        Assert.True(m.Stacks.IsFullForGood(plank));
        s.World.TakeEvents();
        int start = s.World.Tick, pickedUp = -1;
        var messages = new List<(int Tick, MessagePosted Message)>();
        int before = s.Castle.OutputStock.GetCount(plank);
        for (int i = 0; i < 6000 && s.Transport.PackageById(p.Id) is not null; i++)
        {
            s.Tick();
            if (pickedUp < 0 && !p.PlacedOnFlag) pickedUp = s.World.Tick;
            // the flag's messages (the players' low-resources warnings of Player::Update go on beside them)
            messages.AddRange(s.World.TakeEvents().OfType<MessagePosted>().Where(e => e.MessageKey != "!low resources" && e.MessageKey != "!low soldiers")
                .Select(e => (s.World.Tick, e)));
        }
        output.WriteLine($"blocked from tick {start}, picked up at {pickedUp}, messages at {string.Join(", ", messages.Select(x => x.Tick))}, given up at {s.World.Tick}");
        Assert.Null(s.Transport.PackageById(p.Id));
        Assert.Equal(2, messages.Count);
        Assert.All(messages, x => Assert.Equal(TransportSystem.FlagBlockedMessage, x.Message.MessageKey));
        Assert.All(messages, x => Assert.Equal(m.Cell, x.Message.Cell));
        // held one cell before the full flag, the carrier stands on no flag: the good is booked nowhere (S 00557fe0 mode 0)
        Assert.Equal(before, s.Castle.OutputStock.GetCount(plank));
        Assert.Equal(SettlerStates.CarrierWaitForPackage, settlers.ById(toSite.Carrier)!.State);
    }

    [Heavy]
    [Fact]
    public void TheSameSessionTwiceGivesTheSameChecksums()
    {
        if (!MatchKit.Available) return;
        List<uint> Once()
        {
            var s = Open()!;
            var sums = new List<uint>();
            for (int i = 0; i < 1500; i++)
            {
                s.Tick();
                s.World.TakeEvents();
                sums.Add(s.World.ComputeStateHash());
            }
            return sums;
        }
        var a = Once();
        Assert.Equal(a, Once());
        Assert.True(a.Distinct().Count() > 100);
    }

    // ── releases when a building goes, the NeedGoods element model (audit settlers-transport findings 1, 6, 8, 9) ────────

    static void Step(World world)
    {
        world.BeginTick();
        world.UpdateSystems();
        world.TakeEvents();
    }

    // player 0 as a god (a building is finished when placed): a second storehouse joined by a street to the castle's flag, and
    // a flag beyond it (a street from the storehouse's flag away from the castle), so a free package there returns to the
    // storehouse; both streets manned (only streets with a carrier join the goods net, kind 0)
    static (World World, Building Castle, Building Store, Flag Beyond)? OpenTwoStorehouses()
    {
        if (!MatchKit.Available) return null;
        var map = MatchKit.Map(MapName);
        var world = MatchKit.Build(map, MatchKit.WithoutComputers(map) with { GodPlayers = new[] { 0 } });
        var net = world.System<StreetNetSystem>();
        var village = world.System<VillageSystem>();
        var castle = village.DepotBuildings.First(b => b.Owner == 0);
        var castleFlag = net.FlagById(castle.EntranceFlag)!;
        var q = world.System<MapSystem>().Query;
        var types = world.System<PlayerTable>()[0].TribeDef!.Buildings.Select(r => r.Entry!)
            .Where(e => e.Definition is BuildingDef { Depot: true } d && !ReferenceEquals(d, castle.Definition));
        foreach (var type in types)
            foreach (var cell in Enumerable.Range(4, 6).SelectMany(d => HexGrid.Ring(castle.Cell, d)))
            {
                if (!q.CanPlaceBuildingTypeAt((BuildingDef)type.Definition!, cell, 0)) continue;
                if (!world.Execute(new PlaceBuilding(type.OriginalId!.Value, cell.X, cell.Y), 0).Accepted) continue;
                var store = village.BuildingAt(cell)!;
                Assert.True(store.Finished);
                var flag = net.FlagById(store.EntranceFlag)!;
                Assert.True(world.Execute(new StartStreet(castleFlag.Cell.X, castleFlag.Cell.Y, false), 0).Accepted);
                world.Execute(new ExtendStreet(flag.Cell.X, flag.Cell.Y), 0);
                if (flag.FindLinkToFlag(castleFlag) is null)
                {
                    world.Execute(new CancelStreet(), 0);
                    village.RemoveBuilding(store, false);
                    Step(world);
                    continue;
                }
                int far = HexGrid.Distance(flag.Cell, castleFlag.Cell);
                foreach (var c in Enumerable.Range(3, 2).SelectMany(d => HexGrid.Ring(flag.Cell, d)).Where(c => HexGrid.Distance(c, castleFlag.Cell) > far + 1))
                {
                    if (!world.Execute(new CreateFlag(c.X, c.Y), 0).Accepted) continue;
                    var beyond = net.FindFlagAt(0, c)!;
                    Assert.True(world.Execute(new StartStreet(flag.Cell.X, flag.Cell.Y, false), 0).Accepted);
                    world.Execute(new ExtendStreet(c.X, c.Y), 0);
                    if (beyond.FindLinkToFlag(flag) is null)
                    {
                        world.Execute(new CancelStreet(), 0);
                        net.RemoveFlag(beyond.Id);
                        continue;
                    }
                    var streets = new[] { flag.FindLinkToFlag(castleFlag)!, beyond.FindLinkToFlag(flag)! };
                    for (int t = 0; t < 1500 && !streets.All(x => x.Carrier.IsValid); t++) Step(world);
                    Assert.True(streets.All(x => x.Carrier.IsValid));
                    world.TakeEvents();
                    return (world, castle, store, beyond);
                }
                Assert.Fail($"no flag beyond the storehouse at {cell}");
            }
        Assert.Fail("no storehouse placed");
        return null;
    }

    /// <summary>
    /// <c>Depot::dtor</c> S 0055af70 → <c>ReturningGoodSystem::dtor</c> S 0055f330 → <c>ReleaseTargetsOfBuilding</c> S 00650120:
    /// a free package returning to a storehouse that is destroyed loses its target at once and is sent to another storehouse
    /// by the next 5-tick update (<c>PackageNeedSystem::Update</c> S 006506a0).
    /// </summary>
    [Fact]
    public void APackageReturningToAStorehouseThatIsDestroyedGoesToAnotherWithinFiveTicks()
    {
        if (OpenTwoStorehouses() is not { } t) return;
        var (world, castle, store, beyond) = t;
        var transport = world.System<TransportSystem>();
        var plank = castle.OutputStock.Entries.Select(e => e.Key).First(g => g.Key.Contains("plank"));
        var p = transport.PutPackageOnFlag(beyond, plank);
        for (int i = 0; i < 10 && p.TargetBuilding is null; i++) Step(world);
        Assert.Same(store, p.TargetBuilding);
        Assert.Equal(new[] { p.Id }, store.ReturningPackages);
        world.System<VillageSystem>().RemoveBuilding(store, false);
        Assert.Null(p.TargetBuilding);
        Assert.True(transport.IsFree(p));
        Assert.Null(transport.FreePackages.Single(e => ReferenceEquals(e.Package, p)).ReturnBuilding);
        Assert.Empty(store.ReturningPackages);
        int removed = world.Tick;
        for (int i = 0; i < 5 && p.TargetBuilding is null; i++) Step(world);
        output.WriteLine($"storehouse removed after tick {removed}, the package returns to the castle from tick {world.Tick}");
        Assert.Same(castle, p.TargetBuilding);
        Assert.Equal(new[] { p.Id }, castle.ReturningPackages);
    }

    /// <summary>
    /// <c>BuildingOrderingComp::Destroy</c> S 00563c10 unlinks every home settler of a destroyed storehouse, the last first
    /// (<c>Settler_UnlinkHomeBuilding</c> S 0053bf80); the settler destructor S 006568b0 unlinks a settler from its home's list.
    /// The links are made as <c>Settler_LinkDestinationReference</c> S 0053bf50 makes them for a category-3 order.
    /// </summary>
    [Fact]
    public void AStorehousesHomeSettlersLoseTheirHomeWhenItGoesAndADestroyedSettlerLeavesItsHomesList()
    {
        if (OpenTwoStorehouses() is not { } t) return;
        var (world, castle, store, _) = t;
        var settlers = world.System<SettlerSystem>();
        // the carriers of the two streets
        var some = settlers.All.Where(x => x.Player == 0).Take(2).ToList();
        Assert.Equal(2, some.Count);
        foreach (var x in some)
        {
            x.Home = store.Id;
            store.HomeSettlers.Add(x.Id);
        }
        // a destroyed settler leaves the list
        Assert.True(settlers.RemoveSettler(some[0]));
        Assert.Equal(new[] { some[1].Id }, store.HomeSettlers);
        Assert.Equal(EntityId.None, some[0].Home);
        world.System<VillageSystem>().RemoveBuilding(store, false);
        Assert.Empty(store.HomeSettlers);
        Assert.Equal(EntityId.None, some[1].Home);
        Assert.Empty(castle.HomeSettlers);
    }

    /// <summary>
    /// "Returning Good System" (<c>Depot+0x5c</c>) and the ordering component's "Settlers Container" are saved with a depot and
    /// read back (save-format.md Appendix A); saving the loaded world again gives the same bytes.
    /// </summary>
    [Fact]
    public void ReturningPackagesAndHomeSettlersAreSavedAndLoaded()
    {
        if (OpenTwoStorehouses() is not { } t) return;
        var (world, castle, store, beyond) = t;
        var transport = world.System<TransportSystem>();
        var plank = castle.OutputStock.Entries.Select(e => e.Key).First(g => g.Key.Contains("plank"));
        var p = transport.PutPackageOnFlag(beyond, plank);
        for (int i = 0; i < 10 && p.TargetBuilding is null; i++) Step(world);
        Assert.Same(store, p.TargetBuilding);
        var home = world.System<SettlerSystem>().All.First(x => x.Player == 0);
        home.Home = store.Id;
        store.HomeSettlers.Add(home.Id);
        // the world's own save (the session was driven without a SimHost; its timing floats are the start clock's)
        var bytes = world.Save(world.CurrentClock);
        var loaded = World.Load(MatchKit.Catalog(), MatchKit.Registry, SaveGame.Parse(bytes, MatchKit.Registry));
        var loadedStore = loaded.System<VillageSystem>().ById(store.Id)!;
        Assert.Equal(new[] { p.Id }, loadedStore.ReturningPackages);
        Assert.Equal(new[] { home.Id }, loadedStore.HomeSettlers);
        Assert.Equal(store.Id, loaded.System<SettlerSystem>().ById(home.Id)!.Home);
        Assert.True(loaded.Save(loaded.CurrentClock).AsSpan().SequenceEqual(bytes), "saved again, the same bytes");
    }

    // the manned session with two plank requests of the site, both served (each package linked to the first empty element of
    // its good, NeedGoods::LinkPackage S 0064e800), before the first is delivered
    (Session S, RegistryEntry Plank, EntityId First, EntityId Last)? OpenTwoServedPlanks()
    {
        if (OpenManned() is not { } s) return null;
        var plank = s.Castle.OutputStock.Entries.Select(e => e.Key).First(g => g.Key.Contains("plank"));
        s.Site.Requests.AddRequest(plank);
        s.Site.Requests.AddRequest(plank);
        for (int i = 0; i < 400 && !s.Site.Requests.All.All(r => r.Assigned); i++) s.Tick();
        var all = s.Site.Requests.All.ToList();
        Assert.Equal(2, all.Count);
        Assert.All(all, r => Assert.True(r.Assigned));
        output.WriteLine($"both served by tick {s.World.Tick}: {all[0].Package} then {all[1].Package}");
        return (s, plank, all[0].Package, all[1].Package);
    }

    /// <summary>
    /// <c>NeedGoods::CancelRequest</c> S 0064e3a0 with every request of the good served: the last element goes and its package
    /// is let go (<c>NeedSystem::ReleasePackageAndRemoveNeed</c> S 00651b00: a free package); the first stays served.
    /// </summary>
    [Fact]
    public void CancellingARequestWhenAllAreServedFreesThePackageOfTheLastElement()
    {
        if (OpenTwoServedPlanks() is not { } t) return;
        var (s, plank, first, last) = t;
        Assert.True(s.Site.Requests.CancelRequest(plank));
        var left = Assert.Single(s.Site.Requests.All);
        Assert.Equal(first, left.Package);
        var freed = s.Transport.PackageById(last)!;
        Assert.Null(s.Transport.NeedServedBy(freed));
        Assert.True(s.Transport.IsFree(freed));
        Assert.NotNull(s.Transport.NeedServedBy(s.Transport.PackageById(first)!));
        Assert.Single(s.Transport.NeedsOf(s.Site));
    }

    /// <summary>
    /// <c>NeedGoods::ClearAll</c> S 0064e5d0 works from the first element to the last, so the served packages enter the free
    /// packages in element order (the tie-break of <c>FindNearestFreePackage</c> S 006502d0).
    /// </summary>
    [Fact]
    public void ClearingTheRequestsFreesTheServedPackagesFrontToBack()
    {
        if (OpenTwoServedPlanks() is not { } t) return;
        var (s, _, first, last) = t;
        s.Site.Requests.ClearAll();
        Assert.Equal(0, s.Site.Requests.Count);
        Assert.Empty(s.Transport.NeedsOf(s.Site));
        var order = s.Transport.FreePackages.Select(e => e.Package.Id).ToList();
        int a = order.IndexOf(first), b = order.IndexOf(last);
        Assert.True(a >= 0 && b > a, $"free packages {string.Join(", ", order)}");
    }
}
