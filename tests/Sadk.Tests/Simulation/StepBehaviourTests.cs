using Core.Game;
using Core.Game.Map;
using Core.Game.Net;
using Core.Game.Settlers;
using Core.Game.Transport;
using Core.Game.Village;
using Core.Game.Work;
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
    static SimulationSource Mod => SimulationSource.Of("test", typeof(NothingFoundSteps), typeof(CarryingSteps), typeof(TwoFallbackSteps),
        typeof(TallyStep));

    static (World World, Sadk.Session.SimHost Host, Building Site)? Woodcutter(string behaviour) => Woodcutter(new SlotUse(behaviour));

    /// <summary>
    /// The woodcutter placed and connected to the castle, its definition's behaviour <paramref name="behaviour"/>; null without
    /// a conversion.
    /// </summary>
    static (World World, Sadk.Session.SimHost Host, Building Site)? Woodcutter(SlotUse behaviour)
    {
        if (MatchKit.RegistryWith(r => r.Entries(BaseKinds.Building).First(x => x.Key == "woodCutter").As<BuildingDef>()
                .Production.Behaviour = behaviour) is not { } registry) return null;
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

    /// <summary>
    /// Two fallbacks tried in order: the find fails, so the take runs; with the input stock empty it fails too and the third
    /// branch rests (branch 2). With a unit in stock the next job's take succeeds in the second branch (branch 1), uses the
    /// unit up, requests it again and makes the product; a save in that branch loads it there.
    /// </summary>
    [Heavy]
    [Fact]
    public void SeveralFallbacksAreTriedInOrder()
    {
        if (Woodcutter("test.stepsTwoFallbacks") is not var (world, host, site)) return;
        var product = site.Definition.Production.Product.Good!.Entry!;
        Worker? worker = null;
        for (int i = 0; i < 3000 && worker is null; i++)
        {
            host.Step(1);
            if (WorkerOf(world, site) is { StepJob: { Branch: 2 } } w) worker = w;
        }
        Assert.NotNull(worker);
        Assert.Equal(SettlerStates.Rest, worker.State);
        Assert.Equal(0, site.InputStock.GetCount(product));

        site.InputStock.AddEntry(product, 1);
        int output = site.OutputStock.GetCount(product);
        bool sawTake = false;
        for (int i = 0; i < 400 && site.OutputStock.GetCount(product) == output; i++)
        {
            host.Step(1);
            if (worker.StepJob is { Branch: 1 } job)
            {
                if (!sawTake)
                {
                    // saved in the second branch, loaded there
                    var loaded = World.Load(world.Catalog, world.Registry!, SaveGame.Parse(host.Save(), world.Registry!));
                    Assert.Empty(loaded.BuildWarnings);
                    var lw = loaded.System<SettlerSystem>().ById(worker.Id) as Worker;
                    Assert.Equal((1, job.Step, job.Timer), (lw!.StepJob!.Branch, lw.StepJob.Step, lw.StepJob.Timer));
                }
                sawTake = true;
            }
        }
        Assert.True(sawTake, "the second branch ran");
        Assert.Equal(output + 1, site.OutputStock.GetCount(product));
        Assert.Equal(0, site.InputStock.GetCount(product));
    }

    /// <summary>
    /// A step list with a step of a mod's kind (<c>test.tally</c>, counting 30 ticks in the job's timer) before the product:
    /// the step runs in the job's phase and timer, a save in the middle of it loads with its timer, and after it the job goes
    /// on to the product.
    /// </summary>
    [Heavy]
    [Fact]
    public void AModsStepKindRunsInTheJobAndIsSavedWithIt()
    {
        var steps = new SlotUse("work.steps");
        steps.Children.Add(new SlotUse(TallyStep.Name, ("ticks", "30")));
        steps.Children.Add(new SlotUse("Produce"));
        if (Woodcutter(steps) is not var (world, host, site)) return;
        var product = site.Definition.Production.Product.Good!.Entry!;
        Worker? worker = null;
        for (int i = 0; i < 3000 && worker is null; i++)
        {
            host.Step(1);
            if (WorkerOf(world, site) is { StepJob: { Step: 0, Phase: 1 } } w) worker = w;
        }
        Assert.NotNull(worker);
        var job = worker.StepJob!;
        Assert.Equal(JobStepKind.Custom, job.Job.Steps[0].Kind);
        Assert.Equal((30, 30), (job.Cost, job.Timer));   // begun this tick, not yet counted
        host.Step(10);
        Assert.Equal(20, worker.StepJob!.Timer);
        var loaded = World.Load(world.Catalog, world.Registry!, SaveGame.Parse(host.Save(), world.Registry!));
        Assert.Empty(loaded.BuildWarnings);
        var lw = (Worker)loaded.System<SettlerSystem>().ById(worker.Id)!;
        Assert.Equal((0, 1, 20), (lw.StepJob!.Step, lw.StepJob.Phase, lw.StepJob.Timer));
        int output = site.OutputStock.GetCount(product);
        host.Step(19);
        Assert.Equal(output, site.OutputStock.GetCount(product));
        host.Step(1);   // the 20th count ends the step; the product follows in the same tick
        Assert.Equal(output + site.Definition.Production.Product.Amount, site.OutputStock.GetCount(product));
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
