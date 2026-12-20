using Core.Game;
using Core.Game.Map;
using Core.Game.Net;
using Core.Game.Transport;
using Core.Game.Village;
using Sadk.Engine.Content;
using Sadk.Engine.Simulation;
using SimTestTypes;

namespace Sadk.Tests.Simulation;

/// <summary>
/// <c>transport.goodsOrders</c> (<see cref="IGoodsOrders"/>, mod-surface.md E1): the need dispatcher's choices as a piece. A
/// layer that asks the base game's for every step leaves the match as it was (the state hash after 1500 ticks equal) while it
/// is asked; one that finds no supplier and no free package keeps a construction site's needs open.
/// </summary>
public sealed class GoodsOrdersTests
{
    static (World World, Sadk.Session.SimHost Host, Building Site)? Site(params Type[] mod)
    {
        if (!MatchKit.Available) return null;
        var registry = MatchKit.Registry;
        var map = MatchMaps.Load(MatchKit.Vfs, registry, "MP_2P_steinfjord");
        var setup = MatchKit.WithoutComputers(map);
        // the source of SpawnAfterSettlers' namespace, settlertest
        var catalog = mod.Length == 0 ? MatchKit.Catalog() : MatchKit.Catalog(SimulationSource.Of("settlertest", mod));
        var world = new World(catalog, setup, new WorldInputs(registry, map.Map));
        var village = world.System<VillageSystem>();
        var net = world.System<StreetNetSystem>();
        var castle = village.Buildings.First(b => b.Owner == 0);
        var castleFlag = net.FlagById(castle.EntranceFlag)!;
        var type = registry.Entries(BaseKinds.Building).First(x => x.Key == "woodCutter");
        var path = new List<MapPos>();
        var cell = HexGrid.Spiral(castle.Cell, 12).First(c => HexGrid.Distance(c, castle.Cell) >= 4
            && world.System<MapSystem>().Query.CanPlaceBuildingTypeAt(type.As<BuildingDef>(), c, 0)
            && ((IStreetNetQueries)net).PreviewStreet(0, StreetType.Land, new[] { castleFlag.Cell }, HexGrid.Step(c, 1), path) && path.Count >= 2);
        Assert.True(world.Execute(new PlaceBuilding(type.OriginalId!.Value, cell.X, cell.Y), 0).Accepted);
        Assert.NotNull(net.BuildStreet(0, new[] { castleFlag.Cell }.Concat(path).ToList(), StreetType.Land));
        return (world, MatchKit.Host(world), village.BuildingAt(cell)!);
    }

    [Heavy]
    [Fact]
    public void ALayerAskingTheBaseGamesLeavesTheMatchAsItWas()
    {
        if (Site() is not var (plain, plainHost, _)) return;
        var (counted, countedHost, _) = Site(typeof(CountedGoodsOrders))!.Value;
        var orders = Assert.IsType<CountedGoodsOrders>(counted.System<TransportSystem>().GoodsOrders);
        Assert.IsType<GoodsOrderService>(orders.Next);
        plainHost.Step(1500);
        countedHost.Step(1500);
        // the dispatcher asks the layer (the base game's service alone it runs directly, without asking it)
        Assert.True(orders.Selects > 0 && orders.Suppliers > 0 && orders.FreeTests > 0, $"{orders.Selects} {orders.Suppliers} {orders.FreeTests}");
        // the systems' states (the world's own part records the mod set, which differs)
        Assert.Equal(plain.ComputeStateHashes().Where(h => h.Id != World.HeadPart), counted.ComputeStateHashes().Where(h => h.Id != World.HeadPart));
    }

    /// <summary>
    /// A package's target is a link (mod-surface.md P14): <see cref="TransportSystem.AssignToNeed"/> gives a package a mod made
    /// on the castle's flag to an open need of the site, both sides set (the need served by it, the package's target the
    /// site); routed at once (<see cref="TransportSystem.SetNextHop"/>), the transport carries it there, where the need is
    /// delivered.
    /// </summary>
    [Heavy]
    [Fact]
    public void AModGivesAPackageToANeedThroughTheLink()
    {
        if (Site(typeof(NoSupplies), typeof(SpawnAfterSettlers)) is not var (world, host, site)) return;
        var transport = world.System<TransportSystem>();
        var net = world.System<StreetNetSystem>();
        NeedGood? need = null;
        // a need of the site, and a carrier on every street of the castle's net (a package is routed over manned streets)
        for (int i = 0; i < 3000 && (need is null || net.Streets(0).Any(st => !st.Carrier.IsValid)); i++)
        {
            host.Step(1);
            need = transport.NeedsOf(site).FirstOrDefault(n => n.Serving is null);
        }
        Assert.NotNull(need);
        var castle = world.System<VillageSystem>().Buildings.First(b => b.Owner == 0 && b.Id != site.Id);
        var flag = net.FlagById(castle.EntranceFlag)!;
        Package? package = null;
        var hook = world.System<SpawnAfterSettlers>();
        hook.OnUpdate = _ =>                                                  // in a tick, as a mod's system does it
        {
            package = transport.CreatePackage(0, need!.Good, flag.Cell, default);
            transport.AttachToFlag(package, flag);
            transport.OnPlacedOnFlag(package);
            transport.AssignToNeed(package, need);
            transport.SetNextHop(package, flag.Cell);                         // routed now, not at the next revalidation
            hook.OnUpdate = null;
        };
        host.Step(1);
        Assert.NotNull(package);
        Assert.Same(package, need!.Serving);
        Assert.Same(site, package!.TargetBuilding);
        Assert.True(package.HasTarget);
        Assert.Same(need, transport.NeedServedBy(package));
        Assert.True(package.HasNextWaypoint);
        for (int i = 0; i < 1500 && transport.PackageById(package.Id) is not null; i++) host.Step(1);
        Assert.Null(transport.PackageById(package.Id));                      // delivered
        Assert.DoesNotContain(need, transport.NeedsOf(site));
    }

    [Heavy]
    [Fact]
    public void ALayerWithoutSuppliesKeepsTheSitesNeedsOpen()
    {
        if (Site() is not var (plain, plainHost, plainSite)) return;
        var (dry, dryHost, drySite) = Site(typeof(NoSupplies))!.Value;
        bool plainServed = false, dryServed = false, dryNeeds = false;
        for (int i = 0; i < 1500; i++)
        {
            plainHost.Step(1);
            dryHost.Step(1);
            plainServed |= plain.System<TransportSystem>().NeedsOf(plainSite).Any(n => n.Serving is not null);
            var needs = dry.System<TransportSystem>().NeedsOf(drySite);
            dryNeeds |= needs.Count > 0;
            dryServed |= needs.Any(n => n.Serving is not null);
        }
        Assert.True(plainServed, "the base game's serves the site's needs");
        Assert.True(dryNeeds, "the site asks for goods");
        Assert.False(dryServed, "no need is served without supplies");
    }
}
