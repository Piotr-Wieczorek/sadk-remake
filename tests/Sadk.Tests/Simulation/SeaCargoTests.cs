using Core.Game;
using Core.Game.Map;
using Core.Game.Navy;
using Core.Game.Net;
using Core.Game.Settlers;
using Core.Game.Transport;
using Core.Game.Village;
using Sadk.Engine.Content;
using Sadk.Engine.Registry;
using Sadk.Engine.Simulation;
using Xunit.Abstractions;

namespace Sadk.Tests.Simulation;

/// <summary>
/// Goods over a sea street (sadk-resurrected docs/sim/navy.md §3.9, §3.12; streets-transport.md §3.12) on MP_6P_ship_ahoi:
/// player 0 holds both ends of a route, a ferry serves it, a land street joins the castle to the home harbour and another one
/// the far harbour to a building site behind it. The site's goods leave the castle, are routed to the harbour flag, loaded,
/// carried, unloaded on the far harbour's flag and carried on to the site; its builder crosses on the same ship.
/// </summary>
public sealed class SeaCargoTests(ITestOutputHelper output)
{
    const string Map = "MP_6P_ship_ahoi";

    // player 0's harbour (36, 71) and the free harbour across its route (45, 55)
    static readonly EntityId HomeHarbour = new(155019), FarHarbour = new(175051);

    sealed class Session(World world)
    {
        public World World { get; } = world;
        public List<(int Tick, SimEvent Event)> Events { get; } = new();
        /// <summary>
        /// Whether every tick's state hash is kept in <see cref="Checksums"/>: only for a test that compares them. The hash of
        /// the whole world costs several times the tick it follows.
        /// </summary>
        public bool HashTicks { get; set; }
        public List<uint> Checksums { get; } = new();

        public void Step(int n = 1)
        {
            for (int i = 0; i < n; i++)
            {
                World.BeginTick();
                World.UpdateSystems();
                foreach (var e in World.TakeEvents()) Events.Add((World.Tick, e));
                if (HashTicks) Checksums.Add(World.ComputeStateHash());
            }
        }
    }

    sealed record Setup(Session Session, Harbour Home, Harbour Far, Ship Ship, Building Site, Flag HomeFlag, Flag FarFlag);

    static Setup? Open()
    {
        if (!MatchKit.Available) return null;
        var world = MatchKit.Build(MatchKit.Map(Map));
        world.TakeEvents();
        var s = new Session(world);
        var navy = world.System<NavySystem>();
        var village = world.System<VillageSystem>();
        var net = world.System<StreetNetSystem>();
        var map = world.System<MapSystem>();
        var queries = (IStreetNetQueries)net;
        s.Step();
        var home = navy.HarbourById(HomeHarbour)!;
        var far = navy.HarbourById(FarHarbour)!;
        // the far side becomes player 0's; its harbour flag is placed by the next navy tick
        map.AddTerritorySource(far.Cell, 8, 0, true);
        s.Step();
        Assert.Equal(0, home.Owner);
        Assert.Equal(0, far.Owner);
        var homeFlag = net.FlagById(home.Flag)!;
        var farFlag = net.FlagById(far.Flag)!;
        // a land street from the castle's flag to the home harbour's flag
        var castle = village.Buildings.First(b => b.Owner == 0);
        var castleFlag = net.FlagById(castle.EntranceFlag)!;
        var path = new List<MapPos>();
        Assert.True(queries.PreviewStreet(0, StreetType.Land, new[] { castleFlag.Cell }, home.Cell, path));
        Assert.NotNull(net.BuildStreet(0, path, StreetType.Land));
        // a small building site behind the far harbour, with a land street from the harbour's flag to the site's flag
        var tribe = world.System<PlayerTable>()[0].TribeDef!;
        var type = tribe.Buildings.Select(r => r.Entry!).First(e => e.Definition is BuildingDef { Construction: { ConstructionTime: > 0 } c } d
            && d.Size == 7 && c.FrameCost.Count > 0 && c.Cost.Count > 0);
        var def = (BuildingDef)type.Definition;
        MapPos cell = MapPos.None;
        foreach (var c in HexGrid.Spiral(far.Cell, 7))
        {
            if (HexGrid.Distance(c, far.Cell) < 3 || !map.Query.CanPlaceBuildingTypeAt(def, c, 0)) continue;
            if (queries.PreviewStreet(0, StreetType.Land, new[] { far.Cell }, HexGrid.Step(c, 1), path) && path.Count >= 2)
            {
                cell = c;
                break;
            }
        }
        Assert.False(cell.IsNone);
        Assert.True(world.Execute(new PlaceBuilding(type.OriginalId!.Value, cell.X, cell.Y), 0).Accepted);
        var site = village.BuildingAt(cell)!;
        Assert.NotNull(net.BuildStreet(0, path, StreetType.Land));
        // the ferry: a finished ship off the home harbour takes up the own-to-own route by itself (ReturnToOwnHarbor S 005bab60)
        var ship = navy.CreateShip(0, home.Exits[0].Cell);
        foreach (var e in world.TakeEvents()) s.Events.Add((world.Tick, e));
        return new Setup(s, home, far, ship, site, homeFlag, farFlag);
    }

    [Heavy]
    [Fact]
    public void ConstructionGoodsCrossByShipToASiteBehindTheFarHarbour()
    {
        if (Open() is not { } setup) return;
        var (s, home, far, ship, site, homeFlag, farFlag) = setup;
        var world = s.World;
        var transport = world.System<TransportSystem>();
        int start = world.Tick;
        // per package of the site: the first tick on the home harbour's flag, in the hold, on the far harbour's flag
        var onHome = new Dictionary<EntityId, int>();
        var loaded = new Dictionary<EntityId, int>();
        var onFar = new Dictionary<EntityId, int>();
        int ferry = -1, firstDelivery = -1;
        var settlers = world.System<SettlerSystem>();
        // the settlers that rode the ship: the first tick aboard
        var riders = new Dictionary<EntityId, (int Tick, SettlerType Type)>();
        var goods = new HashSet<RegistryEntry>(site.Definition.Construction.FrameCost.Concat(site.Definition.Construction.Cost)
            .Select(g => g.Good!.Entry!));
        for (int t = 0; t < 12000 && firstDelivery < 0; t++)
        {
            s.Step();
            if (ferry < 0 && ship.State == ShipStates.WaitForPassengers) ferry = world.Tick;
            foreach (var id in ship.Settlers)
                if (settlers.ById(id) is { } rider && rider.Movement.IsAboard) riders.TryAdd(id, (world.Tick, rider.SettlerType));
            foreach (var p in transport.Packages)
            {
                if (p.Owner != 0 || !goods.Contains(p.Good)) continue;
                if (p.Flag == homeFlag.Id) onHome.TryAdd(p.Id, world.Tick);
                if (p.CargoShip == ship.Id) loaded.TryAdd(p.Id, world.Tick);
                if (p.Flag == farFlag.Id) onFar.TryAdd(p.Id, world.Tick);
            }
            if (s.Events.Any(e => e.Event is ConstructionChanged c && c.Id == site.Id) || site.Construction.Stock.TotalUnits > 0) firstDelivery = world.Tick;
        }
        output.WriteLine($"start {start}; ferry in service {ferry}; first on home flag {Min(onHome)}, first loaded {Min(loaded)}, " +
            $"first on far flag {Min(onFar)}, first delivered {firstDelivery}; {onHome.Count} on home, {loaded.Count} loaded, {onFar.Count} on far; " +
            $"riders {string.Join(", ", riders.Select(r => $"{r.Value.Type} at {r.Value.Tick}"))}");
        // measured in the remake on 2026-10-16 (not the original's numbers): the ferry in service at 221, the first plank on the
        // home harbour's flag at 303, the builder and a carrier aboard at 331 / 328 (the ship sails with them before the plank is
        // placed), the planks loaded at 1216 after the round trip, on the far flag at 1687, the first delivery at 1833; only the
        // ferry's tick depends on the navy alone
        Assert.Equal(221, ferry);
        Assert.NotEmpty(onHome);
        Assert.NotEmpty(loaded);
        Assert.NotEmpty(onFar);
        // every package that reached the far flag went through the hold, after it lay on the home harbour's flag
        foreach (var (id, tick) in onFar)
        {
            Assert.True(loaded.TryGetValue(id, out int l) && l < tick);
            Assert.True(onHome.TryGetValue(id, out int h) && h <= l);
        }
        Assert.True(firstDelivery > Min(onFar), "nothing reached the site");
        // the site's builder crossed on the ship too (the flag queue at the home harbour, navy.md §3.9)
        Assert.Contains(riders.Values, r => r.Type == SettlerType.Constructor);
    }

    [Heavy]
    [Fact]
    public void TheSessionIsDeterministic()
    {
        if (Open() is not { } a || Open() is not { } b) return;
        a.Session.HashTicks = b.Session.HashTicks = true;
        a.Session.Step(1500);
        b.Session.Step(1500);
        Assert.Equal(a.Session.Checksums, b.Session.Checksums);
    }

    static int Min(Dictionary<EntityId, int> d) => d.Count == 0 ? -1 : d.Values.Min();
}
