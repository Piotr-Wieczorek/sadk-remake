using Core.Game;
using Core.Game.Rendering.Buildings;
using Core.Game.Village;
using Sadk.Engine.Content;
using Sadk.Engine.Simulation;
using Sadk.Tests.Simulation;

namespace Sadk.Tests.Renderer;

/// <summary>
/// The military flags' providers (<see cref="BuildingFlags"/>): a mod's provider gives a type without soldiers its flag and
/// the state it shows, asked before the original's rule; taken away, the original's rule alone decides again.
/// </summary>
public sealed class BuildingFlagTests
{
    sealed class EveryWatchtower : IMilitaryFlagProvider
    {
        public bool HasFlag(BuildingDef type) => type.Entry?.Key == "watchTowerBav";

        public MilitaryFlagState? FlagOf(BuildingDef type, BuildingRenderInputs inputs) => new(true, 0, 1, false, 0);
    }

    [Fact]
    public void AProviderGivesAWatchtowerTheBowFlagUntilItIsTakenAway()
    {
        if (!MatchKit.Available) return;
        using var scope = new TestScope();
        var map = MatchKit.Map("MP_2P_steinfjord");
        var world = MatchKit.Build(map, MatchKit.Setup(map) with { GodPlayers = new[] { 0 } });
        var watchtower = world.Registry!.Building("watchTowerBav");
        Assert.False(BuildingRules.HasMilitaryFlag(watchtower));
        var village = world.System<VillageSystem>();
        var castle = village.Buildings.First(b => b.Owner == 0);
        var cell = HexGrid.Spiral(castle.Cell, 12).First(c => HexGrid.Distance(c, castle.Cell) >= 3 && watchtower.CanPlaceAt(world, c, 0));
        var tower = village.PlaceBuilding(world.System<PlayerTable>()[0], watchtower.Entry!, cell);
        // the flag is a function of the type and the building's render inputs, as the tick records carry them
        var towerInputs = village.RenderInputsOf(tower);
        var castleInputs = village.RenderInputsOf(castle);
        Assert.Null(BuildingFlags.FlagOf(watchtower, towerInputs));

        using (TestRegistrar.To.Register(BuildingFlags.Providers, "test.everyWatchtower", new EveryWatchtower()))
        {
            Assert.True(BuildingFlags.HasFlag(watchtower));
            var flag = BuildingFlags.FlagOf(watchtower, towerInputs)!;
            Assert.Equal(12, BuildingRules.FlagMesh(flag, TestPaths.BaseBuildingLooks));
            // the original's flags stay its own
            Assert.NotNull(BuildingRules.FlagOf(castle.Definition, castleInputs));
            Assert.Equal(BuildingRules.FlagOf(castle.Definition, castleInputs), BuildingFlags.FlagOf(castle.Definition, castleInputs));
        }
        Assert.False(BuildingFlags.HasFlag(watchtower));
        Assert.Null(BuildingFlags.FlagOf(watchtower, towerInputs));
    }
}
