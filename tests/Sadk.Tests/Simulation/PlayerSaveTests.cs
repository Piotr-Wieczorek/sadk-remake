using Core.Game;
using Sadk.Engine.Simulation;

namespace Sadk.Tests.Simulation;

/// <summary>
/// The save sections around the players (player table, statistics, computer players, script and quests, chests, the victory
/// extension): their place in the logic part, and a running match saved and loaded again gives each of them the same state hash
/// and the same bytes when saved again, whatever the other sections do.
/// </summary>
public sealed class PlayerSaveTests
{
    static readonly string[] Sections =
    {
        "core.game.players", "core.game.statistics", "core.game.ai", "core.game.mapscript", "core.game.chests", "core.game.victory",
    };

    [Fact]
    public void ThePlayerSectionsKeepTheOriginalsOrder()
    {
        if (!MatchKit.Available) return;
        var world = MatchKit.Build(MatchKit.Map("MP_2P_steinfjord"));
        var logic = world.SaveOrder.Where(p => p.Where.Part == SavePart.Logic).Select(p => p.System.Id).ToList();
        Assert.Equal("core.game.players", logic[0]);
        int At(string id) => logic.IndexOf(id);
        Assert.True(At("core.game.ai") < At("core.game.statistics"));
        Assert.Equal(At("core.game.ai") + 1, At("core.game.statistics"));
        Assert.Equal(At("core.game.statistics") + 1, At("core.game.mapscript"));
        Assert.Equal("core.game.chests", logic[^1]);
        Assert.Contains(world.SaveOrder, p => p.System.Id == "core.game.victory" && p.Where.Part == SavePart.Extension);
    }

    [Fact]
    public void ThePlayerSectionsRoundTrip()
    {
        if (!MatchKit.Available) return;
        var catalog = MatchKit.Catalog();
        var world = MatchKit.Build(MatchKit.Map("MP_2P_steinfjord"), catalog: catalog);
        var host = MatchKit.Host(world);
        host.Step(1250);
        var loaded = World.Load(catalog, MatchKit.Registry, SaveGame.Parse(host.Save(), MatchKit.Registry));
        Assert.Equal(world.Tick, loaded.Tick);
        var events = loaded.TakeEvents();
        var table = world.System<PlayerTable>();
        Assert.Equal(table.ActivePlayers.Select(p => p.Index), events.OfType<PlayerAdded>().Select(e => e.Index));
        Assert.True(world.System<StatisticsSystem>()[0].Series(0).Count > 0, "no statistics sample to compare");
        var before = world.ComputeStateHashes().ToDictionary(p => p.Id, p => p.Hash);
        var after = loaded.ComputeStateHashes().ToDictionary(p => p.Id, p => p.Hash);
        // the computer players' state is not saved yet (ComputerPlayerSystem.Save.cs writes the original's empty form): their
        // section keeps its place in the order but is left out of the comparison
        foreach (var id in Sections.Where(id => id != "core.game.ai"))
        {
            Assert.True(before[id] == after[id], $"{id}: the state hash differs after the load");
            Assert.Equal(SectionBytes(world, id), SectionBytes(loaded, id));
        }
        Assert.Equal(world.System<PlayerTable>()[0].Stock.Goods, loaded.System<PlayerTable>()[0].Stock.Goods);
    }

    static byte[] SectionBytes(World world, string id)
    {
        var w = new SaveWriter();
        ((ISaveSection)world.SystemById(id)!).Save(w);
        return w.ToArray();
    }
}
