using Core.Game;
using Core.Game.Entities;
using Core.Game.Map;
using Core.Game.Navy;
using Core.Game.Net;
using Core.Game.Rendering.Buildings;
using Core.Game.Transport;
using Core.Game.Village;
using Sadk.Engine.Content;
using Sadk.Engine.Registry;
using Sadk.Engine.Simulation;
using Sadk.Engine.Simulation.ReadModel;
using Sadk.Session;
using Xunit.Abstractions;

namespace Sadk.Tests.Simulation.ReadModel;

/// <summary>
/// The world's drawing from the change stream (sim-boundary.md §4.4, pattern 3): what the drawing of each group uses, rebuilt
/// only from the tick records (an <see cref="IStreamProbe"/> per group), equals what the live world's views say after every
/// tick, read as the drawing read them before the group came with the records. The matches and their set-up are the settlers'
/// (<see cref="SettlerStreamTests.LongMatch"/>): a short free game on steinfjord in the light suite, the long runs on
/// steinfjord, Ship Ahoi (with the sea attack) and C01 as <c>[Heavy]</c>. The host runs with its fences, so no announcement
/// takes a random number or an id; a match ticked without any collection ends in the same state hash.
/// </summary>
public sealed class WorldStreamTests(ITestOutputHelper output)
{
    [Fact]
    public void TheGoodsFollowAFreeGameRecordByRecord()
    {
        if (!MatchKit.Available) return;
        var goods = new GoodsProbe();
        Short(goods);
        output.WriteLine($"MP_2P_steinfjord: {goods}");
        Assert.True(goods.Carried > 0 && goods.Lying > 0 && goods.StockChanges > 0 && goods.SitesCompared > 0, goods.ToString());
    }

    [Fact]
    public void TheBuildingsFollowAFreeGameRecordByRecord()
    {
        if (!MatchKit.Available) return;
        var buildings = new BuildingsProbe();
        Short(buildings);
        output.WriteLine($"MP_2P_steinfjord: {buildings}");
        Assert.True(buildings.Changes > 0 && buildings.Compared > 0 && buildings.WithEntrance > 0 && buildings.Flags > 0, buildings.ToString());
    }

    [Fact]
    public void TheAnimalsAndDepositsFollowAFreeGameRecordByRecord()
    {
        if (!MatchKit.Available) return;
        var animals = new AnimalsProbe();
        var growth = new GrowthProbe();
        Short(animals, growth);
        output.WriteLine($"MP_2P_steinfjord: animals: {animals}\n  deposits: {growth}");
        Assert.True(animals.Compared > 0 && animals.Walking > 0, animals.ToString());
        Assert.True(growth.Compared > 0, growth.ToString());
    }

    /// <summary>
    /// Growth and removal, which a short free game does not reach: deposits sown beside grown ones grow to their full size
    /// (the course's start, its steps and its end), one is harvested (a next stage, or its removal) and a grown and a growing
    /// one are killed (the removal counter's course, the removal).
    /// </summary>
    [Fact]
    public void TheDepositsGrowthAndRemovalFollowRecordByRecord()
    {
        if (!MatchKit.Available) return;
        var loaded = MatchKit.Map("MP_2P_steinfjord");
        var world = MatchKit.Build(loaded, MatchKit.WithoutComputers(loaded));
        var resources = world.System<ResourceSystem>();
        var growth = new GrowthProbe();
        var grown = resources.Deposits.Where(d => d.Definition is { GrowingSpeed: > 0f } && d.Growth >= 1f && d.DepletedTicks == 0).Take(8).ToList();
        Assert.True(grown.Count == 8, $"{grown.Count} grown deposits of a growing type");
        // sown before the first tick (a new deposit draws its vertex from the simulation's generator, which the host's fences
        // allow only in a tick or a command): they come with the build's record, their course with its announcements
        var sown = new List<Deposit>();
        foreach (var d in grown.Take(4))
            foreach (var c in HexGrid.Spiral(d.Cell, 5))
            {
                if (!resources.CanPlaceDepositAt(c, d.Definition!) || resources.CreateDepositFromScript(d.Type!, c, false) is not { } made) continue;
                sown.Add(made);
                break;
            }
        // harvested before the first tick as well (a next stage takes an id)
        resources.HarvestDepositAt(grown[5].Cell);
        var run = new SettlerStreamTests.Run(world, output, [growth], compareSettlers: false);
        for (int t = 0; t < 1300; t++)
        {
            if (t == 30) resources.KillDepositAt(grown[4].Cell);
            if (t == 60 && sown.Count > 1) resources.KillDepositAt(sown[^1].Cell);
            run.Step();
        }
        output.WriteLine($"MP_2P_steinfjord: {sown.Count} sown, {sown.Count(d => d.Growth >= 1f)} of them grown at tick {world.Tick}; {growth}");
        Assert.True(sown.Count >= 2 && sown.Any(d => d.Growth >= 1f), $"{sown.Count} sown");
        Assert.True(growth.Changes > 0 && growth.Steps > 0 && growth.Growing > 0 && growth.Depleting > 0, growth.ToString());
        // a course costs an event where it starts and where it ends, not one per tick
        Assert.True(growth.Changes < 60, growth.ToString());
    }

    /// <summary>
    /// A building's buffs (in its render inputs), which no free game of the proofs reaches: a sacrifice whose modifier the start
    /// castle shows as a buff (the armour of military buildings, or the territory's range) runs from the first tick, so the buff
    /// comes to hold with a record.
    /// </summary>
    [Fact]
    public void TheBuildingsBuffsFollowASacrificeRecordByRecord()
    {
        if (!MatchKit.Available) return;
        var loaded = MatchKit.Map("MP_2P_steinfjord");
        var world = MatchKit.Build(loaded, MatchKit.WithoutComputers(loaded));
        var sacrifices = world.System<Core.Game.Sacrifices.SacrificeSystem>();
        var entry = world.Registry!.EntriesById(BaseKinds.Sacrifice).First(e => e.Definition is SacrificeDef { Target: SacrificeTarget.Owner } d
            && d.Effects.Any(x => x.Type is SacrificeEffectType.BuildingArmor or SacrificeEffectType.ExpandTerritory));
        var def = (SacrificeDef)entry.Definition;
        // before the first tick (a building takes ids, which the host's fences allow only in a tick or a command): a flame of
        // player 0 with the sacrifice researched and ordered and its cost delivered, as SacrificeTests does; the flame's update
        // starts it in the first tick
        var flame = SacrificeTests.PlaceFlame(world, 0);
        sacrifices.PlayerData(0).Research.Researched[entry.OriginalId!.Value] = 0;
        Assert.True(world.Execute(new Core.Game.Sacrifices.OrderSacrifice(flame.Id.Value, entry.OriginalId!.Value), 0).Accepted);
        flame.Requests.ClearAll();
        foreach (var cost in def.Costs) flame.InputStock.AddEntry(cost.Good!.Entry!, cost.Amount);
        var buildings = new BuildingsProbe();
        var run = new SettlerStreamTests.Run(world, output, [buildings], compareSettlers: false);
        int ended = -1;
        for (int t = 0; t < def.Duration + 200 && ended < 0; t++)
        {
            run.Step();
            if (t > 0 && sacrifices.RunningOf(0).Count == 0) ended = t;
        }
        for (int t = 0; t < 20; t++) run.Step();
        output.WriteLine($"MP_2P_steinfjord: {entry.Key} (duration {def.Duration}) {(ended < 0 ? "still running" : $"over after {ended} steps")} at tick {world.Tick}; {buildings}");
        Assert.True(buildings.Buffed > 0, buildings.ToString());
        // and holds no longer after the sacrifice's end
        Assert.True(ended >= 0 && buildings.Buffed < buildings.BuffTests, buildings.ToString());
    }

    [Fact]
    public void TheShipsAndRoutesFollowAFerryRecordByRecord()
    {
        if (!MatchKit.Available) return;
        var ships = new ShipsProbe();
        var run = SeaCargo([ships], _ => false, 400);
        output.WriteLine($"sea cargo: tick {run.World.Tick}: {ships}");
        Assert.True(ships.Compared > 0 && ships.Unfinished > 0 && ships.Served > 0 && ships.Unserved > 0 && ships.WorkSteps > 0, ships.ToString());
    }

    // a short free game on steinfjord with the probes, compared after every tick; then the same match ticked without any
    // collection (no samples, no announcements) must be in the same state: announcing only reads
    void Short(params IStreamProbe[] probes)
    {
        var world = MatchKit.Build(MatchKit.Map("MP_2P_steinfjord"));
        var run = new SettlerStreamTests.Run(world, output, probes, compareSettlers: false);
        for (int t = 0; t < 600; t++) run.Step();
        var plain = MatchKit.Build(MatchKit.Map("MP_2P_steinfjord"));
        while (plain.Tick < world.Tick)
        {
            plain.BeginTick();
            plain.UpdateSystems();
            plain.TakeEvents();
        }
        Assert.Equal(plain.ComputeStateHash(), world.ComputeStateHash());
    }

    /// <summary>
    /// The record path's garbage and cost: once a tick's announcements were made, announcing again (nothing changed) emits
    /// nothing and allocates nothing, source by source; the time of one announcement per source is reported (Debug or Release
    /// as the test runs).
    /// </summary>
    [Fact]
    public void AnnouncingAnUnchangedTickAnnouncesNothingAndAllocatesNothing()
    {
        if (!MatchKit.Available) return;
        var world = MatchKit.Build(MatchKit.Map("MP_6P_ship_ahoi"));
        var host = MatchKit.GameSpeedHost(world);
        host.Step(2500);
        world.AnnounceRenderInputs();
        world.TakeEvents();
        int sources = 0;
        foreach (var system in world.Systems)
        {
            if (system is not IRenderInputSource source) continue;
            sources++;
            long before = GC.GetAllocatedBytesForCurrentThread();
            for (int i = 0; i < 10; i++) source.AnnounceRenderInputs();
            long bytes = GC.GetAllocatedBytesForCurrentThread() - before;
            int events = world.TakeEvents().Length;
            var watch = System.Diagnostics.Stopwatch.StartNew();
            for (int i = 0; i < 100; i++) source.AnnounceRenderInputs();
            double us = watch.Elapsed.TotalMicroseconds / 100;
            output.WriteLine($"tick {world.Tick}: {system.GetType().Name}: {us:F1} µs per announcement, {bytes} bytes in 10, {events} events ({Counts(world, system)})");
            Assert.True(events == 0, $"{system.GetType().Name} announced {events} changes of an unchanged world");
            Assert.True(bytes == 0, $"{system.GetType().Name} allocated {bytes} bytes in 10 announcements of an unchanged world");
        }
        Assert.True(sources >= 4, $"{sources} render input sources");
        // the whole collection of a tick (the motion samples and every announcement), again at the same tick: what stands
        // gives no sample, and nothing is allocated (the list has its size)
        var motion = new List<MotionSample>(4096);
        world.CollectMotion(motion);
        int moving = motion.Count;
        motion.Clear();
        long start = GC.GetAllocatedBytesForCurrentThread();
        for (int i = 0; i < 10; i++)
        {
            motion.Clear();
            world.CollectMotion(motion);
        }
        long collected = GC.GetAllocatedBytesForCurrentThread() - start;
        int announced = world.TakeEvents().Length;
        var all = System.Diagnostics.Stopwatch.StartNew();
        for (int i = 0; i < 100; i++)
        {
            motion.Clear();
            world.CollectMotion(motion);
        }
        output.WriteLine($"tick {world.Tick}: the whole collection: {all.Elapsed.TotalMicroseconds / 100:F1} µs, {collected} bytes in 10, {announced} events, "
            + $"{motion.Count} samples of moving entities ({moving} in the first)");
        Assert.True(announced == 0, $"the collection announced {announced} changes of an unchanged world");
        Assert.True(collected == 0, $"the collection allocated {collected} bytes in 10 runs over an unchanged world");
        Assert.All(motion, m => Assert.True(m.Moving, $"a sample of {m.Id}, which stands"));
    }

    static string Counts(World world, SimSystem system) => system switch
    {
        TransportSystem t => $"{t.Packages.Count} packages",
        VillageSystem v => $"{v.Buildings.Count} buildings",
        NavySystem n => $"{n.Ships.Count} ships, {n.Routes.Count} routes",
        ResourceSystem r => $"{r.Deposits.Count} deposits, {r.Animals.Count} animals",
        _ => "",
    };

    [Heavy]
    [Theory]
    [InlineData("MP_2P_steinfjord", 9000)]
    [InlineData("MP_6P_ship_ahoi", 9000)]
    [InlineData("C01", 12000)]
    public void TheWorldsDrawingFollowsLongMatchesRecordByRecord(string map, int maxTicks)
    {
        if (!MatchKit.Available) return;
        var goods = new GoodsProbe();
        var buildings = new BuildingsProbe();
        var ships = new ShipsProbe();
        var animals = new AnimalsProbe();
        var growth = new GrowthProbe();
        var run = SettlerStreamTests.LongMatch(map, maxTicks, output, [goods, buildings, ships, animals, growth], compareSettlers: false);
        output.WriteLine($"{map}: tick {run.World.Tick}\n  goods: {goods}\n  buildings: {buildings}\n  ships: {ships}\n  animals: {animals}\n  deposits: {growth}");
        Assert.True(animals.Compared > 0, $"{map}: {animals}");
        Assert.True(growth.Compared > 0 && growth.Changes > 0 && growth.Depleting > 0, $"{map}: {growth}");
        if (map == "MP_6P_ship_ahoi") Assert.True(ships.Compared > 0, $"{map}: {ships}");
        Assert.True(goods.Carried > 0 && goods.Lying > 0, $"{map}: {goods}");
        // C01's computer player builds nothing and player 0, a god, builds at once: no site there
        if (map != "C01") Assert.True(goods.StockChanges > 0 && goods.StockedSites > 0, $"{map}: {goods}");
        Assert.True(buildings.Changes > 0 && buildings.WithEntrance > 0 && buildings.Flags > 0 && buildings.ActiveFlags > 0, $"{map}: {buildings}");
    }

    /// <summary>
    /// Goods over a sea street (the set-up of <c>SeaCargoTests</c>, made before the first tick and by commands, so the host's
    /// fences hold): player 0 holds both ends of a route on Ship Ahoi, a ferry serves it, and a site behind the far harbour gets
    /// its goods by ship; the packages' holders in the hold and the site's stock follow record by record.
    /// </summary>
    [Heavy]
    [Fact]
    public void TheDrawingFollowsGoodsOverTheSeaRecordByRecord()
    {
        if (!MatchKit.Available) return;
        var goods = new GoodsProbe();
        var buildings = new BuildingsProbe();
        var ships = new ShipsProbe();
        var run = SeaCargo([goods, buildings, ships, new AnimalsProbe(), new GrowthProbe()], r => goods.Aboard > 0 && goods.Unloaded > 0 && r.World.Tick >= 1500, 9000);
        output.WriteLine($"sea cargo: tick {run.World.Tick}\n  goods: {goods}\n  buildings: {buildings}\n  ships: {ships}");
        Assert.True(goods.Aboard > 0 && goods.Unloaded > 0, goods.ToString());
        Assert.True(ships.Launched > 0 && ships.Served > 0, ships.ToString());
    }

    // SeaCargoTests' set-up under a host: the far harbour's land becomes player 0's and the ferry is made before the first tick;
    // the streets (castle to the home harbour, the far harbour to a site behind it) and the site by commands once the harbours'
    // flags stand
    SettlerStreamTests.Run SeaCargo(IReadOnlyList<IStreamProbe> probes, Func<SettlerStreamTests.Run, bool> done, int maxTicks)
    {
        var loaded = MatchKit.Map("MP_6P_ship_ahoi");
        var world = MatchKit.Build(loaded, MatchKit.WithoutComputers(loaded));
        var navy = world.System<NavySystem>();
        var village = world.System<VillageSystem>();
        var net = world.System<StreetNetSystem>();
        var map = world.System<MapSystem>();
        var home = navy.HarbourById(new EntityId(155019))!;
        var far = navy.HarbourById(new EntityId(175051))!;
        map.AddTerritorySource(far.Cell, 8, 0, true);
        navy.CreateShip(0, home.Exits[0].Cell);
        // and a ship on the slipway of the home harbour's second exit, worked on by hand below (no shipyard stands)
        var slipway = navy.CreateShipAtPlacement(0, home.Exits[^1].Cell, home.Cell);
        var run = new SettlerStreamTests.Run(world, output, probes, compareSettlers: false);
        for (int i = 0; i < 3; i++) run.Step();
        Assert.True(home.Owner == 0 && far.Owner == 0, $"harbour owners {home.Owner}, {far.Owner}");
        bool Street(MapPos from, MapPos to) =>
            run.Host.Submit(new StartStreet(from.X, from.Y, false)).Queued && run.Host.Submit(new ExtendStreet(to.X, to.Y)).Queued;
        var castle = village.Buildings.First(b => b.Owner == 0);
        Street(net.FlagById(castle.EntranceFlag)!.Cell, net.FlagById(home.Flag)!.Cell);
        run.Step();
        var tribe = world.System<PlayerTable>()[0].TribeDef!;
        var type = tribe.Buildings.Select(r => r.Entry!).First(e => e.Definition is BuildingDef { Construction: { ConstructionTime: > 0 } c } d
            && d.Size == 7 && c.FrameCost.Count > 0 && c.Cost.Count > 0);
        var farFlag = net.FlagById(far.Flag)!.Cell;
        Building? site = null;
        foreach (var c in HexGrid.Spiral(far.Cell, 7))
        {
            if (HexGrid.Distance(c, far.Cell) < 3 || !map.Query.CanPlaceBuildingTypeAt((BuildingDef)type.Definition!, c, 0)) continue;
            run.Host.Submit(new PlaceBuilding(type.OriginalId!.Value, c.X, c.Y));
            run.Step();
            site = village.BuildingAt(c);
            if (site is not null) break;
        }
        Assert.NotNull(site);
        Street(farFlag, net.FlagById(site!.EntranceFlag)!.Cell);
        while (world.Tick < maxTicks && !done(run))
        {
            // the slipway's work, as a constructor's strokes: the frame, then the planking, until the ship is launched
            if (world.Tick % 25 == 0 && !slipway.Finished) Shipyards.AddWork(slipway, 0.125f);
            run.Step();
        }
        output.WriteLine($"sea cargo: site {site.Id} under construction {site.UnderConstruction}");
        return run;
    }

    internal static GridRect Everywhere(IWorldView world) => new(-16, -16, world.Map!.Width + 16, world.Map.Height + 16);

    /// <summary>
    /// The goods (sim-boundary.md §4.4, "The goods from the change stream"): each package's holder from
    /// <see cref="PackageHolderChanged"/> against <see cref="IPackageView"/> and <see cref="IPackageCargoView"/>, as the goods
    /// feed read them per frame; each construction site's stock from <see cref="SiteStockChanged"/> and its entrance flag's
    /// cell from <see cref="BuildingRenderInputsChanged"/> against <see cref="IBuildingView.SiteStock"/> (the goods with a count
    /// above 0, by good id) and the flag's view.
    /// </summary>
    internal sealed class GoodsProbe : IStreamProbe
    {
        sealed class Site
        {
            public MapPos Flag = MapPos.None;
            public IReadOnlyList<(RegistryEntry Good, int Count)> Stock = [];
        }

        readonly Dictionary<long, (bool Lying, long Carrier, long Ship)> packages = new();
        readonly Dictionary<long, Site> sites = new();
        readonly List<EntityId> ids = new();
        readonly List<(RegistryEntry Good, int Count)> live = new();

        public int HolderChanges, StockChanges, Compared, SitesCompared, Carried, Lying, Aboard, Unloaded, StockedSites;

        public override string ToString() =>
            $"{HolderChanges} holder changes, {StockChanges} site stock changes; {Compared} package comparisons ({Lying} lying, {Carried} with a carrier, "
            + $"{Aboard} aboard a ship; {Unloaded} taken off a ship), {SitesCompared} site comparisons ({StockedSites} with goods)";

        public void Apply(TickRecord record)
        {
            foreach (var e in record.Events.Span)
                switch (e)
                {
                    case EntityAdded a when a.Kind == EntityKind.Package:
                        packages[a.Id.Value] = default;
                        break;
                    case EntityRemoved r when r.Kind == EntityKind.Package:
                        packages.Remove(r.Id.Value);
                        break;
                    case PackageHolderChanged h:
                        Assert.True(packages.ContainsKey(h.Package.Value), $"tick {record.Tick}: a holder of the unknown package {h.Package}");
                        if (packages[h.Package.Value].Ship != 0 && !h.CargoShip.IsValid) Unloaded++;
                        packages[h.Package.Value] = (h.PlacedOnFlag, h.Carrier.IsValid ? h.Carrier.Value : 0, h.CargoShip.IsValid ? h.CargoShip.Value : 0);
                        HolderChanges++;
                        break;
                    case BuildingAdded b when b.RemainingA > 0 || b.RemainingB > 0:
                        sites[b.Id.Value] = new Site();
                        break;
                    case BuildingCompleted c:
                        sites.Remove(c.Id.Value);
                        break;
                    case EntityRemoved r when r.Kind == EntityKind.Building:
                        sites.Remove(r.Id.Value);
                        break;
                    case BuildingRenderInputsChanged i when sites.TryGetValue(i.Building.Value, out var site):
                        if (!i.Inputs.UnderConstruction) sites.Remove(i.Building.Value);
                        else site.Flag = i.Inputs.EntranceFlag;
                        break;
                    case SiteStockChanged s when sites.TryGetValue(s.Building.Value, out var site):
                        site.Stock = s.Stock;
                        StockChanges++;
                        break;
                }
        }

        public void Compare(IWorldView world, TickRecord last)
        {
            string where = $"after tick {world.Tick}";
            ids.Clear();
            world.Query(EntityKind.Package, Everywhere(world), ids);
            Assert.True(ids.Count == packages.Count, $"{where}: {ids.Count} packages live, {packages.Count} from the records");
            foreach (var id in ids)
            {
                Assert.True(packages.TryGetValue(id.Value, out var held), $"{where}: package {id} is not in the records");
                Assert.True(world.TryGet<IPackageView>(id, out var p));
                long ship = world.TryGet<IPackageCargoView>(id, out var cargo) && cargo.CargoShip.IsValid ? cargo.CargoShip.Value : 0;
                var now = (p.PlacedOnFlag, p.Carrier.IsValid ? p.Carrier.Value : 0, ship);
                Assert.True(now == held, $"{where}: package {id} ({p.Good.Key}): holder {now}, {held} from the records");
                Compared++;
                if (held.Lying) Lying++;
                if (held.Carrier != 0) Carried++;
                if (held.Ship != 0) Aboard++;
            }
            // the sites: every building under construction is one of the records' sites, and the other way round
            ids.Clear();
            world.Query(EntityKind.Building, Everywhere(world), ids);
            int under = 0;
            foreach (var id in ids)
            {
                Assert.True(world.TryGet<IBuildingView>(id, out var b));
                if (!b.UnderConstruction) continue;
                under++;
                Assert.True(sites.TryGetValue(id.Value, out var site), $"{where}: the site {id} ({b.Type?.Key}) is not in the records");
                var flag = world.TryGet<IEntityView>(b.EntranceFlag, out var f) ? f.Cell : MapPos.None;
                Assert.True(flag == site.Flag, $"{where}: site {id}: entrance flag at {flag}, {site.Flag} from the records");
                SitesCompared++;
                // the goods feed left a site's pile as it was while an upgrade ran (the scaffold reads the own construction)
                if (b.Upgrading) continue;
                live.Clear();
                foreach (var kv in b.SiteStock)
                    if (kv.Value > 0) live.Add((kv.Key, kv.Value));
                live.Sort((x, y) => x.Good.Id.CompareTo(y.Good.Id));
                Assert.True(live.SequenceEqual(site.Stock),
                    $"{where}: site {id} ({b.Type?.Key}): stock [{string.Join(", ", live)}], from the records [{string.Join(", ", site.Stock)}]");
                if (live.Count > 0) StockedSites++;
            }
            Assert.True(under == sites.Count, $"{where}: {under} sites live, {sites.Count} from the records");
        }
    }

    /// <summary>
    /// The buildings (sim-boundary.md §4.4, "The buildings from the change stream"): each building's render inputs from
    /// <see cref="BuildingRenderInputsChanged"/> against the views the drawing read per frame and per record
    /// (<see cref="IBuildingView.EntranceFlag"/> and the flag's cell for the door path, <see cref="IMilitaryQueries.IsOccupied"/>
    /// and <see cref="IMilitaryBuildingView"/> for the military flag, the catapult's fire stamp), and the flag the original's
    /// rule makes of them against the one it made of the views.
    /// </summary>
    internal sealed class BuildingsProbe : IStreamProbe
    {
        readonly Dictionary<long, BuildingRenderInputs> buildings = new();
        readonly List<EntityId> ids = new();
        // the generated stream's store (docs/remake/mod-api.md §5.3), fed from the same records
        readonly StreamStore<BuildingRenderInputs> stream = new();

        public int Changes, Compared, WithEntrance, Flags, ActiveFlags, Firing, Readded, BuffTests, Buffed;

        public override string ToString() =>
            $"{Changes} input changes, {Readded} buildings added again under their id; {Compared} building comparisons ({WithEntrance} with an entrance flag, "
            + $"{Flags} with a military flag, {ActiveFlags} of them active, {Firing} with a catapult firing, {BuffTests} with a buff test, {Buffed} with a buff)";

        public void Apply(TickRecord record)
        {
            stream.Apply(record.Events.Span);
            foreach (var e in record.Events.Span)
                switch (e)
                {
                    // a building added again under its id (a type change, a transfer) is made anew: its inputs follow again
                    case BuildingAdded a:
                        if (a.Reason is AddReason.TypeChanged or AddReason.Transferred) Readded++;
                        buildings[a.Id.Value] = BuildingRenderInputs.None;
                        break;
                    case EntityRemoved r when r.Kind == EntityKind.Building:
                        buildings.Remove(r.Id.Value);
                        break;
                    case BuildingRenderInputsChanged i:
                        Assert.True(buildings.ContainsKey(i.Building.Value), $"tick {record.Tick}: render inputs of the unknown building {i.Building}");
                        buildings[i.Building.Value] = i.Inputs;
                        Changes++;
                        break;
                }
        }

        public void Compare(IWorldView world, TickRecord last)
        {
            string where = $"after tick {world.Tick}";
            ids.Clear();
            world.Query(EntityKind.Building, Everywhere(world), ids);
            Assert.True(ids.Count == buildings.Count, $"{where}: {ids.Count} buildings live, {buildings.Count} from the records");
            // the stream's store (StreamStore, as a mod keeps one): what the events said, building by building (a building at
            // the start's values, None, it answers as the start), and the village's values
            Assert.True(stream.Count <= buildings.Count, $"{where}: {stream.Count} buildings in the stream's store, {buildings.Count} from the records");
            var differences = StreamDifferential.Differences(stream, ((World)world).System<VillageSystem>());
            Assert.True(differences.Count == 0, $"{where}: the stream's store:\n{string.Join("\n", differences)}");
            var queries = world.View<IMilitaryQueries>();
            foreach (var id in ids)
            {
                Assert.True(buildings.TryGetValue(id.Value, out var inputs), $"{where}: building {id} is not in the records");
                Assert.True(stream.Get(id) == inputs, $"{where}: building {id}: the stream's store {stream.Get(id)}, the records {inputs}");
                Assert.True(world.TryGet<IBuildingView>(id, out var b) && world.TryGet<IMilitaryBuildingView>(id, out var m));
                world.TryGet<IMilitaryBuildingView>(id, out m);
                var flag = b.EntranceFlag.IsValid && world.TryGet<IFlagView>(b.EntranceFlag, out var f) ? f.Cell : MapPos.None;
                bool occupied = queries?.IsOccupied(id) == true;
                var buffs = world.View<IBuildingBuffsView>()?.BuffsOf(id) ?? default;
                var live = new BuildingRenderInputs(flag, occupied, m.TerritoryActive, m.FlagSoldierCount, m.SoldierKind, m.Zone,
                    m.CatapultFireStamp > 0f, b.UnderConstruction, buffs);
                if (buffs.Applies != 0) BuffTests++;
                if (buffs.Holds != 0) Buffed++;
                Assert.True(live == inputs, $"{where}: building {id} ({b.Type?.Key}): render inputs\n  live    {live}\n  records {inputs}");
                Compared++;
                if (!inputs.EntranceFlag.IsNone) WithEntrance++;
                if (inputs.CatapultFiring) Firing++;
                // the military flag as the flag renderer made it of the views (DrawFlags S 006d2820)
                if (b.Type?.Definition is not BuildingDef type || !BuildingRules.HasMilitaryFlag(type)) continue;
                var fromViews = new MilitaryFlagState(occupied && m.TerritoryActive, m.FlagSoldierCount, m.SoldierKind, BuildingRules.IsMilitaryBuilding(type), m.Zone);
                Assert.Equal(fromViews, BuildingRules.FlagOf(type, inputs));
                Flags++;
                if (fromViews.Active) ActiveFlags++;
            }
        }
    }

    /// <summary>
    /// The ships and the sea routes (sim-boundary.md §4.4): each ship's render inputs from <see cref="ShipRenderInputsChanged"/>
    /// against its <see cref="IShipView"/> (the state for the sinking clip, the remaining work for the slipway), and whether a
    /// route is served from <see cref="ShipRouteServedChanged"/> against the route's assigned ships that are live ships, as the
    /// buoys' fires read it.
    /// </summary>
    internal sealed class ShipsProbe : IStreamProbe
    {
        readonly Dictionary<long, ShipRenderInputs?> ships = new();
        readonly Dictionary<long, bool> routes = new();
        readonly List<EntityId> ids = new();
        // the generated stream's store (docs/remake/mod-api.md §5.3), fed from the same records
        readonly StreamStore<ShipRenderInputs> stream = new();

        public int Changes, WorkSteps, Launched, Compared, Unfinished, Sinking, RouteChanges, Served, Unserved;

        public override string ToString() =>
            $"{Changes} input changes ({WorkSteps} of a ship on the slipway, {Launched} launches), {RouteChanges} route changes; {Compared} ship comparisons "
            + $"({Unfinished} on the slipway, {Sinking} sinking or sunk), {Served + Unserved} route comparisons ({Served} served)";

        public void Apply(TickRecord record)
        {
            stream.Apply(record.Events.Span);
            foreach (var e in record.Events.Span)
                switch (e)
                {
                    case EntityAdded a when a.Kind == EntityKind.Ship:
                        ships[a.Id.Value] = null;
                        break;
                    case EntityAdded a when a.Kind == EntityKind.ShipRoute:
                        routes[a.Id.Value] = false;
                        break;
                    case EntityRemoved r when r.Kind == EntityKind.Ship:
                        ships.Remove(r.Id.Value);
                        break;
                    case EntityRemoved r when r.Kind == EntityKind.ShipRoute:
                        routes.Remove(r.Id.Value);
                        break;
                    case ShipRenderInputsChanged i:
                        Assert.True(ships.TryGetValue(i.Ship.Value, out var before), $"tick {record.Tick}: render inputs of the unknown ship {i.Ship}");
                        if (before is { Finished: false })
                        {
                            if (i.Inputs.Finished) Launched++;
                            else WorkSteps++;
                        }
                        ships[i.Ship.Value] = i.Inputs;
                        Changes++;
                        break;
                    case ShipRouteServedChanged s:
                        Assert.True(routes.ContainsKey(s.Route.Value), $"tick {record.Tick}: the unknown route {s.Route} is served");
                        routes[s.Route.Value] = s.Served;
                        RouteChanges++;
                        break;
                }
        }

        public void Compare(IWorldView world, TickRecord last)
        {
            string where = $"after tick {world.Tick}";
            ids.Clear();
            world.Query(EntityKind.Ship, Everywhere(world), ids);
            Assert.True(ids.Count == ships.Count, $"{where}: {ids.Count} ships live, {ships.Count} from the records");
            // the stream's store (StreamStore, as a mod keeps one): what the events said, ship by ship, and the navy's values
            Assert.True(stream.Count == ships.Count, $"{where}: {stream.Count} ships in the stream's store, {ships.Count} from the records");
            var differences = StreamDifferential.Differences(stream, ((World)world).System<NavySystem>());
            Assert.True(differences.Count == 0, $"{where}: the stream's store:\n{string.Join("\n", differences)}");
            foreach (var id in ids)
            {
                Assert.True(ships.TryGetValue(id.Value, out var inputs) && inputs is not null, $"{where}: ship {id} has no render inputs from the records");
                Assert.True(stream.TryGet(id, out var streamed) && streamed == inputs, $"{where}: ship {id}: the stream's store {streamed}, the records {inputs}");
                Assert.True(world.TryGet<IShipView>(id, out var view));
                var live = new ShipRenderInputs(view.State, view.RemainingMain, view.RemainingFrame);
                Assert.True(live == inputs, $"{where}: ship {id}: render inputs\n  live    {live}\n  records {inputs}");
                Assert.Equal(view.Finished, inputs!.Value.Finished);
                Compared++;
                if (!view.Finished) Unfinished++;
                if (view.State is 6 or 7) Sinking++;
            }
            ids.Clear();
            world.Query(EntityKind.ShipRoute, Everywhere(world), ids);
            Assert.True(ids.Count == routes.Count, $"{where}: {ids.Count} routes live, {routes.Count} from the records");
            foreach (var id in ids)
            {
                Assert.True(world.TryGet<IShipRouteView>(id, out var route));
                // RouteBuoy::Tick S 006dbd10 as the buoys' fires read it: one of the assigned ships is a live ship
                bool served = false;
                foreach (var ship in route.Ships)
                    if (world.TryGet<IShipView>(ship, out _)) served = true;
                Assert.True(routes.TryGetValue(id.Value, out bool known) && known == served, $"{where}: route {id}: served {served}, the records say {known}");
                if (served) Served++;
                else Unserved++;
            }
        }
    }

    /// <summary>
    /// The animals (sim-boundary.md §4.4, §6.2): each animal's newest motion sample of the records against its
    /// <see cref="IMotionView"/>, which the animals' drawing read after every frame's ticks.
    /// </summary>
    internal sealed class AnimalsProbe : IStreamProbe
    {
        readonly Dictionary<long, MotionSample?> animals = new();
        readonly List<EntityId> ids = new();

        public int Samples, Compared, Walking, Dying;

        public override string ToString() => $"{Samples} samples; {Compared} animal comparisons ({Walking} walking, {Dying} dead or dying)";

        public void Apply(TickRecord record)
        {
            foreach (var e in record.Events.Span)
                switch (e)
                {
                    case EntityAdded a when a.Kind == EntityKind.Animal:
                        animals[a.Id.Value] = null;
                        break;
                    case EntityRemoved r when r.Kind == EntityKind.Animal:
                        animals.Remove(r.Id.Value);
                        break;
                }
            foreach (var m in record.Motion.Span)
            {
                if (!animals.ContainsKey(m.Id.Value)) continue;
                animals[m.Id.Value] = m;
                Samples++;
            }
        }

        public void Compare(IWorldView world, TickRecord last)
        {
            string where = $"after tick {world.Tick}";
            ids.Clear();
            world.Query(EntityKind.Animal, Everywhere(world), ids);
            Assert.True(ids.Count == animals.Count, $"{where}: {ids.Count} animals live, {animals.Count} from the records");
            foreach (var id in ids)
            {
                Assert.True(animals.TryGetValue(id.Value, out var sample), $"{where}: animal {id} is not in the records");
                Assert.True(world.TryGet<IMotionView>(id, out var view));
                // an animal made in a gap or by the build has its first sample with the next tick's record
                if (sample is null && (last.BetweenTicks || last.Tick < 0)) continue;
                var live = view.Motion;
                Assert.True(sample == live, $"{where}: animal {id}: motion\n  live    {live}\n  records {sample}");
                Compared++;
                if (live.Moving) Walking++;
                if ((live.Flags & MotionFlags.Dying) != 0) Dying++;
            }
        }
    }

    /// <summary>
    /// The deposits' growth and removal (sim-boundary.md §4.4): every shown deposit's course from <see cref="DepositShown"/> and
    /// <see cref="DepositGrowthChanged"/>, stepped once per tick record before its events as the event's consumers step it,
    /// against its <see cref="IGrowthView"/>, which the deposits' drawing read after every frame's ticks.
    /// </summary>
    internal sealed class GrowthProbe : IStreamProbe
    {
        struct Course
        {
            public float Growth, GrowthPerTick;
            public int DepletedTicks, DepletedPerTick;
        }

        readonly Dictionary<long, Course> deposits = new();
        readonly List<long> stepping = new();
        readonly List<EntityId> ids = new();
        // the scene's own class beside the probe's plain copy, fed as WorldFeeds feeds it: its record side needs no layer
        readonly Core.Game.Rendering.LivingMap.DepositGrowth scene = new(null!);

        public int Changes, Steps, Compared, Growing, Depleting, Hidden, Followed;

        public override string ToString() =>
            $"{Changes} course changes, {Steps} steps; {Compared} deposit comparisons ({Growing} growing, {Depleting} disappearing, {Followed} followed by the scene's class; {Hidden} not shown)";

        public void Apply(TickRecord record)
        {
            if (record.Tick >= 0 && !record.BetweenTicks) scene.Step();
            foreach (var e in record.Events.Span) scene.Apply(e);
            if (record.Tick >= 0 && !record.BetweenTicks)
            {
                stepping.Clear();
                foreach (var (id, c) in deposits)
                    if (c.GrowthPerTick != 0f || c.DepletedPerTick != 0) stepping.Add(id);
                foreach (long id in stepping)
                {
                    var c = deposits[id];
                    if (c.GrowthPerTick != 0f) c.Growth = c.GrowthPerTick + c.Growth;
                    c.DepletedTicks += c.DepletedPerTick;
                    deposits[id] = c;
                    Steps++;
                }
            }
            foreach (var e in record.Events.Span)
                switch (e)
                {
                    case DepositShown s:
                        deposits[s.Id.Value] = new Course { Growth = s.Growth };
                        break;
                    case EntityRemoved r when r.Kind == EntityKind.Deposit:
                        deposits.Remove(r.Id.Value);
                        break;
                    case DepositGrowthChanged g:
                        Assert.True(deposits.ContainsKey(g.Deposit.Value), $"tick {record.Tick}: a course of the deposit {g.Deposit}, which was not shown");
                        deposits[g.Deposit.Value] = new Course
                        {
                            Growth = g.Growth, GrowthPerTick = g.GrowthPerTick, DepletedTicks = g.DepletedTicks, DepletedPerTick = g.DepletedPerTick,
                        };
                        Changes++;
                        break;
                }
        }

        public void Compare(IWorldView world, TickRecord last)
        {
            string where = $"after tick {world.Tick}";
            ids.Clear();
            world.Query(EntityKind.Deposit, Everywhere(world), ids);
            int shown = 0;
            foreach (var id in ids)
            {
                Assert.True(world.TryGet<IGrowthView>(id, out var view));
                // a deposit planted but not sown is not shown: the scene does not know it
                if (view.Growth < 0f)
                {
                    Hidden++;
                    continue;
                }
                shown++;
                Assert.True(deposits.TryGetValue(id.Value, out var c), $"{where}: the shown deposit {id} is not in the records");
                Assert.True(c.Growth == view.Growth && c.DepletedTicks == view.DepletedTicks,
                    $"{where}: deposit {id}: growth {view.Growth:R}, removal {view.DepletedTicks} live; {c.Growth:R} (+{c.GrowthPerTick:R}), {c.DepletedTicks} (+{c.DepletedPerTick}) from the records");
                // the scene's class: what it follows equals the view, and it follows every deposit that grows or disappears
                if (scene.CourseOf(id) is { } followed)
                {
                    Assert.True(followed.Growth == view.Growth && followed.DepletedTicks == view.DepletedTicks,
                        $"{where}: deposit {id}: growth {view.Growth:R}, removal {view.DepletedTicks} live; the scene follows {followed.Growth:R}, {followed.DepletedTicks}");
                    Followed++;
                }
                else Assert.True(view.Growth >= 1.0f && view.DepletedTicks == 0,
                    $"{where}: deposit {id} (growth {view.Growth:R}, removal {view.DepletedTicks}) is not followed by the scene");
                Compared++;
                if (view.Growth < 1.0f) Growing++;
                if (view.DepletedTicks > 0) Depleting++;
            }
            Assert.True(shown == deposits.Count, $"{where}: {shown} shown deposits live, {deposits.Count} from the records");
        }
    }
}
