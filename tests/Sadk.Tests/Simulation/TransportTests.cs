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

        public EntityId? CreateStreetOrder(Street street, RegistryEntry good)
        {
            var id = world.Ids.NewId();
            pending.Add((street, good, id));
            return id;
        }

        public void Serve()
        {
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
        output.WriteLine($"street {s.Street}, length {s.Street.Length}; castle {s.Castle}");
        Assert.NotEmpty(requested);
        var before = requested.Distinct().ToDictionary(g => g, g => s.Castle.OutputStock.GetCount(g));
        int firstOrder = -1, linked = -1, atMid = -1, firstPackage = -1, firstPickup = -1;
        var deliveries = new List<(int Tick, string Good)>();
        var events = new List<SimEvent>();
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
        }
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
