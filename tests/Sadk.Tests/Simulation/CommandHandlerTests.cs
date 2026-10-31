using Core.Game.Map;
using Core.Game.Village;
using Sadk.Engine.Content;
using Sadk.Engine.Simulation;

namespace Sadk.Tests.Simulation;

/// <summary>
/// The command handlers (<see cref="ICommandHandler"/>, docs/remake/mods.md §14.4): two mods' handlers of core.game's placement
/// stacked in load order, each refusing its own sites and asking the one below (the record's own validation at the bottom); a
/// handler of a command no mod declares is a load error; without a mod's handler a command runs the record's own code.
/// </summary>
public sealed class CommandHandlerTests
{
    [Fact]
    public void ModsHandlersOfACommandStackOverTheRecordsOwnCode()
    {
        if (!MatchKit.Available) return;
        var catalog = MatchKit.Catalog(SimulationSource.Of("first", typeof(SimTestTypes.NoEvenColumns)),
            SimulationSource.Of("second", typeof(SimTestTypes.NoThirdColumns)));
        Assert.Empty(catalog.Diagnostics.Errors);
        Assert.IsType<SimTestTypes.NoThirdColumns>(catalog.HandlerOf(catalog.Commands.Of(typeof(PlaceBuilding))));
        Assert.Contains(catalog.Named.Record!, r => r.Name == "commandHandler:core.game.placebuilding"
            && r.Implementation == $"first:{typeof(SimTestTypes.NoEvenColumns).FullName}>second:{typeof(SimTestTypes.NoThirdColumns).FullName}");

        var map = MatchKit.Map("MP_2P_steinfjord");
        var world = MatchKit.Build(map, MatchKit.WithoutComputers(map) with { GodPlayers = new[] { 0 } }, catalog);
        var village = world.System<VillageSystem>();
        var castle = village.Buildings.First(b => b.Owner == 0);
        var type = world.Registry!.Entries(BaseKinds.Building).First(x => x.Key == "woodCutter");
        var query = world.System<MapSystem>().Query;
        MapPos Site(Func<int, bool> column) => HexGrid.Spiral(castle.Cell, 12).First(c => column(c.X)
            && query.CanPlaceBuildingTypeAt(type.As<BuildingDef>(), c, 0));
        var even = Site(x => x % 2 == 0 && x % 3 != 0);
        var third = Site(x => x % 2 != 0 && x % 3 == 0);
        var free = Site(x => x % 2 != 0 && x % 3 != 0);
        int id = type.OriginalId!.Value;
        Assert.Equal("an even column", world.Execute(new PlaceBuilding(id, even.X, even.Y), 0).Reason);
        Assert.Equal("a third column", world.Execute(new PlaceBuilding(id, third.X, third.Y), 0).Reason);
        // the record's own validation below both: an unknown type is refused by it
        var unknown = world.Execute(new PlaceBuilding(-7, free.X, free.Y), 0);
        Assert.False(unknown.Accepted);
        Assert.DoesNotContain("column", unknown.Reason ?? "");
        Assert.True(world.Execute(new PlaceBuilding(id, free.X, free.Y), 0).Accepted);
        Assert.NotNull(village.BuildingAt(free));

        // without a mod's handler, the record's own
        var plain = MatchKit.Catalog();
        Assert.Same(CommandRecordHandler.Instance, plain.HandlerOf(plain.Commands.Of(typeof(PlaceBuilding))));
    }

    [Fact]
    public void AHandlerOfACommandNoModDeclaresIsALoadError()
    {
        var catalog = SimulationCatalog.Build(new[] { SimKit.CoreGame, SimulationSource.Of("test", typeof(SimTestTypes.HandlesNothing)) });
        Assert.Contains(catalog.Diagnostics.Errors.Texts(), e => e.StartsWith("[test]") && e.Contains("test.nosuchcommand"));
    }
}
