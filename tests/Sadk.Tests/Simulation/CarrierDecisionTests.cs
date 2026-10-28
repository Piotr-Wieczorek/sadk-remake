using Core.Game;
using Core.Game.Map;
using Core.Game.Map.Kernels;
using Core.Game.Net;
using Core.Game.Settlers;
using Core.Game.Transport;
using Core.Game.Village;
using Sadk.Engine.Content;
using Sadk.Engine.Simulation;
using SimTestTypes;
using Xunit.Abstractions;

namespace Sadk.Tests.Simulation;

/// <summary>
/// The carriers' decision points (docs/remake/mods.md §14.2): core.game's four named contracts with the original's code as
/// their base implementations and nothing recorded for the base game, a mod's replacement recorded, the load error of a name
/// no mod registers, and on MP_2P_steinfjord a mod's flag admission that changes where packages wait and a mod's street
/// carrier with a state of its own who still delivers.
/// </summary>
public sealed class CarrierDecisionTests(ITestOutputHelper output)
{
    static SimulationSource Mod(params Type[] types) => SimulationSource.Of("test", types);

    static readonly (string Registry, string Name, Type Base)[] Contracts =
    {
        (TransportNames.FlagAdmissionRegistry, TransportNames.FlagAdmission, typeof(FlagAdmission)),
        (TransportNames.NextHopRegistry, TransportNames.NextHop, typeof(NetNextHop)),
        (TransportNames.PackageChooserRegistry, TransportNames.ChoosePackage, typeof(PackageChooser)),
        (TransportNames.CarrierBehaviourRegistry, TransportNames.StreetCarrier, typeof(StreetCarrier)),
    };

    [Fact]
    public void CoreGameRegistersTheFourBaseImplementationsAndRecordsNothing()
    {
        var c = SimKit.Catalog(SimKit.CoreGame);
        foreach (var (registry, name, type) in Contracts)
        {
            var (only, implementation) = Assert.Single(c.Named.Registry(registry)!.Entries);
            Assert.Equal(name, only);
            Assert.Equal("core.game", implementation.Owner);
            Assert.Equal(type, implementation.Type);
        }
        Assert.Null(c.Named.Record);
        var transport = new World(c, new MatchSetup { Players = new[] { 0, 1 } }).System<TransportSystem>();
        Assert.IsType<FlagAdmission>(transport.Admission);
        Assert.IsType<NetNextHop>(transport.NextHopRule);
        Assert.IsType<PackageChooser>(transport.Chooser);
        Assert.IsType<StreetCarrier>(transport.StreetCarrierBehaviour);
    }

    [Fact]
    public void AModReplacesADecisionByNameAndTheMatchRecordsIt()
    {
        var c = SimKit.Catalog(SimKit.CoreGame, Mod(typeof(NoPlanksOnStreetFlags), typeof(RestingCarrier), typeof(CarrierRest)));
        Assert.Empty(c.Diagnostics.Errors);
        var transport = new World(c, new MatchSetup { Players = new[] { 0, 1 } }).System<TransportSystem>();
        Assert.IsType<NoPlanksOnStreetFlags>(transport.Admission);
        Assert.IsType<RestingCarrier>(transport.StreetCarrierBehaviour);
        Assert.IsType<NetNextHop>(transport.NextHopRule);
        var record = c.Named.Record!;
        Assert.Contains(($"{TransportNames.FlagAdmissionRegistry}:{TransportNames.FlagAdmission}", $"test:{typeof(NoPlanksOnStreetFlags).FullName}"), record);
        Assert.Contains(($"{TransportNames.CarrierBehaviourRegistry}:{TransportNames.StreetCarrier}", $"test:{typeof(RestingCarrier).FullName}"), record);
        Assert.Contains(($"{TransportNames.NextHopRegistry}:{TransportNames.NextHop}", $"core.game:{typeof(NetNextHop).FullName}"), record);
        // two mod sets that replace different decisions are told apart by their named implementations
        var admissionOnly = MatchIdentity.Of(SimKit.Catalog(SimKit.CoreGame, Mod(typeof(NoPlanksOnStreetFlags))), null);
        var carrierOnly = MatchIdentity.Of(SimKit.Catalog(SimKit.CoreGame, Mod(typeof(RestingCarrier))), null);
        Assert.Contains(admissionOnly.Compare(carrierOnly, "the save"), x => x.Contains("named implementations"));
    }

    [Fact]
    public void ADecisionNoModRegistersIsAnErrorWhenTheWorldStarts()
    {
        var types = typeof(PlayerTable).Assembly.GetTypes().Where(t => t != typeof(PackageChooser)).ToList();
        var c = SimulationCatalog.Build(new[] { new SimulationSource("core.game", Array.Empty<System.Reflection.Assembly>(), types, BuiltIn: true) });
        var e = Assert.Throws<InvalidOperationException>(() => new World(c, new MatchSetup { Players = new[] { 0, 1 } }));
        Assert.Contains(TransportNames.ChoosePackage, e.Message);
    }

    // ── on the map ──────────────────────────────────────────────────────────────────────────────────────────────────

    sealed record Session(World World, TransportSystem Transport, Building Castle, Building Site, Flag CastleFlag, Flag Middle, Flag SiteFlag)
    {
        public IReadOnlyList<SimEvent> Tick()
        {
            World.BeginTick();
            World.UpdateSystems();
            return World.TakeEvents();
        }
    }

    static bool IsPlank(string key) => key.Contains("plank", StringComparison.OrdinalIgnoreCase);

    // TransportTests' session: player 0's building site (of a type that costs planks and another good) joined by a street to the castle's flag, no builder (its materials
    // stay in the site's stock); with a flag in the street's middle when asked, so every good passes a street's own flag
    static Session? Open(SimulationCatalog catalog, bool middle)
    {
        if (!MatchKit.Available) return null;
        var map = MatchKit.Map("MP_2P_steinfjord");
        var world = MatchKit.Build(map, MatchKit.WithoutComputers(map), catalog);
        var net = world.System<StreetNetSystem>();
        var village = world.System<VillageSystem>();
        var castle = village.DepotBuildings.First(b => b.Owner == 0);
        var player = world.System<PlayerTable>()[0];
        // the first of the tribe's buildings (by key) whose construction costs planks and another good
        var type = player.TribeDef!.Buildings.Select(r => r.Entry!).OrderBy(e => e.Key, StringComparer.Ordinal).First(e =>
            e.Definition is BuildingDef d && d.Construction.FrameCost.Concat(d.Construction.Cost).Select(a => a.Good?.Entry?.Key).OfType<string>().Distinct().ToList()
                is var goods && goods.Count > 1 && goods.Any(IsPlank));
        var q = world.System<MapSystem>().Query;
        var castleFlag = net.FlagById(castle.EntranceFlag)!;
        Building? site = null;
        Street? street = null;
        foreach (var cell in Enumerable.Range(4, 5).SelectMany(d => HexGrid.Ring(castle.Cell, d)))
        {
            if (!q.CanPlaceBuildingTypeAt((BuildingDef)type.Definition!, cell, 0)) continue;
            if (!world.Execute(new PlaceBuilding(type.OriginalId!.Value, cell.X, cell.Y), 0).Accepted) continue;
            site = village.BuildingAt(cell)!;
            var siteFlag = net.FlagById(site.EntranceFlag)!;
            Assert.True(world.Execute(new StartStreet(siteFlag.Cell.X, siteFlag.Cell.Y, false), 0).Accepted);
            world.Execute(new ExtendStreet(castleFlag.Cell.X, castleFlag.Cell.Y), 0);
            street = siteFlag.Links.Select(l => l.Street).FirstOrDefault(s => ReferenceEquals(s.End, castleFlag) || ReferenceEquals(s.Start, castleFlag));
            break;
        }
        Assert.NotNull(site);
        Assert.NotNull(street);
        var constructor = player.TribeDef!.Constructor!.Entry!;
        foreach (var g in new[] { constructor }.Concat(((GoodDef)constructor.Definition!).Costs.Select(c => c.Good!.Entry!)))
            castle.OutputStock.RemoveEntry(g, castle.OutputStock.GetCount(g));
        var cut = street!.Path[2];
        if (middle) Assert.True(world.Execute(new CreateFlag(cut.X, cut.Y), 0).Accepted);
        world.TakeEvents();
        return new Session(world, world.System<TransportSystem>(), castle, site!, castleFlag, net.FindFlagAt(0, cut)!, net.FlagById(site!.EntranceFlag)!);
    }

    // over the session's first ticks: the goods attached to the middle flag by good key; the most refusals a plank in a
    // carrier's hands collected before the middle flag (its next waypoint, the carrier not on it); the planks in the site
    sealed record Run(SortedDictionary<string, int> Piled, int PlankRefusals, int PlanksDelivered);

    static Run PileAtMiddle(SimulationCatalog catalog, int ticks)
    {
        var s = Open(catalog, middle: true)!;
        var settlers = s.World.System<SettlerSystem>();
        var piled = new SortedDictionary<string, int>(StringComparer.Ordinal);
        int refusals = 0;
        for (int i = 0; i < ticks; i++)
        {
            foreach (var e in s.Tick().OfType<PackagePile>().Where(e => e.Attached && e.Flag == s.Middle.Id))
                if (s.Transport.PackageById(e.Package) is { } p)
                    piled[p.Good.Key] = piled.GetValueOrDefault(p.Good.Key) + 1;
            foreach (var p in s.Transport.Packages)
                if (IsPlank(p.Good.Key) && !p.PlacedOnFlag && p.HasNextWaypoint && p.NextWaypoint == s.Middle.Cell
                    && settlers.ById(p.Carrier) is { } c && c.Cell != s.Middle.Cell)
                    refusals = Math.Max(refusals, p.BlockedCount);
        }
        int delivered = s.Site.Construction.Stock.Entries.Where(e => IsPlank(e.Key.Key)).Sum(e => e.Value);
        return new Run(piled, refusals, delivered);
    }

    /// <summary>
    /// The base game puts the site's planks down on the street's middle flag on their way; a mod's flag admission that keeps
    /// planks off a street's own flags makes them wait in the carrier's hands before it instead (the refusals counted on the
    /// package) until the original's street swap (streets-transport.md §3.10) lets the carriers trade streets and the
    /// plank goes on in the same hands; the other goods still pass the middle flag.
    /// </summary>
    [Fact]
    public void AModsFlagAdmissionChangesWherePackagesWait()
    {
        if (!MatchKit.Available) return;
        const int ticks = 1500;
        var plain = PileAtMiddle(MatchKit.Catalog(), ticks);
        var mod = PileAtMiddle(MatchKit.Catalog(Mod(typeof(NoPlanksOnStreetFlags))), ticks);
        foreach (var (name, run) in new[] { ("base game", plain), ("the mod", mod) })
            output.WriteLine($"{name}: piled at the middle flag {string.Join(", ", run.Piled.Select(p => $"{p.Value} {p.Key}"))}; " +
                $"a plank refused up to {run.PlankRefusals} times; {run.PlanksDelivered} planks in the site");
        Assert.Contains(plain.Piled.Keys, IsPlank);
        Assert.Equal(0, plain.PlankRefusals);
        Assert.DoesNotContain(mod.Piled.Keys, IsPlank);
        Assert.Contains(mod.Piled.Keys, k => !IsPlank(k));
        Assert.True(mod.PlankRefusals > 0);
        Assert.Equal(plain.PlanksDelivered, mod.PlanksDelivered);
    }

    /// <summary>
    /// A mod's street carrier who rests after each put-down (a state of the mod's own, its end kept in the mod's system)
    /// still carries every material of the site's requests from the castle to the site.
    /// </summary>
    [Fact]
    public void AModsCarrierWithAStateOfItsOwnStillDelivers()
    {
        if (!MatchKit.Available) return;
        var s = Open(MatchKit.Catalog(Mod(typeof(RestingCarrier), typeof(CarrierRest))), middle: true)!;
        var requested = s.Transport.NeedsOf(s.Site).Select(n => n.Good).ToList();
        Assert.NotEmpty(requested);
        int restStates = 0;
        for (int i = 0; i < 12000 && s.Transport.NeedsOf(s.Site).Count > 0; i++)
            restStates += s.Tick().OfType<EntityStateChanged>().Count(e => e.State == RestingCarrier.Rest);
        var rest = s.World.System<CarrierRest>();
        output.WriteLine($"{requested.Count} goods delivered by tick {s.World.Tick}; {rest.Rests} rests, {restStates} entered");
        Assert.Empty(s.Transport.NeedsOf(s.Site));
        foreach (var g in requested.Distinct())
            Assert.Equal(requested.Count(x => ReferenceEquals(x, g)), s.Site.Construction.Stock.GetCount(g));
        Assert.True(rest.Rests > 0);
        Assert.Equal(rest.Rests, restStates);
    }
}
