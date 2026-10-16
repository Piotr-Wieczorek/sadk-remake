using Core.Game;
using Sadk.Engine.Content;
using Sadk.Engine.Registry;
using Sadk.Engine.Simulation;
using Xunit.Abstractions;

namespace Sadk.Tests.Simulation;

/// <summary>
/// A construction site on a shipped map with the shipped data (MP_2P_steinfjord): placed by command 0x20002 next to the start
/// castle and connected to the castle's flag by a street, the site orders its builder from the castle, the builder walks the
/// street, and with the materials handed to the site as the transport would deliver them it builds the site stroke by stroke
/// until <c>!Building constructed</c>. Then the same session twice gives the same per-tick checksums.
/// </summary>
public sealed class VillageMatchTests(ITestOutputHelper output)
{
    sealed record Session(World World, Building Site, List<SimEvent> Events, List<uint> Checksums);

    static Session? Open(Func<BuildingDef, bool>? pick = null)
    {
        if (!MatchKit.Available) return null;
        var map = MatchKit.Map("MP_2P_steinfjord");
        var world = MatchKit.Build(map);
        world.TakeEvents();
        var village = world.System<VillageSystem>();
        var net = world.System<StreetNetSystem>();
        var castle = village.Buildings.First(b => b.Owner == 0);
        var castleFlag = net.FlagById(castle.EntranceFlag)!;
        var tribe = world.System<PlayerTable>()[0].TribeDef!;
        // the tribe's first small (or, picked, medium) building with both cost lists and a construction time (that the caller accepts)
        var type = tribe.Buildings.Select(r => r.Entry!).First(e => e.Definition is BuildingDef { Construction: { ConstructionTime: > 0 } c } d
            && (d.Size == 7 || pick is not null && d.Size == 6) && c.FrameCost.Count > 0 && c.Cost.Count > 0 && (pick is null || pick(d)));
        var def = (BuildingDef)type.Definition;
        // the first cell around the castle where the type may stand and a land street can run from the castle's flag to its flag
        var queries = (IStreetNetQueries)net;
        var path = new List<MapPos>();
        MapPos cell = MapPos.None;
        foreach (var c in HexGrid.Spiral(castle.Cell, 7))
        {
            if (HexGrid.Distance(c, castle.Cell) < 4 || !world.System<MapSystem>().Query.CanPlaceBuildingTypeAt(def, c, 0)) continue;
            if (queries.PreviewStreet(0, StreetType.Land, new[] { castleFlag.Cell }, HexGrid.Step(c, 1), path) && path.Count >= 2)
            {
                cell = c;
                break;
            }
        }
        Assert.False(cell.IsNone);
        Assert.True(world.Execute(new PlaceBuilding(type.OriginalId!.Value, cell.X, cell.Y), 0).Accepted);
        var site = village.BuildingAt(cell)!;
        var street = net.BuildStreet(0, new[] { castleFlag.Cell }.Concat(path).ToList(), StreetType.Land);
        Assert.NotNull(street);
        return new Session(world, site, new List<SimEvent>(world.TakeEvents()), new List<uint>());
    }

    static void Run(Session s, int ticks, Func<Session, bool>? done = null)
    {
        var village = s.World.System<VillageSystem>();
        for (int i = 0; i < ticks; i++)
        {
            // the transport's part: every open request of the site is delivered after the tick that filed it
            foreach (var r in s.Site.Requests.All.ToArray()) village.CollectGoods(s.Site, r.Good);
            s.World.BeginTick();
            s.World.UpdateSystems();
            s.Events.AddRange(s.World.TakeEvents());
            s.Checksums.Add(s.World.ComputeChecksum());
            if (done is not null ? done(s) : !s.Site.UnderConstruction && s.Site.Builder == EntityId.None && s.Events.OfType<MessagePosted>().Any())
                break;
        }
    }

    [Fact]
    public void ABuilderComesFromTheCastleOverTheStreetAndBuildsTheSite()
    {
        if (Open() is not { } s) return;
        var village = s.World.System<VillageSystem>();
        output.WriteLine($"site {s.Site} frame {s.Site.Definition.Construction.FrameCost.Count} cost {s.Site.Definition.Construction.Cost.Count}");
        Run(s, 6000);
        var builderAdded = s.Events.OfType<EntityAdded>().FirstOrDefault(e => e.Kind == EntityKind.Settler && e.Type?.Definition is GoodDef { SettlerType: SettlerType.Constructor });
        Assert.NotNull(builderAdded);
        var message = Assert.Single(s.Events.OfType<MessagePosted>(), m => m.Key == "!Building constructed");
        Assert.Equal(s.Site.Cell, message.Cell);
        Assert.False(s.Site.UnderConstruction);
        Assert.Single(s.Events.OfType<BuildingCompleted>(), c => c.Id == s.Site.Id);
        int strokes = s.Events.OfType<ConstructionChanged>().Count(c => c.Id == s.Site.Id);
        int units = Core.Game.Logic.GoodLists.TotalUnits(s.Site.Definition.Construction.FrameCost) + Core.Game.Logic.GoodLists.TotalUnits(s.Site.Definition.Construction.Cost);
        output.WriteLine($"builder {builderAdded!.Id}; {strokes} strokes for {units} units; done after {s.Checksums.Count} ticks");
        Assert.InRange(strokes, 120 * units - units, 121 * units);
        Assert.Equal(EntityId.None, s.Site.Builder);
        Assert.Empty(s.Site.NeedGoods);
    }

    [Fact]
    public void AFinishedWorkshopGetsItsWorkerWhoProducesFromTheDeliveredInputs()
    {
        if (Open(d => d.Production.WorkingMode == BuildingWorkingMode.Producing && d.Production.WorkerLimit > 0
                && d.Production.Product.Good?.Entry?.Definition is GoodDef { Costs.Count: > 0 }) is not { } s) return;
        var product = s.Site.Definition.Production.Product.Good!.Entry!;
        Run(s, 6000, x => x.Site.OutputStock.GetCount(product) >= 2);
        output.WriteLine($"site {s.Site}: {s.Site.OutputStock.GetCount(product)} {product.Key} after {s.Checksums.Count} ticks");
        Assert.Equal(1, s.Site.WorkerCount);
        Assert.True(s.Site.TerritoryActive || s.Site.Definition.Military.TerritoryRange <= 0);
        Assert.Equal(2, s.Site.OutputStock.GetCount(product));
        Assert.Contains(s.Events, e => e is EntityAdded { Kind.Name: "settler" } a && a.Type?.Definition is GoodDef { SettlerType: SettlerType.Worker });
        Assert.Contains(s.Events, e => e is ProductionChanged { Running: true } p && p.Id == s.Site.Id);
        Assert.True(s.World.System<StatisticsSystem>().Productivity.TryGet((ulong)s.Site.Id.Value, out _));
    }

    [Fact]
    public void TheSameSessionTwiceGivesTheSameChecksumsEveryTick()
    {
        if (Open() is not { } a || Open() is not { } b) return;
        Run(a, 1500, _ => false);
        Run(b, 1500, _ => false);
        Assert.Equal(a.Checksums, b.Checksums);
        Assert.True(a.Checksums.Distinct().Count() > 100);
    }
}
