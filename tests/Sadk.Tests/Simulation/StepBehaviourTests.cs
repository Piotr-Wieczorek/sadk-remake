using Core.Game;
using Core.Game.Map;
using Core.Game.Net;
using Core.Game.Settlers;
using Core.Game.Transport;
using Core.Game.Village;
using Sadk.Engine.Content;
using Sadk.Engine.Simulation;
using SimTestTypes;

namespace Sadk.Tests.Simulation;

/// <summary>
/// The step library (docs/remake/mods.md §14.1, <c>StepBehaviour</c>) beyond the Salzfeld's steps (SalzfeldTests): a find
/// without a result switches to the otherwise steps, and a carried unit is delivered into the input stock before the
/// product is made. A woodcutter whose definition names a test behaviour, on MP_2P_steinfjord with god mode.
/// </summary>
public sealed class StepBehaviourTests
{
    static SimulationSource Mod => SimulationSource.Of("test", typeof(NothingFoundSteps), typeof(CarryingSteps));

    /// <summary>
    /// The woodcutter placed and connected to the castle, its definition naming <paramref name="behaviour"/>; null without a
    /// conversion.
    /// </summary>
    static (World World, Sadk.Session.SimHost Host, Building Site)? Woodcutter(string behaviour)
    {
        if (MatchKit.RegistryWith(r => r.Entries(BaseKinds.Building).First(x => x.Key == "woodCutter").As<BuildingDef>()
                .Production.Behaviour = new SlotUse(behaviour)) is not { } registry) return null;
        var map = MatchMaps.Load(MatchKit.Vfs, registry, "MP_2P_steinfjord");
        var setup = MatchKit.WithoutComputers(map) with { GodPlayers = new[] { 0 } };
        var world = new World(MatchKit.Catalog(Mod), setup, new WorldInputs(registry, map.Map));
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

    static Worker? WorkerOf(World world, Building b) =>
        b.WorkerSlots.Select(id => world.System<SettlerSystem>().ById(id)).OfType<Worker>().FirstOrDefault();

    [Heavy]
    [Fact]
    public void AFindWithoutAResultRunsTheOtherwiseSteps()
    {
        if (Woodcutter("test.stepsNothingFound") is not var (world, host, site)) return;
        int resting = 0, first = -1;
        for (int i = 0; i < 3000 && first < 0; i++)
        {
            host.Step(1);
            if (WorkerOf(world, site) is { StepJob: { InOtherwise: true } job } w)
            {
                Assert.Equal(SettlerStates.Rest, w.State);
                Assert.Equal(site.Entrance, w.Cell);
                Assert.Equal(MapPos.None, job.Targets[0]);
                first = (int)world.Tick;
            }
        }
        Assert.True(first >= 0, "the worker started the job");
        var worker = WorkerOf(world, site)!;
        while (worker.StepJob is not null)
        {
            resting++;
            host.Step(1);
        }
        // begun in the tick of the start, then 40 ticks: the job is dropped in the 40th and the village's rest follows
        Assert.Equal(40, resting);
        Assert.Contains(worker.State, new[] { SettlerStates.Rest, SettlerStates.IdleOutside });
        Assert.Equal(site.Entrance, worker.Cell);
    }

    [Heavy]
    [Fact]
    public void ACarriedUnitIsDeliveredIntoTheInputStockBeforeTheProduct()
    {
        if (Woodcutter("test.stepsCarry") is not var (world, host, site)) return;
        var product = site.Definition.Production.Product.Good!.Entry!;
        var transport = world.System<TransportSystem>();
        Worker? carrying = null;
        for (int i = 0; i < 3000 && carrying is null; i++)
        {
            host.Step(1);
            if (WorkerOf(world, site) is { StepJob: { Step: 1 } } w && w.CarriedGood == product) carrying = w;
        }
        Assert.NotNull(carrying);
        Assert.NotNull(transport.PackageById(carrying.Package));
        var package = carrying.Package;
        int output = site.OutputStock.GetCount(product);
        for (int i = 0; i < 20 && carrying.StepJob is not null; i++) host.Step(1);
        Assert.Null(carrying.StepJob);
        Assert.Null(carrying.CarriedGood);
        Assert.Null(transport.PackageById(package));
        Assert.Equal(1, site.InputStock.GetCount(product));
        Assert.Equal(output + 1, site.OutputStock.GetCount(product));
    }
}
