using Core.Game;
using Core.Game.AI;
using Core.Game.AI.Military;
using Core.Game.Village;
using Sadk.Engine.Simulation;
using Xunit.Abstractions;

namespace Sadk.Tests.Simulation;

/// <summary>
/// The military modules of the computer players beside the building creation and the attacks (ai-player.md §3.10, §3.11,
/// §3.14): MilitarySettings (<see cref="MilitaryAllocation"/>), SoldierCreation, CatapultConstruction, Weapon- and
/// CoinProduction, MilitaryUpgrade and the Casern, run in <c>MilitarySystem::Update</c>'s order. On MP_6P_ship_ahoi with its
/// five computer players at the medium level: after the activation each module is in the original's activated state, and over
/// 4000 ticks the sweeps and the round robin move on and the modules act on the world. The loaded game's continuation is
/// AiSaveTests'.
/// </summary>
public sealed class AiMilitaryModuleTests(ITestOutputHelper output)
{
    [Heavy]
    [Fact]
    public void TheMilitaryModulesRunForEveryComputerPlayer()
    {
        if (!MatchKit.Available) return;
        var map = MatchKit.Map("MP_6P_ship_ahoi");
        var world = MatchKit.Build(map, MatchKit.Setup(map, (_, s) => s.Kind == SlotKind.Computer ? s with { AiLevel = 1 } : s));
        var host = MatchKit.GameSpeedHost(world);
        host.Step(1);
        var players = world.System<ComputerPlayerSystem>().AiPlayers.Where(p => p.Active).ToList();
        Assert.Equal(5, players.Count);
        foreach (var p in players)
        {
            var m = p.Military;
            // the activated state (MilitarySystem::Activate S 00584d00)
            Assert.True(m.Allocation.Active && m.Soldiers.Active && m.Catapults.Active && m.Weapons.Active && m.Coins.Active
                && m.Upgrade.Active && m.Casern.Active);
            Assert.NotEqual(-1, m.Casern.CasernType);
            Assert.True(m.Catapults.CellsPerStep >= 1);
        }

        var village = world.System<VillageSystem>();
        int trainingOff = 0;
        host.Step(4000);
        foreach (var p in players)
        {
            var m = p.Military;
            output.WriteLine($"player {p.Slot}: allocation countdown {m.Allocation.Countdown}, upgrade index {m.Upgrade.NextBuildingIndex}, " +
                $"catapult sweep {m.Catapults.ScanPos.X},{m.Catapults.ScanPos.Y} best {m.Catapults.BestScore}, weapons {m.Weapons.NeedsAdded}, " +
                $"coins {m.Coins.NeedsAdded}, casern sweep {m.Casern.Cursor.X},{m.Casern.Cursor.Y} on {p.CasernPlacementEnabled}");
            Assert.True(m.Upgrade.NextBuildingIndex > 0, $"player {p.Slot}: the upgrade round robin did not move");
            Assert.True(m.Weapons.NeedsAdded >= 1 && m.Coins.NeedsAdded >= 1);
            // the soldier creation switches the training of every finished casern of the start continent but the chosen one off
            foreach (var b in village.CasernBuildings.Where(b => b.Owner == p.Slot && b.Finished && b.Training is not null))
                if (!b.Training!.Slots.Any(s => s.Enabled)) trainingOff++;
        }
        output.WriteLine($"caserns with both training slots off: {trainingOff}");
    }
}
