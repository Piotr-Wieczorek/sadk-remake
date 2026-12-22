using Core.Game;
using Core.Game.Map;
using Core.Game.Net;
using Core.Game.Settlers;
using Core.Game.Village;
using Sadk.Engine.Content;
using Sadk.Engine.Simulation;
using SimTestTypes;

namespace Sadk.Tests.Simulation;

/// <summary>
/// The base game's settler classes are open (<see cref="Worker"/>, <see cref="Carrier"/>, <see cref="Constructor"/>,
/// <see cref="Specialist"/>, <see cref="Npc"/>, <see cref="Soldier"/>): a mod's class under <c>settler.worker</c> derived from
/// the worker runs the worker's whole job and keeps its saved members and own bytes through a save, in a block after the
/// worker's record that the base game's worker leaves out.
/// </summary>
public sealed class SettlerClassTests
{
    [Heavy]
    [Fact]
    public void AWorkerDerivedFromTheBaseGamesWorksAndKeepsItsStateThroughASave()
    {
        if (!MatchKit.Available) return;
        var registry = MatchKit.Registry;
        var map = MatchMaps.Load(MatchKit.Vfs, registry, "MP_2P_steinfjord");
        var setup = MatchKit.WithoutComputers(map) with { GodPlayers = new[] { 0 } };
        var world = new World(MatchKit.Catalog(SimulationSource.Of("test", typeof(CountingWorkerClass))), setup, new WorldInputs(registry, map.Map));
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
        var host = MatchKit.Host(world);
        var site = village.BuildingAt(cell)!;
        CountingWorker? worker = null;
        for (int i = 0; i < 3000 && worker is not { State: SettlerStates.Work }; i++)
        {
            host.Step(1);
            worker = site.WorkerSlots.Select(id => world.System<SettlerSystem>().ById(id)).OfType<CountingWorker>().FirstOrDefault();
        }
        Assert.NotNull(worker);
        Assert.Equal(SettlerStates.Work, worker!.State);                 // the base game's job runs: the woodcutter fells
        Assert.True(worker.Updates > 0);
        // the worker's work views are the derived class's too: the tree it fells, through the view and in its render inputs
        var work = ((IWorldView)world).View<ISettlerWorkView>()!;
        Assert.NotNull(work.WorkTarget(worker.Id));
        Assert.Equal(work.WorkTarget(worker.Id), world.System<SettlerSystem>().RenderInputsOf(worker).Work);
        host.Step(7);
        var loaded = World.Load(world.Catalog, world.Registry!, SaveGame.Parse(host.Save(), world.Registry!));
        var again = Assert.IsType<CountingWorker>(loaded.System<SettlerSystem>().ById(worker.Id));
        Assert.Equal(worker.Updates, again.Updates);
        Assert.Equal(worker.SinceArrival, again.SinceArrival);
        Assert.Equal(world.ComputeStateHash(), loaded.ComputeStateHash());
    }
}
