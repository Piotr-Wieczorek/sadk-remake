using Core.Game.Military;
using Sadk.Engine.Content;

namespace Sadk.Tests.Simulation;

public class SoldierTableTests
{
    // military.md §2.2 on the shipped data: every tribe has both kinds from level 0 up to its maximum, every soldier good is
    // found at its own level and kind, and the level ranges walk 0..max and back
    [Fact]
    public void TheShippedTribesSoldiersAreFoundAtTheirLevels()
    {
        if (!MatchKit.Available) return;
        var registry = MatchKit.Registry;
        Assert.True(registry.TryGet(BaseKinds.Config, BaseKinds.MilitaryConfigKey, out var entry));
        var config = (MilitaryConfigDef)entry.Definition;
        foreach (var tribe in registry.Entries(BaseKinds.Tribe))
            for (int kind = 0; kind < SoldierTable.KindCount(config); kind++)
            {
                int max = SoldierTable.GetMaxSoldierLevel(config, tribe, kind);
                Assert.InRange(max, 0, SoldierTable.Levels - 1);
                for (int level = 0; level <= max; level++)
                {
                    var soldier = SoldierTable.GetSoldier(config, tribe, kind, level);
                    Assert.NotNull(soldier?.Entry);
                    Assert.Equal(level, SoldierTable.FindSoldierLevel(config, tribe, soldier!.Entry!));
                    Assert.Equal(kind, SoldierTable.FindSoldierKind(config, tribe, soldier.Entry!));
                }
                Assert.Equal(Enumerable.Range(0, max + 1), SoldierTable.LevelRange(config, tribe, kind, ascending: true));
                Assert.Equal(Enumerable.Range(0, max + 1).Reverse(), SoldierTable.LevelRange(config, tribe, kind, ascending: false));
                Assert.Null(SoldierTable.GetSoldier(config, tribe, kind, SoldierTable.Levels));
            }
    }
}
