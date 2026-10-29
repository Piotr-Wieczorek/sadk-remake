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
[Collection("harmony")]
public sealed class BuildingFlagTests
{
    sealed class EveryWatchtower : IMilitaryFlagProvider
    {
        public bool HasFlag(BuildingDef type) => type.Entry?.Key == "watchTowerBav";

        public MilitaryFlagState? FlagOf(IWorldView world, EntityId building) => new(true, 0, true, false, 0);
    }

    [Fact]
    public void AProviderGivesAWatchtowerTheBowFlagUntilItIsTakenAway()
    {
        if (!MatchKit.Available) return;
        var map = MatchKit.Map("MP_2P_steinfjord");
        var world = MatchKit.Build(map, MatchKit.Setup(map) with { GodPlayers = new[] { 0 } });
        var watchtower = world.Registry!.Building("watchTowerBav");
        Assert.False(BuildingRules.HasMilitaryFlag(watchtower));
        var village = world.System<VillageSystem>();
        var castle = village.Buildings.First(b => b.Owner == 0);
        var cell = HexGrid.Spiral(castle.Cell, 12).First(c => HexGrid.Distance(c, castle.Cell) >= 3 && watchtower.CanPlaceAt(world, c, 0));
        var tower = village.PlaceBuilding(world.System<PlayerTable>()[0], watchtower.Entry!, cell);
        Assert.Null(BuildingFlags.FlagOf(world, tower.Id));

        using (BuildingFlags.Register(new EveryWatchtower()))
        {
            Assert.True(BuildingFlags.HasFlag(watchtower));
            var flag = BuildingFlags.FlagOf(world, tower.Id)!;
            Assert.Equal(12, BuildingRules.FlagMesh(flag));
            // the original's flags stay its own
            Assert.Equal(BuildingRules.FlagOf(world, castle.Id), BuildingFlags.FlagOf(world, castle.Id));
        }
        Assert.False(BuildingFlags.HasFlag(watchtower));
        Assert.Null(BuildingFlags.FlagOf(world, tower.Id));
    }
}
