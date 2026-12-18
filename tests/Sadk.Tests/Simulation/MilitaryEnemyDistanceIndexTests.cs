using Core.Game;
using Core.Game.Military;
using Core.Game.Village;
using Sadk.Engine.Simulation;

namespace Sadk.Tests.Simulation;

/// <summary>
/// The enemy distance pass's index (<see cref="EnemyDistances"/>, S 00574e40) answers as the original's walk over every
/// territory building (<see cref="EnemyDistances.MinDistanceToEnemyMilitaryBuilding"/>, S 005337e0), with and without the ignore
/// flags: on a shipped six-player map after its computer players have built, from cells all over the map for every slot, with
/// enmity and ignore flags as the match sets them and changed.
/// </summary>
public sealed class MilitaryEnemyDistanceIndexTests
{
    [Fact]
    public void TheIndexAnswersAsTheWalkOverEveryTerritoryBuilding()
    {
        if (!MatchKit.Available) return;
        var world = MatchKit.Build(MatchKit.Map("MP_6P_ship_ahoi"));
        var host = MatchKit.Host(world);
        host.Step(3000);
        var military = world.System<MilitarySystem>();
        var village = world.System<VillageSystem>();
        var map = world.System<Core.Game.Map.MapSystem>();
        var players = world.System<PlayerTable>();
        Assert.True(village.TerritoryBuildings.Count(b => b.TerritoryActive) >= 6);

        void Compare(string when)
        {
            int compared = 0;
            for (int y = 0; y < map.Height; y += 7)
                for (int x = (y * 3) % 11; x < map.Width; x += 11)
                    for (int p = -1; p < PlayerTable.SlotCount; p++)
                    {
                        var cell = new MapPos(x, y);
                        var walk = (military.EnemyDistances.MinDistanceToEnemyMilitaryBuilding(cell, p, true),
                            military.EnemyDistances.MinDistanceToEnemyMilitaryBuilding(cell, p, false));
                        Assert.True(walk == military.EnemyDistances.IndexedDistances(cell, p), $"{when}: {cell}, player {p}");
                        compared++;
                    }
            Assert.True(compared > 1000);
        }

        Compare("as the match set them");
        // player 0 ignores player 1 and 2; player 3 ignores everyone
        players[0].Military.SetIgnoreDistance(1, true);
        players[0].Military.SetIgnoreDistance(2, true);
        for (int q = 0; q < PlayerTable.SlotCount; q++) players[3].Military.SetIgnoreDistance(q, true);
        Compare("with ignore flags");
    }
}
