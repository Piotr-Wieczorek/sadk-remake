using Core.Game;
using Core.Game.Map;
using Core.Game.Net;
using Core.Game.Net.Kernels;
using Core.Game.Settlers;
using Core.Game.Transport;
using Core.Game.Village;
using Sadk.Engine.Content;
using Sadk.Engine.Simulation;
using Xunit.Abstractions;

namespace Sadk.Tests.Simulation;

/// <summary>
/// The logistics ideas of the accessibility pass (docs/remake/mods.md §14.4) as mods write them, each loaded with core.game
/// from its assembly (tests/TestMods): a warehouse that refuses a good (<c>transport.returnDepot</c>,
/// <see cref="TransportSystem.SendOut"/>), the Scots' street upgrade (<c>net.streetUpgrade</c>, <c>movement.stepSpeed</c>),
/// the anti-stall overflow place and the router's account (<c>transport.flagOverflow</c>, <see cref="NextHopPurpose"/>), and
/// core.game's water streets limited by their length (<c>net.waterStreet</c>, a match setting). The mods use only the marked surface.
/// </summary>
public sealed class LogisticsModTests(ITestOutputHelper output)
{
    const string MapName = "MP_2P_steinfjord";

    static SimulationCatalog With<T>(string id) => MatchKit.Catalog(new SimulationSource(id, new[] { typeof(T).Assembly }));

    static void Step(World world)
    {
        world.BeginTick();
        world.UpdateSystems();
        world.TakeEvents();
    }

    // player 0 as a god (a building is finished when placed), no computer players: a second storehouse joined by a manned
    // street to the castle's flag (TransportTests.OpenTwoStorehouses without the flag beyond)
    static (World World, Building Castle, Building Store)? CastleAndStorehouse(SimulationCatalog catalog)
    {
        if (!MatchKit.Available) return null;
        var map = MatchKit.Map(MapName);
        var world = MatchKit.Build(map, MatchKit.WithoutComputers(map) with { GodPlayers = new[] { 0 } }, catalog);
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
                var flag = net.FlagById(store.EntranceFlag)!;
                Assert.True(world.Execute(new StartStreet(castleFlag.Cell.X, castleFlag.Cell.Y, false), 0).Accepted);
                world.Execute(new ExtendStreet(flag.Cell.X, flag.Cell.Y), 0);
                if (flag.FindLinkToFlag(castleFlag) is not { } street)
                {
                    world.Execute(new CancelStreet(), 0);
                    village.RemoveBuilding(store, false);
                    Step(world);
                    continue;
                }
                for (int t = 0; t < 1500 && !street.Carrier.IsValid; t++) Step(world);
                Assert.True(street.Carrier.IsValid);
                return (world, castle, store);
            }
        Assert.Fail("no storehouse placed");
        return null;
    }

    // ── idea 2: a warehouse refuses a good ──────────────────────────────────────────────────────────────────────────────

    /// <summary>
    /// The castle forbids planks: every 20 ticks it sends one out (<see cref="TransportSystem.SendOut"/>), the carrier puts it
    /// down at its flag, and the free package goes to the storehouse, because the castle refuses it
    /// (<c>transport.returnDepot</c>); the base choice would have put it back into the castle's stock. Switching the castle's
    /// flag for planks on (it pulls them in) lifts the ban.
    /// </summary>
    [Fact]
    public void AForbiddenGoodLeavesTheCastleForTheStorehouse()
    {
        if (CastleAndStorehouse(With<WarehouseBanMod.Bans>("warehouseban")) is not var (world, castle, store)) return;
        var plank = castle.OutputStock.Entries.Select(e => e.Key).First(g => g.Key.Contains("plank"));
        int before = store.OutputStock.GetCount(plank);
        var bans = world.System<WarehouseBanMod.Bans>();
        Assert.True(world.Execute(new WarehouseBanMod.Forbid(castle.Id.Value, plank.Id, true), 0).Accepted);
        Assert.False(world.Execute(new WarehouseBanMod.Forbid(castle.Id.Value, plank.Id, true), 1).Accepted);
        Assert.True(bans.Forbids(castle, plank));
        Assert.IsType<WarehouseBanMod.RefusingDepots>(world.System<TransportSystem>().ReturnDepot);
        for (int t = 0; t < 1500 && store.OutputStock.GetCount(plank) < before + 3; t++) Step(world);
        output.WriteLine($"planks in the storehouse {before} → {store.OutputStock.GetCount(plank)} by tick {world.Tick}");
        Assert.True(store.OutputStock.GetCount(plank) >= before + 3);
        world.System<VillageSystem>().ToggleGoodFlag(castle, plank);
        Step(world);
        Assert.False(bans.Forbids(castle, plank));
    }

    /// <summary>
    /// Without the mod a unit sent out comes straight back: the base return depot of a package on the castle's flag is the
    /// castle itself, so its stock is the same a few ticks later.
    /// </summary>
    [Fact]
    public void WithoutARefusalAUnitSentOutReturnsToItsDepot()
    {
        if (CastleAndStorehouse(MatchKit.Catalog()) is not var (world, castle, store)) return;
        var transport = world.System<TransportSystem>();
        var plank = castle.OutputStock.Entries.Select(e => e.Key).First(g => g.Key.Contains("plank"));
        int inStore = store.OutputStock.GetCount(plank);
        Package? p = null;
        for (int t = 0; t < 40 && (p = castle.SendOut(plank)) is null; t++) Step(world);
        Assert.NotNull(p);
        Assert.Null(store.SendOut(world.Registry!.Get("good", "coinBav")));         // nothing of it in stock (or not ready)
        for (int t = 0; t < 400 && transport.PackageById(p!.Id) is not null; t++) Step(world);
        Assert.Null(transport.PackageById(p!.Id));
        Assert.Equal(inStore, store.OutputStock.GetCount(plank));
    }

    // ── idea 6: the Scots' street upgrade ───────────────────────────────────────────────────────────────────────────────

    /// <summary>
    /// The mod's rules wrap core.game's: a busy Scots land street is upgraded and then orders its first carrier again; a Scots
    /// carrier on his upgraded street runs 1.2 times as fast with the slope ignored; the Bavarians keep the original's rules.
    /// </summary>
    [Fact]
    public void TheScotsUpgradeTheirStreetsAndTheirCarriersRunFaster()
    {
        if (!MatchKit.Available) return;
        var rules = With<ScotsRoadsMod.ScotsCarriersRun>("scotsroads").Rules;
        var upgrade = rules.Get<IStreetUpgradeRule>();
        var step = rules.Get<IStepSpeedRule>();
        var scots = MatchKit.Registry.Get<TribeDef>("tribe", "scots");
        var bavarians = MatchKit.Registry.Get<TribeDef>("tribe", "bavarians");
        Assert.Null(scots.SecondCarrier);
        var busy = new StreetUpgradeQuery(0, scots, StreetType.Land, 131f, null, true, false, false);
        Assert.True(upgrade.Upgrades(busy));
        Assert.False(upgrade.Upgrades(busy with { AverageTraffic = 130f }));
        Assert.Equal(StreetOrder.FirstCarrier, upgrade.Order(busy with { Type = StreetType.Upgraded, FirstCarrierValid = false }));
        Assert.Equal(StreetOrder.None, upgrade.Order(busy with { Type = StreetType.Upgraded }));
        // the original's: a tribe without a second carrier never upgrades
        Assert.False(new CoreGameStreetUpgrade().Upgrades(busy));
        Assert.False(upgrade.Upgrades(busy with { Tribe = bavarians }));

        // the kernel with the mod's rule: the 6001st update upgrades the Scots street, and it orders a first carrier
        var traffic = new StreetTraffic { TrafficCount = 27, TickCounter = 6000 };
        Assert.Equal(StreetOrder.FirstCarrier, traffic.Update(10, upgrade, busy with { FirstCarrierValid = false }, out bool upgraded));
        Assert.True(upgraded);
        Assert.Equal(StreetType.Upgraded, traffic.Type);

        var carrier = scots.Entry!;                    // any profession: the rule reads the street and the tribe
        var on = new StepSpeedQuery(0, scots, SettlerType.Carrier, carrier, false, 0.6f, 0.058f, StreetType.Upgraded);
        Assert.Equal(new StepSpeed(1f, 0.058f * 1.2f), step.Step(on));
        Assert.Equal(new StepSpeed(0.6f, 0.058f), step.Step(on with { OwnStreet = StreetType.Land }));
        Assert.Equal(new StepSpeed(0.6f, 0.058f), step.Step(on with { Tribe = bavarians }));
        Assert.Equal(new StepSpeed(0.6f, 0.058f), new OriginalStepSpeed().Step(on));
    }

    // ── idea 8: anti-stall ──────────────────────────────────────────────────────────────────────────────────────────────

    /// <summary>
    /// With one overflow place per flag (<c>transport.flagOverflow</c>) a full flag takes one more package: it lies in the
    /// overflow place, the flag's view lists it as a seventh stack, the flag is not empty, and a save and load put it back there.
    /// The router's account is charged for routes only (<see cref="NextHopPurpose.Route"/>).
    /// </summary>
    [Fact]
    public void AFullFlagTakesOneMorePackageInItsOverflowPlace()
    {
        if (CastleAndStorehouse(With<AntiStallMod.Routes>("antistall")) is not var (world, castle, store)) return;
        var transport = world.System<TransportSystem>();
        var net = world.System<StreetNetSystem>();
        var flag = net.FlagById(store.EntranceFlag)!;
        Assert.Equal(1, flag.Stacks.OverflowCapacity);
        var plank = castle.OutputStock.Entries.Select(e => e.Key).First(g => g.Key.Contains("plank"));
        for (int i = 0; i < 100 && !flag.Stacks.IsFullForGood(plank); i++) transport.PutPackageOnFlag(flag, plank);
        Assert.True(flag.Stacks.IsFullForGood(plank));
        int onStacks = flag.Stacks.Packages.Count();
        Assert.Empty(flag.Stacks.Overflow);
        var extra = transport.PutPackageOnFlag(flag, plank);
        Assert.Equal(new[] { extra }, flag.Stacks.Overflow);
        Assert.Equal(onStacks + 1, flag.Stacks.Packages.Count());
        Assert.False(flag.Stacks.HasOverflowRoom);
        var views = new List<FlagStackView>();
        Assert.True(((IStreetNetView)net).StacksOf(flag.Id, views));
        Assert.Equal(FlagStacksCount + 1, views.Count);
        Assert.Equal(new[] { extra.Id }, views[^1].Packages);

        var catalog = With<AntiStallMod.Routes>("antistall");
        var loaded = World.Load(catalog, MatchKit.Registry, SaveGame.Parse(world.Save(world.CurrentClock), MatchKit.Registry));
        var loadedFlag = loaded.System<StreetNetSystem>().FlagById(flag.Id)!;
        Assert.Equal(new[] { extra.Id }, loadedFlag.Stacks.Overflow.Select(p => p.Id));
        Assert.Equal(world.ComputeChecksum(), loaded.ComputeChecksum());

        // the router is charged for a route, not for a probe
        var routes = world.System<AntiStallMod.Routes>();
        int routed = routes.Routed;
        var castleFlag = net.FlagById(castle.EntranceFlag)!;
        Assert.Equal(castleFlag.Cell, transport.NextHopOf(extra, flag, castleFlag, NextHopPurpose.Probe));
        Assert.Equal(routed, routes.Routed);
        Assert.Equal(castleFlag.Cell, transport.NextHopOf(extra, flag, castleFlag, NextHopPurpose.Route));
        Assert.Equal(routed + 1, routes.Routed);
    }

    static int FlagStacksCount => Core.Game.Transport.Kernels.FlagStacks<Package>.StackCount;

    /// <summary>
    /// A carrier walking to a full flag is admitted by ticket into its overflow place (his package is registered there while
    /// still in his hands); the next flag test admits him again and the drop lets go, as for a package registered on a stack.
    /// The overflow place counted his own package as a stranger's before: the flag refused him and the drop kept the package
    /// in his hands, so he stepped back and walked to the flag again for as long as its stacks stayed full.
    /// </summary>
    [Fact]
    public void ACarrierRegisteredInTheOverflowPlaceIsAdmittedAndLetsGo()
    {
        if (CastleAndStorehouse(With<AntiStallMod.Routes>("antistall")) is not var (world, castle, store)) return;
        var transport = world.System<TransportSystem>();
        var net = world.System<StreetNetSystem>();
        var flag = net.FlagById(store.EntranceFlag)!;
        var castleFlag = net.FlagById(castle.EntranceFlag)!;
        var carrier = (Carrier)world.System<SettlerSystem>().ById(castleFlag.FindLinkToFlag(flag)!.Carrier)!;
        Assert.False(carrier.Package.IsValid);
        var plank = castle.OutputStock.Entries.Select(e => e.Key).First(g => g.Key.Contains("plank"));
        for (int i = 0; i < 100 && !flag.Stacks.IsFullForGood(plank); i++) transport.PutPackageOnFlag(flag, plank);
        var p = transport.CreateCarriedPackage(carrier, plank);
        // the ticket admission: announced, then registered on the flag, in the overflow place
        Assert.False(transport.TryPlacePackageOnFlag(carrier, flag));
        Assert.True(transport.TryPlacePackageOnFlag(carrier, flag));
        Assert.Same(flag, p.FlagRef);
        Assert.Equal(new[] { p }, flag.Stacks.Overflow);
        // admitted again on the next test, and the drop lets go of it
        Assert.True(transport.TryPlacePackageOnFlag(carrier, flag));
        Assert.Equal(0, p.BlockedCount);
        Assert.True(transport.Admission.CanDrop(new FlagAdmissionContext(transport, carrier, p, flag), false));
        // another package is refused: the overflow place is taken
        var other = transport.CreatePackage(0, plank, castleFlag.Cell, default);
        Assert.False(transport.Admission.CanDrop(new FlagAdmissionContext(transport, carrier, other, flag), false));
    }

    /// <summary>
    /// core.game's flag has no overflow place: the extra package lies on no stack (the original's quirk of S 0066b730).
    /// </summary>
    [Fact]
    public void TheOriginalsFlagHasNoOverflowPlace()
    {
        if (CastleAndStorehouse(MatchKit.Catalog()) is not var (world, _, store)) return;
        var flag = world.System<StreetNetSystem>().FlagById(store.EntranceFlag)!;
        Assert.Equal(0, flag.Stacks.OverflowCapacity);
        Assert.False(flag.Stacks.HasOverflowRoom);
    }

    // ── idea 9: core.game's water streets limited by their length ───────────────────────────────────────────────────────

    /// <summary>
    /// core.game crosses shallow water of any length; with its match setting <c>core.game.longWaterStreets</c> it crosses any
    /// depth up to <c>core.game.waterStreetLength</c> water cells, and off (its default) the original's rule runs.
    /// </summary>
    [Fact]
    public void LongWaterStreetsCrossDeepWaterUpToTheirLength()
    {
        var core = MatchKit.Catalog().Rules.Get<IWaterStreetRule>();
        var cell = new WaterStreetCellQuery(0, new MapPos(10, 10), 150, 100);
        Assert.False(core.AllowsCell(cell));
        Assert.True(core.AllowsCell(cell with { Depth = 100 }));
        Assert.False(core.AllowsCell(cell with { Depth = 0 }));
        Assert.True(core.AllowsLength(new WaterStreetLengthQuery(0, 500)));

        var longStreets = MatchKit.CoreGameCatalog(("longWaterStreets", "true")).Rules.Get<IWaterStreetRule>();
        Assert.IsType<WaterStreetsByLength>(longStreets);
        Assert.True(longStreets.AllowsCell(cell));
        Assert.False(longStreets.AllowsCell(cell with { Depth = 0 }));
        Assert.True(longStreets.AllowsLength(new WaterStreetLengthQuery(0, 12)));
        Assert.False(longStreets.AllowsLength(new WaterStreetLengthQuery(0, 13)));
        var shorter = MatchKit.CoreGameCatalog(("longWaterStreets", "true"), ("waterStreetLength", "5")).Rules.Get<IWaterStreetRule>();
        Assert.False(shorter.AllowsLength(new WaterStreetLengthQuery(0, 6)));
        // switched off, the layer is not in the match's rules: the original's rule runs
        var off = MatchKit.CoreGameCatalog().Rules;
        Assert.Equal(new[] { "core.game:Core.Game.Net.OriginalWaterStreet" }, off.Find("net.waterStreet")!.Layers.Select(l => l.ToString()));
        Assert.Equal(new OriginalWaterStreet().AllowsCell(cell), off.Get<IWaterStreetRule>().AllowsCell(cell));
        Assert.Equal(new OriginalWaterStreet().AllowsLength(new WaterStreetLengthQuery(0, 13)), off.Get<IWaterStreetRule>().AllowsLength(new WaterStreetLengthQuery(0, 13)));
    }
}
