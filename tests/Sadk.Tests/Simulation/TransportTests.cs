using Core.Game;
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
/// The village's order system does not serve street orders yet: the test serves them the way <c>OrderSystem::Update</c>
/// S 005626c0 does for a street (the castle supplies the carrier good, the carrier is made at its entrance and linked to the
/// street's slot), between two ticks, which stands for step 6 of the next tick. The village's requests go through
/// <see cref="VillageStandIn.FileRequests"/> right after the placement, where the original's placement files them.
/// </para>
/// </summary>
public sealed class TransportTests(ITestOutputHelper output)
{
    const string MapName = "MP_2P_steinfjord";

    // OrderSystem's street orders, served the next tick (the stand-in for the village's order system)
    sealed class StreetOrders(World world) : IStreetNetHooks
    {
        readonly List<(Street Street, RegistryEntry Good, EntityId Order)> pending = new();
        public List<(int Tick, EntityId Carrier, EntityId Street)> Served { get; } = new();
        public bool Paused { get; set; }

        public EntityId? CreateStreetOrder(Street street, RegistryEntry good)
        {
            var id = world.Ids.NewId();
            pending.Add((street, good, id));
            return id;
        }

        public void Serve()
        {
            if (Paused) return;
            var transport = world.System<TransportSystem>();
            var net = world.System<StreetNetSystem>();
            foreach (var (street, good, order) in pending.ToArray())
            {
                if (!street.Attached || street.Start is not { } from) continue;
                // the supplier: the nearest connected depot holding the good or its cost (walking net, the order's flag)
                var supplier = transport.Village.Depots.FirstOrDefault(b =>
                    !b.Construction.IsUnderConstruction && net.FlagById(b.EntranceFlag) is { } e && e.NetContinent(1) == from.NetContinent(1)
                    && (b.OutputStock.HasGood(good) || ((GoodDef)good.Definition!).Costs.All(c => b.OutputStock.GetCount(c.Good!.Entry!) >= c.Amount)));
                if (supplier is null || transport.Village.SpawnCooldown(supplier) != 0) continue;
                if (transport.Village.SpawnCarrier(supplier, good) is not { } carrier) continue;
                pending.Remove((street, good, order));
                street.Orders.Remove(order);
                net.LinkCarrier(street, carrier.Id, street.Carrier.IsValid ? 2 : 1);
                Served.Add((world.Tick, carrier.Id, street.Id));
            }
        }
    }

    sealed record Session(World World, StreetNetSystem Net, TransportSystem Transport, StreetOrders Orders, Building Castle, Building Site,
        Street Street)
    {
        public void Tick()
        {
            Orders.Serve();
            World.BeginTick();
            World.UpdateSystems();
        }
    }

    static Session? Open()
    {
        if (!MatchKit.Available) return null;
        var map = MatchKit.Map(MapName);
        var world = MatchKit.Build(map, MatchKit.Setup(map));
        var net = world.System<StreetNetSystem>();
        var transport = world.System<TransportSystem>();
        var orders = new StreetOrders(world);
        net.AddHooks(orders);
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
            transport.StandIn!.FileRequests(site);
            var siteFlag = net.FlagById(site.EntranceFlag)!;
            Assert.True(world.Execute(new StartStreet(siteFlag.Cell.X, siteFlag.Cell.Y, false), 0).Accepted);
            world.Execute(new ExtendStreet(castleFlag.Cell.X, castleFlag.Cell.Y), 0);
            street = siteFlag.Links.Select(l => l.Street).FirstOrDefault(s => ReferenceEquals(s.End, castleFlag) || ReferenceEquals(s.Start, castleFlag));
            break;
        }
        Assert.NotNull(site);
        Assert.NotNull(street);
        world.TakeEvents();
        return new Session(world, net, transport, orders, castle, site!, street!);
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
    static Session? OpenManned()
    {
        if (Open() is not { } s) return null;
        s.Transport.ClearRequests(s.Site);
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
        s.Orders.Paused = true;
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
        // the street to the castle loses its carrier and gets none; the middle flag fills with planks nobody takes away
        s.Orders.Paused = true;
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
            messages.AddRange(s.World.TakeEvents().OfType<MessagePosted>().Select(e => (s.World.Tick, e)));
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
                sums.Add(s.World.ComputeChecksum());
            }
            return sums;
        }
        var a = Once();
        Assert.Equal(a, Once());
        Assert.True(a.Distinct().Count() > 100);
    }
}
